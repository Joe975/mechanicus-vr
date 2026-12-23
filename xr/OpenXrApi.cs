using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MechanicusVr.Xr
{
    // Minimal OpenXR 1.0 + XR_KHR_D3D11_enable bindings for net35 (Unity 2017 Mono), x64 only.
    // Layouts follow openxr.h; XrLayoutTests checks every size and key offset. Ported from the
    // Dawn of War IV VR mod, with function pointers replaced by delegates (net35 has none).
    internal static class XrT
    {
        public const int ExtensionProperties = 2, InstanceCreateInfo = 3, SystemGetInfo = 4, SystemProperties = 5,
            ViewLocateInfo = 6, View = 7, SessionCreateInfo = 8, SwapchainCreateInfo = 9, SessionBeginInfo = 10,
            ViewState = 11, FrameEndInfo = 12, HapticVibration = 13, EventDataBuffer = 16, EventDataInstanceLossPending = 17,
            EventDataSessionStateChanged = 18, ActionStateFloat = 24, ActionStateVector2f = 25, ActionStatePose = 27,
            ActionSetCreateInfo = 28, ActionCreateInfo = 29, InstanceProperties = 32, FrameWaitInfo = 33,
            CompositionLayerProjection = 35, ReferenceSpaceCreateInfo = 37, ActionSpaceCreateInfo = 38,
            ViewConfigurationView = 41, SpaceLocation = 42, FrameState = 44, FrameBeginInfo = 46,
            CompositionLayerProjectionView = 48, InteractionProfileSuggestedBinding = 51,
            EventDataInteractionProfileChanged = 52, InteractionProfileState = 53,
            SwapchainImageAcquireInfo = 55, SwapchainImageWaitInfo = 56, SwapchainImageReleaseInfo = 57,
            ActionStateGetInfo = 58, HapticActionInfo = 59, SessionActionSetsAttachInfo = 60, ActionsSyncInfo = 61,
            GraphicsBindingD3D11 = 1000027000, SwapchainImageD3D11 = 1000027001, GraphicsRequirementsD3D11 = 1000027002;

        public const int FormFactorHmd = 1, ViewConfigStereo = 2, ReferenceSpaceView = 1, ReferenceSpaceLocal = 2,
            ReferenceSpaceStage = 3, BlendOpaque = 1;
        public const long DxgiR8G8B8A8UnormSrgb = 29, DxgiB8G8R8A8UnormSrgb = 91;
        public const ulong UsageColorAttachment = 0x1, UsageSampled = 0x20;
        public const ulong LocationOrientationValid = 0x1, LocationPositionValid = 0x2,
            LocationOrientationTracked = 0x4, LocationPositionTracked = 0x8;
        public const long InfiniteDuration = 0x7fffffffffffffffL;
        public const string D3D11Extension = "XR_KHR_D3D11_enable";

        public static ulong MakeVersion(ulong major, ulong minor, ulong patch) => (major << 48) | (minor << 32) | patch;

        public static unsafe void Put(byte* target, int capacity, string text)
        {
            var bytes = Encoding.ASCII.GetBytes(text ?? "");
            int n = Math.Min(bytes.Length, capacity - 1);
            for (int i = 0; i < n; i++) target[i] = bytes[i];
            target[n] = 0;
        }

        public static unsafe string Get(byte* source, int capacity)
        {
            int n = 0;
            while (n < capacity && source[n] != 0) n++;
            var bytes = new byte[n];
            for (int i = 0; i < n; i++) bytes[i] = source[i];
            return Encoding.ASCII.GetString(bytes);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrPosef
    {
        public float Qx, Qy, Qz, Qw, Px, Py, Pz;
        public static XrPosef Identity { get { var p = new XrPosef(); p.Qw = 1; return p; } }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrFovf { public float AngleLeft, AngleRight, AngleUp, AngleDown; }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct XrApplicationInfo
    {
        public fixed byte ApplicationName[128];
        public uint ApplicationVersion;
        public fixed byte EngineName[128];
        public uint EngineVersion;
        public ulong ApiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrInstanceCreateInfo
    {
        public int Type; public IntPtr Next; public ulong CreateFlags;
        public XrApplicationInfo ApplicationInfo;
        public uint EnabledApiLayerCount; public IntPtr EnabledApiLayerNames;
        public uint EnabledExtensionCount; public IntPtr EnabledExtensionNames;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct XrExtensionProperties
    {
        public int Type; public IntPtr Next; public fixed byte ExtensionName[128]; public uint ExtensionVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct XrInstanceProperties
    {
        public int Type; public IntPtr Next; public ulong RuntimeVersion; public fixed byte RuntimeName[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrSystemGetInfo { public int Type; public IntPtr Next; public int FormFactor; }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct XrSystemProperties
    {
        public int Type; public IntPtr Next; public ulong SystemId; public uint VendorId;
        public fixed byte SystemName[256];
        public uint MaxSwapchainImageHeight, MaxSwapchainImageWidth, MaxLayerCount;
        public uint OrientationTracking, PositionTracking;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrGraphicsRequirementsD3D11
    {
        public int Type; public IntPtr Next; public uint LuidLow; public int LuidHigh; public int MinFeatureLevel;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrGraphicsBindingD3D11 { public int Type; public IntPtr Next; public IntPtr Device; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrSessionCreateInfo { public int Type; public IntPtr Next; public ulong CreateFlags; public ulong SystemId; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrSessionBeginInfo { public int Type; public IntPtr Next; public int PrimaryViewConfigurationType; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrReferenceSpaceCreateInfo { public int Type; public IntPtr Next; public int ReferenceSpaceType; public XrPosef Pose; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrViewConfigurationView
    {
        public int Type; public IntPtr Next;
        public uint RecommendedWidth, MaxWidth, RecommendedHeight, MaxHeight, RecommendedSamples, MaxSamples;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrSwapchainCreateInfo
    {
        public int Type; public IntPtr Next; public ulong CreateFlags; public ulong UsageFlags; public long Format;
        public uint SampleCount, Width, Height, FaceCount, ArraySize, MipCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrSwapchainImageD3D11 { public int Type; public IntPtr Next; public IntPtr Texture; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrInfoHeader { public int Type; public IntPtr Next; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrSwapchainImageWaitInfo { public int Type; public IntPtr Next; public long Timeout; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrFrameState
    {
        public int Type; public IntPtr Next; public long PredictedDisplayTime; public long PredictedDisplayPeriod; public uint ShouldRender;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrViewLocateInfo { public int Type; public IntPtr Next; public int ViewConfigurationType; public long DisplayTime; public ulong Space; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrViewState { public int Type; public IntPtr Next; public ulong ViewStateFlags; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrView { public int Type; public IntPtr Next; public XrPosef Pose; public XrFovf Fov; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrCompositionLayerProjectionView
    {
        public int Type; public IntPtr Next; public XrPosef Pose; public XrFovf Fov;
        public ulong Swapchain; public int OffsetX, OffsetY, ExtentWidth, ExtentHeight; public uint ImageArrayIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrCompositionLayerProjection
    {
        public int Type; public IntPtr Next; public ulong LayerFlags; public ulong Space; public uint ViewCount; public IntPtr Views;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrFrameEndInfo
    {
        public int Type; public IntPtr Next; public long DisplayTime; public int EnvironmentBlendMode; public uint LayerCount; public IntPtr Layers;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct XrEventDataBuffer
    {
        public int Type; public IntPtr Next; public fixed byte Varying[4000];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrEventDataSessionStateChanged
    {
        public int Type; public IntPtr Next; public ulong Session; public int State; public long Time;
    }

    // Actions
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct XrActionSetCreateInfo
    {
        public int Type; public IntPtr Next; public fixed byte Name[64]; public fixed byte Label[128]; public uint Priority;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct XrActionCreateInfo
    {
        public int Type; public IntPtr Next; public fixed byte Name[64]; public int ActionType;
        public uint CountSubactionPaths; public IntPtr SubactionPaths; public fixed byte Label[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrActionSuggestedBinding { public ulong Action, Binding; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrInteractionProfileSuggestedBinding
    {
        public int Type; public IntPtr Next; public ulong InteractionProfile; public uint CountSuggestedBindings; public IntPtr SuggestedBindings;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrSessionActionSetsAttachInfo { public int Type; public IntPtr Next; public uint CountActionSets; public IntPtr ActionSets; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrActiveActionSet { public ulong ActionSet, SubactionPath; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrActionsSyncInfo { public int Type; public IntPtr Next; public uint CountActiveActionSets; public IntPtr ActiveActionSets; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrActionStateGetInfo { public int Type; public IntPtr Next; public ulong Action, SubactionPath; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrHapticActionInfo { public int Type; public IntPtr Next; public ulong Action, SubactionPath; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrHapticVibration { public int Type; public IntPtr Next; public long Duration; public float Frequency, Amplitude; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrActionStatePose { public int Type; public IntPtr Next; public uint IsActive; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrActionStateFloat
    {
        public int Type; public IntPtr Next; public float CurrentState; public uint ChangedSinceLastSync; public long LastChangeTime; public uint IsActive;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrActionStateVector2f
    {
        public int Type; public IntPtr Next; public float X, Y; public uint ChangedSinceLastSync; public long LastChangeTime; public uint IsActive;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrActionSpaceCreateInfo { public int Type; public IntPtr Next; public ulong Action, SubactionPath; public XrPosef PoseInActionSpace; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrSpaceLocation { public int Type; public IntPtr Next; public ulong LocationFlags; public XrPosef Pose; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XrInteractionProfileState { public int Type; public IntPtr Next; public ulong InteractionProfile; }

    internal sealed class XrException : Exception
    {
        public readonly int Result;
        public readonly string Call;
        public XrException(string call, int result)
            : base(call + " failed: " + Core.XrResults.Name(result)) { Call = call; Result = result; }
    }

    // Delegates for the OpenXR entry points (all return XrResult).
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnGetInstanceProcAddr(ulong instance, byte* name, IntPtr* function);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnEnumerateInstanceExtensionProperties(byte* layerName, uint capacity, uint* count, XrExtensionProperties* properties);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnCreateInstance(XrInstanceCreateInfo* info, ulong* instance);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate int PfnDestroyHandle(ulong handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnGetInstanceProperties(ulong instance, XrInstanceProperties* properties);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnGetSystem(ulong instance, XrSystemGetInfo* info, ulong* systemId);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnGetSystemProperties(ulong instance, ulong systemId, XrSystemProperties* properties);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnGetD3D11GraphicsRequirements(ulong instance, ulong systemId, XrGraphicsRequirementsD3D11* requirements);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnCreateSession(ulong instance, XrSessionCreateInfo* info, ulong* session);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnPollEvent(ulong instance, XrEventDataBuffer* buffer);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnBeginSession(ulong session, XrSessionBeginInfo* info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnCreateReferenceSpace(ulong session, XrReferenceSpaceCreateInfo* info, ulong* space);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnEnumerateViewConfigurationViews(ulong instance, ulong systemId, int viewConfigurationType, uint capacity, uint* count, XrViewConfigurationView* views);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnEnumerateSwapchainFormats(ulong session, uint capacity, uint* count, long* formats);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnCreateSwapchain(ulong session, XrSwapchainCreateInfo* info, ulong* swapchain);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnEnumerateSwapchainImages(ulong swapchain, uint capacity, uint* count, XrSwapchainImageD3D11* images);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnWaitFrame(ulong session, XrInfoHeader* info, XrFrameState* state);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnBeginFrame(ulong session, XrInfoHeader* info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnEndFrame(ulong session, XrFrameEndInfo* info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnLocateViews(ulong session, XrViewLocateInfo* info, XrViewState* state, uint capacity, uint* count, XrView* views);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnAcquireSwapchainImage(ulong swapchain, XrInfoHeader* info, uint* index);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnWaitSwapchainImage(ulong swapchain, XrSwapchainImageWaitInfo* info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnReleaseSwapchainImage(ulong swapchain, XrInfoHeader* info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnStringToPath(ulong instance, byte* text, ulong* path);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnPathToString(ulong instance, ulong path, uint capacity, uint* count, byte* buffer);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnCreateActionSet(ulong instance, XrActionSetCreateInfo* info, ulong* actionSet);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnCreateAction(ulong actionSet, XrActionCreateInfo* info, ulong* action);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnSuggestBindings(ulong instance, XrInteractionProfileSuggestedBinding* suggested);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnAttachActionSets(ulong session, XrSessionActionSetsAttachInfo* info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnSyncActions(ulong session, XrActionsSyncInfo* info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnGetActionStatePose(ulong session, XrActionStateGetInfo* info, XrActionStatePose* state);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnGetActionStateFloat(ulong session, XrActionStateGetInfo* info, XrActionStateFloat* state);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnGetActionStateVector2f(ulong session, XrActionStateGetInfo* info, XrActionStateVector2f* state);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnApplyHapticFeedback(ulong session, XrHapticActionInfo* info, XrHapticVibration* vibration);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnCreateActionSpace(ulong session, XrActionSpaceCreateInfo* info, ulong* space);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnLocateSpace(ulong space, ulong baseSpace, long time, XrSpaceLocation* location);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal unsafe delegate int PfnGetCurrentInteractionProfile(ulong session, ulong topLevelUserPath, XrInteractionProfileState* state);

    internal static class Kernel32
    {
        public const uint LoadWithAlteredSearchPath = 0x8;
        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr LoadLibraryExW(string path, IntPtr reserved, uint flags);
        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Ansi, BestFitMapping = false)]
        public static extern IntPtr GetProcAddress(IntPtr module, string name);
    }

    // The loader's entry points. Instance functions are fetched through xrGetInstanceProcAddr.
    // Delegates are kept in fields so the GC never collects a live thunk.
    internal sealed unsafe class OpenXrApi
    {
        public readonly string LoaderPath;
        readonly PfnGetInstanceProcAddr getProc;
        public readonly PfnEnumerateInstanceExtensionProperties EnumerateInstanceExtensionProperties;
        public readonly PfnCreateInstance CreateInstance;

        public PfnDestroyHandle DestroyInstance, DestroySession, DestroySpace, DestroySwapchain, EndSession, RequestExitSession;
        public PfnGetInstanceProperties GetInstanceProperties;
        public PfnGetSystem GetSystem;
        public PfnGetSystemProperties GetSystemProperties;
        public PfnGetD3D11GraphicsRequirements GetD3D11GraphicsRequirements;
        public PfnCreateSession CreateSession;
        public PfnPollEvent PollEvent;
        public PfnBeginSession BeginSession;
        public PfnCreateReferenceSpace CreateReferenceSpace;
        public PfnEnumerateViewConfigurationViews EnumerateViewConfigurationViews;
        public PfnEnumerateSwapchainFormats EnumerateSwapchainFormats;
        public PfnCreateSwapchain CreateSwapchain;
        public PfnEnumerateSwapchainImages EnumerateSwapchainImages;
        public PfnWaitFrame WaitFrame;
        public PfnBeginFrame BeginFrame;
        public PfnEndFrame EndFrame;
        public PfnLocateViews LocateViews;
        public PfnAcquireSwapchainImage AcquireSwapchainImage;
        public PfnWaitSwapchainImage WaitSwapchainImage;
        public PfnReleaseSwapchainImage ReleaseSwapchainImage;
        public PfnStringToPath StringToPath;
        public PfnPathToString PathToString;
        public PfnCreateActionSet CreateActionSet;
        public PfnCreateAction CreateAction;
        public PfnSuggestBindings SuggestInteractionProfileBindings;
        public PfnAttachActionSets AttachSessionActionSets;
        public PfnSyncActions SyncActions;
        public PfnGetActionStatePose GetActionStatePose;
        public PfnGetActionStateFloat GetActionStateFloat;
        public string InputError { get; private set; }
        public PfnGetActionStateVector2f GetActionStateVector2f;
        public PfnCreateActionSpace CreateActionSpace;
        // Null when the runtime has none. Input works without it.
        public PfnApplyHapticFeedback ApplyHapticFeedback;
        public PfnLocateSpace LocateSpace;
        public PfnGetCurrentInteractionProfile GetCurrentInteractionProfile;

        public OpenXrApi(string loaderPath)
        {
            LoaderPath = loaderPath;
            var lib = Kernel32.LoadLibraryExW(loaderPath, IntPtr.Zero, Kernel32.LoadWithAlteredSearchPath);
            if (lib == IntPtr.Zero)
                throw new InvalidOperationException("Could not load the OpenXR loader " + loaderPath + " (Win32 error " + Marshal.GetLastWin32Error() + ")");
            var gp = Kernel32.GetProcAddress(lib, "xrGetInstanceProcAddr");
            if (gp == IntPtr.Zero) throw new InvalidOperationException(loaderPath + " has no xrGetInstanceProcAddr: not an OpenXR loader");
            getProc = (PfnGetInstanceProcAddr)Marshal.GetDelegateForFunctionPointer(gp, typeof(PfnGetInstanceProcAddr));
            EnumerateInstanceExtensionProperties = Proc<PfnEnumerateInstanceExtensionProperties>(0, "xrEnumerateInstanceExtensionProperties");
            CreateInstance = Proc<PfnCreateInstance>(0, "xrCreateInstance");
        }

        public T Proc<T>(ulong instance, string name) where T : class
        {
            var bytes = Encoding.ASCII.GetBytes(name + "\0");
            IntPtr fn;
            fixed (byte* p = bytes) Check(getProc(instance, p, &fn), "xrGetInstanceProcAddr " + name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(fn, typeof(T));
        }

        public void LoadInstanceFunctions(ulong i)
        {
            DestroyInstance = Proc<PfnDestroyHandle>(i, "xrDestroyInstance");
            DestroySession = Proc<PfnDestroyHandle>(i, "xrDestroySession");
            DestroySpace = Proc<PfnDestroyHandle>(i, "xrDestroySpace");
            DestroySwapchain = Proc<PfnDestroyHandle>(i, "xrDestroySwapchain");
            EndSession = Proc<PfnDestroyHandle>(i, "xrEndSession");
            RequestExitSession = Proc<PfnDestroyHandle>(i, "xrRequestExitSession");
            GetInstanceProperties = Proc<PfnGetInstanceProperties>(i, "xrGetInstanceProperties");
            GetSystem = Proc<PfnGetSystem>(i, "xrGetSystem");
            GetSystemProperties = Proc<PfnGetSystemProperties>(i, "xrGetSystemProperties");
            GetD3D11GraphicsRequirements = Proc<PfnGetD3D11GraphicsRequirements>(i, "xrGetD3D11GraphicsRequirementsKHR");
            CreateSession = Proc<PfnCreateSession>(i, "xrCreateSession");
            PollEvent = Proc<PfnPollEvent>(i, "xrPollEvent");
            BeginSession = Proc<PfnBeginSession>(i, "xrBeginSession");
            CreateReferenceSpace = Proc<PfnCreateReferenceSpace>(i, "xrCreateReferenceSpace");
            EnumerateViewConfigurationViews = Proc<PfnEnumerateViewConfigurationViews>(i, "xrEnumerateViewConfigurationViews");
            EnumerateSwapchainFormats = Proc<PfnEnumerateSwapchainFormats>(i, "xrEnumerateSwapchainFormats");
            CreateSwapchain = Proc<PfnCreateSwapchain>(i, "xrCreateSwapchain");
            EnumerateSwapchainImages = Proc<PfnEnumerateSwapchainImages>(i, "xrEnumerateSwapchainImages");
            WaitFrame = Proc<PfnWaitFrame>(i, "xrWaitFrame");
            BeginFrame = Proc<PfnBeginFrame>(i, "xrBeginFrame");
            EndFrame = Proc<PfnEndFrame>(i, "xrEndFrame");
            LocateViews = Proc<PfnLocateViews>(i, "xrLocateViews");
            AcquireSwapchainImage = Proc<PfnAcquireSwapchainImage>(i, "xrAcquireSwapchainImage");
            WaitSwapchainImage = Proc<PfnWaitSwapchainImage>(i, "xrWaitSwapchainImage");
            ReleaseSwapchainImage = Proc<PfnReleaseSwapchainImage>(i, "xrReleaseSwapchainImage");
            try { LoadInputFunctions(i); }
            catch (XrException e) { InputError = e.Message; }
        }

        void LoadInputFunctions(ulong i)
        {
            GetActionStatePose = Proc<PfnGetActionStatePose>(i, "xrGetActionStatePose");
            StringToPath = Proc<PfnStringToPath>(i, "xrStringToPath");
            PathToString = Proc<PfnPathToString>(i, "xrPathToString");
            CreateActionSet = Proc<PfnCreateActionSet>(i, "xrCreateActionSet");
            CreateAction = Proc<PfnCreateAction>(i, "xrCreateAction");
            SuggestInteractionProfileBindings = Proc<PfnSuggestBindings>(i, "xrSuggestInteractionProfileBindings");
            AttachSessionActionSets = Proc<PfnAttachActionSets>(i, "xrAttachSessionActionSets");
            SyncActions = Proc<PfnSyncActions>(i, "xrSyncActions");
            GetActionStateFloat = Proc<PfnGetActionStateFloat>(i, "xrGetActionStateFloat");
            GetActionStateVector2f = Proc<PfnGetActionStateVector2f>(i, "xrGetActionStateVector2f");
            CreateActionSpace = Proc<PfnCreateActionSpace>(i, "xrCreateActionSpace");
            LocateSpace = Proc<PfnLocateSpace>(i, "xrLocateSpace");
            GetCurrentInteractionProfile = Proc<PfnGetCurrentInteractionProfile>(i, "xrGetCurrentInteractionProfile");
            try { ApplyHapticFeedback = Proc<PfnApplyHapticFeedback>(i, "xrApplyHapticFeedback"); }
            catch (XrException) { }
        }

        public static int Check(int result, string call)
        {
            if (result < 0) throw new XrException(call, result);
            return result;
        }

        public ulong Path(ulong instance, string text)
        {
            var bytes = Encoding.ASCII.GetBytes(text + "\0");
            ulong path;
            fixed (byte* p = bytes) Check(StringToPath(instance, p, &path), "xrStringToPath " + text);
            return path;
        }

        public string PathString(ulong instance, ulong path)
        {
            if (path == 0) return "";
            var buffer = new byte[256];
            uint count;
            fixed (byte* p = buffer) Check(PathToString(instance, path, (uint)buffer.Length, &count, p), "xrPathToString");
            return Encoding.ASCII.GetString(buffer, 0, count > 0 ? (int)count - 1 : 0);
        }
    }
}
