using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class PieceDropTests
{
    static DropCell Tile(float x,float z,float y=0) =>
        new DropCell { Min=new Vec3(x,y-.1f,z),Max=new Vec3(x+1,y+.1f,z+1) };
    static readonly RouteCost Free = new RouteCost { Known=true };
    const string Mine = "GameContextBattleControlMe";

    [Fact]
    public void LandsOnTheNearestReachableTileEvenFromOutsideThem()
    {
        var cells = new List<DropCell> { Tile(0,0),Tile(1,0),Tile(4,4) };
        Assert.Equal(1,PieceDrop.Nearest(cells,new Vec3(1.6f,3,.5f),-1,0));
        Assert.Equal(1,PieceDrop.Nearest(cells,new Vec3(2.4f,0,.5f),-1,0));
        Assert.Equal(2,PieceDrop.Nearest(cells,new Vec3(9,0,9),0,.1f));
        Assert.Equal(-1,PieceDrop.Nearest(new List<DropCell>(),Vec3.Zero,-1,0));
        Assert.Equal(-1,PieceDrop.Nearest(cells,new Vec3(float.NaN,0,0),-1,0));
    }

    [Fact]
    public void AHandOnAnEdgeKeepsItsTileUntilTheNextIsClearlyCloser()
    {
        var cells = new List<DropCell> { Tile(0,0),Tile(1,0) };
        Assert.Equal(0,PieceDrop.Nearest(cells,new Vec3(1.05f,0,.5f),0,.15f));
        Assert.Equal(1,PieceDrop.Nearest(cells,new Vec3(1.05f,0,.5f),1,.15f));
        Assert.Equal(1,PieceDrop.Nearest(cells,new Vec3(1.1f,0,.5f),0,.15f));
    }

    [Fact]
    public void AnOverlappingTileNearerInHeightWins()
    {
        var cells = new List<DropCell> { Tile(0,0,-4),Tile(0,0) };
        Assert.Equal(1,PieceDrop.Nearest(cells,new Vec3(.5f,.5f,.5f),-1,0));
    }

    [Theory]
    [InlineData(1.5f,.1f,true,true)]
    [InlineData(.5f,.1f,true,false)]    // back over its own tile
    [InlineData(1.5f,.4f,true,false)]   // held up for a look
    [InlineData(1.5f,-.4f,true,false)]
    [InlineData(6,.1f,true,true)]       // far, but still over the board
    [InlineData(6,.1f,false,false)]     // over nothing
    [InlineData(2.8f,.1f,false,true)]   // just past the edge
    public void OnlyADeliberateDropLands(float x,float height,bool board,bool lands) =>
        Assert.Equal(lands,PieceDrop.Lands(Tile(1,0),Tile(0,0),new Vec3(x,0,.5f),height,.25f,board,1));

    [Fact]
    public void EverySpotStaysInsideItsTileAndTheMiddleIsFirst()
    {
        var tile = Tile(3,5);
        Assert.Equal(3.5f,PieceDrop.Spot(tile,0).X);
        var seen = new HashSet<string>();
        for (int i=0; i<PieceDrop.Spots; i++)
        {
            var p = PieceDrop.Spot(tile,i);
            Assert.True(tile.Contains(p));
            Assert.True(seen.Add(p.ToString()));
        }
    }

    [Fact]
    public void AFreeRouteToTheChosenTileIsPressedOnceTheGameShowsIt()
    {
        var auto = new AutoMove();
        auto.Begin(10,2);
        Assert.Equal(AutoStep.Wait,auto.Step(Mine,false,default,false,false,10.1f));
        // The preview of an earlier tile isn't this drop.
        Assert.Equal(AutoStep.Wait,auto.Step(ActionConfirm.Move,false,Free,false,false,10.2f));
        Assert.Equal(AutoStep.Press,auto.Step(ActionConfirm.Move,true,Free,false,false,10.3f));
        auto.Cancel("pressed");
        Assert.Equal(AutoStep.Stop,auto.Step(ActionConfirm.Move,true,Free,false,false,10.4f));
    }

    [Theory]
    [InlineData(true,1,0,"cognition")]
    [InlineData(true,0,1,"fire")]
    [InlineData(false,0,0,"unknown")]
    public void ACostARiskOrAnUnreadableRouteWaitsForThePlayer(bool known,int cognition,int shots,string why)
    {
        var auto = new AutoMove();
        auto.Begin(0,2);
        var cost = new RouteCost { Known=known,Cognition=cognition,Shots=shots };
        Assert.Equal(AutoStep.Stop,auto.Step(ActionConfirm.Move,true,cost,false,false,.1f));
        Assert.Equal(why,auto.Reason);
        Assert.False(auto.Active);
        Assert.Equal(AutoStep.Stop,auto.Step(ActionConfirm.Move,true,Free,false,false,.2f));
    }

    [Theory]
    [InlineData("GameContextBattleControlMe GameContextBattleConfirmMove",true,.1f,"input")]
    [InlineData("GameContextBattleControlMe GameContextBattleConfirmMove",false,2.1f,"timeout")]
    [InlineData("GameContextBattleControlMe GameContextBattleConfirmMove",false,float.NaN,"timeout")]
    [InlineData("GameContextBattleControlMe GameContextMenuInGame",false,.1f,"context")]
    public void AnythingElseThePlayerOrGameDoesEndsIt(string context,bool interrupted,float now,string why)
    {
        var auto = new AutoMove();
        auto.Begin(0,2);
        Assert.Equal(AutoStep.Stop,auto.Step(context,true,Free,interrupted,false,now));
        Assert.Equal(why,auto.Reason);
    }

    [Fact]
    public void TheFrameWhereTheGameChangesContextIsWaitedOutNotGivenUp()
    {
        var auto = new AutoMove();
        auto.Begin(0,2);
        Assert.Equal(AutoStep.Wait,auto.Step(Mine,false,default,true,true,.1f));
        Assert.Equal(AutoStep.Press,auto.Step(ActionConfirm.Move,true,Free,false,false,.2f));
        auto.Begin(0,2);
        Assert.Equal(AutoStep.Stop,auto.Step(Mine,false,default,true,true,2.1f));
    }

    [Fact]
    public void TakingThePieceAgainClosesTheOldPreviewOnceAndKeepsTheGrip()
    {
        var retake = default(Retake);
        Assert.Equal(2,retake.Grips(2,1,true,0,.35f)); // an ordinary pickup uses the button
        retake.Begin(0,1);
        Assert.True(retake.Step(ActionConfirm.Move,true,.01f));
        Assert.False(retake.Step(ActionConfirm.Move,false,.05f));
        Assert.False(retake.Step(Mine,false,.1f));
        Assert.True(retake.Closing);                  // right button still going up
        Assert.False(retake.Step(Mine,true,.15f));
        Assert.False(retake.Closing);
        // The game's change of context forgot the button but the hand is still shut.
        Assert.Equal(2,retake.Grips(0,1,true,.9f,.35f));
        Assert.Equal(3,retake.Grips(1,1,true,.9f,.35f));
        Assert.Equal(0,retake.Grips(2,1,true,.2f,.35f));
        Assert.Equal(0,retake.Grips(2,1,false,.9f,.35f));
    }

    [Fact]
    public void AnOldPreviewThatWontCloseDoesNotBlockThePiece()
    {
        var retake = default(Retake);
        retake.Begin(0,1);
        Assert.True(retake.Step(ActionConfirm.Move,true,.1f));
        Assert.False(retake.Step(ActionConfirm.Move,true,1.1f));
        Assert.False(retake.Closing);
        Assert.True(retake.OwnGrip);
    }

    [Fact]
    public void TheHintSaysWhatLettingGoWillDo()
    {
        Assert.Equal("Let go to put back",PieceDrop.Cue(false,false,true,default));
        Assert.Equal("Hold over a tile to move",PieceDrop.Cue(true,false,true,default));
        Assert.Equal("Let go to preview move",PieceDrop.Cue(true,true,false,Free));
        Assert.Null(PieceDrop.Cue(true,true,true,default));
        Assert.Equal("Let go to move",PieceDrop.Cue(true,true,true,Free));
        Assert.Equal("Preview - costs Cognition",PieceDrop.Cue(true,true,true,new RouteCost { Known=true,Cognition=1,Shots=1 }));
        Assert.Equal("Preview - draws fire",PieceDrop.Cue(true,true,true,new RouteCost { Known=true,Shots=1 }));
    }
}
