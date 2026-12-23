using MechanicusVr.Core;
using Xunit;

public class MiniatureGripTests
{
    [Fact]
    public void HandsMirrorAndGripDoesNotPullTheTriggerFinger()
    {
        Assert.Equal(-GlovePose.Side(0),GlovePose.Side(1));
        Assert.Equal(0,GlovePose.Curl(0,0,1,false));
        Assert.Equal(1,GlovePose.Curl(0,1,0,false));
        Assert.Equal(1,GlovePose.Curl(2,0,1,false));
        Assert.InRange(GlovePose.Curl(0,0,1,true),.1f,.9f);
        Assert.Equal(0,GlovePose.Curl(1,0,float.NaN,false));
    }

    [Fact]
    public void FreshSingleGripOnly()
    {
        Assert.Equal(0,MiniatureGrip.Start(1,1,true));
        Assert.Equal(1,MiniatureGrip.Start(2,2,true));
        Assert.Equal(-1,MiniatureGrip.Start(1,0,true));
        Assert.Equal(-1,MiniatureGrip.Start(3,2,true));
        Assert.Equal(-1,MiniatureGrip.Start(3,3,true));
        Assert.Equal(-1,MiniatureGrip.Start(1,1,false));
    }

    [Fact]
    public void LossConflictOrChangedTurnCancelsEvenOnRelease()
    {
        Assert.True(MiniatureGrip.Uninterrupted(0,0,true,true,9,9));
        Assert.True(MiniatureGrip.Uninterrupted(1,2,true,true,9,9));
        Assert.False(MiniatureGrip.Uninterrupted(0,0,false,true,9,9));
        Assert.False(MiniatureGrip.Uninterrupted(0,3,true,true,9,9));
        Assert.False(MiniatureGrip.Uninterrupted(0,0,true,false,9,9));
        Assert.False(MiniatureGrip.Uninterrupted(0,0,true,true,8,9));
        Assert.False(MiniatureGrip.SamePixel(-1,-1,-1,-1));
        Assert.False(MiniatureGrip.SamePixel(10,12,11,12));
        Assert.True(MiniatureGrip.SamePixel(10,12,10,12));
    }
}
