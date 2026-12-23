using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;

namespace MechanicusVr
{
    // Two eye cameras cloned from the game's world camera, rendered with Camera.Render into one
    // sRGB RenderTexture per eye at the headset's resolution. Each clone is a full copy of the
    // camera's GameObject, so it keeps the game's image effects (PPv2, HBAO, Amplify Bloom, SSR,
    // fog) with its own state: no history is shared between the eyes or with the flat view.
    // Listeners are stripped so audio stays on the game camera. AA on the clones is a setting:
    // the game's TAA jitters a symmetric projection built from fieldOfView, which is wrong for
    // the headset's off-axis eyes, so the eyes use SMAA by default (STATUS.md workaround W1).
    internal class StereoView
    {
        const string ClonePrefix = "MechVR eye ";
        static readonly string[] StripTypes = { "AudioListener", "StudioListener" };

        readonly Plugin plugin;
        readonly ConfigEntry<bool> enabled, panelReference, deferPanelEyes;
        readonly ConfigEntry<string> sourcePath, antialiasing;
        readonly ConfigEntry<string> effects;
        readonly ConfigEntry<float> testPitch;
        string currentEffects;
        readonly ConfigEntry<float> unitsPerMetre, viewMetres;
        readonly ConfigEntry<string> headPath;
        readonly ConfigEntry<float> headDegrees, headMetres, headPeriod;
        public readonly ConfigEntry<bool> RenderWhenIdle;

        Camera source;
        internal Camera BattleCamera => source;
        public readonly VrSurface SurfaceView;
        readonly SeatedRig rig;
        readonly DecalPass decals;
        readonly HdrGradePass grading;
        readonly Camera[] eyes = new Camera[2];
        readonly Vec3[] pos = new Vec3[2];
        readonly Quat[] rot = new Quat[2];
        readonly RenderTexture[] targets = new RenderTexture[2];
        readonly EyeBlit submission;
        string snapshotBase;
        readonly ConfigEntry<bool> beforeUi;
        BeforeUiCapture desktopSample;
        RawPanelShot pendingPanel;
        DeferredPanelEyes deferredPanel;
        HeadPathClock pathClock;
        public string SourceName { get; private set; }
        public float LastUnitsPerMetre { get; private set; }
        public int Rendered { get; private set; }

        public StereoView(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            if (Observe.Allowed(plugin.Build, plugin.RunDir))
            {
                beforeUi = config.Bind("Test","BeforeUi",false,
                    "Alongside battle snapshots capture the native desktop before its first UI camera.");
                panelReference = config.Bind("Test", "PanelReference", false,
                    "Test runs only. For panel eyes requests save raw RGB24 eyes and an independent same-frame desktop instead of PNG.");
                deferPanelEyes = config.Bind("Test", "DeferPanelEyes", false,
                    "With Test.PanelReference only. Read the drawn movie eyes at the next render after submission.");
            }
            submission = new EyeBlit(plugin, targets);
            decals = new DecalPass(plugin, config);
            grading = new HdrGradePass(plugin, config, decals, eyes);
            enabled = config.Bind("Stereo", "Enabled", true,
                "Render the game into the headset when the OpenXR session runs. Off: the session sends no image.");
            sourcePath = config.Bind("Stereo", "SourceCamera", "",
                "Optional restriction on the verified battle camera path. Other cameras always use a panel.");
            antialiasing = config.Bind("Stereo", "EyeAntialiasing", "SMAA",
                "PPv2 anti-aliasing on the eye cameras: SMAA, FXAA or None. The game's TAA is not used per eye (its jitter assumes a symmetric frustum).");
            unitsPerMetre = config.Bind("Stereo", "UnitsPerMetre", 0f,
                "Game units per real metre (scales eye separation and head motion). 0: automatic from ViewMetres.");
            viewMetres = config.Bind("Stereo", "ViewMetres", 1.4f,
                "With UnitsPerMetre 0: scale the world so the camera rig's pivot (the point the game camera orbits) appears this far away.");
            rig = new SeatedRig(plugin, config);
            SurfaceView = new VrSurface(plugin, config, rig);
            effects = config.Bind("Stereo", "EyeEffects", "CameraOnly",
                "CameraOnly for a clean scene, NoLayer for game effects except PPv2, Game for the full effect chain.");
            testPitch = config.Bind("Test", "TablePitchDegrees", 25f, "Scripted head downward gaze in a battle. Does not affect a tracked headset.");
            headPath = config.Bind("Test", "HeadPath", "None",
                "Scripted head for checks with nobody in the headset: None, Hold, Yaw or Sway. Replaces the tracked head pose (eye offsets and FOV stay the runtime's).");
            headDegrees = config.Bind("Test", "HeadYawDegrees", 15f, "Yaw path amplitude (degrees).");
            headMetres = config.Bind("Test", "HeadSwayMetres", 0.1f, "Sway path amplitude (metres).");
            headPeriod = config.Bind("Test", "HeadPeriodSeconds", 2f, "Yaw and sway cycle length (seconds).");
            RenderWhenIdle = config.Bind("Test", "RenderWhenIdle", false,
                "Render the eyes (for the mod's snapshots) even when the runtime says not to render, e.g. an unworn headset. Nothing is submitted then.");
        }

        public bool Enabled => enabled.Value;
        public bool Scripted => Path != HeadPath.None;

        HeadPath Path
        {
            get
            {
                HeadPath p;
                return ScriptedHead.TryParse(headPath.Value, out p) ? p : HeadPath.None;
            }
        }

        public void SetHeadPath(string value) => headPath.Value = value;
        public void RequestSnapshot(string basePath)
        {
            snapshotBase = basePath;
            desktopSample?.Dispose();
            desktopSample = beforeUi?.Value == true && source && SourceName == Surface.Battle
                ? new BeforeUiCapture(source,basePath) : null;
        }

        internal void CancelSnapshots()
        {
            desktopSample?.Dispose();
            desktopSample = null;
            var shot = pendingPanel;
            var path = snapshotBase;
            deferredPanel?.Cancel();
            deferredPanel = null;
            pendingPanel = null;
            snapshotBase = null;
            const string reason = "session stopped before snapshot completed";
            if (shot != null) plugin.Records.Write(shot.Result(reason));
            if (path != null)
                plugin.Records.Write(new JsonLine().Str("kind", "driver")
                    .Str("command", "eyes " + System.IO.Path.GetFileName(path))
                    .Bool("ok", false).Str("detail", reason));
        }

        public void Project(JsonLine row, Vector3 world)
        {
            if (!SurfaceView.Table) return;
            for (int i=0; i<2; i++)
            {
                if (eyes[i] == null) continue;
                var p = eyes[i].WorldToViewportPoint(world);
                Observe.Eye(row,i==0 ? "left" : "right",p.x,p.y,p.z);
            }
        }

        internal void ObserveTravel(JsonLine row)
        {
            if (SurfaceView.Table) row.Obj("travel", rig.ObserveTravel());
        }

        internal void ProjectCell(JsonLine row, Vector3 world)
        {
            if (!SurfaceView.Table) return;
            var p = rig.ToLocal(world);
            row.Obj("local",Observe.Local(new Vec3(p.x,p.y,p.z)));
            Project(row,world);
        }

        // Render both eyes for `views` (OpenXR LOCAL space). `layer` gets the poses actually
        // rendered (the scripted head's when one is set), for the projection layer. False with a
        // reason when there is nothing to render.
        public bool Render(XrView[] views, XrView[] layer, int width, int height, float dt, int submitted,
            bool refresh, out string reason)
        {
            // EndOfFrame has drained the previous callback. No target lookup,
            // resize, clear, capture or draw for this frame may precede the read.
            if (deferredPanel != null)
            {
                var saved = deferredPanel;
                deferredPanel = null;
                pendingPanel.Eyes(targets, saved, submitted);
            }
            else if (pendingPanel != null && pendingPanel.Complete)
            {
                plugin.Records.Write(pendingPanel.Result());
                pendingPanel = null;
            }
            reason = null;
            bool table = FindSource();
            if (table && refresh && !BattleViews.ValidPair(views))
            {
                reason = "invalid initial battle views";
                return false;
            }
            if (table && !EnsureClones(out reason)) return false;
            EnsureTargets(width, height);

            var path = Path;
            float clock = pathClock.Step(path,dt);
            bool scripted = path != HeadPath.None;
            Vec3 sp = default;
            Quat sr = default;
            if (scripted)
            {
                ScriptedHead.Pose(path, clock, headDegrees.Value, headMetres.Value, headPeriod.Value, out sp, out sr);
                if (table) sr = sr * Quat.AxisAngle(Vec3.Right,testPitch.Value*Mathf.Deg2Rad);
            }
            ViewPoses.Apply(views, pos, rot, scripted, sp, sr);

            EyeRig.Head(pos[0], pos[1], rot[0], out var middle, out var face);
            if (snapshotBase != null && scripted && plugin.RunDir != null)
            {
                var forward = face * Vec3.Forward;
                plugin.Records.Write(new JsonLine().Str("kind","snapshot-pose")
                    .Str("snapshot",System.IO.Path.GetFileName(snapshotBase))
                    .Str("path",path.ToString()).Num("seconds",clock)
                    .Num("x",middle.X).Num("y",middle.Y).Num("z",middle.Z)
                    .Num("forwardX",forward.X).Num("forwardY",forward.Y).Num("forwardZ",forward.Z));
            }
            SurfaceView.Place(table ? source : null, middle, face, dt,
                table ? EyeRig.UnitsPerMetre(unitsPerMetre.Value, PivotDistance(source.transform), viewMetres.Value) : 1f);
            LastUnitsPerMetre = table ? rig.UnitsPerMetre : 0;
            plugin.Xr.Trace.Mark(Phase.Placed);
            plugin.Growth?.Mark(table ? GrowthPhase.HudPrep : GrowthPhase.PanelCapture);
            SurfaceView.Capture();
            RawPanelShot reference = null;
            DeferredPanelEyes savedPair = null;
            if (snapshotBase != null && !table && panelReference?.Value == true)
            {
                if (pendingPanel == null)
                {
                    reference = SurfaceView.CapturePanelReference(snapshotBase, views, pos, rot);
                    if (deferPanelEyes.Value) savedPair = reference.Remember(targets, submitted);
                }
                else
                {
                    plugin.Records.Write(new JsonLine().Str("kind", "driver")
                        .Str("command", "eyes " + System.IO.Path.GetFileName(snapshotBase))
                        .Bool("ok", false).Str("detail", "previous panel write still pending"));
                    snapshotBase = null;
                }
            }
            plugin.Growth?.Mark(GrowthPhase.StereoDraw);
            plugin.Xr.Trace.Mark(Phase.Captured);
            if (table)
            {
                // Leave placement, controls and billboards on the first head.
                // Both camera paths and the submitted layer use the same pair.
                if (refresh)
                {
                    if (plugin.Xr.RefreshBattleViews(views))
                        ViewPoses.Apply(views, pos, rot, scripted, sp, sr);
                    plugin.Xr.Trace.Mark(Phase.EyeSetup);
                }
                for (int e = 0; e < 2; e++)
                {
                    var fov = new EyeFov(views[e].Fov.AngleLeft, views[e].Fov.AngleRight, views[e].Fov.AngleUp, views[e].Fov.AngleDown);
                    var cam = eyes[e];
                    cam.transform.position = rig.ToWorld(VrSurface.V(pos[e]));
                    cam.transform.rotation = rig.ToWorldRotation(VrSurface.Q(rot[e]));
                    float near = Math.Max(.001f, source.nearClipPlane);
                    float far = Math.Max(near*2, source.farClipPlane);
                    cam.nearClipPlane = near;
                    cam.farClipPlane = far;
                    cam.targetTexture = targets[e];
                    cam.aspect = (float)width / height;
                    cam.projectionMatrix = ToUnity(StereoMath.Projection(fov, near, far));
                    if (currentEffects == "Game") ApplyAntialiasing(cam.gameObject);
                }
                SurfaceView.UpdateTurnMarker(pos,rot[0],views);
            }
            bool holding = table && SurfaceView.Held.Count > 0;
            try
            {
                if (holding) SurfaceView.Held.Show(true);
                bool graded = grading.TryRender(table ? source : null, currentEffects, snapshotBase);
                for (int e = 0; e < 2; e++)
                {
                    var fov = new EyeFov(views[e].Fov.AngleLeft, views[e].Fov.AngleRight, views[e].Fov.AngleUp, views[e].Fov.AngleDown);
                    if (table && !graded) decals.Render(eyes[e], source, snapshotBase != null);
                    var projection = ToUnity(StereoMath.Projection(fov,.01f,100f));
                    var view = ToUnity(StereoMath.WorldToCamera(pos[e],rot[e]));
                    SurfaceView.Draw(targets[e], projection, view, pos[e]);
                    if (snapshotBase != null)
                        SurfaceView.TraceOverlay(System.IO.Path.GetFileName(snapshotBase),e,projection,view);
                    layer[e] = ViewPoses.Layer(views[e], pos[e], rot[e]);
                }
            }
            finally { if (holding) SurfaceView.Held.Show(false); }
            plugin.Xr.Trace.Mark(Phase.Drawn);
            Rendered++;
            if (reference != null)
            {
                snapshotBase = null;
                if (savedPair != null)
                {
                    reference.Drawn(submitted);
                    deferredPanel = savedPair;
                }
                else reference.Eyes(targets);
                pendingPanel = reference;
            }
            else if (snapshotBase != null) WriteSnapshot();
            return true;
        }

        bool WantsTable => PanelBeforeLocate.WantsTable(SurfaceView.Overview, plugin.LiveContext,
            source != null && SourceName == Surface.Battle, sourcePath.Value);

        internal bool PanelExpected => deferredPanel == null && SourceName == "panel" &&
            !SurfaceView.Table && !WantsTable;

        bool FindSource()
        {
            bool wantTable = WantsTable;
            if (source == null || !source.isActiveAndEnabled || source.targetTexture != null)
            {
                if (eyes[0] != null || eyes[1] != null) DestroyClones();
                source = null;
                // SeatedTable preserves placement for this battle even if
                // the game supplies a new camera after a cutaway.
                if (wantTable)
                    foreach (var cam in Camera.allCameras)
                        if (cam.targetTexture == null && Probe.PathOf(cam.transform) == Surface.Battle)
                        { source = cam; break; }
            }
            bool table = wantTable && source != null;
            string name = table ? Surface.Battle : "panel";
            if (name != SourceName)
            {
                SourceName = name;
                plugin.Records.Write(new JsonLine().Str("kind", "stereo").Str("event", "source")
                    .Str("camera", name).Str("context", plugin.LiveContext));
            }
            return table;
        }

        bool EnsureClones(out string reason)
        {
            reason = null;
            var choice = effects.Value == "Game" || effects.Value == "NoLayer" ? effects.Value : "CameraOnly";
            if (eyes[0] != null && eyes[1] != null && choice == currentEffects) return true;
            DestroyClones();
            currentEffects = choice;
            var holder = new GameObject("MechVR eye holder");
            holder.SetActive(false);
            try
            {
                var stripped = new List<string>();
                for (int e = 0; e < 2; e++)
                {
                    GameObject go;
                    if (choice == "CameraOnly")
                    {
                        go = new GameObject();
                        go.transform.SetParent(holder.transform,false);
                        var copy = go.AddComponent<Camera>();
                        copy.CopyFrom(source);
                        copy.ResetWorldToCameraMatrix();
                        copy.ResetCullingMatrix();
                    }
                    else go = (GameObject)UnityEngine.Object.Instantiate(source.gameObject, holder.transform);
                    go.name = ClonePrefix + (e == 0 ? "left" : "right");
                    foreach (Transform child in go.transform) UnityEngine.Object.DestroyImmediate(child.gameObject);
                    foreach (var c in go.GetComponents<Component>())
                    {
                        if (c == null) continue;
                        if (Array.IndexOf(StripTypes, c.GetType().Name) >= 0 ||
                            choice == "NoLayer" && (c.GetType().Name == "PostProcessLayer" || c.GetType().Name.EndsWith("PostProcessLayer")))
                        {
                            if (e == 0) stripped.Add(c.GetType().Name);
                            UnityEngine.Object.DestroyImmediate(c);
                        }
                    }
                    var cam = go.GetComponent<Camera>();
                    cam.enabled = false;   // rendered only by Camera.Render
                    ApplyAntialiasing(go);
                    go.transform.SetParent(null, false);
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    eyes[e] = cam;
                }
                plugin.Records.Write(new JsonLine().Str("kind", "stereo").Str("event", "eye-cameras").Str("source", SourceName)
                    .Strs("stripped", stripped).Str("effects",choice).Str("antialiasing", antialiasing.Value));
                return true;
            }
            catch (Exception ex)
            {
                DestroyClones();
                reason = "eye camera clone failed: " + ex.Message;
                return false;
            }
            finally { UnityEngine.Object.Destroy(holder); }
        }

        // The PostProcessLayer's antialiasingMode, every frame: the game's settings components may
        // set it back to TAA.
        FieldInfo aaField;
        void ApplyAntialiasing(GameObject go)
        {
            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null || c.GetType().Name != "PostProcessLayer") continue;
                if (aaField == null) aaField = c.GetType().GetField("antialiasingMode", BindingFlags.Public | BindingFlags.Instance);
                if (aaField == null) return;
                string mode;
                switch ((antialiasing.Value ?? "").Trim().ToUpperInvariant())
                {
                    case "FXAA": mode = "FastApproximateAntialiasing"; break;
                    case "NONE": mode = "None"; break;
                    default: mode = "SubpixelMorphologicalAntialiasing"; break;
                }
                var value = Enum.Parse(aaField.FieldType, mode);
                if (!value.Equals(aaField.GetValue(c))) aaField.SetValue(c, value);
            }
        }

        // The camera rig's pivot (CameraContainer/Pivot in battle), or 0 when there is none.
        static float PivotDistance(Transform cam)
        {
            for (var t = cam.parent; t != null; t = t.parent)
                if (t.name == "Pivot") return Vector3.Distance(cam.position, t.position);
            return 0f;
        }

        public bool PrepareSubmission(string method, int width, int height, FrameGate gate, EyeTextures textures) =>
            submission.Prepare(method, width, height, gate, textures);

        void EnsureTargets(int width, int height)
        {
            for (int e = 0; e < 2; e++)
            {
                if (targets[e] != null && targets[e].IsCreated() && targets[e].width == width && targets[e].height == height) continue;
                if (targets[e] != null) { targets[e].Release(); UnityEngine.Object.Destroy(targets[e]); }
                var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                rt.name = "MechVR eye " + e;
                rt.hideFlags = HideFlags.DontUnloadUnusedAsset;
                rt.Create();
                targets[e] = rt;
            }
        }

        void WriteSnapshot()
        {
            string basePath = snapshotBase;
            snapshotBase = null;
            if (desktopSample != null)
            {
                plugin.Records.Write(desktopSample.Finish(basePath,SurfaceView.Table ? source : null));
                desktopSample = null;
            }
            var previous = RenderTexture.active;
            try
            {
                for (int e = 0; e < 2; e++)
                {
                    var rt = targets[e];
                    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false, false);
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    tex.Apply();
                    string file = basePath + (e == 0 ? "-left.png" : "-right.png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    UnityEngine.Object.Destroy(tex);
                }
                var record = new JsonLine().Str("kind", "driver").Str("command", "eyes " + System.IO.Path.GetFileName(basePath))
                    .Bool("ok", true).Str("detail", basePath + "-left.png, -right.png; source " + SourceName + ", head " + headPath.Value +
                    ", units per metre " + LastUnitsPerMetre.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                plugin.Records.Write(record);
            }
            finally { RenderTexture.active = previous; }
        }

        static Matrix4x4 ToUnity(Mat4 m) => new Matrix4x4
        {
            m00 = m.m00, m01 = m.m01, m02 = m.m02, m03 = m.m03,
            m10 = m.m10, m11 = m.m11, m12 = m.m12, m13 = m.m13,
            m20 = m.m20, m21 = m.m21, m22 = m.m22, m23 = m.m23,
            m30 = m.m30, m31 = m.m31, m32 = m.m32, m33 = m.m33,
        };

        void DestroyClones()
        {
            for (int e = 0; e < 2; e++)
            {
                if (eyes[e] != null) UnityEngine.Object.Destroy(eyes[e].gameObject);
                eyes[e] = null;
            }
        }

        public void Dispose()
        {
            CancelSnapshots();
            submission.Dispose();
            grading.Dispose();
            SurfaceView.Dispose();
            rig.Reset();
            DestroyClones();
            for (int e = 0; e < 2; e++)
            {
                if (targets[e] != null) { targets[e].Release(); UnityEngine.Object.Destroy(targets[e]); }
                targets[e] = null;
            }
            source = null;
        }
    }
}
