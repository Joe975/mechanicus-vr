using System.Collections.Generic;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

// One synthetic native view and one mouse across an entire battle input sequence.
// The view only knows two independently chosen enemy pixels. There is no Unity,
// game state mutation or claim that a click was accepted by the game.
public class BattleRouteTests : IPointerSink, IBoardView
{
    const int W = 1280, H = 720;
    const string Tick = "UI/Canvas/Shaker/HUDContainerBattle/HUDMoveValidation(Clone)/Pivot/BtnValidate";
    const string Player = "GameContextBattleControlMe";
    readonly List<(PointerEvent,int,int)> edges = new List<(PointerEvent,int,int)>();
    readonly PointerDelivery mouse;
    int sampleX, sampleY;
    bool held;
    float now;

    public BattleRouteTests() => mouse = new PointerDelivery(this);

    public bool Send(PointerEvent action,int x,int y,bool down)
    {
        if (action == PointerEvent.Move) { sampleX = x; sampleY = y; }
        else
        {
            Assert.True(action == PointerEvent.Down || action == PointerEvent.Up);
            Assert.Equal((sampleX,sampleY),(x,y));
            Assert.NotEqual(held,action == PointerEvent.Down);
            held = !held;
            edges.Add((action,x,y));
        }
        return true;
    }

    // Feed back the PREVIOUS mouse sample. Never assume the requested pixel arrived.
    void Frame(string context,int x,int y,bool down = false,int unit = 0,bool valid = true)
    {
        mouse.Tick(valid,x,y,down,false,0,context,now,sampleX,sampleY,held,assistedUnit:unit);
        Assert.Null(mouse.Error);
        now += .02f;
    }

    Vec3 IBoardView.Project(Vec3 p) => new Vec3(500+p.X*100,400+p.Z*100+p.Y*50,1);
    BoardHit IBoardView.Native(int x,int bottomY)
    {
        if (bottomY == 415 && (x == 500 || x == 600))
            return new BoardHit(new Vec3((x-500)/100f,.3f,0),4,8,x == 500 ? -12 : 37);
        return new BoardHit(new Vec3((x-500)/100f,0,(bottomY-400)/100f),5,3,0);
    }

    static HudQuad MovePanel()
    {
        var edit = new PanelEdit();
        var grab = new PanelGrab();
        var zero = new PanelPose(Vec3.Zero,Quat.Identity);
        var original = new PanelPose(Vec3.Forward,Quat.Identity);
        var moved = new PanelPose(new Vec3(.4f,0,1),Quat.Identity);
        EditAction Step(int grip,int trigger = 0,int confirm = 0,int fresh = 0) =>
            edit.Tick(true,true,grip,trigger,confirm,fresh,0,3,0,0,.02f,.75f,bodies:1);
        Assert.Equal(EditAction.Begin,Step(1,fresh:1));
        grab.Begin(PanelPart.EndTurn,edit.Hand,original,original);
        Assert.Equal(EditAction.Move,Step(1));
        grab.Move(moved,false,0,.05f,.4f,3);
        Assert.Equal(EditAction.Store,Step(0,1));
        Assert.Equal(EditAction.Consume,Step(0,1,1));
        Assert.Equal(EditAction.Consume,Step(0));
        Assert.False(edit.Busy);
        var layout = new BattleLayout();
        layout.Frame(zero,zero,zero);
        Assert.True(layout.Store(grab.Part,Pin.Seat,grab.Pose));
        var saved = layout.Save();
        grab.Cancel();
        layout.Reset();
        Assert.True(layout.Load(saved));
        var q = new HudQuad(7,960,580,1040,660,PanelPart.EndTurn,1000,620,
            layout.Resolve(PanelPart.EndTurn,original),.001f,new List<HudQuad>(),1);
        Assert.False(q.Hit(Vec3.Zero,Vec3.Forward,out _,out _,out _));
        Assert.True(q.Hit(Vec3.Zero,moved.Position.Normalized,out int x,out int y,out _));
        Assert.Equal((1000,620),(x,y));
        Assert.True(q.Reserved);
        return q;
    }

    EnemyTile Cell(float edge)
    {
        var floor = new BoardHit(new Vec3(edge,0,.4f),5,3,0);
        Assert.True(BoardProjection.Pair(this,W,H,floor,.1f,out _,out _));
        Assert.True(EnemyTile.Eligible(EnemyTile.Attack,floor));
        var tile = new EnemyTile();
        for (int column=0; column<2; column++)
            if (EnemyTile.Contains(floor.Point,new Vec3(column-.5f,0,-.5f),new Vec3(column+.5f,0,.5f),.1f))
                tile.Add(column == 0 ? -12 : 37,true,4,true,new Vec3(column,.3f,0));
        return tile;
    }

    [Theory]
    [InlineData(":table",0)]
    [InlineData(":table",1)]
    [InlineData(":panel",0)]
    [InlineData(":panel",1)]
    public void SavedPanelThenFreeConfirmThenTileAttackThenEndTurn(string view,int hand)
    {
        var end = MovePanel();
        var play = Player+view;
        // Trigger on empty ground, release, then the fixture supplies the game's pending context.
        var dest = new BoardHit(new Vec3(-1,0,0),5,3,0);
        Assert.True(BoardProjection.Pair(this,W,H,dest,.1f,out int x,out int y,end.Contains));
        for (int i=0;i<15;i++) Frame(play,x,y,i==2);
        Assert.Equal(2,edges.Count);
        var tracked = new HandSample { Active=true, AimValid=true, Actions=HandActions.All };
        string surface = view == ":panel" ? "screen" : "table";
        var pending = AimCue.For(ActionConfirm.Move,surface,0,!end.Contains(804,311),
            hand,XrBindings.Touch,tracked);
        Assert.Equal(hand == 0 ? "X Confirm   Y Cancel" : "A Confirm   B Cancel",pending.Label);
        var confirm = new AnalogButton();
        var move = new MoveShortcut();
        for (int i=0;i<20;i++)
        {
            confirm.Update(true,i>=3 && i<16 ? 1 : 0,default);
            int requested = MoveShortcut.Hand(ActionConfirm.Move,1-hand,
                hand==0 && confirm.Pressed,hand==1 && confirm.Pressed);
            if (requested>=0)
            {
                Assert.Equal(hand,requested);
                Assert.True(MoveShortcut.FreeAim(view==":panel" ? "screen" : "table",false));
            }
            if (requested>=0 || move.Active)
            {
                Assert.True(move.Accept(ActionConfirm.Move,1,9,Tick,804,311,!end.Contains(804,311)));
                Frame(ActionConfirm.Move+view,move.X,move.Y,requested>=0);
                if (mouse.CanTransfer) move=default;
            }
            else Frame(ActionConfirm.Move+view,400,319);
        }
        Assert.Equal(4,edges.Count);
        // A tracked edge of the first cell should route to its pivot, not to the adjacent unit.
        var tile = Cell(.49f);
        Assert.Equal(-12,tile.Unit);
        var sight = new BoardHit(tile.Pivot,4,8,-12);
        var hit = tile.Project(this,W,H,sight,end.Contains,out x,out y);
        Assert.Equal(-12,hit.Unit);
        var cue = AimCue.For(EnemyTile.Attack,surface,hit.Unit,false,hand,XrBindings.Touch,tracked);
        Assert.True(cue.Snapped);
        Assert.Equal(hand == 0 ? "Y Cancel" : "B Cancel",cue.Label);
        for (int i=0;i<15;i++) Frame(EnemyTile.Attack+view,x,y,i==2,hit.Unit);
        Assert.Equal(6,edges.Count);
        // The panel handle consumes the grab. A short End Turn hold cannot fire.
        Assert.True(end.Hit(Vec3.Zero,new Vec3(.4f,0,1).Normalized,out x,out y,out _));
        var hold = new HoldToConfirm();
        bool dispatch = false;
        for (int i=0;i<70;i++)
        {
            bool down = i>=2 && i<10 || i>=14 && i<58;
            if (!down) dispatch = false;
            if (hold.Update(down,end.CanPick(x,y,true,true),.02f)) dispatch = true;
            Frame(play,x,y,dispatch);
            if (i<50) Assert.Equal(6,edges.Count);
        }
        Assert.False(held);
        Assert.Equal(new[] {
            (PointerEvent.Down,400,319),(PointerEvent.Up,400,319),
            (PointerEvent.Down,804,311),(PointerEvent.Up,804,311),
            (PointerEvent.Down,500,304),(PointerEvent.Up,500,304),
            (PointerEvent.Down,1000,620),(PointerEvent.Up,1000,620)
        },edges);
    }

    [Theory]
    [InlineData("neighbour")]
    [InlineData("covered")]
    [InlineData("focus")]
    public void InterruptionBeforeMouseDownCannotRetargetAHeldTrigger(string change)
    {
        var panel = MovePanel();
        var tile = Cell(.49f);
        var neighbour = Cell(.51f);
        Assert.Equal(37,neighbour.Unit);
        for (int i=0;i<15;i++)
        {
            var target = change=="neighbour" && i>=3 ? neighbour : tile;
            bool Block(int x,int y) => panel.Contains(x,y) || (change=="covered" && i==3);
            var hit = target.Project(this,W,H,new BoardHit(target.Pivot,4,8,target.Unit),
                Block,out int x,out int y);
            Frame(EnemyTile.Attack+":table",x,y,i>=2 && i<12,hit.Unit,
                hit.Valid && !(change=="focus" && i==3));
        }
        Assert.Empty(edges);
        Assert.False(held);
    }
}