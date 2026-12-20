using System.Text.Json;
using MechanicusVr.Core;
using Xunit;

public class ObserveTests
{
    [Fact]
    public void BoardComparisonPreservesOffscreenEyePointsAndUsesTopLeft()
    {
        var row = new JsonLine();
        Observe.Eye(row,"left",1.25f,.25f,5);
        Observe.Eye(row,"right",.2f,.6f,-1);
        using var doc = JsonDocument.Parse(row.ToString());
        Assert.Equal(1.25,doc.RootElement.GetProperty("leftU").GetDouble());
        Assert.Equal(.75,doc.RootElement.GetProperty("leftV").GetDouble());
        Assert.False(doc.RootElement.TryGetProperty("rightU",out _));
    }

    [Fact]
    public void OnlyPinnedTestRunsCanReadGameFields()
    {
        Assert.False(Observe.Allowed(GameBuild.Unknown, "run"));
        Assert.False(Observe.Allowed(42, "run"));
        Assert.False(Observe.Allowed(GameBuild.Steam14431362, null));
        Assert.True(Observe.Allowed(GameBuild.Steam14431362, "run"));
    }

    [Fact]
    public void AimInsideVisiblePartOfClippedButtonWithTopLeftOrigin()
    {
        var box = Observe.Rect(-90, 680, 30, 760, 1280, 720);
        using var doc = JsonDocument.Parse(box.ToString());
        var b = doc.RootElement;
        Assert.Equal(15, b.GetProperty("x").GetInt32());
        Assert.Equal(20, b.GetProperty("y").GetInt32());
        Assert.Equal(0, b.GetProperty("left").GetInt32());
        Assert.Equal(40, b.GetProperty("bottom").GetInt32());
        Assert.Null(Observe.Rect(1280, 10, 1310, 20, 1280, 720));
        Assert.Null(Observe.Rect(2, float.NaN, 90, 200, 1280, 720));
        Assert.Null(Observe.Rect(0, 0, 0, 20, 1280, 720));
    }

    [Fact]
    public void WorldPointOutsideClientOrBehindCameraHasNoTarget()
    {
        Assert.Null(Observe.Pixel(20, 350, -1, 640, 480));
        Assert.Null(Observe.Pixel(640, 350, 1, 640, 480));
        Assert.Null(Observe.Pixel(5, 481, 1, 640, 480));
        using var doc = JsonDocument.Parse(Observe.Pixel(639.9f, 0, 1, 640, 480).ToString());
        Assert.Equal(639, doc.RootElement.GetProperty("x").GetInt32());
        Assert.Equal(479, doc.RootElement.GetProperty("y").GetInt32());
    }

    class Base
    {
        private readonly object data;
        protected Base(object value) { data = value; }
        public object Fallback => throw new System.Exception("getter called");
    }

    class Unit : Base
    {
        public Unit(object value) : base(value) { }
    }

    [Fact]
    public void ReadInheritedFieldsWithoutRunningGettersOrInventingZeroHealth()
    {
        var unit = new Unit(new { });
        Assert.NotNull(Observe.Field(unit, "data"));
        Assert.Null(Observe.Field(unit, "Fallback"));
        Assert.Null(Observe.Field(unit, "data", "life", "hp"));
        Assert.Null(Observe.Field(null, "data"));
        var before = new Unit(new Data());
        Assert.Equal(7, Observe.Field(before, "data", "life", "hp"));
        using var doc = JsonDocument.Parse(Observe.Stats(Observe.Field(before, "data")).ToString());
        Assert.Equal(7, doc.RootElement.GetProperty("hp").GetInt32());
        Assert.False(doc.RootElement.GetProperty("hasEndedTurn").GetBoolean());
        Assert.False(doc.RootElement.TryGetProperty("hpMax", out _));
    }

    class Data
    {
        public Life life = new Life();
        public bool hasEndedTurn = false;
    }

    class Life { public int hp = 7; }
}
