using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class AimCueTests
{
    [Fact]
    public void EarlyReleaseHasAnExpiryAndNeverAdvancesTheTurn()
    {
        var hold = new HoldToConfirm();
        Assert.False(hold.Tick(false,true,0,1,.5f));
        Assert.Equal("Hold to end turn",AimCue.EndTurn(hold).Label);
        Assert.False(hold.Tick(true,true,0,2,.5f));
        Assert.Equal("Release to cancel",AimCue.EndTurn(hold).Label);
        Assert.False(hold.Tick(true,true,.375f,2.375f,.5f));
        Assert.Equal(.5f,AimCue.EndTurn(hold).Fill);
        Assert.False(hold.Tick(false,true,.01f,2.4f,.5f));
        Assert.Equal("Cancelled",AimCue.EndTurn(hold).Label);
        Assert.False(hold.Tick(false,true,0,2.75f,.5f));
        Assert.Equal(HoldPrompt.Cancelled,hold.Prompt);
        Assert.False(hold.Tick(false,true,0,3,.5f));
        Assert.Equal(HoldPrompt.Ready,hold.Prompt);
    }

    [Fact]
    public void DelayNeverShowsTheGuardAndReentryRequiresANewHold()
    {
        var hold = new HoldToConfirm();
        Assert.False(hold.Tick(true,true,.2f,0,.5f));
        Assert.False(hold.Tick(true,false,.6f,.6f,.5f));
        Assert.False(AimCue.EndTurn(hold).Visible);
        Assert.False(hold.Tick(true,true,1,1.6f,.5f));
        Assert.Equal("Release trigger",AimCue.EndTurn(hold).Label);
        Assert.False(hold.Tick(false,true,0,2,.5f));
        Assert.True(hold.Tick(true,true,.75f,3,.5f));
        Assert.Equal("Hold complete",AimCue.EndTurn(hold).Label);
        Assert.Equal(1,AimCue.EndTurn(hold).Fill);
        Assert.False(hold.Tick(true,true,1,4,.5f));
        Assert.False(hold.Tick(false,true,0,5,.5f));
        Assert.Equal(HoldPrompt.Ready,hold.Prompt);
        hold.Reset();
        Assert.False(AimCue.EndTurn(hold).Visible);
    }

    static HandSample Tracked => new HandSample { Active=true, AimValid=true, Actions=HandActions.All };

    [Theory]
    [InlineData(XrBindings.Touch,0,"X Confirm   Y Cancel")]
    [InlineData(XrBindings.Touch,1,"A Confirm   B Cancel")]
    [InlineData(XrBindings.Index,0,"A Confirm   B Cancel")]
    [InlineData(XrBindings.Index,1,"A Confirm   B Cancel")]
    public void PendingMoveUsesActualHandAndProfile(string profile,int hand,string label)
    {
        foreach (string target in new[]{"table","screen",
            "UI/Canvas/Shaker/HUDContainerBattle/HUDMoveValidation(Clone)/Pivot/BtnValidate"})
        {
            var cue = AimCue.For(ActionConfirm.Move,target,0,true,hand,profile,Tracked);
            Assert.Equal(label,cue.Label);
            Assert.False(cue.Snapped);
        }
    }

    [Fact]
    public void NeverAdvertiseInactiveActionsOrAnUnavailableMove()
    {
        var h = Tracked;
        AimCue Cue(bool ready) => AimCue.For(ActionConfirm.Move,"table",0,ready,0,XrBindings.Touch,h);
        Assert.Equal("Y Cancel",Cue(false).Label);
        h.Actions = HandActions.Confirm;
        Assert.Equal("X Confirm",Cue(true).Label);
        Assert.False(Cue(false).Visible);
        h.Actions = HandActions.Back;
        Assert.Equal("Y Cancel",Cue(true).Label);
        h.AimValid = false;
        Assert.False(Cue(true).Visible);
    }

    [Theory]
    [InlineData(EnemyTile.Attack,-22,true)]
    [InlineData(EnemyTile.Attack,0,false)]
    [InlineData(EnemyTile.Attack+"ChainConeArea",-22,false)]
    [InlineData("GameContextBattleControlSkill GameContextBattleSkillAttackLineThroughtTargets",0,false)]
    public void OnlyAnAssistedSingleTargetGetsBrackets(string context,int unit,bool expected)
    {
        var cue = AimCue.For(context,"table",unit,true,0,XrBindings.Touch,Tracked);
        Assert.Equal(expected,cue.Snapped);
        Assert.Equal("Y Cancel",cue.Label);
    }

    [Theory]
    [InlineData("GameContextBattleControlMe","table")]
    [InlineData(ActionConfirm.Move,"UI/EndTurn")]
    [InlineData(EnemyTile.Attack,"UI/Skill")]
    [InlineData(EnemyTile.Attack+" GameContextDungeonPauseMenu","table")]
    [InlineData("GameContextMainMenu","screen")]
    [InlineData(EnemyTile.Attack,null)]
    public void NoPromptsOverUnrelatedControlsAndLayers(string context,string target) =>
        Assert.False(AimCue.For(context,target,14,true,0,XrBindings.Touch,Tracked).Visible);

    [Fact]
    public void UnknownProfileNeverGuessesLettersAndLostTrackingClearsEverything()
    {
        Assert.Null(AimCue.For(EnemyTile.Attack,"table",14,true,0,"unsupported",Tracked).Label);
        Assert.False(AimCue.For(EnemyTile.Attack,"table",14,true,0,XrBindings.Touch,default).Visible);
    }

    [Fact]
    public void SizeTracksDepthAndTheCentreRemainsOnTheSelectedPoint()
    {
        var q = Quat.AxisAngle(Vec3.Right,.6f);
        var head = new Vec3(.2f,1,0);
        var forward = q*Vec3.Forward;
        var point = head + forward + Vec3.Right*.4f;
        Assert.True(AimCue.Layout(point,head,q,.25f,out var near));
        Assert.True(AimCue.Layout(point+forward,head,q,.25f,out var far));
        Assert.Equal(point,near.At(.5f,.5f));
        Assert.Equal(2*near.Width,far.Width,5);
        Assert.False(AimCue.Layout(head-forward,head,q,.25f,out _));
        Assert.False(AimCue.Layout(point,head,q,float.NaN,out _));
    }

    [Fact]
    public void AFingerIsToldToLift()
    {
        var hold = new HoldToConfirm();
        Assert.False(AimCue.EndTurnPush(hold).Visible);
        hold.Tick(true,true,0,0,1);
        hold.Tick(true,true,.375f,.375f,1);
        Assert.Equal("Lift to cancel",AimCue.EndTurnPush(hold).Label);
        Assert.Equal(.5f,AimCue.EndTurnPush(hold).Fill);
        hold.Tick(false,true,.01f,.4f,1);
        Assert.Equal("Cancelled",AimCue.EndTurnPush(hold).Label);
    }
}
