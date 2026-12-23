using System;
using System.Runtime.InteropServices;
using MechanicusVr.Xr;
using Xunit;

// Struct sizes and offsets against openxr.h on x64 (sizeof / offsetof from the C header).
// A wrong layout corrupts the runtime's reads silently, so each struct the mod passes is pinned.
public class XrLayoutTests
{
    static int Size<T>() => Marshal.SizeOf(typeof(T));
    static int Off<T>(string field) => (int)Marshal.OffsetOf(typeof(T), field);

    [Fact]
    public void SizesMatchOpenXrH()
    {
        Assert.True(IntPtr.Size == 8, "tests and the mod are x64");
        Assert.Equal(28, Size<XrPosef>());
        Assert.Equal(32, Size<XrHapticActionInfo>());
        Assert.Equal(32, Size<XrHapticVibration>());
        Assert.Equal(16, Off<XrHapticVibration>("Duration"));
        Assert.Equal(28, Off<XrHapticVibration>("Amplitude"));
        Assert.Equal(16, Size<XrFovf>());
        Assert.Equal(272, Size<XrApplicationInfo>());
        Assert.Equal(328, Size<XrInstanceCreateInfo>());
        Assert.Equal(152, Size<XrExtensionProperties>());
        Assert.Equal(152, Size<XrInstanceProperties>());
        Assert.Equal(24, Size<XrSystemGetInfo>());
        Assert.Equal(304, Size<XrSystemProperties>());
        Assert.Equal(32, Size<XrGraphicsRequirementsD3D11>());
        Assert.Equal(24, Size<XrGraphicsBindingD3D11>());
        Assert.Equal(32, Size<XrSessionCreateInfo>());
        Assert.Equal(24, Size<XrSessionBeginInfo>());
        Assert.Equal(48, Size<XrReferenceSpaceCreateInfo>());
        Assert.Equal(40, Size<XrViewConfigurationView>());
        Assert.Equal(64, Size<XrSwapchainCreateInfo>());
        Assert.Equal(24, Size<XrSwapchainImageD3D11>());
        Assert.Equal(16, Size<XrInfoHeader>());
        Assert.Equal(24, Size<XrSwapchainImageWaitInfo>());
        Assert.Equal(40, Size<XrFrameState>());
        Assert.Equal(40, Size<XrViewLocateInfo>());
        Assert.Equal(24, Size<XrViewState>());
        Assert.Equal(64, Size<XrView>());
        Assert.Equal(96, Size<XrCompositionLayerProjectionView>());
        Assert.Equal(48, Size<XrCompositionLayerProjection>());
        Assert.Equal(40, Size<XrFrameEndInfo>());
        Assert.Equal(4016, Size<XrEventDataBuffer>());
        Assert.Equal(40, Size<XrEventDataSessionStateChanged>());
        Assert.Equal(216, Size<XrActionSetCreateInfo>());
        Assert.Equal(224, Size<XrActionCreateInfo>());
        Assert.Equal(16, Size<XrActionSuggestedBinding>());
        Assert.Equal(40, Size<XrInteractionProfileSuggestedBinding>());
        Assert.Equal(32, Size<XrSessionActionSetsAttachInfo>());
        Assert.Equal(16, Size<XrActiveActionSet>());
        Assert.Equal(32, Size<XrActionsSyncInfo>());
        Assert.Equal(32, Size<XrActionStateGetInfo>());
        Assert.Equal(40, Size<XrActionStateFloat>());
        Assert.Equal(48, Size<XrActionStateVector2f>());
        Assert.Equal(64, Size<XrActionSpaceCreateInfo>());
        Assert.Equal(56, Size<XrSpaceLocation>());
        Assert.Equal(24, Size<XrInteractionProfileState>());
    }

    [Fact]
    public void KeyOffsetsMatchOpenXrH()
    {
        Assert.Equal(8, Off<XrInstanceCreateInfo>("Next"));
        Assert.Equal(24, Off<XrInstanceCreateInfo>("ApplicationInfo"));
        Assert.Equal(312, Off<XrInstanceCreateInfo>("EnabledExtensionCount"));
        Assert.Equal(320, Off<XrInstanceCreateInfo>("EnabledExtensionNames"));
        Assert.Equal(264, Off<XrApplicationInfo>("ApiVersion"));
        Assert.Equal(28, Off<XrSystemProperties>("SystemName"));
        Assert.Equal(284, Off<XrSystemProperties>("MaxSwapchainImageHeight"));
        Assert.Equal(24, Off<XrGraphicsRequirementsD3D11>("MinFeatureLevel"));
        Assert.Equal(20, Off<XrReferenceSpaceCreateInfo>("Pose"));
        Assert.Equal(32, Off<XrSwapchainCreateInfo>("Format"));
        Assert.Equal(60, Off<XrSwapchainCreateInfo>("MipCount"));
        Assert.Equal(32, Off<XrFrameState>("ShouldRender"));
        Assert.Equal(24, Off<XrViewLocateInfo>("DisplayTime"));
        Assert.Equal(32, Off<XrViewLocateInfo>("Space"));
        Assert.Equal(44, Off<XrView>("Fov"));
        Assert.Equal(64, Off<XrCompositionLayerProjectionView>("Swapchain"));
        Assert.Equal(80, Off<XrCompositionLayerProjectionView>("ExtentWidth"));
        Assert.Equal(88, Off<XrCompositionLayerProjectionView>("ImageArrayIndex"));
        Assert.Equal(40, Off<XrCompositionLayerProjection>("Views"));
        Assert.Equal(28, Off<XrFrameEndInfo>("LayerCount"));
        Assert.Equal(32, Off<XrFrameEndInfo>("Layers"));
        Assert.Equal(24, Off<XrEventDataSessionStateChanged>("State"));
        Assert.Equal(208, Off<XrActionSetCreateInfo>("Priority"));
        Assert.Equal(80, Off<XrActionCreateInfo>("ActionType"));
        Assert.Equal(88, Off<XrActionCreateInfo>("SubactionPaths"));
        Assert.Equal(96, Off<XrActionCreateInfo>("Label"));
        Assert.Equal(24, Off<XrInteractionProfileSuggestedBinding>("CountSuggestedBindings"));
        Assert.Equal(32, Off<XrInteractionProfileSuggestedBinding>("SuggestedBindings"));
        Assert.Equal(24, Off<XrActionStateFloat>("LastChangeTime"));
        Assert.Equal(32, Off<XrActionStateFloat>("IsActive"));
        Assert.Equal(32, Off<XrActionStateVector2f>("LastChangeTime"));
        Assert.Equal(40, Off<XrActionStateVector2f>("IsActive"));
        Assert.Equal(32, Off<XrActionSpaceCreateInfo>("PoseInActionSpace"));
        Assert.Equal(24, Off<XrSpaceLocation>("Pose"));
    }

    [Fact]
    public unsafe void NamesAreNullTerminatedAndTruncated()
    {
        var info = new XrActionSetCreateInfo();
        XrT.Put(info.Name, 64, "tabletop");
        Assert.Equal("tabletop", XrT.Get(info.Name, 64));
        XrT.Put(info.Name, 64, new string('a', 100));
        Assert.Equal(63, XrT.Get(info.Name, 64).Length);
    }

    [Fact]
    public void VersionPacking() => Assert.Equal(1UL << 48, XrT.MakeVersion(1, 0, 0));

    [Fact]
    public void MissingLoaderFailsClosedWithAClearError()
    {
        var e = Assert.Throws<InvalidOperationException>(() => new OpenXrApi(@"C:\nonexistent\openxr_loader.dll"));
        Assert.Contains("Could not load the OpenXR loader", e.Message);
    }

    [Fact]
    public void ADllThatIsNotALoaderIsRejected()
    {
        var e = Assert.Throws<InvalidOperationException>(() => new OpenXrApi("kernel32.dll"));
        Assert.Contains("not an OpenXR loader", e.Message);
    }

    [Fact]
    public void XrExceptionNamesTheResult() =>
        Assert.Contains("XR_ERROR_FORM_FACTOR_UNAVAILABLE", new XrException("xrGetSystem", -35).Message);
}
