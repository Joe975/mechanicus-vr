using MechanicusVr.Xr;

namespace MechanicusVr.Core
{
    // UIBtnNoosphere opens its own temporary context on pointer down. There
    // must be exactly one matching up. No additional pointer action is admitted.
    internal struct NoosphereHold
    {
        const string Play = "GameContextBattleControlMe";
        const string Inspect = Play + " GameContextBattleControlMeNoosphere";
        const string Button = "UI/Canvas/Shaker/Battle/UINoosphere/BtnNoosphere";
        string expected;
        internal string Source { get; private set; }
        internal int X { get; private set; }
        internal int Y { get; private set; }
        internal int Hand { get; private set; }

        internal void Begin(string source, string target, int hand, int x, int y)
        {
            this = default;
            if (target != Button || (source != Play + ":table" && source != Play + ":panel")) return;
            Source = source;
            expected = source == Play + ":table" ? Inspect + ":table" : Inspect + ":panel";
            Hand = hand;
            X = x;
            Y = y;
        }

        internal bool Keep(string current, HandSample hand, float release, bool posted, bool unityHeld)
        {
            return expected != null && current == expected && posted && unityHeld &&
                hand.Can(HandActions.Select) && hand.Select >= release && hand.Select <= 1;
        }
    }
}
