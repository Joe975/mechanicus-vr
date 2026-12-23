namespace MechanicusVr.Core
{
    internal enum EditAction { Pass, Consume, Press, Begin, Move, Store, Cycle, Reset, Cancel }

    // One input owner until all grips, triggers and confirm buttons are up.
    // Never steal an in-progress table grab or a native press.
    internal sealed class PanelEdit
    {
        // Press waits to see whether a trigger on a tab is a tap or a hold.
        enum State { Idle, Press, Drag, Reset, Drain }
        State state;
        readonly HoldToConfirm reset = new HoldToConfirm();
        public bool Busy => state != State.Idle;
        public bool Editing => state == State.Press || state == State.Drag || state == State.Reset;
        public bool Dragging => state == State.Drag;
        public float Progress => reset.Progress;
        public float PressProgress => state == State.Press && moveHold > 0 ? Tabletop.Clamp(held/moveHold,0,1) : 0;
        public int Hand { get; private set; }
        public bool TwoHands { get; private set; }
        bool trigger;
        float held, moveHold;

        public void Cancel()
        {
            reset.Update(false,false,0);
            if (Busy) state = State.Drain;
        }

        public EditAction Tick(bool available, bool canStart, int grips, int triggers, int confirms,
            int freshGrip, int freshTrigger, int tracked, int handles, int home, float dt, float hold, int bodies=0,
            float moveHold=.3f)
        {
            int down = grips | triggers | confirms;
            if (state == State.Drain)
            {
                if (down == 0) state = State.Idle;
                return EditAction.Consume;
            }
            if (state == State.Idle)
            {
                if (!available || !canStart || confirms != 0 || (down != 1 && down != 2))
                    return EditAction.Pass;
                Hand = down-1;
                if (triggers == 0 && (freshGrip & (handles | bodies) & tracked & down) != 0)
                {
                    state = State.Drag;
                    TwoHands = trigger = false;
                    return EditAction.Begin;
                }
                if ((freshTrigger & down & (handles | home)) == 0) return EditAction.Pass;
                if (grips != 0) { state = State.Drain; return EditAction.Consume; }
                if ((home & down) == 0)
                {
                    state = State.Press;
                    held = 0;
                    this.moveHold = moveHold;
                    return EditAction.Press;
                }
                state = State.Reset;
                reset.HoldSeconds = hold;
                reset.Update(true,true,0);
                return EditAction.Consume;
            }
            int primary = 1 << Hand;
            if (available && state == State.Press && (tracked & primary) != 0)
            {
                // The ray may leave the small tab as the hand starts to move.
                if ((triggers & primary) == 0) { Cancel(); return EditAction.Cycle; }
                held += dt;
                if (held < this.moveHold) return EditAction.Consume;
                state = State.Drag;
                trigger = true;
                TwoHands = false;
                return EditAction.Begin;
            }
            if (available && state == State.Drag && (tracked & primary) != 0 &&
                (!TwoHands || tracked == 3))
            {
                // Closing the same hand's grip during a trigger drag is common on
                // Index. Only the control that started the drag ends it.
                int owner = trigger ? triggers : grips, other = trigger ? grips | triggers : grips;
                if ((owner & primary) == 0) { Cancel(); return EditAction.Store; }
                TwoHands = (other & (3 ^ primary)) != 0;
                return EditAction.Move;
            }
            if (available && state == State.Reset && triggers == primary && (home & primary) != 0 &&
                grips == 0 && confirms == 0)
            {
                if (!reset.Update(true,true,dt)) return EditAction.Consume;
                Cancel();
                return EditAction.Reset;
            }
            Cancel();
            return EditAction.Cancel;
        }
    }
}
