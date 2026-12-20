using System;
using System.IO;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    // Diagnostic only. Never change camera settings, visibility or game UI.
    internal sealed class BeforeUiCapture : IDisposable
    {
        readonly BeforeUiFrame frame = new BeforeUiFrame(Time.frameCount);
        readonly Camera source;
        readonly string path;
        string error = "no UI camera after the battle camera";
        Texture2D copy;

        public BeforeUiCapture(Camera battle, string path)
        {
            source = battle;
            this.path = path;
            Camera.onPostRender += Post;
            Camera.onPreRender += Pre;
        }

        void Post(Camera camera)
        {
            if (camera && camera == source) frame.World(Time.frameCount);
        }

        void Pre(Camera camera)
        {
            if (!frame.Matches(Time.frameCount)) { Dispose(); return; }
            if (!VrSurface.HudCamera(camera) || !frame.FirstUi(Time.frameCount)) return;
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = null;
                int w = Screen.width, h = Screen.height;
                copy = new Texture2D(w,h,TextureFormat.RGB24,false,false);
                copy.ReadPixels(new Rect(0,0,w,h),0,0,false);
                error = null;
            }
            catch (Exception e) { error = e.Message; }
            finally { RenderTexture.active = previous; }
        }

        public JsonLine Finish(string snapshot, Camera current)
        {
            var row = new JsonLine().Str("kind","before-ui").Str("name",Path.GetFileName(path));
            try
            {
                if (!frame.Matches(Time.frameCount) || snapshot != path || !current || current != source)
                    return row.Bool("ok",false).Str("reason","stale desktop");
                if (error != null || !copy) return row.Bool("ok",false).Str("reason",error);
                // Noosphere and desktop AA continue moving at timescale
                // zero. Verify against the full backbuffer of this frame.
                var previous = RenderTexture.active;
                try
                {
                    Write(".before-ui.png");
                    RenderTexture.active = null;
                    copy.ReadPixels(new Rect(0,0,copy.width,copy.height),0,0,false);
                    Write(".with-ui.png");
                }
                finally { RenderTexture.active = previous; }
                return row.Bool("ok",true).Int("camera",current.GetInstanceID()).Int("fullFrame",Time.frameCount);
            }
            catch (Exception e) { return row.Bool("ok",false).Str("reason",e.Message); }
            finally { Dispose(); }
        }

        void Write(string suffix)
        {
            byte[] data = copy.EncodeToPNG();
            using (var file = new FileStream(path+suffix, FileMode.CreateNew, FileAccess.Write))
                file.Write(data,0,data.Length);
        }

        public void Dispose()
        {
            Camera.onPostRender -= Post;
            Camera.onPreRender -= Pre;
            if (copy) UnityEngine.Object.Destroy(copy);
            copy = null;
        }
    }
}
