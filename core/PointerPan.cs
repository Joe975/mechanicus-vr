using System;

namespace MechanicusVr.Core
{
    // The map stick is already radially filtered. Use the ratio of the two
    // components to choose cardinal vs diagonal, independently of travel speed.
    internal sealed class PointerPan
    {
        public const string Map = "GameContextExplorationIdle:panel";
        public const float DefaultEnter = .4f, DefaultExit = .25f;
        public float EnterRatio = DefaultEnter, ExitRatio = DefaultExit;

        readonly Func<int, bool, bool> send;
        readonly Axis horizontal = new Axis(), vertical = new Axis();
        internal PanBindings Bindings { get; private set; }
        bool ready;

        public PointerPan(Func<int, bool, bool> sendKey) { send = sendKey; }

        public void BeginFrame(bool focused, string current)
        {
            // ExplorationIdle can remain underneath pause, tutorial or save.
            if (!focused || current != Map) Reset();
            else ready = true;
        }

        public void Reset()
        {
            ready = false;
            Bindings = default;
            horizontal.Release(send);
            vertical.Release(send);
        }

        public void Pan(bool active, float x, float y, PanBindings bindings)
        {
            if (!ready || !active || !bindings.Valid || !(Math.Abs(x) <= 1 && Math.Abs(y) <= 1))
            {
                Reset();
                return;
            }
            if (!Bindings.Same(bindings))
            {
                // A failed up still belongs to the old key, even across axes
                // swapping bindings. Do not start either axis until both clear.
                Bindings = default;
                horizontal.Release(send);
                vertical.Release(send);
                if (horizontal.Held || vertical.Held) return;
                Bindings = bindings;
            }

            float enter = EnterRatio, exit = ExitRatio;
            if (!(exit > 0 && exit <= enter && enter <= 1))
            {
                enter = DefaultEnter;
                exit = DefaultExit;
            }
            if (!horizontal.Update(send, x, y, bindings.Left, bindings.Right, enter, exit) ||
                !vertical.Update(send, y, x, bindings.Down, bindings.Up, enter, exit))
                Reset();
        }

        sealed class Axis
        {
            int held;
            bool armed;
            public bool Held => held != 0;

            public void Release(Func<int, bool, bool> send)
            {
                armed = false;
                if (Held && send(held, false)) held = 0;
            }

            public bool Update(Func<int, bool, bool> send, float value, float other,
                int negative, int positive, float enter, float exit)
            {
                // A suppressed minor component isn't neutral. Require actual
                // zero on this axis after loss, as in the original recognizer.
                if (value == 0) armed = true;
                int next = GameBindingLookup.VirtualKey(value < 0 ? negative : positive);
                float ratio = next == held ? exit : enter;
                if (!armed || value == 0 || Math.Abs(value) < Math.Abs(other) * ratio) next = 0;
                if (next == held) return true;
                if (Held && !send(held, false)) return false;
                held = 0;
                if (next != 0 && !send(next, true)) return false;
                held = next;
                return true;
            }
        }
    }
}
