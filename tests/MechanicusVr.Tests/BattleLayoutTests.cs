using System;
using System.Collections.Generic;
using System.Globalization;
using MechanicusVr.Core;
using Xunit;

public class BattleLayoutTests
{
    static PanelPose At(float x, float s=1) => new PanelPose(new Vec3(x,0,1),Quat.Identity,s);
    static PanelPose Zero => new PanelPose(Vec3.Zero,Quat.Identity);

    [Theory]
    [InlineData(EnemyTile.Attack,"BGLinePhysicalDamage",true)]
    [InlineData(EnemyTile.Attack,"BGLineEnergyDamage",true)]
    [InlineData(EnemyTile.Attack,"BGLine1",false)]
    [InlineData(EnemyTile.Attack,"TextHealth",false)]
    [InlineData(EnemyTile.Attack+"ChainConeArea","BGLinePhysicalDamage",false)]
    [InlineData(ActionConfirm.Move,"BGLineEnergyDamage",false)]
    [InlineData(null,"BGLinePhysicalDamage",false)]
    public void OnlyOneLiveSingleTargetDamageLineDetaches(string context,string name,bool eligible)
    {
        var preview = new DamagePreview<object>();
        var label = new object();
        var line = new object();
        preview.Consider(context,label,line,name,false);
        Assert.Null(preview.Line);
        preview.Consider(context,label,line,name,true);
        Assert.Same(eligible ? line : null,preview.Line);
        Assert.Same(eligible ? label : null,preview.Label);
        preview.Consider(context,new object(),new object(),name,true);
        Assert.Null(preview.Line);
        Assert.Null(preview.Label);
    }

    [Fact]
    public void PreviewTabDoesNotInterceptTheRayThatRaisedIt()
    {
        var origin = new Vec3(-.07991f,-.2690974f,.4967076f);
        var ray = new Vec3(-.0466155f,-.9094573f,.4131761f);
        var pose = new PanelPose(new Vec3(-.125809f,-.518691f,.57795f),
            new Quat(.350332f,-.099829f,.037584f,.930532f));
        var q = new HudQuad(1,0,0,52,27,PanelPart.Details,26,13.5f,pose,
            .00105f,new List<HudQuad>(),4);
        Assert.False(q.Tab(.085f).Hit(origin,ray,out _,out _,out _));
        var raised = q.DetailPose(.10f);
        Assert.Equal(.10f,(raised.Position-pose.Position).Length,5);
        q.PlaceDetails(raised);
        Assert.False(q.Tab(.085f).Hit(origin,ray,out _,out _,out _));
        Assert.False(q.Face.Hit(origin,ray,out _,out _,out _));
    }

    [Fact]
    public void DamageFollowsItsOwnUnitUntilPinnedAndDoesNotMoveHealth()
    {
        var l = Layout();
        var prior = new List<HudQuad>();
        HudQuad Crop(int id,int top,float x) => new HudQuad(id,100,top,150,top+10,125,100,
            new Vec3(x,0,1),Vec3.Zero,.001f,0,prior,4);
        var health = Crop(1,95,0);
        var damage = Crop(2,65,0);
        var expected = damage.Face.Center;
        damage.PlaceDetails(l.Resolve(PanelPart.Details,new PanelPose(expected,damage.Face.Rotation)));
        Assert.Equal(PanelPart.Details,damage.Part);
        Assert.Equal(expected,damage.Face.Center);
        Assert.True(damage.Face.Center.Y > health.Face.Center.Y);
        Assert.True(l.Store(damage.Part,Pin.Seat,At(.4f,1.5f)));
        var other = Crop(3,68,-.2f);
        other.PlaceDetails(l.Resolve(PanelPart.Details,new PanelPose(other.Face.Center,other.Face.Rotation)));
        Assert.Equal(At(.4f).Position,other.Face.Center);
        Assert.Equal(.075f,other.Face.Width,5);
        Assert.Equal(PanelPart.None,health.Part);
        Assert.Equal(At(0).Position,health.Face.Center);
    }
    static BattleLayout Layout()
    {
        var l = new BattleLayout();
        l.Frame(Zero,Zero,Zero);
        return l;
    }

    [Fact]
    public void UneditedPanelsFollowGameAndEachPinKeepsItsOwnFrame()
    {
        var l = Layout();
        Assert.True(l.Store(PanelPart.EndTurn,Pin.Seat,At(0)));
        Assert.True(l.Store(PanelPart.Skills,Pin.View,At(0)));
        Assert.True(l.Store(PanelPart.Details,Pin.World,At(1)));
        l.Frame(At(1),At(2),At(3,2));
        Assert.Equal(1,l.Resolve(PanelPart.EndTurn,default).Position.X);
        Assert.Equal(2,l.Resolve(PanelPart.Skills,default).Position.X);
        Assert.Equal(5,l.Resolve(PanelPart.Details,default).Position.X);
        Assert.Equal(2,l.Resolve(PanelPart.Details,default).Scale);
        Assert.Equal(At(4),l.Resolve(PanelPart.Move,At(4)));
        l.NewRoom();
        Assert.Equal(2,l.Resolve(PanelPart.Details,default).Position.X);
        l.Reset();
        Assert.Equal("",l.Save());
        Assert.Equal(At(4),l.Resolve(PanelPart.Details,At(4)));
    }

    [Fact]
    public void ChangingPinsDoesNotJumpAndViewFollowsHeadRotation()
    {
        var l = Layout();
        var view = new PanelPose(new Vec3(.3f,.1f,0),Quat.AxisAngle(Vec3.Up,.35f));
        var table = new PanelPose(new Vec3(-.3f,-.1f,1),Quat.AxisAngle(Vec3.Right,.25f),.12f);
        l.Frame(At(.2f),view,table);
        var start = At(.4f,1.25f);
        foreach (var mode in new[]{Pin.World,Pin.View,Pin.Seat,Pin.View})
        {
            Assert.True(l.Store(PanelPart.EndTurn,mode,start));
            var current = l.Resolve(PanelPart.EndTurn,default);
            Assert.True((current.Position-start.Position).Length < .00001f);
            Assert.True((current.Rotation*Vec3.Forward-Vec3.Forward).Length < .00001f);
            Assert.Equal(start.Scale,current.Scale,5);
        }
        l.Frame(At(.2f),Zero,table);
        var moved = l.Resolve(PanelPart.EndTurn,default);
        Assert.True((moved.Position-start.RelativeTo(view).Position).Length < .00001f);
    }

    [Fact]
    public void SavedPanelsRebindAcrossLocalesAndBadRowsAreLeftOut()
    {
        var l = Layout();
        var before = CultureInfo.CurrentCulture;
        string saved;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            l.Store(PanelPart.Roster,Pin.World,At(.25f));
            saved = l.Save();
        }
        finally { CultureInfo.CurrentCulture = before; }
        var fresh = Layout();
        fresh.Frame(At(1),Zero,At(3,2));
        Assert.True(fresh.Load(saved));
        Assert.Equal(Pin.World,fresh.Mode(PanelPart.Roster));
        Assert.Equal(1.25f,fresh.Resolve(PanelPart.Roster,default).Position.X);
        foreach (var bad in new[]{saved + saved.Substring(2), "v2", saved.Replace("0.25","NaN"),
            saved.Replace("0.25","99"), saved.Replace("Roster","Other")})
            Assert.False(fresh.Load(bad));
        Assert.Equal("",fresh.Save());
        const string good = "|EndTurn,View,0,0,1,0,0,0,1,1";
        foreach (var bad in new[]{saved.Replace("0.25","99"), saved.Replace("Roster","Other"), saved+",1"})
        {
            Assert.False(fresh.Load(bad+good));
            Assert.Equal("v1"+good,fresh.Save());
        }
        Assert.False(fresh.Load("v2"));
        Assert.True(fresh.Edited(PanelPart.EndTurn));
        Assert.True(fresh.Load(saved));
        Assert.False(fresh.Store(PanelPart.Move,Pin.View,At(0,0)));
        Assert.True(fresh.Load(""));
        Assert.Equal(Pin.Seat,fresh.Mode(PanelPart.Roster));
    }

    // The bottom bar starts at 1.3. Zooming the pieces to 2.5 makes a WORLD bar 3.25.
    [Theory]
    [InlineData(2.5f,3f)]
    [InlineData(.2f,.4f)]
    public void AWorldPanelCanBeMovedAndRepinnedAtAnyZoom(float zoom,float kept)
    {
        var l = new BattleLayout();
        PanelPose World(float s) => new PanelPose(Vec3.Zero,Quat.Identity,s);
        l.Frame(World(1),World(1),World(1));
        var start = new PanelPose(new Vec3(0,0,1),Quat.Identity,1.3f);
        Assert.True(l.Store(PanelPart.Console,Pin.World,start));
        l.Frame(World(1),World(1),World(zoom));
        var shown = l.Resolve(PanelPart.Console,start);
        Assert.Equal(1.3f*zoom,shown.Scale,3);
        Assert.True(l.Store(PanelPart.Console,Pin.World,shown));
        Assert.True(l.Store(PanelPart.Console,Pin.View,shown));
        Assert.Equal(kept,l.Resolve(PanelPart.Console,start).Scale,3);
    }

    [Fact]
    public void ResizeClampsAndReleasingSecondGripDoesNotSnapBack()
    {
        var grab = new PanelGrab();
        grab.Begin(PanelPart.Skills,1,At(.1f),At(0));
        grab.Move(At(.2f),false,0,.05f,.5f,2);
        Assert.Equal(.3f,grab.Pose.Position.X,5);
        grab.Move(At(.2f),true,0,.05f,.5f,2);
        grab.Move(At(.2f),true,.1f,.05f,.5f,2);
        grab.Move(At(.4f),true,.5f,.05f,.5f,2);
        Assert.Equal(2,grab.Pose.Scale);
        grab.Move(At(.4f),false,0,.05f,.5f,2);
        Assert.Equal(.3f,grab.Pose.Position.X,5);
        Assert.Equal(2,grab.Pose.Scale);
        grab.Cancel();
        grab.Move(At(1),false,0,.05f,.5f,2);
        Assert.False(grab.Holding);
        Assert.Equal(.3f,grab.Pose.Position.X,5);
    }

    // The scripted hands cannot roll, so check every wrist axis here.
    [Theory]
    [InlineData(1,0,0)]
    [InlineData(0,1,0)]
    [InlineData(0,0,1)]
    public void AHeldPanelKeepsItsPlaceInTheHandAsTheWristTurns(float x,float y,float z)
    {
        var grab = new PanelGrab();
        var panel = new PanelPose(new Vec3(.1f,.2f,.9f),Quat.AxisAngle(Vec3.Right,.33f));
        var hand = new PanelPose(new Vec3(.2f,-.2f,.3f),Quat.AxisAngle(Vec3.Up,.2f));
        grab.Begin(PanelPart.Skills,1,panel,hand);
        var turn = Quat.AxisAngle(new Vec3(x,y,z),.6f);
        var next = new PanelPose(hand.Position,(turn*hand.Rotation).Normalized);
        grab.Move(next,false,0,.05f,.5f,2);
        var expected = hand.Position + turn*(panel.Position-hand.Position);
        Assert.True((grab.Pose.Position-expected).Length < 1e-4f);
        foreach (var axis in new[] {Vec3.Right,Vec3.Up,Vec3.Forward})
            Assert.True((grab.Pose.Rotation*axis - turn*(panel.Rotation*axis)).Length < 1e-4f);
    }

    [Fact]
    public void ObscuredEndTurnNeverFallsThroughToBoardOrAnotherButton()
    {
        var end = new HudQuad(2,833,648,906,720,PanelPart.EndTurn,870,684,At(.4f),.001f,new List<HudQuad>(),1);
        Assert.True(end.Reserved);
        Assert.False(end.CanPick(870,684,false,true));
        Assert.False(end.CanPick(870,684,true,false));
        Assert.False(end.CanPick(832,684,true,true));
    }

    [Fact]
    public void OnlyTheTutorialBackdropDefersToItsMovedMessage()
    {
        Assert.True(BattleLayout.TutorialBackdrop("UI/Canvas/UITutoDialog/UITutoBtnNext"));
        Assert.False(BattleLayout.TutorialBackdrop("UI/Canvas/UITutoDialog/UITutoStoryManager/PR_StoryMessage_Tuto/BG/BtnValidate"));
        Assert.False(BattleLayout.TutorialBackdrop("UI/Canvas/Pause/UITutoBtnNext"));
        Assert.False(BattleLayout.TutorialBackdrop(null));
    }

    // Joe, 22 Dec. Stuck for 40 s with nothing behind the moved card.
    [Fact]
    public void AMovedTutorialCardCarriesItsOwnAdvanceTap()
    {
        const string next = "UI/Canvas/UITutoDialog/UITutoBtnNext";
        Assert.True(BattleLayout.TutorialTap(PanelPart.Dialogue,next,false));
        Assert.False(BattleLayout.TutorialTap(PanelPart.Skills,next,false));
        Assert.False(BattleLayout.TutorialTap(PanelPart.Dialogue,next,true));
        Assert.False(BattleLayout.TutorialTap(PanelPart.Dialogue,"UI/EndTurn",false));
        Assert.False(BattleLayout.TutorialTap(PanelPart.Dialogue,null,false));
    }

    // battleNew2: the tab under the laser showed neither highlight nor hint.
    [Fact]
    public void ATabStaysHighlightedWhenItsPanelIsCapturedAgain()
    {
        HudQuad Quad(PanelPart part) => new HudQuad(3,480,300,820,430,part,
            640,360,At(.5f),.001f,new List<HudQuad>(),1);
        Assert.True(HudQuad.SamePanel(Quad(PanelPart.Skills),Quad(PanelPart.Skills)));
        Assert.False(HudQuad.SamePanel(Quad(PanelPart.Skills),Quad(PanelPart.EndTurn)));
        Assert.False(HudQuad.SamePanel(null,Quad(PanelPart.Skills)));
        Assert.True(HudQuad.SamePanel(null,null));
        Assert.False(HudQuad.SamePanel(Quad(PanelPart.None),Quad(PanelPart.None)));
    }

    // tutoNew3: a delivered click at 599,351 on the card's text did nothing.
    [Fact]
    public void TutorialTapGoesBesideTheCardAndStaysOnScreen()
    {
        HudQuad Card(int x,int y,int right,int bottom) => new HudQuad(3,x,y,right,bottom,PanelPart.Dialogue,
            640,360,At(.5f),.001f,new List<HudQuad>(),1);
        var card = Card(480,300,820,430);
        var points = BattleLayout.TutorialPoints(card,1280,720);
        Assert.Equal(4,points.Length);
        Assert.All(points,p => Assert.False(card.Contains(p[0],p[1])));
        var edge = BattleLayout.TutorialPoints(Card(0,0,1280,430),1280,720);
        Assert.Single(edge);
        Assert.True(edge[0][1] > 430);
    }

    [Fact]
    public void HoverDetailsOnlyLiftAboveTheSameBoardContact()
    {
        var hit = new Vec3(.5f,0,1);
        Assert.Null(BattleLayout.DetailPoint(false,100,200,100,200,hit));
        Assert.Null(BattleLayout.DetailPoint(true,100,200,100,201,hit));
        Assert.Equal(hit,BattleLayout.DetailPoint(true,100,200,100,200,hit).Value);
    }

    [Fact]
    public void WarningFollowsCheckWithoutDuplicatingHandle()
    {
        var previous = new List<HudQuad>();
        HudQuad Label(int x) => new HudQuad(x,x,100,x+20,120,100,100,Vec3.Forward,Vec3.Zero,.001f,0,previous,4);
        var check = Label(80);
        var line = Label(120);
        var initial = new PanelPose(check.Face.Center,check.Face.Rotation);
        var pose = new PanelPose(new Vec3(.1f,0,1),Quat.AxisAngle(Vec3.Up,.4f),2);
        check.PlaceMove(initial,pose,true);
        line.PlaceMove(initial,pose,false);
        Assert.Equal(PanelPart.Move,check.Part);
        Assert.Equal(PanelPart.None,line.Part);
        Assert.Equal(.08f,(line.Face.Center-check.Face.Center).Length,5);
        Assert.True(check.Hit(Vec3.Zero,check.Pixel(90,110).Normalized,out int x,out int y,out _));
        Assert.Equal(90,x);
        Assert.Equal(110,y);
    }

    [Fact]
    public void RotatedCropStillHitsNativePixelWhenTooltipExpands()
    {
        var pose = new PanelPose(new Vec3(.1f,0,1),Quat.AxisAngle(Vec3.Up,.3f),1.6f);
        var previous = new List<HudQuad>();
        HudQuad Bar(int y) => new HudQuad(7,450,y,820,720,PanelPart.Skills,635,670,pose,.001f,previous,3);
        var a = Bar(620);
        previous.Add(a);
        var b = Bar(466);
        Assert.NotEqual(a.Batch,b.Batch);
        Vec3 target = a.Pixel(600,675);
        Assert.True((target-b.Pixel(600,675)).Length < .00001f);
        Assert.True(b.Hit(Vec3.Zero,target.Normalized,out var x,out var y,out _));
        Assert.Equal(600,x);
        Assert.Equal(675,y);
        Assert.False(b.CanPick(x,y,false,true));
        Assert.True(b.CanPick(x,y,true,true));
    }
}
