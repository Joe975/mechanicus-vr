using System;
using MechanicusVr.Core;
using Xunit;

public class EyeRigTests
{
    static void Near(float expected, float actual, float tol = 1e-4f) => Assert.InRange(actual, expected - tol, expected + tol);

    [Theory]
    [InlineData("", HeadPath.None)]
    [InlineData("none", HeadPath.None)]
    [InlineData(" Hold ", HeadPath.Hold)]
    [InlineData("YAW", HeadPath.Yaw)]
    [InlineData("sway", HeadPath.Sway)]
    public void ParsesHeadPaths(string text, HeadPath expected)
    {
        Assert.True(ScriptedHead.TryParse(text, out var p));
        Assert.Equal(expected, p);
    }

    [Fact]
    public void RejectsUnknownHeadPath() => Assert.False(ScriptedHead.TryParse("spin", out _));

    [Fact]
    public void CaptureMotionStartsAtTheSamePhaseAfterAnyLoadingTime()
    {
        var clock = new HeadPathClock();
        clock.Step(HeadPath.Hold,217.38f);
        Near(0,clock.Step(HeadPath.Yaw,.02f));
        Near(2.25f,clock.Step(HeadPath.Yaw,2.25f));
        Near(6.75f,clock.Step(HeadPath.Yaw,4.50f));
        clock.Step(HeadPath.Hold,8.7f);
        Near(0,clock.Step(HeadPath.Yaw,.01f));
        Near(0,clock.Step(HeadPath.Sway,.01f));
    }

    [Fact]
    public void HoldIsStillAndYawTurnsAboutUp()
    {
        ScriptedHead.Pose(HeadPath.Hold, 0.3f, 15, 0.1f, 2, out var p0, out var r0);
        ScriptedHead.Pose(HeadPath.Hold, 1.7f, 15, 0.1f, 2, out var p1, out var r1);
        Assert.Equal(p0, p1);
        Assert.Equal(r0, r1);
        ScriptedHead.Pose(HeadPath.Yaw, 0.5f, 15, 0.1f, 2, out var p, out var r);   // quarter cycle: full +15 degrees
        Assert.Equal(Vec3.Zero, p);
        var fwd = r * Vec3.Forward;
        Near((float)Math.Sin(15 * Math.PI / 180), fwd.X);
        Near(0f, fwd.Y);
        ScriptedHead.Pose(HeadPath.Sway, 1.5f, 15, 0.1f, 2, out var ps, out _);    // three quarters: -0.1 m
        Near(-0.1f, ps.X);
    }

    [Fact]
    public void ReheadKeepsTheEyeOffsetInTheHeadFrame()
    {
        // Tracked head at (0,1,0) turned 90 degrees right; left eye 3 cm to the head's left.
        var headRot = Quat.AxisAngle(Vec3.Up, (float)(Math.PI / 2));
        var head = new Vec3(0, 1, 0);
        var eye = head + headRot * new Vec3(-0.03f, 0, 0);
        EyeRig.Rehead(eye, headRot, head, headRot, Vec3.Zero, Quat.Identity, out var p, out var r);
        Near(-0.03f, p.X); Near(0f, p.Y); Near(0f, p.Z);
        var fwd = r * Vec3.Forward;
        Near(1f, fwd.Z);
    }

    [Fact]
    public void WorldScalesTheEyeOffsetAndFollowsTheAnchor()
    {
        var anchorRot = Quat.AxisAngle(Vec3.Right, (float)(Math.PI / 4));   // pitched down 45 degrees
        var anchor = new Vec3(5, 20, -3);
        EyeRig.World(anchor, anchorRot, 10f, new Vec3(0.032f, 0, 0), Quat.Identity, out var p, out var r);
        Near(5.32f, p.X); Near(20f, p.Y); Near(-3f, p.Z);
        var fwd = r * Vec3.Forward;
        Near(-(float)Math.Sqrt(0.5), fwd.Y);    // looks down with the anchor
        // Interpupillary distance scales with the world: 64 mm at 10 units per metre is 0.64 units.
        EyeRig.World(anchor, anchorRot, 10f, new Vec3(-0.032f, 0, 0), Quat.Identity, out var q, out _);
        Near(0.64f, (p - q).Length);
    }

    [Fact]
    public void UnitsPerMetrePrefersAFixedValueThenTheViewDistance()
    {
        Assert.Equal(7f, EyeRig.UnitsPerMetre(7f, 30f, 1.5f));
        Assert.Equal(20f, EyeRig.UnitsPerMetre(0f, 30f, 1.5f));
        Assert.Equal(1f, EyeRig.UnitsPerMetre(0f, 0f, 1.5f));
        Assert.Equal(1f, EyeRig.UnitsPerMetre(0f, 30f, 0f));
    }

    [Fact]
    public void HeadIsTheEyeMidpoint()
    {
        EyeRig.Head(new Vec3(-0.03f, 1, 0), new Vec3(0.03f, 1, 0), Quat.Identity, out var p, out var r);
        Assert.Equal(new Vec3(0, 1, 0), p);
        Assert.Equal(Quat.Identity, r);
    }

    [Fact]
    public void FrameGateIsIdleOnlyWhenTheRenderThreadCaughtUp()
    {
        var g = new FrameGate();
        Assert.True(g.Idle);
        g.Issue();
        Assert.False(g.Idle);
        g.Reach();
        Assert.True(g.Idle);
    }
}
