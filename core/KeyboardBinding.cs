using System;

namespace MechanicusVr.Core
{
    // Steam 14431362 UIKeyBindingItem.Update polls KeyCode, skips Escape and
    // rejects any already-bound code (including its own). It then refreshes
    // the label and closes the listener on both success and duplicate.
    internal sealed class KeyboardBinding
    {
        public static bool SettingsLayer(int build, string context) =>
            build == GameBuild.Steam14431362 && context != null &&
            (Settings(build,context) || context.StartsWith("GameContextSettings ",StringComparison.Ordinal) ||
             context.Contains(" GameContextSettings "));

        public static bool Settings(int build, string context) =>
            build == GameBuild.Steam14431362 && context != null &&
            (context == "GameContextSettings:panel" ||
             context.EndsWith(" GameContextSettings:panel", StringComparison.Ordinal));

        public static string Code(char cap)
        {
            if (cap >= 'A' && cap <= 'Z') return cap.ToString();
            if (cap >= '0' && cap <= '9') return "Alpha" + cap;
            if (cap == ' ') return "Space";
            if (cap == KeyGrid.Erase) return "Backspace";
            return null;
        }

        // Only keys with an unambiguous single window message. No modifiers,
        // shortcuts, OEM punctuation, driver strings or arbitrary virtual keys.
        public static int VirtualKey(string code)
        {
            if (string.IsNullOrEmpty(code)) return 0;
            if (code.Length == 1 && code[0] >= 'A' && code[0] <= 'Z') return code[0];
            if (code.Length == 6 && code.StartsWith("Alpha", StringComparison.Ordinal) &&
                code[5] >= '0' && code[5] <= '9') return code[5];
            return code == "Space" || code == "Backspace" ? KeyNames.VirtualKey(code) : 0;
        }

        public string Before { get; private set; }
        public string Requested { get; private set; }
        public bool Cancel { get; private set; }
        public bool Busy { get; private set; }
        public bool OwesUp { get; private set; }
        public bool SawDown { get; private set; }
        public bool SawUp { get; private set; }
        float started;
        int vk;

        public bool Begin(char cap, string before, string duplicate, float now, Func<int,bool,bool> post)
        {
            if (Busy || string.IsNullOrEmpty(before)) return false;
            Before = before;
            Cancel = cap == KeyGrid.Cancel;
            Requested = Cancel ? (VirtualKey(before) != 0 ? before : duplicate) : Code(cap);
            vk = VirtualKey(Requested);
            if (vk == 0 || !post(vk, false)) return false;
            Busy = OwesUp = true;
            SawDown = SawUp = false;
            started = now;
            return true;
        }

        // Only retry an owed up, always to the original game window.
        public void Reset(Func<int,bool,bool> post)
        {
            if (OwesUp && post(vk, true)) OwesUp = false;
            Busy = OwesUp;
        }

        // Input is sampled before this Update's messages. Never infer success
        // from a post, a key edge alone or a stale label behind the prompt.
        public string Poll(Func<int,bool,bool> post, float now, float timeout, bool sameRow,
            bool down, bool held, bool up, bool closed, bool duplicate, string label)
        {
            if (!Busy) return null;
            if (!OwesUp && SawDown) SawUp |= up;
            SawDown |= down;
            if (OwesUp && post(vk,true)) OwesUp = false;
            if (OwesUp) return null;
            if (!sameRow) { Busy = false; return "lost"; }
            if (closed && SawDown && SawUp && !held)
            {
                Busy = false;
                if (Cancel) return label == Before ? "kept" : "mismatch";
                if (label == Before && (duplicate || Requested == Before)) return "duplicate";
                return label == Requested && !duplicate ? "bound" : "mismatch";
            }
            if (now - started < timeout) return null;
            Busy = false;
            return "unverified";
        }
    }
}
