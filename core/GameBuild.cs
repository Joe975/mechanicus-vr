using System;

namespace MechanicusVr.Core
{
    // The per-build table. Every hook and hard-coded game detail must be gated on a known build;
    // an unknown build means no hooks (fail closed). Hashes are SHA-256 of whole game files.
    public static class GameBuild
    {
        public const int Unknown = 0;

        // Steam build 14431362, bundleVersion 1.4.11, Unity 2017.4.19f1 (hashed 2026-12-20).
        public const int Steam14431362 = 14431362;
        public const string AssemblyCSharp14431362 = "D7AC0E1FAF36E21039C667597FBBC210CC28EC9CFB1DD3B625B8BF24461EE6E9";
        public const string UnityPlayer14431362 = "8FA27F08816D9FFCCD5A3AFECADEA3E53732202CE1CDB71CD028452A63782B10";
        // Checked by scripts/run.ps1 before launch; the plugin checks the two above.
        public const string Exe14431362 = "84C7334C80BC04D8D2259962FD09A9392A954C7366A3943B00F771EEEEEFAA85";

        // Both files must match one known build. A missing or partial hash is unknown.
        public static int Identify(string assemblyCSharpSha256, string unityPlayerSha256)
        {
            if (Same(assemblyCSharpSha256, AssemblyCSharp14431362) && Same(unityPlayerSha256, UnityPlayer14431362))
                return Steam14431362;
            return Unknown;
        }

        static bool Same(string actual, string expected) =>
            actual != null && string.Equals(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase);
    }
}
