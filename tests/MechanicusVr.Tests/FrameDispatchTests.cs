using System;
using System.Collections.Generic;
using System.IO;
using MechanicusVr.Core;
using Xunit;

public class FrameDispatchTests : IFrameCommands
{
    readonly List<string> log = new();
    string failure;

    void Step(string name)
    {
        log.Add(name);
        if (failure == name) throw new Exception(name);
    }

    void IFrameCommands.Begin() => Step("begin");
    void IFrameCommands.Copy() => Step("copy");
    void IFrameCommands.End(bool layer) => Step(layer ? "end" : "empty");

    [Fact]
    public void DeadlineLatchesUntilDisabledAndDoesNotMarkIdleFramesEarly()
    {
        var trial = new EarlyBeginTrial();
        Assert.False(trial.Select(false, true));
        Assert.False(trial.Select(true, false));
        Assert.True(trial.Select(true, true));
        trial.Timeout();
        Assert.False(trial.Select(true, true));
        Assert.False(trial.Select(true, false));
        Assert.False(trial.Select(true, true));
        Assert.False(trial.Select(false, true));
        Assert.True(trial.Select(true, true));
        foreach (float limit in new[] { float.NaN, float.PositiveInfinity, -1, 0, 100000 })
            Assert.InRange(EarlyBeginTrial.Budget(limit), 1, 30);
        Assert.Equal(12, EarlyBeginTrial.Budget(12));
    }

    [Fact]
    public void FirstSubmissionCanOutliveUpdateTimeoutWithoutReplacingItsTicket()
    {
        var f = new FrameDispatch(this);
        var startup = new FirstSubmission();
        f.Reset();
        startup.Reset();
        Assert.False(startup.Pending);
        f.Open(false);
        Assert.True(f.Prepare());
        int first = f.Seal(true);
        startup.Issued(1000, 5000);
        Assert.False(startup.Ready(f.Gate.Idle, 1501, 1000, 5000));
        Assert.True(startup.Pending);
        Assert.Equal(1, startup.Deferred);
        Assert.Throws<InvalidOperationException>(() => f.Open(false));
        f.Callback(first);
        // Even if Update itself was stalled, an already completed callback wins.
        Assert.True(startup.Ready(f.Gate.Idle, 7000, 1000, 5000));
        Assert.False(startup.Pending);
        Assert.Equal(new[] { "begin", "copy", "end" }, log);
        f.Open(false);
        int second = f.Seal(false);
        startup.Issued(7001, 5000);
        Assert.False(startup.Pending);
        Assert.True(f.NeedsInputWait(false));
        f.Callback(second);
        Assert.True(f.Gate.Idle);
    }

    [Fact]
    public void FirstSubmissionTimeoutIsBoundedAndRearmsOnlyAfterRestart()
    {
        var s = new FirstSubmission();
        s.Reset();
        Assert.True(s.Armed);
        s.Issued(100, 0);
        Assert.False(s.Armed);
        Assert.False(s.Pending);
        s.Issued(200, 5000);
        Assert.False(s.Pending);
        s.Reset();
        s.Issued(999, 2500);
        Assert.False(s.Ready(false, 5998, 2000, 2500));
        Assert.Throws<TimeoutException>(() => s.Ready(false, 5999, 2000, 2500));
        Assert.True(s.Pending);
        s.Reset();
        Assert.True(s.Armed);
        Assert.Equal(0, s.Deferred);
        s.Issued(0, float.NaN);
        Assert.Throws<TimeoutException>(() => s.Ready(false, 60001, 1000, float.PositiveInfinity));
        Assert.True(s.Ready(true, 60002, 1000, 5000));
    }

    [Fact]
    public void RestartCannotRetireAnotherSessionsGate()
    {
        var f = new FrameDispatch(this);
        int begin = f.Open(true);
        Assert.Throws<InvalidOperationException>(f.Reset);
        Assert.Throws<InvalidOperationException>(() => f.Seal(true));
        int end = f.Seal(false);
        Assert.Throws<InvalidOperationException>(f.Reset);
        f.Callback(begin);
        Assert.Throws<InvalidOperationException>(f.Reset);
        f.Callback(end);
        f.Reset();
        var later = new FrameDispatch(this);
        int next = later.Open(true);
        later.Callback(begin);
        later.Callback(end);
        Assert.False(later.BeginFinished);
        Assert.False(later.Gate.Idle);
        later.Callback(next);
        later.Callback(later.Seal(false));
        Assert.Equal(new[] { "begin", "empty", "begin", "empty" }, log);
    }

    [Fact]
    public void TraceCanReopenOnlyMatchingCompleteRecords()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        FrameTrace.Header(writer);
        var trace = new FrameTrace();
        trace.Start(1, 1, 1, 1, 1);
        trace.Finish(writer);
        long length = stream.Length;
        FrameTrace.Header(writer);
        Assert.Equal(length, stream.Position);
        writer.Write((byte)1);
        Assert.Throws<InvalidDataException>(() => FrameTrace.Header(writer));
        stream.SetLength(length);
        stream.Position = 0;
        writer.Write((byte)0);
        Assert.Throws<InvalidDataException>(() => FrameTrace.Header(writer));
    }

    [Fact]
    public void QueuedBeginRunsWhileTheGameThreadPreparesItsEyes()
    {
        var frame = new FrameDispatch(this);
        Assert.Throws<InvalidOperationException>(() => frame.QueueBegin());
        frame.Open(false);
        Assert.Throws<InvalidOperationException>(() => frame.QueueBegin());
        Assert.True(frame.Prepare());
        Step("locate");
        int ticket = frame.QueueBegin();
        Assert.False(frame.BeginFinished);
        frame.Callback(ticket);
        Assert.True(frame.BeginFinished);
        Assert.True(frame.Gate.Preparing);
        Assert.Throws<InvalidOperationException>(() => frame.QueueBegin());
        Step("draw");
        int submit = frame.Seal(true);
        frame.Callback(ticket);
        frame.Callback(submit);
        Assert.True(frame.Gate.Idle);
        Assert.Equal(new[] { "locate", "begin", "draw", "copy", "end" }, log);
    }

    [Theory]
    [InlineData(false, true, "begin,copy,end")]
    [InlineData(true, true, "begin,copy,end")]
    [InlineData(true, false, "begin,empty")]
    public void EitherCallbackCanDeliverTheQueuedBeginOnce(bool first, bool layer, string expected)
    {
        var f = new FrameDispatch(this);
        f.Open(false);
        Assert.True(f.Prepare());
        int ticket = f.QueueBegin();
        Assert.Throws<InvalidOperationException>(() => f.QueueBegin());
        int submit = f.Seal(layer);
        if (first) f.Callback(ticket);
        f.Callback(submit);
        f.Open(false);
        f.Callback(ticket);
        f.Callback(submit);
        Assert.False(f.BeginFinished);
        Assert.Equal(expected, string.Join(",",log));
        f.Callback(f.Seal(false));
        Assert.True(f.Gate.Idle);
    }

    [Fact]
    public void FailedQueuedBeginCannotCopyOrEndAndCannotQueueAgainInEarlyMode()
    {
        var f = new FrameDispatch(this);
        f.Open(false);
        Assert.True(f.Prepare());
        failure = "begin";
        f.Callback(f.QueueBegin());
        f.Callback(f.Seal(true));
        Assert.True(f.Gate.Idle);
        Assert.Contains("begin",f.Error);
        Assert.Equal(new[]{"begin"},log);
        failure = null;
        f.Reset();
        f.Callback(f.Open(true));
        Assert.True(f.Prepare());
        Assert.Throws<InvalidOperationException>(() => f.QueueBegin());
        f.Callback(f.Seal(false));
        Assert.True(f.Gate.Idle);
    }

    [Fact]
    public void EarlyBeginHoldsOneGateAcrossPreparationAndFinalCopy()
    {
        var f = new FrameDispatch(this);
        var g = f.Gate;
        var pair = new EyeTextures(_ => {}, _ => {});
        void Set() => pair.Set(g, (IntPtr)1, (IntPtr)2);
        int begin = f.Open(true);
        Assert.False(g.Idle);
        Assert.Throws<InvalidOperationException>(Set);
        Assert.False(f.BeginFinished);
        f.Callback(begin);
        Assert.True(f.BeginFinished);
        Assert.False(g.Idle);
        Assert.Throws<InvalidOperationException>(() => f.Open(false));
        Assert.True(f.Prepare());
        Step("locate");
        Set();
        int submit = f.Seal(true);
        Assert.Throws<InvalidOperationException>(Set);
        Assert.Equal(1, pair.Generation);
        Assert.Equal(1, g.Issued);
        Assert.Equal(0, g.Reached);
        f.Callback(begin);
        f.Callback(submit);
        f.Callback(submit);
        Assert.True(g.Idle);
        Assert.Equal(1, g.Reached);
        Assert.Equal(new[] { "begin", "locate", "copy", "end" }, log);
    }

    [Fact]
    public void DeferredBeginTimesOutAndDrainsEmptyBeforeLateMode()
    {
        var f = new FrameDispatch(this);
        int begin = f.Open(true);
        long now = 50;
        Assert.False(f.AwaitBegin(50, 16, () => now, () => ++now));
        Assert.Equal(66, now);
        Assert.False(f.Prepare());
        int submit = f.Seal(false);
        Assert.False(f.Gate.Idle);
        f.Callback(begin);
        Assert.False(f.Gate.Idle);
        f.Callback(submit);
        Assert.True(f.Gate.Idle);
        Assert.Equal(0, f.Open(false));
        f.Callback(begin);
        f.Callback(submit);
        Assert.False(f.Gate.Idle);
        Assert.True(f.Prepare());
        Step("locate");
        f.Callback(f.Seal(true));
        Assert.Equal(new[] { "begin", "empty", "locate", "begin", "copy", "end" }, log);
    }

    [Fact]
    public void YieldUntilBeginCompletesAndKeepGateUntilSubmit()
    {
        var f = new FrameDispatch(this);
        int begin = f.Open(true);
        long now = 100;
        Assert.True(f.AwaitBegin(now, 16, () => now, () =>
        {
            if (++now == 110) f.Callback(begin);
        }));
        Assert.Equal(110, now);
        Assert.True(f.Prepare());
        Assert.False(f.Gate.Idle);
        f.Callback(f.Seal(true));
        Assert.Equal(new[] { "begin", "copy", "end" }, log);
    }

    [Fact]
    public void MissingEarlyEventCannotBeginTwiceOrCopy()
    {
        var f = new FrameDispatch(this);
        int begin = f.Open(true);
        f.Callback(f.Seal(false));
        f.Callback(begin);
        Assert.True(f.Gate.Idle);
        Assert.Equal(new[] { "begin", "empty" }, log);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreparationFailureOrNoLayerEndsEmpty(bool early)
    {
        var f = new FrameDispatch(this);
        int begin = f.Open(early);
        if (early) f.Callback(begin);
        Assert.True(f.Prepare());
        f.Callback(f.Seal(false));
        Assert.True(f.Gate.Idle);
        Assert.Null(f.Error);
        Assert.Equal(new[] { "begin", "empty" }, log);
    }

    [Theory]
    [InlineData(false, "begin", "begin")]
    [InlineData(true, "begin", "begin")]
    [InlineData(true, "copy", "begin copy empty")]
    [InlineData(false, "copy", "begin copy empty")]
    [InlineData(true, "end", "begin copy end")]
    public void FailuresRetireOnceAndNeverRepeatBeginOrEnd(bool early, string fail, string expected)
    {
        failure = fail;
        var f = new FrameDispatch(this);
        int begin = f.Open(early);
        if (early) f.Callback(begin);
        int submit = f.Seal(f.Prepare());
        f.Callback(submit);
        Assert.True(f.Gate.Idle);
        Assert.Contains(fail, f.Error);
        Assert.Equal(expected, string.Join(" ", log));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InputOverlapNeverOpensTheSubmissionGate(bool early)
    {
        var f = new FrameDispatch(this);
        int begin = f.Open(early);
        if (early) f.Callback(begin);
        Assert.True(f.Prepare());
        int submit = f.Seal(true);
        Assert.True(f.NeedsInputWait(false));
        Assert.False(f.NeedsInputWait(true));
        Assert.False(f.Gate.CanPrepare);
        Assert.Throws<InvalidOperationException>(() => f.Open(early));
        f.Callback(submit);
        Assert.False(f.NeedsInputWait(false));
        Assert.False(f.NeedsInputWait(true));
    }

    [Fact]
    public void InputOverlapMustObserveAnErrorEvenAfterRetirement()
    {
        failure = "begin";
        var f = new FrameDispatch(this);
        f.Callback(f.Open(true));
        Assert.True(f.NeedsInputWait(true));
        f.Callback(f.Seal(false));
        Assert.True(f.Gate.Idle);
        Assert.True(f.NeedsInputWait(true));
        Assert.True(f.NeedsInputWait(false));
    }
}
