using System;

namespace MechanicusVr.Core
{
    internal interface IFlipTargets
    {
        // null on success. Neither eye may overwrite the original pair.
        string BlitPair(int width, int height, float scaleY, float offsetY);
        IntPtr Native(int eye, bool flipped);
    }

    // Select the texture pair and render-thread copy mode as one operation.
    // Called only for submitted layers, after the last render event completes.
    internal sealed class EyeFlip
    {
        public string Requested { get; private set; }
        public string Effective { get; private set; }
        public string Reason { get; private set; }
        public bool Changed { get; private set; }
        int width, height;

        public static bool Compatible(int width, int height, int actualWidth, int actualHeight,
            bool argb32, bool srgb, int samples, bool mipmaps) =>
            width > 0 && height > 0 && width == actualWidth && height == actualHeight &&
            argb32 && srgb && samples == 1 && !mipmaps;

        static void Select(IFlipTargets targets, FrameGate gate, EyeTextures textures, bool flipped)
        {
            var left = targets.Native(0, flipped);
            var right = targets.Native(1, flipped);
            if (left == IntPtr.Zero || right == IntPtr.Zero)
                throw new InvalidOperationException("missing native eye");
            textures.Set(gate, left, right);
        }

        public bool Prepare(string method, int w, int h, FrameGate gate, EyeTextures textures, IFlipTargets targets)
        {
            if (!gate.CanPrepare) throw new InvalidOperationException("eye submission still in flight");
            string request = (method ?? "").Trim();
            bool same = request == Requested && width == w && height == h;
            string reason = null;
            string effective = "Rows";
            if (string.Equals(request, "None", StringComparison.OrdinalIgnoreCase))
                effective = "None";
            else if (string.Equals(request, "Blit", StringComparison.OrdinalIgnoreCase))
            {
                // Latch failure until a mode or size change. Avoid retrying a
                // failed GPU allocation every frame. Successful pairs redraw every time.
                reason = same ? Reason : null;
                if (reason == null)
                {
                    try
                    {
                        reason = targets.BlitPair(w, h, -1, 1);
                        if (reason == null)
                        {
                            Select(targets, gate, textures, true);
                            effective = "Blit";
                        }
                    }
                    catch (Exception e) { reason = e.GetType().Name + ": " + e.Message; }
                }
            }
            else if (!string.Equals(request, "Rows", StringComparison.OrdinalIgnoreCase))
                reason = "unknown FlipMethod";

            if (effective != "Blit") Select(targets, gate, textures, false);
            Changed = !same || Effective != effective || Reason != reason;
            Requested = request;
            Effective = effective;
            Reason = reason;
            width = w;
            height = h;
            return effective == "Rows";
        }

        public void Reset()
        {
            Requested = Effective = Reason = null;
            Changed = false;
        }
    }
}
