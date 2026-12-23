using MechanicusVr.Core;
using Xunit;

public class TileAimTests : IBoardView, IPointerSink
{
    const int Enemy = -17;
    static readonly Vec3 Pivot = new Vec3(0,.3f,0);
    static BoardHit Ground(float x,float z) => new BoardHit(new Vec3(x,0,z),4,1,0);
    public Vec3 Project(Vec3 p) => new Vec3(100 + p.X*100,100 + p.Z*100 + p.Y*50,1);
    int nativeUnit = Enemy;
    BoardHit IBoardView.Native(int x,int y) => x == 100 && y == 115
        ? new BoardHit(Pivot,3,2,nativeUnit) : Ground((x-100)/100f,(y-100)/100f);

    [Theory]
    [InlineData(.49f,.49f)]
    [InlineData(-.49f,.45f)]
    [InlineData(0,-.49f)]
    public void EdgeOfOccupiedTileResolvesToItsSmallEnemy(float x,float z)
    {
        var aim = Ground(x,z);
        Assert.True(BoardProjection.Pair(this,300,300,aim,.1f,out int px,out int py));
        Assert.Equal(0,BoardProjection.Target(this,300,300,px,py).Unit);
        Assert.True(EnemyTile.Eligible(EnemyTile.Attack,aim));
        var tile = Find(aim.Point);
        var hit = tile.Project(this,300,300,Sight(Enemy),null,out px,out py);
        Assert.Equal(Enemy,hit.Unit);
        Assert.Equal(Enemy,BoardProjection.Target(this,300,300,px,py).Unit);
    }

    static BoardHit Sight(int unit) => new BoardHit(Pivot,2,18,unit);

    const int Hatch = 150438;
    static BoardHits Ray(BoardHit hit, bool hatch = false)
    {
        var hits = new BoardHits();
        hits.Add(hit,scarabHatch:hatch);
        return hits;
    }

    [Fact]
    public void SingleTargetCanKeepTheExactPixelAcrossDifferentFacesOfTheSameHostile()
    {
        var hand = new BoardHit(new Vec3(.87f,.49f,6.1f),1.39f,-134994,Enemy);
        var native = new BoardHit(new Vec3(.41f,1.5f,6.49f),28.68f,-134994,Enemy);
        Assert.False(hand.Matches(native,.1f));
        var tile = Find(Vec3.Zero);
        Assert.Equal(TilePick.Direct,tile.Recover(EnemyTile.Attack,Ray(hand),Ray(native)));
        Assert.Equal(TilePick.None,tile.Recover("GameContextBattleControlMe",Ray(hand),Ray(native)));
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,Ray(Sight(21)),Ray(native)));
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,Ray(hand),Ray(Sight(21))));
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,Ray(hand),Ray(Ground(0,0))));
        Assert.Equal(TilePick.None,default(EnemyTile).Recover(EnemyTile.Attack,Ray(hand),Ray(native)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAnIdentifiedHatchBehindTheEnemyPermitsANewSightPixel(bool reverse)
    {
        var tile = Find(Vec3.Zero);
        var hatch = new BoardHit(Vec3.Zero,3,19,Hatch);
        var hand = Ray(Sight(Enemy));
        var native = new BoardHits();
        if (reverse) native.Add(hatch,scarabHatch:true);
        native.Add(Sight(Enemy));
        if (!reverse) native.Add(hatch,scarabHatch:true);
        Assert.False(native.Native.Valid);
        Assert.Equal(TilePick.Surface,tile.Recover(EnemyTile.Attack,hand,native));
        Assert.Equal(TilePick.Surface,tile.Recover(EnemyTile.Attack,Ray(hatch,true),native));
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,Ray(hatch),native));
        native.Add(new BoardHit(Vec3.Zero,5,20,21));
        native.Add(hatch,scarabHatch:true);
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,hand,native));
    }

    [Fact]
    public void WrongLayerOccluderOrHiddenUnitCannotRedirectAnAttack()
    {
        var tile = Find(Vec3.Zero);
        var hatch = new BoardHit(Vec3.Zero,3,19,Hatch);
        var hand = Ray(Sight(Enemy));
        var behind = hand;
        behind.Add(hatch);
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,hand,behind));
        var blocked = hand;
        blocked.Add(new BoardHit(Vec3.Zero,1,19,Hatch),scarabHatch:true);
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,hand,blocked));
        var plate = Ray(hatch,true);
        Assert.Equal(TilePick.Surface,tile.Recover(EnemyTile.Attack,plate,plate));
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,plate,Ray(Sight(21))));
        tile.Add(21,true,2,false,Pivot);
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,plate,plate));
    }

    [Fact]
    public void SameHatchContactMayRedirectOnlyWhenTheOtherOwnerIsItsOccupant()
    {
        var tile = Find(Vec3.Zero);
        var plate = Ray(new BoardHit(Vec3.Zero,1,19,Hatch),true);
        var native = plate;
        native.Add(Sight(Enemy));
        Assert.False(native.Native.Valid);
        Assert.Equal(TilePick.Surface,tile.Recover(EnemyTile.Attack,plate,native));
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,Ray(Sight(Enemy)),native));
        var other = plate;
        other.Add(Sight(21));
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,plate,other));
        var far = Ray(new BoardHit(new Vec3(1,0,0),1,19,Hatch),true);
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,far,native));
        native.Add(Sight(21));
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,plate,native));
    }

    [Fact]
    public void RoundingOffTheSilhouetteMayRetryButNotPastAPlatform()
    {
        var tile = Find(Vec3.Zero);
        var hand = Ray(Sight(Enemy));
        var native = new BoardHits();
        Assert.Equal(TilePick.Surface,tile.Recover(EnemyTile.Attack,hand,native));
        native.Add(Sight(25),platformScenery:true);
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,hand,native));
        native.Add(Sight(Enemy));
        Assert.Equal(TilePick.None,tile.Recover(EnemyTile.Attack,hand,native));
    }

    [Fact]
    public void NewSightPixelMustIndependentlyPassVisibilityAndHudChecks()
    {
        var tile = new EnemyTile();
        tile.Add(Enemy,true,4,true,Vec3.Zero);
        Assert.False(tile.Project(this,300,300,Sight(Enemy),null,out _,out _).Valid);
        Assert.Equal(Enemy,tile.Project(this,300,300,Sight(Enemy),null,out int x,out int y,true).Unit);
        Assert.Equal((100,184),(x,y));
        Assert.False(tile.Project(this,300,300,Sight(21),null,out _,out _,true).Valid);
        Assert.False(tile.Project(this,300,300,Sight(Enemy),(u,v)=>u==100 && v==184,out _,out _,true).Valid);
        nativeUnit = 21;
        Assert.False(tile.Project(this,300,300,Sight(Enemy),null,out _,out _,true).Valid);
    }

    static EnemyTile Find(Vec3 p)
    {
        var tile = new EnemyTile();
        if (EnemyTile.Contains(p,new Vec3(-.5f,0,-.5f),new Vec3(.5f,0,.5f),.1f))
            tile.Add(Enemy,true,4,true,Pivot);
        if (EnemyTile.Contains(p,new Vec3(.5f,0,-.5f),new Vec3(1.5f,0,.5f),.1f))
            tile.Add(21,true,10,true,new Vec3(1,1,0));
        return tile;
    }

    [Theory]
    [InlineData(.499f,0,Enemy)]
    [InlineData(.5f,0,0)]
    [InlineData(.501f,0,21)]
    [InlineData(-.51f,0,0)]
    [InlineData(0,3,0)]
    [InlineData(0,-3,0)]
    [InlineData(float.NaN,0,0)]
    public void NoCrossingTileBoundariesOrFloors(float x,float height,int expected) =>
        Assert.Equal(expected,Find(new Vec3(x,height,0)).Unit);

    [Theory]
    [InlineData("GameContextBattleControlMe")]
    [InlineData("GameContextBattleDeploy")]
    [InlineData("GameContextBattleControlSkill GameContextBattleSkillAttackConeAreaTargetsPrepare")]
    [InlineData("GameContextBattleControlSkill GameContextBattleSkillAttackLineThroughtTargets")]
    [InlineData(EnemyTile.Attack+"ChainConeArea")]
    [InlineData(EnemyTile.Attack+" GameContextDungeonPauseMenu")]
    [InlineData(null)]
    public void NeverAssistOtherModes(string context) =>
        Assert.False(EnemyTile.Eligible(context,Ground(0,0)));

    [Fact]
    public void DirectHitsAndInvalidRaysStayOutOfTileSelection()
    {
        Assert.False(EnemyTile.Eligible(EnemyTile.Attack,Sight(21)));
        Assert.False(EnemyTile.Eligible(EnemyTile.Attack,default));
    }

    [Fact]
    public void DuplicateTurnsAreOneOccupantButOverlappingUnitsAreAmbiguous()
    {
        var tile = Find(Vec3.Zero);
        tile.Add(Enemy,true,4,true,Pivot);
        Assert.Equal(Enemy,tile.Unit);
        tile.Add(21,true,3,true,Pivot);
        Assert.Equal(0,tile.Unit);
        tile.Add(Enemy,true,4,true,Pivot);
        Assert.Equal(0,tile.Unit);
    }

    [Theory]
    [InlineData(false,4,true)]
    [InlineData(true,0,true)]
    [InlineData(true,-1,true)]
    [InlineData(true,4,false)]
    public void ExcludesInactiveDeadOrNonHostileUnits(bool active,int hp,bool hostile)
    {
        var tile = new EnemyTile();
        tile.Add(Enemy,active,hp,hostile,Pivot);
        Assert.Equal(0,tile.Unit);
    }

    [Theory]
    [InlineData(Enemy,Enemy,true)]
    [InlineData(Enemy,21,false)]
    [InlineData(21,Enemy,false)]
    [InlineData(0,Enemy,false)]
    [InlineData(Enemy,0,false)]
    public void PanelAndObstructionsVetoTheRedirect(int seen,int native,bool covered)
    {
        nativeUnit = native;
        var tile = Find(Vec3.Zero);
        Assert.False(tile.Project(this,300,300,Sight(seen),
            (x,y) => covered && x == 100 && y == 184,out _,out _).Valid);
    }

    [Fact]
    public void OffscreenOrAmbiguousNativeTargetDoesNotSnap()
    {
        var tile = Find(Vec3.Zero);
        Assert.False(tile.Project(this,80,80,Sight(Enemy),null,out _,out _).Valid);
        Assert.False(tile.Project(this,300,300,default,null,out _,out _).Valid);
    }

    [Theory]
    [InlineData(101,184)]
    [InlineData(100,185)]
    public void NearbyMouseSampleCannotAuthorizeAnotherPixel(int ux,int uy)
    {
        var p = new PointerDelivery(this);
        void Step(float now,int x,int y,bool pressed) =>
            p.Tick(true,100,184,pressed,false,0,EnemyTile.Attack+":table",
                now,x,y,false,"table",assistedUnit:Enemy);
        Step(0,100,184,false);
        Step(.01f,100,184,true);
        Step(.1f,ux,uy,true);
        Assert.Equal(0,downs);
        Step(.11f,100,184,true);
        Assert.Equal(1,downs);
    }

    int downs, ups;
    public bool Send(PointerEvent e,int x,int y,bool held)
    {
        if (e == PointerEvent.Down) downs++;
        if (e == PointerEvent.Up) ups++;
        if (held || e == PointerEvent.Down || e == PointerEvent.Up)
            Assert.Equal((100,184),(x,y));
        return true;
    }

    [Theory]
    [InlineData(21,100,0)]
    [InlineData(0,100,0)]
    [InlineData(Enemy,102,0)]
    [InlineData(Enemy,100,1)]
    public void DelayedClickCannotChangeVictimOrDragToANeighbour(int next,int nextX,int expected)
    {
        var p = new PointerDelivery(this);
        for (int i=0; i<24; i++)
        {
            int unit = i < 2 ? Enemy : i < 6 ? next : 21;
            int px = i < 2 ? 100 : i < 6 ? nextX : 150;
            p.Tick(true,px,184,i > 0 && i < 12,false,0,EnemyTile.Attack+":table",
                i*.02f,100,184,downs > ups,"table",assistedUnit:unit);
        }
        Assert.Equal(expected,downs);
        Assert.Equal(downs,ups);
    }
}
