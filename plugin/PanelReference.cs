using System;
using System.Globalization;
using System.IO;
using System.Threading;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;

namespace MechanicusVr
{
    // One test request at a time. Only managed RGB24 copies cross the thread boundary.
    internal sealed class RawPanelShot
    {
        readonly string prefix;
        readonly string command;
        readonly byte[][] pixels = new byte[3][];
        internal readonly JsonLine Reference;
        internal volatile bool Complete;
        string error;
        int captureFrame;

        internal RawPanelShot(string basePath)
        {
            string name = Path.GetFileName(basePath);
            command = "eyes " + name;
            prefix = Path.Combine(Path.GetDirectoryName(basePath), "raw-" + name);
            Reference = new JsonLine().Str("source", "backbuffer-rgb24").Str("format", "rgb24-bottom-up")
                .Str("file", Path.GetFileName(prefix) + ".panel.rgb")
                .Str("leftFile", Path.GetFileName(prefix) + ".left.rgb")
                .Str("rightFile", Path.GetFileName(prefix) + ".right.rgb")
                .Int("frame", Time.frameCount).Str("readLocal", LocalClock());
        }

        static string LocalClock() => DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

        // Unity 2017.4 returns a managed byte[] from the non-generic overload.
        // ReadPixels fills the CPU copy bottom row first. No GPU upload is needed.
        static byte[] Read(RenderTexture target, int w, int h)
        {
            var previous = RenderTexture.active;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false, false);
            try
            {
                if (tex.format != TextureFormat.RGB24) throw new InvalidOperationException("RGB24 unavailable");
                RenderTexture.active = target;
                if (RenderTexture.active != target) throw new InvalidOperationException("read target unavailable");
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                byte[] bytes = tex.GetRawTextureData();
                if (bytes == null || bytes.Length != checked(w * h * 3))
                    throw new InvalidOperationException("unexpected RGB24 byte count");
                return bytes;
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(tex);
            }
        }

        internal void Desktop(int w, int h)
        {
            Reference.Int("width", w).Int("height", h);
            pixels[0] = Read(null, w, h);
        }

        internal void Fail(string message)
        {
            error = message;
            Complete = true;
        }

        static PanelEyeTarget Stamp(RenderTexture target) =>
            target && target.IsCreated()
                ? new PanelEyeTarget(target, target.GetNativeTexturePtr(), target.width, target.height)
                : default;

        // GetNativeTexturePtr can synchronize with Unity's render thread. Take
        // the identities before drawing, immediately after the desktop read.
        internal DeferredPanelEyes Remember(RenderTexture[] targets, int submitted)
        {
            if (Complete) return null;
            try
            {
                return new DeferredPanelEyes(Stamp(targets[0]), Stamp(targets[1]), Time.frameCount, submitted);
            }
            catch (Exception ex) { Fail(ex.Message); return null; }
        }

        internal void Drawn(int submitted)
        {
            captureFrame = Time.frameCount;
            Reference.Bool("deferredEyes", true).Int("submittedBefore", submitted).Str("readyLocal", LocalClock());
        }

        internal void Eyes(RenderTexture[] targets, DeferredPanelEyes deferred = null, int retired = 0)
        {
            if (deferred == null) captureFrame = Time.frameCount;
            if (Complete) return; // Independent read failed. Never fall back to PNG.
            try
            {
                if (deferred != null)
                {
                    int frame = Time.frameCount;
                    Reference.Int("eyeReadFrame", frame).Str("eyeReadLocal", LocalClock())
                        .Int("submittedAtRead", retired);
                    string refusal = deferred.Take(Stamp(targets[0]), Stamp(targets[1]), frame, retired);
                    if (refusal != null) { Fail(refusal); return; }
                }
                int w = targets[0].width, h = targets[0].height;
                if (targets[1].width != w || targets[1].height != h)
                    throw new InvalidOperationException("eye dimensions differ");
                pixels[1] = Read(targets[0], w, h);
                pixels[2] = Read(targets[1], w, h);
                if (deferred != null) Reference.Str("eyeReadEndLocal", LocalClock());
                Reference.Int("eyeWidth", w).Int("eyeHeight", h);
                if (!ThreadPool.QueueUserWorkItem(WriteFiles)) Fail("could not queue panel writer");
                if (deferred == null) Reference.Str("readyLocal", LocalClock());
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        void WriteFiles(object unused)
        {
            // No Unity objects, logging or probe writer on this worker.
            try
            {
                Save(prefix + ".panel.rgb", pixels[0]);
                Save(prefix + ".left.rgb", pixels[1]);
                Save(prefix + ".right.rgb", pixels[2]);
            }
            catch (Exception ex) { error = ex.Message; }
            finally
            {
                Array.Clear(pixels, 0, pixels.Length);
                Complete = true;
            }
        }

        static void Save(string path, byte[] data)
        {
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                output.Write(data, 0, data.Length);
        }

        // Publish only on the game thread, after completion or cancellation.
        internal JsonLine Result(string cancelled = null)
        {
            string failure = cancelled ?? error;
            return new JsonLine().Str("kind", "driver").Str("command", command)
                .Bool("ok", failure == null).Int("captureFrame", captureFrame)
                .Str("detail", failure ?? (prefix + ".{panel,left,right}.rgb; source panel, RGB24 bottom-up"))
                .Obj("panelReference", Reference);
        }
    }

    internal sealed partial class VrSurface
    {
        internal RawPanelShot CapturePanelReference(string basePath, XrView[] views, Vec3[] pos, Quat[] rot)
        {
            var shot = new RawPanelShot(basePath);
            try
            {
                // Independent backbuffer read immediately alongside Capture on the same frame.
                shot.Desktop(Screen.width, Screen.height);
                // A zero-IPD pair still has disparity from the asymmetric lens projections.
                for (int e = 0; e < 2; e++)
                {
                    var f = views[e].Fov;
                    var projection = StereoMath.Projection(new EyeFov(f.AngleLeft, f.AngleRight, f.AngleUp, f.AngleDown), .01f, 100f);
                    var actual = (projection * StereoMath.WorldToCamera(pos[e], rot[e])).MultiplyPoint(panel.Center);
                    var flat = (projection * StereoMath.WorldToCamera(renderHead, rot[e])).MultiplyPoint(panel.Center);
                    shot.Reference.Obj(e == 0 ? "left" : "right", new JsonLine()
                        .Num("u", (1 + actual.X) / 2).Num("v", (1 - actual.Y) / 2)
                        .Num("flatU", (1 + flat.X) / 2).Num("flatV", (1 - flat.Y) / 2));
                }
            }
            catch (Exception ex) { shot.Fail(ex.Message); }
            return shot;
        }
    }
}
