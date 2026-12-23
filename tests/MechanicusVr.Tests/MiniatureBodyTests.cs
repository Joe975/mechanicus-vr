using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class MiniatureBodyTests
{
    static MiniatureBody Piece(int unit, float x = 0)
        => new MiniatureBody(unit,new Vec3(x,0,0),new Vec3(x,.18f,0));

    static int Pick(Vec3 palm, int lit, params MiniatureBody[] bodies)
        => MiniatureBody.Nearest(new List<MiniatureBody>(bodies),palm,.07f,lit,.01f,out _);

    [Fact]
    public void TheWholeBodyCanBeTakenNotOnlyTheFeet()
    {
        var body = Piece(-4);
        foreach (float y in new[] { 0, .09f, .18f })
            Assert.Equal(0,Pick(new Vec3(.05f,y,0),0,body));
        // Chest height used to be out of reach, 5.5 cm from the feet only.
        Assert.True((new Vec3(.05f,.12f,0)-body.Feet).Length > .055f);
        Assert.Equal(0,Pick(new Vec3(.05f,.12f,0),0,body));
        Assert.Equal(-1,Pick(new Vec3(.08f,.09f,0),0,body));
        Assert.Equal(-1,Pick(new Vec3(0,.26f,0),0,body));
        Assert.Equal(-1,Pick(new Vec3(float.NaN,0,0),0,body));
        Assert.Equal(-1,Pick(Vec3.Zero,0));
    }

    [Fact]
    public void NearestOfTwoNeighboursIsTakenAndTheLightDoesNotFlicker()
    {
        var a = Piece(-4);
        var b = Piece(-9,.09f);
        Assert.Equal(0,Pick(new Vec3(.04f,.1f,0),0,a,b));
        Assert.Equal(1,Pick(new Vec3(.05f,.1f,0),0,a,b));
        Assert.Equal(0,Pick(new Vec3(.048f,.1f,0),-4,a,b));
        Assert.Equal(1,Pick(new Vec3(.056f,.1f,0),-4,a,b));
    }

    [Fact]
    public void NearestDistanceIsReportedForAMiss()
    {
        var bodies = new List<MiniatureBody> { Piece(-4),Piece(-9,.5f) };
        Assert.Equal(-1,MiniatureBody.Nearest(bodies,new Vec3(-.2f,.1f,0),.07f,0,.01f,out float gap));
        Assert.Equal(.2f,gap,4);
    }

    [Fact]
    public void AFlatOrMissingModelStillHasAPointToHold()
    {
        var flat = new MiniatureBody(-4,Vec3.Up,Vec3.Up);
        Assert.Equal(0,flat.Along(Vec3.Zero));
        Assert.Equal(1,flat.Distance(Vec3.Zero),5);
        Assert.Equal(Vec3.Up,flat.Hold(Vec3.Zero,0));
    }

    [Fact]
    public void APieceIsHeldExactlyWhereItWasGripped()
    {
        var body = Piece(-4);
        // By the feet, the chest or the head, and a little to any side.
        foreach (var palm in new[] { new Vec3(0,.01f,0),new Vec3(.02f,.09f,-.01f),new Vec3(-.01f,.18f,.02f),new Vec3(0,.2f,0) })
            Assert.Equal(palm,body.Hold(palm,.03f));
    }

    [Fact]
    public void AGripFromBesideThePieceOnlyClosesTheGap()
    {
        var body = Piece(-4);
        void At(Vec3 want, Vec3 palm, float reach = .03f)
            => Assert.Equal(0,(body.Hold(palm,reach)-want).Length,5);
        At(new Vec3(.03f,.05f,0),new Vec3(.07f,.05f,0));
        At(new Vec3(0,.21f,0),new Vec3(0,.25f,0));
        At(new Vec3(0,-.03f,0),new Vec3(0,-.06f,0));
        At(new Vec3(0,.05f,0),new Vec3(.07f,.05f,0),0);
    }

    [Fact]
    public void PalmFollowsTheWristTheSameWayForBothHands()
    {
        var p = MiniatureBody.Palm(Vec3.Zero,Quat.Identity,.025f,.035f);
        Assert.Equal(0,p.X,5);
        Assert.Equal(-.035f,p.Y,5);
        Assert.Equal(.025f,p.Z,5);
        // Palm turned up: the fist centre rises above the grip.
        p = MiniatureBody.Palm(Vec3.Zero,Quat.AxisAngle(Vec3.Forward,(float)System.Math.PI),.025f,.035f);
        Assert.Equal(.035f,p.Y,5);
    }

    [Fact]
    public void HintsSayWhatTheGripWillDo()
    {
        Assert.Null(MiniatureBody.Cue(false,true,false));
        Assert.Equal("Reach closer to pick up",MiniatureBody.Cue(false,true,true));
        Assert.Equal("Squeeze grip to pick up",MiniatureBody.Cue(true,true,false));
    }
}
