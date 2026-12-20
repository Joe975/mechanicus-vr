using System;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        PanelCapture desktop;
        RenderTexture hud;
        Material draw;
        bool hasHud;

        // Only move the desktop read. Placement, HUD state, snapshots and
        // drawing remain in their ordinary post-Locate order.
        internal void CaptureBeforeLocate(bool stereo, bool shouldRender, bool expectsPanel)
        {
            if (desktop == null || !desktop.Trial.CanStart(stereo, shouldRender, expectsPanel)) return;
            int w = Screen.width, h = Screen.height;
            if (w <= 0 || h <= 0) return;
            plugin.Xr.Trace.Mark(Phase.PanelStart);
            plugin.Growth?.Mark(GrowthPhase.PanelCapture);
            var old = RenderTexture.active;
            bool srgb = GL.sRGBWrite;
            try { desktop.CaptureEarly(w, h); }
            finally
            {
                RenderTexture.active = old;
                GL.sRGBWrite = srgb;
                plugin.Growth?.Mark(GrowthPhase.XrFrame);
                plugin.Xr.Trace.Mark(Phase.PanelDone);
            }
        }

        internal void FinishPanel(bool layer, bool tracked)
        {
            if (desktop == null) return;
            if (layer && desktop.Trial.Hit) plugin.Xr.Trace.Set(Phase.PanelHit, 1);
            desktop.Trial.Finish(layer && tracked);
        }

        // Capture once after the game's own frame. Never clone the intro/video cameras or
        // redirect dialogue, movies or overlays away from the desktop.
        public void Capture()
        {
            var old = RenderTexture.active;
            try
            {
                int w = Screen.width, h = Screen.height;
                hasHud = false;
                if (!Table || !HudVisible) anchored.Inactive();
                if (!Table)
                {
                    if (desktop == null) desktop = new PanelCapture(plugin);
                    if (!desktop.Trial.Pending || !desktop.TryReuse(w, h, panel)) desktop.Capture(w, h);
                    return;
                }
                if (desktop != null) { desktop.Dispose(); desktop = null; }
                if (!HudVisible) return;
                if (hud == null || hud.width != w || hud.height != h)
                {
                    if (hud != null) { hud.Release(); UnityEngine.Object.Destroy(hud); }
                    hud = new RenderTexture(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                    hud.wrapMode = TextureWrapMode.Clamp;
                    hud.Create();
                }
                var cameras = Camera.allCameras;
                Array.Sort(cameras,(a,b)=>a.depth.CompareTo(b.depth));
                hasHud = anchored.Capture(camera,renderHead,panel,hud,cameras) || RenderHud(hud,cameras,plugin.Growth);
            }
            finally { RenderTexture.active = old; }
        }

        internal static bool HudCamera(Camera ui) => ui && ui.isActiveAndEnabled &&
            ui.targetTexture == null && ui.name == "UICamera" && (ui.cullingMask & ((1<<5)|(1<<26))) != 0;

        internal static bool RenderHud(RenderTexture target, Camera[] cameras, ManagedGrowth growth,
            bool labels = false)
        {
            RenderTexture.active = target;
            GL.Clear(true,true,Color.clear);
            bool rendered = false;
            foreach (var ui in cameras)
            {
                if (!HudCamera(ui)) continue;
                var flags = ui.clearFlags;
                try
                {
                    ui.clearFlags = CameraClearFlags.Depth;
                    ui.targetTexture = target;
                    growth?.Mark(labels ? GrowthPhase.LabelCamera : GrowthPhase.UiCamera);
                    try { ui.Render(); }
                    finally { growth?.Mark(GrowthPhase.HudPrep); }
                    rendered = true;
                }
                finally { ui.targetTexture = null; ui.clearFlags = flags; }
            }
            return rendered;
        }

        public void Draw(RenderTexture target, Matrix4x4 projection, Matrix4x4 view, Vec3 eye)
        {
            if (draw == null)
            {
                draw = new Material(Canvas.GetDefaultCanvasMaterial());
                draw.hideFlags = HideFlags.HideAndDontSave;
            }
            var old = RenderTexture.active;
            bool srgb = GL.sRGBWrite;
            GL.PushMatrix();
            try
            {
                RenderTexture.active = target;
                GL.sRGBWrite = target.sRGB;
                GL.Clear(true,!Table,new Color(.006f,.009f,.012f,1));
                GL.LoadProjectionMatrix(projection);
                GL.modelview = view;
                if (Table && hasHud) anchored.Draw(draw,flipHud.Value,projection,view,panel);
                if (!Table || hasHud)
                {
                    if (Table) draw.mainTexture = hud;
                    if (!(Table ? draw.SetPass(0) : desktop.SetPass(draw)))
                        throw new InvalidOperationException("panel pass unavailable");
                    bool flip = Table && flipHud.Value;
                    GL.Begin(GL.QUADS);
                    GL.Color(Color.white);
                    Quad(panel.At(0,0),panel.At(1,0),panel.At(1,1),panel.At(0,1),flip);
                    GL.End();
                }
                DrawKeyboard();
                DrawGuide();
                if (!beam[0].Visible && !beam[1].Visible) return;
                draw.mainTexture = Texture2D.whiteTexture;
                if (!draw.SetPass(0)) throw new InvalidOperationException("laser pass unavailable");
                GL.Begin(GL.QUADS);
                for (int h=0; h<2; h++)
                {
                    var b = beam[h];
                    if (!b.Visible) continue;
                    Color color = h == 0 ? new Color(.18f,.85f,1,1) : new Color(1,.48f,.06f,1);
                    if (!b.Valid) color.a = .28f;
                    if (pressed && h == owner) color = Color.white;
                    Vec3 z = (b.End-eye).Normalized;
                    Vec3 tangent = Vec3.Cross(b.End-b.Start,z).Normalized*thickness.Value;
                    GL.Color(color);
                    Quad(b.Start-tangent,b.Start+tangent,b.End+tangent,b.End-tangent,false);
                    if (!b.Valid) continue;
                    Vec3 right = Vec3.Cross(Vec3.Up,z).Normalized * (dot.Value*(b.End-eye).Length);
                    Vec3 up = Vec3.Cross(z,right);
                    GL.Color(Color.black);
                    Quad(b.End-up,b.End+right,b.End+up,b.End-right,false);
                    GL.Color(color);
                    Quad(b.End-up*.72f,b.End+right*.72f,b.End+up*.72f,b.End-right*.72f,false);
                    if (b.EndTurn && h == owner)
                    {
                        var start = b.End + up * 2 - right * 4;
                        var length = right * 8;
                        GL.Color(Color.black);
                        Quad(start,start+length,start+length+up,start+up,false);
                        GL.Color(color);
                        length *= endTurn.Progress;
                        Quad(start,start+length,start+length+up,start+up,false);
                    }
                }
                GL.End();
            }
            finally
            {
                GL.PopMatrix();
                GL.sRGBWrite = srgb;
                RenderTexture.active = old;
            }
        }

        static void Quad(Vec3 a,Vec3 b,Vec3 c,Vec3 d,bool flip)
        {
            GL.TexCoord2(0,flip ? 1 : 0); GL.Vertex(V(a));
            GL.TexCoord2(1,flip ? 1 : 0); GL.Vertex(V(b));
            GL.TexCoord2(1,flip ? 0 : 1); GL.Vertex(V(c));
            GL.TexCoord2(0,flip ? 0 : 1); GL.Vertex(V(d));
        }

        public void Dispose()
        {
            ResetInput();
            DisposeKeyboard();
            anchored.Dispose();
            placed = Overview = false;
            camera = null;
            desktop?.Dispose();
            if (hud != null) { hud.Release(); UnityEngine.Object.Destroy(hud); }
            if (draw != null) UnityEngine.Object.Destroy(draw);
            desktop = null;
            hud = null;
            draw = null;
        }
    }
}
