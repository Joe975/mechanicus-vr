using System;
using MechanicusVr.Core;
using Xunit;

public class BoardProjectionTests
{
    // Independent orthographic native camera, pitched down. The hand looks across
    // it from the side. Projecting either ray onto the same wrong plane would
    // round-trip a requested pixel while visibly missing the elevated play surface.
    sealed class View : IBoardView
    {
        public const int Width = 1280, Height = 720;
        public readonly Vec3 Centre = new Vec3(0, 5.04f, 0);
        public Func<int, int, BoardHit> Override;
        public int Casts;
        public int UnityY;

        public Vec3 Project(Vec3 p) =>
            new Vec3(836 + 20 * p.X, 585 + 16 * (p.Y - Centre.Y) + 12 * p.Z, 20 - .6f * p.Y + .8f * p.Z);

        public BoardHit Native(int x, int bottomY)
        {
            Casts++;
            UnityY = bottomY;
            if (Override != null) return Override(x, bottomY);
            // Trace from the native camera to a one-unit-wide elevated walkway
            // in front of a lower floor. Intentionally enumerate the floor first.
            var origin = new Vec3((x - 836) / 20f, Centre.Y + 6, (bottomY - 585) / 12f - 8);
            return Trace(origin, new Vec3(0, -.6f, .8f));
        }

        public BoardHit Trace(Vec3 origin, Vec3 direction)
        {
            var hits = new BoardHits();
            hits.Add(Plane(origin, direction, 3.02f, 1));
            var upper = Plane(origin, direction, Centre.Y, 2);
            if (Math.Abs(upper.Point.X) <= .5f && Math.Abs(upper.Point.Z) <= .5f) hits.Add(upper);
            return hits.Nearest;
        }

        public static BoardHit Plane(Vec3 origin, Vec3 direction, float y, int collider)
        {
            float t = (y - origin.Y) / direction.Y;
            return new BoardHit(origin + direction * t, t, collider, 0);
        }
    }

    readonly View view = new View();

    [Fact]
    public void RaisedWalkway_HitsRealHeightFromBothDirections()
    {
        var target = BoardProjection.Target(view, View.Width, View.Height, 836, 134);
        Assert.True(target.Valid);
        Assert.Equal(585, view.UnityY);
        Near.Eq(view.Centre, target.Point);
        var hand = new Vec3(4, 10, -1);
        var direction = (view.Centre - hand).Normalized;
        var aim = view.Trace(hand, direction);
        Near.Eq(view.Centre, aim.Point);
        var old = View.Plane(hand, direction, 3.02f, 1);
        Assert.True(Math.Abs(view.Project(old.Point).X - 836) > 30);
        Assert.True(Pair(aim, out int x, out int y));
        Assert.Equal(836, x);
        Assert.Equal(134, y);
        Assert.Equal(2, view.Casts);
    }

    [Fact]
    public void PivotRoundTripCanPassAtTheWrongHeight()
    {
        var nativeDirection = new Vec3(0, -.6f, .8f);
        var source = view.Centre - nativeDirection * 10;
        var oldTarget = View.Plane(source, nativeDirection, 3.02f, 1);
        var hand = new Vec3(4, 10, -1);
        var oldAim = View.Plane(hand, (oldTarget.Point - hand).Normalized, 3.02f, 1);
        Near.Eq(836, view.Project(oldAim.Point).X);
        Near.Eq(585, view.Project(oldAim.Point).Y);
        // The same pixel on the actual native ray meets the walkway first.
        Assert.False(Pair(oldAim, out _, out _));
    }

    [Theory]
    [InlineData("L", 0)]
    [InlineData("R", 1)]
    public void VirtualControllerOnInclinedTableReallyIntersectsTheWalkway(string side, int index)
    {
        var rig = new SeatedTable();
        rig.Settings.InclineDegrees = 25;
        var pivot = new Vec3(0, 3.02f, 0);
        var camera = Quat.AxisAngle(Vec3.Up, Near.Deg(45)) * Quat.AxisAngle(Vec3.Right, Near.Deg(50));
        rig.Update(1, pivot - camera * Vec3.Forward * 25, camera, pivot, 20,
            Vec3.Zero, Quat.Identity, null, false, false, 0);
        var script = new VirtualHandScript(_ => { });
        using (var file = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(side + " world 836 134 click\n")))
            script.Read(file);
        var samples = new MechanicusVr.Xr.HandSample[2];
        Vec3 Resolve(bool world, int px, int py)
        {
            Assert.True(world);
            var target = BoardProjection.Target(view, View.Width, View.Height, px, py);
            return rig.ToLocal(target.Point);
        }
        script.Tick(0, samples, Resolve);
        script.Tick(.1f, samples, Resolve);
        script.Tick(.2f, samples, Resolve);
        var hand = samples[index];
        Assert.Equal(1, hand.Select);
        var aim = view.Trace(rig.ToWorld(hand.AimPosition), rig.ToWorldRotation(hand.AimRotation) * Vec3.Forward);
        Near.Eq(view.Centre, aim.Point);
        Assert.True(Pair(aim, out int x, out int y));
        Assert.Equal(836, x);
        Assert.Equal(134, y);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlatformWallBehindBridgeCannotClaimTheMouseRay(bool wallFirst)
    {
        var hits = new BoardHits();
        var bridge = new BoardHit(view.Centre, 6, 1, 0);
        var wall = new BoardHit(view.Centre - Vec3.Up * 4, 11, 2, 37);
        if (wallFirst) hits.Add(wall, platformScenery: true);
        hits.Add(bridge);
        hits.Add(new BoardHit(view.Centre - Vec3.Up * 5, 12, 3, 37), platformScenery: true);
        if (!wallFirst) hits.Add(wall, platformScenery: true);

        view.Override = (x, y) => hits.Native;
        Assert.Equal(bridge, BoardProjection.Target(view, View.Width, View.Height, 836, 134));
        Assert.Equal(bridge, hits.Nearest);
        Assert.Equal(wall, hits.Platform);
        Assert.Null(hits.Rejection(true));
        Assert.True(Pair(hits.Nearest, out _, out _));
    }

    [Fact]
    public void PlatformSceneryAloneCannotTargetItsInteractiveParent()
    {
        var hits = new BoardHits();
        hits.Add(new BoardHit(new Vec3(2, -6, 8), 11, 3, 37), platformScenery: true);
        view.Override = (x, y) => hits.Native;
        Assert.False(BoardProjection.Target(view, View.Width, View.Height, 836, 134).Valid);
        Assert.False(hits.Nearest.Valid);
        Assert.Equal("platform-only", hits.Rejection(true));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void ForegroundOrTiedPlatformBlocksBothRays(float distance)
    {
        var hits = new BoardHits();
        hits.Add(new BoardHit(view.Centre, 6, 1, 0));
        hits.Add(new BoardHit(view.Centre + Vec3.Up * (6 - distance), distance, 2, 37), platformScenery: true);
        Assert.False(hits.Nearest.Valid);
        Assert.False(hits.Native.Valid);
        Assert.Equal("platform-occluded", hits.Rejection(false));
        Assert.Equal("platform-occluded", hits.Rejection(true));
    }

    [Fact]
    public void InvisiblePlatformBoundaryCanCoverBothAVisibleWarriorAndItsGround()
    {
        // Replay of night-grade 38652, 38698 and 46017. The game accepted the
        // move and attack in overview at the same obstructed desktop coordinates.
        var blocker = new BoardHit(view.Centre + Vec3.Up * 3, 30, 2, 37);
        var owner = new BoardHit(view.Centre - Vec3.Up * 7, 41, 3, 37);
        foreach (bool move in new[] {true, false})
        {
            var aim = new BoardHit(view.Centre, 33, 1, move ? 0 : -12);
            var context = move ? "GameContextBattleControlMe" :
                "GameContextBattleControlSkill GameContextBattleSkillAttackSingleTarget";
            var hits = new BoardHits();
            hits.Add(blocker, true);
            hits.Add(owner);
            hits.Add(aim);
            Assert.Equal("platform-occluded", hits.Rejection(true));
            hits = new BoardHits();
            hits.Add(blocker, true, BoardHits.ThroughPlatform(context));
            hits.Add(owner, false, BoardHits.ThroughPlatform(context));
            Assert.False(hits.Nearest.Valid);
            hits.Add(aim);
            Assert.Equal(blocker, hits.Ignored);
            Assert.Equal(aim, hits.Nearest);
            view.Override = (x, y) => hits.Native;
            Assert.True(Pair(aim, out _, out _));
            hits.Add(new BoardHit(view.Centre - Vec3.Up, 34, 4, -19));
            Assert.False(Pair(aim, out _, out _));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("GameContextBattleControlMe GameContextDungeonPauseMenu")]
    [InlineData("GameContextBattleControlSkill")]
    [InlineData("GameContextBattleControlSkill GameContextBattleSkillInteract")]
    [InlineData("GameContextBattleDeploy")]
    public void OtherPlatformInteractionsRetainOcclusion(string context) =>
        Assert.False(BoardHits.ThroughPlatform(context));

    [Fact]
    public void PlatformBehindRealTargetPreservesOtherOwnerChecks()
    {
        var hits = new BoardHits();
        var entity = new BoardHit(view.Centre, 3, 1, 12);
        hits.Add(new BoardHit(view.Centre - Vec3.Up * 2, 5, 3, 37), platformScenery: true);
        hits.Add(entity);
        Assert.Equal(entity, hits.Native);
        hits.Add(new BoardHit(view.Centre - Vec3.Up, 4, 2, 13));
        Assert.Equal("multiple-units", hits.Rejection(true));
        Assert.False(hits.Native.Valid);
    }

    [Fact]
    public void NativeUnitBehindFloorMakesTheMousePickAmbiguous()
    {
        var hits = new BoardHits();
        hits.Add(new BoardHit(view.Centre - Vec3.Up, 8, 23, 12));
        hits.Add(new BoardHit(view.Centre, 6, 1, 0));
        Assert.True(hits.Nearest.Valid);
        Assert.Equal(0, hits.Nearest.Unit);
        Assert.Equal("unit-behind-ground", hits.Rejection(true));
        Assert.False(hits.Native.Valid);
    }

    bool Pair(BoardHit aim, out int x, out int y, float error = .1f) =>
        BoardProjection.Pair(view, View.Width, View.Height, aim, error, out x, out y);

    [Fact]
    public void HudCanVetoTheRoundedClientPixelOnBothPaths()
    {
        var aim = new BoardHit(view.Centre, 3, 2, 0);
        bool Block(int x, int y) => x == 836 && y == 134;
        Assert.False(BoardProjection.Target(view, View.Width, View.Height, 836, 134, Block).Valid);
        Assert.False(BoardProjection.Pair(view, View.Width, View.Height, aim, .1f, out _, out _, Block));
        Assert.Equal(0, view.Casts);
        Assert.True(BoardProjection.Pair(view, View.Width, View.Height, aim, .1f, out _, out _, (x, y) => false));
        Assert.Equal(1, view.Casts);
    }

    [Fact]
    public void LowerFloorBeyondWalkway_StillUsesNativeRay()
    {
        var target = BoardProjection.Target(view, View.Width, View.Height, 780, 200);
        Near.Eq(3.02f, target.Point.Y);
        Assert.True(Pair(target, out var x, out var y));
        Assert.Equal(780, x);
        Assert.Equal(200, y);
    }

    [Fact]
    public void PixelRoundingAndTerrainDiscontinuity()
    {
        var aim = new BoardHit(view.Centre + Vec3.Right * .03f, 2, 2, 0);
        Assert.True(Pair(aim, out int x, out int y));
        Assert.Equal(837, x);
        Assert.Equal(134, y);
        Assert.False(Pair(aim, out _, out _, .005f));
        view.Override = (px, py) => new BoardHit(aim.Point, 3, 3, 0);
        Assert.False(Pair(aim, out _, out _)); // another step
        view.Override = (px, py) => new BoardHit(aim.Point + Vec3.Up, 3, 2, 0);
        Assert.False(Pair(aim, out _, out _)); // same mesh, further up the stairs
    }

    [Fact]
    public void NearestUnitWinsButNativeOcclusionOrWrongUnitRejects()
    {
        var hits = new BoardHits();
        var unit = new BoardHit(view.Centre, 4, 8, -12);
        var floor = new BoardHit(view.Centre - Vec3.Up, 6, 3, 0);
        hits.Add(unit);
        hits.Add(floor);
        Assert.Equal(-12, hits.Nearest.Unit);
        view.Override = (x, y) => new BoardHit(view.Centre, 6, 9, -12);
        Assert.True(Pair(hits.Nearest, out _, out _)); // another collider on that unit
        view.Override = (x, y) => new BoardHit(view.Centre, 6, 8, -13);
        Assert.False(Pair(hits.Nearest, out _, out _));
        view.Override = (x, y) => floor;
        Assert.False(Pair(hits.Nearest, out _, out _));
        view.Override = (x, y) => default;
        Assert.False(Pair(hits.Nearest, out _, out _));
    }

    [Fact]
    public void AmbiguousNativeComponentTargetsAreNotOrders()
    {
        var hits = new BoardHits();
        hits.Add(new BoardHit(view.Centre, 3, 1, 16));
        hits.Add(new BoardHit(view.Centre, 4, 2, 16));
        Assert.True(hits.Native.Valid);
        hits.Add(new BoardHit(view.Centre, 5, 3, 17));
        Assert.False(hits.Native.Valid);
        Assert.True(hits.Nearest.Valid);
    }

    [Fact]
    public void InvalidHitsAndOffScreenPointsNeverCast()
    {
        foreach (var hit in new[] {
            default(BoardHit), new BoardHit(Vec3.Zero, -1, 1, 0),
            new BoardHit(new Vec3(float.NaN, 1, 1), 1, 1, 0),
            new BoardHit(new Vec3(0, 100, -120), 1, 1, 0),
            new BoardHit(new Vec3(-90, 0, 0), 1, 1, 0) })
            Assert.False(Pair(hit, out _, out _));
        Assert.False(BoardProjection.Target(view, View.Width, View.Height, 1280, 1).Valid);
        Assert.False(BoardProjection.Target(view, View.Width, View.Height, 0, -1).Valid);
        Assert.Equal(0, view.Casts);
    }
}
