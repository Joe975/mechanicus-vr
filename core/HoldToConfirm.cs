namespace MechanicusVr.Core
{
    internal enum HoldPrompt { None, Ready, Filling, Cancelled, Release, Complete }
    // A press that must be held on one target before it counts (End Turn, CONTROLS.md).
    // The hold must start on the target; leaving the target cancels it, and nothing fires again
    // until the button is released. Fires once per press.
    public class HoldToConfirm
    {
        public static bool Guards(string path, bool? isDelay)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var name = path.Replace("_","").Replace(" ","").ToLowerInvariant();
            // On a unit's last action the Delay control itself becomes End Turn.
            return name.Contains("endturn") || (name.Contains("btndelayturn") && isDelay != true);
        }

        public const float DefaultSeconds = .75f;
        public float HoldSeconds = DefaultSeconds;   // live setting
        float Duration => HoldSeconds >= 0 && !float.IsInfinity(HoldSeconds) ? HoldSeconds : DefaultSeconds;
        public float HeldFor { get; private set; }
        public bool Holding => armed && HeldFor > 0f;

        // 0..1 for the fill bar.
        public float Progress
        {
            get
            {
                if (fired) return 1f;
                if (!armed || Duration == 0) return 0f;
                float p = HeldFor / Duration;
                return p > 1f ? 1f : p;
            }
        }

        bool wasDown, armed, fired;
        float cancelledUntil;
        internal HoldPrompt Prompt { get; private set; }

        // Feedback belongs only to the guarded target. A button which becomes
        // Delay must lose the hold prompt on the same frame.
        internal bool Tick(bool down, bool onTarget, float dt, float now, float noticeSeconds)
        {
            bool cancelled = armed && !fired && !down && onTarget;
            bool fire = Update(down,onTarget,dt);
            if (cancelled) cancelledUntil = now + noticeSeconds;
            else if (!onTarget || down) cancelledUntil = 0;
            Prompt = !onTarget ? HoldPrompt.None :
                fired ? HoldPrompt.Complete :
                armed ? HoldPrompt.Filling :
                down ? HoldPrompt.Release :
                now < cancelledUntil ? HoldPrompt.Cancelled : HoldPrompt.Ready;
            return fire;
        }

        internal void Reset()
        {
            Update(false,false,0);
            cancelledUntil = 0;
            Prompt = HoldPrompt.None;
        }

        // down: the trigger this frame; onTarget: the laser is on the button; dt: unscaled seconds.
        public bool Update(bool down, bool onTarget, float dt)
        {
            if (!(dt > 0f) || float.IsInfinity(dt)) dt = 0f;
            if (!down)
            {
                wasDown = armed = fired = false;
                HeldFor = 0f;
                return false;
            }
            if (!wasDown)
            {
                wasDown = true;
                armed = onTarget;   // a press that starts elsewhere never counts
                HeldFor = 0f;
            }
            if (!armed || fired) return false;
            if (!onTarget)
            {
                armed = false;      // cancelled until release
                HeldFor = 0f;
                return false;
            }
            // The press frame counts as held; a zero hold fires on the press itself.
            HeldFor += dt;
            if (HeldFor < Duration) return false;
            if (HeldFor == 0f) HeldFor = float.Epsilon;
            fired = true;
            return true;
        }
    }
}
