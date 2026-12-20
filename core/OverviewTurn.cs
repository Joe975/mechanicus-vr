using System;
using System.Collections;
using System.Reflection;
using MechanicusVr.Xr;

namespace MechanicusVr.Core
{
    // Own one horizontal excursion, including the return through a diagonal.
    // A vertical excursion belongs to scrolling until both axes return to neutral.
    internal sealed class OverviewTurn
    {
        string previous;
        bool armed;
        public bool Horizontal { get; private set; }

        public void Reset()
        {
            previous = null;
            Horizontal = armed = false;
        }

        static bool Free(HandSample h, float release) =>
            h.Select < release && h.Confirm < release && h.Squeeze < release &&
            h.Back < release && h.StickClick < release;

        public int Update(int build, bool enabled, bool overview, bool free, string context,
            HandSample left, HandSample right, float release, float deadZone, float snapPress, float snapRelease)
        {
            if (build != GameBuild.Steam14431362 || !enabled || !overview ||
                (context != "GameContextBattleControlMe:panel" && context != "GameContextBattleDeploy:panel") ||
                !right.Active || !right.AimValid || !(Math.Abs(right.StickX) <= 1 && Math.Abs(right.StickY) <= 1) ||
                !(deadZone >= 0 && deadZone < 1 && snapRelease > 0 && snapRelease < snapPress && snapPress <= 1))
            {
                Reset();
                return 0;
            }

            if (context != previous) Reset();
            previous = context;
            float x = right.StickX, y = right.StickY;
            Stick.DeadZone(ref x, ref y, deadZone);
            bool neutral = x*x + y*y < snapRelease*snapRelease;
            bool available = free && Free(right, release) && (!left.Active ||
                (Free(left, release) && left.StickX*left.StickX + left.StickY*left.StickY <= deadZone*deadZone));
            if (neutral)
            {
                Horizontal = false;
                armed = available;
                return 0;
            }
            if (!available || Math.Abs(y) >= snapRelease) armed = false;
            if (!armed) return 0;
            Horizontal = true;
            if (Math.Abs(x) < snapPress) return 0;
            armed = false; // A refused or busy camera must not buffer a turn.
            return x > 0 ? 1 : -1;
        }

        static object Unique(object items, Type type)
        {
            object match = null;
            if (items is IEnumerable list)
                foreach (var item in list)
                    if (item != null && item.GetType() == type)
                    {
                        if (match != null) return null;
                        match = item;
                    }
            return match;
        }

        // The spelling of activeContests is the game's. Never search the
        // config's pool of interpreters, which also includes inactive tasks.
        public static string FindInterpreter(Type manager, Type controlType, Type interpreterType, out object input,
            JsonLine trace = null)
        {
            input = null;
            object Read(string name) => manager.GetField(name,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
            var enabled = Read("isEnabled");
            var active = Observe.Field(Read("provider"), "active");
            if (enabled is bool on) trace?.Bool("inputEnabled", on);
            if (active is bool ready) trace?.Bool("providerActive", ready);
            if (!Equals(enabled, true) || !Equals(active, true)) return "input-disabled";
            var control = Unique(Read("activeContests"), controlType);
            if (control == null) return "camera-context";
            input = Unique(Observe.Field(control, "interpreters"), interpreterType);
            return input == null ? "camera-interpreter" : null;
        }

        // Only call the game's own active camera task. Never broadcast an
        // interpreter event to unknown listeners or retain a task across frames.
        public static string Resolve(object interpreter, Type taskType, int direction,
            out Action rotate, out object container, JsonLine trace = null)
        {
            rotate = null;
            container = null;
            if (direction != 1 && direction != -1) return "direction";
            string name = direction > 0 ? "OnRotatePositive" : "OnRotateNegative";
            trace?.Str("handler", name);
            var handler = Observe.Field(interpreter, name) as Action;
            if (handler == null || handler.GetInvocationList().Length != 1 ||
                handler.Target == null || handler.Target.GetType() != taskType ||
                handler.Method.DeclaringType != taskType || handler.Method.Name != name)
                return "camera-task";
            var task = handler.Target;
            if (trace != null) Observe.Values(trace, task, "disableRotation", "isDragging");
            if (!Equals(Observe.Field(task, "disableRotation"), false)) return "rotation-disabled";
            if (!Equals(Observe.Field(task, "isDragging"), false)) return "dragging";
            var camera = Observe.Field(task, "cameraContainer");
            if (camera == null) return "camera-container";

            // Steam 14431362: SetState disables the cinematic zoom option during
            // reinforcement and StopReinforcementState re-enables it. ZoomTo
            // separately sets cinematicModActive when actually in that zoom.
            var absolute = Observe.Field(camera, "twnRotateCameraEulerAngle");
            var relative = Observe.Field(camera, "twnRotateByCameraEulerAngle");
            if (trace != null)
            {
                Observe.Values(trace, camera, "mod", "cinematicModActive", "zoomCinematicToggler");
                if (Observe.Field(camera, "targetZoom") is float target) trace.Num("targetZoom", target);
                if (Observe.Field(camera, "zoomCinematic") is float zoom) trace.Num("zoomCinematic", zoom);
                trace.Str("rotateTo", TweenState(absolute)).Str("rotateBy", TweenState(relative));
            }
            if (!(Observe.Field(camera, "cinematicModActive") is bool cinematic)) return "cinematic-unknown";
            if (cinematic) return "cinematic-active";
            var mode = Observe.Field(camera, "mod")?.ToString();
            if (mode != "RESTRICTED" && mode != "FREE") return "camera-mode";
            if (Busy(absolute) || Busy(relative)) return "rotating";
            container = camera;
            rotate = handler;
            return null;
        }

        static bool? Active(object tween) => Observe.Field(tween, "active") as bool?;

        public static string TweenState(object tween)
        {
            if (tween == null) return "none";
            if (!(Active(tween) is bool active)) return "unknown";
            return active ? "active" : "inactive";
        }

        public static bool Busy(object tween) => tween != null && Active(tween) != false;
    }
}
