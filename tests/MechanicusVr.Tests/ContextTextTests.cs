using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using MechanicusVr.Core;
using Xunit;
using Xunit.Abstractions;

public class ContextTextTests
{
    class GameContextNone { }
    class GameContextBattleControlMe { }
    class GameContextBattleConfirmMove { }
    class GameContextDungeonPauseMenu { }
    class SystemState
    {
        public object First, Second;
    }

    static readonly List<FieldInfo> Fields = new List<FieldInfo> {
        typeof(SystemState).GetField("First"), typeof(SystemState).GetField("Second")
    };
    readonly ContextText<object> text = new ContextText<object>();
    readonly ITestOutputHelper log;
    public ContextTextTests(ITestOutputHelper log) => this.log = log;

    [Fact]
    public void ReadsEverySlotAndLayerEvenWhenCountsAndSystemIdentityStayTheSame()
    {
        var battle = new GameContextBattleControlMe();
        var pause = new GameContextDungeonPauseMenu();
        var layer = new List<object> { battle, null, new GameContextNone() };
        var overlay = new List<object> { battle };
        var state = new SystemState { First = layer, Second = overlay };
        text.Read(state, Fields, true);
        Assert.Equal("GameContextBattleControlMe GameContextBattleControlMe", text.Current);
        string before = text.Current, table = text.ForInput(true);
        layer[0] = new GameContextBattleControlMe();
        text.Read(state, Fields, true);
        Assert.Same(before, text.Current);
        Assert.Same(table, text.ForInput(true));
        Assert.Equal(before + ":panel", text.ForInput(false));
        overlay[0] = pause;
        text.Read(state, Fields, true);
        Assert.Equal("GameContextBattleControlMe GameContextDungeonPauseMenu:table", text.ForInput(true));
        layer[0] = pause;
        overlay[0] = battle;
        text.Read(state, Fields, true);
        Assert.Equal("GameContextDungeonPauseMenu GameContextBattleControlMe:panel", text.ForInput(false));
        layer.Clear();
        state.Second = null;
        text.Read(state, Fields, true);
        Assert.Equal(":panel", text.ForInput(false));
    }

    // Joe, 22 Dec t=326.4. A second destination stacks the confirmation, and
    // A/X, the hints and the tick all stopped recognising the pending move.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASecondDestinationIsStillOnePendingMove(bool reuse)
    {
        var layer = new List<object> { new GameContextBattleControlMe(),
            new GameContextBattleConfirmMove(), new GameContextBattleConfirmMove() };
        text.Read(new SystemState { First = layer }, Fields, reuse);
        Assert.Equal(ActionConfirm.Move,text.Live);
        Assert.Equal(ActionConfirm.Move+" GameContextBattleConfirmMove:table",text.ForInput(true));
        layer.Add(new GameContextDungeonPauseMenu());
        text.Read(new SystemState { First = layer }, Fields, reuse);
        Assert.Equal(ActionConfirm.Move+" GameContextDungeonPauseMenu",text.Live);
        layer.Clear();
        text.Read(new SystemState { First = layer }, Fields, reuse);
        Assert.Equal("",text.Live);
        Assert.Equal("GameContextBattleConfirmMove GameContextBattleConfirmMoveExtra",
            ContextText<object>.OneMove("GameContextBattleConfirmMove GameContextBattleConfirmMoveExtra"));
    }

    [Fact]
    public void ReplacesSystemAndFallsBackOnMixedCollectionsOrLiveDisable()
    {
        var battle = new List<object> { new GameContextBattleControlMe() };
        var state = new SystemState { First = battle };
        text.Read(state, Fields, true);
        Assert.Equal("GameContextBattleControlMe:table", text.ForInput(true));
        state.Second = new ArrayList { new GameContextNone(), new GameContextDungeonPauseMenu() };
        text.Read(state, Fields, true);
        Assert.Equal("GameContextBattleControlMe GameContextDungeonPauseMenu:table", text.ForInput(true));
        state = new SystemState { First = new List<object> { new GameContextDungeonPauseMenu() } };
        text.Read(state, Fields, false);
        Assert.Equal("GameContextDungeonPauseMenu:panel", text.ForInput(false));
        text.Read(null, Fields, true);
        Assert.Equal("", text.Current);
        Assert.Equal(":table", text.ForInput(true));
        state.First = battle;
        text.Read(state, Fields, true);
        Assert.Equal("GameContextBattleControlMe:panel", text.ForInput(false));
    }

    [Fact]
    public void StableNineLayerReadsReduceManagedAllocations()
    {
        var fields = new List<FieldInfo>();
        for (int i = 0; i < 9; i++) fields.Add(Fields[i == 0 ? 0 : 1]);
        var none = new GameContextNone();
        var state = new SystemState {
            First = new List<object> { new GameContextBattleControlMe(), none, none, none },
            Second = new List<object> { none, none, none, none }
        };
        long Measure(bool reuse)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                text.Read(state, fields, reuse);
                text.ForInput(true);
            }
            return GC.GetAllocatedBytesForCurrentThread() - start;
        }
        Measure(false);
        Measure(true);
        long original = Measure(false), cached = Measure(true);
        log.WriteLine("Bytes per 1000 updates, original {0}, reuse {1}", original, cached);
        Assert.True(cached < original);
        Assert.Equal("GameContextBattleControlMe:table", text.ForInput(true));
    }
}
