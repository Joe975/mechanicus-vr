using System;

namespace MechanicusVr.Core
{
    // Analog-to-button thresholds for the controllers (DoW4 defaults: press 0.65, release 0.35).
    // All values are live settings; Sanitise falls back to the defaults when a setting is unusable.
    public struct Thresholds
    {
        public float Press, Release;
        public const float DefaultPress = 0.65f, DefaultRelease = 0.35f;

        public Thresholds(float press, float release) { Press = press; Release = release; }

        public bool Usable => Release > 0f && Release < Press && Press <= 1f;

        public Thresholds Sanitised => Usable ? this : new Thresholds(DefaultPress, DefaultRelease);
    }

    // A button from an analog value with hysteresis. An invalid sample (no tracking, no focus,
    // inactive action) releases it, so a held input can't survive a focus loss and turn into
    // an unrelated action on return: after an invalid sample the value must drop below the
    // release threshold before a new press counts.
    public class AnalogButton
    {
        public bool Down { get; private set; }
        public bool Pressed { get; private set; }   // went down this update
        public bool Released { get; private set; }  // went up this update
        bool needsRelease = true;   // a button already held when input starts doesn't count

        public void Update(bool valid, float value, Thresholds t)
        {
            t = t.Sanitised;
            bool was = Down;
            if (!valid || float.IsNaN(value))
            {
                Down = false;
                needsRelease = true;
            }
            else if (needsRelease)
            {
                if (value < t.Release) needsRelease = false;
                Down = false;
            }
            else
                Down = Down ? value >= t.Release : value >= t.Press;
            Pressed = Down && !was;
            Released = was && !Down;
        }
    }

    // Tap or hold on one button (B/Y: tap backs out, a 1 s hold recentres). Ported from DoW4's
    // HoldButton. Tapped is set on the release of a press shorter than the hold; Held fires
    // once when the hold time is reached and suppresses the tap.
    public class TapOrHold
    {
        bool armed, held;
        float start = -1f;
        public bool Tapped { get; private set; }
        public bool Held { get; private set; }

        public void Update(bool valid, bool down, float now, float holdSeconds)
        {
            Tapped = Held = false;
            if (!valid || !down)
            {
                // A slow frame can span both the deadline and the physical release.
                // An inactive action is cancellation, never a timed release.
                bool released = valid && armed && start >= 0f && !held;
                Held = released && holdSeconds > 0f && now - start >= holdSeconds;
                Tapped = released && !Held;
                armed = valid;
                start = -1f;
                held = false;
                return;
            }
            if (!armed) return;
            if (start < 0f) start = now;
            if (!held && holdSeconds > 0f && now - start >= holdSeconds)
            {
                held = true;
                Held = true;
            }
        }
    }

    // Thumbstick helpers: a radial dead zone and a snap turn that fires once per push.
    public class SnapTurn
    {
        bool armed = true;

        // Returns -1 (left), +1 (right) or 0. `press` is the deflection that fires, `rearm` the
        // deflection the stick must fall below before the next snap.
        public int Update(bool valid, float x, float press, float rearm)
        {
            if (!valid || float.IsNaN(x)) { armed = false; return 0; }
            float ax = Math.Abs(x);
            if (ax < rearm) { armed = true; return 0; }
            if (!armed || ax < press) return 0;
            armed = false;
            return x > 0 ? 1 : -1;
        }
    }

    public static class Stick
    {
        // Radial dead zone: inside `deadZone` reads zero, the rest rescales to 0..1.
        public static void DeadZone(ref float x, ref float y, float deadZone)
        {
            float m = (float)Math.Sqrt(x * x + y * y);
            if (float.IsNaN(m) || m <= deadZone || deadZone >= 1f) { x = y = 0f; return; }
            float scaled = (Math.Min(m, 1f) - deadZone) / (1f - deadZone);
            x = x / m * scaled;
            y = y / m * scaled;
        }
    }
}
