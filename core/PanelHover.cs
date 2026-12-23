namespace MechanicusVr.Core
{
    // Both rays may be on the same panel, but the game only has one hover.
    // Start a new sample whenever the owner moves or pointer delivery is busy.
    internal sealed class PanelHover
    {
        int lx, ly, rx, ry, hand;
        string screen;

        public void Reset() => screen = null;

        // Tactical overview is a panel, but still controls the battle.
        public static bool Automatic(bool table, string context) =>
            !table && !Surface.Table(context, Surface.Battle);

        public static int Choose(int owner, bool held, bool automatic, Ray current, Ray other)
        {
            // On simultaneous presses prefer the current ray if both hit.
            // Otherwise repeated two-trigger taps flip the pointer each time.
            if (held || !other.Hit || (current.Hit && current.Pressed)) return owner;
            return other.Pressed || (automatic && !current.Hit) ? 1-owner : owner;
        }

        internal struct Ray
        {
            public readonly bool Hit, Pressed;

            public Ray(bool hit, bool pressed)
            {
                Hit = hit;
                Pressed = pressed;
            }
        }

        public bool Transfer(bool free,string context,int owner,int leftX,int leftY,int rightX,int rightY,
            float distance,float tolerance)
        {
            if (!free || string.IsNullOrEmpty(context) || !(distance > tolerance && tolerance >= 0))
            {
                Reset();
                return false;
            }
            if (screen == context && owner == hand)
            {
                float dx = leftX-lx, dy = leftY-ly, ux = rightX-rx, uy = rightY-ry;
                float left = dx*dx + dy*dy, right = ux*ux + uy*uy;
                if ((owner == 0 ? left : right) <= tolerance*tolerance)
                {
                    if ((owner == 0 ? right : left) < distance*distance) return false;
                    Reset();
                    return true;
                }
            }
            lx = leftX;
            ly = leftY;
            rx = rightX;
            ry = rightY;
            hand = owner;
            screen = context;
            return false;
        }
    }
}
