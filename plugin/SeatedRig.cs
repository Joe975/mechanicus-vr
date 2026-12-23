using System;
using BepInEx.Configuration;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;

namespace MechanicusVr
{
    // One shared placement for both eyes, controllers and the inverse laser mapping.
    // Call once before either eye. Reset when changing play spaces on the same camera.
    internal sealed class SeatedRig
    {
        readonly Plugin plugin;
        readonly BattleFootprint footprint;
        readonly SeatedTable table = new SeatedTable();
        readonly ConfigEntry<float> press, release;
        bool scaleChanged;

        public SeatedRig(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            footprint = new BattleFootprint(plugin, config);
            var s = table.Settings;
            // Share the existing action thresholds with XrRuntime.
            config.TryGetEntry("Controls", "PressThreshold", out press);
            config.TryGetEntry("Controls", "ReleaseThreshold", out release);
            if (config.TryGetEntry("Stereo", "UnitsPerMetre", out ConfigEntry<float> fixedScale))
                fixedScale.SettingChanged += (sender, args) => scaleChanged = true;
            if (config.TryGetEntry("Stereo", "ViewMetres", out ConfigEntry<float> distance))
                distance.SettingChanged += (sender, args) => scaleChanged = true;

            void Bind(string name, float initial, float low, float high, string description, Action<float> set)
            {
                var entry = config.Bind("Seated", name, initial,
                    new ConfigDescription(description, new AcceptableValueRange<float>(low, high)));
                void Apply() => set(float.IsNaN(entry.Value) ? initial : entry.Value);
                Apply();
                entry.SettingChanged += (sender, args) => Apply();
            }

            Bind(nameof(s.ForwardMetres), s.ForwardMetres, .1f, 3f,
                "Horizontal distance from the calibrated head to the centre of the table.", v => s.ForwardMetres = v);
            Bind(nameof(s.HeightMetres), s.HeightMetres, .05f, 2f,
                "Vertical drop from the calibrated head to the table centre before incline.", v => s.HeightMetres = v);
            Bind(nameof(s.InclineDegrees), s.InclineDegrees, 0, 55,
                "Tilt the board towards the player around its centre to clear the tomb walls. Zero for level.", v => s.InclineDegrees = v);
            Bind(nameof(s.MinHeightMetres), s.MinHeightMetres, .05f, .4f,
                "Minimum tracked eye midpoint height above the game floor in metres.", v => s.MinHeightMetres = v);
            Bind(nameof(s.MaxHeightMetres), s.MaxHeightMetres, .5f, 3f,
                "Maximum calibrated seat height above the game floor in metres. Physical leaning remains tracked.", v => s.MaxHeightMetres = v);
            Bind(nameof(s.FallbackMetres), s.FallbackMetres, .1f, 10f,
                "Distance along the source camera ray at placement if it has no Pivot ancestor.", v => s.FallbackMetres = v);
            Bind(nameof(s.MinSpanMetres), s.MinSpanMetres, .01f, 1f,
                "Minimum hand separation projected onto the game floor for twist and scale.", v => s.MinSpanMetres = v);
            Bind(nameof(s.MinScale), s.MinScale, .05f, 1f,
                "Minimum units per metre as a fraction of the initial scale.", v => s.MinScale = v);
            Bind(nameof(s.MaxScale), s.MaxScale, 1f, 20f,
                "Maximum units per metre as a multiple of the initial scale.", v => s.MaxScale = v);
            Bind(nameof(s.TravelMetresPerSecond), s.TravelMetresPerSecond, 0, 5f,
                "Left stick travel speed along the floor, relative to head direction.", v => s.TravelMetresPerSecond = v);
            Bind(nameof(s.LiftMetresPerSecond), s.LiftMetresPerSecond, 0, 3f,
                "Right stick vertical speed. Push up to raise the view.", v => s.LiftMetresPerSecond = v);
            Bind(nameof(s.MaxStepSeconds), s.MaxStepSeconds, .001f, .5f,
                "Limit stick movement after a long frame.", v => s.MaxStepSeconds = v);
            Bind(nameof(s.DeadZone), s.DeadZone, 0, .95f,
                "Radial stick dead zone. Return here to enable travel after losing control.", v => s.DeadZone = v);
            Bind(nameof(s.SnapPress), s.SnapPress, .5f, 1f,
                "Right stick deflection after dead zone to turn once.", v => s.SnapPress = v);
            Bind(nameof(s.SnapRelease), s.SnapRelease, .01f, .49f,
                "Return below this deflection to allow another snap.", v => s.SnapRelease = v);
            Bind(nameof(s.SnapDegrees), s.SnapDegrees, 0, 180f,
                "Degrees per right stick snap.", v => s.SnapDegrees = v);
            Bind(nameof(s.TurnDegreesPerSecond), s.TurnDegreesPerSecond, 0, 360f,
                "Right stick speed for smooth turning.", v => s.TurnDegreesPerSecond = v);
            var smooth = config.Bind("Seated", nameof(s.SmoothTurn), s.SmoothTurn, "Turn continuously instead of snapping.");
            s.SmoothTurn = smooth.Value;
            smooth.SettingChanged += (sender, args) => s.SmoothTurn = smooth.Value;
        }

        public void Reset()
        {
            scaleChanged = false;
            footprint.Reset();
            table.Reset();
        }

        public void Suspend() => table.Suspend();

        public void Update(Camera source, float unitsPerMetre, Vector3 head, Quaternion rotation,
            HandSample[] hands, bool controlsActive, bool recenter, float dt)
        {
            if (source == null) { Suspend(); return; }
            int id = source.GetInstanceID();
            var cam = source.transform;
            Transform pivot = null;
            int battle = plugin.BattleId;
            bool placing = table.NeedsPlacement(id, recenter, battle);
            if (placing)
            {
                pivot = cam.parent;
                while (pivot != null && pivot.name != "Pivot") pivot = pivot.parent;
            }
            table.Settings.Grip = new Thresholds(press?.Value ?? Thresholds.DefaultPress,
                release?.Value ?? Thresholds.DefaultRelease);
            if (table.Update(id, V(cam.position), Q(cam.rotation), pivot != null ? V(pivot.position) : (Vec3?)null,
                unitsPerMetre, V(head), Q(rotation), hands, controlsActive, recenter, dt, scaleChanged, footprint.Read(placing), battle))
            {
                Placement++;
                plugin.Records.Write(new JsonLine().Str("kind","table-placement").Int("cameraId",id)
                    .Int("battleId",battle).Bool("recenter",recenter).Str("context",plugin.LiveContext)
                    .Str("focus",table.BoardFocus.ToString()).Num("unitsPerMetre",UnitsPerMetre));
                plugin.Log.LogInfo("Seated placement " + Probe.PathOf(cam) +
                    " focus=" + (pivot != null ? pivot.position.ToString() : "camera ray") +
                    " LOCAL head=" + head + " world head=" + ToWorld(head) + " units/m=" + UnitsPerMetre +
                    " game eye=" + cam.position + " game angles=" + cam.eulerAngles +
                    " tracked angles=" + ToWorldRotation(rotation).eulerAngles);
            }
            footprint.Report(table, V(head));
            scaleChanged = false;
        }

        public float UnitsPerMetre => table.UnitsPerMetre;
        internal JsonLine ObserveTravel() => Observe.Travel(table, footprint.Current);
        public int Placement { get; private set; }
        public PanelPose WorldFrame => new PanelPose(table.ToLocal(Vec3.Zero),
            table.ToWorldRotation(Quat.Identity).Inverse,1f / UnitsPerMetre);
        public Vector3 ToWorld(Vector3 local) => Unity(table.ToWorld(V(local)));
        public Vector3 ToLocal(Vector3 world) => Unity(table.ToLocal(V(world)));
        public Quaternion ToWorldRotation(Quaternion local)
        {
            var q = table.ToWorldRotation(Q(local));
            return new Quaternion(q.X, q.Y, q.Z, q.W);
        }

        static Vec3 V(Vector3 p) => new Vec3(p.x, p.y, p.z);
        static Quat Q(Quaternion q) => new Quat(q.x, q.y, q.z, q.w);
        static Vector3 Unity(Vec3 p) => new Vector3(p.X, p.Y, p.Z);
    }
}
