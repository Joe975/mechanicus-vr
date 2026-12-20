using System;
using MechanicusVr.Xr;

namespace MechanicusVr.Core
{
    internal struct EdgeAim
    {
        public string Context;
        public int Hand, Width, Height;
        public bool Ready, Floor, Visible, Hud;
        public Vec3 Direction, LocalHit, WorldHit, Pixel;
        public float Distance;
    }

    // Only emits a hover request. A stationary pose at entry (also the
    // virtual driver's resting pose) must never start or restart movement.
    internal sealed class TableEdgePan
    {
        public float Dwell = .32f, MotionDegrees = 3, DriftMetres = .035f, ReachMetres = 2;
        public float MaxUpDegrees = 20, MaxDownDegrees = 65, Stall = .5f, Limit = 2.5f;
        public float ProgressPixels = 3, Inset = 4, Margin = 48, VerticalLane = 206f / 1280;
        // A stalled pan can leave the tile just inside the edge-scroll
        // band. Do not hand it back to normal hover until aimed inward.
        bool parked;
        public bool AllowFloorHover(int x, int y, int width, int height)
        {
            if (x >= Margin && y >= Margin && x < width - Margin && y < height - Margin)
                parked = false;
            return !parked;
        }

        public bool Pending => waiting;
        public bool Driving { get; private set; }
        public int X { get; private set; }
        public int Y { get; private set; }
        public Vec3 World { get; private set; }
        public string Stop { get; private set; }

        static bool Free(HandSample h, float press, float stickZone) =>
            !h.Active || (h.Select < press && h.Confirm < press && h.Squeeze < press &&
                h.Back < press && h.StickClick < press &&
                h.StickX*h.StickX + h.StickY*h.StickY <= stickZone*stickZone);

        public static bool Available(HandSample owner, HandSample other, float press, float stickZone) =>
            owner.Active && owner.AimValid && Free(owner, press, stickZone) && Free(other, press, stickZone);

        public static bool InEye(Vec3 p) => p.Z > 0 && p.X >= 0 && p.X < 1 && p.Y >= 0 && p.Y < 1;

        bool tracking, waiting;
        string context;
        int hand, width, height;
        Vec3 reference, anchor;
        float last, referenceAt, moved, since, progressAt, best;

        public void Reset(string reason = "reset")
        {
            if (Driving) parked = true;
            Stop = reason;
            tracking = waiting = Driving = false;
            moved = float.NegativeInfinity;
        }

        bool StopNow(string reason)
        {
            Reset(reason);
            return false;
        }

        static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n);

        public bool Update(EdgeAim a, float now)
        {
            if (!a.Ready || a.Hud || (a.Context != "GameContextBattleDeploy:table" &&
                             a.Context != "GameContextBattleControlMe:table"))
                return StopNow("blocked");
            if (!(a.Width > 2 * Margin && a.Height > 2 * Margin && Margin > Inset) ||
                !Finite(now) || !Finite(a.Direction.Length) || !(a.Direction.Length > 0))
                return StopNow("invalid");
            var direction = a.Direction.Normalized;
            if (!tracking || hand != a.Hand || context != a.Context || width != a.Width ||
                height != a.Height || now < last || now - last > Stall)
            {
                Reset("armed");
                tracking = true;
                hand = a.Hand;
                context = a.Context;
                width = a.Width;
                height = a.Height;
                reference = direction;
                last = referenceAt = now;
                return false;
            }
            last = now;

            const double rad = Math.PI / 180;
            if (Vec3.Dot(reference, direction) < Math.Cos(MotionDegrees * rad))
            {
                reference = direction;
                moved = referenceAt = now;
            }
            else if (now - referenceAt >= Stall)
            {
                // Slow drift over many seconds is not a fresh aim gesture.
                reference = direction;
                referenceAt = now;
            }
            var p = a.Pixel;
            if (!a.Floor || !a.Visible || !(a.Distance > 0 && a.Distance <= ReachMetres) ||
                !(direction.Z > 0 && direction.Y <= Math.Sin(MaxUpDegrees * rad) &&
                  direction.Y >= -Math.Sin(MaxDownDegrees * rad)) || !(p.Z > 0) ||
                !Finite(p.X) || !Finite(p.Y) || !Finite(a.LocalHit.Length) || !Finite(a.WorldHit.Length))
            {
                if (Driving) return StopNow("lost target");
                waiting = false;
                return false;
            }

            if (!Driving)
            {
                if (p.X >= 0 && p.X < width && p.Y >= 0 && p.Y < height)
                {
                    waiting = false;
                    return false;
                }
                if (!waiting || (a.LocalHit - anchor).Length > DriftMetres)
                {
                    if (now - moved > Stall)
                    {
                        waiting = false;
                        return false;
                    }
                    waiting = true;
                    since = now;
                    anchor = a.LocalHit;
                    return false;
                }
                if (now - since < Dwell) return false;
                World = a.WorldHit;
                Driving = true;
                since = progressAt = now;
                best = float.PositiveInfinity;
                Stop = null;
            }

            // Once moving, Pixel is the changing desktop projection of World,
            // never the controller's changing hit. Hand jitter isn't progress.
            if ((a.LocalHit - anchor).Length > DriftMetres) return StopNow("aim moved");
            float left = Margin - p.X, right = p.X - (width - 1 - Margin);
            float top = Margin - p.Y, bottom = p.Y - (height - 1 - Margin);
            float dx = Math.Max(left, right), dy = Math.Max(top, bottom);
            float remaining = Math.Max(0, dx) + Math.Max(0, dy);
            if (remaining <= 0) return StopNow("inside");
            if (now - since >= Limit) return StopNow("limit");
            if (best - remaining >= ProgressPixels)
            {
                best = remaining;
                progressAt = now;
            }
            if (now - progressAt >= Stall) return StopNow("stalled");

            // A single edge, never a corner. The vertical lane corresponds
            // to the observed top hover (206,4) on the 1280x720 client.
            int inset = (int)Inset;
            X = dx > dy ? (left > right ? inset : width - 1 - inset) :
                (int)Math.Round(Tabletop.Clamp(width * VerticalLane, Margin, width - 1 - Margin));
            Y = dx > dy ? height / 2 : (top > bottom ? inset : height - 1 - inset);
            return true;
        }
    }
}
