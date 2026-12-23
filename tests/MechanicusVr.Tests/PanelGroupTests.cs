using System;
using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class PanelGroupTests
{
    static readonly PanelPose Seat = new PanelPose(Vec3.Zero,Quat.Identity);

    [Theory]
    [InlineData(PanelPart.Console)]
    [InlineData(PanelPart.Skills)]
    internal void BottomBarAndTopOfTheHudAreTwoPieces(PanelPart weapons)
    {
        foreach (var part in new[] { PanelPart.Cognition,PanelPart.Canticles,PanelPart.EndTurn,weapons })
            Assert.Equal(weapons,BattleLayout.GroupOf(part,weapons,true));
        foreach (var part in new[] { PanelPart.Roster,PanelPart.Resources,PanelPart.Objectives,PanelPart.Noosphere,PanelPart.Status })
            Assert.Equal(PanelPart.Status,BattleLayout.GroupOf(part,weapons,true));
        foreach (var part in new[] { PanelPart.Dialogue,PanelPart.Details,PanelPart.Move,PanelPart.Deployment })
            Assert.Equal(part,BattleLayout.GroupOf(part,weapons,true));
        foreach (PanelPart part in Enum.GetValues(typeof(PanelPart)))
            Assert.Equal(part,BattleLayout.GroupOf(part,weapons,false));
    }

    static HudQuad Bar(PanelPart part,bool lead,int x,int right,PanelPose pose,int top=640,int slide=0)
    {
        const float pixel = .0013f;
        const int refX = 640, refY = 684, screen = 720;
        var q = new HudQuad((int)part,x,top+slide,right,Math.Min(screen,screen+slide),part,refX,refY+slide,pose,pixel,new List<HudQuad>(),4);
        q.Join(PanelPart.Console,lead,(screen-refY)*pixel);
        return q;
    }

    [Fact]
    public void AGroupKeepsItsNativeSpacingWhereverItIsPut()
    {
        foreach (var pose in new[] { new PanelPose(new Vec3(0,-.5f,.4f),Quat.Identity,1.1f),
            new PanelPose(new Vec3(.6f,.1f,.2f),Quat.AxisAngle(new Vec3(.2f,1,0),.9f),.7f) })
        {
            var left = Bar(PanelPart.Canticles,false,349,462,pose);
            var right = Bar(PanelPart.EndTurn,false,801,938,pose);
            var gap = pose.Rotation.Inverse*(right.Face.At(0,0)-left.Face.At(1,0));
            Assert.InRange((gap-new Vec3((801-462)*.0013f*pose.Scale,0,0)).Length,0,1e-5f);
        }
    }

    [Fact]
    public void OneStillHandleMovesTheWholeGroup()
    {
        var pose = new PanelPose(new Vec3(0,-.5f,.4f),Quat.Identity,1.1f);
        var console = Bar(PanelPart.Console,true,425,833,pose);
        var grown = Bar(PanelPart.Console,true,425,833,pose,300);
        var end = Bar(PanelPart.EndTurn,false,801,938,pose);
        Assert.True(HudQuad.SamePanel(console,end));
        Assert.Equal(PanelPart.Console,end.Group);
        Assert.Equal(PanelPart.EndTurn,end.Part);
        Assert.True(end.Reserved);
        Assert.False(end.Lead);
        // An open description card doesn't push the handle about.
        Assert.InRange((console.Tab(.085f).Center-grown.Tab(.085f).Center).Length,0,1e-5f);
        Assert.InRange((console.Tab(.085f).Center-end.Tab(.085f).Center).Length,0,1e-5f);
        Assert.True(console.Tab(.085f).Center.Y+.085f/6 <= console.Face.At(0,0).Y+1e-5f);
    }

    [Theory]
    [InlineData(-84)] // raised for the deployment step
    [InlineData(65)]  // almost off the screen while an enemy acts
    public void TheHandleStaysPutWhenTheGameSlidesTheBar(int slide)
    {
        var pose = new PanelPose(new Vec3(0,-.5f,.4f),Quat.AxisAngle(Vec3.Right,.9f),1.13f);
        var still = Bar(PanelPart.Console,true,425,833,pose);
        var slid = Bar(PanelPart.Console,true,425,833,pose,640,slide);
        Assert.InRange((still.Tab(.085f).Center-slid.Tab(.085f).Center).Length,0,1e-5f);
        // The rest of the bar stays where the player put it too.
        Assert.InRange((still.Face.At(0,1)-slid.Face.At(0,1)).Length,0,1e-5f);
    }

    [Fact]
    public void OldSeparatePlacesDoNotOfferAReset()
    {
        var l = new BattleLayout();
        l.Frame(Seat,Seat,Seat);
        Assert.False(l.AnyEdited(PanelPart.Console,true));
        Assert.True(l.Store(PanelPart.Cognition,Pin.Seat,new PanelPose(Vec3.Forward,Quat.Identity)));
        Assert.False(l.AnyEdited(PanelPart.Console,true));
        Assert.True(l.AnyEdited(PanelPart.Console,false));
        Assert.True(l.Store(PanelPart.Status,Pin.World,new PanelPose(Vec3.Forward,Quat.Identity)));
        Assert.True(l.AnyEdited(PanelPart.Console,true));
        // Both still survive in the player's settings file.
        var again = new BattleLayout();
        again.Frame(Seat,Seat,Seat);
        Assert.True(again.Load(l.Save()));
        Assert.True(again.Edited(PanelPart.Cognition) && again.Edited(PanelPart.Status));
        again.Reset();
        Assert.False(again.AnyEdited(PanelPart.Console,true));
    }

    [Theory]
    [InlineData(0,0,1280,720,true)]
    [InlineData(-200,-90,1500,800,true)]
    [InlineData(0,0,1280,123,false)]   // turn order strip
    [InlineData(0,0,120,720,false)]
    [InlineData(1281,0,2600,720,false)] // parked off screen
    [InlineData(300,200,980,520,false)] // message card
    public void OnlyAScreenSizedGraphicIsABackdrop(float l,float t,float r,float b,bool expected)
    {
        Assert.Equal(expected,HudIsolation.Backdrop(l,t,r,b,1280,720,.9f));
        Assert.False(HudIsolation.Backdrop(l,t,r,b,1280,720,0));
    }

    sealed class Graphic : IHudRenderer
    {
        public int Batch { get; set; }
        public bool Culled { get; set; }
    }

    [Fact]
    public void ABackdropIsDrawnNowhereAndGivenBackAfterwards()
    {
        var dim = new Graphic { Batch = HudIsolation.Never };
        var text = new Graphic();
        int seen = 0;
        HudIsolation.Render(new List<Graphic> { dim,text },2,batch =>
        {
            Assert.True(dim.Culled);
            if (!text.Culled) seen++;
        });
        Assert.Equal(1,seen);
        Assert.False(dim.Culled);
        Assert.False(text.Culled);
    }
}
