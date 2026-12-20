namespace MechanicusVr.Core
{
    // One deliberate board action through a temporarily hidden visor. Never bypass
    // a native desktop control under the projected board pixel.
    public sealed class ClearAim
    {
        public bool Hidden { get; private set; }
        bool selecting;

        public void Reset() { Hidden = selecting = false; }

        public void Update(bool enabled, string context, bool toggle, bool down)
        {
            if (!enabled || string.IsNullOrEmpty(context) ||
                !(context.Contains("GameContextBattleDeploy") ||
                  context.Contains("GameContextBattleControlMe") ||
                  context.Contains("GameContextBattleControlSkill")) ||
                context.Contains("Tutorial") || context.Contains("Confirm") ||
                context.Contains("Dialog") || context.Contains("Pause"))
            {
                Reset();
                return;
            }
            if (selecting && !down) Reset();
            else if (toggle && !down) Hidden = !Hidden;
            selecting = Hidden && down;
        }
    }
}
