using System;
using BepInEx.Configuration;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;

namespace MechanicusVr
{
    // Overview shows the native camera on the panel. Use the active game's
    // quarter-turn, independently of the seated rig's tabletop orientation.
    internal sealed class OverviewRotate
    {
        readonly Plugin plugin;
        readonly OverviewTurn turn = new OverviewTurn();
        readonly ConfigEntry<bool> enabled;
        readonly ConfigEntry<float> release, deadZone, snapPress, snapRelease;
        Transform observing;
        object tween;
        float startYaw;
        int requestFrame, requestedDirection;
        string observedContext;

        public OverviewRotate(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            enabled = config.Bind("Controls", "NativeOverviewRotate", false,
                "Horizontal right stick turns the native camera one quarter-turn in battle overview.");
            config.TryGetEntry("Controls", "ReleaseThreshold", out release);
            config.TryGetEntry("Seated", "DeadZone", out deadZone);
            config.TryGetEntry("Seated", "SnapPress", out snapPress);
            config.TryGetEntry("Seated", "SnapRelease", out snapRelease);
        }

        public void Reset()
        {
            turn.Reset();
            if (observedContext != null) Finish("interrupted");
        }

        void Finish(string action)
        {
            var row = Row(observedContext).Str("event", action).Int("requestFrame", requestFrame)
                .Int("direction", requestedDirection).Num("startYaw", startYaw)
                .Str("rotateBy", OverviewTurn.TweenState(tween));
            if (observing != null)
            {
                // CameraContainer.GetRotationY uses the pivot's local Y, not the
                // Shake child or the seated rig. Preserve sign across 0/360.
                float yaw = observing.localEulerAngles.y;
                row.Num("yaw", yaw).Num("delta", Mathf.DeltaAngle(startYaw, yaw));
            }
            observing = null;
            observedContext = null;
            tween = null;
            plugin.Records.Write(row);
        }

        // Call on every input frame, including disabled frames. Free includes
        // the laser's foreground/physical-button check. True consumes stick Y.
        public bool Tick(bool overview, bool free, string context, HandSample[] hands)
        {
            if (!enabled.Value || plugin.Build != GameBuild.Steam14431362 || !overview ||
                !Application.isFocused || hands == null || hands.Length != 2 ||
                release == null || deadZone == null || snapPress == null || snapRelease == null)
            {
                Reset();
                return false;
            }

            try
            {
                if (observedContext != null)
                {
                    if (observedContext != context || observing == null) Reset();
                    else if (!OverviewTurn.Busy(tween)) Finish("sample");
                }
                int direction = turn.Update(plugin.Build, enabled.Value, overview, free, context,
                    hands[0], hands[1], release.Value, deadZone.Value, snapPress.Value, snapRelease.Value);
                if (direction != 0)
                {
                    var row = Row(context).Int("direction", direction);
                    string reason = Request(direction, context, row);
                    if (reason != null) row.Str("reason", reason);
                    plugin.Records.Write(row.Str("event", reason == null ? "request" : "refused"));
                }
                return turn.Horizontal;
            }
            catch (Exception e)
            {
                Reset();
                plugin.Records.Write(Row(context).Str("event", "error").Str("detail", e.GetType().Name + " " + e.Message));
                return true;
            }
        }

        static JsonLine Row(string context) =>
            new JsonLine().Str("kind", "overview-rotate").Str("context", context);

        // Steam 14431362. Resolve afresh on each edge.
        string Request(int direction, string context, JsonLine row)
        {
            bool foreground = Win32.ForegroundGame(Win32.GetForegroundWindow());
            row.Bool("foreground", foreground).Num("timeScale", Time.timeScale);
            if (!foreground) return "background";
            if (!(Time.timeScale > 0)) return "time-scale";
            var manager = Type.GetType("BulwarkStudios.Inputs.InputManager, Assembly-CSharp", true);
            var game = manager.Assembly;
            string reason = OverviewTurn.FindInterpreter(manager,
                game.GetType("Mechanicus.Dungeon.Input.InputContextControlCamera"),
                game.GetType("Mechanicus.Dungeon.Input.InputInterpreterUICamera"), out var interpreter, row);
            if (reason != null) return reason;
            reason = OverviewTurn.Resolve(interpreter,
                game.GetType("Mechanicus.Dungeon.Blackbox.Tasks.TaskCameraControl"), direction,
                out var rotate, out var container, row);
            if (reason != null) return reason;

            var owner = container as MonoBehaviour;
            var camera = Observe.Field(container, "mainCamera") as Camera;
            var pivot = Observe.Field(container, "pivot") as Transform;
            if (owner == null || owner.GetType() != game.GetType("BulwarkStudios.Engine3D.CameraContainer"))
                return "camera-owner";
            if (!owner.isActiveAndEnabled) return "camera-owner-disabled";
            if (camera == null) return "camera-missing";
            string path = Probe.PathOf(camera.transform);
            row.Str("camera", path);
            if (!camera.isActiveAndEnabled) return "camera-disabled";
            if (camera.targetTexture != null) return "camera-texture";
            if (pivot == null || pivot.parent != owner.transform || !camera.transform.IsChildOf(pivot)) return "camera-pivot";
            if (path != Surface.Battle) return "camera-path";

            // Resolve already ruled out a busy native camera. A previous
            // camera's pending measurement must never veto this turn.
            if (observedContext != null) Finish("interrupted");

            // TaskCameraControl.OnRotatePositive/Negative rechecks disableRotation
            // and owns the sign, angle, speed and animation via CameraContainer.RotateYBy.
            startYaw = pivot.localEulerAngles.y;
            requestFrame = Time.frameCount;
            requestedDirection = direction;
            rotate();
            tween = Observe.Field(container, "twnRotateByCameraEulerAngle");
            observing = pivot;
            observedContext = context;
            row.Num("yaw", startYaw).Str("rotateByAfter", OverviewTurn.TweenState(tween));
            return null;
        }
    }
}
