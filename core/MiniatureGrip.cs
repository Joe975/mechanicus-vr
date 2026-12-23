namespace MechanicusVr.Core
{
    // A grip is owned from the rising edge through release. A close
    // approach midway through a table drag can never start a pickup.
    internal struct MiniatureGrip
    {
        public int Unit, Actor, Hand;
        public bool Lifted;
        public static int Start(int grips, int fresh, bool free)
            => free && grips == fresh && (grips == 1 || grips == 2) ? grips-1 : -1;

        public static bool Uninterrupted(int hand, int grips, bool tracked, bool free, int current, int actor)
            => tracked && free && current != 0 && current == actor && (grips & ~(1<<hand)) == 0;

        public static bool Inside(Vec3 p, Vec3 min, Vec3 max) =>
            BoardProjection.Finite(p) && min.X < p.X && p.X < max.X && min.Z < p.Z && p.Z < max.Z;

        public static bool SamePixel(int x, int y, int previousX, int previousY)
            => x >= 0 && y >= 0 && x == previousX && y == previousY;
    }
}
