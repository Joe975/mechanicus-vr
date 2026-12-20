using System;
using System.Collections.Generic;

namespace MechanicusVr.Core
{
    // Union of walkable tile footprints in world XZ. The camera can move over
    // a bridge without admitting all the empty space inside the room's AABB.
    internal sealed class PlayArea
    {
        struct Tile
        {
            public float Left, Right, Back, Front;
        }

        readonly List<Tile> tiles = new List<Tile>();
        public int Count => tiles.Count;
        public float Margin = .5f;

        public void Add(bool walkable, float left, float right, float back, float front)
        {
            if (!walkable || !(left < right && back < front) ||
                float.IsInfinity(right - left) || float.IsInfinity(front - back)) return;
            tiles.Add(new Tile { Left = left, Right = right, Back = back, Front = front });
        }

        // Return a horizontal correction from point to the closest padded tile.
        Vec3 Nearest(Vec3 point)
        {
            float best = float.PositiveInfinity;
            Vec3 result = Vec3.Zero;
            foreach (var t in tiles)
            {
                float x = Tabletop.Clamp(point.X, t.Left - Margin, t.Right + Margin) - point.X;
                float z = Tabletop.Clamp(point.Z, t.Back - Margin, t.Front + Margin) - point.Z;
                float d = x*x + z*z;
                if (d == 0) return Vec3.Zero;
                if (d >= best) continue;
                best = d;
                result = new Vec3(x, 0, z);
            }
            return result;
        }

        public Vec3 Correction(Vec3 before, Vec3 wanted)
        {
            if (before.X == wanted.X && before.Z == wanted.Z) return Vec3.Zero;
            // While the room loads, hold horizontal input without queuing it.
            if (Count == 0) return new Vec3(before.X - wanted.X, 0, before.Z - wanted.Z);
            var delta = Nearest(wanted);
            float distance = delta.Length;
            if (distance == 0) return Vec3.Zero;

            // A native pivot may start in a gap. Permit travel back in without a
            // first-frame jump, but never grow the distance to walkable ground.
            float outside = Nearest(before).Length;
            return distance <= outside ? Vec3.Zero : delta * ((distance - outside) / distance);
        }
    }
}
