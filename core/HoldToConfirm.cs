namespace MechanicusVr.Core
{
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

        public float HoldSeconds = 0.75f;   // live setting
        public float HeldFor { get; private set; }
        public bool Holding => armed && HeldFor > 0f;

        // 0..1 for the fill bar.
        public float Progress
        {
            get
            {
                if (!armed) return 0f;
                if (HoldSeconds <= 0f) return HeldFor > 0f ? 1f : 0f;
                float p = HeldFor / HoldSeconds;
                return p > 1f ? 1f : p;
            }
        }

        bool wasDown, armed, fired;

        // down: the trigger this frame; onTarget: the laser is on the button; dt: unscaled seconds.
        public bool Update(bool down, bool onTarget, float dt)
        {
            if (!(dt > 0f)) dt = 0f;   // also rejects NaN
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
            if (HeldFor < HoldSeconds && HoldSeconds > 0f) return false;
            if (HeldFor == 0f) HeldFor = float.Epsilon;
            fired = true;
            return true;
        }
    }
}
