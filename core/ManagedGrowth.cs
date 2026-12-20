using System;

namespace MechanicusVr.Core
{
    // Each marker closes the previous interval and starts the next. These are
    // exclusive main-thread boundaries, but the heap includes all threads.
    internal enum GrowthPhase
    {
        None, Probe, Context, Driver, XrUpdate, Input, VirtualHands, Delivery, Observer, GameTail,
        XrFrame, StereoSetup, PanelCapture, HudPrep, UiCamera, LabelCamera, StereoDraw, EyeCamera, Count
    }

    internal sealed class ManagedGrowth
    {
        struct Counter
        {
            public int Accepted, Rejected;
            public long Bytes, MaxBytes;

            public void Add(long delta, bool valid)
            {
                if (!valid) { Rejected++; return; }
                if (Accepted == 0 || delta > MaxBytes) MaxBytes = delta;
                Accepted++;
                Bytes += delta;
            }
        }

        readonly Counter[] counters = new Counter[(int)GrowthPhase.Count];
        readonly Action<JsonLine> emit;
        readonly Func<long> memory;
        readonly Func<int> collections;
        int window, stride, remaining, samples, first, last, incomplete;
        uint random = 0x429b31af;
        bool sampling;
        GrowthPhase current;
        long previousBytes;
        int previousGc;
        bool previousStable;
        public Exception Failure { get; private set; }

        public ManagedGrowth(Action<JsonLine> emit)
            : this(emit, () => GC.GetTotalMemory(false), () => GC.CollectionCount(0)) { }

        internal ManagedGrowth(Action<JsonLine> emit, Func<long> memory, Func<int> collections)
        {
            this.emit = emit;
            this.memory = memory;
            this.collections = collections;
        }

        // Called once per enabled Update. Never carry an open interval over
        // a skipped end-of-frame callback, a report, or a window boundary.
        public ManagedGrowth Next(int frame, int tag, int meanStride, int batch)
        {
            if (Failure != null) return null;
            Cancel();
            if (window != tag || stride != meanStride || samples >= batch) Flush();
            window = tag;
            if (stride != meanStride) { stride = meanStride; remaining = 0; }
            if (--remaining > 0) return null;

            // Deterministic jitter around the configured mean. Keep the sequence
            // across reports and never advance the game's random generator.
            random ^= random << 13;
            random ^= random >> 17;
            random ^= random << 5;
            remaining = (stride + 1) / 2 + (int)(random % (uint)(stride | 1));
            if (samples++ == 0) first = frame;
            last = frame;
            sampling = true;
            return this;
        }

        public void Mark(GrowthPhase next)
        {
            if (!sampling) return;
            try
            {
                // One read serves both adjacent intervals. A collection during
                // that read invalidates both, even when the delta is positive.
                int before = collections();
                long bytes = memory();
                int gc = collections();
                bool stable = before == gc;
                if (current != GrowthPhase.None)
                    counters[(int)current].Add(bytes - previousBytes, previousStable && stable && previousGc == before);
                previousStable = stable;
                previousBytes = bytes;
                previousGc = gc;
                current = next;
                sampling = next != GrowthPhase.None;
            }
            catch (Exception e)
            {
                Failure = e;
                Cancel();
            }
        }

        public void Cancel()
        {
            if (sampling) incomplete++;
            sampling = false;
            current = GrowthPhase.None;
        }

        // Formatting and I/O only between samples, never inside Mark.
        public void Flush()
        {
            Cancel();
            if (samples == 0) return;
            var phases = new JsonLine();
            for (int i = 1; i < counters.Length; i++)
            {
                var c = counters[i];
                if (c.Accepted + c.Rejected == 0) continue;
                var row = new JsonLine().Int("accepted", c.Accepted).Int("rejectedGC", c.Rejected)
                    .Int("bytes", c.Bytes);
                if (c.Accepted > 0) row.Int("maxBytes", c.MaxBytes);
                phases.Obj(((GrowthPhase)i).ToString(), row);
            }
            emit(new JsonLine().Str("kind", "managed-growth").Int("window", window)
                .Int("stride", stride).Int("firstFrame", first).Int("lastFrame", last)
                .Int("sampledFrames", samples).Int("incomplete", incomplete).Obj("phases", phases));
            Array.Clear(counters, 0, counters.Length);
            samples = incomplete = 0;
        }
    }
}
