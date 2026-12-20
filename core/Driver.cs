using System;
using System.Collections.Generic;
using System.Globalization;

namespace MechanicusVr.Core
{
    // The flat test driver's command language. One command per line in the run's commands file:
    //   buttons            list interactable UI buttons with path and label
    //   click <target>     press a button by exact path, exact label, or unique label substring
    //   shot <name>        save a screenshot as <name>.png in the run folder
    //   probe              write a full probe record now
    //   wait <seconds>     pause the queue
    //   until-buttons <seconds>  pause until an interactable button exists, or fail at the limit
    //   quit               close the game
    //   mouse <x> <y>      left-click the game window at client pixel (x, y), top-left origin,
    //                      by posting window messages (the desktop cursor is not moved)
    //   key <name>         press and release a key by window messages (see KeyNames)
    //   eyes <name>        save the mod's two eye images as <name>-left.png and <name>-right.png
    //   mirror <name>      grab SteamVR's mirror of both eyes as <name>_left.ppm / _right.ppm
    //                      ([Test] MirrorCapture: openvr_mirror_capture.exe)
    //   timescale <x>      set Time.timeScale (0 freezes game animation for still captures; 1 resumes)
    //   head <path>        scripted head: none, hold, yaw or sway (see ScriptedHead)
    //   until <seconds> <target>       pause until a button matching target exists, or fail
    //   click-while <seconds> <target> click target each time it is present (dialogue Continue)
    //                      until it has stayed absent for ClickWhile.QuietSeconds; fail if it is
    //                      still coming back at the limit
    // Blank lines and lines starting with # are skipped.
    public enum Verb { Buttons, Click, Shot, Probe, Wait, UntilButtons, Quit, Mouse, Key, Until, ClickWhile, Eyes, Mirror, Head, TimeScale }

    public class DriverCommand
    {
        public Verb Verb;
        public string Arg;
        public float Seconds;
        public int X, Y;          // mouse: client pixel; key: X is the virtual-key code

        public static bool TryParse(string line, out DriverCommand command, out string error)
        {
            command = null;
            error = null;
            if (line == null) { error = "empty"; return false; }
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#') { error = "empty"; return false; }
            int space = line.IndexOf(' ');
            string word = (space < 0 ? line : line.Substring(0, space)).ToLowerInvariant();
            string arg = space < 0 ? "" : line.Substring(space + 1).Trim();
            switch (word)
            {
                case "buttons": return Plain(Verb.Buttons, arg, out command, out error);
                case "probe": return Plain(Verb.Probe, arg, out command, out error);
                case "quit": return Plain(Verb.Quit, arg, out command, out error);
                case "click":
                    if (arg.Length == 0) { error = "click needs a target"; return false; }
                    command = new DriverCommand { Verb = Verb.Click, Arg = arg };
                    return true;
                case "shot":
                case "eyes":
                case "mirror":
                    if (!SafeName(arg)) { error = word + " needs a name of letters, digits, - or _"; return false; }
                    command = new DriverCommand { Verb = word == "shot" ? Verb.Shot : word == "eyes" ? Verb.Eyes : Verb.Mirror, Arg = arg };
                    return true;
                case "timescale":
                {
                    float ts;
                    if (!float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out ts) || !(ts >= 0f) || ts > 10f)
                    { error = "timescale needs a value between 0 and 10"; return false; }
                    command = new DriverCommand { Verb = Verb.TimeScale, Seconds = ts };
                    return true;
                }
                case "head":
                {
                    HeadPath path;
                    if (arg.Length == 0 || !ScriptedHead.TryParse(arg, out path)) { error = "head needs none, hold, yaw or sway"; return false; }
                    command = new DriverCommand { Verb = Verb.Head, Arg = path.ToString() };
                    return true;
                }
                case "mouse":
                {
                    var parts = arg.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    int x, y;
                    if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out x) ||
                        !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y) ||
                        x < 0 || y < 0 || x > 16384 || y > 16384)
                    { error = "mouse needs two pixel coordinates, x y"; return false; }
                    command = new DriverCommand { Verb = Verb.Mouse, X = x, Y = y };
                    return true;
                }
                case "key":
                {
                    int vk = KeyNames.VirtualKey(arg);
                    if (vk == 0) { error = "unknown key: " + arg; return false; }
                    command = new DriverCommand { Verb = Verb.Key, Arg = arg.ToLowerInvariant(), X = vk };
                    return true;
                }
                case "until":
                case "click-while":
                {
                    int sp = arg.IndexOf(' ');
                    float limit;
                    string target = sp < 0 ? "" : arg.Substring(sp + 1).Trim();
                    if (sp < 0 || !float.TryParse(arg.Substring(0, sp), NumberStyles.Float, CultureInfo.InvariantCulture, out limit) ||
                        !(limit > 0f) || limit > 600f || target.Length == 0)
                    { error = word + " needs seconds (0-600) and a target"; return false; }
                    command = new DriverCommand { Verb = word == "until" ? Verb.Until : Verb.ClickWhile, Seconds = limit, Arg = target };
                    return true;
                }
                case "wait":
                case "until-buttons":
                    float s;
                    if (!float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out s) || !(s >= 0f) || s > 600f)
                    { error = word + " needs seconds between 0 and 600"; return false; }
                    command = new DriverCommand { Verb = word == "wait" ? Verb.Wait : Verb.UntilButtons, Seconds = s };
                    return true;
                default:
                    error = "unknown command: " + word;
                    return false;
            }
        }

        static bool Plain(Verb verb, string arg, out DriverCommand command, out string error)
        {
            command = null;
            error = null;
            if (arg.Length > 0) { error = verb.ToString().ToLowerInvariant() + " takes no argument"; return false; }
            command = new DriverCommand { Verb = verb };
            return true;
        }

        static bool SafeName(string name)
        {
            if (name.Length == 0 || name.Length > 64) return false;
            foreach (char c in name)
                if (!(char.IsLetterOrDigit(c) && c < 128) && c != '-' && c != '_') return false;
            return true;
        }

        // Lines appended to the commands file since the last read. A file that shrank was replaced:
        // start again from its first line.
        public static List<string> NewLines(string[] all, ref int consumed)
        {
            if (consumed > all.Length) consumed = 0;
            var fresh = new List<string>();
            for (int i = consumed; i < all.Length; i++) fresh.Add(all[i]);
            consumed = all.Length;
            return fresh;
        }
    }

    // The click-while loop: click when the target is present (at most every ClickInterval), done
    // once it has been absent for QuietSeconds, failed at the time limit.
    public enum ClickWhileStep { Click, Wait, Done, Fail }

    public class ClickWhile
    {
        public const float ClickInterval = 1.0f, QuietSeconds = 5f;
        readonly float start, limit;
        float lastSeen, lastClick = float.NegativeInfinity;
        public int Clicks { get; private set; }

        public ClickWhile(float now, float seconds)
        {
            start = now;
            lastSeen = now;
            limit = now + seconds;
        }

        public ClickWhileStep Update(float now, bool present)
        {
            if (present)
            {
                lastSeen = now;
                if (now >= limit) return ClickWhileStep.Fail;
                if (now - lastClick < ClickInterval) return ClickWhileStep.Wait;
                lastClick = now;
                Clicks++;
                return ClickWhileStep.Click;
            }
            if (now - lastSeen >= QuietSeconds) return ClickWhileStep.Done;
            return now >= limit + QuietSeconds ? ClickWhileStep.Fail : ClickWhileStep.Wait;
        }
    }

    // Key names for "key <name>" and their Windows virtual-key codes.
    public static class KeyNames
    {
        public static int VirtualKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            name = name.Trim().ToLowerInvariant();
            switch (name)
            {
                case "esc": case "escape": return 0x1B;
                case "space": return 0x20;
                case "enter": case "return": return 0x0D;
                case "tab": return 0x09;
                case "backspace": return 0x08;
                case "left": return 0x25;
                case "up": return 0x26;
                case "right": return 0x27;
                case "down": return 0x28;
            }
            if (name.Length == 1)
            {
                char c = name[0];
                if (c >= 'a' && c <= 'z') return c - 'a' + 0x41;
                if (c >= '0' && c <= '9') return c - '0' + 0x30;
            }
            if (name.Length >= 2 && name.Length <= 3 && name[0] == 'f')
            {
                int n;
                if (int.TryParse(name.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out n) && n >= 1 && n <= 12)
                    return 0x70 + n - 1;
            }
            return 0;
        }

        // lParam for WM_KEYDOWN/WM_KEYUP: repeat count 1, the scan code, and for key-up the
        // previous-state and transition bits.
        public static int KeyLParam(int scanCode, bool up)
        {
            int l = 1 | ((scanCode & 0xFF) << 16);
            if (up) l |= (1 << 30) | unchecked((int)0x80000000);
            return l;
        }

        // lParam for mouse messages: client x in the low word, y in the high word.
        public static int MouseLParam(int x, int y) => (x & 0xFFFF) | ((y & 0xFFFF) << 16);
    }

    // Choose one button for "click <target>". Exact path wins, then an exact label, then a label
    // containing the target, all case-insensitive except the path. Ambiguity picks nothing.
    public static class ButtonMatch
    {
        public static int Find(IList<string> paths, IList<string> labels, string target, out string reason)
        {
            reason = null;
            for (int i = 0; i < paths.Count; i++)
                if (paths[i] == target) return i;
            // "*/Name" or "*Name": the one path ending with the rest (dialogue Continue buttons
            // live under different parents per scene).
            if (target.Length > 1 && target[0] == '*')
            {
                string suffix = target.Substring(1);
                int hit = -1, count = 0;
                for (int i = 0; i < paths.Count; i++)
                    if (paths[i] != null && paths[i].EndsWith(suffix, StringComparison.Ordinal)) { hit = i; count++; }
                if (count == 1) return hit;
                reason = count == 0 ? "no button path ends with \"" + suffix + "\"" : count + " button paths end with \"" + suffix + "\"";
                return -1;
            }
            int found = Unique(labels, target, true, out reason);
            if (found >= 0 || reason != null) return found;
            found = Unique(labels, target, false, out reason);
            if (found >= 0 || reason != null) return found;
            reason = "no button matches \"" + target + "\"";
            return -1;
        }

        static int Unique(IList<string> labels, string target, bool exact, out string reason)
        {
            reason = null;
            int hit = -1, count = 0;
            for (int i = 0; i < labels.Count; i++)
            {
                string label = labels[i];
                if (string.IsNullOrEmpty(label)) continue;
                bool match = exact
                    ? string.Equals(label, target, StringComparison.OrdinalIgnoreCase)
                    : label.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!match) continue;
                hit = i;
                count++;
            }
            if (count > 1)
            {
                reason = count + " buttons match \"" + target + "\"; use the path";
                return -1;
            }
            return hit;
        }
    }
}
