using System;

namespace MechanicusVr.Core
{
    // World-space contacts, not cells inferred from a camera pivot. Instance IDs
    // are signed in Unity. Zero Unit means a hit on the Ground layer.
    internal readonly struct BoardHit
    {
        public readonly Vec3 Point;
        public readonly float Distance;
        public readonly int Collider, Unit, Layer;

        public BoardHit(Vec3 point, float distance, int collider, int unit, int layer = -1)
        {
            Point = point;
            Distance = distance;
            Collider = collider;
            Unit = unit;
            Layer = layer;
        }

        public bool Valid => Collider != 0 && Distance > 0 && !float.IsInfinity(Distance) &&
            BoardProjection.Finite(Point);

        public bool Matches(BoardHit other, float maxError)
        {
            if (!Valid || !other.Valid || Unit != other.Unit || (Unit == 0 && Collider != other.Collider))
                return false;
            // Several stairs may be part of one mesh. Identity alone is insufficient.
            return maxError >= 0 && !float.IsInfinity(maxError) && (Point - other.Point).Length <= maxError;
        }
    }

    // Physics does not order the intersections. Native component picking is separate
    // from ground picking and depends on the current skill. Do not assume the game
    // will ignore a second entity, even one behind a nearer ground hit.
    internal struct BoardHits
    {
        public BoardHit Candidate { get; private set; }
        public BoardHit Platform { get; private set; }
        public int FirstUnit { get; private set; }
        public int OtherUnit { get; private set; }
        BoardHit hatch;
        bool thirdUnit;
        public bool OnHatch => hatch.Valid && Nearest.Collider == hatch.Collider;

        // Still reject this pixel. Only a different, unambiguous ray may
        // replace it. Unity can return hits in any order, including repeats.
        public bool HatchBehind(int id) =>
            id != 0 && hatch.Valid && hatch.Unit != id && OtherUnit != 0 && !thirdUnit &&
            Nearest.Unit == id && hatch.Distance > Candidate.Distance;

        public bool SameHatch(BoardHit hand,int occupant,float tolerance) =>
            OnHatch && hand.Collider == hatch.Collider && hand.Matches(hatch,tolerance) &&
            !thirdUnit && (OtherUnit == 0 || FirstUnit == occupant || OtherUnit == occupant);

        // A single EmergePlatform can own both deep level geometry and invisible
        // navigation volumes. Only bypass that owner in verified input contexts.
        public static bool ThroughPlatform(string context) =>
            context == "GameContextBattleControlMe" ||
            context == EnemyTile.Attack;

        public void Add(BoardHit hit, bool platformScenery = false, bool nonTargetPlatform = false,
            bool scarabHatch = false)
        {
            if (!hit.Valid) return;
            if (hit.Unit != 0)
            {
                if (nonTargetPlatform)
                {
                    if (!Ignored.Valid || hit.Distance < Ignored.Distance) Ignored = hit;
                    return;
                }
                // An interactive platform can own walls and navigation blockers below
                // another bridge. These can occlude a ray, never supply a unit target.
                if (platformScenery)
                {
                    if (!Platform.Valid || hit.Distance < Platform.Distance) Platform = hit;
                    return;
                }
                if (scarabHatch && (!hatch.Valid || hit.Distance < hatch.Distance)) hatch = hit;
                if (FirstUnit == 0) FirstUnit = hit.Unit;
                else if (FirstUnit != hit.Unit)
                {
                    if (OtherUnit != 0 && OtherUnit != hit.Unit) thirdUnit = true;
                    OtherUnit = hit.Unit;
                }
            }
            if (!Candidate.Valid || hit.Distance < Candidate.Distance) Candidate = hit;
        }

        public BoardHit Ignored { get; private set; }
        public BoardHit Nearest => Rejection(false) == null ? Candidate : default;
        public BoardHit Native => Rejection(true) == null ? Candidate : default;

        public string Rejection(bool native)
        {
            if (!Candidate.Valid) return Platform.Valid ? "platform-only" : "no-target";
            if (Platform.Valid && Platform.Distance <= Candidate.Distance) return "platform-occluded";
            if (native && OtherUnit != 0) return "multiple-units";
            if (native && FirstUnit != Candidate.Unit) return "unit-behind-ground";
            return null;
        }
    }

    internal interface IBoardView
    {
        Vec3 Project(Vec3 world);
        BoardHit Native(int x, int bottomY);
    }

    internal static class BoardProjection
    {
        internal static bool Finite(Vec3 p) =>
            !float.IsNaN(p.X) && !float.IsInfinity(p.X) && !float.IsNaN(p.Y) && !float.IsInfinity(p.Y) &&
            !float.IsNaN(p.Z) && !float.IsInfinity(p.Z);

        // LaserMouse sends integral client coordinates. The observed Input.mousePosition
        // is (x, height - 1 - y), not a pixel centre offset by half a pixel.
        // VrSurface decides which desktop pixels the HUD owns. Apply the same veto
        // to virtual targeting and to the actual rounded native mouse position.
        public static BoardHit Target(IBoardView view, int width, int height, int x, int y,
            Func<int, int, bool> blocked = null)
        {
            if (!PointerCursor.Inside(x, y, width, height) || (blocked != null && blocked(x, y))) return default;
            return view.Native(x, height - 1 - y);
        }

        public static bool Pair(IBoardView view, int width, int height, BoardHit aim, float maxError,
            out int x, out int y, Func<int, int, bool> blocked = null)
        {
            x = y = -1;
            return aim.Valid && Pixel(view,width,height,aim.Point,out x,out y) &&
                aim.Matches(Target(view, width, height, x, y, blocked), maxError);
        }

        internal static bool Pixel(IBoardView view,int width,int height,Vec3 world,out int x,out int y)
        {
            x = y = -1;
            Vec3 pixel = view.Project(world);
            if (!Finite(pixel) || pixel.Z <= 0 || pixel.X < 0 || pixel.X >= width ||
                pixel.Y < 0 || pixel.Y >= height) return false;
            x = (int)Math.Floor(pixel.X + .5);
            y = height - 1 - (int)Math.Floor(pixel.Y + .5);
            return PointerCursor.Inside(x,y,width,height);
        }
    }
}
