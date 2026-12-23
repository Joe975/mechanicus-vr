using System;
using System.Collections.Generic;
using System.Linq;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class FingerPokeTests
{
    readonly FingerPoke poke = new FingerPoke();
    readonly List<PokeKey> keys = new List<PokeKey> {
        new PokeKey { Id=1, Left=-.04f, Right=0, Bottom=-.02f, Top=.02f, Live=true },
        new PokeKey { Id=2, Left=.002f, Right=.04f, Bottom=-.02f, Top=.02f, Live=true },
        new PokeKey { Id=3, Left=.05f, Right=.09f, Bottom=-.02f, Top=.02f }
    };

    List<PokeEvent> Go(params (float x,float y,float z)[] path) =>
        path.Select(p => poke.Step(true,new Vec3(p.x,p.y,p.z),keys)).Where(e => e != PokeEvent.None).ToList();

    [Fact]
    public void OnePushIsOnePressUntilTheFingerRises()
    {
        Assert.Equal(new[] { PokeEvent.Touch, PokeEvent.Press },
            Go((-.02f,0,.04f),(-.02f,0,.02f),(-.02f,0,.013f),(-.02f,0,.007f),(-.02f,0,.001f),(-.02f,0,-.02f),(-.02f,0,.006f)));
        Assert.Equal(1,poke.Key);
        Assert.Equal(new[] { PokeEvent.Release },Go((-.02f,0,.013f),(-.02f,0,.03f)));
        Assert.Equal(0,poke.Key);
        Assert.Equal(new[] { PokeEvent.Touch, PokeEvent.Press },Go((-.02f,0,.014f),(-.02f,0,.004f)));
    }

    [Fact]
    public void AQuickJabBetweenTwoFramesPressesTheKeyItEntered()
    {
        Assert.Equal(new[] { PokeEvent.Press },Go((.018f,0,.05f),(.022f,0,-.01f)));
        Assert.Equal(2,poke.Key);
    }

    [Fact]
    public void KeyFollowsTheFingerAndStopsAtThePlate()
    {
        Go((-.02f,0,.03f),(-.02f,0,.011f));
        Assert.Equal(.005f,poke.Sink,4);
        Go((-.02f,0,-.02f));
        Assert.Equal(poke.Raise,poke.Sink,4);
    }

    [Fact]
    public void BrushingAcrossOrComingFromBehindNeverPresses()
    {
        Assert.Empty(Go((-.09f,0,.008f),(-.05f,0,.006f),(-.02f,0,.004f),(.02f,0,.004f)));
        Assert.Empty(Go((-.02f,0,-.05f),(-.02f,0,-.01f),(-.02f,0,.005f)));
        Assert.DoesNotContain(PokeEvent.Press,
            Go((-.035f,0,.03f),(-.03f,0,.014f),(-.01f,0,.010f),(.01f,0,.006f)));
    }

    [Fact]
    public void ADisabledKeyOrAGapDoesNothing()
    {
        Assert.Empty(Go((.07f,0,.03f),(.07f,0,.001f)));
        Assert.Empty(Go((.045f,0,.03f),(.045f,0,.001f)));
        Assert.Equal(0,poke.Hover);
    }

    [Fact]
    public void AHandThatWasBusyMustLiftClearFirst()
    {
        poke.Step(false,new Vec3(-.02f,0,.03f),keys);
        poke.Step(false,new Vec3(-.02f,0,.006f),keys);
        Assert.Empty(Go((-.02f,0,.004f),(-.02f,0,.001f)));
        Assert.Equal(new[] { PokeEvent.Touch, PokeEvent.Press },Go((-.02f,0,.03f),(-.02f,0,.013f),(-.02f,0,.004f)));
        Assert.Equal(PokeEvent.Release,poke.Step(false,new Vec3(-.02f,0,.004f),keys));
    }

    [Fact]
    public void TrackingJumpsAndKeysThatAppearUnderAFingerAreIgnored()
    {
        Assert.Empty(Go((-.02f,0,.4f),(-.02f,0,.002f)));
        poke.Reset();
        Assert.Empty(Go((-.02f,0,.004f),(-.02f,0,.002f)));
        poke.Step(true,new Vec3(float.NaN,0,0),keys);
        Assert.False(poke.Close);
    }

    [Fact]
    public void APauseBetweenTwoPositionsIsNotAPush()
    {
        poke.Step(true,new Vec3(-.02f,0,.03f),keys,1);
        Assert.Equal(PokeEvent.None,poke.Step(true,new Vec3(-.02f,0,.002f),keys,1.5f));
        poke.Step(true,new Vec3(-.02f,0,.03f),keys,1.51f);
        Assert.Equal(PokeEvent.Press,poke.Step(true,new Vec3(-.02f,0,.002f),keys,1.53f));
    }

    [Theory]
    [InlineData("Mechanicus.Dungeon.UI.UIBtnSkill",true)]
    [InlineData("Mechanicus.Dungeon.UI.UIBtnSkillReload",true)]
    [InlineData("Mechanicus.Dungeon.UI.UIBtnEquipmentWeapon",true)]
    [InlineData("Mechanicus.Dungeon.UI.UISkills",false)]
    [InlineData("Mechanicus.ArkMechanicus.UI.UIBtnSkillWeapon",false)]
    [InlineData(null,false)]
    public void WeaponSlotsAndSkillsBecomeKeys(string type,bool key) => Assert.Equal(key,WeaponConsole.IsKey(type));

    [Fact]
    public void AKeyTypeIsJudgedByItsFullName() => Assert.False(WeaponConsole.IsKey(typeof(FingerPoke)));

    // With the details card open the picture reaches in front of the tick. That
    // empty space blocked A in 20261223-081234-pickNewc5.
    [Theory]
    [InlineData("Console",true,true)]
    [InlineData("Console",false,false)]
    [InlineData("Skills",true,false)]
    [InlineData("Move",false,true)]
    public void OnlyThePlateStopsALaserThatMissesTheKeys(string part,bool plate,bool stops) =>
        Assert.Equal(stops,new HudQuad(1,0,0,10,10,(PanelPart)Enum.Parse(typeof(PanelPart),part),5,5,
            new PanelPose(Vec3.Zero,Quat.Identity),.001f,new List<HudQuad>(),1).Stops(plate));

    [Fact]
    public void AKeyThatTurnsItselfOffStaysDownAndOneThatVanishesLetsGo()
    {
        Go((-.02f,0,.03f),(-.02f,0,.004f));
        var k = keys[0];
        k.Live = false;
        keys[0] = k;
        Assert.Equal(PokeEvent.None,poke.Step(true,new Vec3(-.02f,0,.004f),keys));
        Assert.True(poke.Pressed);
        keys.RemoveAt(0);
        Assert.Equal(PokeEvent.Release,poke.Step(true,new Vec3(-.02f,0,.004f),keys));
    }

    [Fact]
    public void HoverNamesTheKeyBelowAndCloseCoversTheEdges()
    {
        Go((.02f,.01f,.04f));
        Assert.Equal(2,poke.Hover);
        Assert.True(poke.Close);
        Go((.02f,.04f,.04f));
        Assert.Equal(0,poke.Hover);
        Assert.True(poke.Close);
        Go((.02f,.01f,.08f));
        Assert.False(poke.Close);
    }

    [Fact]
    public void ConsoleSitsInReachAndFacesTheEyes()
    {
        var seat = new PanelPose(new Vec3(1,1.2f,2),Quat.AxisAngle(Vec3.Up,.7f));
        var pose = WeaponConsole.Place(seat,-.02f,-.43f,.30f,45,1.3f);
        Assert.True((pose.Position-seat.Position).Length < .65f);
        var eye = WeaponConsole.Local(pose,seat.Position);
        Assert.True(eye.Z > .35f);
        Assert.InRange(eye.X,-.03f,.03f);
        var p = WeaponConsole.Local(pose,WeaponConsole.At(pose,.03f,-.02f,.016f));
        Assert.True((p-new Vec3(.03f,-.02f,.016f)).Length < 1e-5f);
        // The top row is higher and further away than the bottom row.
        Assert.True(WeaponConsole.At(pose,0,.1f,0).Y > WeaponConsole.At(pose,0,-.1f,0).Y);
        float Ahead(float up) { var d = WeaponConsole.At(pose,0,up,0)-seat.Position; return d.Z*.765f+d.X*.644f; }
        Assert.True(Ahead(.1f) > Ahead(-.1f)+.1f && Ahead(-.1f) > .2f);
    }

    [Fact]
    public void ALaserThatCrossesTheKeysStopsThereAndOneAboveThemGoesOn()
    {
        var pose = WeaponConsole.Place(new PanelPose(Vec3.Zero,Quat.Identity),-.02f,-.43f,.30f,45,1.3f);
        bool Meets(float x,float y) => WeaponConsole.OnPlate(pose,keys,Vec3.Zero,WeaponConsole.At(pose,x,y,0).Normalized);
        Assert.True(Meets(-.02f,0));
        Assert.True(Meets(.001f,0));      // between two keys
        Assert.True(Meets(.095f,0));      // the plate's rim
        Assert.False(Meets(.11f,0));
        Assert.False(Meets(0,.05f));      // details above the keys
        Assert.False(WeaponConsole.OnPlate(pose,new List<PokeKey>(),Vec3.Zero,Vec3.Forward));
        // From behind or pointing away.
        Assert.False(WeaponConsole.OnPlate(pose,keys,WeaponConsole.At(pose,0,0,-.1f),WeaponConsole.At(pose,0,0,0).Normalized));
        Assert.False(WeaponConsole.OnPlate(pose,keys,Vec3.Zero,WeaponConsole.At(pose,0,0,0).Normalized*-1));
    }

    // The unmoved Canticles, Cognition and End Turn controls sit at 42 degrees
    // down in run consolec2. The first console position covered them.
    [Fact]
    public void ConsoleLeavesTheRestOfTheBarInView()
    {
        var pose = WeaponConsole.Place(new PanelPose(Vec3.Zero,Quat.Identity),-.02f,-.43f,.30f,45,1.3f);
        double Down(Vec3 p) => Math.Atan2(-p.Y,p.Z)*180/Math.PI;
        Assert.True(Down(WeaponConsole.At(pose,0,.04f,0)) > 45);
        Assert.True(Down(new Vec3(0,-.759f,.754f)) < 45.5);
    }

    static int Hold(PokeHold hold,float seconds,bool held=true,bool guarded=true,float now=0)
    {
        int fired = 0;
        for (float t = 0; t < seconds; t += .01f) if (hold.Step(held,guarded,.01f,now+t,1)) fired++;
        return fired;
    }

    [Fact]
    public void EndTurnTakesOneFullPush()
    {
        var hold = new PokeHold();
        Assert.Equal(0,Hold(hold,1));       // no key pushed
        hold.Begin(4,1);
        Assert.Equal(0,Hold(hold,.6f));
        Assert.Equal(HoldPrompt.Filling,hold.Guard.Prompt);
        Assert.Equal(1,Hold(hold,3));       // once, however long the finger stays
        Hold(hold,.02f,false);
        Assert.Equal(0,hold.Key);
        hold.Begin(4,1);
        Assert.Equal(1,Hold(hold,1));
    }

    [Fact]
    public void LiftingEarlyCancelsAndSaysSo()
    {
        var hold = new PokeHold();
        hold.Begin(4,1);
        Assert.Equal(0,Hold(hold,.6f));
        Assert.Equal(0,Hold(hold,.5f,false));
        Assert.Equal(HoldPrompt.Cancelled,hold.Guard.Prompt);
        Assert.Equal(0,Hold(hold,1,false,true,.6f));
        Assert.Equal(0,hold.Key);
        // Pushing again at once starts from nothing.
        hold.Begin(4,1);
        Hold(hold,.3f);
        Hold(hold,.05f,false);
        hold.Begin(4,1);
        Assert.Equal(0,Hold(hold,.6f));
        Assert.Equal(1,Hold(hold,.3f));
    }

    [Fact]
    public void AKeyThatTurnsIntoDelayNeverEndsTheTurn()
    {
        var hold = new PokeHold();
        hold.Begin(4,1);
        Hold(hold,.6f);
        Assert.Equal(0,Hold(hold,.05f,true,false));
        Assert.Equal(0,Hold(hold,2));
        Assert.Equal(0,hold.Key);
    }

    // Delay and End Turn share a button. The game can swap them at any time.
    [Theory]
    [InlineData(false,false,true)]
    [InlineData(true,true,true)]
    [InlineData(true,false,false)]
    [InlineData(false,true,false)]
    public void AHeldPushOnlyEndsTheTurn(bool guarded,bool held,bool expected)
    {
        var click = default(PokeClick);
        click.Begin(4,1,0,1,held);
        Assert.Equal(expected,click.Suits(guarded));
    }

    // Hiding the HUD takes the keys away under a closed hand.
    [Fact]
    public void AFistOnTheKeysNeverGrabsTheTable()
    {
        var fist = default(KeyFist);
        var table = new SeatedTable();
        var hands = new HandSample[2];
        void Step(bool down,bool closed,bool keys,float x)
        {
            float squeeze = fist.Update(down,closed,keys) || !down ? 0 : 1;
            hands[1] = new HandSample { Active = true, GripValid = true, GripRotation = Quat.Identity,
                GripPosition = new Vec3(x,0,0), Squeeze = squeeze };
            table.Update(1,Vec3.Zero,Quat.Identity,new Vec3(0,0,10),10,Vec3.Zero,Quat.Identity,hands,true,false,.01f);
        }
        Step(false,false,true,0);
        Step(true,true,true,0);
        var before = table.BoardFocus;
        Step(true,false,false,0);
        Step(true,false,false,.2f);
        Assert.True((table.BoardFocus-before).Length < .001f);
        // Opening and closing it again away from the keys is a normal grab.
        Step(false,false,false,.2f);
        Step(true,true,false,.2f);
        Step(true,false,false,.4f);
        Assert.True((table.BoardFocus-before).Length > .001f);
    }

    [Theory]
    [InlineData("BtnCanticles",true)]
    [InlineData("BtnDelayTurn",true)]
    [InlineData("BtnEndTurn",true)]
    [InlineData("BtnEndTurnGamepad",false)]
    [InlineData("Tooltip",false)]
    [InlineData(null,false)]
    public void BarButtons(string name,bool expected) => Assert.Equal(expected,WeaponConsole.IsBarButton(name));

    // The laser reaches Canticles and End Turn itself, so they don't widen the plate.
    [Fact]
    public void KeysBesideThePlateDoNotWidenIt()
    {
        var pose = new PanelPose(new Vec3(0,-.4f,.4f),Quat.Identity);
        var with = new List<PokeKey>(keys) { new PokeKey { Id=9, Left=.3f, Right=.4f, Bottom=-.02f, Top=.02f, Live=true, Aside=true } };
        Vec3 Aim(float x) => WeaponConsole.At(pose,x,0,0).Normalized;
        Assert.True(WeaponConsole.OnPlate(pose,with,Vec3.Zero,Aim(0)) == WeaponConsole.OnPlate(pose,keys,Vec3.Zero,Aim(0)));
        Assert.False(WeaponConsole.OnPlate(pose,with,Vec3.Zero,Aim(.35f)));
        Assert.False(WeaponConsole.OnPlate(pose,with,Vec3.Zero,Aim(.2f)));
        Assert.False(WeaponConsole.OnPlate(pose,with.Where(k => k.Aside).ToList(),Vec3.Zero,Aim(.35f)));
    }

    [Fact]
    public void AWaitingClickExpires()
    {
        var click = default(PokeClick);
        Assert.False(click.Expired(9));
        click.Begin(4,1,2,.5f);
        Assert.False(click.Expired(2.4f));
        Assert.True(click.Expired(2.5f));
    }

    [Theory]
    [InlineData(true,false,false,false,false,true)]
    [InlineData(false,false,false,false,false,false)]
    [InlineData(true,true,false,false,false,false)]
    [InlineData(true,false,true,false,false,false)]
    [InlineData(true,false,false,true,false,false)]
    [InlineData(true,false,false,false,true,false)]
    public void HoldingPullingOrAimingNeverPresses(bool tracked,bool holding,bool pulling,bool trigger,bool busy,bool expected) =>
        Assert.Equal(expected,WeaponConsole.Ready(tracked,holding,pulling,trigger,busy));
}
