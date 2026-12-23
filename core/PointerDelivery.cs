using System;

namespace MechanicusVr.Core
{
    public enum PointerEvent { Move, Down, Up, EscapeDown, EscapeUp, WheelUp, WheelDown, RightDown, RightUp, UiScrollUp, UiScrollDown }

    public interface IPointerSink
    {
        // Top-left client coordinates. held is the left button state for the message.
        bool Send(PointerEvent action, int x, int y, bool held);
    }

    // Time is unscaled. Unity's sample is from before this Update's messages.
    public sealed class PointerDelivery
    {
        readonly IPointerSink sink;
        public float Delay = .05f, Hold = .1f, Timeout = .35f, Tolerance = 2f, DragPixels = 5f;
        public bool UiScroll { get; set; }
        public float DeadZone = .3f, WheelInterval = .12f;
        public string Error { get; private set; }

        enum Phase { Hover, Pending, Down, AwaitUp }
        Phase phase;
        string context;
        string pendingSlot;
        int pendingUnit;
        bool active, armed, released, dragging, observed, backHeld, wheelArmed;
        PointerEvent? backUp;
        internal bool RightHeld => backUp == PointerEvent.RightUp;
        internal bool LeftHeld => phase == Phase.Down && !released;
        internal bool CanTransfer => phase == Phase.Hover && !backUp.HasValue;
        // A press only counts after a released sample in the same context. Anything
        // that presses on its own has to hover until this is true.
        internal bool Armed(string current) => active && armed && context == current && CanTransfer;
        float started, backAt, nextWheel;
        int x, y;

        public PointerDelivery(IPointerSink sink) { this.sink = sink; }

        // A failed post leaves only the corresponding up outstanding for a retry.
        public void Reset()
        {
            active = armed = wheelArmed = false;
            if (phase != Phase.Down || sink.Send(PointerEvent.Up, x, y, false)) phase = Phase.Hover;
            ReleaseBack();
            nextWheel = 0;
        }

        public void Tick(bool valid, int px, int py, bool pressed, bool back, float scroll,
            string current, float now, float unityX, float unityY, bool unityHeld,
            string target = null, bool unplug = false, bool neutralMiss = false, int assistedUnit = 0)
        {
            Error = null;
            bool tap = back && !backHeld;
            backHeld = back;
            if (!valid || (unplug && (!ActionConfirm.Unplug(current,target) || back)) ||
                (!active && (phase == Phase.Down || backUp.HasValue)))
            {
                Reset();
                // A tracked miss with both hands released is a neutral sample.
                // Allow the next fresh press, still subject to Unity pixel validation.
                if (!valid && neutralMiss && !pressed && !back && CanTransfer)
                {
                    context = current;
                    active = armed = true;
                }
                return;
            }
            if (active && context != current)
            {
                Reset();
                if (phase == Phase.Down || backUp.HasValue) return;
                active = true;
                context = current;
                // Never move a pending release onto the new screen. A neutral
                // sample here is enough to arm a fresh press on the next frame.
                armed = !pressed;
                wheelArmed = Math.Abs(scroll) <= DeadZone;
                return;
            }

            active = true;
            context = current;
            // Never shift a list under a held or pending click. A stick
            // held through a conflicting action must return to neutral.
            if (pressed || unityHeld || phase != Phase.Hover || back || backUp.HasValue)
                wheelArmed = false;
            if (!Back(tap, px, py, now, unityHeld))
            {
                armed = !pressed;
                return;
            }
            if (!Mouse(px, py, pressed, now, unityX, unityY, unityHeld,target,unplug,assistedUnit)) return;
            if (!pressed && !unityHeld && phase == Phase.Hover && !backUp.HasValue)
                Wheel(scroll, now, unityX, unityY);
        }

        // Probe joins context names with spaces. XrRuntime appends the view
        // suffix. Only the normal player context may accompany targeting.
        static bool BattleCancel(string contexts)
        {
            if (string.IsNullOrEmpty(contexts)) return false;
            if (contexts.EndsWith(":table", StringComparison.Ordinal) ||
                contexts.EndsWith(":panel", StringComparison.Ordinal))
                contexts = contexts.Substring(0, contexts.Length - 6);

            bool targeting = false;
            const string skill = "GameContextBattleSkill";
            foreach (string name in contexts.Split(' '))
            {
                if (name == "GameContextBattleControlMe") continue;
                if (name == "GameContextBattleConfirmMove" || name == "GameContextBattleControlSkill")
                    targeting = true;
                else if (name.StartsWith(skill, StringComparison.Ordinal) && name.Length > skill.Length &&
                         !name.StartsWith(skill + "Bar", StringComparison.Ordinal) &&
                         !name.Contains("Info") && !name.Contains("Menu") && !name.Contains("Dialog") &&
                         !name.Contains("Tutorial") && !name.Contains(":"))
                    targeting = true;
                else return false; // Any overlay or unknown layer keeps Escape.
            }
            return targeting;
        }

        // Remember the matching up even when focus or the context changes
        // between edges. A failed post is retried without repeating the down.
        void ReleaseBack()
        {
            if (backUp.HasValue && sink.Send(backUp.Value, x, y, false)) backUp = null;
        }

        bool Back(bool tap, int px, int py, float now, bool unityHeld)
        {
            if (backUp.HasValue)
            {
                bool right = RightHeld;
                if (now - backAt >= Hold) ReleaseBack();
                // Hold the cursor at the cancel pixel through the up frame.
                return !right;
            }
            if (!tap) return true;
            if (phase == Phase.Pending) phase = Phase.Hover;
            backAt = now;
            if (!BattleCancel(context))
            {
                if (!sink.Send(PointerEvent.EscapeDown, px, py, false)) { Reset(); return false; }
                backUp = PointerEvent.EscapeUp;
                return true;
            }

            // Never chord the two mouse buttons or fall back to Pause when
            // the cancel target is unavailable. The tap can last one frame.
            if (phase == Phase.Down || unityHeld) return true;
            if (!sink.Send(PointerEvent.Move, px, py, false) ||
                !sink.Send(PointerEvent.RightDown, px, py, false))
            {
                Reset();
                return false;
            }
            x = px;
            y = py;
            backUp = PointerEvent.RightUp;
            return false;
        }

        bool Mouse(int px, int py, bool pressed, float now, float unityX, float unityY, bool unityHeld,
            string target, bool unplug, int assistedUnit)
        {
            // Both a physical drag and a release still in Unity's queue belong
            // at their original position. Neither authorises a new click.
            if (unityHeld && (phase == Phase.Hover || phase == Phase.Pending))
            {
                if (phase == Phase.Pending) Error = "button already held before down";
                phase = Phase.Hover;
                armed = false;
                return false;
            }
            bool fresh = armed && pressed && !backUp.HasValue;
            armed = !pressed;
            if (phase == Phase.AwaitUp)
            {
                if (unityHeld)
                {
                    if (now - started >= Timeout) Error = "Unity still held after up";
                    return false;
                }
                phase = Phase.Hover;
            }

            // Latch the first pixel even for a tap shorter than Delay. Once the
            // trigger goes up, further ray motion must not turn the tap into a drag.
            bool starting = phase == Phase.Hover && fresh;
            if (phase == Phase.Hover)
            {
                x = px;
                y = py;
                if (starting)
                {
                    phase = Phase.Pending;
                    pendingSlot = unplug ? target : null;
                    pendingUnit = assistedUnit;
                    released = dragging = observed = false;
                    started = now;
                }
            }
            // Revalidate the original native pixel until Unity sees the
            // press. Never let delayed mouse input jump to another unit.
            if (phase == Phase.Pending && pendingUnit != 0 &&
                (pendingUnit != assistedUnit || px != x || py != y))
            {
                phase = Phase.Hover;
                return false;
            }
            if (phase == Phase.Pending && pendingSlot != null &&
                (target != pendingSlot || (pressed && !unplug)))
            {
                phase = Phase.Hover;
                return false;
            }
            int moveX = x, moveY = y;
            if (phase == Phase.Down)
            {
                observed |= unityHeld;
                if (observed && !released && pendingUnit == 0)
                {
                    if (pressed && (Math.Abs(px - x) > DragPixels || Math.Abs(py - y) > DragPixels))
                        dragging = true;
                    if (dragging) { moveX = px; moveY = py; }
                }
            }
            released |= !pressed;

            if (!sink.Send(PointerEvent.Move, moveX, moveY, phase == Phase.Down)) { Reset(); return false; }
            x = moveX;
            y = moveY;
            float elapsed = now - started;
            if (phase == Phase.Pending && !starting && elapsed >= Delay)
            {
                // A posted move alone left Unity at 1212,340 for target 640,655
                // in 20261220-164649. Wait for the actual cursor sample.
                if (elapsed >= Delay + Timeout)
                {
                    Error = "target expired before down";
                    phase = Phase.Hover;
                }
                else if (!unityHeld && (pendingUnit != 0
                    ? unityX == x && unityY == y
                    : Math.Abs(unityX - x) <= Tolerance && Math.Abs(unityY - y) <= Tolerance))
                {
                    if (pendingSlot != null)
                    {
                        // Retain the sampled pixel and use the timed right-up path
                        // shared with target cancellation. Never drag equipment.
                        phase = Phase.Hover;
                        if (!sink.Send(PointerEvent.RightDown,x,y,false)) { Reset(); return false; }
                        backAt = now;
                        backUp = PointerEvent.RightUp;
                        return false;
                    }
                    if (!sink.Send(PointerEvent.Down, x, y, true)) { Reset(); return false; }
                    phase = Phase.Down;
                    started = now;
                }
            }
            else if (phase == Phase.Down && elapsed >= Hold &&
                     ((released && observed) || (!observed && elapsed >= Hold + Timeout)))
            {
                if (!observed) Error = "Unity did not observe down";
                if (!sink.Send(PointerEvent.Up, x, y, false)) return false;
                phase = Phase.AwaitUp;
                started = now;
            }
            return true;
        }

        void Wheel(float scroll, float now, float unityX, float unityY)
        {
            if (float.IsNaN(scroll) || float.IsInfinity(scroll)) wheelArmed = false;
            else if (Math.Abs(scroll) <= DeadZone) { wheelArmed = true; nextWheel = 0; }
            else if (wheelArmed && now >= nextWheel &&
                     Math.Abs(unityX - x) <= Tolerance && Math.Abs(unityY - y) <= Tolerance)
            {
                // One route per notch. A missed window message can arrive
                // late, so never retry a notch through the other route.
                var action = UiScroll
                    ? (scroll > 0 ? PointerEvent.UiScrollUp : PointerEvent.UiScrollDown)
                    : (scroll > 0 ? PointerEvent.WheelUp : PointerEvent.WheelDown);
                if (!sink.Send(action, x, y, false))
                { Reset(); return; }
                nextWheel = now + WheelInterval / Math.Min(1f, Math.Abs(scroll));
            }
        }
    }
}
