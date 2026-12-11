using System;
using System.Runtime.InteropServices;

namespace OnirismVR.XR
{
    /// <summary>Tiny COM-vtable interop for the handful of D3D11 calls the compositor bridge needs.</summary>
    public static unsafe class D3D11
    {
        // IUnknown
        const int Slot_Release = 2;
        // ID3D11DeviceChild
        const int Slot_GetDevice = 3;
        // ID3D11Device
        const int Slot_GetImmediateContext = 40;
        // ID3D11DeviceContext
        const int Slot_CopyResource = 47;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint ReleaseFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void GetDeviceFn(IntPtr self, IntPtr* device);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void GetImmediateContextFn(IntPtr self, IntPtr* context);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopyResourceFn(IntPtr self, IntPtr dst, IntPtr src);

        static IntPtr VSlot(IntPtr obj, int index) => (*(IntPtr**)obj)[index];

        static T Fn<T>(IntPtr obj, int slot) where T : class =>
            Marshal.GetDelegateForFunctionPointer(VSlot(obj, slot), typeof(T)) as T;

        public static uint Release(IntPtr obj) => obj == IntPtr.Zero ? 0 : Fn<ReleaseFn>(obj, Slot_Release)(obj);

        /// <summary>Returns the ID3D11Device owning a resource (AddRef'd).</summary>
        public static IntPtr GetDevice(IntPtr deviceChild)
        {
            IntPtr dev = IntPtr.Zero;
            Fn<GetDeviceFn>(deviceChild, Slot_GetDevice)(deviceChild, &dev);
            return dev;
        }

        /// <summary>Returns the immediate context of a device (AddRef'd).</summary>
        public static IntPtr GetImmediateContext(IntPtr device)
        {
            IntPtr ctx = IntPtr.Zero;
            Fn<GetImmediateContextFn>(device, Slot_GetImmediateContext)(device, &ctx);
            return ctx;
        }

        /// <summary>Caches the CopyResource entry point of a context so per-frame calls don't allocate.</summary>
        public sealed class Context
        {
            public readonly IntPtr Ptr;
            readonly CopyResourceFn _copy;
            public Context(IntPtr ctx) { Ptr = ctx; _copy = Fn<CopyResourceFn>(ctx, Slot_CopyResource); }
            public void CopyResource(IntPtr dst, IntPtr src) => _copy(Ptr, dst, src);
        }

        // DXGI formats we care about
        public const long DXGI_FORMAT_R8G8B8A8_UNORM = 28;
        public const long DXGI_FORMAT_R8G8B8A8_UNORM_SRGB = 29;
        public const long DXGI_FORMAT_B8G8R8A8_UNORM = 87;
        public const long DXGI_FORMAT_B8G8R8A8_UNORM_SRGB = 91;
    }
}
