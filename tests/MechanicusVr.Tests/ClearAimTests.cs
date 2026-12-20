using MechanicusVr.Core;
using Xunit;

public class ClearAimTests
{
    const string Deploy = "GameContextBattleDeploy";

    [Theory]
    [InlineData(Deploy)]
    [InlineData("GameContextBattleControlMe")]
    [InlineData("GameContextBattleControlSkill GameContextBattleSkillAttackSingleTarget")]
    public void ClickThroughOverlappingHudForOneActionOnly(string context)
    {
        var mode = new ClearAim();
        mode.Update(true, context, true, false);
        Assert.True(mode.Hidden);
        mode.Update(true, context, false, false);
        mode.Update(true, context, false, true);
        mode.Update(true, context, true, true);
        Assert.True(mode.Hidden);
        mode.Update(true, context, false, false);
        Assert.False(mode.Hidden);
        mode.Update(true, context, true, true);
        Assert.False(mode.Hidden);
    }

    [Theory]
    [InlineData(false, Deploy)]
    [InlineData(true, "GameContextBattleControlMe GameContextBattleConfirmMove")]
    [InlineData(true, "GameContextBattleControlMe GameContextDungeonTutorial")]
    [InlineData(true, "GameContextBattleDeploy GameContextDialog")]
    [InlineData(true, "GameContextBattleControlMe GameContextPause")]
    [InlineData(true, "GameContextExplorationIdle")]
    [InlineData(true, "")]
    public void RestoreBeforeAnotherContextOrOnLostInput(bool valid, string next)
    {
        var mode = new ClearAim();
        mode.Update(true, Deploy, true, false);
        mode.Update(valid, next, true, false);
        Assert.False(mode.Hidden);
    }

    [Fact]
    public void CancelWithoutClick()
    {
        var mode = new ClearAim();
        mode.Update(true, Deploy, true, false);
        mode.Update(true, Deploy, true, false);
        Assert.False(mode.Hidden);
    }
}
