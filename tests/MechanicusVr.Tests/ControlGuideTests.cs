using System.IO;
using System.Text;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class ControlGuideTests
{
    const string Main = "GameContextMainMenu";
    const string Battle = "GameContextBattleControlMe";
    const string Pause = Battle + " GameContextDungeonPauseMenu";
    const string Ark = "GameContextArkMission GameContextTemporary GameContextArkPauseMenu";
    readonly ControlGuide guide = new ControlGuide();
    static readonly GuideLayout Layout = new GuideLayout(1280,720,1);

    bool Tick(string context = Main, bool toggle = false, bool back = false, bool busy = false,
        int down = 0, int hit = 0, int tracked = 3, int window = 12, bool painted = true, float scale = 1)
    {
        if (painted) guide.Painted();
        return guide.Update(new GuideFrame {
            Context = context, Layout = new GuideLayout(1280,720,scale), Window = window,
            Tracked = tracked, Toggle = toggle, Back = back, Busy = busy, Triggers = down, OverClose = hit
        });
    }

    [Theory]
    [InlineData(Main,true)]
    [InlineData(Pause,false)]
    [InlineData(Ark,false)]
    [InlineData("GameContextExplorationIdle GameContextDungeonPauseMenu",false)]
    public void OnlyTheMainMenuGetsAHintAndItNeverCaptures(string context, bool hint)
    {
        Assert.False(Tick(context));
        Assert.Equal(hint,guide.Hint);
        Assert.True(Tick(context,toggle:true));
        Assert.True(guide.Visible);
        Assert.False(guide.Hint);
        Assert.True(Tick(context,toggle:true));
        Assert.False(guide.Visible);
        Assert.True(Tick(context)); // release frame
        Assert.False(Tick(context));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("GameContextMainMenuNewGame")]
    [InlineData(Main+" GameContextLoadGame")]
    [InlineData(Pause+" GameContextSettings")]
    [InlineData(Ark+" GameContextWarning")]
    [InlineData("GameContextExplorationIdle")]
    [InlineData("OtherGameContextArkPauseMenu")]
    public void BackgroundMenuCannotCapture(string context)
    {
        Assert.False(Tick(context,toggle:true));
        Assert.False(guide.Hint);
        Assert.False(guide.Visible);
    }

    [Fact]
    public void StickClickInBattleStillHidesHudForOneAction()
    {
        var hud = new ClearAim();
        hud.Update(true,Battle,true,false);
        Assert.True(hud.Hidden);
        Assert.False(Tick(Battle,toggle:true));
        hud.Update(true,Battle,false,true);
        hud.Update(true,Battle,false,false);
        Assert.False(hud.Hidden);
    }

    [Fact]
    public void OpeningRequiresLeftTrackingAndAnUnobstructedIdlePanel()
    {
        Assert.False(Tick(toggle:true,window:0));
        Assert.False(guide.Hint);
        Assert.False(Tick(toggle:true,tracked:2));
        Assert.False(Tick(toggle:true,busy:true));
        Assert.False(guide.Visible);
    }

    [Fact]
    public void SimultaneousStickAndFreshTriggerCannotClickUnderneath()
    {
        Assert.True(Tick(toggle:true,down:1));
        Assert.False(guide.Visible);
        Assert.True(Tick(down:1));
        Assert.True(Tick());
        Assert.False(Tick());
    }

    [Theory]
    [InlineData("popup")]
    [InlineData("window")]
    [InlineData("tracking")]
    [InlineData("reset")]
    [InlineData("layout")]
    [InlineData("missed draw")]
    [InlineData("back")]
    [InlineData("stick")]
    public void HideWhileHeldSwallowsBothHandsAndTheRelease(string why)
    {
        Assert.True(Tick(toggle:true));
        Assert.True(Tick(down:1,hit:1));
        if (why == "reset") guide.Reset("reset");
        Assert.True(Tick(why == "popup" ? Main+" GameContextWarning" : Main,
            window:why=="window" ? 13 : 12, tracked:why=="tracking" ? 2 : 3,
            painted:why!="missed draw", scale:why=="layout" ? .9f : 1,
            back:why=="back",toggle:why=="stick",down:1,hit:1));
        Assert.False(guide.Visible);
        Assert.True(Tick(down:3));
        Assert.True(Tick(down:2));
        Assert.True(Tick(back:true));
        Assert.True(Tick());
        Assert.False(Tick());
    }

    [Fact]
    public void DragOffChordConfirmAndSlidesOntoCloseCannotDismiss()
    {
        Assert.True(Tick(toggle:true));
        Assert.True(Tick(down:1));
        Assert.True(Tick(down:1,hit:1));
        Assert.True(Tick(hit:1));
        Assert.True(Tick(down:1,hit:1));
        Assert.True(Tick(down:1,hit:2));
        Assert.True(Tick(hit:1));
        Assert.True(Tick(down:1,hit:1));
        Assert.True(Tick(down:3,hit:3));
        Assert.True(Tick(hit:3));
        Assert.True(Tick(down:1,hit:1));
        Assert.True(Tick(hit:1,busy:true));
        Assert.True(guide.Visible);
        Assert.Equal(0,guide.Press);
    }

    [Theory]
    [InlineData(1280,720,1f)]
    [InlineData(1024,768,.7f)]
    [InlineData(2560,1080,.92f)]
    public void HintIsOutsideNativePixelsAndCloseIsInTheCard(int w,int h,float scale)
    {
        var layout = new GuideLayout(w,h,scale);
        var hint = layout.Hint(4);
        Assert.True(hint.Y+hint.H < 0 && hint.X > 0 && hint.X+hint.W <= w);
        var close = layout.Close;
        Assert.True(close.X > 0 && close.X+close.W <= w && close.Y > 0 && close.Y+close.H < h);
        Assert.True(close.Contains(close.CenterX,close.CenterY));
        Assert.False(close.Contains(close.CenterX,(int)(close.Y+close.H)+1));
    }

    [Theory]
    [InlineData("L",0)]
    [InlineData("R",1)]
    public void VirtualHandStickThenRealPanelRayClosesWithNoMouseEdges(string side, int index)
    {
        var script = new VirtualHandScript(_ => { });
        string commands = $"L stickclick click\n{side} panel {Layout.Close.CenterX} {Layout.Close.CenterY} click\n";
        using (var file = new MemoryStream(Encoding.UTF8.GetBytes(commands))) script.Read(file);
        var panel = new Surface(new Vec3(.12f,-.15f,1.2f),Quat.AxisAngle(Vec3.Right,.2f),1.45f,1280,720);
        var samples = new HandSample[2];
        var stick = new AnalogButton();
        var trigger = new AnalogButton();
        bool sawPress = false;
        foreach (float t in new[] {0,.15f,.3f,.45f,.6f,.75f,.9f,1.05f})
        {
            script.Tick(t,samples,(_,x,y) => panel.Pixel(x,y));
            var h = samples[index];
            stick.Update(samples[0].Active,samples[0].StickClick,default);
            trigger.Update(h.Active && h.AimValid,h.Select,default);
            bool hit = panel.Hit(h.AimPosition,h.AimRotation*Vec3.Forward,out int px,out int py,out _) &&
                Layout.Close.Contains(px,py);
            bool consume = Tick(toggle:stick.Pressed,down:trigger.Down ? 1<<index : 0,hit:hit ? 1<<index : 0);
            if (stick.Pressed || trigger.Down || trigger.Released) Assert.True(consume);
            if (trigger.Down) { Assert.Equal(1<<index,guide.Press); sawPress = true; }
        }
        Assert.True(sawPress);
        Assert.False(guide.Visible);
        Assert.Equal("close",guide.Reason);
    }
}
