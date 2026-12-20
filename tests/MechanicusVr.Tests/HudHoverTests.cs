using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class HudHoverTests
{
    const string Turn = "Mechanicus.Dungeon.UI.UITurnEntityInfo";
    const string Canticle = "Mechanicus.Dungeon.UI.UICanticleBattle";
    const string Game = "Assembly-CSharp";
    const int Build = GameBuild.Steam14431362;

    [Theory]
    [InlineData(Turn)]
    [InlineData(Canticle)]
    public void OnlyFrontActiveBattleHoverHandlersOccludeTerrain(string type)
    {
        Assert.True(HudHover.Accept(Build, Game, type, true, true));
        Assert.False(HudHover.Accept(Build, Game, type, false, true));
        Assert.False(HudHover.Accept(Build, Game, type, true, false));
        Assert.False(HudHover.Accept(GameBuild.Unknown, Game, type, true, true));
        Assert.False(HudHover.Accept(Build, "other", type, true, true));
    }

    [Theory]
    [InlineData("Mechanicus.Dungeon.UI.UITurnEntities")]
    [InlineData("Mechanicus.Dungeon.UI.UIText")]
    [InlineData("Mechanicus.Dungeon.UI.UICanticlesBtnChoose")]
    [InlineData("Mechanicus.Dungeon.UI.UICanticleActive")]
    [InlineData("Mechanicus.Dungeon.UI.UITurnEntityInfoBackground")]
    [InlineData("UnityEngine.EventSystems.EventTrigger")]
    [InlineData("Other.UITurnEntityInfo")]
    [InlineData(null)]
    public void BackgroundsGenericListenersAndSimilarNamesDoNotStealTheBoard(string type) =>
        Assert.False(HudHover.Accept(Build, Game, type, true, true));

    sealed class Sink : IPointerSink
    {
        public readonly List<PointerEvent> Events = new List<PointerEvent>();
        public bool Send(PointerEvent action, int x, int y, bool held)
        {
            Assert.Equal(680, x);
            Assert.Equal(58, y);
            Assert.False(held);
            Events.Add(action);
            return true;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RosterHoverMovesTheNativePointerButAButtonCannotClickThrough(bool trigger)
    {
        // night-roster 11868/14276 missed this table pixel. Overview 12682
        // showed the unit tooltip. The confirm at 12489 must remain denied.
        var sink = new Sink();
        var pointer = new PointerDelivery(sink);
        var button = new AnalogButton();
        var t = new Thresholds(.65f, .35f);
        void Frame(float value, float time)
        {
            button.Update(true, value, t);
            bool valid = HudHover.Accept(Build, Game, Turn, true, true) &&
                HudHover.Neutral(trigger ? value : 0, trigger ? 0 : value, t);
            Assert.False(button.Down && valid);
            pointer.Tick(valid, 680, 58, button.Down, false, 0,
                "GameContextBattleControlMe:table", time, 680, 58, false);
        }
        Frame(0, 0);
        Frame(1, .1f);
        Frame(1, .2f);
        Frame(.35f, .3f);
        Frame(0, .4f);
        Assert.Equal(new[] { PointerEvent.Move, PointerEvent.Move }, sink.Events);
    }

    [Fact]
    public void LiveHysteresisAndInvalidSamplesFailClosed()
    {
        var t = new Thresholds(.45f, .15f);
        Assert.False(HudHover.Neutral(.2f, 0, t));
        Assert.False(HudHover.Neutral(0, .15f, t));
        Assert.True(HudHover.Neutral(.14f, .14f, t));
        Assert.False(HudHover.Neutral(float.NaN, 0, t));
        Assert.False(HudHover.Neutral(0, float.PositiveInfinity, t));
        Assert.False(HudHover.Neutral(.4f, 0, new Thresholds(0, 1)));
    }
}
