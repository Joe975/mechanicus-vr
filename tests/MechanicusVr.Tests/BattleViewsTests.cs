using System;
using System.IO;
using System.Runtime.CompilerServices;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

// Use the real XrSession.LocateViews marshalling with a managed delegate.
// No loader, headset, game or native frame commands are involved.
public sealed unsafe class BattleViewsTests
{
    const long Display = 5678901234567L;
    readonly XrSession session = (XrSession)RuntimeHelpers.GetUninitializedObject(typeof(XrSession));
    readonly XrView[] views = new XrView[2];
    readonly XrView[] supplied = { Eye(-.03f), Eye(.03f) };
    readonly BattleViews refresh = new BattleViews();
    readonly FrameTrace trace = new FrameTrace();
    readonly Vec3[] pos = new Vec3[2];
    readonly Quat[] rot = new Quat[2];
    bool tracked = true;
    long lastTime;
    ulong flags = XrInput.TrackedPose;
    uint count = 2;
    int writes = 2, calls;

    static XrView Eye(float x) => new XrView
    {
        Type = XrT.View,
        Pose = new XrPosef { Px = x, Qw = 1 },
        Fov = new XrFovf { AngleLeft = -.8f, AngleRight = .8f, AngleUp = .77f, AngleDown = -.75f }
    };

    public BattleViewsTests()
    {
        var api = (OpenXrApi)RuntimeHelpers.GetUninitializedObject(typeof(OpenXrApi));
        typeof(XrSession).GetField(nameof(XrSession.Api)).SetValue(session, api);
        api.LocateViews = (_, info, state, _, n, output) =>
        {
            calls++;
            lastTime = info->DisplayTime;
            *n = count;
            state->ViewStateFlags = flags;
            for (int i = 0; i < writes; i++) output[i] = supplied[i];
            return XrResults.Success;
        };
        trace.Start(1, 2, 1, 2, 3);
        Assert.True(session.LocateViews(Display, views));
        Assert.Equal(Display, lastTime);
    }

    BattleRefreshResult Refresh() => refresh.Refresh(session, Display, views, trace, ref tracked);

    long[] Finish()
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        Assert.True(trace.Finish(writer));
        var data = new long[(int)bytes.Length / sizeof(long)];
        Buffer.BlockCopy(bytes.ToArray(), 0, data, 0, (int)bytes.Length);
        return data;
    }

    [Fact]
    public void OnlyRequestedTrackedFramesWithoutQueuedBeginAreEligible()
    {
        Assert.True(BattleViews.Eligible(true, true, false, true, true));
        Assert.False(BattleViews.Eligible(false, true, false, true, true));
        Assert.False(BattleViews.Eligible(true, false, false, true, true));
        Assert.False(BattleViews.Eligible(true, true, true, true, true));
        Assert.False(BattleViews.Eligible(true, true, false, false, true));
        Assert.False(BattleViews.Eligible(true, true, false, true, false));
    }

    [Fact]
    public void BothEyesUseNewPoseAndFovAtOriginalDisplayTime()
    {
        ViewPoses.Apply(views, pos, rot, false, default, default);
        EyeRig.Head(pos[0], pos[1], rot[0], out var placed, out _);
        supplied[0].Pose.Pz = -.5f;
        supplied[1].Pose.Pz = -.5f;
        supplied[0].Fov.AngleLeft = -.95f;
        supplied[1].Fov.AngleUp = .9f;
        trace.Mark(Phase.Captured);
        Assert.Equal(BattleRefreshResult.Accepted, Refresh());
        Assert.Equal(2, calls);
        Assert.Equal(Display, lastTime);
        Assert.True(tracked);
        ViewPoses.Apply(views, pos, rot, false, default, default);
        Assert.Equal(0f, placed.Z);
        for (int e = 0; e < 2; e++)
        {
            Assert.Equal(.5f, pos[e].Z);
            Assert.Equal(supplied[e], ViewPoses.Layer(views[e], pos[e], rot[e]));
        }
        var row = Finish();
        Assert.True(row[(int)Phase.Captured] <= row[(int)Phase.RefreshCall]);
        Assert.True(row[(int)Phase.RefreshCall] <= row[(int)Phase.RefreshDone]);
        Assert.Equal(3, row[(int)Phase.RefreshResult]);
        Assert.Equal(1, row[(int)Phase.RefreshChanged]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyRawPoseChangesCountEvenForScriptedEyes(bool rotateRight)
    {
        tracked = false; // Scripted head, real tracked offsets.
        ScriptedHead.Pose(HeadPath.Yaw, .5f, 25, .1f, 2, out var target, out var face);
        face = face * Quat.AxisAngle(Vec3.Right, .25f);
        ViewPoses.Apply(views, pos, rot, true, target, face);
        supplied[1].Fov.AngleRight = .94f;
        if (rotateRight) { supplied[1].Pose.Qy = .6f; supplied[1].Pose.Qw = .8f; }
        Assert.Equal(BattleRefreshResult.Accepted, Refresh());
        Assert.False(tracked);
        ViewPoses.Apply(views, pos, rot, true, target, face);
        var layer = ViewPoses.Layer(views[1], pos[1], rot[1]);
        Assert.Equal(.94f, layer.Fov.AngleRight);
        Assert.Equal(rot[1], XrSpace.ToUnity(layer.Pose.Qx, layer.Pose.Qy, layer.Pose.Qz, layer.Pose.Qw));
        Assert.Equal(rotateRight ? 1L : 0L, Finish()[(int)Phase.RefreshChanged]);
    }

    [Fact]
    public void IdenticalTrackedPairStillCountsAsAnAcceptedLocate()
    {
        Assert.True(BattleViews.ValidPair(views));
        Assert.Equal(BattleRefreshResult.Accepted, Refresh());
        var row = Finish();
        Assert.Equal(3, row[(int)Phase.RefreshResult]);
        Assert.Equal(0, row[(int)Phase.RefreshChanged]);
        views[1].Pose.Px = float.PositiveInfinity;
        Assert.False(BattleViews.ValidPair(views));
    }

    [Fact]
    public void ScriptKeepsTargetAndUsesFreshEyeOffsets()
    {
        var target = new Vec3(1, 2, 3);
        var face = Quat.AxisAngle(Vec3.Up, .5f);
        ViewPoses.Apply(views, pos, rot, true, target, face);
        supplied[0] = Eye(.16f);
        supplied[1] = Eye(.24f);
        Assert.Equal(BattleRefreshResult.Accepted, Refresh());
        ViewPoses.Apply(views, pos, rot, true, target, face);
        Assert.True((pos[0] - (target - face * Vec3.Right * .04f)).Length < 1e-6f);
        Assert.True((pos[1] - (target + face * Vec3.Right * .04f)).Length < 1e-6f);
    }

    [Theory]
    [InlineData("inferred")]
    [InlineData("invalid")]
    [InlineData("count")]
    [InlineData("partial")]
    [InlineData("nan")]
    [InlineData("rotation")]
    [InlineData("fov")]
    public void RejectEntirePairAndBlockPhysicalInput(string fault)
    {
        // Prime the scratch pair so a missing write cannot borrow an old eye.
        Assert.Equal(BattleRefreshResult.Accepted, Refresh());
        trace.Start(2, 2, 1, 2, 3);
        var original = (XrView[])views.Clone();
        supplied[0].Pose.Py = 2;
        switch (fault)
        {
            case "inferred": flags = XrInput.ValidPose; break;
            case "invalid": flags = 0; break;
            case "count": count = 1; break;
            case "partial": writes = 1; break;
            case "nan": supplied[1].Pose.Pz = float.NaN; break;
            case "rotation": supplied[1].Pose.Qw = 0; break;
            case "fov": supplied[1].Fov.AngleUp = -1; break;
        }
        var expected = fault == "inferred" ? BattleRefreshResult.Untracked : BattleRefreshResult.Invalid;
        Assert.Equal(expected, Refresh());
        Assert.Equal(original, views);
        Assert.False(tracked);
        Assert.Equal(ControlBlock.Tracking, ControlGate.Check(true, true, true, tracked, true, false, false));
        var row = Finish();
        Assert.Equal((long)expected, row[(int)Phase.RefreshResult]);
        Assert.Equal(0, row[(int)Phase.RefreshChanged]);
    }

    [Fact]
    public void RefreshAndTransformsAllocateNothingAfterWarmup()
    {
        void Step()
        {
            Refresh();
            ViewPoses.Apply(views, pos, rot, true, Vec3.Zero, Quat.Identity);
            ViewPoses.Layer(views[0], pos[0], rot[0]);
        }
        for (int i = 0; i < 32; i++) Step();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++) Step();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
