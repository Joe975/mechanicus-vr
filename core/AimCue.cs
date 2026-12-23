using MechanicusVr.Xr;

namespace MechanicusVr.Core
{
    // A snap identifies the pointer's destination. Only the game can tell
    // the player whether an attack from this position is legal.
    internal readonly struct AimCue
    {
        public readonly string Label;
        public readonly bool Snapped;
        public readonly HoldPrompt Hold;
        public readonly float Fill;
        public bool Visible => Label != null || Snapped;

        AimCue(string label,bool snapped,HoldPrompt hold = HoldPrompt.None,float fill = 0)
        {
            Label = label; Snapped = snapped; Hold = hold; Fill = fill;
        }

        public static AimCue Text(string label) => new AimCue(label,false);

        public static AimCue EndTurn(HoldToConfirm guard)
        {
            switch (guard.Prompt)
            {
                case HoldPrompt.Ready: return new AimCue("Hold to end turn",false,guard.Prompt);
                case HoldPrompt.Filling: return new AimCue("Release to cancel",false,guard.Prompt,guard.Progress);
                case HoldPrompt.Cancelled: return new AimCue("Cancelled",false,guard.Prompt);
                case HoldPrompt.Release: return new AimCue("Release trigger",false,guard.Prompt);
                case HoldPrompt.Complete: return new AimCue("Hold complete",false,guard.Prompt,1);
                default: return default;
            }
        }

        // The same hold with a finger on the key.
        public static AimCue EndTurnPush(HoldToConfirm guard) => guard.Prompt == HoldPrompt.Filling
            ? new AimCue("Lift to cancel",false,guard.Prompt,guard.Progress)
            : guard.Prompt == HoldPrompt.Cancelled || guard.Prompt == HoldPrompt.Complete ? EndTurn(guard) : default;

        public static bool Applies(string context,string target)
        {
            bool board = target == "table" || target == "screen";
            if (context == ActionConfirm.Move) return board || ActionConfirm.Allowed(context,target);
            return board && ActionConfirm.Allowed(context,target);
        }

        public static AimCue For(string context, string target, int unit, bool tickReady,
            int hand, string profile, HandSample input)
        {
            if (!input.Active || !input.AimValid || (hand != 0 && hand != 1)) return default;
            bool move = context == ActionConfirm.Move;
            if (!Applies(context,target)) return default;

            bool snapped = context == EnemyTile.Attack && unit != 0;
            bool known = profile == XrBindings.Touch || profile == XrBindings.Index;
            bool leftTouch = profile == XrBindings.Touch && hand == 0;
            bool confirm = known && move && tickReady && input.Can(HandActions.Confirm);
            bool cancel = known && input.Can(HandActions.Back);
            string label = null;
            if (confirm && cancel) label = leftTouch ? "X Confirm   Y Cancel" : "A Confirm   B Cancel";
            else if (confirm) label = leftTouch ? "X Confirm" : "A Confirm";
            else if (cancel) label = leftTouch ? "Y Cancel" : "B Cancel";
            return new AimCue(label,snapped);
        }

        // Centre on the actual spot, in one plane shared by both eyes.
        // A constant projected width keeps the lettering readable across zoom.
        public static bool Layout(Vec3 spot,Vec3 head,Quat rotation,float width,out Surface face)
        {
            face = default;
            float depth = Vec3.Dot(spot-head,rotation*Vec3.Forward);
            float size = depth*width;
            if (!(depth > 0 && width > 0 && size > 0) || float.IsInfinity(size)) return false;
            face = new Surface(spot,rotation,size,240,160);
            return true;
        }
    }
}
