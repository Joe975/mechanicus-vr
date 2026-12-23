using System;

namespace MechanicusVr.Core
{
    // One billboard in LOCAL metres, shared by the eyes. A direction cue
    // lives at HUD depth. An on-board cue stays at the miniature's depth.
    internal struct TurnMarker
    {
        public Vec3 Center, Tip, Side;
        public bool Edge, Friendly;

        public static bool Eligible(bool active, int hp, string player) =>
            active && hp > 0 && !string.IsNullOrEmpty(player);

        // The game removes player input while an enemy acts. Keep following
        // the live turn on an existing table through that empty context.
        public static bool Allowed(bool table, string context) =>
            table && Surface.Table(context, Surface.Battle, alreadyTable:true) && !context.Contains("Deploy");

        public static bool Layout(Vec3 spot, bool friendly, Vec3 head, Quat face,
            EyeFov left, EyeFov right, float halfIpd, float hudDepth, float inset, float width,
            out TurnMarker marker)
        {
            marker = default;
            if (!left.Valid || !right.Valid || !(hudDepth > 0 && width > 0 && inset > 0 && inset <= 1))
                return false;
            var p = face.Inverse * (spot - head);
            if (!(p.Length > 0) || float.IsInfinity(p.Length)) return false;

            // Fit inside the shared part of the asymmetric eye frusta.
            float horizontal = p.X < 0 ? -Math.Max(left.AngleLeft,right.AngleLeft)
                                       : Math.Min(left.AngleRight,right.AngleRight);
            float vertical = p.Y < 0 ? -Math.Max(left.AngleDown,right.AngleDown)
                                     : Math.Min(left.AngleUp,right.AngleUp);
            float w = (float)Math.Tan(horizontal) * inset - width;
            float h = (float)Math.Tan(vertical) * inset - width;
            if (!(w * hudDepth > halfIpd && h > 0)) return false;
            bool edge = p.Z <= 0 || Math.Abs(p.X)+halfIpd > w*p.Z || Math.Abs(p.Y) > h*p.Z;
            var direction = -Vec3.Up;
            if (edge)
            {
                // Points behind the viewer must not reverse left and right.
                direction = new Vec3(p.X,p.Y,0).Normalized;
                if (direction.Length == 0) direction = Vec3.Right;
                float ratio = Math.Max(Math.Abs(direction.X)/(w*hudDepth-halfIpd),
                                       Math.Abs(direction.Y)/(h*hudDepth));
                p = Vec3.Forward*hudDepth + direction/ratio;
            }
            float radius = width * p.Z * .5f;
            marker = new TurnMarker {
                Center = head + face*p, Tip = face*direction*radius,
                Side = face*Vec3.Cross(direction,Vec3.Forward)*radius,
                Edge = edge, Friendly = friendly
            };
            return true;
        }
    }
}
