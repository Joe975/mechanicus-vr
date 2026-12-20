using System;

namespace MechanicusVr.Core
{
    // Observe one notch until the next request or the response timeout.
    // Input.mouseScrollDelta is a per-frame signal. A uGUI scroll need
    // not change it, so measure the same content transform independently.
    internal sealed class PointerWheelProbe
    {
        public static float Delta(PointerEvent action, float units)
        {
            switch (action)
            {
                case PointerEvent.UiScrollUp: return units;
                case PointerEvent.UiScrollDown: return -units;
                case PointerEvent.WheelUp: return 1;
                case PointerEvent.WheelDown: return -1;
                default: throw new ArgumentOutOfRangeException("action");
            }
        }

        public readonly int Frame;
        public readonly float? Before;
        public float? After { get; private set; }
        public float Peak { get; private set; }
        public int Samples { get; private set; }
        public bool Interrupted { get; private set; }
        readonly float until;

        public PointerWheelProbe(int frame, float now, float timeout, float? position)
        {
            Frame = frame;
            until = now + timeout;
            Before = position;
        }

        public bool Sample(int frame, float now, bool valid, float wheel, float? position)
        {
            if (!valid || (Before.HasValue && !position.HasValue))
            {
                Interrupted = true;
                return true;
            }
            if (frame <= Frame) return false;
            Samples++;
            if (Math.Abs(wheel) > Math.Abs(Peak)) Peak = wheel;
            After = position;
            return now >= until;
        }

        public float? Motion => Interrupted ? null : After - Before;
    }
}
