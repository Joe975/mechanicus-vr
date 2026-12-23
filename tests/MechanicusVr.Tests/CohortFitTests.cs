using MechanicusVr.Core;
using Xunit;

public class CohortFitTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void OverflowingBlueprintCardsStayOnScreenAndOffTheirSlot(int s)
    {
        foreach (int y in new[] { 179, 304, 662 })
            for (int n=0; n<5; n++)
            {
                int x=954+64*n;
                var slot = new GuideRect((x-25)*s,(y-25)*s,50*s,50*s);
                var original = new GuideRect((x+36)*s,(y-100)*s,248*s,318*s);
                var moved = CohortFit.Fit(original,slot,1280*s,720*s,8*s);
                Assert.InRange(moved.X,8*s,(1280-248-8)*s);
                Assert.InRange(moved.Y,8*s,(720-318-8)*s);
                Assert.False(moved.Contains(x*s,y*s));
                Assert.Equal(original.W,moved.W);
                Assert.Equal(original.H,moved.H);
                Assert.Equal(n==0 ? original.X : slot.X-8*s-moved.W,moved.X);
                Assert.Equal(moved,CohortFit.Fit(moved,slot,1280*s,720*s,8*s));
            }
    }

    [Fact]
    public void KeepSafeCardsAndDoNotMoveAnOversizedCardOverTheItem()
    {
        var slot = new GuideRect(600,565,80,50);
        var ok = new GuideRect(700,450,232,256);
        Assert.Equal(ok,CohortFit.Fit(ok,slot,1280,720,8));
        var huge = new GuideRect(700,450,700,350);
        Assert.Equal(huge,CohortFit.Fit(huge,slot,1280,720,8));
        var high = new GuideRect(-10,-20,320,400);
        var fit = CohortFit.Fit(high,slot,1280,720,8);
        Assert.Equal(688,fit.X);
        Assert.Equal(8,fit.Y);
    }
}
