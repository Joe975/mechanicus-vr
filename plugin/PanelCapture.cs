using System;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;
using Object = UnityEngine.Object;

namespace MechanicusVr
{
    // Unity 2017 does not identify its completed desktop as a sampleable
    // Texture. Keep the same end-of-frame ReadPixels source for all modes.
    internal sealed class PanelCapture : IPanelReader, IDisposable
    {
        readonly Plugin plugin;
        readonly ConfigEntry<string> method;
        readonly ConfigEntry<bool> metrics;
        readonly PanelReadback path = new PanelReadback();
        Texture2D original, candidate;
        Material opaque;
        int width, height, samples;
        long readTicks, applyTicks;
        bool referenceReady, warned;
        internal readonly PanelBeforeLocate Trial = new PanelBeforeLocate();

        public PanelCapture(Plugin plugin)
        {
            this.plugin = plugin;
            method = plugin.Config.Bind("Panel", "CaptureMethod", "ReadPixels",
                "Complete desktop capture. ReadPixels uses RGB24. RGBA32 and BGRA32 require matching RGB and an opaque panel pass.");
            metrics = plugin.Config.Bind("Panel", "CaptureMetrics", false,
                "Report mean ReadPixels and Apply CPU times on switch or panel exit. Excludes validation frames.");
        }

        internal void CaptureEarly(int w, int h)
        {
            try
            {
                int frame = Time.frameCount;
                Capture(w, h);
                Trial.Captured(frame, w, h, path.Request, path.Effective);
            }
            catch (Exception e) { Retry(e); }
        }

        void Retry(Exception e)
        {
            // Retry the ordinary capture with full validation, even if the
            // requested method and dimensions did not change.
            Trial.Discard();
            path.Reset();
            if (!warned) plugin.Log.LogWarning("Early panel capture failed, retrying after Locate: " + e.Message);
            warned = true;
        }

        internal bool TryReuse(int w, int h, Surface panel)
        {
            try
            {
                bool rgb = path.Effective == PanelFormat.ReadPixels;
                var texture = rgb ? original : candidate;
                var format = rgb ? TextureFormat.RGB24 :
                    path.Effective == PanelFormat.BGRA32 ? TextureFormat.BGRA32 : TextureFormat.RGBA32;
                bool valid = panel.W == w && panel.H == h && texture && texture.width == w && texture.height == h &&
                    texture.format == format && (rgb || (opaque && opaque.mainTexture == texture));
                if (!valid) path.Reset();
                return Trial.Consume(Time.frameCount, w, h, method.Value, path.Effective, valid);
            }
            catch (Exception e) { Retry(e); return false; }
        }

        public void Capture(int w, int h)
        {
            width = w;
            height = h;
            referenceReady = false;
            path.Capture(this, method.Value, w, h);
            if (path.Changed) Report();
            else if (!metrics.Value) Flush();
        }

        // Set only the panel pass. Keyboard, guide, HUD and beams always use
        // the original material and retain their normal alpha blending.
        public bool SetPass(Material normal)
        {
            if (path.Effective != PanelFormat.ReadPixels)
            {
                string reason = "panel material unavailable";
                try
                {
                    if (candidate && opaque && opaque.SetPass(0)) return true;
                }
                catch (Exception e) { reason = e.Message; }
                var active = RenderTexture.active;
                bool write = GL.sRGBWrite;
                try
                {
                    Trial.Discard(); // SetPass forced a new read after Locate.
                    path.Fallback(this, reason);
                    Report();
                }
                finally { RenderTexture.active = active; GL.sRGBWrite = write; }
            }
            normal.mainTexture = original;
            return normal.SetPass(0);
        }

        static Texture2D Make(int w, int h, TextureFormat format) =>
            new Texture2D(w, h, format, false, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

        void Read(Texture2D texture, bool upload)
        {
            RenderTexture.active = null;
            bool measure = metrics.Value && !path.Changed;
            long start = measure ? Stopwatch.GetTimestamp() : 0;
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            long read = measure ? Stopwatch.GetTimestamp() : 0;
            if (upload) texture.Apply(false, false);
            if (measure)
            {
                readTicks += read - start;
                applyTicks += Stopwatch.GetTimestamp() - read;
                samples++;
            }
        }

        void EnsureOriginal()
        {
            if (original && original.width == width && original.height == height) return;
            if (original) Object.Destroy(original);
            original = Make(width, height, TextureFormat.RGB24);
        }

        void IPanelReader.Original()
        {
            if (opaque || candidate) ReleaseCandidate();
            EnsureOriginal();
            if (referenceReady) original.Apply(false, false);
            else Read(original, true);
        }

        string IPanelReader.Candidate(PanelFormat mode, bool validate)
        {
            var format = mode == PanelFormat.BGRA32 ? TextureFormat.BGRA32 : TextureFormat.RGBA32;
            if (validate)
            {
                ReleaseCandidate();
                if (!SystemInfo.SupportsTextureFormat(format)) return "unsupported texture format";
                opaque = new Material(Canvas.GetDefaultCanvasMaterial()) { hideFlags = HideFlags.HideAndDontSave };
                // The Unity UI shader adds this uniform to the sampled RGBA.
                // Require a real draw test, since the shader may ignore it.
                opaque.SetVector("_TextureSampleAdd", new Vector4(0, 0, 0, 1));
                if (!Probe(mode, format)) return "panel alpha or colour probe failed";
                candidate = Make(width, height, format);
                EnsureOriginal();
                Read(original, false);
                referenceReady = true;
            }
            if (!opaque || !candidate || candidate.width != width || candidate.height != height ||
                candidate.format != format) return "panel texture unavailable or changed";
            Read(candidate, true);
            if (validate)
            {
                if (!PanelReadback.Matches(original.GetRawTextureData(), candidate.GetRawTextureData(), mode, width, height))
                    return "desktop RGB or row order mismatch";
                opaque.mainTexture = candidate;
                referenceReady = false;
                Object.Destroy(original);
                original = null;
            }
            return null;
        }

        // Exercise the actual candidate channel layout and Canvas pass before
        // exposing either eye to it. All writes go to a private 2x2 target.
        bool Probe(PanelFormat mode, TextureFormat format)
        {
            var previous = RenderTexture.active;
            bool write = GL.sRGBWrite;
            RenderTexture target = null;
            Texture2D source = null, result = null, trial = null;
            GL.PushMatrix();
            try
            {
                source = Make(2, 2, format);
                if (source.format != format) return false;
                source.filterMode = FilterMode.Point;
                source.LoadRawTextureData(PanelReadback.Pattern(mode));
                source.Apply(false, false);
                target = new RenderTexture(2, 2, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                if (!target.Create() || !target.sRGB) return false;
                RenderTexture.active = target;
                if (RenderTexture.active != target) return false;
                GL.sRGBWrite = true;
                GL.Clear(false, true, Color.black);
                GL.LoadOrtho();
                opaque.mainTexture = source;
                if (!opaque.SetPass(0)) return false;
                GL.Begin(GL.QUADS);
                try
                {
                    GL.Color(Color.white);
                    GL.TexCoord2(0, 0); GL.Vertex3(0, 0, 0);
                    GL.TexCoord2(1, 0); GL.Vertex3(1, 0, 0);
                    GL.TexCoord2(1, 1); GL.Vertex3(1, 1, 0);
                    GL.TexCoord2(0, 1); GL.Vertex3(0, 1, 0);
                }
                finally { GL.End(); }
                result = Make(2, 2, TextureFormat.RGB24);
                var rect = new Rect(0, 0, 2, 2);
                result.ReadPixels(rect, 0, 0, false);
                byte[] rgb = result.GetRawTextureData();
                if (!PanelReadback.Opaque(rgb)) return false;
                // Texture support alone does not imply ReadPixels support.
                // Clear first to detect a silent no-op even on a black desktop.
                trial = Make(2, 2, format);
                trial.LoadRawTextureData(new byte[16]);
                trial.ReadPixels(rect, 0, 0, false);
                return PanelReadback.Matches(rgb, trial.GetRawTextureData(), mode, 2, 2);
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = previous;
                GL.sRGBWrite = write;
                if (target) { target.Release(); Object.Destroy(target); }
                if (source) Object.Destroy(source);
                if (result) Object.Destroy(result);
                if (trial) Object.Destroy(trial);
            }
        }

        string measuredMode;
        void Report()
        {
            Flush();
            measuredMode = path.Effective.ToString();
            plugin.Records.Write(new JsonLine().Str("kind", "panel-capture").Str("event", "method")
                .Str("requested", path.Request).Str("effective", measuredMode).Str("reason", path.Refusal)
                .Int("width", width).Int("height", height));
            if (path.Refusal != null) plugin.Log.LogWarning("Panel capture using ReadPixels: " + path.Refusal);
        }

        void Flush()
        {
            if (samples == 0) return;
            double ms = 1000d / Stopwatch.Frequency / samples;
            plugin.Records.Write(new JsonLine().Str("kind", "panel-capture").Str("event", "metrics")
                .Str("effective", measuredMode).Int("frames", samples)
                .Num("readMs", readTicks * ms).Num("applyMs", applyTicks * ms));
            samples = 0;
            readTicks = applyTicks = 0;
        }

        void ReleaseCandidate()
        {
            if (opaque) Object.Destroy(opaque);
            if (candidate) Object.Destroy(candidate);
            opaque = null;
            candidate = null;
        }

        public void Dispose()
        {
            Trial.Finish(false);
            Flush();
            ReleaseCandidate();
            if (original) Object.Destroy(original);
            original = null;
            path.Reset();
        }
    }
}
