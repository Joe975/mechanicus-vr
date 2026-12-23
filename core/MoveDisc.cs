using System;

namespace MechanicusVr.Core
{
    // Logical pixels relative to a 720p tactical panel. Use this one circle for
    // both laser hit tests and the artwork. Never clip a control at a panel edge.
    internal readonly struct MoveDisc
    {
        public readonly MoveShortcut Tick;
        public readonly int Radius;
        public bool Visible => Radius > 0;

        public MoveDisc(MoveShortcut tick,int width,int height,float logicalRadius)
        {
            Tick = tick;
            Radius = 0;
            if (!tick.Active || !(logicalRadius > 0) || float.IsInfinity(logicalRadius)) return;
            int r = (int)Math.Round(logicalRadius * height / 720f);
            if (r > 0 && tick.X >= r && tick.Y >= r && tick.X < width-r && tick.Y < height-r)
                Radius = r;
        }

        public bool Hit(int x,int y,string target,bool occupied)
        {
            if (!Visible || occupied || (target != null && target != Tick.Path)) return false;
            float dx = x-Tick.X, dy = y-Tick.Y;
            return dx*dx + dy*dy <= Radius*Radius;
        }

        public bool Same(MoveDisc other) => Visible && Radius == other.Radius &&
            Tick.Id == other.Tick.Id && Tick.Path == other.Tick.Path &&
            Tick.X == other.Tick.X && Tick.Y == other.Tick.Y;
    }
}
