using System;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    // Submission-only targets. The cameras, HUD and snapshot reader always
    // use the original eyes. No temporary texture can return to Unity's pool
    // between this blit and the render-thread CopyResource.
    internal sealed class EyeBlit : IFlipTargets, IDisposable
    {
        readonly Plugin plugin;
        readonly RenderTexture[] source;
        readonly RenderTexture[] staging = new RenderTexture[2];
        readonly EyeFlip flip = new EyeFlip();

        public EyeBlit(Plugin plugin, RenderTexture[] targets)
        {
            this.plugin = plugin;
            source = targets;
        }

        public bool Prepare(string method, int width, int height, FrameGate gate, EyeTextures textures)
        {
            bool rows = flip.Prepare(method, width, height, gate, textures, this);
            if (flip.Changed)
            {
                // The gate is idle and EyeTextures now owns the selected pair.
                if (flip.Effective != "Blit") ReleaseStaging();
                plugin.Records.Write(new JsonLine().Str("kind", "stereo").Str("event", "flip-method")
                    .Str("requested", flip.Requested).Str("effective", flip.Effective).Str("reason", flip.Reason)
                    .Int("width", width).Int("height", height).Int("generation", textures.Generation));
                string message = "Stereo.FlipMethod " + flip.Requested + " -> " + flip.Effective;
                if (flip.Reason == null) plugin.Log.LogInfo(message);
                else plugin.Log.LogWarning(message + " (" + flip.Reason + ")");
            }
            return rows;
        }

        IntPtr IFlipTargets.Native(int eye, bool flipped) =>
            (flipped ? staging : source)[eye].GetNativeTexturePtr();

        static bool Matches(RenderTexture target, int width, int height) =>
            target && target.IsCreated() && EyeFlip.Compatible(width, height, target.width, target.height,
                target.format == RenderTextureFormat.ARGB32, target.sRGB, target.antiAliasing, target.useMipMap);

        string IFlipTargets.BlitPair(int width, int height, float scaleY, float offsetY)
        {
            if (QualitySettings.activeColorSpace != ColorSpace.Linear)
                return "linear colour space required";
            if (!Matches(source[0], width, height) || !Matches(source[1], width, height))
                return "incompatible sRGB eye targets";

            var previous = RenderTexture.active;
            bool write = GL.sRGBWrite;
            try
            {
                if (!Matches(staging[0], width, height) || !Matches(staging[1], width, height))
                {
                    ReleaseStaging();
                    for (int i = 0; i < staging.Length; i++)
                    {
                        var target = staging[i] = new RenderTexture(width, height, 0,
                            RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                        target.name = "MechVR submit " + i;
                        target.hideFlags = HideFlags.DontUnloadUnusedAsset;
                        target.antiAliasing = 1;
                        target.useMipMap = false;
                        if (!target.Create() || !Matches(target, width, height))
                            return "failed to create matching sRGB staging pair";
                    }
                }

                var scale = new Vector2(1, scaleY);
                var offset = new Vector2(0, offsetY);
                for (int i = 0; i < staging.Length; i++)
                {
                    var eye = source[i];
                    var filter = eye.filterMode;
                    try
                    {
                        // Sample exactly one source texel. Unity decodes its sRGB
                        // texture on read, so enable encoding on the matching write.
                        eye.filterMode = FilterMode.Point;
                        GL.sRGBWrite = true;
                        Graphics.Blit(eye, staging[i], scale, offset);
                    }
                    finally { eye.filterMode = filter; }
                }
                return null;
            }
            finally
            {
                RenderTexture.active = previous;
                GL.sRGBWrite = write;
            }
        }

        void ReleaseStaging()
        {
            for (int i = 0; i < staging.Length; i++)
            {
                var target = staging[i];
                staging[i] = null;
                if (!target) continue;
                target.Release();
                UnityEngine.Object.Destroy(target);
            }
        }

        public void Dispose()
        {
            ReleaseStaging();
            flip.Reset();
        }
    }
}
