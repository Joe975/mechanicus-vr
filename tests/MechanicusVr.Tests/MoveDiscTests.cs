using MechanicusVr.Core;
using Xunit;

public class MoveDiscTests
{
    const string Move = "GameContextBattleControlMe GameContextBattleConfirmMove";
    const string Tick = "UI/Canvas/Shaker/HUDContainerBattle/HUDMoveValidation(Clone)/Pivot/BtnValidate";

    static MoveDisc Disc(int id = 42, int x = 648, float size = 26, int scale = 1)
    {
        var tick = new MoveShortcut();
        tick.Accept(Move,1,id,Tick,x*scale,313*scale,true);
        return new MoveDisc(tick,1280*scale,720*scale,size);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void DrawnBoundaryMatchesRayIncludingTheRecordedOverviewMiss(int scale)
    {
        var d = Disc(scale:scale);
        Assert.Equal(26*scale,d.Radius);
        Assert.True(d.Hit(669*scale,313*scale,null,false));
        Assert.True(d.Hit(674*scale,313*scale,null,false));
        Assert.False(d.Hit(674*scale+1,313*scale,null,false));
        Assert.False(d.Hit(669*scale,334*scale,null,false));
        Assert.True(d.Hit(648*scale,313*scale,Tick,false));
        Assert.False(d.Hit(669*scale,313*scale,"UI/Other",false));
        Assert.False(d.Hit(669*scale,313*scale,null,true));
    }

    [Fact]
    public void NoPartialStaleOrInvisibleTarget()
    {
        Assert.False(Disc(x:20).Visible);
        Assert.False(Disc(id:0).Visible);
        Assert.False(Disc(size:0).Visible);
        Assert.False(Disc(size:float.NaN).Visible);
        Assert.False(default(MoveDisc).Hit(0,0,null,false));
        var held = Disc();
        Assert.True(held.Same(Disc()));
        Assert.False(held.Same(Disc(id:43)));
        Assert.False(held.Same(Disc(x:649)));
        Assert.False(held.Same(Disc(size:22)));
        Assert.False(held.Same(default));
    }
}
