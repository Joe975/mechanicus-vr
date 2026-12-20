using System;

namespace MechanicusVr.Core
{
    internal static class VisibilityPlan
    {
        internal static bool Fresh(int frame, int now, int before, int rendered) =>
            now == frame && before >= 0 && rendered > before;

        // Midpoint of each equal-count stratum in stable traversal order.
        internal static int Index(int i, int samples, int total)
        {
            if (i < 0 || i >= samples || samples > total) throw new ArgumentOutOfRangeException();
            return (int)((2L * i + 1) * total / (2L * samples));
        }

        // CPU clip space to normalized, top-left coordinates. Divide by row 2
        // after multiplying the world point. Avoid GPU RT flip conventions.
        internal static void Column(JsonLine view, int j, double x, double y, double w)
        {
            view.Num("m0" + j, (w + x) / 2).Num("m1" + j, (w - y) / 2).Num("m2" + j, w);
        }
    }
}
