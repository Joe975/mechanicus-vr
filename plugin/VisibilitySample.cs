using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.UI;
using static MechanicusVr.Core.Observe;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        // Use the actual completed HUD layout, including detached labels.
        internal void VisibilityHud(out Surface face, out AnchoredHud labels, out bool flipped)
        {
            face = panel;
            labels = hasHud ? anchored : null;
            flipped = flipHud.Value;
        }
    }

    // Created only for one build-gated, end-of-frame observer request.
    internal sealed class VisibilitySample
    {
        readonly StereoView stereo;
        readonly SeatedRig rig;
        readonly Camera[] views;
        readonly string[] names = { "desktop", "left", "right" };
        readonly RenderTexture[] targets;
        readonly Surface panel;
        readonly AnchoredHud labels;
        readonly bool flip;
        readonly List<JsonLine> hud = new List<JsonLine>();
        readonly List<Bounds> tiles = new List<Bounds>();
        readonly List<string> keys = new List<string>();
        readonly int budget;
        int unitQueries;
        Rays physics;
        string physicsError;
        internal Camera Desktop => views[0];

        internal VisibilitySample(StereoView stereo, int budget)
        {
            this.stereo = stereo;
            this.budget = budget;
            var eyes = (Camera[])Field(stereo, "eyes");
            targets = (RenderTexture[])Field(stereo, "targets");
            views = new[] { (Camera)Field(stereo, "source"), eyes[0], eyes[1] };
            rig = (SeatedRig)Field(stereo, "rig");
            if (stereo.SourceName != Surface.Battle || !Desktop || !eyes[0] || !eyes[1] ||
                eyes[0].targetTexture != targets[0] || eyes[1].targetTexture != targets[1] ||
                !targets[0] || !targets[1] || !targets[0].IsCreated() || !targets[1].IsCreated() ||
                Desktop.rect != new Rect(0, 0, 1, 1))
                throw new InvalidOperationException("Expected full-screen battle camera and two eye targets");
            stereo.SurfaceView.VisibilityHud(out panel, out labels, out flip);
            if (labels != null)
                foreach (var q in labels.Quads)
                    hud.Add(OnEyes(new JsonLine().Int("label", q.Id)
                        .Obj("desktop", RectUV(q.X, q.Y, q.Right, q.Bottom)), q.Face, 0, 0, 1, 1));
            try { physics = new Rays(); }
            catch (Exception e) { physicsError = e.Message; }
        }

        static JsonLine Vec(Vector3 p) => new JsonLine().Num("x", p.x).Num("y", p.y).Num("z", p.z);
        static JsonLine Box(float l, float t, float r, float b) =>
            new JsonLine().Num("l", l).Num("t", t).Num("r", r).Num("b", b);
        static JsonLine RectUV(float l, float t, float r, float b) =>
            Box(l / Screen.width, t / Screen.height, r / Screen.width, b / Screen.height);

        internal void Hud(Graphic g, Canvas root, float l, float t, float r, float b, bool text)
        {
            if (labels?.Owner(g.transform) != null) return; // already included as a whole label
            var entry = new JsonLine().Str("name", g.name).Bool("text", text)
                .Obj("desktop", RectUV(l, t, r, b));
            if (labels != null && root.renderMode != RenderMode.ScreenSpaceOverlay &&
                VrSurface.HudCamera(root.worldCamera))
                OnEyes(entry, panel, l / panel.W, t / panel.H, r / panel.W, b / panel.H);
            hud.Add(entry);
        }

        JsonLine OnEyes(JsonLine row, Surface face, float l, float t, float r, float b)
        {
            for (int i = 1; i <= 2; i++)
            {
                float x0 = float.PositiveInfinity, y0 = x0, x1 = -x0, y1 = -x0;
                int front = 0;
                for (int j = 0; j < 4; j++)
                {
                    float v = j < 2 ? t : b;
                    var p = face.At(j % 2 == 0 ? l : r, flip ? v : 1 - v);
                    var uv = views[i].WorldToViewportPoint(rig.ToWorld(VrSurface.V(p)));
                    if (uv.z <= 0) continue;
                    front++;
                    x0 = Math.Min(x0, uv.x); x1 = Math.Max(x1, uv.x);
                    y0 = Math.Min(y0, 1 - uv.y); y1 = Math.Max(y1, 1 - uv.y);
                }
                if (front != 0)
                    row.Obj(names[i], front == 4 ? Box(x0, y0, x1, y1) : Box(0, 0, 1, 1));
            }
            return row;
        }

        static bool Inside(Camera cam, Vector3 point)
        {
            var uv = cam.WorldToViewportPoint(point);
            return uv.z > cam.nearClipPlane && uv.z < cam.farClipPlane &&
                uv.x >= 0 && uv.x < 1 && uv.y >= 0 && uv.y < 1;
        }

        PropertyInfo walkable;
        internal void Tile(object node, Bounds bounds)
        {
            if (budget == 0 || !Inside(views[1], bounds.center) || !Inside(views[2], bounds.center) ||
                Field(node, "graphNode") == null) return;
            // Same read-only GridNode getter as BattleFootprint on 14431362.
            walkable ??= node.GetType().GetProperty("Walkable",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (!Equals(walkable.GetValue(node, null), true)) return;
            tiles.Add(bounds);
            keys.Add(Cell(node));
        }

        internal void Unit(MonoBehaviour unit, JsonLine entry)
        {
            var model = Field(unit, "<Model>k__BackingField") as Component;
            var root = model ? model.transform : unit.transform;
            var body = new JsonLine().Obj("root", Vec(unit.transform.position)).Bool("model", model != null);
            int meshes = 0, layers = 0;
            var box = new Bounds();
            foreach (var mesh in root.GetComponentsInChildren<Renderer>(false))
            {
                if (!mesh || !mesh.enabled || !(mesh is MeshRenderer || mesh is SkinnedMeshRenderer)) continue;
                var bounds = mesh.bounds;
                if (bounds.size.sqrMagnitude == 0) continue;
                if (meshes++ == 0) box = bounds;
                else box.Encapsulate(bounds);
                layers |= 1 << mesh.gameObject.layer;
            }
            body.Int("meshes", meshes).Int("layers", layers);
            if (meshes > 0)
            {
                body.Obj("min", Vec(box.min)).Obj("max", Vec(box.max));
                if (unitQueries < 24 && (Inside(views[1], box.center) || Inside(views[2], box.center)))
                {
                    unitQueries++;
                    var probes = new List<JsonLine>();
                    for (int i = -1; i <= 1; i++)
                        probes.Add(Probe(box.center + Vector3.up * (.25f * i * box.size.y), unit.transform, root));
                    body.Objs("probes", probes);
                }
            }
            entry.Obj("body", body);
        }

        // First non-trigger hit is a hint only. A collider may be invisible,
        // unrelated to the drawn mesh, stale, or absent. Never sync transforms.
        JsonLine Probe(Vector3 p, Transform unit = null, Transform model = null)
        {
            var result = new JsonLine().Obj("point", Vec(p));
            if (physics != null)
            {
                try
                {
                    for (int i = 0; i < 3; i++)
                        if (Inside(views[i], p))
                            result.Obj(names[i], physics.Cast(views[i].transform.position, p, unit, model));
                }
                catch (Exception e) { physicsError = e.Message; physics = null; }
            }
            return result;
        }

        sealed class Rays
        {
            readonly MethodInfo cast;
            readonly PropertyInfo collider, distance;
            readonly object[] args = new object[5];

            internal Rays()
            {
                var hit = Type.GetType("UnityEngine.RaycastHit, UnityEngine.PhysicsModule", true);
                var trigger = hit.Assembly.GetType("UnityEngine.QueryTriggerInteraction", true);
                cast = hit.Assembly.GetType("UnityEngine.Physics", true).GetMethod("Raycast",
                    new[] { typeof(Ray), hit.MakeByRefType(), typeof(float), typeof(int), trigger });
                if (cast == null) throw new MissingMethodException("Physics.Raycast");
                collider = hit.GetProperty("collider");
                distance = hit.GetProperty("distance");
                args[3] = -1;
                args[4] = Enum.Parse(trigger, "Ignore");
            }

            internal JsonLine Cast(Vector3 origin, Vector3 p, Transform unit, Transform model)
            {
                var d = p - origin;
                args[0] = new Ray(origin, d.normalized);
                args[1] = null;
                args[2] = d.magnitude + .25f;
                var row = new JsonLine().Num("target", d.magnitude);
                if (!(bool)cast.Invoke(null, args)) return row;
                var c = (Component)collider.GetValue(args[1], null);
                return row.Int("id", c.GetInstanceID()).Int("layer", c.gameObject.layer)
                    .Num("hit", (float)distance.GetValue(args[1], null))
                    .Bool("own", unit && (c.transform.IsChildOf(unit) || c.transform.IsChildOf(model)));
            }
        }

        internal void Finish(JsonLine row)
        {
            var samples = new List<JsonLine>();
            int count = Math.Min(budget, tiles.Count);
            for (int i = 0; i < count; i++)
            {
                int j = VisibilityPlan.Index(i, count, tiles.Count);
                samples.Add(Probe(tiles[j].center).Str("cell", keys[j]).Obj("size", Vec(tiles[j].size)));
            }
            var data = new JsonLine().Int("rendered", stereo.Rendered).Int("candidates", tiles.Count)
                .Int("ground", LayerMask.NameToLayer("Ground")).Str("physicsError", physicsError)
                .Bool("hasHud", labels != null).Objs("hud", hud).Objs("tiles", samples);
            for (int i = 0; i < 3; i++)
            {
                var cam = views[i];
                var clip = cam.projectionMatrix * cam.worldToCameraMatrix;
                var view = new JsonLine().Int("mask", cam.cullingMask).Num("near", cam.nearClipPlane)
                    .Num("far", cam.farClipPlane)
                    .Int("width", i == 0 ? Screen.width : targets[i-1].width)
                    .Int("height", i == 0 ? Screen.height : targets[i-1].height);
                for (int j = 0; j < 4; j++)
                    VisibilityPlan.Column(view, j, clip[0,j], clip[1,j], clip[3,j]);
                data.Obj(names[i], view);
            }
            row.Obj("visibility", data);
        }

        // Optional synchronous readback of completed frames. No camera renders,
        // driver commands, material edits or caller-supplied paths.
        internal void Capture(JsonLine row, string dir)
        {
            string name = "vis-" + Guid.NewGuid().ToString("N");
            for (int i = 0; i < 3; i++)
            {
                var target = i == 0 ? null : targets[i - 1];
                int w = target ? target.width : Screen.width, h = target ? target.height : Screen.height;
                string path = Path.Combine(dir, name + (i == 0 ? "" : "-" + names[i]) + ".png");
                var old = RenderTexture.active;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false, false);
                try
                {
                    RenderTexture.active = target;
                    tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                    RenderTexture.active = old;
                    byte[] bytes = tex.EncodeToPNG();
                    using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                        output.Write(bytes, 0, bytes.Length);
                }
                finally { RenderTexture.active = old; UnityEngine.Object.Destroy(tex); }
            }
            row.Str("capture", name);
        }
    }
}
