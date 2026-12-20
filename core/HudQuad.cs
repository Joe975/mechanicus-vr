using System;
using System.Collections.Generic;

namespace MechanicusVr.Core
{
    // One UIHud subtree, its desktop crop (top left, exclusive right/bottom) and
    // the physical quad used by both eyes, test aiming and tracked hand rays.
    internal sealed class HudQuad
    {
        public readonly int Id, X, Y, Batch;
        public readonly Surface Face;
        public int Right => X + Face.W;
        public int Bottom => Y + Face.H;

        // Keep the check mark and its Opportunity line together. Health,
        // archive and enemy badges retain their calibrated height.
        internal static float MoveOffset(string root, float extra) =>
            root == "HUDMoveValidation(Clone)" || root == "HUDMoveOpportunity(Clone)" ? extra : 0f;

        public HudQuad(int id, int x, int y, int right, int bottom, float pivotX, float pivotY,
            Vec3 anchor, Vec3 head, float metresPerPixel, float lift, List<HudQuad> previous, int limit)
        {
            Id = id;
            X = x;
            Y = y;
            Vec3 d = anchor - head;
            if (!(d.Length > 0) || float.IsInfinity(d.Length) || !(metresPerPixel > 0) ||
                right <= x || bottom <= y) throw new ArgumentException("invalid anchor geometry");

            // Face the head midpoint once, preserving the native child offsets relative
            // to the projected root. The left and right cameras supply the disparity.
            var yaw = Quat.AxisAngle(Vec3.Up, (float)Math.Atan2(d.X, d.Z));
            var pitch = Quat.AxisAngle(Vec3.Right, (float)Math.Atan2(-d.Y, Math.Sqrt(d.X*d.X + d.Z*d.Z)));
            var rotation = (yaw * pitch).Normalized;
            var shift = new Vec3(((x + right)*.5f - pivotX) * metresPerPixel,
                (pivotY - (y + bottom)*.5f) * metresPerPixel + lift, 0);
            Face = new Surface(anchor + rotation * shift, rotation, (right-x)*metresPerPixel, right-x, bottom-y);
            if (float.IsNaN(Face.Center.Length) || float.IsInfinity(Face.Center.Length))
                throw new ArgumentException("nonfinite HUD position");

            // Never sample another label through a transparent part of this crop.
            // Reserve a texel between adjacent crops for bilinear filtering.
            for (int batch = 1; batch <= limit; batch++)
            {
                bool free = true;
                foreach (var p in previous)
                    if (p.Batch == batch && x <= p.Right && right >= p.X && y <= p.Bottom && bottom >= p.Y)
                    { free = false; break; }
                if (free) { Batch = batch; return; }
            }
            throw new InvalidOperationException("overlapping HUD exceeds capture limit");
        }

        public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;
        // Fail closed when the top native raycast belongs to a blocker, or
        // when a button moved outside the crop since the last complete capture.
        public bool CanPick(int x, int y, bool topHit, bool interactable) =>
            topHit && interactable && Contains(x,y);

        public Vec3 Pixel(int x, int y) => Face.Pixel(x-X, y-Y);
        public Vec3 Edge(int x, int y) => Face.At((x-X)/(float)Face.W, (Bottom-y)/(float)Face.H);
        public bool Hit(Vec3 origin, Vec3 direction, out int x, out int y, out Vec3 end)
        {
            if (!Face.Hit(origin, direction, out x, out y, out end)) return false;
            x += X;
            y += Y;
            return true;
        }

        public float V(int screenY, int height, bool flip) =>
            flip ? screenY/(float)height : 1f - screenY/(float)height;
    }

    // A second blend of the same pixels, never a second capture or hit target.
    internal readonly struct HudWarning
    {
        public readonly int Left, Top, Right, Bottom;
        public readonly bool Valid;
        public static bool Enabled(string context, string root, float opacity) =>
            opacity > 0 && opacity <= 1 && root == "Necron Entity UI(Clone)" &&
            context == "GameContextBattleControlMe GameContextBattleConfirmMove";

        public HudWarning(HudQuad owner, int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
            Valid = left < right && top < bottom && owner.Contains(left,top) && owner.Contains(right-1,bottom-1);
        }
    }

    internal interface IHudRenderer
    {
        int Batch { get; }
        bool Culled { get; set; }
    }

    internal static class HudIsolation
    {
        public static bool Allowed(int build, bool enabled, bool table, bool hud) =>
            enabled && table && hud && build == GameBuild.Steam14431362;

        // Batch -1 was already hidden, zero is the ordinary HUD, positive batches
        // hold labels. If Unity rebuilds a mask during Render, reject the split.
        public static void Render<T>(List<T> renderers, int batches, Action<int> render) where T : IHudRenderer
        {
            try
            {
                for (int batch = 0; batch <= batches; batch++)
                {
                    foreach (var item in renderers)
                    {
                        var r = item;
                        bool hide = r.Batch != batch;
                        if (r.Culled != hide) r.Culled = hide;
                    }
                    render(batch);
                    foreach (var r in renderers)
                        if (r.Culled != (r.Batch != batch))
                            throw new InvalidOperationException("HUD cull changed during capture");
                }
            }
            finally
            {
                foreach (var item in renderers)
                {
                    var r = item;
                    bool original = r.Batch < 0;
                    if (r.Culled != original) r.Culled = original;
                }
            }
        }
    }
}
