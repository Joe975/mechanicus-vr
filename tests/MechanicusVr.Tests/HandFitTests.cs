using System;
using System.Linq;
using MechanicusVr.Core;
using Xunit;

// Reference points on SteamVR's hand for each controller: right hand, metres
// from the laser pose, Unity axes. The finger rests on the trigger.
public class HandFitTests
{
    static readonly PanelPose None = HandFit.Nudge(0,0,0,0,0,0);
    static readonly Vec3 Aim = new Vec3(.2f,-.3f,.4f);
    static readonly Quat Turn = Quat.AxisAngle(new Vec3(.3f,1,.2f),.8f);
    const float Rest = .35f;
    readonly Enginseer rig = new Enginseer();
    readonly Enginseer.Link[] links = new Enginseer.Link[Enginseer.Parts];

    public HandFitTests() => rig.Load(png => { }, (slot,v,indices) => { });

    static Vec3 At(int hand,float x,float y,float z) => Aim + Turn*new Vec3(hand == 0 ? -x : x,y,z);
    static Vec3 Tip(int hand,bool touch) => touch ? At(hand,-.0067f,-.0220f,-.0209f) : At(hand,-.0079f,-.0355f,-.0005f);
    static Vec3 IndexKnuckle(int hand,bool touch) => touch ? At(hand,.0551f,-.0083f,-.0781f) : At(hand,.0506f,-.0225f,-.0564f);
    static Vec3 LittleKnuckle(int hand,bool touch) => touch ? At(hand,.0349f,-.0794f,-.0964f) : At(hand,.0254f,-.0900f,-.0737f);

    float Miss(int hand,bool touch,PanelPose at,float curl = Rest)
    {
        rig.Pose(links,curl,.8f,false,Enginseer.Bends.Full);
        return (rig.PointAt(links,hand,1,at.Position,at.Rotation)-Tip(hand,touch)).Length;
    }

    [Theory]
    [InlineData(0,false)]
    [InlineData(1,false)]
    [InlineData(0,true)]
    [InlineData(1,true)]
    public void GloveHoldsTheController(int hand,bool touch)
    {
        var at = HandFit.Place(hand,touch,Aim,Turn,None);
        Assert.InRange(Miss(hand,touch,at),0,.008f);
        Vec3 Knuckle(int slot)
        {
            var p = rig.Pivot[slot];
            return at.Position + at.Rotation*new Vec3(p.X*GlovePose.Side(hand),p.Y,p.Z);
        }
        Assert.InRange((Knuckle(1)-IndexKnuckle(hand,touch)).Length,0,.025f);
        Assert.InRange((Knuckle(10)-LittleKnuckle(hand,touch)).Length,0,.025f);
        // Palms face each other, not the floor.
        var back = at.Rotation*Vec3.Up;
        Assert.True(Vec3.Dot(back,Turn*new Vec3(hand == 0 ? -1 : 1,0,0)) > .9f);
    }

    [Fact]
    public void GripPoseAloneLeavesTheFingerOffTheTrigger()
    {
        // What the first playtest build drew: the glove straight in the grip pose.
        var grip = HandFit.IndexGrip.Into(new PanelPose(Aim,Turn));
        Assert.True(Miss(1,false,grip,0) > .07f);
    }

    [Fact]
    public void ScriptedGloveComesBackToItsPlace()
    {
        for (int hand=0; hand<2; hand++)
        {
            var glove = new PanelPose(new Vec3(.1f,.2f,.3f),Turn);
            var aim = HandFit.Aim(hand,glove);
            var back = HandFit.Place(hand,false,aim.Position,aim.Rotation,None);
            Assert.InRange((back.Position-glove.Position).Length,0,1e-5f);
            Assert.InRange((back.Rotation*Vec3.Forward-Turn*Vec3.Forward).Length,0,1e-5f);
        }
    }

    [Fact]
    public void NudgeMovesBothHandsTheSameWay()
    {
        var nudge = HandFit.Nudge(.01f,.02f,.03f,0,0,0);
        for (int hand=0; hand<2; hand++)
        {
            var was = HandFit.Place(hand,false,Vec3.Zero,Quat.Identity,None);
            var now = HandFit.Place(hand,false,Vec3.Zero,Quat.Identity,nudge);
            var step = was.Rotation.Inverse*(now.Position-was.Position);
            Assert.InRange((step-new Vec3(hand == 0 ? -.01f : .01f,.02f,.03f)).Length,0,1e-5f);
        }
    }

    [Fact]
    public void FingerRestsOnTouchThenSqueezes()
    {
        Assert.Equal(0,GlovePose.Index(false,0,.35f,.5f));
        Assert.Equal(.35f,GlovePose.Index(true,0,.35f,.5f));
        Assert.Equal(.425f,GlovePose.Index(true,.5f,.35f,.5f),4);
        Assert.Equal(.5f,GlovePose.Index(false,1,.35f,.5f),4);
        Assert.Equal(0,GlovePose.Index(false,float.NaN,.35f,.5f));
        // A pull setting below the rest never opens the finger.
        Assert.Equal(.35f,GlovePose.Index(true,1,.35f,.1f));
    }

    [Fact]
    public void FingerTravelsAndNeverOvershoots()
    {
        Assert.Equal(.1f,GlovePose.Toward(0,.35f,.02f,.2f),4);
        Assert.Equal(.35f,GlovePose.Toward(.3f,.35f,.02f,.2f));
        Assert.Equal(.25f,GlovePose.Toward(.35f,0,.02f,.2f),4);
        Assert.Equal(.35f,GlovePose.Toward(0,.35f,.02f,0));
        Assert.Equal(.35f,GlovePose.Toward(0,.35f,float.NaN,.2f));
    }

    [Theory]
    [InlineData(XrBindings.Index)]
    [InlineData(XrBindings.Touch)]
    public void TriggerTouchIsBoundOnBothHandsAndOnlyItIsOptional(string profile)
    {
        var extra = XrBindings.For(profile).Where(b => b.Optional).ToArray();
        Assert.Equal(XrBindings.Hands.Select(h => h+"/input/trigger/touch"),extra.Select(b => b.Path));
        Assert.All(extra,b => Assert.Equal(XrBindings.TriggerTouch,b.Action));
    }
}
