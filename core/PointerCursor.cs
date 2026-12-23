namespace MechanicusVr.Core
{
    // Desktop coordinates may be negative. Save the position only on acquiring
    // the cursor. Never restore it over a manual move or to a different window.
    public sealed class PointerCursor
    {
        bool owned;
        public bool Owned => owned;
        int savedX, savedY, lastX, lastY;

        public void Moved(int beforeX, int beforeY, int screenX, int screenY)
        {
            if (!owned) { savedX = beforeX; savedY = beforeY; }
            owned = true;
            lastX = screenX;
            lastY = screenY;
        }

        public void Forget() { owned = false; }

        // A failed move leaves the previous delivered pixel in the normal
        // mouse record. Keep the attempted client pixel separate. No desktop
        // coordinates or input retries are needed to classify a miss.
        internal static JsonLine Miss(int x, int y, bool own, bool set, bool read, bool unchanged) =>
            new JsonLine().Str("operation", own ? "aim" : "park").Int("x", x).Int("y", y)
                .Bool("set", set).Str("readback", !read ? "unavailable" : unchanged ? "previous" : "different");

        public static bool Inside(int x, int y, int width, int height) =>
            x >= 0 && y >= 0 && x < width && y < height;

        public static bool Interior(int x, int y, int width, int height, int margin) =>
            margin >= 0 && x >= margin && y >= margin && x < width - margin && y < height - margin;

        public bool Park(int currentX, int currentY, int left, int top, int width, int height,
            int margin, bool initial, out int x, out int y)
        {
            x = width / 2;
            y = height / 2;
            bool restore = owned;
            owned = false;
            if (restore && (currentX != lastX || currentY != lastY)) return false;
            if (!restore && !initial) return false;

            int cx = (restore ? savedX : currentX) - left;
            int cy = (restore ? savedY : currentY) - top;
            if (Interior(cx, cy, width, height, margin))
            {
                if (!restore) return false;
                x = cx;
                y = cy;
            }
            return x != currentX - left || y != currentY - top;
        }

        // WM_MOUSEWHEEL uses a signed delta in the high word of wParam.
        public static int WheelParam(bool positive, bool held) =>
            ((positive ? 120 : -120) << 16) | (held ? 1 : 0);
    }
}
