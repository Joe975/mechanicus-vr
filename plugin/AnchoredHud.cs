using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MechanicusVr
{
    // Read the pinned game's anchors after UIHudContainer.LateUpdate. Do not move
    // its RectTransforms or change the game's hierarchy, layout or raycast targets.
    internal sealed class AnchoredHud
    {
        readonly Plugin plugin;
        readonly SeatedRig rig;
        readonly ConfigEntry<bool> enabled;
        readonly ConfigEntry<bool> matchLayers;
        readonly ConfigEntry<string> auxiliaryMode;
        AuxiliaryHudStudy study;
        readonly CanvasDiscovery discovery;
        AnchorCameraSet stack;
        Camera[] matched;
        bool selectedLayers;
        readonly ConfigEntry<float> scale, lift, moveLift, warningContrast;
        readonly List<HudWarning> warnings = new List<HudWarning>();
        bool hasOpportunity;
        int warningCount;
        readonly ConfigEntry<int> limit, padding;
        readonly List<RenderTexture> layers = new List<RenderTexture>();
        readonly List<Transform> roots = new List<Transform>();
        readonly List<Vector3> positions = new List<Vector3>();
        readonly List<RendererState> renderers = new List<RendererState>();
        readonly Dictionary<CanvasRenderer,int> groups = new Dictionary<CanvasRenderer,int>();
        readonly List<CanvasRenderer> children = new List<CanvasRenderer>();
        readonly Vector3[] corners = new Vector3[4];
        readonly List<HudQuad> quads = new List<HudQuad>();
        GameObject container;
        Type hudType;
        int batches, signature, traceEyes, lifted;
        float metresPerPixel;
        string state;

        public AnchoredHud(Plugin plugin, ConfigFile config, SeatedRig rig)
        {
            this.plugin = plugin;
            this.rig = rig;
            discovery = new CanvasDiscovery(plugin,config);
            enabled = config.Bind("Panel","AnchorHud",false,
                "Experimental. Anchor the battle UIHud labels and move confirmation to the table.");
            matchLayers = config.Bind("Panel","MatchLabelLayers",false,
                "For label-only passes, skip UI cameras whose masks exclude every label.");
            auxiliaryMode = config.Bind("Panel","AuxiliaryHud","Off",
                "Experimental main HUD only. Off keeps all cameras. Audit logs eligibility. SkipEmpty omits both verified empty auxiliary cameras.");
            scale = config.Bind("Panel","AnchorScale",1f,new ConfigDescription("Label size relative to the HUD.",
                new AcceptableValueRange<float>(.1f,4f)));
            lift = config.Bind("Panel","AnchorLift",0f,new ConfigDescription("Extra label lift in tracking metres.",
                new AcceptableValueRange<float>(-.5f,.5f)));
            moveLift = config.Bind("Panel","MoveLift",0f,new ConfigDescription(
                "Raise the move confirmation and Opportunity text above the melee banner, in tracking metres.",
                new AcceptableValueRange<float>(0f,.2f)));
            warningContrast = config.Bind("Panel","WarningContrast",0f,new ConfigDescription(
                "Blend the enemy's first warning line again during an Opportunity move preview. Zero keeps the original blend.",
                new AcceptableValueRange<float>(0f,1f)));
            limit = config.Bind("Panel","AnchorPasses",4,new ConfigDescription("Maximum extra UI captures for overlapping labels.",
                new AcceptableValueRange<int>(1,12)));
            padding = config.Bind("Panel","AnchorPadding",2,new ConfigDescription("Crop padding in native pixels.",
                new AcceptableValueRange<int>(0,32)));
        }

        public IList<HudQuad> Quads => quads;

        public HudQuad Owner(Transform handler)
        {
            if (handler)
                for (int i = 0; i < roots.Count; i++)
                    if (roots[i] && handler.IsChildOf(roots[i])) return quads[i];
            return null;
        }

        // A destroyed graphic must not prevent restoration of surviving renderers.
        readonly struct RendererState : IHudRenderer
        {
            readonly CanvasRenderer renderer;
            public int Batch { get; }
            public RendererState(CanvasRenderer renderer, int batch) { this.renderer = renderer; Batch = batch; }
            public bool Culled
            {
                get => renderer && renderer.cull;
                set { if (renderer) renderer.cull = value; }
            }
        }

        void Clear()
        {
            roots.Clear();
            positions.Clear();
            quads.Clear();
            warnings.Clear();
            hasOpportunity = false;
            warningCount = 0;
            groups.Clear();
            renderers.Clear();
            children.Clear();
            batches = traceEyes = lifted = 0;
            stack = default;
            selectedLayers = false;
            if (matched != null) Array.Clear(matched,0,matched.Length);
        }

        public void Inactive()
        {
            study?.Stop();
            study = null;
            if (state == null || state == "off") return;
            discovery.Reset();
            Clear();
            Transition("off");
        }

        // False asks the caller to draw the complete ordinary HUD, even if some
        // temporary textures have been filled. Never publish a partial split.
        public bool Capture(Camera source, Vec3 head, Surface panel, RenderTexture hud, Camera[] cameras)
        {
            if (!HudIsolation.Allowed(plugin.Build, enabled.Value, source != null, hud != null))
            {
                Inactive();
                return false;
            }
            Clear();
            try
            {
                study = AuxiliaryHudStudy.Select(plugin,auxiliaryMode.Value,study);
                var timings = plugin.Xr.Trace;
                timings.Mark(Phase.HudStart);
                if (!container) container = GameObject.Find("UI/Canvas/Shaker/HUDContainerBattle");
                if (!container || !container.activeInHierarchy) return Fallback("battle container unavailable");
                if (hudType == null) hudType = Type.GetType("Mechanicus.Dungeon.UI.UIHud, Assembly-CSharp", true);
                var canvas = container.GetComponentInParent<Canvas>()?.rootCanvas;
                if (!canvas || canvas.renderMode != RenderMode.ScreenSpaceCamera || !canvas.worldCamera ||
                    !VrSurface.HudCamera(canvas.worldCamera)) return Fallback("unexpected battle canvas");
                metresPerPixel = panel.Width / panel.W * scale.Value;
                foreach (Component label in container.GetComponentsInChildren(hudType, false))
                    Collect(label, source, canvas.worldCamera, head, panel);
                if (quads.Count == 0) return Fallback("no visible anchors");
                timings.Mark(Phase.Collected);
                timings.Set(Phase.HudPasses, batches + 1);

                int mask = 0;
                if (matched == null || matched.Length != cameras.Length) matched = new Camera[cameras.Length];
                for (int i = 0; i < cameras.Length; i++)
                {
                    var ui = cameras[i];
                    if (!VrSurface.HudCamera(ui)) continue;
                    mask |= ui.cullingMask;
                    if (stack.Camera(ui.cullingMask)) matched[i] = ui;
                }
                bool requested = matchLayers.Value, pinned = plugin.Build == GameBuild.Steam14431362;
                selectedLayers = stack.Filter(requested, pinned, 1);
                study?.Inspect(source,cameras,stack);
                int selected = 0;
                // Limit the temporary cull changes to graphics rendered by these UI cameras.
                var canvases = discovery.Find(canvas);
                timings.Mark(Phase.Found);
                foreach (var root in canvases)
                {
                    if (!root.isActiveAndEnabled || !root.isRootCanvas) continue;
                    bool world = root.renderMode == RenderMode.WorldSpace;
                    if (root.renderMode == RenderMode.ScreenSpaceOverlay || (!world && !VrSurface.HudCamera(root.worldCamera)))
                    {
                        study?.UnexpectedRoot();
                        continue;
                    }
                    children.Clear();
                    root.GetComponentsInChildren(false,children);
                    study?.Root(canvas,root,children);
                    foreach (var r in children)
                    {
                        if (world && (mask & (1 << r.gameObject.layer)) == 0) continue;
                        if (groups.TryGetValue(r, out int batch)) selected++;
                        renderers.Add(new RendererState(r, r.cull ? -1 : batch));
                    }
                }
                if (selected != groups.Count) return Fallback("incomplete renderer set");
                timings.Mark(Phase.Grouped);

                for (int i = 0; i < batches; i++)
                {
                    if (i == layers.Count) layers.Add(null);
                    var rt = layers[i];
                    if (!rt || rt.width != hud.width || rt.height != hud.height)
                    {
                        if (rt) Object.Destroy(rt);
                        layers[i] = rt = new RenderTexture(hud.width,hud.height,24,RenderTextureFormat.ARGB32,
                            RenderTextureReadWrite.sRGB) { wrapMode = TextureWrapMode.Clamp };
                    }
                    if (!rt.IsCreated() && !rt.Create()) return Fallback("label texture unavailable");
                }

                HudIsolation.Render(renderers, batches, batch =>
                {
                    if (batch <= 3) timings.Mark(Phase.Hud0 + 2*batch);
                    bool skip = study != null && study.Skip(batch);
                    Camera[] views = skip || stack.Filter(requested, pinned, batch) ? matched : cameras;
                    if (!VrSurface.RenderHud(batch == 0 ? hud : layers[batch-1], views, plugin.Growth, batch != 0) ||
                        (skip && !study.StillEmpty() && !VrSurface.RenderHud(hud,cameras,plugin.Growth)))
                        throw new InvalidOperationException("missing UI cameras");
                    if (batch <= 3) timings.Mark(Phase.Hud0Done + 2*batch);
                });
                timings.Mark(Phase.Isolated);
                Transition("split");
                study?.Finish(true);
                return true;
            }
            catch (Exception e) { return Fallback(e.GetType().Name + " " + e.Message); }
        }

        bool Fallback(string reason)
        {
            Clear();
            study?.Finish(false);
            Transition(reason);
            return false;
        }

        void Collect(Component label, Camera source, Camera ui, Vec3 head, Surface panel)
        {
            // Only these direct roots are created by the pinned UIHudContainer.
            // The same health-bar prefab also appears in portraits and turn order.
            if (label.transform.parent != container.transform) throw new InvalidOperationException("nested UIHud");
            children.Clear();
            label.GetComponentsInChildren(false, children);
            float left = panel.W, top = panel.H, right = 0, bottom = 0;
            foreach (var r in children)
            {
                if (r.cull || r.materialCount == 0) continue;
                var rect = r.transform as RectTransform;
                if (!rect) throw new InvalidOperationException("non-rectangular HUD");
                rect.GetWorldCorners(corners);
                foreach (var p in corners)
                {
                    var pixel = ui.WorldToScreenPoint(p);
                    left = Mathf.Min(left,pixel.x);
                    right = Mathf.Max(right,pixel.x);
                    top = Mathf.Min(top,panel.H-pixel.y);
                    bottom = Mathf.Max(bottom,panel.H-pixel.y);
                }
            }
            if (!(left < right && top < bottom)) return;
            if (Observe.Field(label,"linkedCamera") as Camera != source)
                throw new InvalidOperationException("unexpected HUD camera");
            Vector3 world;
            if (Observe.Field(label,"target") is Transform target && target) world = target.position;
            else if (Observe.Field(label,"position") is Vector3 position) world = position;
            else throw new InvalidOperationException("missing HUD target");
            var pivot = ui.WorldToScreenPoint(label.transform.position);
            if (!(source.WorldToScreenPoint(world).z > 0 && pivot.z > 0))
                throw new InvalidOperationException("anchor behind camera");
            int pad = padding.Value;
            Vector3 local = rig.ToLocal(world);
            float height = lift.Value;
            if (moveLift.Value > 0 && plugin.LiveContext == "GameContextBattleControlMe GameContextBattleConfirmMove")
            {
                float extra = HudQuad.MoveOffset(label.name,moveLift.Value);
                if (extra > 0) lifted++;
                height += extra;
            }
            var quad = new HudQuad(label.GetInstanceID(),
                Math.Max(0,Mathf.FloorToInt(left)-pad), Math.Max(0,Mathf.FloorToInt(top)-pad),
                Math.Min(panel.W,Mathf.CeilToInt(right)+pad), Math.Min(panel.H,Mathf.CeilToInt(bottom)+pad),
                pivot.x, panel.H-pivot.y, new Vec3(local.x,local.y,local.z), head,
                metresPerPixel, height, quads, limit.Value);
            foreach (var r in children)
                if (!r.cull && r.materialCount != 0)
                {
                    groups.Add(r,quad.Batch);
                    stack.Label(r.gameObject.layer);
                }
            if (warningContrast.Value > 0)
            {
                var warning = default(HudWarning);
                if (plugin.LiveContext == "GameContextBattleControlMe GameContextBattleConfirmMove")
                {
                    string root = label.name;
                    if (root == "HUDMoveOpportunity(Clone)") hasOpportunity = true;
                    if (HudWarning.Enabled(plugin.LiveContext,root,warningContrast.Value))
                        warning = WarningBounds(quad,label.transform,ui,panel.H);
                }
                if (warning.Valid) warningCount++;
                warnings.Add(warning);
            }
            quads.Add(quad);
            roots.Add(label.transform);
            positions.Add(world);
            batches = Math.Max(batches,quad.Batch);
        }

        HudWarning WarningBounds(HudQuad q, Transform enemy, Camera ui, int screenHeight)
        {
            var rect = enemy.Find("HUDTextInfo(Clone)/Pivot/BGLine1") as RectTransform;
            if (!rect || !rect.gameObject.activeInHierarchy || !rect.Find("Line1")) return default;
            rect.GetWorldCorners(corners);
            float left = q.Right, top = q.Bottom, right = q.X, bottom = q.Y;
            foreach (var p in corners)
            {
                var pixel = ui.WorldToScreenPoint(p);
                left = Mathf.Min(left,pixel.x);
                right = Mathf.Max(right,pixel.x);
                top = Mathf.Min(top,screenHeight-pixel.y);
                bottom = Mathf.Max(bottom,screenHeight-pixel.y);
            }
            return new HudWarning(q,Mathf.FloorToInt(left),Mathf.FloorToInt(top),
                Mathf.CeilToInt(right),Mathf.CeilToInt(bottom));
        }

        // Use the native sibling order, also used in reverse for hit testing.
        public void Draw(Material draw, bool flip, Matrix4x4 projection, Matrix4x4 view, Surface panel)
        {
            for (int index = 0; index < quads.Count; index++)
            {
                var q = quads[index];
                var texture = layers[q.Batch-1];
                draw.mainTexture = texture;
                if (!draw.SetPass(0)) throw new InvalidOperationException("anchor pass unavailable");
                float u0 = q.X / (float)texture.width, u1 = q.Right / (float)texture.width;
                float v0 = q.V(q.Bottom,texture.height,flip), v1 = q.V(q.Y,texture.height,flip);
                GL.Begin(GL.QUADS);
                GL.Color(Color.white);
                GL.TexCoord2(u0,v0); GL.Vertex(VrSurface.V(q.Face.At(0,0)));
                GL.TexCoord2(u1,v0); GL.Vertex(VrSurface.V(q.Face.At(1,0)));
                GL.TexCoord2(u1,v1); GL.Vertex(VrSurface.V(q.Face.At(1,1)));
                GL.TexCoord2(u0,v1); GL.Vertex(VrSurface.V(q.Face.At(0,1)));
                if (hasOpportunity && index < warnings.Count && warnings[index].Valid)
                {
                    var w = warnings[index];
                    GL.Color(new Color(1,1,1,warningContrast.Value));
                    u0 = w.Left/(float)texture.width;
                    u1 = w.Right/(float)texture.width;
                    v0 = q.V(w.Bottom,texture.height,flip);
                    v1 = q.V(w.Top,texture.height,flip);
                    GL.TexCoord2(u0,v0); GL.Vertex(VrSurface.V(q.Edge(w.Left,w.Bottom)));
                    GL.TexCoord2(u1,v0); GL.Vertex(VrSurface.V(q.Edge(w.Right,w.Bottom)));
                    GL.TexCoord2(u1,v1); GL.Vertex(VrSurface.V(q.Edge(w.Right,w.Top)));
                    GL.TexCoord2(u0,v1); GL.Vertex(VrSurface.V(q.Edge(w.Left,w.Top)));
                }
                GL.End();
            }
            if (traceEyes > 0)
            {
                var rows = new List<JsonLine>();
                var matrix = projection * view;
                foreach (var q in quads)
                {
                    var pixel = panel.Pixel((q.X+q.Right)/2,(q.Y+q.Bottom)/2);
                    rows.Add(new JsonLine().Int("id",q.Id)
                        .Str("quadNdc",matrix.MultiplyPoint(VrSurface.V(q.Face.Center)).ToString("F4"))
                        .Str("oldPanelNdc",matrix.MultiplyPoint(VrSurface.V(pixel)).ToString("F4")));
                }
                plugin.Records.Write(new JsonLine().Str("kind","anchor-eye").Str("eye",traceEyes-- == 2 ? "left" : "right")
                    .Objs("labels",rows));
            }
        }

        void Transition(string next)
        {
            int key = unchecked(batches + stack.Count * 31 + stack.Matching * 101 + (selectedLayers ? 1009 : 0));
            key = unchecked(key*31 + lift.Value.GetHashCode()*17 + moveLift.Value.GetHashCode() + lifted);
            key = unchecked(key*31 + metresPerPixel.GetHashCode());
            key = unchecked(key*31 + warningContrast.Value.GetHashCode() + (hasOpportunity ? warningCount : 0));
            foreach (var q in quads) key = unchecked(key*31 + q.Id*13 + q.Batch);
            if (state == next && signature == key) return;
            state = next;
            signature = key;
            traceEyes = quads.Count > 0 ? 2 : 0;
            var rows = new List<JsonLine>();
            for (int i = 0; i < quads.Count; i++)
            {
                var q = quads[i];
                rows.Add(new JsonLine().Int("id",q.Id).Str("root",Probe.PathOf(roots[i]))
                    .Str("world",positions[i].ToString("F4")).Str("center",q.Face.Center.ToString())
                    .Int("batch",q.Batch).Int("left",q.X).Int("top",q.Y).Int("right",q.Right).Int("bottom",q.Bottom));
            }
            plugin.Records.Write(new JsonLine().Str("kind","anchor-hud").Str("state",next)
                .Int("lifted",lifted).Num("moveLift",moveLift.Value)
                .Num("metresPerPixel",metresPerPixel)
                .Num("warningContrast",warningContrast.Value).Int("warningLines",hasOpportunity ? warningCount : 0)
                .Bool("filtered",selectedLayers).Int("allCameras",stack.Count)
                .Int("labelCameras",selectedLayers ? stack.Matching : stack.Count).Int("labelLayers",stack.LabelLayers)
                .Int("passes",batches).Int("excludedFromPanel",groups.Count).Int("renderers",renderers.Count)
                .Objs("labels",rows));
        }

        public void Dispose()
        {
            study?.Stop();
            study = null;
            discovery.Reset();
            Clear();
            container = null;
            state = null;
            foreach (var rt in layers) if (rt) Object.Destroy(rt);
            layers.Clear();
        }
    }
}
