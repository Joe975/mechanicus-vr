using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

// Drive the actual XrInput delegates without loading a DLL or opening an XR session.
public sealed unsafe class InputSafetyTests
{
    readonly Dictionary<string, ulong> paths = new();
    readonly Dictionary<ulong, string> actions = new();
    readonly OpenXrApi api = (OpenXrApi)RuntimeHelpers.GetUninitializedObject(typeof(OpenXrApi));
    int indexResult, touchResult, sync;
    ulong aimFlags = 15, gripFlags = 15;
    string inactive, pressed;

    public InputSafetyTests()
    {
        api.StringToPath = (_, text, path) =>
        {
            string key = XrT.Get(text, 256);
            if (!paths.ContainsKey(key)) paths.Add(key, (ulong)paths.Count + 1);
            *path = paths[key];
            return 0;
        };
        api.CreateActionSet = (_, _, result) => { *result = 1; return 0; };
        api.CreateAction = (_, info, result) =>
        {
            *result = (ulong)actions.Count + 1;
            actions.Add(*result, XrT.Get(info->Name, 64));
            return 0;
        };
        api.SuggestInteractionProfileBindings = (_, info) =>
            info->InteractionProfile == paths[XrBindings.Index] ? indexResult : touchResult;
        api.AttachSessionActionSets = (_, _) => 0;
        api.CreateActionSpace = (_, info, space) => { *space = info->Action; return 0; };
        api.SyncActions = (_, _) => sync;
        api.GetCurrentInteractionProfile = (_, path, state) =>
        {
            state->InteractionProfile = paths[path == paths[XrBindings.Hands[0]] ? XrBindings.Index : XrBindings.Touch];
            return 0;
        };
        api.GetActionStatePose = (_, info, state) =>
        {
            state->IsActive = inactive == actions[info->Action] ? 0u : 1u;
            return 0;
        };
        api.GetActionStateFloat = (_, info, state) =>
        {
            var name = actions[info->Action];
            state->IsActive = inactive == name ? 0u : 1u;
            state->CurrentState = pressed == name ? 1 : 0;
            return 0;
        };
        api.GetActionStateVector2f = (_, _, state) => { state->IsActive = 1; return 0; };
        api.LocateSpace = (space, _, _, loc) =>
        {
            loc->LocationFlags = actions[space] == XrBindings.Aim ? aimFlags : gripFlags;
            loc->Pose = XrPosef.Identity;
            return 0;
        };
    }

    XrInput Input() => new XrInput(api, 1, 2, _ => { });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void TouchTriggerAndStickFollowTheirOwnAimAndGrip(int pressing)
    {
        // Distinct spaces and subactions matter even when the profiles match.
        var spaces = new Dictionary<ulong, (int hand, string action)>();
        int Hand(ulong path)
        {
            if (path == paths["/user/hand/left"]) return 0;
            Assert.Equal(paths["/user/hand/right"],path);
            return 1;
        }
        api.GetCurrentInteractionProfile = (_, _, state) =>
        {
            state->InteractionProfile = paths[XrBindings.Touch];
            return 0;
        };
        api.CreateActionSpace = (_, info, space) =>
        {
            *space = (ulong)spaces.Count+1;
            spaces.Add(*space,(Hand(info->SubactionPath),actions[info->Action]));
            return 0;
        };
        api.LocateSpace = (space, _, _, loc) =>
        {
            var (hand,action) = spaces[space];
            loc->LocationFlags = XrInput.TrackedPose;
            loc->Pose = XrPosef.Identity;
            loc->Pose.Px = (hand == 0 ? -1 : 1) * (action == XrBindings.Aim ? .2f : .3f);
            return 0;
        };
        api.GetActionStateFloat = (_, info, state) =>
        {
            state->IsActive = 1;
            state->CurrentState = Hand(info->SubactionPath) == pressing ? 1 : 0;
            return 0;
        };
        api.GetActionStateVector2f = (_, info, state) =>
        {
            state->IsActive = 1;
            state->X = Hand(info->SubactionPath) == 0 ? -1 : 1;
            return 0;
        };
        var input = Input();
        Assert.True(input.Sync());
        var panel = new Surface(Vec3.Forward,Quat.Identity,1,1000,600);
        var rays = new PanelHover.Ray[2];
        var pixel = new int[2];
        for (int i = 0; i < 2; i++)
        {
            var h = input.Read(i,1,2);
            Assert.True(h.GripValid && h.AimValid);
            Assert.Equal(i == 0 ? -.2f : .2f,h.AimPosition.X);
            Assert.Equal(i == 0 ? -.3f : .3f,h.GripPosition.X);
            Assert.Equal(i == 0 ? -1f : 1f,h.StickX);
            Assert.All(new[] {h.Select,h.Squeeze,h.Confirm,h.Back,h.StickClick},
                value => Assert.Equal(i == pressing ? 1f : 0f,value));
            var trigger = new AnalogButton();
            trigger.Update(true,0,default);
            trigger.Update(h.Can(HandActions.Select),h.Select,default);
            bool hit = panel.Hit(h.AimPosition,h.AimRotation * Vec3.Forward,out pixel[i],out _,out _);
            rays[i] = new PanelHover.Ray(hit,trigger.Pressed);
        }
        int owner = 1-pressing;
        owner = PanelHover.Choose(owner,false,false,rays[owner],rays[1-owner]);
        Assert.Equal(pressing,owner);
        Assert.Equal(pressing == 0 ? 300 : 700,pixel[owner]);
    }

    [Fact]
    public void ReleaseAtOrAfterDeadlineIsOneHoldEvenWithoutIntermediateFrame()
    {
        var b = new TapOrHold();
        b.Update(true, false, 0, 1);
        b.Update(true, true, 1, 1);
        b.Update(true, true, 1.98f, 1);
        b.Update(true, false, 2.04f, 1);
        Assert.True(b.Held);
        Assert.False(b.Tapped);
        b.Update(true, false, 3, 1);
        Assert.False(b.Held || b.Tapped);
    }

    [Fact]
    public void BackActionDisappearingIsNotATap()
    {
        var input = Input();
        var b = new TapOrHold();
        void Step(float time)
        {
            Assert.True(input.Sync());
            var h = input.Read(0, 1, 2);
            b.Update(h.Can(HandActions.Back), h.Back >= .65f, time, 1);
        }
        Step(0);
        pressed = XrBindings.Back;
        Step(1);
        inactive = XrBindings.Back;
        Step(1.2f);
        Assert.False(b.Tapped || b.Held);
    }

    [Fact]
    public void UntrackedAndInactiveGripAreNotUsable()
    {
        var input = Input();
        Assert.True(input.Sync());
        aimFlags = 3;
        Assert.False(input.Read(0, 1, 2).AimValid);
        aimFlags = 15;
        gripFlags = 7;
        Assert.False(input.Read(0, 1, 2).GripValid);
        gripFlags = 15;
        inactive = XrBindings.Squeeze;
        Assert.False(input.Read(0, 1, 2).GripValid);
    }

    [Fact]
    public void TouchAcceptanceDoesNotEnableRejectedIndex()
    {
        indexResult = XrResults.PathUnsupported;
        var input = Input();
        Assert.True(input.Sync());
        Assert.False(input.Read(0, 1, 2).Active);
        Assert.True(input.Read(1, 1, 2).Active);
    }

    [Fact]
    public void NoAcceptedBindingsLeavesInputDisabledWithoutThrowing()
    {
        indexResult = touchResult = XrResults.PathUnsupported;
        Assert.False(Input().Sync());
    }

    [Theory]
    [InlineData(XrResults.SessionNotFocused)]
    [InlineData(XrResults.RuntimeFailure)]
    public void OldSamplesUnavailableAfterBadSync(int result)
    {
        var input = Input();
        Assert.True(input.Sync());
        Assert.True(input.Read(0, 1, 2).Active);
        sync = result;
        Assert.False(input.Sync());
        Assert.False(input.Read(0, 1, 2).Active);
    }

    [Fact]
    public void InvalidReleaseAfterDeadlineCancelsRatherThanRecentres()
    {
        var b = new TapOrHold();
        b.Update(true, false, 0, 1);
        b.Update(true, true, 1, 1);
        b.Update(false, false, 2.04f, 1);
        Assert.False(b.Held || b.Tapped);
        b.Update(true, true, 3, 1);
        b.Update(true, false, 5, 1);
        Assert.False(b.Held || b.Tapped);
    }

    [Fact]
    public void ProductionGripGateRequiresBothTrackedPosesAndBothActions()
    {
        var input = Input();
        Assert.True(input.Sync());
        pressed = XrBindings.Squeeze;
        Assert.True(input.Read(0, 1, 2).GripValid);
        foreach (var action in new[] { XrBindings.Aim, XrBindings.Grip, XrBindings.Select, XrBindings.Squeeze })
        {
            inactive = action;
            Assert.False(input.Read(0, 1, 2).GripValid);
        }
        inactive = null;
        aimFlags = 11;
        Assert.False(input.Read(0, 1, 2).GripValid);
        aimFlags = 15;
        gripFlags = 11;
        var hand = input.Read(0, 1, 2);
        Assert.True(hand.AimValid);
        Assert.False(hand.GripValid);
    }

    [Fact]
    public void GripLossInterruptsBothGrabbersUntilNeutral()
    {
        var input = Input();
        var gate = new ControlGate();
        var panelGrip = new AnalogButton();
        var table = new SeatedTable();
        var samples = new HandSample[2];
        float x = 0;
        void Step()
        {
            Assert.True(input.Sync());
            samples[0] = input.Read(0, 1, 2);
            samples[0].GripPosition = Vec3.Right * x;
            bool active = !gate.Observe(ControlBlock.None, false, input, samples, false);
            panelGrip.Update(active && samples[0].GripValid, samples[0].Squeeze, table.Settings.Grip);
            table.Update(1, Vec3.Zero, Quat.Identity, Vec3.Zero, 1, Vec3.Zero, Quat.Identity, samples, active, false, .01f);
        }
        Step();
        pressed = XrBindings.Squeeze;
        Step();
        Assert.True(panelGrip.Down);
        var before = table.ToWorld(Vec3.Zero);
        inactive = XrBindings.Squeeze;
        Step();
        inactive = null;
        Step();
        x = 1;
        Step();
        x = 2;
        Step();
        Assert.False(panelGrip.Down);
        Near.Eq(before, table.ToWorld(Vec3.Zero));
        pressed = null;
        Step();
        pressed = XrBindings.Squeeze;
        Step();
        x = 3;
        Step();
        Assert.True(panelGrip.Down);
        Near.Eq(before - Vec3.Right, table.ToWorld(Vec3.Zero));
    }

    [Fact]
    public void IndependentControllerFailuresAndHeldReturns()
    {
        var input = Input();
        var gate = new ControlGate();
        var hands = new HandSample[2];
        var button = new AnalogButton();
        void Step()
        {
            Assert.True(input.Sync());
            hands[0] = input.Read(0, 1, 2);
            bool reset = gate.Observe(ControlBlock.None, false, input, hands, false);
            button.Update(!reset && hands[0].Can(HandActions.Confirm), hands[0].Confirm, default);
        }
        Step();
        Assert.True(gate.Changed);
        pressed = XrBindings.Confirm;
        Step();
        Assert.True(button.Pressed);
        Assert.False(gate.Changed); // no status logging for analog level changes
        inactive = XrBindings.Confirm;
        Step();
        Assert.True(button.Released);
        Assert.True(hands[0].Can(HandActions.Back));
        Assert.False(hands[0].Can(HandActions.Confirm));
        inactive = null;
        Step();
        Step();
        Assert.False(button.Down);
        pressed = null;
        Step();
        pressed = XrBindings.Confirm;
        Step();
        Assert.True(button.Pressed);
    }

    [Fact]
    public void QueryFailureAndNonFiniteLevelsDisableOnlyAffectedActions()
    {
        var input = Input();
        Assert.True(input.Sync());
        api.GetActionStateFloat = (_, info, state) =>
        {
            state->IsActive = 1;
            state->CurrentState = actions[info->Action] == XrBindings.Back ? float.NaN : 1;
            return actions[info->Action] == XrBindings.Confirm ? XrResults.RuntimeFailure : 0;
        };
        api.GetActionStateVector2f = (_, _, state) =>
        {
            state->IsActive = 1;
            state->X = float.PositiveInfinity;
            return 0;
        };
        var h = input.Read(0, 1, 2);
        Assert.True(h.Active);
        Assert.False(h.Can(HandActions.Back));
        Assert.False(h.Can(HandActions.Confirm));
        Assert.False(h.Can(HandActions.Stick));
        Assert.Equal(0, h.StickX);
        Assert.Equal(0, h.Confirm);
        Assert.Equal(0, h.Back);
    }

    [Fact]
    public void ProfileLossCannotReusePreviousHandAndSyncCanRecover()
    {
        var input = Input();
        Assert.True(input.Sync());
        Assert.Equal(XrBindings.Index, input.Profile(0));
        Assert.True(input.Accepted(0));
        var profile = api.GetCurrentInteractionProfile;
        api.GetCurrentInteractionProfile = (_, _, state) => { state->InteractionProfile = 0; return 0; };
        Assert.True(input.Sync());
        Assert.False(input.Read(0, 1, 2).Active);
        api.GetCurrentInteractionProfile = (_, _, _) => XrResults.RuntimeFailure;
        Assert.True(input.Sync());
        Assert.False(input.Accepted(0));
        api.GetCurrentInteractionProfile = profile;
        sync = XrResults.SessionNotFocused;
        Assert.False(input.Sync());
        Assert.Equal(sync, input.SyncResult);
        Assert.False(input.Accepted(1));
        sync = 0;
        Assert.True(input.Sync());
        Assert.True(input.Accepted(1));
    }

    [Fact]
    public void FailedAttachLeavesControllerPathDisabled()
    {
        api.AttachSessionActionSets = (_, _) => XrResults.RuntimeFailure;
        var input = Input();
        Assert.False(input.Ready);
        Assert.False(input.Sync());
        Assert.Null(input.SyncResult);
    }

    [Fact]
    public void StandbyBypassIsConfinedToVirtualHands()
    {
        Assert.Equal(ControlBlock.None, ControlGate.Check(true, true, true, false, false, true, true));
        Assert.Equal(ControlBlock.View, ControlGate.Check(false, true, true, false, false, true, true));
        Assert.Equal(ControlBlock.Tracking, ControlGate.Check(true, true, true, false, true, false, false));
        Assert.Equal(ControlBlock.Tracking, ControlGate.Check(true, true, true, true, true, false, true));
        Assert.Equal(ControlBlock.Sync, ControlGate.Check(true, true, true, true, false, false, false));
        Assert.Equal(ControlBlock.None, ControlGate.Check(true, true, true, true, true, false, false));
        foreach (bool test in new[] { true, false })
        {
            Assert.Equal(ControlBlock.DesktopFocus, ControlGate.Check(true, false, true, true, true, test, test));
            Assert.Equal(ControlBlock.XrFocus, ControlGate.Check(true, true, false, true, true, test, test));
        }
    }

    [Fact]
    public void TransientFocusLossAndModeSwitchInterruptHeldState()
    {
        var input = Input();
        Assert.True(input.Sync());
        var gate = new ControlGate();
        var samples = new[] { input.Read(0, 1, 2), input.Read(1, 1, 2) };
        Assert.False(gate.Observe(ControlBlock.None, false, input, samples, false));
        Assert.True(gate.Observe(ControlBlock.None, false, input, samples, true));
        Assert.True(gate.Observe(ControlBlock.None, true, input, samples, false));
        sync = XrResults.SessionNotFocused;
        Assert.False(input.Sync());
        Assert.False(gate.Observe(ControlBlock.None, true, input, samples, false));
        Assert.True(gate.Changed);
        Assert.True(gate.Observe(ControlBlock.Sync, false, input, samples, false));
    }

    [Fact]
    public void PoseStateMatchesX64Layout()
    {
        Assert.Equal(24, sizeof(XrActionStatePose));
        Assert.Equal(16, System.Runtime.InteropServices.Marshal.OffsetOf<XrActionStatePose>("IsActive").ToInt32());
    }

    // Skip the native loader. Only the managed event and view delegates are used.
    XrSession Session()
    {
        var session = (XrSession)RuntimeHelpers.GetUninitializedObject(typeof(XrSession));
        var type = typeof(XrSession);
        type.GetField(nameof(XrSession.Api)).SetValue(session, api);
        type.GetField(nameof(XrSession.Life)).SetValue(session, new XrLifecycle());
        type.GetProperty(nameof(XrSession.Instance)).SetValue(session, 1UL);
        type.GetProperty(nameof(XrSession.Input)).SetValue(session, Input());
        type.GetField("log", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .SetValue(session, new Action<string>(_ => { }));
        return session;
    }

    [Fact]
    public void InferredHeadCanRenderButCannotControl()
    {
        var session = Session();
        var views = new XrView[2];
        ulong flags = 15;
        api.LocateViews = (_, _, state, _, count, _) =>
        {
            *count = 2;
            state->ViewStateFlags = flags;
            return 0;
        };
        Assert.True(session.LocateViews(1, views));
        Assert.True(session.ViewsTracked);
        flags = 7;
        Assert.True(session.LocateViews(2, views));
        Assert.False(session.ViewsTracked);
        flags = 0;
        Assert.False(session.LocateViews(3, views));
        Assert.False(session.ViewsTracked);
    }

    [Fact]
    public void FocusRoundTripInOnePollStillInterrupts()
    {
        var session = Session();
        session.Life.OnState(XrState.Ready);
        session.Life.OnState(XrState.Focused);
        var events = new Queue<XrState>(new[] { XrState.Visible, XrState.Focused });
        api.PollEvent = (_, data) =>
        {
            if (events.Count == 0) return XrResults.EventUnavailable;
            data->Type = XrT.EventDataSessionStateChanged;
            ((XrEventDataSessionStateChanged*)data)->State = (int)events.Dequeue();
            return 0;
        };
        Assert.True(session.PollEvents(() => throw new InvalidOperationException("focus must not wait")));
        Assert.True(session.Life.InputActive);
        Assert.True(session.InputInterrupted(false));
        Assert.True(session.PollEvents());
        Assert.False(session.InputInterrupted(false));
    }

    [Fact]
    public void ControllerReconnectDoesNotInterruptVirtualScript()
    {
        var session = Session();
        bool sent = false;
        api.PollEvent = (_, data) =>
        {
            if (sent) return XrResults.EventUnavailable;
            sent = true;
            data->Type = XrT.EventDataInteractionProfileChanged;
            return 0;
        };
        Assert.True(session.PollEvents(() => throw new InvalidOperationException("profile must not wait")));
        Assert.True(session.InputInterrupted(false));
        Assert.False(session.InputInterrupted(true));
    }

    void Events(params XrState[] states)
    {
        int index = 0;
        api.PollEvent = (_, data) =>
        {
            if (index == states.Length) return XrResults.EventUnavailable;
            data->Type = XrT.EventDataSessionStateChanged;
            ((XrEventDataSessionStateChanged*)data)->State = (int)states[index++];
            return 0;
        };
    }

    [Fact]
    public void InputPollGuardsOnlyRealSessionCommandsInOrder()
    {
        var session = Session();
        var order = new List<string>();
        api.BeginSession = (_, _) => { order.Add("begin"); return 0; };
        api.EndSession = _ => { order.Add("end"); return 0; };
        Events(XrState.Stopping, XrState.Ready, XrState.Ready, XrState.Focused,
               XrState.Visible, XrState.Focused, XrState.Stopping, XrState.Stopping,
               XrState.Idle, XrState.Ready, XrState.Focused);
        Assert.True(session.PollEvents(() => order.Add(session.Life.Running ? "drain-running" : "drain-idle")));
        Assert.Equal(new[] { "drain-idle", "begin", "drain-running", "end", "drain-idle", "begin" }, order);
        Assert.True(session.InputInterrupted(false));
        Assert.True(session.Life.InputActive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedDrainCannotChangeRunningStateOrIssueSessionCall(bool running)
    {
        var session = Session();
        if (running) session.Life.OnState(XrState.Ready);
        int called = 0;
        api.BeginSession = (_, _) => { called++; return 0; };
        api.EndSession = _ => { called++; return 0; };
        Events(running ? XrState.Stopping : XrState.Ready);
        Assert.Throws<TimeoutException>(() => session.PollEvents(() => throw new TimeoutException()));
        Assert.Equal(0, called);
        Assert.Equal(running, session.Life.Running);
        Assert.Equal(running ? XrState.Ready : XrState.Unknown, session.Life.State);
    }

    [Theory]
    [InlineData(XrState.LossPending)]
    [InlineData(XrState.Exiting)]
    public void ShutdownDrainsOnceAndNeverRestarts(XrState terminal)
    {
        var session = Session();
        session.Life.OnState(XrState.Ready);
        Events(terminal, terminal, XrState.Ready);
        int drains = 0;
        Assert.False(session.PollEvents(() => drains++));
        Assert.Equal(1, drains);
        Assert.False(session.Life.Running);
    }

    [Fact]
    public void InstanceLossAlsoDrainsBeforeShutdown()
    {
        var session = Session();
        bool pending = true;
        api.PollEvent = (_, data) =>
        {
            if (!pending) return XrResults.EventUnavailable;
            pending = false;
            data->Type = XrT.EventDataInstanceLossPending;
            return 0;
        };
        int drains = 0;
        Assert.False(session.PollEvents(() => drains++));
        Assert.Equal(1, drains);
        Assert.True(session.Life.Ended);
    }

    [Fact]
    public void RepeatedSessionTransitionsReuseTheBarrierWithoutAllocation()
    {
        var life = new XrLifecycle();
        int drains = 0;
        Action barrier = () => drains++;
        life.OnState(XrState.Ready, barrier);
        life.OnState(XrState.Stopping, barrier);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            life.OnState(XrState.Ready, barrier);
            life.OnState(XrState.Focused, barrier);
            life.OnState(XrState.Stopping, barrier);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(202, drains);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void EmptyPollWithCachedBarrierDoesNotAllocateOrWait()
    {
        var session = Session();
        Events();
        Action barrier = () => throw new InvalidOperationException("unexpected drain");
        session.PollEvents(barrier);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) session.PollEvents(barrier);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }
}
