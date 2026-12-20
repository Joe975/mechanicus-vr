using System;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class OverviewRotateTests
{
    // Night-grade 38652 (bridge) and 38698 (unit). Rounded distances,
    // synthetic identities. Changing the viewpoint must preserve occlusion.
    [Theory]
    [InlineData(33.482f, 33.580f, 0)]
    [InlineData(30.370f, 33.329f, -7)]
    public void OriginalProjectionRefusesBothTargets(float blocker, float distance, int unit)
    {
        var hits = new BoardHits();
        hits.Add(new BoardHit(Vec3.Up, distance, 1, unit));
        hits.Add(new BoardHit(Vec3.Up, blocker, 2, 3), platformScenery: true);
        Assert.Equal("platform-occluded", hits.Rejection(true));
        Assert.False(hits.Native.Valid);
    }

    const string Me = "GameContextBattleControlMe:panel";
    const string Deploy = "GameContextBattleDeploy:panel";
    const int Build = GameBuild.Steam14431362;
    readonly OverviewTurn turn = new OverviewTurn();

    int Step(float x, float y = 0, string context = Me, bool enabled = true, bool overview = true,
        bool free = true, bool valid = true, bool active = true, float squeeze = 0, float click = 0,
        int build = Build, HandSample left = default, float press = .7f)
    {
        var right = new HandSample { Active = active, AimValid = valid, StickX = x, StickY = y,
            Squeeze = squeeze, StickClick = click };
        return turn.Update(build, enabled, overview, free, context, left, right, .35f, .2f, press, .3f);
    }

    [Fact]
    public void NeutralThenOnePerPushEvenWhenCameraRefuses()
    {
        Assert.Equal(0, Step(1));
        Assert.Equal(0, Step(0));
        Assert.Equal(0, Step(.7f)); // below threshold after radial dead zone
        Assert.Equal(1, Step(.7f, press: .6f));
        Assert.True(turn.Horizontal);
        Assert.Equal(0, Step(1));
        Assert.Equal(0, Step(-1));
        Assert.Equal(0, Step(0, 1));
        Assert.True(turn.Horizontal);
        Assert.Equal(0, Step(-1));
        Assert.Equal(0, Step(0));
        Assert.False(turn.Horizontal);
        Assert.Equal(-1, Step(-1));
    }

    [Theory]
    [InlineData("GameContextBattleControlMe:table")]
    [InlineData("GameContextBattleControlMe GameContextDungeonTutorial:panel")]
    [InlineData("GameContextBattleControlMe GameContextBattleConfirmMove:panel")]
    [InlineData("GameContextBattleControlSkill:panel")]
    [InlineData("GameContextBattleDeploy GameContextDialog:panel")]
    [InlineData("GameContextMainMenu:panel")]
    [InlineData(null)]
    public void RefuseOtherViewsAndLayers(string context)
    {
        Step(0);
        Assert.Equal(0, Step(1, context: context));
        Assert.False(turn.Horizontal);
        Assert.Equal(0, Step(1));
    }

    [Fact]
    public void ChangingEligibleContextOrResetAlsoRequiresNeutral()
    {
        Step(0);
        Assert.Equal(0, Step(1, context: Deploy));
        Step(0, context: Deploy);
        Assert.Equal(1, Step(1, context: Deploy));
        Step(0);
        turn.Reset();
        Assert.Equal(0, Step(1));
    }

    [Fact]
    public void UnsafeSamplesConsumeThePush()
    {
        void Reject(Func<int> sample)
        {
            Step(0);
            Assert.Equal(0, sample());
            Assert.Equal(0, Step(1));
        }
        Reject(() => Step(1, build: GameBuild.Unknown));
        Reject(() => Step(1, build: Build + 1));
        Reject(() => Step(1, enabled: false));
        Reject(() => Step(1, overview: false));
        Reject(() => Step(1, free: false));
        Reject(() => Step(1, active: false));
        Reject(() => Step(1, valid: false));
        Reject(() => Step(1, squeeze: .5f));
        Reject(() => Step(1, click: 1));
        Reject(() => Step(1, left: new HandSample { Active = true, Back = 1 }));
        Reject(() => Step(1, left: new HandSample { Active = true, StickY = 1 }));
        Reject(() => Step(float.NaN));
        Reject(() => Step(1, float.PositiveInfinity));
        Reject(() => Step(1, 1));
        Reject(() => Step(0, -1));
        Assert.False(turn.Horizontal);
    }

    sealed class Camera
    {
        public bool? cinematicModActive = false;
        public bool zoomCinematicToggler;
        public float targetZoom = 4, zoomCinematic = 10;
        public string mod = "RESTRICTED";
        public object twnRotateCameraEulerAngle, twnRotateByCameraEulerAngle;
    }

    sealed class TaskStub
    {
        public bool disableRotation, isDragging;
        public Camera cameraContainer = new Camera();
        public int Steps;
        public void OnRotatePositive() => Steps++;
        public void OnRotateNegative() => Steps--;
    }

    sealed class Interpreter
    {
        public Action OnRotatePositive, OnRotateNegative;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void ResolveOnlyTheRequestedLiveTask(int direction)
    {
        var task = new TaskStub();
        var input = new Interpreter { OnRotatePositive = task.OnRotatePositive, OnRotateNegative = task.OnRotateNegative };
        Assert.Null(OverviewTurn.Resolve(input, typeof(TaskStub), direction, out var rotate, out var camera));
        Assert.Same(task.cameraContainer, camera);
        Assert.Equal(0, task.Steps);
        rotate();
        Assert.Equal(direction, task.Steps);
    }

    // Night-guard 7009 / 8190. Both stick edges reached the active camera task.
    // Reproduce the false refusal with cinematic zoom available but not engaged.
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void CinematicZoomAvailableDuringOrdinaryBattleDoesNotBlockNativeTurns(int direction)
    {
        var task = new TaskStub();
        task.cameraContainer.zoomCinematicToggler = true;
        var input = new Interpreter { OnRotatePositive = task.OnRotatePositive, OnRotateNegative = task.OnRotateNegative };
        Step(0);
        int edge = Step(direction);
        Assert.Equal(direction, edge);
        var trace = new JsonLine();
        Assert.Null(OverviewTurn.Resolve(input, typeof(TaskStub), edge, out var rotate, out var camera, trace));
        using var record = System.Text.Json.JsonDocument.Parse(trace.ToString());
        var fields = record.RootElement;
        Assert.True(fields.GetProperty("zoomCinematicToggler").GetBoolean());
        Assert.False(fields.GetProperty("cinematicModActive").GetBoolean());
        Assert.False(fields.GetProperty("disableRotation").GetBoolean());
        Assert.Equal("RESTRICTED", fields.GetProperty("mod").GetString());
        Assert.Equal(4, fields.GetProperty("targetZoom").GetSingle());
        Assert.Equal(10, fields.GetProperty("zoomCinematic").GetSingle());
        Assert.Equal(direction > 0 ? "OnRotatePositive" : "OnRotateNegative", fields.GetProperty("handler").GetString());
        Assert.Same(task.cameraContainer, camera);
        rotate();
        Assert.Equal(direction, task.Steps);
        Assert.Equal(0, Step(direction));
    }

    [Fact]
    public void FailClosedOnWrongHandlerDisabledOrBusyTask()
    {
        var task = new TaskStub();
        var input = new Interpreter();
        void Reject()
        {
            Assert.NotNull(OverviewTurn.Resolve(input, typeof(TaskStub), 1, out var rotate, out var camera));
            Assert.Null(rotate);
            Assert.Null(camera);
        }
        Reject();
        input.OnRotatePositive = task.OnRotateNegative;
        Reject();
        input.OnRotatePositive += task.OnRotatePositive;
        Reject();
        input.OnRotatePositive = task.OnRotatePositive;
        task.disableRotation = true;
        Reject();
        task.disableRotation = false;
        task.isDragging = true;
        Reject();
        task.isDragging = false;
        var c = task.cameraContainer;
        c.mod = "REINFORCEMENT";
        Reject();
        c.mod = "FREE";
        c.cinematicModActive = true;
        Reject();
        c.cinematicModActive = false;
        c.zoomCinematicToggler = true;
        c.twnRotateCameraEulerAngle = new Tween { active = true };
        Reject();
        c.twnRotateCameraEulerAngle = new Tween();
        c.twnRotateByCameraEulerAngle = new object();
        Reject();
        c.twnRotateByCameraEulerAngle = null;
        Assert.Null(OverviewTurn.Resolve(input, typeof(TaskStub), 1, out _, out _));
        Assert.Equal(0, task.Steps);
    }

    [Theory]
    [InlineData(true, true, "cinematic-active")]
    [InlineData(false, true, "cinematic-active")]
    [InlineData(true, null, "cinematic-unknown")]
    public void ActiveOrUnreadableCinematicStateStillBlocks(bool option, bool? active, string expected)
    {
        var task = new TaskStub();
        task.cameraContainer.zoomCinematicToggler = option;
        task.cameraContainer.cinematicModActive = active;
        var input = new Interpreter { OnRotatePositive = task.OnRotatePositive };
        var trace = new JsonLine();
        Assert.Equal(expected, OverviewTurn.Resolve(input, typeof(TaskStub), 1, out var rotate, out var camera, trace));
        Assert.Null(rotate);
        Assert.Null(camera);
        Assert.Equal(0, task.Steps);
    }

    [Fact]
    public void NativePermissionAndTweenStateStillGateRotation()
    {
        var task = new TaskStub();
        var input = new Interpreter { OnRotateNegative = task.OnRotateNegative };
        var c = task.cameraContainer;
        c.zoomCinematicToggler = true;
        string Refusal(JsonLine trace = null) => OverviewTurn.Resolve(input, typeof(TaskStub), -1, out _, out _, trace);
        task.disableRotation = true;
        Assert.Equal("rotation-disabled", Refusal());
        task.disableRotation = false;
        task.isDragging = true;
        Assert.Equal("dragging", Refusal());
        task.isDragging = false;
        c.mod = "REINFORCEMENT";
        Assert.Equal("camera-mode", Refusal());
        c.mod = "FREE";
        var motion = new Tween { active = true };
        c.twnRotateByCameraEulerAngle = motion;
        var trace = new JsonLine();
        Assert.Equal("rotating", Refusal(trace));
        Assert.Contains("\"rotateBy\":\"active\"", trace.ToString());
        Assert.True(OverviewTurn.Busy(motion));
        motion.active = false;
        Assert.False(OverviewTurn.Busy(motion));
        Assert.Null(Refusal());
        task.cameraContainer = null;
        Assert.Equal("camera-container", Refusal());
    }

    static class Manager
    {
        public static bool isEnabled;
        public static Provider provider = new Provider();
        public static object[] activeContests;
    }
    sealed class Provider { public bool active; }
    sealed class Control { public object[] interpreters; }

    [Fact]
    public void ResolveOnlyOneCurrentlyEnabledCameraInterpreter()
    {
        string Find(out object value) => OverviewTurn.FindInterpreter(typeof(Manager), typeof(Control),
            typeof(Interpreter), out value);

        var expected = new Interpreter();
        var control = new Control { interpreters = new object[] { new object(), expected } };
        Manager.activeContests = new object[] { null, new object(), control };
        Manager.isEnabled = false;
        Manager.provider.active = true;
        Assert.Equal("input-disabled", Find(out _));
        Manager.isEnabled = true;
        Manager.provider.active = false;
        Assert.Equal("input-disabled", Find(out _));
        Manager.provider.active = true;
        Assert.Null(Find(out var found));
        Assert.Same(expected, found);
        control.interpreters = new object[] { expected, new Interpreter() };
        Assert.Equal("camera-interpreter", Find(out _));
        control.interpreters = new object[] { expected };
        Manager.activeContests = new object[] { control, new Control() };
        Assert.Equal("camera-context", Find(out _));
        Manager.activeContests = new object[0];
        Assert.Equal("camera-context", Find(out _));
    }

    sealed class Tween { public bool active; }
}
