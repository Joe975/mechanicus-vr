using System.Linq;
using System.Text.Json;
using MechanicusVr.Core;
using Xunit;

public class VisibilityTests
{
    [Fact]
    public void RejectStaleOrLateRender()
    {
        Assert.True(VisibilityPlan.Fresh(7, 7, 0, 1));
        Assert.False(VisibilityPlan.Fresh(7, 7, 3, 3));
        Assert.False(VisibilityPlan.Fresh(7, 8, 3, 4));
        Assert.False(VisibilityPlan.Fresh(7, 7, -1, 1));
    }

    [Fact]
    public void StableBudgetWithoutReplacement()
    {
        Assert.Equal(new[] { 1, 5, 8 }, Enumerable.Range(0, 3).Select(i => VisibilityPlan.Index(i, 3, 10)));
        Assert.Equal(127, VisibilityPlan.Index(127, 128, 128));
        Assert.Equal(128, Enumerable.Range(0, 128).Select(i => VisibilityPlan.Index(i, 128, 543)).Distinct().Count());
    }

    [Fact]
    public void KeepAsymmetryAndConvertToTopLeft()
    {
        var row = new JsonLine();
        VisibilityPlan.Column(row, 3, -1, 2, 4);
        using var doc = JsonDocument.Parse(row.ToString());
        var v = doc.RootElement;
        Assert.Equal(1.5, v.GetProperty("m03").GetDouble());
        Assert.Equal(1, v.GetProperty("m13").GetDouble());
        Assert.Equal(4, v.GetProperty("m23").GetDouble());
    }
}
