using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class PointerTests : IPointerSink
{
    readonly List<(PointerEvent action, int x, int y, bool held)> sent = new();
    readonly PointerDelivery pointer;
    PointerEvent? fail;

    public PointerTests() { pointer = new PointerDelivery(this); }

    public bool Send(PointerEvent action, int x, int y, bool held)
    {
        sent.Add((action, x, y, held));
        return action != fail;
    }

    void Tick(float now, bool press = false, int x = 640, int y = 655, bool held = false,
        string context = "menu", bool active = true, bool back = false, float scroll = 0,
        int seenX = 640, int seenY = 655)
    {
        pointer.Tick(active, x, y, press, back, scroll, context, now, seenX, seenY, held);
    }

    int Count(PointerEvent action) => sent.FindAll(s => s.action == action).Count;

    [Fact]
    public void FirstDeliberateClickAfterTrackedMissReachesNewHandPixelOnce()
    {
        const string battle = "GameContextBattleControlMe:table";
        Tick(0, x:400, context:battle);
        pointer.Tick(false,0,0,false,false,0,battle,.1f,400,655,false,neutralMiss:true);
        Tick(.2f, true, context:battle, seenX:400);
        Tick(.3f, true, context:battle);
        Tick(.45f, held:true, context:battle);
        Assert.Equal(1,Count(PointerEvent.Down));
        Assert.Contains((PointerEvent.Down,640,655,true),sent);
        Assert.Equal(1,Count(PointerEvent.Up));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void MissDoesNotRearmAcrossContextOrWhileHeld(bool held, bool change)
    {
        const string battle = "GameContextBattleControlMe:table";
        Tick(0, context:battle);
        pointer.Tick(false,0,0,held,false,0,battle,.1f,400,655,false,neutralMiss:true);
        var context = change ? "pause" : battle;
        Tick(.2f,true,context:context);
        Tick(.3f,true,context:context);
        Assert.Equal(0,Count(PointerEvent.Down));
    }

    [Fact]
    public void AnAutomaticPressMustHoverOnceAfterTheContextChanges()
    {
        Tick(0,context:"before");
        Assert.True(pointer.Armed("before"));
        pointer.Reset();
        Assert.False(pointer.Armed("before"));
        // Pressing straight away in the new context is ignored, as in run chessc2.
        Tick(.1f,true,context:"after");
        Tick(.3f,context:"after");
        Assert.Equal(0,Count(PointerEvent.Down));
        Assert.True(pointer.Armed("after"));
        Tick(.4f,true,context:"after");
        Assert.False(pointer.Armed("after"));
        Tick(.5f,context:"after");
        Assert.Equal(1,Count(PointerEvent.Down));
    }

    [Fact]
    public void OnlyInteriorHoversCanStayOnTheLastTile()
    {
        Assert.True(PointerCursor.Interior(672,388,1280,720,32));
        Assert.False(PointerCursor.Interior(4,388,1280,720,32));
        Assert.False(PointerCursor.Interior(672,688,1280,720,32));
    }

    const string Customize = "GameContextArkCohortCustomize:panel";
    const string Slots = "Canvas/UIArkMechanicus/ArkCustomization/PositionSlots-NEED_TO_BE_ACTIVE/Offset/ContainerSlots/";
    const string Axe = Slots + "Slot_Axe";
    const string Deploy = "GameContextArkMission GameContextArkMissionDeployment:panel";
    const string Canticle = "Canvas/UIArkMechanicus/ArkMission/PositionDeployment-NEED_TO_BE_ACTIVE/Offset/" +
        "WindowE/BG/Content/Canticles/CanticlesLayout/PR_CanticleSlot(Clone)";

    [Theory]
    [InlineData(Customize, Axe, true)]
    [InlineData(Deploy, Canticle + "[0]", true)]
    [InlineData(Deploy, Canticle + "[1]", true)]
    [InlineData(Deploy, Canticle + "[2]", true)]
    [InlineData(Deploy, Canticle + "[1]/BtnGamepad", false)]
    [InlineData(Deploy, Canticle + "[3]", false)]
    [InlineData(Deploy, Axe, false)]
    [InlineData(Customize, Canticle + "[1]", false)]
    [InlineData("GameContextArkMission GameContextArkMissionDeployment GameContextArkMissionDeploymentSelectCanticle:panel", Canticle + "[1]", false)]
    [InlineData(Customize, Slots + "Slot_Mechadendrite_R", true)]
    [InlineData(Customize, Slots + "Slot_Arms", true)]
    [InlineData(Customize, Slots + "Slot_", false)]
    [InlineData(Customize, Axe + "/Other", false)]
    [InlineData(Customize, "screen", false)]
    [InlineData(Customize, null, false)]
    [InlineData("GameContextArkCohortCustomize GameContextArkPauseMenu:panel", Axe, false)]
    [InlineData("GameContextArkCohortCustomize:table", Axe, false)]
    public void SecondaryOnlyOnNativeSlots(string context, string target, bool allowed)
    {
        Assert.Equal(allowed,ActionConfirm.Unplug(context,target));
    }

    void Slot(float now, bool down, string target=Axe, int seen=640, bool held=false) =>
        pointer.Tick(true,640,582,down,false,0,Customize,now,seen,582,held,target,down);

    [Fact]
    public void UnplugWaitsForUnityAndReleasesOnceEvenForLongPress()
    {
        Slot(0,false);
        Slot(.01f,true);
        Slot(.08f,true,seen:120);
        Assert.Empty(sent.FindAll(s => s.action != PointerEvent.Move));
        Slot(.10f,true);
        Assert.Equal((PointerEvent.RightDown,640,582,false),sent[^1]);
        Slot(.24f,true);
        Slot(.4f,true);
        Slot(.5f,false);
        Assert.Equal(1,Count(PointerEvent.RightDown));
        Assert.Equal(1,Count(PointerEvent.RightUp));
        Assert.Equal(0,Count(PointerEvent.Down));
        Assert.Equal(0,Count(PointerEvent.EscapeDown));
    }

    [Fact]
    public void ShortUnplugTapDoesNotBecomePrimaryOrSwitchSlots()
    {
        Slot(0,false);
        Slot(.01f,true);
        Slot(.1f,false,Slots+"Slot_Arms");
        Slot(.25f,false);
        Assert.Empty(sent.FindAll(s => s.action != PointerEvent.Move));
        Slot(.3f,true);
        Slot(.4f,false);
        pointer.Reset();
        Assert.Equal(1,Count(PointerEvent.RightDown));
        Assert.Equal(1,Count(PointerEvent.RightUp));
        Assert.Equal(0,Count(PointerEvent.Down));
    }

    [Fact]
    public void SecondaryDeniedOverOrdinaryUiOrDuringDragNeverFallsThrough()
    {
        Slot(0,false);
        Slot(.1f,true,"screen");
        Slot(.2f,true);
        Slot(.3f,false);
        Slot(.4f,true,held:true);
        Slot(.5f,true);
        Slot(.6f,false);
        Assert.Empty(sent.FindAll(s => s.action != PointerEvent.Move));
    }

    [Fact]
    public void PostedMoveAloneCannotClickAtWrongDesktopCursor()
    {
        // 20261220-164649: target 640,655, Unity still read 1212,340.
        Tick(0);
        Tick(.01f, true);
        Tick(.08f, true, seenX: 1212, seenY: 340);
        Assert.Equal(0, Count(PointerEvent.Down));
        Assert.Equal((PointerEvent.Move, 640, 655, false), sent[^1]);
        Tick(.1f, true, seenY: 656);
        Assert.Equal((PointerEvent.Down, 640, 655, true), sent[^1]);
    }

    [Fact]
    public void UnobservedTargetExpiresWithoutLateClick()
    {
        Tick(0);
        Tick(.01f, true);
        Tick(1, true, seenX: 0);
        Assert.NotNull(pointer.Error);
        Tick(2, true);
        Tick(3, true);
        Assert.Equal(0, Count(PointerEvent.Down));
    }

    [Fact]
    public void ShortTapStaysOnPressedPixelUntilUnityCanSeeRelease()
    {
        Tick(0);
        Tick(.01f, true);
        Tick(.02f, x: 100);
        Assert.Equal(0, Count(PointerEvent.Down));
        Tick(.07f, x: 100);
        Assert.Equal((PointerEvent.Down, 640, 655, true), sent[^1]);
        Tick(.09f, x: 100, held: true);
        Assert.Equal((PointerEvent.Move, 640, 655, true), sent[^1]);
        Tick(.18f, x: 100, held: true);
        Assert.Equal((PointerEvent.Up, 640, 655, false), sent[^1]);
        Tick(.19f, x: 100, held: true);
        Assert.Equal(640, sent[^1].x);
        Tick(.3f, x: 100);
        Assert.Equal((PointerEvent.Move, 100, 655, false), sent[^1]);
        Assert.Equal(1, Count(PointerEvent.Down));
        Assert.Equal(1, Count(PointerEvent.Up));
    }

    [Fact]
    public void HoverDragAndReleaseUseClientCoordinatesAndCorrectButtonMask()
    {
        Tick(0, x: 5, y: 6);
        Assert.Equal((PointerEvent.Move, 5, 6, false), sent[^1]);
        Tick(.01f, true);
        Tick(.08f, true);
        Tick(.09f, true, x: 641, held: true);
        Assert.Equal((PointerEvent.Move, 640, 655, true), sent[^1]);
        Tick(.2f, true, 102, 90, held: true);
        Assert.Equal((PointerEvent.Move, 102, 90, true), sent[^1]);
        Tick(.3f, false, 103, 91, held: true);
        Assert.Equal((PointerEvent.Up, 103, 91, false), sent[^1]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void InterruptCancelsPendingOrReleasesOnceAtOldTargetAndRequiresNeutral(bool change, bool down)
    {
        Tick(0);
        Tick(.01f, true);
        if (down) Tick(.08f, true);
        string next = change ? "battle" : "menu";
        Tick(.09f, true, 1, 1, context: next, active: change);
        if (down) Assert.Equal((PointerEvent.Up, 640, 655, false), sent[^1]);
        Tick(.5f, true, context: next);
        Tick(.6f, true, context: next);
        Assert.Equal(down ? 1 : 0, Count(PointerEvent.Down));
        Assert.Equal(Count(PointerEvent.Down), Count(PointerEvent.Up));
        Tick(.7f, context: next);
        Tick(.8f, true, context: next);
        Tick(.9f, true, context: next);
        Assert.Equal(down ? 2 : 1, Count(PointerEvent.Down));
    }

    [Fact]
    public void NoHeldInputOnStartupOrReset()
    {
        Tick(0, true, scroll: 1);
        Tick(1, true, scroll: 1);
        Tick(2);
        Tick(3, true);
        pointer.Reset();
        Tick(4, true, scroll: 1);
        Tick(5, true, scroll: 1);
        Assert.Equal(0, Count(PointerEvent.Down));
        Assert.Equal(0, Count(PointerEvent.WheelUp));
    }

    const string Confirm = "GameContextBattleConfirmMove:table";

    [Theory]
    [InlineData(Confirm)]
    [InlineData("GameContextBattleControlMe GameContextBattleConfirmMove:panel")]
    [InlineData("GameContextBattleControlSkill")]
    [InlineData("GameContextBattleControlMe GameContextBattleControlSkill GameContextBattleSkillAttackSingleTarget:table")]
    [InlineData("GameContextBattleSkillConeAreaTargetsPrepare:panel")]
    public void BattleCancelNeverSendsPause(string context)
    {
        Tick(0, context: context);
        Tick(.01f, context: context, back: true);
        Assert.Equal((PointerEvent.RightDown, 640, 655, false), sent[^1]);
        Tick(.05f, context: context, x: 10);
        Assert.Equal(PointerEvent.RightDown, sent[^1].action);
        Tick(.2f, context: context, x: 20);
        Assert.Equal((PointerEvent.RightUp, 640, 655, false), sent[^1]);
        Assert.Equal(1, Count(PointerEvent.RightDown));
        Assert.Equal(1, Count(PointerEvent.RightUp));
        Assert.Equal(0, Count(PointerEvent.EscapeDown));
        Assert.Equal(0, Count(PointerEvent.EscapeUp));
    }

    [Theory]
    [InlineData("GameContextBattleControlMe:table")]
    [InlineData("GameContextBattleSkillBar:table")]
    [InlineData("GameContextBattleControlSkillUse:table")]
    [InlineData("GameContextBattleConfirmMove GameContextDungeonTutorial:table")]
    [InlineData("GameContextDialog GameContextBattleConfirmMove:panel")]
    [InlineData("GameContextBattleSkillAttackSingleTarget GameContextDungeonPauseMenu:panel")]
    [InlineData("GameContextBattleControlSkill GameContextBattleInfo:table")]
    [InlineData("GameContextBattleSkillInfo:table")]
    [InlineData("GameContextBattleControlSkill GameContextUnknown:table")]
    [InlineData("GameContextBattleConfirmMoveExtra:table")]
    [InlineData("GameContextBattleConfirmMove:unknown")]
    [InlineData(null)]
    public void OtherContextsKeepBothEscapeEdges(string context)
    {
        Tick(0, context: context, back: true);
        Tick(.2f, context: context);
        Assert.Equal(1, Count(PointerEvent.EscapeDown));
        Assert.Equal(1, Count(PointerEvent.EscapeUp));
        Assert.Equal(0, Count(PointerEvent.RightDown));
        Assert.Equal(0, Count(PointerEvent.RightUp));
    }

    [Theory]
    [InlineData("focus")]
    [InlineData("context")]
    [InlineData("reset")]
    public void InterruptedCancelReleasesOnceAndHeldBackCannotBecomePause(string loss)
    {
        Tick(0, context: Confirm, back: true);
        if (loss == "reset") pointer.Reset();
        else Tick(.01f, x: 10, active: loss != "focus", context: "menu", back: true);
        Assert.Equal((PointerEvent.RightUp, 640, 655, false), sent[^1]);
        Tick(.2f, back: true);
        Tick(.4f, back: true);
        Assert.Equal(1, Count(PointerEvent.RightUp));
        Assert.Equal(0, Count(PointerEvent.EscapeDown));
        Tick(.5f);
        Tick(.6f, back: true);
        Assert.Equal(1, Count(PointerEvent.EscapeDown));
    }

    [Fact]
    public void HeldCancelCannotRepeatOrBecomeALeftClick()
    {
        Tick(0, context: Confirm);
        Tick(.01f, true, context: Confirm);
        Tick(.03f, true, context: Confirm, back: true);
        Tick(.2f, true, context: Confirm, back: true);
        Tick(.4f, true, context: Confirm, back: true);
        Tick(.6f, true, context: Confirm, back: true);
        Assert.Equal(1, Count(PointerEvent.RightDown));
        Assert.Equal(1, Count(PointerEvent.RightUp));
        Assert.Equal(0, Count(PointerEvent.Down));
    }

    [Fact]
    public void NeverChordRightWithAnExistingDrag()
    {
        Tick(0, context: Confirm);
        Tick(.01f, true, context: Confirm);
        Tick(.08f, true, context: Confirm);
        Tick(.12f, true, held: true, context: Confirm, back: true);
        Tick(.3f, held: true, context: Confirm);
        Assert.Equal(1, Count(PointerEvent.Up));
        Assert.Equal(0, Count(PointerEvent.RightDown));
        Assert.Equal(0, Count(PointerEvent.EscapeDown));
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(1280, 10)]
    [InlineData(640, 720)]
    public void OutOfClientTapCannotActOrReplayOnReturn(int x, int y)
    {
        Tick(0, x: x, y: y, context: Confirm, back: true, active: PointerCursor.Inside(x, y, 1280, 720));
        Assert.Empty(sent);
        Tick(.2f, context: Confirm, back: true);
        Tick(.4f, context: Confirm);
        Assert.All(sent, s => Assert.Equal(PointerEvent.Move, s.action));
    }

    [Fact]
    public void FailedCancelMoveDoesNotClickOrFallBackToEscape()
    {
        fail = PointerEvent.Move;
        Tick(0, context: Confirm, back: true);
        Assert.Single(sent);
        Assert.Equal(PointerEvent.Move, sent[0].action);
    }

    [Fact]
    public void FailedRightUpRetriesAtTheOldPixelWithoutRepeatingDown()
    {
        Tick(0, context: Confirm, back: true);
        fail = PointerEvent.RightUp;
        Tick(.2f, context: Confirm);
        fail = null;
        Tick(.3f, x: 1, context: Confirm);
        Assert.Equal((PointerEvent.RightUp, 640, 655, false), sent[^1]);
        Assert.Equal(2, Count(PointerEvent.RightUp));
        Assert.Equal(1, Count(PointerEvent.RightDown));
    }

    [Fact]
    public void BackPulsesOnceAndReleasesImmediatelyOnLoss()
    {
        Tick(0);
        Tick(.01f, back: true);
        Tick(.04f);
        Assert.Equal(1, Count(PointerEvent.EscapeDown));
        Assert.Equal(0, Count(PointerEvent.EscapeUp));
        Tick(.12f);
        Assert.Equal(1, Count(PointerEvent.EscapeUp));
        Tick(.2f, back: true);
        Tick(.21f, active: false);
        pointer.Reset();
        Assert.Equal(2, Count(PointerEvent.EscapeUp));
    }

    [Fact]
    public void SignedWheelRateLimitsAndRequiresItsOwnNeutralAfterContextChange()
    {
        Tick(0);
        Tick(.1f, scroll: .01f);
        Tick(.2f, scroll: 1);
        Tick(.21f, scroll: 1);
        Tick(.6f, scroll: 1);
        Tick(.7f, scroll: 1, context: "battle");
        Tick(1, scroll: 1, context: "battle");
        Tick(2, context: "battle");
        Tick(3, scroll: -1, context: "battle");
        Assert.Equal(2, Count(PointerEvent.WheelUp));
        Assert.Equal(1, Count(PointerEvent.WheelDown));
    }

    [Fact]
    public void FailedMoveAbortsBeforeDownAndFailedUpIsRetried()
    {
        Tick(0);
        Tick(.01f, true);
        fail = PointerEvent.Move;
        Tick(.1f, true);
        Assert.Equal(0, Count(PointerEvent.Down));
        fail = null;
        Tick(.2f);
        Tick(.3f, true);
        Tick(.4f, true);
        fail = PointerEvent.Up;
        pointer.Reset();
        Assert.Equal(1, Count(PointerEvent.Up));
        fail = null;
        Tick(.5f, active: false);
        Tick(.6f, active: false);
        Assert.Equal(2, Count(PointerEvent.Up));
    }

    [Fact]
    public void NeverMoveOrAdoptAnUnownedHeldButton()
    {
        Tick(0, held: true);
        Assert.Empty(sent);
        Tick(.01f);
        Tick(.02f, true);
        Tick(.08f, true, held: true);
        Tick(.1f, true);
        Tick(.2f, true);
        Assert.Equal(0, Count(PointerEvent.Down));
        Assert.Equal(0, Count(PointerEvent.Up));
    }

    [Fact]
    public void NeutralOnContextEntryArmsTheNextPress()
    {
        Tick(0);
        Tick(.1f, context: "deploy");
        Tick(.2f, true, context: "deploy");
        Tick(.3f, context: "deploy");
        Assert.Equal((PointerEvent.Down, 640, 655, true), sent[^1]);
    }

    [Fact]
    public void FailedDragMoveReleasesAtLastAcceptedPixel()
    {
        Tick(0);
        Tick(.01f, true);
        Tick(.08f, true);
        Tick(.2f, true, 102, 90, held: true);
        fail = PointerEvent.Move;
        Tick(.3f, true, 103, 91, held: true);
        Assert.Equal((PointerEvent.Up, 102, 90, false), sent[^1]);
    }

    [Fact]
    public void PendingTapIsCancelledWhenBackClosesTheCurrentScreen()
    {
        Tick(0);
        Tick(.01f, true);
        Tick(.07f, back: true);
        Tick(.08f, context: "new");
        Assert.Equal(0, Count(PointerEvent.Down));
        Assert.Equal(1, Count(PointerEvent.EscapeUp));
    }

    [Fact]
    public void FailedDownMustNotSynthesizeAnUpOrRetryHeldInput()
    {
        Tick(0);
        Tick(.01f, true);
        fail = PointerEvent.Down;
        Tick(.08f, true);
        fail = null;
        Tick(.2f, true);
        Tick(.3f, true);
        Assert.Equal(1, Count(PointerEvent.Down));
        Assert.Equal(0, Count(PointerEvent.Up));
    }

    [Fact]
    public void MissingUnityDownReleasesOnceAndSuppressesHeldRepeat()
    {
        Tick(0);
        Tick(.01f, true);
        Tick(.1f, true);
        Tick(.22f, true);
        Assert.Equal(0, Count(PointerEvent.Up));
        Tick(.6f, true);
        Assert.NotNull(pointer.Error);
        Tick(.7f, true);
        Tick(.8f, true);
        Assert.Equal(1, Count(PointerEvent.Down));
        Assert.Equal(1, Count(PointerEvent.Up));
    }

    [Fact]
    public void LiveTimingChangeStillSeparatesMoveDownAndUp()
    {
        Tick(0);
        pointer.Delay = 0;
        Tick(.01f, true);
        Assert.Equal(0, Count(PointerEvent.Down));
        Tick(.02f);
        Assert.Equal(1, Count(PointerEvent.Down));
        Assert.Equal(0, Count(PointerEvent.Up));
        pointer.Hold = 0;
        Tick(.03f, held: true);
        Assert.Equal(1, Count(PointerEvent.Up));
    }

    [Theory]
    [InlineData(true,  true,  true,  true,  "previous")]
    [InlineData(false, true,  true,  false, "different")]
    [InlineData(true,  false, true,  false, "different")]
    [InlineData(false, true,  false, true,  "unavailable")]
    public void FailedCursorReadbackIdentifiesTheAttemptedClientPixel(
        bool own, bool set, bool read, bool unchanged, string result)
    {
        var trace = PointerCursor.Miss(702, 569, own, set, read, unchanged);
        using var record = System.Text.Json.JsonDocument.Parse(trace.ToString());
        var row = record.RootElement;
        Assert.Equal(own ? "aim" : "park", row.GetProperty("operation").GetString());
        Assert.Equal(702, row.GetProperty("x").GetInt32());
        Assert.Equal(569, row.GetProperty("y").GetInt32());
        Assert.Equal(set, row.GetProperty("set").GetBoolean());
        Assert.Equal(result, row.GetProperty("readback").GetString());
    }

    [Fact]
    public void InactivePointerParksAnOutsideOrEdgeCursorOnce()
    {
        // The battle map test started outside the game and scrolled away.
        var cursor = new PointerCursor();
        Assert.True(cursor.Park(2314, 218, 853, 491, 1280, 720, 20, true, out int x, out int y));
        Assert.Equal((640, 360), (x, y));
        Assert.False(cursor.Park(2314, 218, 853, 491, 1280, 720, 20, false, out _, out _));
        cursor.Moved(1279, 10, 500, 500);
        Assert.True(cursor.Park(500, 500, 0, 0, 1280, 720, 20, false, out x, out y));
        Assert.Equal((640, 360), (x, y));
    }

    [Fact]
    public void RestoreOnlyTheOriginalOwnedCursorAndRespectManualMotion()
    {
        var cursor = new PointerCursor();
        cursor.Moved(-600, 120, -200, 400);
        cursor.Moved(-200, 400, -150, 500);
        Assert.True(cursor.Park(-150, 500, -800, 20, 800, 600, 20, false, out int x, out int y));
        Assert.Equal((200, 100), (x, y));
        cursor.Moved(-600, 120, -200, 400);
        Assert.False(cursor.Park(-199, 400, -800, 20, 800, 600, 20, false, out _, out _));
        cursor.Moved(-600, 120, -200, 400);
        cursor.Forget();
        Assert.False(cursor.Park(-200, 400, -800, 20, 800, 600, 20, false, out _, out _));
    }

    [Fact]
    public void ClientBoundsAreExclusiveAndWheelUsesSignedHighWord()
    {
        Assert.False(PointerCursor.Inside(-1, 0, 1280, 720));
        Assert.False(PointerCursor.Inside(0, 720, 1280, 720));
        Assert.False(PointerCursor.Inside(1280, 0, 1280, 720));
        Assert.True(PointerCursor.Inside(1279, 719, 1280, 720));
        Assert.Equal(0x00780001, PointerCursor.WheelParam(true, true));
        Assert.Equal(unchecked((int)0xFF880000), PointerCursor.WheelParam(false, false));
    }
}

public class PointerPanTests
{
    readonly List<string> keys = new();
    readonly PointerPan pan;
    bool failUp;

    public PointerPanTests()
    {
        pan = new PointerPan((key, down) =>
        {
            keys.Add((char)key + (down ? "+" : "-"));
            return down || !failUp;
        });
    }

    PanBindings bindings = new('a', 'd', 's', 'w');

    void Frame(float x, float y, bool active = true, bool focused = true, string context = PointerPan.Map)
    {
        pan.BeginFrame(focused, context);
        pan.Pan(active, x, y, bindings);
    }

    [Fact]
    public void Videx13937NearlyHorizontalTravelDoesNotPressUp()
    {
        Frame(0, 0);
        float x = 1, y = .03f;
        Stick.DeadZone(ref x, ref y, .25f);
        Frame(x, y);
        Frame(0, 0);
        Assert.Equal(new[] { "D+", "D-" }, keys);
    }

    [Fact]
    public void MinorAxisHysteresisIsRelativeAndChangesLive()
    {
        Frame(0, 0);
        Frame(-.05f, -.5f);
        Frame(.2f, -.5f); // exactly DefaultEnter * .5
        Frame(.125f, -.5f); // exactly DefaultExit * .5
        Frame(.1f, -.5f);
        Frame(-.15f, -.5f);
        Assert.Equal(new[] { "S+", "D+", "D-" }, keys);
        pan.EnterRatio = .28f;
        Frame(-.15f, -.5f);
        Frame(0, 0);
        Assert.Equal(new[] { "S+", "D+", "D-", "A+", "A-", "S-" }, keys);
    }

    [Fact]
    public void InvalidTuningDoesNotRestoreDriftOrSuppressDiagonals()
    {
        pan.EnterRatio = float.NaN;
        pan.ExitRatio = 0;
        Frame(0, 0);
        Frame(.03f, 1);
        Frame(-.5f, 1);
        Frame(-.03f, 1);
        Assert.Equal(new[] { "W+", "A+", "A-" }, keys);
    }

    [Theory]
    [InlineData("GameContextExplorationIdle GameContextDungeonPauseMenu:panel")]
    [InlineData("GameContextExplorationIdle GameContextDungeonTutorial:panel")]
    [InlineData("GameContextExplorationIdle GameContextDungeonAwakening:panel")]
    [InlineData("GameContextExplorationIdle:table")]
    public void MapUnderOverlayCannotRearmOrPan(string context)
    {
        Frame(0, 0);
        Frame(1, 0);
        Frame(0, 0, context: context);
        Frame(1, 0, context: context);
        Frame(1, 0);
        Frame(0, 0);
        Frame(-1, 0);
        Assert.Equal(new[] { "D+", "D-", "A+" }, keys);
    }

    [Fact]
    public void LiveSwapReleasesOldKeysAndRequiresNeutralEvenOnSuppressedAxis()
    {
        Frame(0, 0);
        Frame(1, 1);
        bindings = new('j', 'w', 'k', 'd');
        Frame(1, .03f);
        Frame(1, 1);
        Assert.Equal(new[] { "D+", "W+", "D-", "W-" }, keys);
        Frame(0, 0);
        Frame(1, 1);
        bindings = default;
        Frame(1, 1);
        bindings = new('j', 'l', 'k', 'i');
        Frame(1, 1);
        Frame(0, 0);
        Frame(-1, -1);
        Assert.Equal(new[] { "D+", "W+", "D-", "W-", "W+", "D+", "W-", "D-", "J+", "K+" }, keys);
    }

    [Fact]
    public void ReboundPanUsesConfiguredVirtualKeysAfterStickFiltering()
    {
        var prefs = new Dictionary<string, int>
        {
            ["BINDING_PanCameraLeft"] = 'j', ["BINDING_PanCameraRight"] = 'l',
            ["BINDING_PanCameraDown"] = 'k', ["BINDING_PanCameraUp"] = 'i'
        };
        bindings = GameBindingLookup.Pan(GameBuild.Steam14431362, (name, _) => prefs[name]);
        Frame(0, 0);
        Frame(1, .03f);
        Frame(.8f, .6f);
        Frame(.02f, 1);
        Frame(0, 0);
        Assert.Equal(new[] { "L+", "I+", "L-", "I-" }, keys);
    }

    [Fact]
    public void FailedReleaseOnRebindBlocksBothAxesAndRetriesOriginalKey()
    {
        Frame(0, 0);
        Frame(1, 0);
        failUp = true;
        bindings = new('j', 'l', 'k', 'i');
        Frame(0, 0);
        failUp = false;
        Frame(1, 1);
        Frame(0, 0);
        Frame(1, 1);
        Assert.Equal(new[] { "D+", "D-", "D-", "L+", "I+" }, keys);
    }

    [Fact]
    public void DiagonalsHoldWithoutRepeatAndReverseUpBeforeDown()
    {
        Frame(0, 0);
        Frame(.5f, 1);
        Frame(1, .7f);
        Frame(-1, -1);
        Frame(0, 0);
        Assert.Equal(new[] { "D+", "W+", "D-", "A+", "W-", "S+", "A-", "S-" }, keys);
    }

    [Theory]
    [InlineData("focus")]
    [InlineData("context")]
    [InlineData("inactive")]
    [InlineData("reset")]
    [InlineData("invalid")]
    public void InterruptionReleasesBothAndEachAxisMustRearm(string loss)
    {
        Frame(1, -1);
        Assert.Empty(keys);
        Frame(0, 0);
        Frame(1, -1);
        if (loss == "reset") pan.Reset();
        else Frame(loss == "invalid" ? float.NaN : 1, -1, loss != "inactive", loss != "focus",
            loss == "context" ? "dialog" : PointerPan.Map);
        Frame(1, -1);
        Assert.Equal(new[] { "D+", "S+", "D-", "S-" }, keys);
        Frame(0, -1);
        Frame(-1, -1);
        Assert.Equal("A+", keys[^1]);
        Assert.Equal(5, keys.Count);
    }

    [Fact]
    public void FailedReleaseRetriesAndCannotTurnIntoAnOppositePress()
    {
        Frame(0, 0);
        Frame(0, 1);
        failUp = true;
        pan.Reset();
        failUp = false;
        Frame(0, -1);
        Assert.Equal(new[] { "W+", "W-", "W-" }, keys);
    }
}
