using System;

namespace MechanicusVr.Core
{
    // A null reason commits a complete stereo pair. Any other result tells the
    // caller to render BOTH eyes directly, including after a right-eye failure.
    internal interface IHdrGradePair
    {
        string Prepare();
        string GradeEye(int eye);
    }

    internal static class HdrGrading
    {
        internal const string StackHash = "E1D1E8C8F8B86694CD7DEBEAAFB9265883EBBC9E38AC4D90486CA83AABA50F36";
        // ColorGradingRenderer.CheckInternalLogLut in the pinned PPv2 DLL.
        internal const int LutSize = 33;

        internal static string Gate(int build, string mode, string effects)
        {
            if (!string.Equals(mode, "Grade", StringComparison.OrdinalIgnoreCase)) return "disabled or unknown mode";
            if (build != GameBuild.Steam14431362) return "unsupported game build";
            if (effects != "CameraOnly") return "requires CameraOnly";
            return null;
        }

        internal static bool PinnedStack(string hash) =>
            string.Equals(hash, StackHash, StringComparison.OrdinalIgnoreCase);

        internal static bool Fresh(int renderedFrame, int frame) =>
            renderedFrame >= 0 && renderedFrame == frame;

        internal static string CheckTexture(bool present, bool sameContext, bool created, bool validStorage)
        {
            if (!present) return "missing HDR LUT";
            if (!sameContext) return "LUT differs from current context";
            if (!created) return "LUT has no GPU storage";
            if (!validStorage) return "invalid LUT format or sampling";
            return null;
        }

        internal static string CheckLut(int width, int height, int depth, float inverseSize, float last,
            float postExposure)
        {
            if (width != LutSize || height != LutSize || depth != LutSize) return "wrong LUT dimensions";
            // PPv2 writes (1/N, N-1) as floats. This also rejects missing and NaN parameters.
            if (inverseSize != 1f / LutSize || last != LutSize - 1) return "invalid LUT parameters";
            if (!(postExposure > 0) || float.IsInfinity(postExposure)) return "invalid post exposure";
            return null;
        }

        internal static string TryPair(IHdrGradePair pair)
        {
            try
            {
                return pair.Prepare() ?? pair.GradeEye(0) ?? pair.GradeEye(1);
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }
    }
}
