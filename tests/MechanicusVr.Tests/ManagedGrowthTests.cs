using System;
using System.Collections.Generic;
using System.Text.Json;
using MechanicusVr.Core;
using Xunit;

namespace MechanicusVr.Tests
{
    public class ManagedGrowthTests
    {
        readonly List<JsonElement> rows = new List<JsonElement>();
        int collections, reads;
        long heap;
        bool race, fail;
        readonly ManagedGrowth growth;

        public ManagedGrowthTests()
        {
            growth = new ManagedGrowth(row =>
            {
                using var json = JsonDocument.Parse(row.ToString());
                rows.Add(json.RootElement.Clone());
            }, () =>
            {
                reads++;
                if (fail) throw new NotSupportedException();
                if (race) collections++;
                return heap;
            }, () => collections);
        }

        static void Check(JsonElement phases, string phase, int accepted, int rejected, long bytes)
        {
            var p = phases.GetProperty(phase);
            Assert.Equal(accepted, p.GetProperty("accepted").GetInt32());
            Assert.Equal(rejected, p.GetProperty("rejectedGC").GetInt32());
            Assert.Equal(bytes, p.GetProperty("bytes").GetInt64());
        }

        [Fact]
        public void CameraIntervalsExcludePreparationAndRepeatedDrawsAccumulate()
        {
            Assert.Same(growth, growth.Next(20, 3, 30, 8));
            growth.Mark(GrowthPhase.HudPrep);
            heap += 10;
            growth.Mark(GrowthPhase.UiCamera);
            heap += 100;
            growth.Mark(GrowthPhase.HudPrep);
            heap += 11;
            growth.Mark(GrowthPhase.LabelCamera);
            heap += 150;
            growth.Mark(GrowthPhase.HudPrep);
            heap += 12;
            growth.Mark(GrowthPhase.StereoDraw);
            for (int eye = 0; eye < 2; eye++)
            {
                heap += 20;
                growth.Mark(GrowthPhase.EyeCamera);
                heap += 200 + eye;
                growth.Mark(GrowthPhase.StereoDraw);
            }
            heap -= 3;
            growth.Mark(GrowthPhase.None);
            Assert.Equal(11, reads);
            Assert.Empty(rows);
            growth.Flush();
            var phases = Assert.Single(rows).GetProperty("phases");
            Check(phases, "HudPrep", 3, 0, 33);
            Check(phases, "UiCamera", 1, 0, 100);
            Check(phases, "LabelCamera", 1, 0, 150);
            Check(phases, "EyeCamera", 2, 0, 401);
            Check(phases, "StereoDraw", 3, 0, 37);
        }

        [Fact]
        public void RejectsPositiveCollectionDeltaAndBothSidesOfRacingBoundary()
        {
            growth.Next(1, 5, 10, 8);
            growth.Mark(GrowthPhase.Probe);
            collections++;
            heap += 500;
            growth.Mark(GrowthPhase.Driver);
            heap += 9;
            growth.Mark(GrowthPhase.Input);
            race = true;
            heap -= 100;
            growth.Mark(GrowthPhase.Delivery);
            race = false;
            heap += 77;
            growth.Mark(GrowthPhase.Observer);
            heap += 23;
            growth.Mark(GrowthPhase.None);
            growth.Flush();
            var phases = Assert.Single(rows).GetProperty("phases");
            Check(phases, "Probe", 0, 1, 0);
            Check(phases, "Driver", 1, 0, 9);
            Check(phases, "Input", 0, 1, 0);
            Check(phases, "Delivery", 0, 1, 0);
            Check(phases, "Observer", 1, 0, 23);
        }

        [Fact]
        public void SkipsWithoutReadingAndFlushesOncePerBatchAndOnWindowChange()
        {
            var selected = new List<int>();
            for (int i = 1; selected.Count < 9 && i <= 200; ++i)
            {
                var sample = growth.Next(i, 42, 10, 8);
                if (sample == null) continue;
                selected.Add(i);
                sample.Mark(GrowthPhase.Context);
                heap += 12;
                sample.Mark(GrowthPhase.None);
            }
            Assert.Equal(9, selected.Count);
            Assert.Equal(18, reads);
            var first = Assert.Single(rows);
            Assert.Equal("managed-growth", first.GetProperty("kind").GetString());
            Assert.Equal(8, first.GetProperty("sampledFrames").GetInt32());
            Assert.Equal(selected[0], first.GetProperty("firstFrame").GetInt32());
            Assert.Equal(selected[7], first.GetProperty("lastFrame").GetInt32());
            Check(first.GetProperty("phases"), "Context", 8, 0, 96);
            growth.Next(201, 43, 10, 8);
            Assert.Equal(2, rows.Count);
            Assert.Equal(42, rows[1].GetProperty("window").GetInt32());
            Check(rows[1].GetProperty("phases"), "Context", 1, 0, 12);
        }

        [Theory]
        [InlineData(4)]
        [InlineData(29)]
        [InlineData(30)]
        public void StrideVariesWithinBoundsAndSamplesDifferentPeriodicOffsets(int stride)
        {
            var offsets = new HashSet<int>();
            int last = 0;
            for (int i = 1; i <= stride * 80; i++)
            {
                if (growth.Next(i, 0, stride, 512) == null) continue;
                if (last > 0) Assert.InRange(i - last, (stride + 1)/2, 3*stride/2);
                last = i;
                offsets.Add(i % 4);
                growth.Mark(GrowthPhase.Driver);
                growth.Mark(GrowthPhase.None);
            }
            Assert.Equal(4, offsets.Count);
        }

        [Fact]
        public void MissingEndCannotBridgeUpdatesOrLeakIntoNextWindow()
        {
            growth.Next(5, 2, 4, 8);
            growth.Mark(GrowthPhase.Probe);
            heap += 2;
            growth.Mark(GrowthPhase.GameTail);
            heap += 1000;
            Assert.Null(growth.Next(6, 2, 4, 8));
            for (int i = 7; i < 15; ++i)
            {
                if (growth.Next(i, 3, 4, 8) == null) continue;
                growth.Mark(GrowthPhase.Driver);
                heap += 5;
                growth.Mark(GrowthPhase.None);
                break;
            }
            growth.Flush();
            growth.Flush();
            Assert.Equal(2, rows.Count);
            Assert.Equal(1, rows[0].GetProperty("incomplete").GetInt32());
            Check(rows[0].GetProperty("phases"), "Probe", 1, 0, 2);
            Assert.False(rows[0].GetProperty("phases").TryGetProperty("GameTail", out _));
            Assert.Equal(3, rows[1].GetProperty("window").GetInt32());
            Check(rows[1].GetProperty("phases"), "Driver", 1, 0, 5);
        }

        [Fact]
        public void CounterFailureIsContainedAndStopsFurtherReads()
        {
            growth.Next(1, 1, 4, 8);
            fail = true;
            growth.Mark(GrowthPhase.Input);
            growth.Mark(GrowthPhase.Driver);
            Assert.IsType<NotSupportedException>(growth.Failure);
            Assert.Null(growth.Next(2, 2, 10, 8));
            Assert.Equal(1, reads);
        }

        [Fact]
        public void StrideChangeFlushesOldCountersAndRebasesBeforeInput()
        {
            growth.Next(1, 10, 30, 8);
            heap = 200;
            growth.Mark(GrowthPhase.Input);
            heap -= 20;
            growth.Mark(GrowthPhase.None);
            Assert.Same(growth, growth.Next(2, 10, 12, 8));
            heap = 9000;
            growth.Mark(GrowthPhase.VirtualHands);
            heap += 35;
            growth.Mark(GrowthPhase.Delivery);
            heap += 3;
            growth.Mark(GrowthPhase.None);
            growth.Flush();
            Assert.Equal(2, rows.Count);
            Assert.Equal(30, rows[0].GetProperty("stride").GetInt32());
            var first = rows[0].GetProperty("phases");
            Check(first, "Input", 1, 0, -20);
            Assert.Equal(-20, first.GetProperty("Input").GetProperty("maxBytes").GetInt64());
            Assert.Equal(12, rows[1].GetProperty("stride").GetInt32());
            var second = rows[1].GetProperty("phases");
            Assert.False(second.TryGetProperty("Input", out _));
            Check(second, "VirtualHands", 1, 0, 35);
            Check(second, "Delivery", 1, 0, 3);
        }

        [Fact]
        public void SamplingAndSkippingAllocateNothingBetweenReports()
        {
            void Run(int start)
            {
                for (int i = start; i < start + 500; i++)
                {
                    var sample = growth.Next(i, 2, 4, 1024);
                    sample?.Mark(GrowthPhase.Input);
                    sample?.Mark(GrowthPhase.Delivery);
                    sample?.Mark(GrowthPhase.None);
                }
            }
            Run(1);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Run(501);
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, delta);
            Assert.Empty(rows);
        }
    }
}
