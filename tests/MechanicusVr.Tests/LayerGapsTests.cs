using MechanicusVr.Core;
using Xunit;

public class LayerGapsTests
{
    readonly LayerGaps gaps = new LayerGaps();

    [Fact]
    public void OneEmptyFrameBetweenPeriodicStatsKeepsItsCause()
    {
        Assert.Null(gaps.Observe(10,true,null));
        Assert.Contains("\"event\":\"start\"",gaps.Observe(11,false,"no valid view").ToString());
        var resume = gaps.Observe(12,true,null).ToString();
        Assert.Contains("\"event\":\"resume\"",resume);
        Assert.Contains("\"reason\":\"no valid view\"",resume);
        Assert.Contains("\"firstFrame\":11",resume);
        Assert.Contains("\"emptyFrames\":1",resume);
        Assert.Null(gaps.Observe(13,true,null));
    }

    [Fact]
    public void LongIdleSpansOnlyReportTransitionsAndDoNotCrossSessions()
    {
        gaps.Observe(2,false,"shouldRender=0");
        Assert.Null(gaps.Observe(3,false,"shouldRender=0"));
        var change = gaps.Observe(5,false,"no valid view").ToString();
        Assert.Contains("\"event\":\"change\"",change);
        Assert.Contains("\"emptyFrames\":3",change);
        Assert.Contains("\"reason\":\"no valid view\"",change);
        gaps.Reset();
        Assert.Null(gaps.Observe(6,true,null));
        Assert.Contains("\"firstFrame\":7",gaps.Observe(7,false,null).ToString());
    }
}
