using MechanicusVr.Core;
using Xunit;

public class PanelHoverTests
{
    readonly PanelHover hover = new PanelHover();
    const string Credits = "GameContextMainMenu GameContextMainMenuCredits:panel";
    static readonly PanelHover.Ray Miss = new(false,false), Hit = new(true,false), Click = new(true,true);

    [Theory]
    [InlineData(1, true, "GameContextBattleControlMe:table")]
    [InlineData(0, true, "GameContextBattleControlMe GameContextBattleSkillAttackSingleTarget:table")]
    [InlineData(0, false, "GameContextBattleControlMe:panel")]
    [InlineData(1, false, "GameContextBattleControlMe GameContextBattleConfirmMove:panel")]
    public void IdleHandCannotStealAMissedBattleRay(int owner, bool table, string context)
    {
        bool automatic = PanelHover.Automatic(table,context);
        Assert.Equal(owner,PanelHover.Choose(owner,false,automatic,Miss,Hit));
        Assert.False(automatic); // Also disables motion-based transfer in tactical overview.
        Assert.Equal(1-owner,PanelHover.Choose(owner,false,automatic,Miss,Click));
        Assert.Equal(1-owner,PanelHover.Choose(owner,false,automatic,Hit,Click));
        Assert.Equal(owner,PanelHover.Choose(owner,true,automatic,Hit,Click));
        Assert.Equal(owner,PanelHover.Choose(owner,false,automatic,Hit,new(false,true)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void SimultaneousTriggersDoNotAlternateHands(int owner)
    {
        int chosen = owner;
        for (int i = 0; i < 4; i++)
        {
            chosen = PanelHover.Choose(chosen,false,false,Click,Click);
            Assert.Equal(owner,chosen);
        }
    }

    [Theory]
    [InlineData(Credits)]
    [InlineData("GameContextBattleControlMe GameContextDungeonPauseMenu:panel")]
    public void MenusStillFollowTheOnlyValidRay(string context)
    {
        bool automatic = PanelHover.Automatic(false,context);
        Assert.True(automatic);
        Assert.Equal(0,PanelHover.Choose(1,false,automatic,Miss,Hit));
        Assert.Equal(1,PanelHover.Choose(1,true,automatic,Miss,Hit));
    }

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
