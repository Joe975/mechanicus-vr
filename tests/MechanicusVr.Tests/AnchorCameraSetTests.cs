using MechanicusVr.Core;
using Xunit;

public class AnchorCameraSetTests
{
    [Fact]
    public void MatchingLayerCamerasAreNotDeduplicated()
    {
        var filter = new AnchorCameraSet();
        filter.Label(26);
        Assert.False(filter.Camera(1<<5));
        Assert.True(filter.Camera(1<<26));
        Assert.True(filter.Camera(1<<26));
        Assert.Equal(2,filter.Matching);
        Assert.True(filter.Filter(true,true,2));
        Assert.False(filter.Filter(true,true,0));
        Assert.False(filter.Filter(true,false,1));
        Assert.False(filter.Filter(false,true,1));
    }

    [Fact]
    public void TutorialNeedsItsOwnCameraEvenWhenChildGraphicsUseTheBattleLayer()
    {
        var filter = new AnchorCameraSet();
        filter.Label(5);
        Assert.True(filter.Camera(1<<5));
        Assert.False(filter.Camera(1<<26));
        Assert.True(filter.Camera(1<<26,ownsPanel:true));
        Assert.Equal(2,filter.Matching);
        Assert.True(filter.Filter(true,true,1));
    }

    [Fact]
    public void KeepCompleteStackForAmbiguousOrMissingLabels()
    {
        var filter = new AnchorCameraSet();
        filter.Label(5);
        filter.Label(31);
        filter.Camera(1<<5);
        filter.Camera(1<<26);
        Assert.False(filter.Filter(true,true,1));
        filter.Camera(1<<31);
        Assert.True(filter.Filter(true,true,1));
        filter = default;
        filter.Camera(-1);
        Assert.False(filter.Filter(true,true,1));
        filter = default;
        filter.Label(5);
        filter.Camera(-1);
        Assert.False(filter.Filter(true,true,1));
    }
}
