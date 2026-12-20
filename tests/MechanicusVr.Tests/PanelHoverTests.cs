using MechanicusVr.Core;
using Xunit;

public class PanelHoverTests
{
    readonly PanelHover hover = new PanelHover();
    const string Credits = "GameContextMainMenu GameContextMainMenuCredits:panel";

    bool Move(int lx,int rx, bool free=true,string context=Credits, int owner=0) =>
        hover.Transfer(free,context,owner,lx,444,rx,349,32,8);

    [Fact]
    public void RightLaserCanScrollAfterLeftOpenedCredits()
    {
        Assert.False(Move(286,286));
        Assert.True(Move(286,644));
        Assert.False(Move(286,644,owner:1));
        Assert.False(Move(288,646,owner:1));
        Assert.True(Move(680,646,owner:1));
    }

    [Fact]
    public void SmallerMovementsAddUpWhenCurrentHandRests()
    {
        Assert.False(Move(100,100));
        Assert.False(Move(102,117));
        Assert.False(Move(100,127));
        Assert.True(Move(101,136));
    }

    [Fact]
    public void NoStealOnDragOrFocusReturnOrContextChange()
    {
        Assert.False(Move(100,100));
        Assert.False(Move(100,422,false));
        Assert.False(Move(100,444));
        Assert.False(Move(100,799,true,"another"));
        Assert.False(Move(100,422));
        Assert.False(Move(110,500));
        Assert.False(Move(111,502));
    }

    [Fact]
    public void DisabledOrJitterCannotFlipHands()
    {
        for(int i=0;i<35;i++) Assert.False(Move(200+i%3,644+i%7));
        Assert.False(hover.Transfer(true,Credits,0,200,444,1096,349,0,8));
    }
}
