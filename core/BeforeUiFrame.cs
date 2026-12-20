namespace MechanicusVr.Core
{
    // A diagnostic must see a complete native world, then the first UI
    // camera in that frame. Never substitute the desktop of another frame.
    internal sealed class BeforeUiFrame
    {
        readonly int frame;
        bool world, attempted;
        public BeforeUiFrame(int requestedFrame) { frame = requestedFrame; }
        public void World(int current) { if (current == frame) world = true; }
        public bool FirstUi(int current)
        {
            if (attempted) return false;
            attempted = true;
            return world && frame == current;
        }
        public bool Matches(int current) => current == frame;
    }
}
