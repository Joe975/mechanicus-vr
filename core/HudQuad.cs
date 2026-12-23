using System;
using System.Collections.Generic;

namespace MechanicusVr.Core
{
    // One UIHud subtree, its desktop crop (top left, exclusive right/bottom) and
    // the physical quad used by both eyes, test aiming and tracked hand rays.
    internal sealed class HudQuad
    {
        public readonly int Id, X, Y, Batch;
        public Surface Face { get; private set; }
        public PanelPart Part { get; private set; }
        // Members of a group share its pose and saved place. One of them, the
        // lead, carries the group's only handle.
        PanelPart group;
        public PanelPart Group => group == PanelPart.None ? Part : group;
        public bool Lead { get; private set; } = true;
        Vec3? foot;
        // The handle hangs this many metres below the shared origin, before scale. The
        // game slides the bar off between turns, and the handle must not go with it.
        public void Join(PanelPart key, bool lead, float? handle)
        {
            group = key;
            Lead = lead;
            foot = handle.HasValue ? Pose.Position - Pose.Rotation*Vec3.Up*(handle.Value*Pose.Scale) : (Vec3?)null;
        }
        // Empty space inside these compact confirmation controls is never a board target.
        public bool Reserved => Part == PanelPart.EndTurn || Part == PanelPart.Move;
        // The console's plate is solid between its keys. The rest of its picture is
        // the details card above them, which must not block a button behind it.
        public bool Stops(bool onPlate) => Reserved || (onPlate && Part == PanelPart.Console);
        public PanelPose Pose { get; private set; }
        public Surface Tab(float width)
        {
            // The Pause gear is immediately above Noosphere and the
            // objective list immediately below it. Keep the damage handle
            // clear of the steep ray that just raised its preview too.
            if (Part == PanelPart.Noosphere || Part == PanelPart.Details)
                return new Surface(Face.At(0,.5f) - Face.Rotation*Vec3.Right*(width/2),
                    Face.Rotation,width,120,40);
            // Below the bottom bar. Its top moves as description cards open.
            if (foot.HasValue)
                return new Surface(foot.Value - Face.Rotation*Vec3.Up*(width/6),Face.Rotation,width,120,40);
            bool below = TabBelow;
            var edge = Face.At(.5f,below ? 0 : 1);
            return new Surface(edge + Face.Rotation*Vec3.Up*(below ? -width/6 : width/6),Face.Rotation,width,120,40);
        }
        // Capture replaces every quad after the hands are read. Two nulls are
        // both the reset control.
        public static bool SamePanel(HudQuad a, HudQuad b) =>
            a == null || b == null ? a == b : a.Group == b.Group && a.Part != PanelPart.None;
        public bool TabBelow => foot.HasValue || Part == PanelPart.Roster || Part == PanelPart.Resources ||
            Part == PanelPart.Objectives || Part == PanelPart.Dialogue;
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

            Batch = Allocate(previous,limit);
        }

        // The reference pixel stays put even as a tooltip grows the captured rectangle.
        public HudQuad(int id, int x, int y, int right, int bottom, PanelPart part,
            float referenceX, float referenceY, PanelPose pose, float pixel, List<HudQuad> previous, int limit)
        {
            Id = id;
            X = x;
            Y = y;
            Pose = pose;
            Part = part;
            if (!pose.Valid || !(pixel > 0) || right <= x || bottom <= y)
                throw new ArgumentException("invalid panel geometry");
            var offset = new Vec3((x+right)*.5f-referenceX,referenceY-(y+bottom)*.5f,0);
            Face = new Surface(pose.Position + pose.Rotation * (offset * (pixel*pose.Scale)),
                pose.Rotation,(right-x)*pixel*pose.Scale,right-x,bottom-y);
            Batch = Allocate(previous,limit);
        }

        public PanelPose DetailPose(float lift) =>
            new PanelPose(Face.Center + Face.Rotation*Vec3.Up*lift,Face.Rotation);

        public void PlaceDetails(PanelPose pose)
        {
            Face = new Surface(pose.Position,pose.Rotation,Face.Width*pose.Scale,Face.W,Face.H);
            Part = PanelPart.Details;
            Pose = pose;
        }

        public void PlaceMove(PanelPose initial, PanelPose pose, bool handle)
        {
            var old = new PanelPose(Face.Center,Face.Rotation);
            var next = old.RelativeTo(initial).Into(pose);
            Face = new Surface(next.Position,next.Rotation,Face.Width*next.Scale,Face.W,Face.H);
            if (handle) { Part = PanelPart.Move; Pose = pose; }
        }

        int Allocate(List<HudQuad> previous, int limit)
        {
            // Never sample another label through a transparent part of this crop.
            // Reserve a texel between adjacent crops for bilinear filtering.
            for (int batch = 1; batch <= limit; batch++)
            {
                bool free = true;
                foreach (var p in previous)
                    if (p.Batch == batch && X <= p.Right && Right >= p.X && Y <= p.Bottom && Bottom >= p.Y)
                    { free = false; break; }
                if (free) return batch;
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

        // Shown in no batch, and visible again afterwards.
        public const int Never = int.MaxValue;

        // A dimmer or fade made to cover a monitor is a dark slab on a panel
        // standing in the room. Its clicks don't depend on being drawn.
        public static bool Backdrop(float left,float top,float right,float bottom,int width,int height,float share)
        {
            if (!(share > 0) || width <= 0 || height <= 0) return false;
            float w = Math.Min(right,width)-Math.Max(left,0), h = Math.Min(bottom,height)-Math.Max(top,0);
            return w >= width*share && h >= height*share;
        }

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
