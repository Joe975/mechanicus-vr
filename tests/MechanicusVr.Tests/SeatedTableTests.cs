using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class SeatedTableTests
{
    static readonly Vec3 Pivot = new Vec3(31, 0, -14);
    static readonly Quat Camera = Quat.AxisAngle(Vec3.Right, Near.Deg(60));
    static readonly Vec3 CameraPos = Pivot - Camera * Vec3.Forward * 30;
    const float Units = 20;

    // Synthetic battle entry. Run 200713 has no captured head pose.
    static void Entry(Vec3 head, out Vec3 position, out Quat rotation)
    {
        var rig = LevelTable();
        rig.Update(1, CameraPos, Camera, Pivot, Units, head, Quat.Identity, null, false, false, 0);
        position = rig.ToWorld(head);
        rotation = rig.ToWorldRotation(Quat.Identity);
    }

    [Fact]
    public void BattleEntryIsIndependentOfAbsoluteLocalOrigin()
    {
        Entry(Vec3.Zero, out var scripted, out _);
        Entry(new Vec3(.6f, -.35f, 1.4f), out var tracked, out _);
        Near.Eq(scripted, tracked);
        Near.Eq(Pivot + new Vec3(0, .45f, -.7f) * Units, tracked);
    }

    [Fact]
    public void BattleEntryDoesNotPitchTrackingSpaceWithTheCamera()
    {
        Entry(Vec3.Zero, out _, out var rotation);
        Near.Eq(Vec3.Up, rotation * Vec3.Up);
        Near.Eq(Vec3.Forward, rotation * Vec3.Forward);
    }

    static Quat Yaw(float degrees) => Quat.AxisAngle(Vec3.Up, Near.Deg(degrees));
    static Quat Pitch(float degrees) => Quat.AxisAngle(Vec3.Right, Near.Deg(degrees));

    [Fact]
    public void InclinedBoardClearsWallAndSharesTrackingWithPointer()
    {
        var rig = new SeatedTable();
        rig.Settings.InclineDegrees = 25;
        float units = 25 / new Vec3(0,.45f,.7f).Length;
        var face = Yaw(-70) * Pitch(22);
        rig.Update(1, CameraPos, Yaw(45)*Camera, Pivot, units, head, face, null, false, false, 0);
        var fromBoard = rig.ToWorld(head)-Pivot;
        Near.Eq(25,fromBoard.Length);
        Assert.True(fromBoard.Y > 20);
        Near.Eq(head+Yaw(-70)*new Vec3(0,-.45f,.7f),rig.ToLocal(Pivot));
        Near.Eq(Yaw(45)*Pitch(47)*Vec3.Forward,rig.ToWorldRotation(face)*Vec3.Forward);
        var hand = head+new Vec3(.1f,-.25f,.3f);
        Near.Eq(hand,rig.ToLocal(rig.ToWorld(hand)));
        Near.Eq((Pivot-rig.ToWorld(hand)).Normalized,
            rig.ToWorldRotation(Quat.Identity)*(rig.ToLocal(Pivot)-hand).Normalized);
    }
    static HandSample Hand() => new HandSample { Active = true, GripValid = true };

    static SeatedTable LevelTable() => new SeatedTable { Settings = { InclineDegrees = 0 } };
    readonly SeatedTable table = LevelTable();
    readonly HandSample[] hands = { Hand(), Hand() };
    readonly Vec3 head = new Vec3(.6f, -.35f, 1.4f);

    void Step(bool active = true, bool recenter = false, float dt = .02f, float yaw = 0) =>
        table.Update(1, CameraPos, Camera, Pivot, Units, head, Yaw(yaw), hands, active, recenter, dt);

    [Theory]
    [InlineData(50)]
    [InlineData(89.9999f)]
    [InlineData(90)]
    public void SteepSourcePreservesHeadingGravityAndPhysicalHeadTilt(float pitch)
    {
        var gaze = Yaw(-80) * Pitch(22) * Quat.AxisAngle(Vec3.Forward, Near.Deg(12));
        table.Update(1, CameraPos, Yaw(127) * Pitch(pitch), Pivot, Units, head, gaze, hands, false, false, 0);
        Near.Eq(Pivot + Yaw(127) * new Vec3(0, .45f, -.7f) * Units, table.ToWorld(head));
        Near.Eq(Vec3.Up, table.ToWorldRotation(Quat.Identity) * Vec3.Up);
        Near.Eq(Yaw(207) * (gaze * Vec3.Up), table.ToWorldRotation(gaze) * Vec3.Up);
        Near.Eq(head + Yaw(-80) * new Vec3(0, -.45f, .7f), table.ToLocal(Pivot));
    }

    [Fact]
    public void LeanDuringAttackCannotRebaseTheTableOnTheNativeFollowCamera()
    {
        Step();
        var landmark = table.ToLocal(Pivot + Vec3.Right);
        var lean = head + new Vec3(.81f,0,0);
        bool centre = Surface.CenterSeat(true,false,true,(lean-head).Length,.8f);
        table.Update(1,CameraPos-Vec3.Right,Yaw(70),Pivot-Vec3.Right,Units,lean,
            Yaw(30),hands,true,centre,.02f);
        Near.Eq(landmark,table.ToLocal(Pivot + Vec3.Right));
        Step();
        Near.Eq(landmark,table.ToLocal(Pivot + Vec3.Right));
    }

    [Fact]
    public void CameraReplacementDuringATurnKeepsTheAdjustedBoard()
    {
        table.Settings.InclineDegrees = 17;
        void Play() => table.Update(1,CameraPos,Camera,Pivot,Units,head,Yaw(0),hands,true,false,.02f,battle:5);
        Play();
        hands[0].StickY = hands[1].StickX = 1;
        Play();
        var mark = table.ToLocal(Pivot + Vec3.Right);
        var up = table.ToWorldRotation(Yaw(0)) * Vec3.Up;
        var moved = table.BoardFocus;
        table.Suspend(); // Overview or cutaway.
        Assert.False(table.Update(2,CameraPos,Yaw(85),Pivot*3,7,head,Yaw(42),hands,true,false,.02f,battle:5));
        Near.Eq(mark,table.ToLocal(Pivot + Vec3.Right));
        Near.Eq(up,table.ToWorldRotation(Yaw(0)) * Vec3.Up);
        Near.Eq(moved,table.BoardFocus);
        Near.Eq(Units,table.UnitsPerMetre);
        Assert.True(table.NeedsPlacement(2,true,5));
        Assert.True(table.Update(2,CameraPos,Yaw(85),Pivot*3,7,head,Yaw(42),hands,true,false,.02f,battle:6));
        Near.Eq(Pivot*3,table.BoardFocus);
    }

    [Fact]
    public void ReturningCameraPreservesLandmarkAndReleasesAnInterruptedGrab()
    {
        Step();
        hands[0].Squeeze = 1;
        Step();
        hands[0].GripPosition += Vec3.Right * .2f;
        Step();
        var landmark = table.ToLocal(Pivot);
        table.Suspend();
        hands[0].GripPosition += Vec3.Right;
        table.Update(1,CameraPos,Yaw(90),Pivot-Vec3.Right,Units,head,Yaw(0),hands,true,false,.02f);
        Near.Eq(landmark,table.ToLocal(Pivot));
        Assert.True(table.NeedsPlacement(2,false));
        Assert.True(table.NeedsPlacement(1,true));
    }

    [Fact]
    public void PhysicalLeanAndLookRemainTrackedDespiteSourceMotionAndZoom()
    {
        Step();
        var eye = table.ToWorld(head);
        var lean = new Vec3(.12f, -.04f, .1f);
        Assert.False(table.Update(1, Vec3.Zero, Yaw(70), Pivot * 5, 8f, head + lean, Yaw(30), null, false, false, 0));
        Near.Eq(eye + lean * Units, table.ToWorld(head + lean));
        Near.Eq(Yaw(30) * Vec3.Forward, table.ToWorldRotation(Yaw(30)) * Vec3.Forward);
        Near.Eq(Units, table.UnitsPerMetre);
    }

    [Fact]
    public void FallbackUsesCentreRayThenNewSourcePicksUpNewPivotAndScale()
    {
        table.Update(1, CameraPos, Camera, null, Units, head, Quat.Identity, hands, true, false, 0);
        Near.Eq(Pivot, table.ToWorld(head + new Vec3(0, -.45f, .7f)));
        hands[1].StickX = 1;
        Step();
        var newFocus = new Vec3(-30, 6, 22);
        Assert.True(table.Update(2, Vec3.Zero, Yaw(90), newFocus, 7, Vec3.Zero, Yaw(45), hands, true, false, 0));
        Near.Eq(newFocus + Yaw(90) * new Vec3(0, .45f, -.7f) * 7, table.ToWorld(Vec3.Zero));
        Near.Eq(Yaw(90) * Vec3.Forward, table.ToWorldRotation(Yaw(45)) * Vec3.Forward);
        table.Reset();
        Assert.True(table.NeedsPlacement(2, false));
        Near.Eq(head, table.ToWorld(head));
    }

    [Fact]
    public void RecenterRestoresDefaultZoomAtCurrentSeatAndHeading()
    {
        Step();
        hands[0].Squeeze = hands[1].Squeeze = 1;
        hands[0].GripPosition = -Vec3.Right * .2f;
        hands[1].GripPosition = Vec3.Right * .2f;
        Step();
        hands[1].GripPosition += Vec3.Right * .4f;
        Step();
        Near.Eq(Units / 2, table.UnitsPerMetre);
        var newSeat = head + new Vec3(1, .2f, -3);
        table.Update(1, CameraPos, Camera, Pivot, Units, newSeat, Yaw(90), hands, true, true, .02f);
        Near.Eq(Units, table.UnitsPerMetre);
        Near.Eq(newSeat + new Vec3(.7f, -.45f, 0), table.ToLocal(Pivot));
        hands[1].GripPosition += Vec3.Right;
        Step();
        Step();
        Near.Eq(newSeat + new Vec3(.7f, -.45f, 0), table.ToLocal(Pivot));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void OneGripPullsAndLiftsWithHysteresis(int hand)
    {
        Step(yaw: 45);
        hands[hand].Squeeze = .8f;
        hands[hand].GripPosition = head + new Vec3(.2f, -.1f, .3f);
        Step();
        var grabbed = table.ToWorld(hands[hand].GripPosition);
        hands[hand].Squeeze = .5f;
        hands[hand].GripPosition += new Vec3(.2f, .1f, -.1f);
        Step();
        Near.Eq(grabbed, table.ToWorld(hands[hand].GripPosition));
        var stopped = table.ToWorld(head);
        hands[hand].Squeeze = .3f;
        hands[hand].GripPosition += Vec3.Right;
        Step();
        Near.Eq(stopped, table.ToWorld(head));
    }

    [Fact]
    public void TwistAndSpreadPinTheFloorAfterLiftAndPreserveLaserAndIpd()
    {
        Step(yaw: 35);
        var mid = head + new Vec3(-.1f, -.1f, .4f);
        hands[0].Squeeze = 1;
        hands[0].GripPosition = mid - Vec3.Right * .15f;
        Step();
        hands[0].GripPosition += Vec3.Up * .1f;
        Step();
        var ground = new Vec3(mid.X, head.Y - .35f, mid.Z);
        var target = table.ToWorld(ground + Vec3.Right * .15f);
        hands[1].Squeeze = 1;
        hands[1].GripPosition = mid + Vec3.Right * .15f;
        Step();
        hands[0].GripPosition = mid + Vec3.Forward * .3f;
        hands[1].GripPosition = mid - Vec3.Forward * .3f + Vec3.Up * .25f;
        Step();
        Near.Eq(Units / 2, table.UnitsPerMetre);
        Near.Eq(target, table.ToWorld(ground - Vec3.Forward * .3f));
        Near.Eq(ground - Vec3.Forward * .3f, table.ToLocal(target));
        Near.Eq(.35f, (table.ToWorld(head).Y - Pivot.Y) / table.UnitsPerMetre);
        var ray = Yaw(-45) * Pitch(55);
        var local = hands[1].GripPosition;
        Near.Eq(table.ToWorld(local + ray * Vec3.Forward * 2),
            table.ToWorld(local) + table.ToWorldRotation(ray) * Vec3.Forward * (2 * table.UnitsPerMetre));
        Near.Eq(.064f * table.UnitsPerMetre,
            (table.ToWorld(head + Vec3.Right * .032f) - table.ToWorld(head - Vec3.Right * .032f)).Length);
    }

    [Fact]
    public void LiveSettingsAndSticksMoveRelativeToGazeWithBoundedTimeAndHeight()
    {
        Step();
        table.Settings.ForwardMetres = .85f;
        table.Settings.HeightMetres = .5f;
        table.Settings.TravelMetresPerSecond = 1;
        table.Settings.LiftMetresPerSecond = 1;
        table.Settings.MaxHeightMetres = .56f;
        Step();
        Near.Eq(head + new Vec3(0, -.5f, .85f), table.ToLocal(Pivot));
        var start = table.ToWorld(head);
        hands[0].StickY = hands[1].StickY = 1;
        Step(dt: 1, yaw: 90);
        Near.Eq(start + new Vec3(.05f, .05f, 0) * Units, table.ToWorld(head));
        Step(yaw: 90);
        Near.Eq(start + new Vec3(.07f, .06f, 0) * Units, table.ToWorld(head));
        hands[0].StickY = 0;
        hands[1].StickY = -1;
        for (int i = 0; i < 25; i++) Step();
        Near.Eq(Pivot.Y + table.Settings.MinHeightMetres * Units, table.ToWorld(head).Y);
    }

    [Fact]
    public void RightStickTurnsAroundTrackedHeadOncePerPushOrContinuously()
    {
        Step();
        var before = table.ToWorld(head);
        hands[1].StickX = 1;
        Step();
        Step();
        Near.Eq(before, table.ToWorld(head));
        Near.Eq(Yaw(30) * Vec3.Forward, table.ToWorldRotation(Quat.Identity) * Vec3.Forward);
        hands[1].StickX = 0;
        Step();
        hands[1].StickX = -1;
        Step();
        Near.Eq(Vec3.Forward, table.ToWorldRotation(Quat.Identity) * Vec3.Forward);
        table.Settings.SmoothTurn = true;
        Step();
        Step();
        Near.Eq(Yaw(-2.4f) * Vec3.Forward, table.ToWorldRotation(Quat.Identity) * Vec3.Forward);
        Near.Eq(before, table.ToWorld(head));
    }

    [Fact]
    public void DominantAxisChangeDoesNotRearmASnapWhileStillPushed()
    {
        Step();
        hands[1].StickX = 1;
        Step();
        hands[1].StickX = .6f;
        hands[1].StickY = .8f;
        Step();
        hands[1].StickX = 1;
        hands[1].StickY = 0;
        Step();
        Near.Eq(Yaw(30) * Vec3.Forward, table.ToWorldRotation(Quat.Identity) * Vec3.Forward);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FocusOrTrackingLossRequiresNeutralSticksAndGrips(bool focus)
    {
        Step();
        hands[0].Squeeze = 1;
        Step();
        var before = table.ToWorld(head);
        hands[0].GripValid = hands[1].GripValid = focus;
        hands[0].StickY = hands[1].StickX = 1;
        Step(active: !focus);
        hands[0].GripValid = hands[1].GripValid = true;
        Step();
        hands[0].GripPosition += Vec3.Right;
        Step();
        Near.Eq(before, table.ToWorld(head));
        Near.Eq(Vec3.Forward, table.ToWorldRotation(Quat.Identity) * Vec3.Forward);
        hands[0] = hands[1] = Hand();
        Step();
        hands[0].StickY = hands[1].StickX = 1;
        Step();
        Near.Eq(Yaw(30) * Vec3.Forward, table.ToWorldRotation(Quat.Identity) * Vec3.Forward);
        Near.Eq(.012f * Units, (table.ToWorld(head) - before).Length);
    }

    [Fact]
    public void LosingOneGrippedControllerDoesNotStartAOneHandPull()
    {
        Step();
        hands[0].Squeeze = hands[1].Squeeze = 1;
        Step();
        var before = table.ToWorld(head);
        hands[0].GripValid = false;
        Step();
        hands[1].GripPosition += Vec3.Right;
        Step();
        Near.Eq(before, table.ToWorld(head));
    }

    [Fact]
    public void LevelPivotIsInsideBothIndexFrustaForScriptedHold()
    {
        Frame(Vec3.Zero, Quat.Identity);
        InsideBothEyes(table, Vec3.Zero, Quat.Identity, RaisedPivot);
    }

    [Theory]
    [InlineData(false, 25)]
    [InlineData(true, 25)]
    [InlineData(true, 0)]
    public void PluginDefaultKeepsCalibrationAndPivotInsideBothIndexFrusta(bool tracked, float pitch)
    {
        var rig = new SeatedTable();
        Near.Eq(25, rig.Settings.InclineDegrees);
        // Approximate Index IPD and asymmetric FOV. Compare the scripted pose
        // with a tracked seat away from LOCAL zero, looking down and to one side.
        var seat = tracked ? head : Vec3.Zero;
        var yaw = tracked ? Yaw(-70) : Quat.Identity;
        // Only the test driver forces 25 degrees of head pitch. Tracked
        // users may be looking level when the battle first appears.
        var face = yaw * Pitch(pitch);
        var half = face * Vec3.Right * .0331f;
        EyeRig.Head(seat - half, seat + half, face, out var middle, out var gaze);
        rig.Update(1, CameraPos, Source, RaisedPivot, PresetUnits, middle, gaze, hands, true, false, 0);
        var centre = RaisedPivot + Yaw(45) * Pitch(25) * new Vec3(0, .45f, -.7f) * PresetUnits;
        Near.Eq(centre, rig.ToWorld(middle));
        Near.Eq(seat + yaw * new Vec3(0, -.45f, .7f), rig.ToLocal(RaisedPivot));
        Near.Eq(Yaw(45) * Pitch(25 + pitch) * Vec3.Forward, rig.ToWorldRotation(gaze) * Vec3.Forward);
        InsideBothEyes(rig, middle, gaze, RaisedPivot);

        var lean = tracked ? yaw * new Vec3(.09f, -.04f, .08f) : Vec3.Zero;
        var look = tracked ? yaw * Yaw(-12) * Pitch(31) * Quat.AxisAngle(Vec3.Forward, Near.Deg(8)) : face;
        rig.Update(1, Vec3.Zero, Quat.Identity, null, 1, middle + lean, look, hands, true, false, .02f);
        var tracking = Yaw(45) * Pitch(25) * yaw.Inverse;
        Near.Eq(centre + tracking * lean * PresetUnits, rig.ToWorld(middle + lean));
        Near.Eq(tracking * look * Vec3.Forward, rig.ToWorldRotation(look) * Vec3.Forward);
        InsideBothEyes(rig, middle + lean, look, RaisedPivot);
    }

    static void InsideBothEyes(SeatedTable rig, Vec3 middle, Quat gaze, Vec3 target)
    {
        foreach (int side in new[] { -1, 1 })
        {
            var local = middle + gaze * Vec3.Right * (side * .0331f);
            var eye = rig.ToWorld(local);
            Assert.True(eye.Y > RaisedPivot.Y);
            Near.Eq(local, rig.ToLocal(eye));
            var fov = new EyeFov(Near.Deg(side < 0 ? -57.1f : -46.4f), Near.Deg(side < 0 ? 46.4f : 57.1f),
                Near.Deg(54.7f), Near.Deg(-54.7f));
            var clip = StereoMath.Projection(fov, .1f, 200) * StereoMath.WorldToCamera(eye, rig.ToWorldRotation(gaze));
            Assert.True(clip.W(target) > 0);
            var ndc = clip.MultiplyPoint(target);
            Assert.InRange(ndc.X, -1f, 1f);
            Assert.InRange(ndc.Y, -1f, 1f);
            Assert.InRange(ndc.Z, -1f, 1f);
        }
    }

    [Fact]
    public void ExplicitScaleEditAppliesWithoutRecentringOnTheMovingCamera()
    {
        Step();
        var localFocus = table.ToLocal(Pivot);
        table.Update(1, Vec3.Zero, Yaw(90), Vec3.Zero, 12, head + Vec3.Right, Yaw(25),
            hands, true, false, .02f, scaleChanged: true);
        Near.Eq(12, table.UnitsPerMetre);
        Near.Eq(localFocus, table.ToLocal(Pivot));
        Near.Eq(Vec3.Forward, table.ToWorldRotation(Quat.Identity) * Vec3.Forward);
    }

    // Launch preset, including the plugin's 25 degree downward scripted gaze.
    const float PresetUnits = 10.5f;
    static readonly Vec3 RaisedPivot = new Vec3(-11, 3.02f, 21);
    static readonly Quat Source = Yaw(45) * Camera;
    static readonly Quat Face = Yaw(-70) * Pitch(25);

    void Frame(Vec3 at, Quat gaze, float units = PresetUnits, bool scaleChanged = false, bool active = true) =>
        table.Update(1, CameraPos, Source, RaisedPivot, units, at, gaze, hands, active, false, .02f, scaleChanged);

    float Height(Vec3 at) => (table.ToWorld(at).Y - RaisedPivot.Y) / table.UnitsPerMetre;

    [Fact]
    public void InclinedForwardTravelStaysAboveTheWorldFloor()
    {
        table.Settings.InclineDegrees = 25;
        Frame(head, Face);
        var start = table.ToWorld(head);
        float height = Height(head);
        hands[0].StickY = 1;
        for (int i = 0; i < 142; i++) Frame(head, Face);
        Near.Eq(height, Height(head));
        var travel = Yaw(45) * Vec3.Forward * (1.704f * PresetUnits);
        Near.Eq(start + travel, table.ToWorld(head), .001f);
        InsideBothEyes(table, head, Face, RaisedPivot + travel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InclinedRepeatedGripPullCannotDragEyesUnderGround(bool spread)
    {
        table.Settings.InclineDegrees = 25;
        Frame(head, Face);
        var mid = head + Yaw(-70) * new Vec3(0, -.25f, .35f);
        hands[0].Squeeze = 1;
        hands[1].Squeeze = spread ? 1 : 0;
        for (int pull = 0; pull < 5; pull++)
        {
            hands[0].GripPosition = mid - Vec3.Right * .15f;
            hands[1].GripPosition = mid + Vec3.Right * .15f;
            Frame(head, Face);
            var end = mid - Yaw(-70) * Vec3.Forward * .35f;
            hands[0].GripPosition = end - Vec3.Right * .18f;
            hands[1].GripPosition = end + Vec3.Right * .18f;
            Frame(head, Face);
            hands[0].Squeeze = hands[1].Squeeze = 0;
            Frame(head, Face);
            hands[0].Squeeze = 1;
            hands[1].Squeeze = spread ? 1 : 0;
        }
        if (spread) Assert.True(table.UnitsPerMetre < PresetUnits);
        Assert.True(Height(head) >= table.Settings.MinHeightMetres - .0001f, $"height {Height(head)}");
    }

    [Fact]
    public void InclinedTravelFollowsProjectedGazeAndTurnsAboutTrackedEyes()
    {
        table.Settings.InclineDegrees = 25;
        Frame(head, Face);
        var lean = head + new Vec3(.13f, -.04f, .06f);
        var look = Yaw(-35) * Pitch(31);
        var gaze = Yaw(45) * Pitch(25) * Yaw(70) * look * Vec3.Forward;
        var alongFloor = new Vec3(gaze.X, 0, gaze.Z).Normalized;
        var before = table.ToWorld(lean);
        hands[0].StickY = hands[1].StickY = 1;
        Frame(lean, look);
        var after = table.ToWorld(lean);
        Near.Eq(before + (alongFloor * .012f + Vec3.Up * .006f) * PresetUnits, after);
        hands[0].StickY = hands[1].StickY = 0;
        Frame(lean, look);
        hands[1].StickX = 1;
        Frame(lean, look);
        Near.Eq(after, table.ToWorld(lean));
        Near.Eq(Yaw(30) * gaze, table.ToWorldRotation(look) * Vec3.Forward);
        Near.Eq(lean, table.ToLocal(after));
    }

    [Fact]
    public void InclinedGripPinsContactThenTwistsAndScalesAroundWorldFloor()
    {
        table.Settings.InclineDegrees = 25;
        Frame(head, Face);
        var start = head + Yaw(-70) * new Vec3(-.1f, -.25f, .3f);
        hands[0].Squeeze = 1;
        hands[0].GripPosition = start;
        Frame(head, Face);
        var grabbed = table.ToWorld(start);
        hands[0].GripPosition += Vec3.Up * .08f;
        Frame(head, Face);
        Near.Eq(grabbed, table.ToWorld(hands[0].GripPosition));
        var height = Height(head);
        var ground = new Vec3(grabbed.X, RaisedPivot.Y, grabbed.Z);
        var opposite = ground + Vec3.Right * 3;
        hands[1].GripPosition = table.ToLocal(opposite + Vec3.Up * 2);
        hands[1].Squeeze = 1;
        Frame(head, Face);
        var mid = (ground + opposite) * .5f;
        hands[0].GripPosition = table.ToLocal(mid + Vec3.Forward * 3 + Vec3.Up);
        hands[1].GripPosition = table.ToLocal(mid - Vec3.Forward * 3 + Vec3.Up * 2);
        var floorContact = table.ToLocal(mid - Vec3.Forward * 3);
        Frame(head, Face);
        Near.Eq(PresetUnits / 2, table.UnitsPerMetre);
        Near.Eq(height, Height(head));
        Near.Eq(opposite, table.ToWorld(floorContact));
        Near.Eq(floorContact, table.ToLocal(opposite));
        var focus = table.ToLocal(RaisedPivot);
        Frame(head, Face, 17, scaleChanged: true);
        Near.Eq(8.5f, table.UnitsPerMetre);
        Near.Eq(height, Height(head));
        Near.Eq(focus, table.ToLocal(RaisedPivot));
    }

    [Fact]
    public void DeepLeanAtLiftLimitIsContinuousAndNeverRatchetsTheSeat()
    {
        table.Settings.InclineDegrees = 25;
        table.Settings.MinHeightMetres = .28f;
        table.Settings.MaxHeightMetres = .75f;
        Frame(head, Face);
        hands[1].StickY = 1;
        for (int i = 0; i < 20; i++) Frame(head, Face);
        Near.Eq(.75f, Height(head));
        hands[1].StickY = -1;
        for (int i = 0; i < 90; i++) Frame(head, Face);
        Near.Eq(.28f, Height(head));
        var seat = table.ToWorld(head);
        var localPivot = table.ToLocal(RaisedPivot);
        var previous = seat;
        for (int i = 0; i <= 80; i++)
        {
            float t = 1 - System.Math.Abs(i - 40) / 40f;
            var at = head + Yaw(-70) * new Vec3(.1f, -.24f, .22f) * t;
            Frame(at, Face, active: false);
            Near.Eq(.28f, Height(at));
            var current = table.ToWorld(at);
            Assert.True((current - previous).Length / PresetUnits < .01f);
            Near.Eq(at, table.ToLocal(current));
            previous = current;
        }
        Near.Eq(seat, table.ToWorld(head));
        Near.Eq(localPivot, table.ToLocal(RaisedPivot));
    }
}
