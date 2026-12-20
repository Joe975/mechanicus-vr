using System;

namespace MechanicusVr.Core
{
    internal enum PanelFormat { ReadPixels, RGBA32, BGRA32 }

    internal interface IPanelReader
    {
        string Candidate(PanelFormat format, bool validate);
        void Original();
    }

    // Fail back to the complete RGB24 frame on the same call. A refusal is
    // sticky until a mode change, resize or fresh visit to the panel.
    internal sealed class PanelReadback
    {
        public string Request { get; private set; }
        public PanelFormat Effective { get; private set; }
        public string Refusal { get; private set; }
        public bool Changed { get; private set; }
        int width, height;

        public void Reset() => Request = null;

        public void Capture(IPanelReader reader, string setting, int w, int h)
        {
            string request = (setting ?? "").Trim();
            Changed = request != Request || w != width || h != height;
            if (Changed)
            {
                Request = request;
                width = w;
                height = h;
                Refusal = null;
                Effective = PanelFormat.ReadPixels;
                if (string.Equals(request, "RGBA32", StringComparison.OrdinalIgnoreCase))
                    Effective = PanelFormat.RGBA32;
                else if (string.Equals(request, "BGRA32", StringComparison.OrdinalIgnoreCase))
                    Effective = PanelFormat.BGRA32;
                else if (!string.Equals(request, "ReadPixels", StringComparison.OrdinalIgnoreCase))
                    Refusal = "unknown capture method";
            }

            if (Effective != PanelFormat.ReadPixels)
            {
                string reason;
                try { reason = reader.Candidate(Effective, Changed); }
                catch (Exception e) { reason = e.GetType().Name + ": " + e.Message; }
                if (reason != null) Fallback(reader, reason);
                return;
            }
            reader.Original();
        }

        public void Fallback(IPanelReader reader, string reason)
        {
            Effective = PanelFormat.ReadPixels;
            Changed = true;
            Refusal = reason;
            reader.Original();
        }

        // Exact, ordered comparison in Texture2D raw memory. Alpha may be
        // arbitrary on the swapchain. The panel-only material must ignore it.
        public static bool Matches(byte[] rgb, byte[] pixels, PanelFormat format, int w, int h)
        {
            if (rgb == null || pixels == null || w <= 0 || h <= 0 ||
                (format != PanelFormat.RGBA32 && format != PanelFormat.BGRA32) ||
                rgb.Length != (long)w*h*3 || pixels.Length != (long)w*h*4) return false;
            int r = format == PanelFormat.BGRA32 ? 2 : 0;
            for (int i = 0, j = 0; i < rgb.Length; i += 3, j += 4)
                if (rgb[i] != pixels[j+r] || rgb[i+1] != pixels[j+1] || rgb[i+2] != pixels[j+2-r])
                    return false;
            return true;
        }

        // Bottom row red/green, top row blue/white. Transparent, partial and
        // opaque texels must all render as solid colours over the cleared target.
        public static byte[] Pattern(PanelFormat format) => format == PanelFormat.BGRA32
            ? new byte[] { 0,0,255,0, 0,255,0,127, 255,0,0,255, 255,255,255,0 } // mod-authored BGRA probe
            : new byte[] { 255,0,0,0, 0,255,0,127, 0,0,255,255, 255,255,255,0 }; // mod-authored RGBA probe

        public static bool Opaque(byte[] rgb) => Matches(rgb, Pattern(PanelFormat.RGBA32), PanelFormat.RGBA32, 2, 2);
    }
}
