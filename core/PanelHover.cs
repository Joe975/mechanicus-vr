namespace MechanicusVr.Core
{
    // Both rays may be on the same panel, but the game only has one hover.
    // Start a new sample whenever the owner moves or pointer delivery is busy.
    internal sealed class PanelHover
    {
        int lx, ly, rx, ry, hand;
        string screen;

        public void Reset() => screen = null;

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
