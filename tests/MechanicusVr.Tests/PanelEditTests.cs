using MechanicusVr.Core;
using Xunit;

public class PanelEditTests
{
    readonly PanelEdit edit = new PanelEdit();
    EditAction Step(int grip=0,int trigger=0,int confirm=0,int freshGrip=0,int freshTrigger=0,
        int tracked=3,int tabs=1,int reset=0,bool available=true,bool free=true) =>
        edit.Tick(available,free,grip,trigger,confirm,freshGrip,freshTrigger,tracked,tabs,reset,.5f,1);

    [Fact]
    public void OnlyFreshSoloGripOnHandleTakesOwnership()
    {
        Assert.Equal(EditAction.Pass,Step(1,freshGrip:1,tabs:0));
        Assert.Equal(EditAction.Pass,Step(1));
        Assert.Equal(EditAction.Pass,Step(3,freshGrip:3));
        Assert.Equal(EditAction.Pass,Step(1,freshGrip:1,free:false));
        Assert.Equal(EditAction.Pass,Step(1,freshGrip:1,available:false));
        Assert.Equal(EditAction.Begin,Step(2,freshGrip:2,tabs:2));
        Assert.Equal(1,edit.Hand);
        Assert.Equal(EditAction.Move,Step(3,2,tabs:0));
        Assert.Equal(EditAction.Store,Step(1,2,tabs:0));
        Assert.Equal(EditAction.Consume,Step(trigger:2));
        Assert.Equal(EditAction.Consume,Step(confirm:1));
        Assert.Equal(EditAction.Consume,Step());
        Assert.Equal(EditAction.Pass,Step(trigger:1,freshTrigger:1,tabs:0));
    }

    [Theory]
    [InlineData(1,true)]
    [InlineData(2,true)]
    [InlineData(3,false)]
    public void TrackingOrContextLossCancelsWithoutSaving(int tracking,bool live)
    {
        Assert.Equal(EditAction.Begin,Step(1,freshGrip:1));
        Assert.Equal(EditAction.Move,Step(3));
        Assert.Equal(EditAction.Cancel,Step(tracked:tracking,available:live));
        Assert.Equal(EditAction.Consume,Step(1));
        Assert.Equal(EditAction.Consume,Step());
        Assert.False(edit.Busy);
    }

    [Fact]
    public void EndTurnBodyUsesTriggerForGameAndGripForLayoutOnly()
    {
        Assert.Equal(EditAction.Pass,edit.Tick(true,true,0,1,0,0,1,3,0,0,0,1,1));
        Assert.Equal(EditAction.Begin,edit.Tick(true,true,1,0,0,1,0,3,0,0,0,1,1));
        Assert.Equal(EditAction.Move,Step(1,1,tabs:0));
        Assert.Equal(EditAction.Store,Step(trigger:1,tabs:0));
        Assert.Equal(EditAction.Consume,Step(trigger:1,tabs:0));
        Assert.Equal(EditAction.Consume,Step());
    }

    [Fact]
    public void ShortPullChangesThePinOnReleaseAndNeverReachesEndTurn()
    {
        Assert.Equal(EditAction.Press,Tap(trigger:1,fresh:1));
        Assert.Equal(EditAction.Consume,Tap(trigger:1,tabs:0));
        Assert.Equal(EditAction.Cycle,Tap(tabs:0));
        Assert.Equal(EditAction.Consume,Step());
        Assert.Equal(EditAction.Pass,Step(trigger:1,tabs:0,freshTrigger:1));
        Assert.Equal(EditAction.Pass,Step(trigger:1));
    }

    // Joe's 45 tab pulls on 22 Dec: 43 taps up to 0.21 s, two holds of 0.58 and 0.63 s.
    EditAction Tap(int grip=0,int trigger=0,int fresh=0,int tabs=1,int tracked=3,bool available=true) =>
        edit.Tick(available,true,grip,trigger,0,0,fresh,tracked,tabs,0,.1f,1,0,.3f);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void HeldTriggerOnTabMovesThePanelUntilRelease(int hand)
    {
        int other = 3^hand;
        Assert.Equal(EditAction.Press,Tap(trigger:hand,fresh:hand,tabs:hand));
        Assert.True(edit.Editing);
        Assert.False(edit.Dragging);
        Assert.Equal(EditAction.Consume,Tap(trigger:hand,tabs:0));
        Assert.InRange(edit.PressProgress,.3f,.4f);
        Assert.Equal(EditAction.Consume,Tap(trigger:hand,tabs:0));
        Assert.Equal(EditAction.Begin,Tap(trigger:hand,tabs:0));
        Assert.Equal(hand-1,edit.Hand);
        Assert.True(edit.Dragging);
        Assert.Equal(EditAction.Move,Tap(trigger:hand,tabs:0));
        Assert.False(edit.TwoHands);
        // The same fist closing is not a second hand.
        Assert.Equal(EditAction.Move,Tap(hand,hand,tabs:0));
        Assert.False(edit.TwoHands);
        Assert.Equal(EditAction.Move,Tap(other,hand,tabs:0));
        Assert.True(edit.TwoHands);
        Assert.Equal(EditAction.Move,Tap(trigger:3,tabs:0));
        Assert.True(edit.TwoHands);
        Assert.Equal(EditAction.Move,Tap(trigger:hand,tabs:0));
        Assert.False(edit.TwoHands);
        Assert.Equal(EditAction.Store,Tap(hand,tabs:0));
        Assert.Equal(EditAction.Consume,Tap(hand,tabs:0));
        Assert.Equal(EditAction.Consume,Tap(tabs:0));
        Assert.False(edit.Busy);
    }

    [Theory]
    [InlineData(2,true,false)]
    [InlineData(3,false,false)]
    [InlineData(2,true,true)]
    [InlineData(3,false,true)]
    public void LosingTheHandOrViewDuringAHeldTriggerSavesNothing(int tracked,bool live,bool moving)
    {
        Tap(trigger:1,fresh:1);
        for (int i=0; moving && i<4; i++) Tap(trigger:1);
        Assert.Equal(moving,edit.Dragging);
        Assert.Equal(EditAction.Cancel,Tap(trigger:1,tracked:tracked,available:live));
        Assert.Equal(EditAction.Consume,Tap(trigger:1));
        Assert.Equal(EditAction.Consume,Tap());
        Assert.False(edit.Busy);
    }

    [Fact]
    public void ResetRequiresContinuousHoldOnHome()
    {
        Assert.Equal(EditAction.Consume,Step(trigger:1,freshTrigger:1,tabs:0,reset:1));
        Assert.Equal(EditAction.Consume,Step(trigger:1,tabs:0,reset:1));
        Assert.Equal(.5f,edit.Progress);
        Assert.Equal(EditAction.Cancel,Step(trigger:1));
        Assert.Equal(EditAction.Consume,Step(trigger:1,reset:1));
        Assert.Equal(EditAction.Consume,Step());
        Assert.Equal(EditAction.Consume,Step(trigger:1,freshTrigger:1,tabs:0,reset:1));
        Assert.Equal(EditAction.Consume,Step(trigger:1,reset:1));
        Assert.Equal(EditAction.Reset,Step(trigger:1,reset:1));
        Assert.Equal(EditAction.Consume,Step(trigger:1,reset:1));
    }
}
