using System;
using MechanicusVr.Core;
using Xunit;

public class BoardRaycastTests
{
    // Fake both transports. A full result omits the nearest contact, and
    // deliberately leaves old entries in the buffer on shorter queries.
    sealed class Query : BoardRaycast<int>
    {
        public int TypedCalls, ReflectedCalls, Refusals, LastRay;
        public bool FailRead, FailCast;
        public Array LastBuffer;
        public Query() : base(typeof(BoardHit)) { }

        protected override int Fill(int ray, Array buffer, bool typed)
        {
            LastBuffer = buffer;
            LastRay = ray;
            if (typed) TypedCalls++;
            else ReflectedCalls++;
            if (typed && FailCast) throw new MissingMethodException();
            if (ray == 0) return 0;
            var hits = (BoardHit[])buffer;
            hits[0] = new BoardHit(Vec3.Up, 3, 4, -5);
            if (buffer.Length == 16) return buffer.Length;
            hits[1] = new BoardHit(Vec3.Zero, 1, 2, 0);
            return 2;
        }

        protected override BoardHits Collect(Array buffer, int count, bool through, bool typed)
        {
            var hits = new BoardHits();
            for (int i = 0; i < count; i++)
            {
                hits.Add(((BoardHit[])buffer)[i], false, through && i == 0);
                if (typed && FailRead) throw new InvalidCastException();
            }
            return hits;
        }

        protected override void Refused(Exception error) { Refusals++; }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SaturationRecastsAndDoesNotReuseContactsOrRetryRejections(bool typed)
    {
        var q = new Query();
        var hits = q.Cast(42, false, typed);
        Assert.Equal(2, q.TypedCalls + q.ReflectedCalls);
        Assert.Equal(2, hits.Nearest.Collider);
        Assert.Equal("unit-behind-ground", hits.Rejection(true));
        var grown = q.LastBuffer;
        var next = q.Cast(42, true, typed);
        Assert.Equal(2, next.Native.Collider);
        Assert.Equal(-5, next.Ignored.Unit);
        Assert.False(q.Cast(0, false, typed).Nearest.Valid);
        Assert.Same(grown, q.LastBuffer);
        Assert.Equal(typed ? 4 : 0, q.TypedCalls);
        Assert.Equal(typed ? 0 : 4, q.ReflectedCalls);
        Assert.Equal(0, q.Refusals);
    }

    [Fact]
    public void WarmQueryLoopKeepsTheBufferWithoutManagedAllocations()
    {
        var q = new Query();
        for (int i = 0; i < 1000; i++) q.Cast(42, true, true);
        int sum = 0;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) sum += q.Cast(42, true, true).Native.Collider;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(2000, sum);
        Assert.Equal(0L, bytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FaultRetriesSameRayThroughReflectionAndStaysOffUntilToggled(bool failRead)
    {
        var q = new Query { FailRead = failRead, FailCast = !failRead };
        var result = q.Cast(123, true, true);
        Assert.Equal(123, q.LastRay);
        Assert.Equal(2, result.Native.Collider);
        Assert.Equal(-5, result.Ignored.Unit);
        Assert.True(q.TypedRefused);
        Assert.True(q.ReflectedCalls > 0);
        Assert.Equal(1, q.Refusals);
        int calls = q.TypedCalls;
        q.FailRead = q.FailCast = false;
        q.Cast(23, false, true);
        Assert.Equal(calls, q.TypedCalls);
        q.Cast(23, false, false);
        q.Cast(23, false, true);
        Assert.False(q.TypedRefused);
        Assert.Equal(calls + 1, q.TypedCalls);
        Assert.Equal(1, q.Refusals);
    }
}
