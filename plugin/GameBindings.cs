using System;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    // Main thread only. Use the same live preferences as the pinned game,
    // independent of settings-window labels or the language of the UI.
    internal static class GameBindings
    {
        static readonly Func<string, int, int> Read = ReadInt;

        static int ReadInt(string name, int fallback)
        {
            try { return PlayerPrefs.GetInt(name, fallback); }
            catch (Exception) { return fallback; }
        }

        internal static PanBindings Pan(int build) => GameBindingLookup.Pan(build, Read);

        // Keep the original key through release. For extended keys use
        // GameBindingLookup.KeyLParam(vk, scan, up) when posting to the game.
        internal static bool TryNoosphere(int build, out KeyCode key, out int vk)
        {
            bool valid = GameBindingLookup.TryNoosphere(build, Read, out var code, out vk);
            key = (KeyCode)code;
            return valid;
        }
    }
}
