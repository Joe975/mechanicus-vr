using System;

namespace MechanicusVr.Core
{
    // Half-open rectangles in the tracked panel's top-left pixel convention.
    internal readonly struct KeyGrid
    {
        public const char Case = '^', Clear = '#', Erase = '\b', Hide = '\x1b', Done = '\r';
        public const char Cancel = '\x7f';
        const string Keys = "1234567890qwertyuiopasdfghjkl-+zxcvbnm\b^# \x1b\r";
        public const int Columns = 10, Rows = 5;
        public static int Count => Keys.Length;
        public readonly int X, Y, W, H, Inset;

        public readonly bool Binding;

        KeyGrid(int x, int y, int w, int h, int inset, bool binding)
        {
            X = x; Y = y; W = w; H = h; Inset = inset; Binding = binding;
        }

        // Place on the side with more room. Never cover the field being edited.
        public static KeyGrid Place(int width, int height, int top, int bottom,
            float widthFraction, float heightFraction, float insetFraction, bool binding = false)
        {
            if (width <= 0 || top < 0 || bottom <= top || bottom > height ||
                !(widthFraction > 0 && widthFraction <= 1 && heightFraction > 0 && heightFraction <= 1 &&
                  insetFraction >= 0 && insetFraction < .5f)) return default;
            int w = (int)(width * widthFraction) / Columns;
            int h = (int)(height * heightFraction) / Rows;
            int inset = Math.Max(1, (int)(Math.Min(w, h) * insetFraction));
            if (Math.Min(w, h) <= 2 * inset || Math.Max(top, height - bottom) < h * Rows) return default;
            return new KeyGrid((width - Columns * w) / 2, top > height - bottom ? 0 : height - Rows * h, w, h, inset, binding);
        }

        public bool Same(KeyGrid other) => X == other.X && Y == other.Y && W == other.W &&
            H == other.H && Inset == other.Inset && Binding == other.Binding;

        public char Cap(int index, out int x, out int y, out int w, out int h)
        {
            // Erase and the bottom row each span two columns.
            int cell = index < 38 ? index : 38 + (index - 38) * 2;
            x = X + cell % Columns * W + Inset;
            y = Y + cell / Columns * H + Inset;
            w = (index < 38 ? W : W * 2) - Inset * 2;
            h = H - Inset * 2;
            char key = Keys[index];
            if (!Binding) return key;
            if (key == Done) return Cancel;
            if (key == Case || key == Clear || key == Hide || key == '+' || key == '-') return '\0';
            return char.ToUpperInvariant(key);
        }

        public char Hit(int x, int y)
        {
            if (W == 0 || x < X || x >= X + Columns * W || y < Y || y >= Y + Rows * H) return '\0';
            int cell = (y - Y) / H * Columns + (x - X) / W;
            char key = Cap(cell < 38 ? cell : 38 + (cell - 38) / 2, out int left, out int top, out int w, out int h);
            return x >= left && x < left + w && y >= top && y < top + h ? key : '\0';
        }

        public static string Label(char key, bool upper)
        {
            switch (key)
            {
                case Cancel: return "Cancel";
                case Erase: return "Erase";
                case Clear: return "Clear";
                case Case: return "Case";
                case Hide: return "Hide";
                case Done: return "Done";
                case ' ': return "Space";
                default: return (upper ? char.ToUpperInvariant(key) : key).ToString();
            }
        }
    }

    // The field owns all text. Only a release on the original visible cap can
    // produce a key. Both lasers are modal, including gaps and the handoff frame.
    internal sealed class LaserKeyboard
    {
        public bool Visible { get; private set; }
        public bool Upper { get; private set; }
        public KeyGrid Grid { get; private set; }
        public char Pressed { get; private set; }
        public int Hand { get; private set; }
        int field, button;
        string context;
        bool armed, hidden, drain, painted;

        // End-of-frame draw authorizes the next Update only. Focus and layout
        // changes clear it, so a stale pose cannot operate unseen keys.
        public void Painted() => painted = Visible;

        public void Reset()
        {
            drain |= Visible;
            Visible = hidden = Upper = armed = painted = false;
            field = button = 0;
            Pressed = '\0';
            Grid = default;
            context = null;
        }

        // Returns true while the menu mouse must stay neutral. A disabled/invalid
        // field has ID zero. Hide lasts until this field loses focus.
        public bool Capture(int id, string current, KeyGrid grid, bool neutral, bool modal = false)
        {
            if (id == 0 || grid.W == 0 || field != id || context != current || !grid.Same(Grid)) Reset();
            if (id == 0 || grid.W == 0 || hidden)
            {
                // An unresolved binding prompt is still a modal input barrier.
                if (modal) { drain = true; return true; }
                bool consume = drain;
                if (neutral) drain = false;
                return consume;
            }
            field = id;
            context = current;
            Grid = grid;
            Visible = true;
            return true;
        }

        // Bits 0/1 select L/R, 2/3 confirm L/R. No rolling between buttons.
        public char Update(int down, int tracked, char left, char right, bool cancel, bool back)
        {
            if (!Visible) return '\0';
            if (back && !Grid.Binding) { Dismiss(); return '\0'; }
            if (Grid.Binding)
            {
                // Confirm is reserved for gameplay. B/Y cancels only an idle, painted prompt.
                if (back && painted && armed && tracked != 0 && down == 0 && !cancel)
                {
                    armed = painted = false;
                    return KeyGrid.Cancel;
                }
                cancel |= back || (down & 12) != 0;
            }
            cancel |= !painted;
            painted = false;
            char result = '\0';
            if (cancel || (down & (down - 1)) != 0)
            {
                armed = false;
                button = 0;
            }
            else if (down != 0 && armed)
            {
                armed = false;
                Hand = down == 2 || down == 8 ? 1 : 0;
                button = down;
                Pressed = Hand == 0 ? left : right;
            }
            if (button != 0)
            {
                if ((tracked & (1 << Hand)) == 0 || (Hand == 0 ? left : right) != Pressed ||
                    (down != 0 && down != button)) button = 0;
                else if (down == 0)
                {
                    result = Upper ? char.ToUpperInvariant(Pressed) : Pressed;
                    if (result == KeyGrid.Case) Upper = !Upper;
                    if (result == KeyGrid.Hide || result == KeyGrid.Done) Dismiss();
                    button = 0;
                }
            }
            if (button == 0) Pressed = '\0';
            if (Visible && !cancel && down == 0) armed = true;
            return result;
        }

        void Dismiss()
        {
            Visible = Upper = armed = false;
            hidden = drain = true;
            Pressed = '\0';
            button = 0;
        }
    }
}
