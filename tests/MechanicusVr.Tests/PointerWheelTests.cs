using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class PointerWheelTests : IPointerSink
{
    const string Load = "GameContextMainMenu GameContextLoadGame:panel";
    readonly PointerDelivery pointer;
    readonly List<PointerEvent> actions = new List<PointerEvent>();
    bool reject;

    public PointerWheelTests() { pointer = new PointerDelivery(this); }

    public bool Send(PointerEvent action, int x, int y, bool held)
    {
        if (action == PointerEvent.Move) return true;
        actions.Add(action);
        Assert.Equal((690,414),(x,y));
        return !reject;
    }

    void Tick(float now, float y, bool active = true, int seenX = 690, string context = Load,
        bool pressed = false, bool back = false) =>
        pointer.Tick(active,690,414,pressed,back,y,context,now,seenX,415,false);

    [Theory]
    [InlineData(false,PointerEvent.WheelDown)]
    [InlineData(true,PointerEvent.UiScrollDown)]
    public void LoadGameUsesOneRoutePerNotch(bool ui, PointerEvent expected)
    {
        // 20261220-231854-night-grade: 7 posts at 690,414 with the pointer
        // observed at 690,415. Rows unchanged from frame 1314 to 1830.
        pointer.UiScroll = ui;
        Tick(0,0);
        // Use the observed Update spacing. At a fixed 60 Hz the repeat
        // deadline rounds to eight frames and the same hold gives six.
        foreach (float t in new[] { .0f,.1371f,.2620f,.3852f,.5180f,.6507f,.7713f })
            Tick(.35f+t,-1);
        Tick(1.14f,0);
        Assert.Equal(7, actions.Count);
        Assert.All(actions, a => Assert.Equal(expected,a));
    }

    [Fact]
    public void NewPixelNeedsUnityHoverBeforeSendingScroll()
    {
        pointer.UiScroll = true;
        Tick(0,0);
        Tick(.1f,-1,seenX:500);
        Assert.Empty(actions);
        Tick(.12f,-1);
        Assert.Equal(new[] { PointerEvent.UiScrollDown }, actions);
    }

    [Theory]
    [InlineData("focus")]
    [InlineData("context")]
    [InlineData("press")]
    [InlineData("back")]
    public void SuppressDuringInterruptionAndRequireFreshStick(string why)
    {
        pointer.UiScroll = true;
        Tick(0,0);
        Tick(.1f,-1,why!="focus",context:why=="context" ? "menu" : Load,
            pressed:why=="press",back:why=="back");
        Tick(.11f,-1);
        Tick(.4f,-1);
        Assert.DoesNotContain(PointerEvent.UiScrollDown,actions);
        if (why=="press") pointer.Reset();
        Tick(.5f,0);
        Tick(.7f,1);
        Assert.Equal(PointerEvent.UiScrollUp,actions[^1]);
    }

    [Fact]
    public void RejectedUiEventNeverFallsThroughToWindowMessage()
    {
        pointer.UiScroll = true;
        Tick(0,0);
        reject = true;
        Tick(.1f,-1);
        Tick(.4f,-1);
        Assert.Equal(new[] { PointerEvent.UiScrollDown },actions);
    }

    [Fact]
    public void NextFrameZeroCanMissDelayedWheelAndContentMotion()
    {
        var probe = new PointerWheelProbe(1717,0,.35f,15);
        Assert.False(probe.Sample(1718,.02f,true,0,15));
        Assert.False(probe.Sample(1719,.04f,true,-1,15));
        Assert.True(probe.Sample(1739,.37f,true,0,44));
        Assert.Equal(-1,probe.Peak);
        Assert.Equal(29,probe.Motion);
    }

    [Fact]
    public void UiScrollCanMoveContentWithZeroNativeDelta()
    {
        var probe = new PointerWheelProbe(1,0,.35f,10);
        probe.Sample(2,.02f,true,0,25);
        Assert.Equal(0,probe.Peak);
        Assert.Equal(15,probe.Motion);
    }

    [Fact]
    public void InputWithoutContentMotionDoesNotProveScrolling()
    {
        var probe = new PointerWheelProbe(1,0,.35f,10);
        probe.Sample(2,.02f,true,1,10);
        Assert.Equal(0,probe.Motion);
        Assert.True(probe.Sample(3,.04f,false,0,300));
        Assert.Null(probe.Motion);
        Assert.True(probe.Interrupted);
    }

    [Fact]
    public void MissingContentIsUnknown()
    {
        var probe = new PointerWheelProbe(1,0,.35f,null);
        probe.Sample(2,.02f,true,1,null);
        Assert.Null(probe.Motion);
    }

    [Fact]
    public void NeutralWhileAimingAndLiveSwitchGiveOppositeSignedDeltas()
    {
        Tick(0,0,seenX:100);
        pointer.UiScroll = true;
        Tick(.1f,-1);
        Tick(.2f,0);
        Tick(.3f,1);
        Tick(.4f,0);
        pointer.UiScroll = false;
        Tick(.5f,-1);
        Assert.Equal(3,actions.Count);
        Assert.Equal(-2.5f, PointerWheelProbe.Delta(actions[0],2.5f));
        Assert.Equal( 2.5f, PointerWheelProbe.Delta(actions[1],2.5f));
        Assert.Equal(-1f, PointerWheelProbe.Delta(actions[2],2.5f));
    }

    [Fact]
    public void RemovedListInterruptsTheMeasurement()
    {
        var probe = new PointerWheelProbe(1,0,.35f,10);
        probe.Sample(2,.02f,true,0,25);
        Assert.True(probe.Sample(3,.04f,true,0,null));
        Assert.Null(probe.Motion);
    }
}
