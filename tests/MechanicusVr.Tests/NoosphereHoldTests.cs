using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class NoosphereHoldTests : IPointerSink
{
    const string Play = "GameContextBattleControlMe";
    const string Inspect = Play + " GameContextBattleControlMeNoosphere";
    const string Button = "UI/Canvas/Shaker/Battle/UINoosphere/BtnNoosphere";
    int ups, downs;
    static HandSample Trigger => new HandSample { Actions = HandActions.All, Active = true, AimValid = true, Select = 1 };

    public bool Send(PointerEvent action, int x, int y, bool held)
    {
        if (action == PointerEvent.Up) ups++;
        if (action == PointerEvent.Down) downs++;
        Assert.Equal((1256,106),(x,y));
        return true;
    }

    [Theory]
    [InlineData(":table",1)]
    [InlineData(":panel",0)]
    public void OneContinuousPressAcrossNoosphereAndOneRelease(string suffix, int hand)
    {
        var p = new PointerDelivery(this);
        var h = new NoosphereHold();
        h.Begin(Play+suffix,Button,hand,1256,106);
        Assert.Equal(hand,h.Hand);
        void Tick(bool pressed, bool held, float t) =>
            p.Tick(true,h.X,h.Y,pressed,false,0,h.Source,t,1256,107,held);
        Tick(false,false,0);
        Tick(true,false,.01f);
        Tick(true,false,.09f);
        // night-guard 18969-18971. Ordinary context invalidation sent Up
        // after .05 seconds despite holding the trigger for four seconds.
        foreach (float time in new[] {.14f, .5f, 2f, 3.9f})
        {
            Assert.True(h.Keep(Inspect+suffix,Trigger,.35f,p.LeftHeld,true));
            Tick(true,true,time);
        }
        Assert.Equal(1,downs);
        Assert.Equal(0,ups);
        var released = Trigger;
        released.Select = .34f;
        Assert.False(h.Keep(Inspect+suffix,released,.35f,p.LeftHeld,true));
        p.Reset();
        p.Reset();
        Assert.Equal(1,ups);
        Assert.False(h.Keep(Inspect+suffix,Trigger,.35f,p.LeftHeld,true));
    }

    [Fact]
    public void OtherTargetsAndInvalidInputNeverCarryOver()
    {
        var h = new NoosphereHold();
        const string context = Inspect+":table";
        foreach (var source in new[]{Play+":table",Play+":panel",Play+" GameContextSettings:table"})
        {
            h.Begin(source,"UI/Other/BtnNoosphere",1,1,1);
            Assert.False(h.Keep(context,Trigger,.35f,true,true));
        }
        h.Begin(Play+":table",Button,1,1,1);
        Assert.False(h.Keep(Inspect+":panel",Trigger,.35f,true,true));
        Assert.False(h.Keep(Inspect+" GameContextDialog:table",Trigger,.35f,true,true));
        Assert.False(h.Keep(context,Trigger,.35f,false,true));
        Assert.False(h.Keep(context,Trigger,.35f,true,false));
        var lost = Trigger;
        lost.AimValid = false;
        Assert.False(h.Keep(context,lost,.35f,true,true));
        lost = Trigger;
        lost.Actions = HandActions.Aim;
        Assert.False(h.Keep(context,lost,.35f,true,true));
        lost = Trigger;
        lost.Select = float.NaN;
        Assert.False(h.Keep(context,lost,.35f,true,true));
        h = default;
        Assert.False(h.Keep(context,Trigger,.35f,true,true));
    }
}
