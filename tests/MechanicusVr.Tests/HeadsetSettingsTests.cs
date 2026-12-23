using System;
using System.Collections.Generic;
using System.IO;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;
using static MechanicusVr.Core.GuideAction;

public class HeadsetSettingsTests
{
    readonly Dictionary<string,object> config = new Dictionary<string,object>();
    readonly HeadsetSettings draft;
    int saves;
    object Read(HeadsetSettings.Option o) => config[o.Key];
    void Write(HeadsetSettings.Option o,object v) => config[o.Key] = v;

    public HeadsetSettingsTests()
    {
        foreach (var option in HeadsetSettings.Options)
            config.Add(option.Key,option.Layout ? "original" : option.Toggle ? true : 1f);
        config["UnitsPerMetre"] = 10.5f;
        config["AimSmoothingMs"] = 30f;
        config["SpotRadius"] = .006f;
        draft = new HeadsetSettings(Read);
    }

    [Fact]
    public void ReplayBothLasersThroughTheSettingsCard()
    {
        var script = new VirtualHandScript(_ => {}) { ClickSeconds = .26f, AimSeconds = .18f };
        using (var stream = GetType().Assembly.GetManifestResourceStream("settings-hands.txt"))
            script.Read(stream);
        var layout = new GuideLayout(1280,720,1);
        var panel = new Surface(new Vec3(0,-.16f,1.14f),Quat.AxisAngle(Vec3.Right,.14f),1.68f,1280,720);
        var guide = new ControlGuide();
        var samples = new HandSample[2];
        var smooth = new AimSmoothing[2];
        var triggers = new[] { new AnalogButton(), new AnalogButton() };
        var stick = new AnalogButton();
        var back = new TapOrHold();
        var clicks = new List<GuideAction>();
        HeadsetSettings card = null;
        config["AnchorScale"] = .8f;
        config["InclineDegrees"] = 25f;
        for (int frame=0; frame<90*90; frame++)
        {
            float now = frame/90f;
            script.Tick(now,samples,(_,x,y)=>panel.Pixel(x,y));
            stick.Update(samples[0].Active,samples[0].StickClick,default);
            back.Update(samples[1].Active,samples[1].Back>.5f,now,1);
            var f = new GuideFrame { Context="GameContextMainMenu", Layout=layout, Window=7,
                Toggle=stick.Pressed, Back=back.Tapped, Busy=samples[1].Back>.5f };
            for (int i=0;i<2;i++)
            {
                var h = smooth[i].Apply(samples[i],now,card?.Smoothing ?? (float)config["AimSmoothingMs"]);
                if (!h.Active || !h.AimValid) continue;
                f.Tracked |= 1 << i;
                triggers[i].Update(true,h.Select,default);
                if (triggers[i].Down) f.Triggers |= 1 << i;
                if (!panel.Hit(h.AimPosition,h.AimRotation*Vec3.Forward,out int x,out int y,out _)) continue;
                var hit = card?.Hit(layout,x,y) ?? (layout.Settings.Contains(x,y) ? Settings : None);
                if (i==0) f.Left = hit;
                else f.Right = hit;
            }
            bool captured = guide.Update(f);
            if (f.Triggers!=0 || f.Toggle || f.Back) Assert.True(captured);
            guide.Painted();
            if (guide.Click == None) continue;
            clicks.Add(guide.Click);
            switch (guide.Click)
            {
                case Settings: card = new HeadsetSettings(Read); break;
                case Discard: card = null; break;
                case Save:
                    Assert.True(card.Commit(Read,Write,()=>saves++));
                    card = null;
                    break;
                default: card.Edit(guide.Click); break;
            }
        }
        Assert.Equal(new[] { Settings, Steep, More3, Undo, Hud, More0, More4, Discard,
            Settings, Controls, More0, More1, Hands, More0, More4, View, More0, Save,
            Settings, Controls, More0 }, clicks);
        Assert.Equal("back",guide.Reason);
        Assert.False(guide.Capturing);
        Assert.Equal(1,saves);
        Assert.Equal(40f,card.Smoothing);
        Assert.Equal(35f,config["AimSmoothingMs"]);
        Assert.Equal(30f,config["InclineDegrees"]);
        Assert.Equal(false,config["WholeTile"]);
        Assert.Equal(false,config["Visible"]);
        Assert.Equal(.007f,config["SpotRadius"]);
        Assert.Equal(.8f,config["AnchorScale"]);
        Assert.Equal("original",config["Layout"]);
    }

    [Fact]
    public void PreviewAcrossTabsAndUndoDoNotTouchLiveSettings()
    {
        draft.Edit(Seated);
        draft.Edit(More3);
        Assert.True(draft.Scale < 10.5f);
        Assert.Equal("110 pct",draft.Label(3));
        draft.Edit(Controls);
        draft.Edit(More0);
        Assert.Equal(35f,draft.Smoothing);
        Assert.Equal(30f,config["AimSmoothingMs"]);
        draft.Edit(Hands);
        draft.Edit(Less4);
        Assert.Equal(.005f,draft.Dot);
        draft.Edit(Hud);
        draft.Edit(More4);
        Assert.Equal("Default",draft.Label(4));
        Assert.Equal("original",config["Layout"]);
        draft.Edit(Undo);
        Assert.False(draft.Modified);
        Assert.Equal(30f,draft.Smoothing);
        Assert.Equal(10.5f,draft.Scale);
        Assert.Equal(.006f,draft.Dot);
        Assert.Equal("Custom",draft.Label(4));
        Assert.True(draft.Commit(Read,Write,()=>saves++));
        Assert.Equal(0,saves);
    }

    [Fact]
    public void RaisedMovesTheHudAndSeatedPutsItBack()
    {
        draft.Edit(Raised);
        Assert.True(draft.Commit(Read,Write,()=>saves++));
        Assert.Equal(new object[] { 25f,.61f,.63f,0f,1.2f },
            new[] { config["InclineDegrees"],config["HeightMetres"],config["ForwardMetres"],config["HudPitch"],config["HudDistance"] });
        var again = new HeadsetSettings(Read);
        again.Edit(Seated);
        Assert.True(again.Commit(Read,Write,()=>saves++));
        Assert.Equal(new object[] { 25f,.45f,.7f,19f,.96f },
            new[] { config["InclineDegrees"],config["HeightMetres"],config["ForwardMetres"],config["HudPitch"],config["HudDistance"] });
    }

    [Fact]
    public void PresetButtonsDoNotOverlap()
    {
        var layout = new GuideLayout(1280,720,1);
        for (var a=Flat;a<=Raised;a++)
        {
            var r = draft.Button(layout,a);
            Assert.Equal(a,draft.Hit(layout,(int)(r.X+r.W/2),(int)(r.Y+2)));
            Assert.Equal(a,draft.Hit(layout,(int)(r.X+r.W/2),(int)(r.Y+r.H-2)));
        }
    }

    [Fact]
    public void SaveOnlyEditedKeysAndReopenWithTheNewValues()
    {
        draft.Edit(Steep);
        draft.Edit(Hud);
        draft.Edit(More4);
        draft.Edit(Hands);
        draft.Edit(More1);
        config["WholeTile"] = false;
        Assert.True(draft.Commit(Read,Write,()=>saves++));
        Assert.Equal(1,saves);
        Assert.Equal(false,config["WholeTile"]);
        Assert.Equal(false,config["Pickup"]);
        Assert.Equal("",config["Layout"]);
        var reopened = new HeadsetSettings(Read);
        Assert.Equal(45f,reopened.Tilt);
        Assert.Equal(.45f,reopened.Drop);
        Assert.Equal(.7f,reopened.Reach);
        Assert.Equal(10.5f,reopened.Scale);
        Assert.False(reopened.Modified);
    }

    [Fact]
    public void ConflictOnLastSettingCannotCommitFirstOrReplaceExternalEdit()
    {
        draft.Edit(Flat);
        draft.Edit(Hands);
        draft.Edit(More4);
        config["SpotRadius"] = .002f;
        Assert.False(draft.Commit(Read,Write,()=>saves++));
        Assert.Equal(0,saves);
        Assert.Equal(.002f,config["SpotRadius"]);
        Assert.Equal(1f,config["InclineDegrees"]);
        Assert.NotNull(draft.Error);
    }

    [Fact]
    public void FailedSaveRestoresRuntimeValuesAndKeepsEditsForRetry()
    {
        draft.Edit(Steep);
        draft.Edit(Hud);
        draft.Edit(More4);
        Assert.Throws<IOException>(()=>draft.Commit(Read,Write,()=>throw new IOException()));
        Assert.Equal("original",config["Layout"]);
        Assert.Equal(1f,config["InclineDegrees"]);
        Assert.True(draft.Modified);
    }

    [Fact]
    public void StepsClampAndResetIsReversible()
    {
        draft.Edit(Hud);
        draft.Edit(More4);
        draft.Edit(More4);
        Assert.False(draft.Modified);
        draft.Edit(Controls);
        for (int i=0;i<100;i++) draft.Edit(Less0);
        Assert.Equal(0,draft.Smoothing);
        for (int i=0;i<100;i++) draft.Edit(More0);
        Assert.Equal(100,draft.Smoothing);
    }

    [Theory]
    [InlineData(1280,720,1f)]
    [InlineData(1920,1080,.7f)]
    [InlineData(1024,768,.85f)]
    [InlineData(2560,1080,1f)]
    public void EveryVisibleButtonMapsToItsOwnAction(int width,int height,float scale)
    {
        var g = new GuideLayout(width,height,scale);
        for (var page=View;page<=Hands;page++)
        {
            draft.Edit(page);
            for (var a=Discard;a<=More4;a++)
            {
                var b = draft.Button(g,a);
                if (b.W == 0) continue;
                Assert.Equal(a,draft.Hit(g,b.CenterX,b.CenterY));
                Assert.Equal(a,draft.Hit(g,(int)b.X+1,(int)b.Y+1));
                Assert.Equal(a,draft.Hit(g,(int)(b.X+b.W)-2,(int)(b.Y+b.H)-2));
            }
            Assert.Equal(None,draft.Hit(g,0,0));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RequireOneHandPressAndReleaseOnSameControl(int hand)
    {
        var guide = new ControlGuide();
        GuideAction Tick(int down, GuideAction target, bool toggle=false, int tracked=3)
        {
            guide.Painted();
            Assert.True(guide.Update(new GuideFrame {
                Context = "GameContextMainMenu", Window = 7, Tracked = tracked,
                Layout = new GuideLayout(1280,720,1), Toggle = toggle, Triggers = down,
                Left = hand==1 ? target : Save, Right = hand==2 ? target : Save
            }));
            return guide.Click;
        }
        Tick(0,None,true);
        Tick(hand,Settings);
        Assert.Equal(Settings,Tick(0,Settings));
        Assert.Equal(None,Tick(0,Settings));
        Tick(hand,More1);
        Tick(hand,More1);
        Assert.Equal(More1,Tick(0,More1));
        Tick(hand,Discard);
        Assert.Equal(None,Tick(0,Save));
        Tick(hand,Save);
        Tick(3,Save);
        Assert.Equal(None,Tick(0,Save));
        Tick(hand,Save);
        Assert.Equal(None,Tick(0,Save,tracked:3-hand));
        Assert.False(guide.Visible);
    }
}
