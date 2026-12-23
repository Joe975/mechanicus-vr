using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class PlayAreaTests
{
    // Synthetic raised room with a narrow bridge. The long axis is wider
    // than the night-guard overshoot. The short axis ends just beyond spawn.
    static readonly Vec3 Pivot = new Vec3(-7, 3, 12);
    static readonly Vec3 Head = new Vec3(.31f, -.2f, .53f);
    static readonly Quat Face = Quat.AxisAngle(Vec3.Right, Near.Deg(25));
    static readonly Quat Camera = Quat.AxisAngle(Vec3.Up, Near.Deg(45)) * Face;
    static readonly Vec3 LocalFocus = Head + new Vec3(0, -.45f, .7f);
    const float Units = 10.5f;
    readonly SeatedTable rig = new SeatedTable();
    readonly HandSample[] hands = {
        new HandSample { Active = true, GripValid = true },
        new HandSample { Active = true, GripValid = true }
    };

    readonly PlayArea area = new PlayArea();

    public PlayAreaTests()
    {
        for (int x = -24; x <= 24; x++)
            for (int z = -6; z <= 6; z++)
                area.Add(System.Math.Abs(z) <= 1 || System.Math.Abs(x) > 20,
                    Pivot.X + x - .5f, Pivot.X + x + .5f, Pivot.Z + z - .5f, Pivot.Z + z + .5f);
    }

    void Step(Vec3? head = null, bool recenter = false) =>
        rig.Update(1, Vec3.Zero, Camera, Pivot, Units, head ?? Head, Face, hands, true, recenter, .015f, area: area);

    [Fact]
    public void TurningAtBridgeEdgeDoesNotTranslateTheEyeOrShiftTheReturnLandmark()
    {
        // 20261221-185215-table-focused: three turns away and three back.
        Step();
        var eye = rig.ToWorld(Head);
        var mark = rig.ToLocal(Pivot + Vec3.Right);
        foreach (int direction in new[] { 1, -1 })
            for (int i=0; i<3; ++i)
            {
                hands[1].StickX = direction;
                Step();
                Near.Eq(eye,rig.ToWorld(Head));
                hands[1].StickX = 0;
                Step();
            }
        Near.Eq(mark,rig.ToLocal(Pivot + Vec3.Right));
        Near.Eq(Pivot,rig.BoardFocus);
    }

    [Fact]
    public void TurningAndPushingTheTravelStickTogetherStillLimitsTranslation()
    {
        var single = new PlayArea { Margin=0 };
        single.Add(true,-.01f,.01f,-.01f,.01f);
        void Tick() => rig.Update(1,Vec3.Zero,Quat.Identity,Vec3.Zero,Units,Head,Face,hands,true,false,.02f,area:single);
        Tick();
        var eye = rig.ToWorld(Head);
        hands[1].StickX = hands[0].StickX = 1;
        Tick();
        Assert.True(rig.Limited);
        // Tangential sliding is allowed, but no more than a single step.
        Assert.True((rig.ToWorld(Head)-eye).Length < .02f*rig.Settings.TravelMetresPerSecond*Units);
    }

    [Fact]
    public void ContinuousStickTravelCrossesAnInteriorWallAndStopsAtTheFarEdge()
    {
        var room = new PlayArea { Margin = 0 };
        room.Add(true,-1,1,-1,1);
        room.Add(false,-1,1,1,4);
        room.Add(true,-1,1,4,6);
        void Tick() => rig.Update(1,Vec3.Zero,Quat.Identity,Vec3.Zero,Units,Head,Face,hands,true,false,.02f,area:room);
        Tick();
        hands[0].StickY = 1;
        for (int i=0; i<40; ++i) { Tick(); Assert.False(rig.Limited); }
        Assert.True(rig.BoardFocus.Z > 4);
        for (int i=0; i<30; ++i) Tick();
        Near.Eq(6,rig.BoardFocus.Z);
        Assert.True(rig.Limited);
        Near.Eq(Head,rig.ToLocal(rig.ToWorld(Head)));
    }

    [Fact]
    public void ForwardHoldCannotRunOffTheBridge()
    {
        // 20261221-001735-night-guard, frame 4127. Same pitch, incline,
        // units/metre, recenter, .75 s neutral, 3.15 s forward.
        Step(recenter: true);
        for (int i = 0; i < 50; i++) Step();
        hands[0].StickY = 1;
        for (int i = 0; i < 210; i++) Step();
        var travel = rig.ToWorld(LocalFocus) - Pivot;
        Assert.True(travel.Z > 0 && travel.Z <= 2.001f, $"focus crossed the edge by {travel.Z - 2} units");
        Near.Eq(1.89f * Units / (float)System.Math.Sqrt(2), travel.X, .001f);
    }

    [Theory]
    [InlineData(1, 1, 25, 0)]
    [InlineData(-1, -1, -25, 0)]
    [InlineData(-1, 1, 0, 2)]
    [InlineData(1, -1, 0, -2)]
    public void RotatedStickCanReachEachEdgeAndImmediatelyReverse(float x, float y, float dx, float dz)
    {
        Step();
        hands[0].StickX = x;
        hands[0].StickY = y;
        int entries = 0;
        for (int i = 0; i < 350; i++)
        {
            bool was = rig.Limited;
            Step();
            if (!was && rig.Limited) entries++;
        }
        Assert.Equal(1, entries);
        Assert.True(rig.Limited);
        var edge = rig.BoardFocus;
        Near.Eq(Pivot + new Vec3(dx, 0, dz), edge, .001f);
        hands[0].StickX = -x;
        hands[0].StickY = -y;
        Step();
        Assert.False(rig.Limited);
        Near.Eq(.015f * .6f * Units, (rig.BoardFocus - edge).Length);
    }

    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(-1, 0, false)]
    [InlineData(0, 1, false)]
    [InlineData(0, -1, false)]
    [InlineData(0, 1, true)]
    [InlineData(0, -1, true)]
    public void GripAtLimitKeepsScaleAndTrackingAndAccumulatesNoExcess(float x, float z, bool spread)
    {
        Step();
        var direction = new Vec3(x, 0, z);
        float reach = x == 0 ? 2 : 25;
        var target = Pivot - direction * (reach + 3);
        var a = rig.ToLocal(Pivot);
        var b = rig.ToLocal(Pivot + Vec3.Right * 2);
        hands[0].GripPosition = a;
        hands[1].GripPosition = b;
        hands[0].Squeeze = 1;
        hands[1].Squeeze = spread ? 1 : 0;
        Step();
        hands[0].GripPosition = rig.ToLocal(spread ? Pivot + (target - Pivot) * 2 : target);
        hands[1].GripPosition = hands[0].GripPosition + (b - a) * 2;
        Step();
        Assert.True(rig.Limited);
        Near.Eq(Pivot + direction * reach, rig.BoardFocus);
        Near.Eq(spread ? Units / 2 : Units, rig.UnitsPerMetre);
        var edge = rig.BoardFocus;
        var localDelta = rig.ToLocal(edge + direction * .3f) - rig.ToLocal(edge);
        hands[0].GripPosition += localDelta;
        hands[1].GripPosition += localDelta;
        Step();
        Assert.False(rig.Limited);
        Near.Eq(edge - direction * .3f, rig.BoardFocus);
        Near.Eq(Head, rig.ToLocal(rig.ToWorld(Head)));
        Near.Eq(rig.BoardFocus, rig.ToWorld(LocalFocus));
    }

    [Fact]
    public void NaturalLeanAtLimitNeverMovesTheBoardOrChangesTheLaser()
    {
        Step();
        hands[0].StickX = -1;
        hands[0].StickY = 1;
        for (int i = 0; i < 60; i++) Step();
        Assert.True(rig.Limited);
        var eye = rig.ToWorld(Head);
        var target = rig.ToLocal(Pivot);
        hands[0].StickX = hands[0].StickY = 0;
        var lean = new Vec3(.16f, -.08f, .24f);
        Step(Head + lean);
        Assert.False(rig.Limited);
        Near.Eq(eye + Camera * lean * Units, rig.ToWorld(Head + lean));
        Near.Eq(target, rig.ToLocal(Pivot));
        Step(recenter: true);
        Near.Eq(Pivot, rig.BoardFocus);
    }

    [Fact]
    public void InvalidNodesAndHolesAreNotTheRoomAndMarginUpdatesLive()
    {
        var footprint = new PlayArea { Margin = 0, ObstacleWidth = 0 };
        footprint.Add(false, -8, 8, -8, 8);
        footprint.Add(true, float.NaN, 8, -8, 8);
        footprint.Add(true, 1, 1, 0, 2);
        footprint.Add(true, -3, -2, -1, 0);
        footprint.Add(true, 2, 3, -1, 0);
        Assert.Equal(2, footprint.Count);
        var start = new Vec3(-2, 4, 0);
        var hole = new Vec3(-.5f, 9, 0);
        Near.Eq(-Vec3.Right * 1.5f, footprint.Correction(start, hole));
        footprint.Margin = .5f;
        Near.Eq(-Vec3.Right, footprint.Correction(start, hole));
        Near.Eq(Vec3.Zero, footprint.Correction(start, new Vec3(2, 4, 0)));
        footprint.ObstacleWidth = 4;
        Near.Eq(Vec3.Zero, footprint.Correction(start,hole));
        footprint.ObstacleWidth = 3;
        Near.Eq(-Vec3.Right, footprint.Correction(start,hole));
    }

    [Fact]
    public void GapsNeedOpposingFloorAndCannotExtendEachOther()
    {
        var room = new PlayArea { Margin = 0 };
        room.Add(true,0,1,0,1);
        room.Add(true,4,5,0,1);
        room.Add(true,2,3,3,4);
        var middle = new Vec3(2.5f,0,.5f);
        Near.Eq(Vec3.Zero,room.Correction(Vec3.Zero,middle));
        Near.Eq(-Vec3.Forward*.5f,room.Correction(middle,middle + Vec3.Forward));
        Near.Eq(Vec3.Right,room.Correction(middle,-Vec3.Right));
    }

    [Fact]
    public void LateGridOutsideInitialFocusAllowsRecoveryWithoutJumping()
    {
        var late = new PlayArea();
        void Tick(PlayArea input) =>
            rig.Update(1, Vec3.Zero, Camera, Pivot, Units, Head, Face, hands, true, false, .015f, area: input);
        Tick(late);
        hands[0].StickY = 1;
        Tick(late);
        Assert.True(rig.Limited);
        Near.Eq(Pivot, rig.BoardFocus);
        hands[0].StickY = 0;
        late.Add(true, Pivot.X - 1, Pivot.X + 1, Pivot.Z + 4, Pivot.Z + 5);
        Tick(late);
        Near.Eq(Pivot, rig.BoardFocus);
        hands[0].StickX = 1;
        hands[0].StickY = -1;
        Tick(late);
        Near.Eq(Pivot, rig.BoardFocus);
        hands[0].StickX = -1;
        hands[0].StickY = 1;
        Tick(late);
        Near.Eq(Pivot + Vec3.Forward * (.015f * .6f * Units), rig.BoardFocus);
        Assert.False(rig.Limited);
        Tick(null);
        Near.Eq(Pivot + Vec3.Forward * (2 * .015f * .6f * Units), rig.BoardFocus);
    }

    [Fact]
    public void LiveScaleChangeAtEdgeKeepsNewScaleAndLiftWithoutLosingGround()
    {
        Step();
        hands[0].StickX = -1;
        hands[0].StickY = 1;
        for (int i = 0; i < 60; i++) Step();
        var edge = rig.BoardFocus;
        hands[0].StickX = hands[0].StickY = 0;
        hands[1].StickY = 1;
        rig.Update(1, Vec3.Zero, Camera, Pivot, Units * 2, Head, Face, hands, true, false, .015f,
            scaleChanged: true, area: area);
        Assert.True(rig.Limited);
        Near.Eq(Units * 2, rig.UnitsPerMetre);
        Near.Eq(edge + Vec3.Up * (.3f * .015f * Units * 2), rig.ToWorld(LocalFocus));
        Near.Eq(LocalFocus, rig.ToLocal(rig.BoardFocus));
    }

    [Fact]
    public void GuardCanBeDisabledAndReenabledOutsideWithoutMovingAStationarySeat()
    {
        Step();
        hands[0].StickX = -1;
        hands[0].StickY = 1;
        for (int i = 0; i < 60; i++)
            rig.Update(1, Vec3.Zero, Camera, Pivot, Units, Head, Face, hands, true, false, .015f);
        Assert.False(rig.Limited);
        var outside = rig.BoardFocus;
        Assert.True(outside.Z > Pivot.Z + 2);
        hands[0].StickX = hands[0].StickY = 0;
        Step();
        Near.Eq(outside, rig.BoardFocus);
        hands[0].StickX = -1;
        hands[0].StickY = 1;
        Step();
        Assert.True(rig.Limited);
        Near.Eq(outside, rig.BoardFocus);
        hands[0].StickX = 1;
        hands[0].StickY = -1;
        Step();
        Assert.False(rig.Limited);
        Assert.True(rig.BoardFocus.Z < outside.Z);
    }
}
