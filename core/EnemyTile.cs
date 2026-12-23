using System;

namespace MechanicusVr.Core
{
    internal enum TilePick { None, Direct, Surface }

    // The occupied cell is a candidate, never permission to send a click by itself.
    internal struct EnemyTile
    {
        internal const string Attack = "GameContextBattleControlSkill GameContextBattleSkillAttackSingleTarget";
        public static bool Eligible(string context, BoardHit hit) =>
            context == Attack && hit.Valid && hit.Unit == 0;

        public static bool Contains(Vec3 p, Vec3 min, Vec3 max, float elevationTolerance) =>
            BoardProjection.Finite(p) && BoardProjection.Finite(min) && BoardProjection.Finite(max) &&
            elevationTolerance >= 0 && !float.IsInfinity(elevationTolerance) &&
            min.X < p.X && p.X < max.X && min.Z < p.Z && p.Z < max.Z &&
            min.Y <= max.Y && p.Y >= min.Y-elevationTolerance && p.Y <= max.Y+elevationTolerance;

        int occupant;
        bool ambiguous;
        Vec3 pivot;
        public int Unit => ambiguous ? 0 : occupant;
        public Vec3 Pivot => pivot;

        // Turn order can contain repeat turns for the same unit. A second
        // living occupant, even a friendly one, makes the cell ambiguous.
        public void Add(int id, bool active, int hp, bool hostile, Vec3 point)
        {
            if (!active || hp <= 0 || id == 0) return;
            if (!hostile || !BoardProjection.Finite(point) || (occupant != 0 && occupant != id))
                ambiguous = true;
            occupant = id;
            pivot = point;
        }

        // An attack on a visible hostile concerns the actor, not the exact
        // face of its collider. Never relax the contact test for terrain.
        public TilePick Recover(string context,BoardHits hand,BoardHits native,float tolerance = 0)
        {
            if (context != Attack || Unit == 0 || !hand.Nearest.Valid) return TilePick.None;
            bool direct = hand.Nearest.Unit == Unit;
            if (!direct && !hand.OnHatch) return TilePick.None;
            if (native.Native.Unit == Unit) return direct ? TilePick.Direct : TilePick.Surface;
            if (native.HatchBehind(Unit) ||
                (hand.OnHatch && native.SameHatch(hand.Nearest,Unit,tolerance)) ||
                (direct && !native.Candidate.Valid && !native.Platform.Valid))
                return TilePick.Surface;
            return TilePick.None;
        }

        public BoardHit Project(IBoardView view, int width, int height, BoardHit sight,
            Func<int,int,bool> blocked, out int x, out int y, bool surface = false)
        {
            x = y = -1;
            if (Unit == 0 || !sight.Valid || sight.Unit != Unit ||
                !BoardProjection.Pixel(view,width,height,surface ? sight.Point : pivot,out x,out y)) return default;
            var hit = BoardProjection.Target(view,width,height,x,y,blocked);
            return hit.Valid && hit.Unit == Unit ? hit : default;
        }
    }
}
