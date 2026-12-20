using System;
using System.Collections.Generic;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MechanicusVr
{
    // Optional study for the two pinned battle layouts. Never disable a camera
    // or change its mask. Only select the existing battle-only array for HUD0.
    internal sealed class AuxiliaryHudStudy
    {
        readonly Plugin plugin;
        readonly string mode;
        readonly List<Component> components = new List<Component>();
        AuxiliaryHud frame;
        Canvas loading, tutorial;
        int frames, eligible, skipped, loadingCount, tutorialCount;
        AuxiliaryReason last;

        AuxiliaryHudStudy(Plugin plugin, string mode)
        {
            this.plugin = plugin;
            this.mode = mode;
        }

        public static AuxiliaryHudStudy Select(Plugin plugin, string mode, AuxiliaryHudStudy previous)
        {
            if (previous != null && previous.mode == mode) return previous;
            previous?.Stop();
            return mode == "Audit" || mode == "SkipEmpty" ? new AuxiliaryHudStudy(plugin,mode) : null;
        }

        public void Inspect(Camera source, Camera[] cameras, AnchorCameraSet stack)
        {
            frame = default;
            loading = tutorial = null;
            loadingCount = tutorialCount = -1;
            try
            {
                frame = new AuxiliaryHud(plugin.Build,SceneManager.GetActiveScene().name,plugin.LiveContext,
                    cameras.Length,stack);
                bool main = false, line = false, background = false;
                foreach (var c in cameras)
                {
                    if (!c) { frame.Reject(AuxiliaryReason.Camera); break; }
                    // Pinned background, line and world cameras. The world mask excludes layers 5 and 17.
                    if (c == source && c.name == "Main Camera" && c.depth == 1 &&
                        c.cullingMask == ~((1<<5) | (1<<17))) main = true;
                    else if (c.name == "CameraLine" && c.depth == 0 && c.cullingMask == 0) line = true;
                    else if (c.name == "Camera" && c.depth == -50 && c.cullingMask == 0) background = true;
                    else
                    {
                        bool signature = Signature(c);
                        frame.Camera(c.GetInstanceID(),c.cullingMask,c.depth,signature,c.commandBufferCount);
                    }
                }
                if (!main || !line || !background) frame.Reject(AuxiliaryReason.Camera);
            }
            catch (Exception) { frame.Reject(AuxiliaryReason.Error); }
            finally { components.Clear(); }
        }

        bool Signature(Camera c)
        {
            var parent = c.transform.parent;
            if (!VrSurface.HudCamera(c) || !parent || parent.parent || parent.name != "UI" ||
                c.renderingPath != RenderingPath.UsePlayerSettings || c.actualRenderingPath != RenderingPath.DeferredShading ||
                c.allowHDR || c.allowMSAA || c.orthographic || c.fieldOfView != 30 || c.nearClipPlane != 80 ||
                c.farClipPlane != 1000 || c.rect != new Rect(0,0,1,1) || c.targetDisplay != 0) return false;

            if (!Components(c))
            {
                frame.Reject(AuxiliaryReason.Components);
                return false;
            }
            return c.clearFlags == (c.cullingMask == AuxiliaryHud.AuxiliaryMask
                ? CameraClearFlags.Depth : CameraClearFlags.Nothing);
        }

        bool Components(Camera c)
        {
            components.Clear();
            c.gameObject.GetComponents(components);
            if (components.Count < 2 || components[0].GetType() != typeof(Transform) || components[1] != c)
                return false;
            if (c.cullingMask == AuxiliaryHud.AuxiliaryMask) return components.Count == 2;
            return components.Count == 6 &&
                components[2].GetType().FullName == "Mechanicus.Dungeon.UI.UIPostFX" &&
                components[3].GetType().FullName == "Mechanicus.Dungeon.UI.UIPostFXBattle" &&
                components[4].GetType().FullName == "AmplifyBloom.AmplifyBloomEffect" &&
                components[5].GetType().FullName == "Mechanicus.Dungeon.UI.UIPostFXHurtNecron";
        }

        public void UnexpectedRoot() => frame.Reject(AuxiliaryReason.Canvas);

        public void Root(Canvas anchor, Canvas root, List<CanvasRenderer> children)
        {
            try
            {
                var camera = root.worldCamera;
                var parent = root.transform.parent;
                if (root.renderMode != RenderMode.ScreenSpaceCamera || !camera || !parent ||
                    parent != camera.transform.parent || root.name != "Canvas" || root.sortingOrder != 1 ||
                    root.planeDistance != 100 || root.pixelRect != new Rect(0,0,Screen.width,Screen.height))
                {
                    UnexpectedRoot();
                    return;
                }
                int id = camera.GetInstanceID();
                if (root == anchor)
                {
                    frame.Root(AuxiliaryRoot.Battle,id,children.Count);
                    foreach (var r in children)
                        if ((1 << r.gameObject.layer) == AuxiliaryHud.AuxiliaryMask)
                            frame.Reject(AuxiliaryReason.Graphics);
                    return;
                }

                // The tutorial graphics can use layer 5. Count even culled,
                // material-less and nested CanvasRenderers, on every layer.
                if (parent.GetComponentInChildren<Renderer>()) frame.Reject(AuxiliaryReason.Graphics);
                bool isLoading = root.transform.Find("UILoading");
                bool isTutorial = root.transform.Find("UITutoDialog");
                if (isLoading == isTutorial) { frame.Reject(AuxiliaryReason.Hierarchy); return; }
                if (isLoading)
                {
                    loading = root;
                    loadingCount = children.Count;
                    frame.Root(AuxiliaryRoot.Loading,id,loadingCount);
                }
                else
                {
                    tutorial = root;
                    tutorialCount = children.Count;
                    frame.Root(AuxiliaryRoot.Tutorial,id,tutorialCount);
                }
            }
            catch (Exception) { frame.Reject(AuxiliaryReason.Error); }
        }

        public bool Skip(int batch) => frame.Skip(mode,batch);

        // Rendering the battle camera can run global callbacks. If an overlay
        // woke up, redraw the main pass with the full stack before publishing.
        public bool StillEmpty()
        {
            try
            {
                if (loading && tutorial && loading.isActiveAndEnabled && tutorial.isActiveAndEnabled &&
                    !loading.GetComponentInChildren<CanvasRenderer>() && !tutorial.GetComponentInChildren<CanvasRenderer>())
                    return true;
                frame.Reject(AuxiliaryReason.Changed);
            }
            catch (Exception) { frame.Reject(AuxiliaryReason.Error); }
            return false;
        }

        public void Finish(bool success)
        {
            var reason = success ? frame.Reason : AuxiliaryReason.SplitFailed;
            if (!success) loadingCount = tutorialCount = -1;
            frames++;
            if (reason == AuxiliaryReason.Empty) eligible++;
            if (success && Skip(0)) skipped++;
            if (reason != last || (frames & (frames-1)) == 0) Report(reason,false);
            last = reason;
            loading = tutorial = null;
        }

        public void Stop()
        {
            if (frames > 0) Report(last,true);
        }

        void Report(AuxiliaryReason reason, bool final)
        {
            try
            {
                plugin.Records.Write(new JsonLine().Str("kind","aux-hud").Str("mode",mode)
                    .Str("reason",reason.ToString()).Bool("final",final).Int("frames",frames)
                    .Int("eligible",eligible).Int("skipped",skipped)
                    .Int("loading",loadingCount).Int("tutorial",tutorialCount));
            }
            catch (Exception) { /* A diagnostic failure must not change the rendered HUD. */ }
        }
    }
}
