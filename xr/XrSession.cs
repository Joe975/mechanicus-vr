using System;
using System.Collections.Generic;
using MechanicusVr.Core;

namespace MechanicusVr.Xr
{
    // One OpenXR instance + D3D11 session + a stereo swapchain pair + the tabletop action set.
    // Construction either completes or throws (XrException or InvalidOperationException) after
    // releasing what it made: the caller logs the failure and leaves VR off (fail closed).
    // No Unity calls: the D3D11 device comes from the caller (Unity's, or the harness's own).
    internal sealed unsafe class XrSession : IDisposable
    {
        public readonly OpenXrApi Api;
        public ulong Instance { get; private set; }
        public ulong SystemId { get; private set; }
        public ulong Session { get; private set; }
        public ulong Space { get; private set; }
        public readonly ulong[] Swapchains = new ulong[2];
        public readonly IntPtr[][] Images = new IntPtr[2][];
        public int Width { get; private set; }
        public int Height { get; private set; }
        public long Format { get; private set; }
        public string RuntimeName { get; private set; }
        public string RuntimeVersion { get; private set; }
        public string SystemName { get; private set; }
        public List<long> Formats { get; private set; }
        public XrGraphicsRequirementsD3D11 Requirements { get; private set; }
        public readonly XrLifecycle Life = new XrLifecycle();
        public XrInput Input { get; private set; }
        public bool ViewsTracked { get; private set; }
        bool lostFocus, profileChanged;
        public bool InputInterrupted(bool virtualHands) => lostFocus || (!virtualHands && profileChanged);

        readonly Action<string> log;

        // Instance and system only: what the runtime and headset are. Throws if no runtime.
        public XrSession(string loaderPath, Action<string> log)
        {
            this.log = log ?? (s => { });
            Api = new OpenXrApi(loaderPath);
            try { CreateInstance(); }
            catch { Dispose(); throw; }
        }

        public static List<string> InstanceExtensions(OpenXrApi api)
        {
            uint count;
            OpenXrApi.Check(api.EnumerateInstanceExtensionProperties(null, 0, &count, null), "xrEnumerateInstanceExtensionProperties");
            var props = new XrExtensionProperties[count];
            for (int i = 0; i < count; i++) props[i].Type = XrT.ExtensionProperties;
            var names = new List<string>();
            if (count == 0) return names;
            fixed (XrExtensionProperties* p = props)
            {
                OpenXrApi.Check(api.EnumerateInstanceExtensionProperties(null, count, &count, p), "xrEnumerateInstanceExtensionProperties");
                for (int i = 0; i < count; i++) names.Add(XrT.Get(p[i].ExtensionName, 128));
            }
            return names;
        }

        void CreateInstance()
        {
            var extensions = InstanceExtensions(Api);
            if (!extensions.Contains(XrT.D3D11Extension))
                throw new InvalidOperationException("The active OpenXR runtime lacks " + XrT.D3D11Extension + " (has " + string.Join(", ", extensions.ToArray()) + ")");

            var ext = System.Runtime.InteropServices.Marshal.StringToHGlobalAnsi(XrT.D3D11Extension);
            try
            {
                var extList = stackalloc IntPtr[1];
                extList[0] = ext;
                var create = new XrInstanceCreateInfo { Type = XrT.InstanceCreateInfo, EnabledExtensionCount = 1, EnabledExtensionNames = (IntPtr)extList };
                XrT.Put(create.ApplicationInfo.ApplicationName, 128, "MechanicusVR");
                XrT.Put(create.ApplicationInfo.EngineName, 128, "Unity 2017.4");
                create.ApplicationInfo.ApplicationVersion = 1;
                create.ApplicationInfo.ApiVersion = XrT.MakeVersion(1, 0, 0);
                ulong inst;
                OpenXrApi.Check(Api.CreateInstance(&create, &inst), "xrCreateInstance");
                Instance = inst;
            }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(ext); }
            Api.LoadInstanceFunctions(Instance);

            var ip = new XrInstanceProperties { Type = XrT.InstanceProperties };
            OpenXrApi.Check(Api.GetInstanceProperties(Instance, &ip), "xrGetInstanceProperties");
            RuntimeName = XrT.Get(ip.RuntimeName, 128);
            RuntimeVersion = (ip.RuntimeVersion >> 48) + "." + ((ip.RuntimeVersion >> 32) & 0xffff) + "." + (ip.RuntimeVersion & 0xffffffff);

            var sysInfo = new XrSystemGetInfo { Type = XrT.SystemGetInfo, FormFactor = XrT.FormFactorHmd };
            ulong sys;
            OpenXrApi.Check(Api.GetSystem(Instance, &sysInfo, &sys), "xrGetSystem");   // -35: headset off or unplugged
            SystemId = sys;
            var sp = new XrSystemProperties { Type = XrT.SystemProperties };
            OpenXrApi.Check(Api.GetSystemProperties(Instance, SystemId, &sp), "xrGetSystemProperties");
            SystemName = XrT.Get(sp.SystemName, 256);

            // Must precede xrCreateSession (XR_ERROR_GRAPHICS_REQUIREMENTS_CALL_MISSING otherwise).
            var req = new XrGraphicsRequirementsD3D11 { Type = XrT.GraphicsRequirementsD3D11 };
            OpenXrApi.Check(Api.GetD3D11GraphicsRequirements(Instance, SystemId, &req), "xrGetD3D11GraphicsRequirementsKHR");
            Requirements = req;
            log("OpenXR runtime " + RuntimeName + " " + RuntimeVersion + ", system \"" + SystemName + "\", adapter LUID " +
                req.LuidHigh.ToString("X8") + ":" + req.LuidLow.ToString("X8") + ", min feature level 0x" + req.MinFeatureLevel.ToString("X"));
        }

        // Session, local reference space, swapchains and actions on the given D3D11 device.
        public void Start(IntPtr device, float renderScale)
        {
            if (device == IntPtr.Zero) throw new InvalidOperationException("no D3D11 device");
            var binding = new XrGraphicsBindingD3D11 { Type = XrT.GraphicsBindingD3D11, Device = device };
            var info = new XrSessionCreateInfo { Type = XrT.SessionCreateInfo, Next = (IntPtr)(&binding), SystemId = SystemId };
            ulong s;
            OpenXrApi.Check(Api.CreateSession(Instance, &info, &s), "xrCreateSession");
            Session = s;

            // Seated tabletop: the LOCAL space (origin at the head when the app started; recentre resets it).
            var spaceInfo = new XrReferenceSpaceCreateInfo { Type = XrT.ReferenceSpaceCreateInfo, ReferenceSpaceType = XrT.ReferenceSpaceLocal, Pose = XrPosef.Identity };
            ulong space;
            OpenXrApi.Check(Api.CreateReferenceSpace(Session, &spaceInfo, &space), "xrCreateReferenceSpace");
            Space = space;

            uint count;
            var views = stackalloc XrViewConfigurationView[2];
            views[0].Type = views[1].Type = XrT.ViewConfigurationView;
            OpenXrApi.Check(Api.EnumerateViewConfigurationViews(Instance, SystemId, XrT.ViewConfigStereo, 2, &count, views), "xrEnumerateViewConfigurationViews");
            if (count != 2) throw new InvalidOperationException("stereo view configuration has " + count + " views");
            float scale = Tabletop.Clamp(renderScale, 0.2f, 2f);
            Width = Math.Max(16, (int)(views[0].RecommendedWidth * scale) & ~1);
            Height = Math.Max(16, (int)(views[0].RecommendedHeight * scale) & ~1);
            Width = Math.Min(Width, (int)views[0].MaxWidth);
            Height = Math.Min(Height, (int)views[0].MaxHeight);

            uint formatCount;
            OpenXrApi.Check(Api.EnumerateSwapchainFormats(Session, 0, &formatCount, null), "xrEnumerateSwapchainFormats");
            var formats = new long[formatCount];
            if (formatCount > 0)
                fixed (long* f = formats)
                    OpenXrApi.Check(Api.EnumerateSwapchainFormats(Session, formatCount, &formatCount, f), "xrEnumerateSwapchainFormats");
            Formats = new List<long>(formats);
            // Unity's sRGB ARGB32 RenderTexture is R8G8B8A8_UNORM_SRGB on D3D11; the eye copy needs the same.
            if (!Formats.Contains(XrT.DxgiR8G8B8A8UnormSrgb))
                throw new InvalidOperationException("runtime lacks R8G8B8A8_UNORM_SRGB swapchains; offers " + Join(Formats));
            Format = XrT.DxgiR8G8B8A8UnormSrgb;

            for (int eye = 0; eye < 2; eye++)
            {
                var sc = new XrSwapchainCreateInfo
                {
                    Type = XrT.SwapchainCreateInfo, UsageFlags = XrT.UsageColorAttachment | XrT.UsageSampled, Format = Format,
                    SampleCount = 1, Width = (uint)Width, Height = (uint)Height, FaceCount = 1, ArraySize = 1, MipCount = 1
                };
                ulong chain;
                OpenXrApi.Check(Api.CreateSwapchain(Session, &sc, &chain), "xrCreateSwapchain");
                Swapchains[eye] = chain;
                uint n;
                OpenXrApi.Check(Api.EnumerateSwapchainImages(chain, 0, &n, null), "xrEnumerateSwapchainImages");
                var images = new XrSwapchainImageD3D11[n];
                for (int i = 0; i < n; i++) images[i].Type = XrT.SwapchainImageD3D11;
                fixed (XrSwapchainImageD3D11* p = images)
                    OpenXrApi.Check(Api.EnumerateSwapchainImages(chain, n, &n, p), "xrEnumerateSwapchainImages");
                Images[eye] = new IntPtr[n];
                for (int i = 0; i < n; i++) Images[eye][i] = images[i].Texture;
            }

            Input = new XrInput(Api, Instance, Session, log);
            log("OpenXR session: eye " + Width + "x" + Height + " (scale " + scale + ", recommended " + views[0].RecommendedWidth + "x" +
                views[0].RecommendedHeight + "), " + Images[0].Length + " images per eye, formats [" + Join(Formats) + "]");
        }

        static string Join(List<long> values)
        {
            var parts = new string[values.Count];
            for (int i = 0; i < parts.Length; i++) parts[i] = values[i].ToString();
            return string.Join(",", parts);
        }

        // Drain the event queue and drive the lifecycle. Returns false once the session has ended.
        public bool PollEvents(Action beforeSessionChange = null)
        {
            if (Instance == 0) return false;
            lostFocus = profileChanged = false;
            var buffer = new XrEventDataBuffer();
            while (true)
            {
                buffer.Type = XrT.EventDataBuffer;
                buffer.Next = IntPtr.Zero;
                int result = OpenXrApi.Check(Api.PollEvent(Instance, &buffer), "xrPollEvent");
                if (result == XrResults.EventUnavailable) break;
                if (buffer.Type == XrT.EventDataInstanceLossPending)
                {
                    log("OpenXR instance loss pending");
                    Life.OnState(XrState.LossPending, beforeSessionChange);
                    continue;
                }
                if (buffer.Type == XrT.EventDataInteractionProfileChanged && Input != null)
                {
                    // Query after sync. Even a switch back to the same profile cancels holds.
                    profileChanged = true;
                    continue;
                }
                if (buffer.Type != XrT.EventDataSessionStateChanged) continue;
                var changed = *(XrEventDataSessionStateChanged*)&buffer;
                var state = (XrState)changed.State;
                log("OpenXR session state: " + state);
                // PollEvents drains the queue. Losing and regaining focus in one
                // poll must also release controls before the next input sample.
                if (Life.InputActive && state != XrState.Focused) lostFocus = true;
                switch (Life.OnState(state, beforeSessionChange))
                {
                    case XrCommand.Begin:
                        var begin = new XrSessionBeginInfo { Type = XrT.SessionBeginInfo, PrimaryViewConfigurationType = XrT.ViewConfigStereo };
                        OpenXrApi.Check(Api.BeginSession(Session, &begin), "xrBeginSession");
                        break;
                    case XrCommand.End:
                        OpenXrApi.Check(Api.EndSession(Session), "xrEndSession");
                        break;
                }
            }
            return !Life.Ended;
        }

        // xrWaitFrame + xrBeginFrame. Blocks to the headset's frame rate.
        public XrFrameState WaitAndBeginFrame()
        {
            var state = WaitFrame();
            BeginFrame();
            return state;
        }

        // xrWaitFrame alone (the game thread); xrBeginFrame then runs on the render thread.
        public XrFrameState WaitFrame()
        {
            var wait = new XrInfoHeader { Type = XrT.FrameWaitInfo };
            var state = new XrFrameState { Type = XrT.FrameState };
            OpenXrApi.Check(Api.WaitFrame(Session, &wait, &state), "xrWaitFrame");
            return state;
        }

        public void BeginFrame()
        {
            var begin = new XrInfoHeader { Type = XrT.FrameBeginInfo };
            OpenXrApi.Check(Api.BeginFrame(Session, &begin), "xrBeginFrame");
        }

        // Both eye views for a display time. False when the runtime has no valid pose.
        public bool LocateViews(long time, XrView[] views)
        {
            var info = new XrViewLocateInfo { Type = XrT.ViewLocateInfo, ViewConfigurationType = XrT.ViewConfigStereo, DisplayTime = time, Space = Space };
            var state = new XrViewState { Type = XrT.ViewState };
            uint count;
            views[0].Type = views[1].Type = XrT.View;
            fixed (XrView* v = views)
                OpenXrApi.Check(Api.LocateViews(Session, &info, &state, 2, &count, v), "xrLocateViews");
            // An inferred pose can still render. Only active tracking may drive controls.
            ViewsTracked = count == 2 && (state.ViewStateFlags & XrInput.TrackedPose) == XrInput.TrackedPose;
            return count == 2 && (state.ViewStateFlags & XrInput.ValidPose) == XrInput.ValidPose;
        }

        public int AcquireImage(int eye)
        {
            var acquire = new XrInfoHeader { Type = XrT.SwapchainImageAcquireInfo };
            uint index;
            OpenXrApi.Check(Api.AcquireSwapchainImage(Swapchains[eye], &acquire, &index), "xrAcquireSwapchainImage");
            var wait = new XrSwapchainImageWaitInfo { Type = XrT.SwapchainImageWaitInfo, Timeout = XrT.InfiniteDuration };
            OpenXrApi.Check(Api.WaitSwapchainImage(Swapchains[eye], &wait), "xrWaitSwapchainImage");
            return (int)index;
        }

        public void ReleaseImage(int eye)
        {
            var release = new XrInfoHeader { Type = XrT.SwapchainImageReleaseInfo };
            OpenXrApi.Check(Api.ReleaseSwapchainImage(Swapchains[eye], &release), "xrReleaseSwapchainImage");
        }

        // End the frame with a stereo projection layer (views != null) or with no layers.
        public void EndFrame(long displayTime, XrView[] views)
        {
            var end = new XrFrameEndInfo { Type = XrT.FrameEndInfo, DisplayTime = displayTime, EnvironmentBlendMode = XrT.BlendOpaque };
            if (views == null)
            {
                OpenXrApi.Check(Api.EndFrame(Session, &end), "xrEndFrame");
                return;
            }
            var projViews = stackalloc XrCompositionLayerProjectionView[2];
            for (int eye = 0; eye < 2; eye++)
                projViews[eye] = new XrCompositionLayerProjectionView
                {
                    Type = XrT.CompositionLayerProjectionView, Pose = views[eye].Pose, Fov = views[eye].Fov,
                    Swapchain = Swapchains[eye], ExtentWidth = Width, ExtentHeight = Height
                };
            var layer = new XrCompositionLayerProjection { Type = XrT.CompositionLayerProjection, Space = Space, ViewCount = 2, Views = (IntPtr)projViews };
            var layers = stackalloc IntPtr[1];
            layers[0] = (IntPtr)(&layer);
            end.LayerCount = 1;
            end.Layers = (IntPtr)layers;
            OpenXrApi.Check(Api.EndFrame(Session, &end), "xrEndFrame");
        }

        public void RequestExit()
        {
            if (Session != 0 && Life.Running) Api.RequestExitSession(Session);
        }

        // Destroying the instance destroys everything made from it (spec 2.6).
        public void Dispose()
        {
            if (Instance != 0 && Api.DestroyInstance != null) Api.DestroyInstance(Instance);
            Instance = Session = Space = 0;
            Swapchains[0] = Swapchains[1] = 0;
            Input = null;
        }
    }
}
