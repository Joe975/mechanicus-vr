using System;
using System.Collections.Generic;
using System.IO;
using MechanicusVr.Core;

namespace MechanicusVr.Xr
{
    // Where the active OpenXR runtime is, and which loader DLL to use (XrLoaderLocator).
    internal static class XrRuntimeInfo
    {
        public static string ActiveRuntimeManifest()
        {
            string env = Environment.GetEnvironmentVariable("XR_RUNTIME_JSON");
            if (!string.IsNullOrEmpty(env)) return env;
            try
            {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Khronos\OpenXR\1"))
                    return key == null ? null : key.GetValue("ActiveRuntime") as string;
            }
            catch (Exception) { return null; }
        }

        public static string FindLoader(string setting, string pluginDir, out string manifest, out List<string> tried)
        {
            manifest = ActiveRuntimeManifest();
            string text = null;
            try { if (!string.IsNullOrEmpty(manifest) && File.Exists(manifest)) text = File.ReadAllText(manifest); }
            catch (Exception) { }
            tried = XrLoaderLocator.Candidates(setting, pluginDir, manifest, text);
            return XrLoaderLocator.Find(tried, File.Exists);
        }
    }
}
