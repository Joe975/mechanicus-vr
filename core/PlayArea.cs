using System;
using System.Collections.Generic;

namespace MechanicusVr.Core
{
    // Ground in world XZ plus short spans over obstacles. Do not admit all
    // the empty space inside the room's bounding box on a narrow bridge.
    internal sealed class PlayArea
    {
        internal struct Tile
        {
            public float Left, Right, Back, Front;
        }

        readonly List<Tile> tiles = new List<Tile>();
        readonly List<Tile> spans = new List<Tile>();
        public int Count => tiles.Count;
        public float Margin = .5f;
        float obstacleWidth = 4;
        bool changed;
        public float ObstacleWidth
        {
            get => obstacleWidth;
            set { if (value != obstacleWidth) { obstacleWidth = value; changed = true; } }
        }

        public void Add(bool walkable, float left, float right, float back, float front)
        {
            if (!walkable || !(left < right && back < front) ||
                float.IsInfinity(right - left) || float.IsInfinity(front - back)) return;
            tiles.Add(new Tile { Left = left, Right = right, Back = back, Front = front });
            changed = true;
        }

        // Only span gaps bounded by real floor in the same row or column.
        // Never extend another span. Build once per grid or setting change.
        void JoinRows(bool across)
        {
            tiles.Sort((a,b) => {
                int row = across ? a.Back.CompareTo(b.Back) : a.Left.CompareTo(b.Left);
                if (row != 0) return row;
                return across ? a.Left.CompareTo(b.Left) : a.Back.CompareTo(b.Back);
            });
            for (int i = 1; i < tiles.Count; i++)
            {
                var a = tiles[i-1];
                var b = tiles[i];
                if (across && a.Back == b.Back && a.Right < b.Left && b.Left-a.Right <= obstacleWidth)
                    spans.Add(new Tile { Left=a.Right, Right=b.Left, Back=a.Back, Front=Math.Min(a.Front,b.Front) });
                if (!across && a.Left == b.Left && a.Front < b.Back && b.Back-a.Front <= obstacleWidth)
                    spans.Add(new Tile { Left=a.Left, Right=Math.Min(a.Right,b.Right), Back=a.Front, Front=b.Back });
            }
        }

        void RefreshSpans()
        {
            if (changed)
            {
                spans.Clear();
                if (obstacleWidth > 0) { JoinRows(true); JoinRows(false); }
                changed = false;
            }
        }

        // Test observer gets copies of the exact rectangles used by Nearest.
        internal IEnumerable<Tile> Bounds()
        {
            RefreshSpans();
            foreach (var t in tiles) yield return t;
            foreach (var t in spans) yield return t;
        }

        // Return a horizontal correction from point to the closest padded tile.
        Vec3 Nearest(Vec3 point)
        {
            float best = float.PositiveInfinity;
            Vec3 result = Vec3.Zero;
            RefreshSpans();
            for (int i = 0; i < tiles.Count + spans.Count; i++)
            {
                var t = i < tiles.Count ? tiles[i] : spans[i-tiles.Count];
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
