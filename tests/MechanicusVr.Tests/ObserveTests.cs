using System.Text.Json;
using MechanicusVr.Core;
using Xunit;

public class ObserveTests
{
    enum Result { IN_PROGRESS, VICTORY, FAILED }
    sealed class Fight { public Result state; }
    static class Manager { public static Fight? battleData; }

    [Fact]
    public void BattleResultRequiresTheSameFightAndSceneAndIsReportedOnce()
    {
        var watch = new Observe.BattleWatch();
        var fight = Manager.battleData = new Fight();
        Assert.Equal("IN_PROGRESS", watch.Sample(typeof(Manager), "Arena", 50));
        Assert.Null(watch.Poll("Arena"));
        Assert.Equal("IN_PROGRESS", watch.Sample(typeof(Manager), "Arena", 60));
        fight.state = Result.VICTORY;
        using var doc = JsonDocument.Parse(watch.Poll("Arena").ToString());
        var result = doc.RootElement;
        Assert.Equal("battle-outcome", result.GetProperty("kind").GetString());
        Assert.Equal(60, result.GetProperty("fromFrame").GetInt32());
        Assert.Equal("Arena", result.GetProperty("scene").GetString());
        Assert.Equal("VICTORY", result.GetProperty("battle").GetString());
        Assert.Null(watch.Poll("Arena"));
        Assert.Equal("VICTORY", watch.Sample(typeof(Manager), "Arena", 70));
        Assert.Null(watch.Poll("Arena"));

        fight.state = Result.IN_PROGRESS;
        watch.Sample(typeof(Manager), "Arena", 80);
        Manager.battleData = new Fight { state = Result.VICTORY };
        Assert.Null(watch.Poll("Arena"));
        Manager.battleData = fight;
        watch.Sample(typeof(Manager), "Arena", 90);
        fight.state = Result.FAILED;
        Assert.Null(watch.Poll("Exploration"));
        Assert.Null(watch.Poll("Arena"));
        fight.state = Result.IN_PROGRESS;
        watch.Sample(typeof(Manager), "Arena", 100);
        fight.state = Result.FAILED;
        Assert.Contains("FAILED", watch.Poll("Arena").ToString());
        Manager.battleData = null;
    }

    [Fact]
    public void TravelShowsTheCalibratedFocusAndOnlyTheCurrentGuardGeometry()
    {
        var area = new PlayArea { Margin = .25f, ObstacleWidth = 2 };
        area.Add(true, 3, 4, 1, 2);
        area.Add(false, 0, 2, 0, 5);
        area.Add(true, 0, 1, 1, 2);
        var table = new SeatedTable();
        var focus = new Vec3(3.5f, 0, 1.5f);
        table.Update(1, Vec3.Zero, Quat.Identity, focus, 10, Vec3.Zero, Quat.Identity,
            null, false, false, .02f, area:area);
        JsonElement Sample(PlayArea? guard)
        {
            using var doc = JsonDocument.Parse(Observe.Travel(table, guard).ToString());
            return doc.RootElement.Clone();
        }
        var row = Sample(area);
        Assert.Equal(3.5, row.GetProperty("focus").GetProperty("x").GetDouble());
        Assert.Equal(.25, row.GetProperty("margin").GetDouble());
        Assert.Equal(3, row.GetProperty("bounds").GetArrayLength());
        var span = row.GetProperty("bounds")[2];
        Assert.True(span.GetProperty("span").GetBoolean());
        Assert.Equal(1, span.GetProperty("left").GetDouble());
        Assert.Equal(3, span.GetProperty("right").GetDouble());
        area.ObstacleWidth = 0;
        Assert.Equal(2, Sample(area).GetProperty("bounds").GetArrayLength());
        Assert.False(Sample(null).GetProperty("guard").GetBoolean());
        Assert.Empty(Sample(new PlayArea()).GetProperty("bounds").EnumerateArray());
    }

    [Fact]
    public void PanelObservationUsesActualRotatedCropAndPinHandle()
    {
        var pose = new PanelPose(new Vec3(.4f, -.1f, 1), Quat.AxisAngle(Vec3.Up,.4f), 1.5f);
        var q = new HudQuad(22, 10, 20, 110, 60, PanelPart.EndTurn, 20, 50,
            pose, .001f, new System.Collections.Generic.List<HudQuad>(), 2);
        var line = Observe.Panel(q, Pin.World, false, .09f, Observe.Local);
        using var doc = JsonDocument.Parse(line.ToString());
        var panel = doc.RootElement;
        Assert.Equal("EndTurn",panel.GetProperty("part").GetString());
        Assert.Equal("World",panel.GetProperty("pin").GetString());
        Assert.Equal(1.5,panel.GetProperty("scale").GetDouble());
        Assert.Equal(110,panel.GetProperty("right").GetInt32());
        Assert.Equal(q.Face.Center.X,panel.GetProperty("center").GetProperty("x").GetSingle());
        Assert.NotEqual(pose.Position.X,q.Face.Center.X);
        Assert.Equal(pose.Position.Y,panel.GetProperty("origin").GetProperty("y").GetSingle());
        Assert.Equal(q.Tab(.09f).Center.Y,panel.GetProperty("tab").GetProperty("y").GetSingle());
        var corners = panel.GetProperty("corners");
        Assert.Equal(4,corners.GetArrayLength());
        Assert.Equal(q.Face.At(0,1).Z,corners[0].GetProperty("z").GetSingle());
        Assert.Equal(q.Face.At(1,0).X,corners[2].GetProperty("x").GetSingle());
        Assert.Null(Observe.Panel(null, Pin.Seat, false, .09f, Observe.Local));
    }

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
