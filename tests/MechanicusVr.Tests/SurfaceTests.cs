using Xunit;
using MechanicusVr.Core;

public class SurfaceTests
{
    [Fact]
    public void FirstPlacementManualRecenterAndDistantMenuRescueStillWork()
    {
        Assert.True(Surface.CenterSeat(false,false,true,0,.8f));
        Assert.True(Surface.CenterSeat(true,true,true,0,.8f));
        Assert.True(Surface.CenterSeat(true,false,false,.81f,.8f));
        Assert.False(Surface.CenterSeat(true,false,false,.8f,.8f));
    }

    [Theory]
    [InlineData("UIEnd/BtnDelayTurn",false,true)]
    [InlineData("UIEnd/BtnDelayTurn",true,false)]
    [InlineData("UIEnd/BtnDelayTurn",null,true)]
    [InlineData("UIEnd/BtnEndTurn",null,true)]
    [InlineData("HUD/Button",null,false)]
    public void GuardTheActionOfTheSharedTurnButton(string path,bool? delay,bool expected)
    {
        Assert.Equal(expected,HoldToConfirm.Guards(path,delay));
    }

    [Theory]
    [InlineData("GameContextBattleControlMe GameContextDungeonTutorial", true)]
    [InlineData("GameContextBattleDeploy", true)]
    [InlineData("GameContextDialog", false)]
    [InlineData("GameContextBattleControlMe GameContextDialog", false)]
    [InlineData("GameContextBattleControlMe GameContextPause", false)]
    [InlineData("GameContextBattleControlMe GameContextDungeonPauseMenu GameContextSettings", false)]
    [InlineData("GameContextBattleControlMe GameContextDungeonPauseMenu GameContextLoadGame", false)]
    [InlineData("GameContextBattleControlMe GameContextSettings", false)]
    [InlineData("GameContextIntro", false)]
    [InlineData("GameContextMainMenu", false)]
    [InlineData("", false)]
    public void OnlyAPlayableBattleUsesTheDungeonLens(string context, bool expected)
    {
        Assert.Equal(expected, Surface.Table(context, Surface.Battle));
        Assert.False(Surface.Table(context, "PartIntroFaustinius/Main Camera"));
    }

    [Theory]
    [InlineData(0,0)]
    [InlineData(1279,719)]
    [InlineData(674,291)]
    public void TiltedPanelHitsSamePixelFromEitherHand(int x,int y)
    {
        var panel = new Surface(new Vec3(0,0,1.1f), Quat.AxisAngle(Vec3.Up,.22f), 1.6f,1280,720);
        foreach (var origin in new[] {new Vec3(-.28f,-.4f,.2f), new Vec3(.28f,-.4f,.2f)})
        {
            Vec3 target = panel.Pixel(x,y);
            Assert.True(panel.Hit(origin,(target-origin).Normalized,out var px,out var py,out var end));
            Assert.Equal(x,px);
            Assert.Equal(y,py);
            Assert.True((end-target).Length < .00001f);
        }
    }

    [Fact]
    public void TurnTransitionKeepsTheBoardUnlessAModalAppears()
    {
        Assert.True(Surface.Table("",Surface.Battle,true));
        Assert.True(Surface.Table("GameContextDungeonTutorial",Surface.Battle,true));
        Assert.False(Surface.Table("GameContextDungeonTutorial",Surface.Battle,false));
        Assert.False(Surface.Table("GameContextDialog",Surface.Battle,true));
        Assert.False(Surface.Table("GameContextDungeonPauseMenu",Surface.Battle,true));
    }

    [Fact]
    public void NoSelectionBehindLaserOrPastPanelEdges()
    {
        var p = new Surface(Vec3.Forward,Quat.Identity,2,1280,720);
        Assert.False(p.Hit(Vec3.Zero,-Vec3.Forward,out _,out _,out _));
        Assert.False(p.Hit(Vec3.Zero,Vec3.Right,out _,out _,out _));
        Assert.False(p.Hit(Vec3.Zero,Vec3.Forward+Vec3.Right*1.1f,out _,out _,out _));
    }
}
