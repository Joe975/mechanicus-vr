namespace MechanicusVr.Xr
{
    internal enum ControlBlock { None, View, DesktopFocus, XrFocus, Tracking, Sync }

    // This gate only controls input. Rendering still follows xrWaitFrame and valid views.
    internal sealed class ControlGate
    {
        bool sampled, simulated;
        int? sync;
        string leftProfile, rightProfile;
        HandActions left, right;
        ControlBlock last;
        public bool Changed { get; private set; }

        public static ControlBlock Check(bool view, bool desktop, bool focused, bool tracked,
            bool synced, bool virtualHands, bool scripted)
        {
            if (!view) return ControlBlock.View;
            if (!desktop) return ControlBlock.DesktopFocus;
            if (!focused) return ControlBlock.XrFocus;
            // The test-only scripted view can render in standby. Neither
            // synthetic poses nor stale controller data authorise physical input.
            if (!virtualHands && (!tracked || scripted)) return ControlBlock.Tracking;
            if (!virtualHands && !synced) return ControlBlock.Sync;
            return ControlBlock.None;
        }

        // The desktop pointer, both grips and the sticks share state. Invalidate
        // them on loss AND reacquisition, so an inactive zero cannot re-arm a
        // held control. Ignore physical controller changes during a virtual run.
        public bool Observe(ControlBlock block, bool test, XrInput input, HandSample[] hands, bool interrupted)
        {
            var l = block == ControlBlock.None ? hands[0].Actions : HandActions.None;
            var r = block == ControlBlock.None ? hands[1].Actions : HandActions.None;
            bool devices = leftProfile != input.Profile(0) || rightProfile != input.Profile(1)
                || left != l || right != r;
            bool reset = interrupted || (sampled && (simulated != test || (!test && devices)));
            Changed = !sampled || reset || devices || last != block || sync != input.SyncResult;
            sampled = true;
            last = block;
            simulated = test;
            sync = input.SyncResult;
            leftProfile = input.Profile(0);
            rightProfile = input.Profile(1);
            left = l;
            right = r;
            return reset;
        }
    }
}
