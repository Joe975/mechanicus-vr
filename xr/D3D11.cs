using System;
using System.Runtime.InteropServices;

namespace MechanicusVr.Xr
{
    // Raw COM vtable calls on a D3D11 device (the game's, or the harness's own). Slots are from
    // the Windows SDK d3d11.h, as in the Dawn of War IV VR mod. Delegates replace its function
    // pointers. Each call builds its delegate: fine for setup, but cache them before the
    // per-frame render-thread copy uses these.
    internal static unsafe class D3D11
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint ReleaseFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void GetPtrFn(IntPtr self, IntPtr* result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateRtvFn(IntPtr self, IntPtr resource, RtvDesc* desc, IntPtr* view);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void ClearRtvFn(IntPtr self, IntPtr view, float* rgba);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void FlushFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopyResourceFn(IntPtr self, IntPtr dst, IntPtr src);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int QueryInterfaceFn(IntPtr self, Guid* iid, IntPtr* result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetBoolFn(IntPtr self, int value);

        [StructLayout(LayoutKind.Sequential)]
        internal struct RtvDesc { public uint Format, ViewDimension, MipSlice, Unused1, Unused2; }

        const int SlotRelease = 2, SlotGetDevice = 3, SlotCreateRtv = 9, SlotGetImmediateContext = 40,
            SlotCopyResource = 47, SlotClearRtv = 50, SlotFlush = 111;

        static T Fn<T>(IntPtr obj, int slot) where T : class =>
            (T)(object)Marshal.GetDelegateForFunctionPointer((*(IntPtr**)obj)[slot], typeof(T));

        public static uint Release(IntPtr obj) => obj == IntPtr.Zero ? 0 : Fn<ReleaseFn>(obj, SlotRelease)(obj);

        // ID3D11DeviceChild::GetDevice (adds a reference).
        public static IntPtr DeviceFromResource(IntPtr resource)
        {
            IntPtr device;
            Fn<GetPtrFn>(resource, SlotGetDevice)(resource, &device);
            return device;
        }

        // ID3D11Device::GetImmediateContext (adds a reference).
        public static IntPtr ImmediateContext(IntPtr device)
        {
            IntPtr context;
            Fn<GetPtrFn>(device, SlotGetImmediateContext)(device, &context);
            return context;
        }

        public static void Flush(IntPtr context) => Fn<FlushFn>(context, SlotFlush)(context);

        public static void CopyResource(IntPtr context, IntPtr dst, IntPtr src) =>
            Fn<CopyResourceFn>(context, SlotCopyResource)(context, dst, src);

        // Fill a swapchain image with one colour (harness only: proves acquire/release and submit).
        public static void Clear(IntPtr device, IntPtr context, IntPtr texture, uint dxgiFormat, float r, float g, float b)
        {
            var desc = new RtvDesc { Format = dxgiFormat, ViewDimension = 4 /* TEXTURE2D */ };
            IntPtr view;
            int hr = Fn<CreateRtvFn>(device, SlotCreateRtv)(device, texture, &desc, &view);
            if (hr < 0) throw new InvalidOperationException("CreateRenderTargetView failed: 0x" + hr.ToString("X8"));
            var rgba = stackalloc float[4];
            rgba[0] = r; rgba[1] = g; rgba[2] = b; rgba[3] = 1f;
            Fn<ClearRtvFn>(context, SlotClearRtv)(context, view, rgba);
            Release(view);
        }

        // ID3D10Multithread::SetMultithreadProtected(TRUE): the runtime may touch the device
        // from its own thread.
        public static bool EnableMultithreadProtection(IntPtr device)
        {
            var iid = new Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0");
            IntPtr mt;
            if (Fn<QueryInterfaceFn>(device, 0)(device, &iid, &mt) < 0) return false;
            Fn<SetBoolFn>(mt, 5)(mt, 1);
            Release(mt);
            return true;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate void CopyRegionFn(IntPtr self, IntPtr dst, uint dstSub, uint x, uint y, uint z, IntPtr src, uint srcSub, Box* box);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Box { public uint Left, Top, Front, Right, Bottom, Back; }

        const int SlotCopySubresourceRegion = 46;

        // Per-frame copies on the render thread: the delegate is built once per context.
        internal sealed class Copier
        {
            readonly IntPtr context;
            readonly CopyRegionFn copyRegion;
            readonly CopyResourceFn copyResource;

            public Copier(IntPtr context)
            {
                this.context = context;
                copyRegion = Fn<CopyRegionFn>(context, SlotCopySubresourceRegion);
                copyResource = Fn<CopyResourceFn>(context, SlotCopyResource);
            }

            public void Copy(IntPtr dst, IntPtr src) => copyResource(context, dst, src);

            // Copy src into dst upside down, one row per CopySubresourceRegion. Unity's D3D11
            // render textures are stored bottom-up; OpenXR swapchain images are top-down.
            public void CopyFlippedRows(IntPtr dst, IntPtr src, int width, int height)
            {
                var box = new Box { Left = 0, Right = (uint)width, Front = 0, Back = 1 };
                for (int y = 0; y < height; y++)
                {
                    box.Top = (uint)y;
                    box.Bottom = (uint)y + 1;
                    copyRegion(context, dst, 0, 0, (uint)(height - 1 - y), 0, src, 0, &box);
                }
            }
        }

        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
            IntPtr featureLevels, uint levelCount, uint sdkVersion, out IntPtr device, out int featureLevel, out IntPtr context);

        // A hardware device on the default adapter (harness only; the plugin uses Unity's).
        public static IntPtr CreateDevice(out IntPtr context, out int featureLevel)
        {
            IntPtr device;
            int hr = D3D11CreateDevice(IntPtr.Zero, 1 /* HARDWARE */, IntPtr.Zero, 0x20 /* BGRA_SUPPORT */,
                IntPtr.Zero, 0, 7, out device, out featureLevel, out context);
            if (hr < 0) throw new InvalidOperationException("D3D11CreateDevice failed: 0x" + hr.ToString("X8"));
            return device;
        }
    }
}
