using System;

namespace MechanicusVr.Core
{
    // PlayerPrefs stores Unity KeyCode integers, not Windows virtual keys.
    // Keep the original codes for Unity readback. Never guess a missing binding.
    internal readonly struct PanBindings
    {
        public readonly int Left, Right, Down, Up;

        public PanBindings(int left, int right, int down, int up)
        {
            Left = left;
            Right = right;
            Down = down;
            Up = up;
        }

        public bool Valid => GameBindingLookup.VirtualKey(Left) != 0 && GameBindingLookup.VirtualKey(Right) != 0 &&
            GameBindingLookup.VirtualKey(Down) != 0 && GameBindingLookup.VirtualKey(Up) != 0 &&
            Left != Right && Left != Down && Left != Up && Right != Down && Right != Up && Down != Up;

        public bool Same(PanBindings other) =>
            Left == other.Left && Right == other.Right && Down == other.Down && Up == other.Up;
    }

    internal static class GameBindingLookup
    {
        // Steam 14431362, GameConfigKeyBinding.GameAction. Unity supplies the
        // platform-specific suffix, so use the original names verbatim.
        public static PanBindings Pan(int build, Func<string, int, int> read)
        {
            if (build != GameBuild.Steam14431362) return default;
            return new PanBindings(read("BINDING_PanCameraLeft", 0), read("BINDING_PanCameraRight", 0),
                read("BINDING_PanCameraDown", 0), read("BINDING_PanCameraUp", 0));
        }

        public static bool TryNoosphere(int build, Func<string, int, int> read, out int code, out int vk)
        {
            code = build == GameBuild.Steam14431362 ? read("BINDING_ActionNoosphere", 0) : 0;
            vk = VirtualKey(code);
            if (vk != 0) return true;
            code = 0;
            return false;
        }

        // Only ordinary single keys with a known window message. No Escape,
        // modifiers, OEM/layout punctuation, keypad or controller codes.
        public static int VirtualKey(int code)
        {
            if (code >= 'a' && code <= 'z') return code - 'a' + 'A';
            if (code >= '0' && code <= '9' || code == ' ' || code == '\b') return code;
            switch (code)
            {
                case 273: return 0x26; // UpArrow
                case 274: return 0x28; // DownArrow
                case 275: return 0x27; // RightArrow
                case 276: return 0x25; // LeftArrow
                default: return 0;
            }
        }

        // Arrow keys share scan codes with the numeric keypad.
        public static int KeyLParam(int vk, int scan, bool up) =>
            KeyNames.KeyLParam(scan, up) | (vk >= 0x25 && vk <= 0x28 ? 1 << 24 : 0);
    }
}
