using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace OnirismVR.XR
{
    /// <summary>OnirismVRNative.dll (native/OnirismVRNative.c, MinGW-built): D3D11 helpers that need real native code.</summary>
    public static unsafe class Native
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryW(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr lib, string name);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InitFn(IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int MotionFn(IntPtr depth, IntPtr motion, float* curToPrev, int w, int h);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr ErrFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Motion2Fn(IntPtr depth, IntPtr unityMotion, IntPtr motion, float* curToPrev, float* curToPrevUnity, float* opt, int w, int h);
        static Motion2Fn _motion2;

        /// <summary>Render thread: camera motion plus the moving objects' own motion recovered from Unity's motion vectors
        /// (Unity's camera term, computed with its previous matrix, is subtracted).</summary>
        public static bool Motion(IntPtr depth, IntPtr unityMotion, IntPtr motion, Matrix4x4 curToPrev, Matrix4x4 curToPrevUnity, Vector4 opt, int w, int h)
        {
            if (_motion2 == null) return false;
            float* a = stackalloc float[16]; float* b = stackalloc float[16]; float* o = stackalloc float[4];
            for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) { a[r * 4 + c] = curToPrev[r, c]; b[r * 4 + c] = curToPrevUnity[r, c]; }
            o[0] = opt.x; o[1] = opt.y; o[2] = opt.z; o[3] = opt.w;
            return _motion2(depth, unityMotion, motion, a, b, o, w, h) != 0;
        }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr ProbeFn(IntPtr device);
        public static string ProbeInterop(IntPtr device)
        {
            if (Load() == IntPtr.Zero) return "native dll missing";
            var p = GetProcAddress(_lib, "OVR_ProbeInterop");
            if (p == IntPtr.Zero) return "no probe";
            return Marshal.PtrToStringAnsi((Marshal.GetDelegateForFunctionPointer(p, typeof(ProbeFn)) as ProbeFn)(device));
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct FsrParams { public float jitterX, jitterY, sharpness, frameTimeMs, cameraNear, cameraFar, fovY; public int reset, sharpen; }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FsrInitFn(IntPtr device, [MarshalAs(UnmanagedType.LPWStr)] string dll);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FsrEvalFn(int eye, IntPtr color, IntPtr depth, IntPtr mv, IntPtr reactive, IntPtr output, ref FsrParams p);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void VoidFn();
        static FsrInitFn _fsrInit; static FsrEvalFn _fsrEval; static ErrFn _fsrErr; static VoidFn _fsrShutdown;

        /// <summary>Render thread: FidelityFX (FSR 3.1) on a D3D12 device sharing textures with the game's D3D11 device.</summary>
        public static bool FsrInit(IntPtr device, string dll) => Load() != IntPtr.Zero && _fsrInit != null && _fsrInit(device, dll) != 0;
        public static bool FsrEvaluate(int eye, IntPtr color, IntPtr depth, IntPtr mv, IntPtr reactive, IntPtr output, FsrParams p) => _fsrEval != null && _fsrEval(eye, color, depth, mv, reactive, output, ref p) != 0;
        public static string FsrLastError => _fsrErr != null ? Marshal.PtrToStringAnsi(_fsrErr()) : "OnirismVRNative.dll not loaded";
        public static void FsrShutdown() => _fsrShutdown?.Invoke();

        // frame timing: render events bracketing the frame's rendering (render thread time, GPU time by timestamp queries)
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int TimingInitFn(IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr TimingEventFuncFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void TimingReadFn(double[] out5);
        static TimingInitFn _timingInit; static TimingReadFn _timingRead; static IntPtr _timingEvent;
        public static bool TimingReady;
        public static bool TimingInit(IntPtr device)
        {
            if (TimingReady) return true;
            if (Load() == IntPtr.Zero || _timingInit == null) return false;
            TimingReady = _timingInit(device) != 0;
            return TimingReady;
        }
        public static void TimingBegin() { if (TimingReady) GL.IssuePluginEvent(_timingEvent, 1); }
        public static void TimingEnd() { if (TimingReady) GL.IssuePluginEvent(_timingEvent, 2); }
        static readonly double[] _timing = new double[6];
        public static double LastCounter;   // dev counter events (id 3) since the last read
        public static IntPtr TimingEventPtr => _timingEvent;
        /// <summary>Since the last call: (GPU ms per frame, GPU worst ms, render-thread ms per frame); NaN when unknown.</summary>
        public static (double gpu, double gpuMax, double rt) TimingRead()
        {
            if (!TimingReady) return (double.NaN, double.NaN, double.NaN);
            _timingRead(_timing); LastCounter = _timing[5];
            return (_timing[1] > 0 ? _timing[0] / _timing[1] : double.NaN, _timing[2], _timing[4] > 0 ? _timing[3] / _timing[4] : double.NaN);
        }

        // shared shadow map (VR/ShadowShare): render events 10 (keep), 11 (reuse), 12 (free)
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr ShadowStatsFn(int[] out3);
        static ShadowStatsFn _shadowStats; static IntPtr _shadowEvent;
        public static IntPtr ShadowEventPtr => _shadowEvent;
        static readonly int[] _shadowOut = new int[3];
        public static int[] ShadowStats(out string info)
        {
            info = _shadowStats != null ? Marshal.PtrToStringAnsi(_shadowStats(_shadowOut)) : "native DLL too old";
            return _shadowOut;
        }
        public static void ShadowRelease() { if (_shadowEvent != IntPtr.Zero) GL.IssuePluginEvent(_shadowEvent, 12); }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate double SegmentReadFn(out int count);
        static SegmentReadFn _segRead;
        /// <summary>Dev: average GPU ms of the part of a camera render bracketed by render events 30 / 31.</summary>
        public static double SegmentRead(out int count) { count = 0; return _segRead != null ? _segRead(out count) : 0; }

        static IntPtr _lib;
        static InitFn _init; static MotionFn _motion; static ErrFn _err; static VoidFn _motionFlush;
        public static bool MotionReady;

        /// <summary>Render thread: drops the views the motion-vector dispatch keeps of its textures (they are being replaced).</summary>
        public static void MotionFlush() => _motionFlush?.Invoke();

        public static IntPtr Load()
        {
            if (_lib != IntPtr.Zero) return _lib;
            var dir = Path.GetDirectoryName(typeof(Native).Assembly.Location);
            _lib = LoadLibraryW(Path.Combine(dir, "OnirismVRNative.dll"));
            if (_lib == IntPtr.Zero) return IntPtr.Zero;
            T F<T>(string n) where T : class { var p = GetProcAddress(_lib, n); return p == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T; }
            _init = F<InitFn>("OVR_MotionInit"); _motion = F<MotionFn>("OVR_MotionDispatch"); _motion2 = F<Motion2Fn>("OVR_MotionDispatch2"); _err = F<ErrFn>("OVR_LastError");
            _motionFlush = F<VoidFn>("OVR_MotionFlush");
            _flipInit = F<FlipInitFn>("OVR_FlipInit"); _flipCopy = F<FlipCopyFn>("OVR_FlipCopy");
            _timingInit = F<TimingInitFn>("OVR_TimingInit"); _timingRead = F<TimingReadFn>("OVR_TimingRead");
            var te = GetProcAddress(_lib, "OVR_TimingEventFunc");
            if (te != IntPtr.Zero) _timingEvent = (Marshal.GetDelegateForFunctionPointer(te, typeof(TimingEventFuncFn)) as TimingEventFuncFn)();
            if (_timingEvent == IntPtr.Zero) _timingInit = null;
            _shadowStats = F<ShadowStatsFn>("OVR_ShadowStats"); _segRead = F<SegmentReadFn>("OVR_SegmentRead");
            var se = GetProcAddress(_lib, "OVR_ShadowEventFunc");
            if (se != IntPtr.Zero && _shadowStats != null) _shadowEvent = (Marshal.GetDelegateForFunctionPointer(se, typeof(TimingEventFuncFn)) as TimingEventFuncFn)();
            _fsrInit = F<FsrInitFn>("OVR_FsrInit"); _fsrEval = F<FsrEvalFn>("OVR_FsrEvaluate"); _fsrErr = F<ErrFn>("OVR_FsrLastError"); _fsrShutdown = F<VoidFn>("OVR_FsrShutdown");
            return _lib;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FlipInitFn(IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FlipCopyFn(IntPtr dst, IntPtr src);
        static FlipInitFn _flipInit; static FlipCopyFn _flipCopy;

        /// <summary>Compiles the flip-copy shaders (any thread): the eye images can then go into the swapchain upside down in
        /// one draw instead of a flip blit plus a copy.</summary>
        public static bool FlipInit(IntPtr device) => Load() != IntPtr.Zero && _flipInit != null && _flipInit(device) != 0;

        /// <summary>Render thread: the eye image into a swapchain image, flipped vertically.</summary>
        public static bool FlipCopy(IntPtr dst, IntPtr src) => _flipCopy != null && _flipCopy(dst, src) != 0;

        public static string LastError => _err != null ? Marshal.PtrToStringAnsi(_err()) : "OnirismVRNative.dll not loaded";

        /// <summary>Render thread: compiles the motion-vector compute shader.</summary>
        public static bool MotionInit(IntPtr device)
        {
            if (Load() == IntPtr.Zero || _init == null) return false;
            MotionReady = _init(device) != 0;
            return MotionReady;
        }

        /// <summary>Render thread: camera motion vectors (pixel offset to the previous position) from depth.</summary>
        public static bool Motion(IntPtr depth, IntPtr motion, Matrix4x4 curToPrev, int w, int h)
        {
            if (_motion == null) return false;
            float* m = stackalloc float[16];
            for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) m[r * 4 + c] = curToPrev[r, c];
            return _motion(depth, motion, m, w, h) != 0;
        }
    }
}
