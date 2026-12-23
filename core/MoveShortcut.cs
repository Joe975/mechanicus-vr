namespace MechanicusVr.Core
{
    // A/X may ask for the game's existing tick. It never authorises a click
    // on the terrain, an unrelated UI control or a guessed destination.
    internal struct MoveShortcut
    {
        public int Id, X, Y;
        public string Path;
        public bool Active => Id != 0;

        public static int Hand(string context, int owner, bool left, bool right)
        {
            if (context != ActionConfirm.Move || !(left || right)) return -1;
            return left && right ? owner : left ? 0 : 1;
        }

        // The tick's own label has a transparent border. A ray there stops at
        // the label without a target, but the player is pointing at the tick.
        public static bool FreeAim(string aim, bool hud, PanelPart reserved = PanelPart.None) =>
            (aim == null && reserved == PanelPart.Move) ||
            (!hud && (aim == null || aim == "table" || aim == "screen"));

        public static string Refusal(bool ready, bool pointerFree, bool aim) =>
            !ready ? "another input is active" : !pointerFree ? "previous click still in progress" :
            !aim ? "aimed at another control" : "no clear move tick";

        // While PointerDelivery is waiting for Unity to sample the cursor,
        // a replacement button at the same path cannot inherit the press.
        public bool Accept(string context, int count, int id, string path, int x, int y, bool topHit)
        {
            if (context != ActionConfirm.Move || count != 1 || id == 0 || !topHit ||
                !ActionConfirm.Allowed(context,path)) return false;
            if (Active) return Id == id && Path == path && X == x && Y == y;
            Id = id;
            Path = path;
            X = x;
            Y = y;
            return true;
        }
    }
}
