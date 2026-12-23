using MechanicusVr.Core;
using Xunit;

public class TurnMarkerTests
{
    static readonly EyeFov L = new EyeFov(-1,.7f,.8f,-.9f), R = new EyeFov(-.7f,1,.8f,-.9f);
    static TurnMarker At(Vec3 spot)
    {
        Assert.True(TurnMarker.Layout(spot,true,Vec3.Zero,Quat.Identity,L,R,.035f,1,.8f,.04f,out var m));
        return m;
    }

    [Fact]
    public void EmptyEnemyInputContextCanKeepAnExistingTableButCannotStartOne()
    {
        Assert.True(TurnMarker.Allowed(true,""));
        Assert.True(TurnMarker.Allowed(true,"GameContextBattleControlMe"));
        Assert.False(TurnMarker.Allowed(false,""));
        Assert.False(TurnMarker.Allowed(false,"GameContextBattleControlMe"));
        Assert.False(TurnMarker.Allowed(true,null));
        Assert.False(TurnMarker.Allowed(true,"GameContextBattleDeploy"));
        Assert.False(TurnMarker.Allowed(true,"GameContextBattleControlMe GameContextPause"));
        Assert.False(TurnMarker.Allowed(true,"GameContextDialog"));
    }

    [Fact]
    public void TracksTheActorAtItsOwnDepthAndKeepsAngularSize()
    {
        var spot = new Vec3(.1f,.05f,.5f);
        var near = At(spot);
        var far = At(spot*3);
        Assert.False(near.Edge || far.Edge);
        Near.Eq(spot,near.Center);
        Near.Eq(spot*3,far.Center);
        Near.Eq(-Vec3.Up*.01f,near.Tip);
        Near.Eq(near.Tip*3,far.Tip);
    }

    [Theory]
    [InlineData(-3,0,1)]
    [InlineData(1,3,1)]
    [InlineData(0,-2,1)]
    [InlineData(1,0,-2)]
    [InlineData(-2,0,-1)]
    public void ArrowPointsOutwardAndFitsBothEyes(float x,float y,float z)
    {
        var m = At(new Vec3(x,y,z));
        Assert.True(m.Edge);
        Near.Eq(new Vec3(x,y,0).Normalized,m.Tip.Normalized);
        Near.Eq(1,m.Center.Z);
        foreach (var point in new[] { m.Center+m.Tip, m.Center-m.Tip+m.Side, m.Center-m.Tip-m.Side })
        {
            Assert.InRange(point.X,-.8f,.8f);
            Assert.InRange(point.Y,-1f,1f);
        }
    }

    [Fact]
    public void TurningToFaceTheActorReplacesTheArrowWithoutMovingTheBoard()
    {
        var head = new Vec3(.3f,-.1f,.7f);
        var spot = head + Vec3.Right;
        Assert.True(At(spot-head).Edge);
        Assert.True(TurnMarker.Layout(spot,false,head,Quat.AxisAngle(Vec3.Up,Near.Deg(90)),
            L,R,.035f,1,.8f,.04f,out var m));
        Assert.False(m.Edge || m.Friendly);
        Near.Eq(spot,m.Center);
        Near.Eq(Vec3.Right,At(-Vec3.Forward).Tip.Normalized);
    }

    [Fact]
    public void MissingTurnDeadActorOrInvalidPoseCannotLeaveAStaleArrow()
    {
        Assert.True(TurnMarker.Eligible(true,1,"Mechanicus"));
        Assert.False(TurnMarker.Eligible(true,0,"Necron"));
        Assert.False(TurnMarker.Eligible(false,5,"Necron"));
        Assert.False(TurnMarker.Eligible(true,5,null));
        Assert.False(TurnMarker.Layout(new Vec3(float.NaN,1,1),true,Vec3.Zero,Quat.Identity,
            L,R,.035f,1,.8f,.04f,out var m));
        Near.Eq(Vec3.Zero,m.Tip);
    }
}
