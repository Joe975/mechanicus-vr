using System;
using MechanicusVr.Core;
using Xunit;

public class DeferredPanelEyesTests
{
    readonly object first = new object(), second = new object();
    PanelEyeTarget Left => new PanelEyeTarget(first, new IntPtr(1), 640, 480);
    PanelEyeTarget Right => new PanelEyeTarget(second, new IntPtr(2), 640, 480);
    DeferredPanelEyes Draw() => new DeferredPanelEyes(Left, Right, 100, 20);

    [Theory]
    [InlineData(101)]
    [InlineData(105)] // Frames with no eye draw are allowed.
    public void OnlyNextDrawAfterOneSubmissionMayRead(int frame)
    {
        var request = Draw();
        Assert.Null(request.Take(Left, Right, frame, 21));
        Assert.NotNull(request.Take(Left, Right, frame + 1, 21));
    }

    [Theory]
    [InlineData(100, 21)]
    [InlineData(99, 21)]
    [InlineData(101, 20)]
    [InlineData(101, 22)]
    public void InvalidOrderCannotRetryOnAnotherDraw(int frame, int submitted)
    {
        var request = Draw();
        Assert.NotNull(request.Take(Left, Right, frame, submitted));
        Assert.NotNull(request.Take(Left, Right, 102, 21));
    }

    [Fact]
    public void StopInvalidatesEvenAnIdenticalPair()
    {
        var request = Draw();
        request.Cancel();
        Assert.NotNull(request.Take(Left, Right, 101, 21));
    }

    [Fact]
    public void RejectLostReplacedResizedOrSwappedTargets()
    {
        Assert.NotNull(Draw().Take(default, Right, 101, 21));
        Assert.NotNull(Draw().Take(Left, default, 101, 21));
        Assert.NotNull(Draw().Take(Right, Left, 101, 21));
        Assert.NotNull(Draw().Take(new PanelEyeTarget(new object(), Left.Native, 640, 480), Right, 101, 21));
        Assert.NotNull(Draw().Take(Left, new PanelEyeTarget(second, new IntPtr(3), 640, 480), 101, 21));
        Assert.NotNull(Draw().Take(Left, new PanelEyeTarget(second, Right.Native, 480, 640), 101, 21));
        Assert.Throws<ArgumentException>(() => new DeferredPanelEyes(Left, Left, 100, 20));
        Assert.Throws<ArgumentException>(() => new DeferredPanelEyes(Left, default, 100, 20));
    }
}
