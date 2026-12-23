using System;
using System.Collections.Generic;
using System.Linq;
using MechanicusVr.Core;
using Xunit;

static class Near
{
    public static void Eq(float expected, float actual, float tol = 1e-4f) =>
        Assert.True(Math.Abs(expected - actual) <= tol, $"expected {expected}, got {actual}");

    public static void Eq(Vec3 expected, Vec3 actual, float tol = 1e-4f)
    {
        Assert.True((expected - actual).Length <= tol, $"expected {expected}, got {actual}");
    }

    public static float Deg(float d) => d * (float)Math.PI / 180f;
}

public class XrSpaceTests
{
    static IEnumerable<Quat> SomeRotations()
    {
        var rng = new Random(7);
        for (int i = 0; i < 50; i++)
            yield return new Quat((float)rng.NextDouble() - .5f, (float)rng.NextDouble() - .5f,
                (float)rng.NextDouble() - .5f, (float)rng.NextDouble() - .5f).Normalized;
    }

    [Fact]
    public void OpenXrForwardIsUnityForward()
    {
        Near.Eq(Vec3.Forward, XrSpace.ToUnity(0, 0, -1));
        Near.Eq(new Vec3(0.3f, 1.2f, 2f), XrSpace.ToUnity(0.3f, 1.2f, -2f));
    }

    [Fact]
    public void ConvertingCommutesWithRotating()
    {
        // Rotate in OpenXR then convert == convert then rotate in Unity, for any pose.
        var v = new Vec3(0.2f, -0.7f, 1.3f);
        foreach (var q in SomeRotations())
        {
            var xrRotated = q * v;   // the Hamilton product is handedness-free algebra
            var expected = XrSpace.ToUnity(xrRotated.X, xrRotated.Y, xrRotated.Z);
            var uq = XrSpace.ToUnity(q.X, q.Y, q.Z, q.W);
            Near.Eq(expected, uq * XrSpace.ToUnity(v.X, v.Y, v.Z));
        }
    }

    [Fact]
    public void HeadTurnedLeftInOpenXrLooksLeftInUnity()
    {
        // +90 degrees about +Y in OpenXR (right-handed) turns -Z forward to -X (left).
        var xr = Quat.AxisAngle(Vec3.Up, Near.Deg(90));
        var unity = XrSpace.ToUnity(xr.X, xr.Y, xr.Z, xr.W);
        Near.Eq(new Vec3(-1, 0, 0), unity * Vec3.Forward);
    }

    [Fact]
    public void RoundTrip()
    {
        foreach (var q in SomeRotations())
        {
            var back = XrSpace.ToXr(XrSpace.ToUnity(q.X, q.Y, q.Z, q.W));
            Near.Eq(q.X, back.X); Near.Eq(q.W, back.W);
        }
        Near.Eq(new Vec3(1, 2, 3), XrSpace.ToXr(XrSpace.ToUnity(1, 2, 3)));
    }
}

public class ProjectionTests
{
    // Index-like asymmetric eye: wider outward than inward, a little more down than up.
    static readonly EyeFov IndexLeft = new EyeFov(Near.Deg(-54), Near.Deg(43), Near.Deg(51), Near.Deg(-55));

    static Vec3 EdgeDir(float tanX, float tanY) => new Vec3(tanX, tanY, -1);   // camera space looks down -Z

    [Fact]
    public void SymmetricNinetyDegreesIsIdentityScale()
    {
        var p = StereoMath.Projection(new EyeFov(Near.Deg(-45), Near.Deg(45), Near.Deg(45), Near.Deg(-45)), 0.1f, 100f);
        Near.Eq(1f, p.m00); Near.Eq(1f, p.m11); Near.Eq(0f, p.m02); Near.Eq(0f, p.m12); Near.Eq(-1f, p.m32);
    }

    [Fact]
    public void FrustumEdgesLandOnTheNdcEdges()
    {
        var f = IndexLeft;
        var p = StereoMath.Projection(f, 0.05f, 500f);
        float l = (float)Math.Tan(f.AngleLeft), r = (float)Math.Tan(f.AngleRight);
        float t = (float)Math.Tan(f.AngleUp), b = (float)Math.Tan(f.AngleDown);
        Near.Eq(-1f, p.MultiplyPoint(EdgeDir(l, 0) * 3).X);
        Near.Eq(1f, p.MultiplyPoint(EdgeDir(r, 0) * 3).X);
        Near.Eq(1f, p.MultiplyPoint(EdgeDir(0, t) * 3).Y);
        Near.Eq(-1f, p.MultiplyPoint(EdgeDir(0, b) * 3).Y);
    }

    [Fact]
    public void NearAndFarMapToMinusOneAndOne()
    {
        var p = StereoMath.Projection(IndexLeft, 0.05f, 500f);
        Near.Eq(-1f, p.MultiplyPoint(new Vec3(0, 0, -0.05f)).Z);
        Near.Eq(1f, p.MultiplyPoint(new Vec3(0, 0, -500f)).Z, 1e-3f);
        Assert.True(p.W(new Vec3(0, 0, -1)) > 0);
    }

    [Theory]
    [InlineData(0.1f, 0.1f)]
    [InlineData(0f, 10f)]
    [InlineData(-1f, 10f)]
    public void BadClipPlanesThrow(float near, float far) =>
        Assert.Throws<ArgumentException>(() => StereoMath.Projection(IndexLeft, near, far));

    [Fact]
    public void InvertedFovThrows() =>
        Assert.Throws<ArgumentException>(() => StereoMath.Projection(new EyeFov(0.5f, -0.5f, 0.5f, -0.5f), 0.1f, 10f));

    [Fact]
    public void UpsideDownSwapsUpAndDown()
    {
        var u = IndexLeft.UpsideDown;
        Assert.Equal(IndexLeft.AngleDown, u.AngleUp);
        Assert.Equal(IndexLeft.AngleUp, u.AngleDown);
        Assert.Equal(IndexLeft.AngleLeft, u.AngleLeft);
    }

    [Fact]
    public void UnionCoversBothEyes()
    {
        var right = new EyeFov(-IndexLeft.AngleRight, -IndexLeft.AngleLeft, IndexLeft.AngleUp, IndexLeft.AngleDown);
        var u = StereoMath.Union(IndexLeft, right);
        Assert.Equal(IndexLeft.AngleLeft, u.AngleLeft);
        Assert.Equal(right.AngleRight, u.AngleRight);
    }
}

public class WorldToCameraTests
{
    [Fact]
    public void PointAheadOfTheEyeIsOnMinusZ()
    {
        var eye = new Vec3(1, 2, 3);
        var v = StereoMath.WorldToCamera(eye, Quat.Identity);
        Near.Eq(new Vec3(0, 0, -1), v.MultiplyPoint(eye + Vec3.Forward));
        Near.Eq(new Vec3(1, 0, 0), v.MultiplyPoint(eye + Vec3.Right));
    }

    [Fact]
    public void YawedEyeSeesItsOwnForward()
    {
        var eye = new Vec3(-4, 1.5f, 2);
        var rot = Quat.AxisAngle(Vec3.Up, Near.Deg(90));   // Unity: +Z turns to +X
        var v = StereoMath.WorldToCamera(eye, rot);
        Near.Eq(new Vec3(0, 0, -2), v.MultiplyPoint(eye + new Vec3(2, 0, 0)));
        Near.Eq(new Vec3(1, 0, 0), v.MultiplyPoint(eye + new Vec3(0, 0, -1)));   // its right is world -Z
    }

    [Fact]
    public void ProjectedGazePointIsCentredForASymmetricEye()
    {
        var eye = new Vec3(0.032f, 1.2f, 0);
        var rot = Quat.AxisAngle(new Vec3(1, 0.3f, 0), Near.Deg(25));
        var view = StereoMath.WorldToCamera(eye, rot);
        var proj = StereoMath.Projection(new EyeFov(-0.8f, 0.8f, 0.8f, -0.8f), 0.05f, 100f);
        var ndc = (proj * view).MultiplyPoint(eye + rot * Vec3.Forward * 5f);
        Near.Eq(0f, ndc.X); Near.Eq(0f, ndc.Y);
    }
}

public class TabletopTests
{
    const float MinSpan = 0.05f, MinScale = 0.01f, MaxScale = 100f;

    [Fact]
    public void OneGripPullKeepsTheGrabbedPointUnderTheHand()
    {
        var t = new Tabletop();
        var hand = new Vec3(0.2f, 1.0f, 0.4f);
        t.Move(1, hand, Vec3.Zero, Vec3.Up, MinSpan, MinScale, MaxScale);
        var grabbed = t.Map(hand);
        var moved = hand + new Vec3(-0.3f, 0.1f, 0.25f);
        t.Move(1, moved, Vec3.Zero, Vec3.Up, MinSpan, MinScale, MaxScale);
        Near.Eq(grabbed, t.Map(moved));
        Near.Eq(1f, t.Scale);
    }

    [Fact]
    public void TwoGripTwistAndSpreadKeepBothHandsOnTheirPoints()
    {
        var t = new Tabletop();
        Vec3 l0 = new Vec3(-0.2f, 1f, 0.4f), r0 = new Vec3(0.2f, 1f, 0.4f);
        t.Move(3, l0, r0, Vec3.Up, MinSpan, MinScale, MaxScale);
        var pl = t.Map(l0); var pr = t.Map(r0);
        // Turn the hands 30 degrees about their midpoint and spread them to twice the span.
        var mid = (l0 + r0) * 0.5f;
        var turn = Quat.AxisAngle(Vec3.Up, Near.Deg(30));
        Vec3 l1 = mid + turn * (l0 - mid) * 2f, r1 = mid + turn * (r0 - mid) * 2f;
        t.Move(3, l1, r1, Vec3.Up, MinSpan, MinScale, MaxScale);
        Near.Eq(0.5f, t.Scale);
        Near.Eq(pl, t.Map(l1));
        Near.Eq(pr, t.Map(r1));
    }

    [Fact]
    public void ScaleIsClamped()
    {
        var t = new Tabletop();
        t.Move(3, new Vec3(-0.1f, 1, 0), new Vec3(0.1f, 1, 0), Vec3.Up, MinSpan, 0.5f, 2f);
        t.Move(3, new Vec3(-1f, 1, 0), new Vec3(1f, 1, 0), Vec3.Up, MinSpan, 0.5f, 2f);
        Near.Eq(0.5f, t.Scale);
    }

    [Fact]
    public void HandsTooCloseDoNotTwistOrScale()
    {
        var t = new Tabletop();
        t.Move(3, new Vec3(0, 1, 0), new Vec3(0.01f, 1, 0), Vec3.Up, MinSpan, MinScale, MaxScale);
        t.Move(3, new Vec3(0, 1, 0), new Vec3(0, 1, 0.01f), Vec3.Up, MinSpan, MinScale, MaxScale);
        Near.Eq(1f, t.Scale);
        Near.Eq(1f, t.Rotation.W);
    }

    [Fact]
    public void ReleaseThenRegripDoesNotJump()
    {
        var t = new Tabletop();
        t.Move(1, new Vec3(0, 1, 0), Vec3.Zero, Vec3.Up, MinSpan, MinScale, MaxScale);
        t.Move(1, new Vec3(0.5f, 1, 0), Vec3.Zero, Vec3.Up, MinSpan, MinScale, MaxScale);
        var offset = t.Offset;
        t.Move(0, Vec3.Zero, Vec3.Zero, Vec3.Up, MinSpan, MinScale, MaxScale);
        t.Move(1, new Vec3(-2f, 1, 0), Vec3.Zero, Vec3.Up, MinSpan, MinScale, MaxScale);   // first frame of a new grip
        Near.Eq(offset, t.Offset);
    }

    [Fact]
    public void SnapTurnKeepsTheHeadInPlace()
    {
        var t = new Tabletop();
        var head = new Vec3(0.1f, 1.2f, -0.3f);
        var before = t.Map(head);
        t.Snap(head, Vec3.Up, Near.Deg(45));
        Near.Eq(before, t.Map(head));
        Near.Eq(Near.Deg(45), 2f * (float)Math.Asin(t.Rotation.Y));
    }

    [Fact]
    public void RigScalesByUnitsPerMetre()
    {
        var t = new Tabletop();
        var anchor = new Vec3(10, 0, 5);
        var rot = Quat.AxisAngle(Vec3.Up, Near.Deg(90));
        var p = TableRig.WorldPosition(anchor, rot, 20f, t, new Vec3(0, 0, 1));
        Near.Eq(new Vec3(30, 0, 5), p);   // 1 m ahead, turned to +X, 20 units per metre
    }

    [Fact]
    public void EyeSeparationShrinksWithTheTable()
    {
        // Spreading the hands to twice the span halves Scale: the eyes sit closer in table units.
        var t = new Tabletop();
        t.Move(3, new Vec3(-0.1f, 1, 0), new Vec3(0.1f, 1, 0), Vec3.Up, MinSpan, MinScale, MaxScale);
        t.Move(3, new Vec3(-0.2f, 1, 0), new Vec3(0.2f, 1, 0), Vec3.Up, MinSpan, MinScale, MaxScale);
        var l = t.Map(new Vec3(-0.032f, 1.2f, 0)); var r = t.Map(new Vec3(0.032f, 1.2f, 0));
        Near.Eq(0.032f, (r - l).Length);
    }
}

public class InputThresholdTests
{
    static readonly Thresholds T = new Thresholds(0.65f, 0.35f);

    static AnalogButton Ready()
    {
        var b = new AnalogButton();
        b.Update(true, 0f, T);   // a released sample arms it
        return b;
    }

    [Fact]
    public void HysteresisPressAndRelease()
    {
        var b = Ready();
        b.Update(true, 0.6f, T); Assert.False(b.Down);
        b.Update(true, 0.7f, T); Assert.True(b.Down); Assert.True(b.Pressed);
        b.Update(true, 0.4f, T); Assert.True(b.Down); Assert.False(b.Pressed);
        b.Update(true, 0.3f, T); Assert.False(b.Down); Assert.True(b.Released);
    }

    [Fact]
    public void HeldAtStartDoesNotPress()
    {
        var b = new AnalogButton();
        b.Update(true, 1f, T); Assert.False(b.Down);
        b.Update(true, 1f, T); Assert.False(b.Pressed);
        b.Update(true, 0.1f, T);
        b.Update(true, 1f, T); Assert.True(b.Pressed);
    }

    [Fact]
    public void FocusLossReleasesAndNeedsARelease()
    {
        var b = Ready();
        b.Update(true, 1f, T); Assert.True(b.Down);
        b.Update(false, 1f, T); Assert.False(b.Down); Assert.True(b.Released);
        b.Update(true, 1f, T); Assert.False(b.Down);   // still held on return: no new press
        b.Update(true, 0f, T);
        b.Update(true, 0.9f, T); Assert.True(b.Pressed);
    }

    [Fact]
    public void NaNReleases()
    {
        var b = Ready();
        b.Update(true, 1f, T);
        b.Update(true, float.NaN, T);
        Assert.False(b.Down);
    }

    [Theory]
    [InlineData(0.3f, 0.5f)]
    [InlineData(0.65f, 0f)]
    [InlineData(1.2f, 0.3f)]
    [InlineData(float.NaN, 0.3f)]
    public void UnusableThresholdsFallBackToDefaults(float press, float release)
    {
        var s = new Thresholds(press, release).Sanitised;
        Assert.Equal(Thresholds.DefaultPress, s.Press);
        Assert.Equal(Thresholds.DefaultRelease, s.Release);
    }

    [Fact]
    public void TapBacksOutHoldRecentres()
    {
        var b = new TapOrHold();
        b.Update(true, false, 0f, 1f);
        b.Update(true, true, 0.1f, 1f); Assert.False(b.Held);
        b.Update(true, false, 0.3f, 1f); Assert.True(b.Tapped);

        b.Update(true, true, 1.0f, 1f);
        b.Update(true, true, 1.5f, 1f); Assert.False(b.Held);
        b.Update(true, true, 2.0f, 1f); Assert.True(b.Held);
        b.Update(true, true, 2.5f, 1f); Assert.False(b.Held);   // once
        b.Update(true, false, 2.6f, 1f); Assert.False(b.Tapped);   // a hold is not also a tap
    }

    [Fact]
    public void TapOrHoldIgnoresAPressHeldAcrossInvalid()
    {
        var b = new TapOrHold();
        b.Update(false, true, 0f, 1f);
        b.Update(true, true, 0.1f, 1f);
        b.Update(true, true, 5f, 1f); Assert.False(b.Held);
        b.Update(true, false, 5.1f, 1f); Assert.False(b.Tapped);
    }

    [Fact]
    public void SnapTurnOncePerPush()
    {
        var s = new SnapTurn();
        Assert.Equal(0, s.Update(true, 0.5f, 0.7f, 0.3f));
        Assert.Equal(1, s.Update(true, 0.8f, 0.7f, 0.3f));
        Assert.Equal(0, s.Update(true, 0.9f, 0.7f, 0.3f));
        Assert.Equal(0, s.Update(true, 0.5f, 0.7f, 0.3f));   // not back to rest yet
        Assert.Equal(0, s.Update(true, 0.1f, 0.7f, 0.3f));
        Assert.Equal(-1, s.Update(true, -0.95f, 0.7f, 0.3f));
        Assert.Equal(0, s.Update(false, 0f, 0.7f, 0.3f));
        Assert.Equal(0, s.Update(true, -0.95f, 0.7f, 0.3f));   // held through a focus loss
    }

    [Fact]
    public void RadialDeadZone()
    {
        float x = 0.1f, y = 0.1f;
        Stick.DeadZone(ref x, ref y, 0.2f);
        Assert.Equal(0f, x); Assert.Equal(0f, y);
        x = 1f; y = 0f;
        Stick.DeadZone(ref x, ref y, 0.2f);
        Near.Eq(1f, x);
        x = 0f; y = -0.6f;
        Stick.DeadZone(ref x, ref y, 0.2f);
        Near.Eq(-0.5f, y);
    }
}

public class XrBindingTests
{
    static string PathOf(string profile, string action, int hand) =>
        XrBindings.For(profile).Single(b => b.Action == action && b.Path.StartsWith(XrBindings.Hands[hand] + "/")).Path;

    [Fact]
    public void IndexUsesTheLowerButtonToConfirmAndUpperToBackOut()
    {
        for (int hand = 0; hand < 2; hand++)
        {
            Assert.EndsWith("/input/a/click", PathOf(XrBindings.Index, XrBindings.Confirm, hand));
            Assert.EndsWith("/input/b/click", PathOf(XrBindings.Index, XrBindings.Back, hand));
            Assert.EndsWith("/input/squeeze/value", PathOf(XrBindings.Index, XrBindings.Squeeze, hand));
            Assert.EndsWith("/input/trigger/value", PathOf(XrBindings.Index, XrBindings.Select, hand));
        }
    }

    [Fact]
    public void TouchLeftHandHasXAndY()
    {
        Assert.Equal("/user/hand/left/input/x/click", PathOf(XrBindings.Touch, XrBindings.Confirm, 0));
        Assert.Equal("/user/hand/left/input/y/click", PathOf(XrBindings.Touch, XrBindings.Back, 0));
        Assert.Equal("/user/hand/right/input/a/click", PathOf(XrBindings.Touch, XrBindings.Confirm, 1));
        Assert.Equal("/user/hand/right/input/b/click", PathOf(XrBindings.Touch, XrBindings.Back, 1));
    }

    [Fact]
    public void EveryActionIsBoundOnBothHandsOfEveryProfile()
    {
        foreach (var profile in XrBindings.Profiles)
        {
            var list = XrBindings.For(profile);
            Assert.Equal(list.Count, list.Select(b => b.Path).Distinct().Count());
            foreach (var a in XrBindings.Actions)
                for (int hand = 0; hand < 2; hand++)
                    Assert.NotNull(PathOf(profile, a.Name, hand));
            Assert.All(list, b => Assert.Matches("^/user/hand/(left|right)/(input/[a-z_]+(/[a-z]+)?|output/haptic)$", b.Path));
            // Only the vibration goes out, and only the vibration.
            Assert.All(list, b => Assert.Equal(b.Action == XrBindings.Buzz, b.Path.EndsWith("/output/haptic")));
        }
    }

    [Fact]
    public void ActionNamesAreLegalOpenXrNames()
    {
        Assert.All(XrBindings.Actions, a => Assert.Matches("^[a-z0-9_.-]{1,63}$", a.Name));
        Assert.Equal(XrBindings.Actions.Length, XrBindings.Actions.Select(a => a.Name).Distinct().Count());
        Assert.Matches("^[a-z0-9_.-]{1,63}$", XrBindings.ActionSet);
    }

    [Fact]
    public void UnknownProfileGetsNothing() => Assert.Empty(XrBindings.For("/interaction_profiles/htc/vive_controller"));
}

public class XrLifecycleTests
{
    [Fact]
    public void NormalSessionBeginsFocusesAndEnds()
    {
        var s = new XrLifecycle();
        Assert.Equal(XrCommand.None, s.OnState(XrState.Idle));
        Assert.False(s.SubmitFrames);
        Assert.Equal(XrCommand.Begin, s.OnState(XrState.Ready));
        Assert.True(s.SubmitFrames); Assert.False(s.InputActive);
        s.OnState(XrState.Synchronized); s.OnState(XrState.Visible);
        Assert.False(s.InputActive);
        s.OnState(XrState.Focused);
        Assert.True(s.InputActive);
        s.OnState(XrState.Visible);   // dashboard opened
        Assert.False(s.InputActive); Assert.True(s.SubmitFrames);
        Assert.Equal(XrCommand.End, s.OnState(XrState.Stopping));
        Assert.False(s.SubmitFrames);
        Assert.Equal(XrCommand.None, s.OnState(XrState.Idle));
        Assert.Equal(XrCommand.Destroy, s.OnState(XrState.Exiting));
        Assert.Equal(XrCommand.None, s.OnState(XrState.Ready));   // no restart after exit
    }

    [Fact]
    public void ReadyTwiceBeginsOnce()
    {
        var s = new XrLifecycle();
        Assert.Equal(XrCommand.Begin, s.OnState(XrState.Ready));
        Assert.Equal(XrCommand.None, s.OnState(XrState.Ready));
    }

    [Fact]
    public void StoppingWhenNotRunningDoesNothing() =>
        Assert.Equal(XrCommand.None, new XrLifecycle().OnState(XrState.Stopping));

    [Fact]
    public void LossPendingDestroysOnce()
    {
        var s = new XrLifecycle();
        s.OnState(XrState.Ready); s.OnState(XrState.Focused);
        Assert.Equal(XrCommand.Destroy, s.OnState(XrState.LossPending));
        Assert.False(s.InputActive); Assert.True(s.Ended);
        Assert.Equal(XrCommand.None, s.OnState(XrState.Exiting));
    }

    [Fact]
    public void ResultNames()
    {
        Assert.Equal("XR_ERROR_FORM_FACTOR_UNAVAILABLE", XrResults.Name(-35));
        Assert.Equal("XR_ERROR_RUNTIME_UNAVAILABLE", XrResults.Name(-51));
        Assert.Equal("XrResult -999", XrResults.Name(-999));
        Assert.True(XrResults.Transient(XrResults.FormFactorUnavailable));
        Assert.False(XrResults.Transient(XrResults.ExtensionNotPresent));
    }
}

public class XrLoaderLocatorTests
{
    const string Steam = @"H:\Program Files (x86)\Steam\steamapps\common\SteamVR\steamxr_win64.json";
    const string SteamText = "{\n\t\"file_format_version\" : \"1.0.0\",\n\t\"runtime\" : {\n\t\t\"library_path\" : \"bin\\\\vrclient_x64.dll\",\n\t\t\"name\": \"SteamVR\"\n\t}\n}";

    [Fact]
    public void ReadsLibraryPathWithEscapes()
    {
        Assert.Equal(@"bin\vrclient_x64.dll", XrLoaderLocator.LibraryPath(SteamText));
        Assert.Equal("C:/x/rt.dll", XrLoaderLocator.LibraryPath("{\"runtime\":{\"library_path\":\"C:\\/x\\/rt.dll\"}}"));
        Assert.Null(XrLoaderLocator.LibraryPath("{\"runtime\":{}}"));
        Assert.Null(XrLoaderLocator.LibraryPath(null));
        Assert.Null(XrLoaderLocator.LibraryPath("{\"library_path\": \"unterminated"));
    }

    [Fact]
    public void SteamVrLoaderIsFoundNextToItsManifest()
    {
        var c = XrLoaderLocator.Candidates(null, @"C:\game\BepInEx\plugins\MechanicusVr", Steam, SteamText);
        Assert.Equal(@"C:\game\BepInEx\plugins\MechanicusVr\openxr_loader.dll", c[0]);
        var steamLoader = @"H:\Program Files (x86)\Steam\steamapps\common\SteamVR\bin\win64\openxr_loader.dll";
        Assert.Contains(steamLoader, c);
        Assert.Equal(steamLoader, XrLoaderLocator.Find(c, p => p == steamLoader));
        Assert.Equal(c.Count, c.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void SettingWinsAndIsNotSecondGuessed()
    {
        var c = XrLoaderLocator.Candidates(@" D:\xr\openxr_loader.dll ", @"C:\plugin", Steam, SteamText);
        Assert.Equal(new[] { @"D:\xr\openxr_loader.dll" }, c);
        Assert.Null(XrLoaderLocator.Find(c, p => false));
    }

    [Fact]
    public void NoRuntimeNoLoader()
    {
        var c = XrLoaderLocator.Candidates("", null, null, null);
        Assert.Empty(c);
        Assert.Null(XrLoaderLocator.Find(c, p => true));
    }
}
