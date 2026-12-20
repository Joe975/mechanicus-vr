using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MechanicusVr.Core
{
    public enum XrState { Unknown = 0, Idle = 1, Ready = 2, Synchronized = 3, Visible = 4, Focused = 5, Stopping = 6, LossPending = 7, Exiting = 8 }

    public enum XrCommand { None, Begin, End, Destroy }

    // The OpenXR session state machine (spec section 9.3) without the runtime: feed it each
    // XrEventDataSessionStateChanged and do what it returns. Frames are submitted only while
    // running; controller input counts only while focused.
    public class XrLifecycle
    {
        public XrState State { get; private set; }
        public bool Running { get; private set; }
        public bool Ended { get; private set; }   // Exiting or LossPending: tear the session down

        public bool SubmitFrames => Running;
        public bool InputActive => Running && State == XrState.Focused;

        public XrCommand OnState(XrState next) => OnState(next, null);

        // Drain any in-flight frame before committing a real session
        // transition. A failed drain must leave the previous state intact.
        internal XrCommand OnState(XrState next, Action beforeSessionChange)
        {
            XrCommand command = XrCommand.None;
            switch (next)
            {
                case XrState.Ready:
                    if (!Running && !Ended) command = XrCommand.Begin;
                    break;
                case XrState.Stopping:
                    if (Running) command = XrCommand.End;
                    break;
                case XrState.Exiting:
                case XrState.LossPending:
                    if (!Ended) command = XrCommand.Destroy;
                    break;
            }
            if (command != XrCommand.None)
            {
                beforeSessionChange?.Invoke();
                Running = command == XrCommand.Begin;
                if (command == XrCommand.Destroy) Ended = true;
            }
            State = next;
            return command;
        }
    }

    // XrResult codes (openxr.h, OpenXR 1.0) the mod handles, and names for logs.
    public static class XrResults
    {
        public const int Success = 0, TimeoutExpired = 1, SessionLossPending = 3, EventUnavailable = 4,
            SessionNotFocused = 8, FrameDiscarded = 9;
        public const int ValidationFailure = -1, RuntimeFailure = -2, InitializationFailed = -6,
            FunctionUnsupported = -7, ExtensionNotPresent = -9, HandleInvalid = -12, InstanceLost = -13,
            SessionNotRunning = -16, SessionLost = -17, PathUnsupported = -22,
            SwapchainFormatUnsupported = -26, FormFactorUnavailable = -35, GraphicsDeviceInvalid = -38,
            GraphicsRequirementsCallMissing = -50, RuntimeUnavailable = -51;

        static readonly Dictionary<int, string> names = new Dictionary<int, string>
        {
            { 0, "XR_SUCCESS" }, { 1, "XR_TIMEOUT_EXPIRED" }, { 3, "XR_SESSION_LOSS_PENDING" },
            { 4, "XR_EVENT_UNAVAILABLE" }, { 7, "XR_SPACE_BOUNDS_UNAVAILABLE" },
            { 8, "XR_SESSION_NOT_FOCUSED" }, { 9, "XR_FRAME_DISCARDED" },
            { -1, "XR_ERROR_VALIDATION_FAILURE" }, { -2, "XR_ERROR_RUNTIME_FAILURE" },
            { -3, "XR_ERROR_OUT_OF_MEMORY" }, { -4, "XR_ERROR_API_VERSION_UNSUPPORTED" },
            { -6, "XR_ERROR_INITIALIZATION_FAILED" }, { -7, "XR_ERROR_FUNCTION_UNSUPPORTED" },
            { -8, "XR_ERROR_FEATURE_UNSUPPORTED" }, { -9, "XR_ERROR_EXTENSION_NOT_PRESENT" },
            { -10, "XR_ERROR_LIMIT_REACHED" }, { -11, "XR_ERROR_SIZE_INSUFFICIENT" },
            { -12, "XR_ERROR_HANDLE_INVALID" }, { -13, "XR_ERROR_INSTANCE_LOST" },
            { -14, "XR_ERROR_SESSION_RUNNING" }, { -16, "XR_ERROR_SESSION_NOT_RUNNING" },
            { -17, "XR_ERROR_SESSION_LOST" }, { -18, "XR_ERROR_SYSTEM_INVALID" },
            { -19, "XR_ERROR_PATH_INVALID" }, { -22, "XR_ERROR_PATH_UNSUPPORTED" },
            { -26, "XR_ERROR_SWAPCHAIN_FORMAT_UNSUPPORTED" }, { -27, "XR_ERROR_ACTION_TYPE_MISMATCH" },
            { -28, "XR_ERROR_SESSION_NOT_READY" }, { -29, "XR_ERROR_SESSION_NOT_STOPPING" },
            { -30, "XR_ERROR_TIME_INVALID" }, { -31, "XR_ERROR_REFERENCE_SPACE_UNSUPPORTED" },
            { -32, "XR_ERROR_FILE_ACCESS_ERROR" }, { -33, "XR_ERROR_FILE_CONTENTS_INVALID" },
            { -34, "XR_ERROR_FORM_FACTOR_UNSUPPORTED" }, { -35, "XR_ERROR_FORM_FACTOR_UNAVAILABLE" },
            { -36, "XR_ERROR_API_LAYER_NOT_PRESENT" }, { -37, "XR_ERROR_CALL_ORDER_INVALID" },
            { -38, "XR_ERROR_GRAPHICS_DEVICE_INVALID" }, { -39, "XR_ERROR_POSE_INVALID" },
            { -41, "XR_ERROR_VIEW_CONFIGURATION_TYPE_UNSUPPORTED" },
            { -46, "XR_ERROR_ACTIONSET_NOT_ATTACHED" }, { -47, "XR_ERROR_ACTIONSETS_ALREADY_ATTACHED" },
            { -50, "XR_ERROR_GRAPHICS_REQUIREMENTS_CALL_MISSING" }, { -51, "XR_ERROR_RUNTIME_UNAVAILABLE" },
        };

        public static string Name(int result)
        {
            string name;
            return names.TryGetValue(result, out name) ? name : "XrResult " + result;
        }

        // Errors that mean "no headset or runtime right now": retry later instead of giving up.
        public static bool Transient(int result) =>
            result == FormFactorUnavailable || result == RuntimeUnavailable;
    }

    // Finds an openxr_loader.dll to load. The Khronos loader itself picks the active runtime
    // (registry ActiveRuntime or XR_RUNTIME_JSON); any loader works with any runtime, so the
    // order is: the setting, a loader shipped next to the plugin, then one in the active
    // runtime's folders (SteamVR ships bin\win64\openxr_loader.dll). Nothing found: VR stays off.
    public static class XrLoaderLocator
    {
        public const string LoaderName = "openxr_loader.dll";

        public static List<string> Candidates(string setting, string pluginDir, string runtimeManifest, string manifestText)
        {
            var list = new List<string>();
            if (!string.IsNullOrEmpty(setting) && setting.Trim().Length > 0)
            {
                list.Add(setting.Trim());
                return list;   // an explicit path is never second-guessed
            }
            if (!string.IsNullOrEmpty(pluginDir)) list.Add(Path.Combine(pluginDir, LoaderName));
            if (!string.IsNullOrEmpty(runtimeManifest))
            {
                string dir = Path.GetDirectoryName(runtimeManifest);
                if (!string.IsNullOrEmpty(dir))
                {
                    list.Add(Path.Combine(Path.Combine(Path.Combine(dir, "bin"), "win64"), LoaderName));
                    list.Add(Path.Combine(dir, LoaderName));
                    string lib = LibraryPath(manifestText);
                    if (!string.IsNullOrEmpty(lib))
                    {
                        string libDir = Path.GetDirectoryName(Path.IsPathRooted(lib) ? lib : Path.Combine(dir, lib));
                        if (!string.IsNullOrEmpty(libDir))
                        {
                            list.Add(Path.Combine(libDir, LoaderName));
                            list.Add(Path.Combine(Path.Combine(libDir, "win64"), LoaderName));
                        }
                    }
                }
            }
            var unique = new List<string>();
            foreach (var p in list)
                if (!unique.Exists(u => string.Equals(u, p, StringComparison.OrdinalIgnoreCase))) unique.Add(p);
            return unique;
        }

        public static string Find(List<string> candidates, Func<string, bool> exists)
        {
            foreach (var c in candidates) if (exists(c)) return c;
            return null;
        }

        // runtime.library_path from a runtime manifest, without a JSON library (net35).
        public static string LibraryPath(string manifestText)
        {
            if (string.IsNullOrEmpty(manifestText)) return null;
            int key = manifestText.IndexOf("\"library_path\"", StringComparison.Ordinal);
            if (key < 0) return null;
            int colon = manifestText.IndexOf(':', key + 14);
            if (colon < 0) return null;
            int open = manifestText.IndexOf('"', colon + 1);
            if (open < 0) return null;
            var sb = new StringBuilder();
            for (int i = open + 1; i < manifestText.Length; i++)
            {
                char c = manifestText[i];
                if (c == '"') return sb.ToString();
                if (c == '\\' && i + 1 < manifestText.Length)
                {
                    sb.Append(manifestText[++i]);   // \\ \" \/ (the only escapes paths use)
                    continue;
                }
                sb.Append(c);
            }
            return null;
        }
    }
}
