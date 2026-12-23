using System;

namespace MechanicusVr.Core
{
    internal static class CohortFit
    {
        // Native screen pixels, top-left origin. Keep the card off the
        // hovered icon so moving it cannot steal a press or end hover.
        public static GuideRect Fit(GuideRect card,GuideRect item,int width,int height,float gap)
        {
            if (!(card.W > 0 && card.H > 0 && item.W > 0 && item.H > 0 &&
                gap >= 0 && card.W+2*gap <= width && card.H+2*gap <= height))
                return card;
            float x = card.X, y = card.Y;
            if (x < gap || x+card.W > width-gap)
            {
                float left = item.X-gap-card.W;
                float right = item.X+item.W+gap;
                if (x+card.W > width-gap && left >= gap) x = left;
                else if (right+card.W <= width-gap) x = right;
                else if (left >= gap) x = left;
                else return card;
            }
            y = Math.Max(gap,Math.Min(y,height-gap-card.H));
            if (x < item.X+item.W && x+card.W > item.X && y < item.Y+item.H && y+card.H > item.Y)
                return card;
            return new GuideRect(x,y,card.W,card.H);
        }
    }
}
