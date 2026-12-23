using MechanicusVr.Core;
using Xunit;

public class MoveShortcutTests
{
    const string Move = "GameContextBattleControlMe GameContextBattleConfirmMove";
    const string Tick = "UI/Canvas/Shaker/HUDContainerBattle/HUDMoveValidation(Clone)/Pivot/BtnValidate";

    [Theory]
    [InlineData("table")]
    [InlineData("screen")]
    [InlineData(null)]
    public void FreshConfirmCanSelectThePendingMoveWithoutAimingAtTheTick(string aim)
    {
        Assert.True(MoveShortcut.FreeAim(aim,false));
        Assert.Equal(0,MoveShortcut.Hand(Move,1,true,false));
        var route = new MoveShortcut();
        Assert.True(route.Accept(Move,1,42,Tick,650,120,true));
        Assert.Equal(Tick,route.Path);
        Assert.False(ActionConfirm.Allowed(Move,aim));
    }

    [Fact]
    public void OnlyFreshPressInExactMoveContextAndOwnerWinsTie()
    {
        Assert.Equal(-1,MoveShortcut.Hand(Move,1,false,false));
        Assert.Equal(-1,MoveShortcut.Hand(Move+" GameContextWarning",0,true,false));
        Assert.Equal(-1,MoveShortcut.Hand("GameContextBattleControlMe",1,false,true));
        Assert.Equal(1,MoveShortcut.Hand(Move,0,false,true));
        Assert.Equal(0,MoveShortcut.Hand(Move,0,true,true));
        Assert.Equal(1,MoveShortcut.Hand(Move,1,true,true));
        Assert.False(MoveShortcut.FreeAim(Tick,true));
        Assert.False(MoveShortcut.FreeAim("UI/EndTurn",false));
        Assert.False(MoveShortcut.FreeAim(null,true));
    }

    // Joe, 22 Dec t=685.2. The ray ended on the transparent border of the tick.
    [Fact]
    public void TheTicksOwnBorderCountsAsAimingAtTheMove()
    {
        Assert.True(MoveShortcut.FreeAim(null,true,PanelPart.Move));
        Assert.False(MoveShortcut.FreeAim(null,true,PanelPart.EndTurn));
        Assert.False(MoveShortcut.FreeAim("UI/EndTurn",true,PanelPart.Move));
    }

    [Fact]
    public void ARefusedConfirmGivesItsReason()
    {
        Assert.Equal("another input is active",MoveShortcut.Refusal(false,true,true));
        Assert.Equal("previous click still in progress",MoveShortcut.Refusal(true,false,true));
        Assert.Equal("aimed at another control",MoveShortcut.Refusal(true,true,false));
        Assert.Equal("no clear move tick",MoveShortcut.Refusal(true,true,true));
    }

    [Fact]
    public void NoAmbiguousCoveredOrSubstitutedButton()
    {
        var route = new MoveShortcut();
        Assert.False(route.Accept(Move,0,0,null,0,0,false));
        Assert.False(route.Accept(Move,2,42,Tick,650,120,true));
        Assert.False(route.Accept(Move,1,42,Tick,650,120,false));
        Assert.False(route.Accept(Move,1,42,"UI/Window/BtnValidate",650,120,true));
        Assert.False(route.Active);
        Assert.True(route.Accept(Move,1,42,Tick,650,120,true));
        Assert.False(route.Accept(Move,1,43,Tick,650,120,true));
        Assert.False(route.Accept(Move,1,42,Tick,651,120,true));
        Assert.False(route.Accept(Move+" GameContextWarning",1,42,Tick,650,120,true));
        Assert.True(route.Accept(Move,1,42,Tick,650,120,true));
    }

    sealed class Sink : IPointerSink
    {
        public int Downs, Ups;
        public bool Send(PointerEvent e,int x,int y,bool held)
        {
            if (e == PointerEvent.Down || e == PointerEvent.Up)
            {
                Assert.Equal(650,x);
                Assert.Equal(120,y);
                if (e == PointerEvent.Down) Downs++; else Ups++;
            }
            return true;
        }
    }

    [Theory]
    [InlineData(":panel",false)]
    [InlineData(":table",false)]
    [InlineData(":panel",true)]
    [InlineData(":table",true)]
    public void HeldConfirmDeliversOneTapUnlessCoveredDuringDelay(string view,bool cover)
    {
        var sink = new Sink();
        var pointer = new PointerDelivery(sink);
        var button = new AnalogButton();
        var route = new MoveShortcut();
        for (int i = 0; i < 25; i++)
        {
            button.Update(true,i > 0 ? 1 : 0,default);
            bool start = MoveShortcut.Hand(Move,0,button.Pressed,false) == 0;
            if ((start || route.Active) && !route.Accept(Move,1,42,Tick,650,120,!cover || i != 2))
            {
                route = default;
                pointer.Reset();
                continue;
            }
            int x = route.Active ? route.X : 10;
            int y = route.Active ? route.Y : 20;
            pointer.Tick(true,x,y,start,false,0,Move+view,i*.02f,x,y,sink.Downs > sink.Ups,route.Path);
            if (pointer.CanTransfer) route = default;
        }
        Assert.Equal(cover ? 0 : 1,sink.Downs);
        Assert.Equal(sink.Downs,sink.Ups);
    }
}
