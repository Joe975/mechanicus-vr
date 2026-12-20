using MechanicusVr.Core;
using Xunit;

public class ActionConfirmTests
{
    const string Move = "GameContextBattleControlMe GameContextBattleConfirmMove";
    const string Root = "UI/Canvas/Shaker/HUDContainerBattle/HUDMoveValidation(Clone)";
    const string Attack = "GameContextBattleControlSkill GameContextBattleSkillAttackSingleTarget";
    const string Use = "GameContextBattleControlSkillUse";
    const string UseButton = "UI/Canvas/Shaker/Battle/UIBottomBar/SkillBarContainer/UISkills/Pivot/" +
        "SkillInfoContainer/PR_Skill_Infos(Clone)/Content/Stat_Use/BtnBackGame";

    [Theory]
    [InlineData(Move, Root + "/Pivot/BtnValidate")]
    [InlineData(Move, Root + "[1]/Pivot/BtnValidate")]
    [InlineData(Move, Root + "[12]/Pivot/BtnValidate")]
    [InlineData(Attack, "screen")]
    [InlineData(Attack + "ChainConeArea", "table")]
    [InlineData("GameContextBattleControlSkill GameContextBattleSkillServoskull", "table")]
    [InlineData(Use, UseButton)]
    public void AcceptsPendingMoveAndSkill(string context, string target) =>
        Assert.True(ActionConfirm.Allowed(context, target));

    [Theory]
    [InlineData("GameContextMainMenu", "screen")]
    [InlineData("GameContextBattleDeploy", "table")]
    [InlineData("GameContextBattleControlMe", "table")]
    [InlineData(Move, Root + "/Other/Pivot/BtnValidate")]
    [InlineData(Move, Root + "[]/Pivot/BtnValidate")]
    [InlineData(Move, "table")]
    [InlineData(Attack, "UI/BtnEndTurn")]
    [InlineData(Attack, UseButton)]
    [InlineData(Attack + " GameContextDungeonTutorial", "table")]
    [InlineData(Use, "screen")]
    [InlineData("GameContextBattleControlSkill GameContextBattleSkillBar", "screen")]
    [InlineData("GameContextWarning", "UI/Canvas/Shaker/WindowsContainer/WarningWindow/WindowC/BG/Content/BtnValidate")]
    [InlineData(null, null)]
    public void CannotOperateUnrelatedUiOrLayer(string context, string target) =>
        Assert.False(ActionConfirm.Allowed(context, target));
}
