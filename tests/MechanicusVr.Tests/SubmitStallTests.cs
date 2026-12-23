using MechanicusVr.Core;
using Xunit;

public class SubmitStallTests
{
    [Fact]
    public void ARealStallRunsOutAndAPausedGameDoesNot()
    {
        var wait = StallWait.Start(1000);
        for (int t=1010;t<=1500;t+=10) Assert.False(wait.Over(t,500));
        Assert.True(wait.Over(1510,500));
        // Windows stops the whole game for ten seconds. The render thread hasn't
        // had a chance to finish either.
        wait = StallWait.Start(1000);
        Assert.False(wait.Over(1010,500));
        Assert.False(wait.Over(11000,500));
        Assert.False(wait.Over(11100,500));
    }

    [Fact]
    public void AStallRestartsTheSessionButNotForEver()
    {
        var restarts = new StallRestarts();
        Assert.True(restarts.Allow(50,3,600));
        Assert.True(restarts.Allow(60,3,600));
        Assert.True(restarts.Allow(70,3,600));
        Assert.False(restarts.Allow(80,3,600));
        Assert.False(restarts.Allow(80,0,600));
        // One stall now and then is always recovered.
        Assert.True(restarts.Allow(651,3,600));
        for (int i=1;i<40;i++) Assert.True(restarts.Allow(651+i*700,3,600));
    }
}
