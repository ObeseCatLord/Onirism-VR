using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace OnirismVR.XR
{
    /// <summary>
    /// NVIDIA NGX (DLSS / DLAA) for D3D11, called straight on the driver's _nvngx.dll exports (no SDK static library).
    /// Under Proton the driver's Wine build of _nvngx.dll is placed in system32 when NVAPI is enabled (GE-Proton: default)
    /// and DXVK + dxvk-nvapi run the D3D11 path on Vulkan. The DLSS model itself (nvngx_dlss.dll) is loaded from the plugin
    /// folder. NVSDK_NGX_Parameter is a C++ interface: its methods are called through the vtable (MSVC layout: overloads of
    /// one name grouped and in reverse declaration order). Everything that touches the immediate context runs on Unity's
    /// render thread.
    /// </summary>
    public static unsafe class Ngx
    {
        // ---- results
        public static bool Ok(uint r) => (r & 0xFFF00000u) != 0xBAD00000u;
        public static string R(uint r) => Ok(r) ? "ok" : $"0x{r:X8}";

        [StructLayout(LayoutKind.Sequential)]
        public struct FeatureCommonInfo
        {
            public IntPtr Paths; public ulong PathCount;         // NVSDK_NGX_PathListInfo (unsigned int + padding: written as 64 bits so the padding is zero)
            public IntPtr InternalData;
            public IntPtr LogCallback; public int LogLevel; public int DisableOtherSinks;   // bool + padding, zeroed
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint InitFn(ulong appId, char* dataPath, IntPtr device, FeatureCommonInfo* info, int sdkVersion);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint InitExtFn(ulong appId, char* dataPath, IntPtr device, int sdkVersion, FeatureCommonInfo* info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint InitProjectFn(byte* projectId, int engineType, byte* engineVersion, char* dataPath, IntPtr device, FeatureCommonInfo* info, int sdkVersion);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint ParamsOutFn(IntPtr* outParams);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint ParamsInFn(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint CreateFeatureFn(IntPtr ctx, int feature, IntPtr p, IntPtr* handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint EvaluateFn(IntPtr ctx, IntPtr handle, IntPtr p, IntPtr callback);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint ReleaseFn(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint ShutdownFn(IntPtr device);

        // NVSDK_NGX_Parameter vtable
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate void SetPtrFn(IntPtr self, byte* name, IntPtr v);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate void SetIFn(IntPtr self, byte* name, int v);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate void SetUIFn(IntPtr self, byte* name, uint v);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate void SetFFn(IntPtr self, byte* name, float v);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate void SetULLFn(IntPtr self, byte* name, ulong v);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate uint GetPtrFn(IntPtr self, byte* name, IntPtr* v);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate uint GetIFn(IntPtr self, byte* name, int* v);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate uint GetUIFn(IntPtr self, byte* name, uint* v);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate uint GetFFn(IntPtr self, byte* name, float* v);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate void ResetFn(IntPtr self);

        // slots (MSVC: overload group in reverse declaration order)
        public static int SlotSetVoid = 0, SlotSetD3D11 = 2, SlotSetI = 3, SlotSetUI = 4, SlotSetF = 6, SlotSetULL = 7,
                          SlotGetVoid = 8, SlotGetI = 11, SlotGetUI = 12, SlotGetF = 14;

        static IntPtr _lib;
        static InitFn _init; static InitExtFn _initExt; static InitProjectFn _initProject; static ParamsOutFn _caps, _alloc; static ParamsInFn _destroy;
        static CreateFeatureFn _create; static EvaluateFn _evaluate; static ReleaseFn _release; static ShutdownFn _shutdown;
        public static bool Loaded => _init != null;
        public static bool Initialized;
        public static IntPtr Device, Context;
        public static string Status = "not loaded", InitLog = "";
        public static int ForceVariant = -1, ForceVersion = 0x15;
        public static bool Verbose;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void LogFn(IntPtr message, int level, int feature);
        static LogFn _logDelegate; static IntPtr _logPtr;
        static void OnNgxLog(IntPtr message, int level, int feature)
        {
            try { var m = Marshal.PtrToStringAnsi(message)?.TrimEnd(); Trace($"[ngx {feature}] {m}"); if (Verbose) VRLog.Info("NGX: " + m); } catch { }
        }
        public static string TraceFile;
        static void Trace(string m) { try { if (TraceFile != null) File.AppendAllText(TraceFile, DateTime.Now.ToString("HH:mm:ss.fff ") + m + "\n"); } catch { } }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryW(string name);

        // NGX finds the application's folder from the module that calls its init: calls go through OnirismVRNative.dll
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint ThunkInitExt(IntPtr fn, ulong appId, char* path, IntPtr device, int version, FeatureCommonInfo* info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint ThunkInit(IntPtr fn, ulong appId, char* path, IntPtr device, FeatureCommonInfo* info, int version);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint ThunkInitProject(IntPtr fn, byte* project, int engine, byte* engineVersion, char* path, IntPtr device, FeatureCommonInfo* info, int version);
        static ThunkInitExt _tInitExt; static ThunkInit _tInit; static ThunkInitProject _tInitProject;
        static IntPtr _pInit, _pInitExt, _pInitProject;

        static bool LoadNative()
        {
            if (_tInitExt != null) return true;
            var dir = Path.GetDirectoryName(typeof(Ngx).Assembly.Location);
            var lib = LoadLibraryW(Path.Combine(dir, "OnirismVRNative.dll"));
            if (lib == IntPtr.Zero) return false;
            IntPtr P(string n) => GetProcAddress(lib, n);
            _tInitExt = Marshal.GetDelegateForFunctionPointer(P("OVR_NgxInitExt"), typeof(ThunkInitExt)) as ThunkInitExt;
            _tInit = Marshal.GetDelegateForFunctionPointer(P("OVR_NgxInit"), typeof(ThunkInit)) as ThunkInit;
            _tInitProject = Marshal.GetDelegateForFunctionPointer(P("OVR_NgxInitProject"), typeof(ThunkInitProject)) as ThunkInitProject;
            return _tInitExt != null;
        }
        [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr lib, string name);

        static T Proc<T>(string name) where T : class
        {
            var p = GetProcAddress(_lib, name);
            return p == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        public static bool Load()
        {
            if (_lib != IntPtr.Zero) return Loaded;
            // Proton puts the driver's Wine build in system32; on Windows it lives in the driver store, published by the
            // driver in the registry (where NVIDIA's own SDK looks it up)
            _lib = LoadLibraryW("_nvngx.dll");
            if (_lib == IntPtr.Zero)
                foreach (var dir in RegistryPaths())
                {
                    var f = Path.Combine(dir, "_nvngx.dll");
                    if (File.Exists(f)) { _lib = LoadLibraryW(f); if (_lib != IntPtr.Zero) break; }
                }
            if (_lib == IntPtr.Zero) { Status = "_nvngx.dll not found (not an NVIDIA GPU; under Proton NVAPI must be on: PROTON_ENABLE_NVAPI=1)"; return false; }
            _init = Proc<InitFn>("NVSDK_NGX_D3D11_Init");
            _initExt = Proc<InitExtFn>("NVSDK_NGX_D3D11_Init_Ext");
            _initProject = Proc<InitProjectFn>("NVSDK_NGX_D3D11_Init_ProjectID");
            _pInit = GetProcAddress(_lib, "NVSDK_NGX_D3D11_Init"); _pInitExt = GetProcAddress(_lib, "NVSDK_NGX_D3D11_Init_Ext"); _pInitProject = GetProcAddress(_lib, "NVSDK_NGX_D3D11_Init_ProjectID");
            if (!LoadNative()) { Status = "OnirismVRNative.dll missing from the plugin folder"; _init = null; return false; }
            _caps = Proc<ParamsOutFn>("NVSDK_NGX_D3D11_GetCapabilityParameters");
            _alloc = Proc<ParamsOutFn>("NVSDK_NGX_D3D11_AllocateParameters");
            _destroy = Proc<ParamsInFn>("NVSDK_NGX_D3D11_DestroyParameters");
            _create = Proc<CreateFeatureFn>("NVSDK_NGX_D3D11_CreateFeature");
            _evaluate = Proc<EvaluateFn>("NVSDK_NGX_D3D11_EvaluateFeature");
            _release = Proc<ReleaseFn>("NVSDK_NGX_D3D11_ReleaseFeature");
            _shutdown = Proc<ShutdownFn>("NVSDK_NGX_D3D11_Shutdown1");
            Status = _init != null && _create != null && _evaluate != null ? "loaded" : "_nvngx.dll lacks the D3D11 entry points";
            return Loaded;
        }

        static System.Collections.Generic.IEnumerable<string> RegistryPaths()
        {
            var list = new System.Collections.Generic.List<string>();
            foreach (var key in new[] { @"SOFTWARE\NVIDIA Corporation\Global\NGXCore", @"SYSTEM\CurrentControlSet\Services\nvlddmkm\NGXCore" })
                try
                {
                    using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key))
                    {
                        if (k == null) continue;
                        foreach (var v in new[] { "FullPath", "NGXPath" })
                            if (k.GetValue(v) is string sv && sv.Length > 0) list.Add(sv.TrimEnd('\\'));
                    }
                }
                catch { }
            return list;
        }

        /// <summary>Render thread. Initializes NGX on Unity's device; DLSS is searched for in <paramref name="dllDir"/>.</summary>
        public static bool Init(IntPtr device, string dllDir, string dataDir)
        {
            if (Initialized) return true;
            if (!Load()) return false;
            Device = device;
            Context = D3D11.GetImmediateContext(device);
            Directory.CreateDirectory(dataDir);
            var pathMem = Marshal.StringToHGlobalUni(dllDir);
            var list = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(list, pathMem);
            if (_logDelegate == null) { _logDelegate = OnNgxLog; _logPtr = Marshal.GetFunctionPointerForDelegate(_logDelegate); }
            var info = new FeatureCommonInfo { Paths = list, PathCount = 1, LogLevel = Verbose ? 2 : (TraceFile != null && Plugin.Cfg.DebugLogging.Value ? 1 : 0), LogCallback = _logPtr };
            // SDK (static library) behaviour, per the public headers and DXMT/DLSSTweaks: the app-facing Init forwards to the
            // driver's Init_Ext(appId, path, device, version, featureInfo). Variant can be forced for diagnosis.
            uint r = 0xBAD00000u; var tried = new StringBuilder();
            byte[] project = Encoding.ASCII.GetBytes("5b4a9e2a-6c7d-4f1e-9a3b-0d1c2e3f4a5b\0"), engine = Encoding.ASCII.GetBytes("1.0\0");
            fixed (char* data = dataDir)
            fixed (byte* pid = project) fixed (byte* ev = engine)
            {
                for (int v = 0; v < 3; v++)
                {
                    if (ForceVariant >= 0 && v != ForceVariant) continue;
                    Trace($"NGX init variant {v} ...");
                    if (v == 0 && _pInitExt != IntPtr.Zero) r = _tInitExt(_pInitExt, 0x0A1B2C3Dul, data, device, ForceVersion, &info);
                    else if (v == 1 && _pInit != IntPtr.Zero) r = _tInit(_pInit, 0x0A1B2C3Dul, data, device, &info, 0x15);
                    else if (v == 2 && _pInitProject != IntPtr.Zero) r = _tInitProject(_pInitProject, pid, 0, ev, data, device, &info, 0x15);
                    else continue;
                    Trace($"NGX init variant {v} -> {R(r)}");
                    tried.Append($"v{v}={R(r)} ");
                    if (Ok(r)) break;
                }
            }
            InitLog = tried.ToString();
            // the path list is only read during Init
            Marshal.FreeHGlobal(list); Marshal.FreeHGlobal(pathMem);
            Initialized = Ok(r);
            Status = Initialized ? "initialized" : "NGX init failed: " + InitLog;
            return Initialized;
        }

        public static void Shutdown()
        {
            if (!Initialized) return;
            Initialized = false;
            try { _shutdown?.Invoke(Device); } catch { }
            D3D11.Release(Context); Context = IntPtr.Zero;
        }

        public static IntPtr Capabilities() { IntPtr p = IntPtr.Zero; if (_caps == null || !Ok(_caps(&p))) return IntPtr.Zero; return p; }
        public static IntPtr Allocate() { IntPtr p = IntPtr.Zero; if (_alloc == null || !Ok(_alloc(&p))) return IntPtr.Zero; return p; }
        public static void Destroy(IntPtr p) { if (p != IntPtr.Zero) _destroy?.Invoke(p); }
        public static uint CreateFeature(int feature, IntPtr p, out IntPtr handle) { IntPtr h = IntPtr.Zero; var r = _create(Context, feature, p, &h); handle = h; return r; }
        public static uint Evaluate(IntPtr handle, IntPtr p) => _evaluate(Context, handle, p, IntPtr.Zero);
        public static void Release(IntPtr handle) { if (handle != IntPtr.Zero) _release?.Invoke(handle); }

        // ---- parameter access
        static IntPtr VSlot(IntPtr obj, int i) => (*(IntPtr**)obj)[i];
        // every parameter object shares one vtable: wrap each method once (creating delegates per call was slow and allocated)
        static readonly System.Collections.Generic.Dictionary<IntPtr, Delegate> _fn = new System.Collections.Generic.Dictionary<IntPtr, Delegate>();
        static T V<T>(IntPtr obj, int i) where T : class
        {
            var p = VSlot(obj, i);
            if (!_fn.TryGetValue(p, out var d)) { d = Marshal.GetDelegateForFunctionPointer(p, typeof(T)); _fn[p] = d; }
            return d as T;
        }
        // parameter names as unmanaged ASCII strings, made once
        static readonly System.Collections.Generic.Dictionary<string, IntPtr> _names = new System.Collections.Generic.Dictionary<string, IntPtr>();
        static byte* Name(string s)
        {
            if (!_names.TryGetValue(s, out var p)) { p = Marshal.StringToHGlobalAnsi(s); _names[s] = p; }
            return (byte*)p;
        }

        public static void SetI(IntPtr p, string n, int v) { { byte* b = Name(n); V<SetIFn>(p, SlotSetI)(p, b, v); } }
        public static void SetUI(IntPtr p, string n, uint v) { { byte* b = Name(n); V<SetUIFn>(p, SlotSetUI)(p, b, v); } }
        public static void SetF(IntPtr p, string n, float v) { { byte* b = Name(n); V<SetFFn>(p, SlotSetF)(p, b, v); } }
        public static void SetULL(IntPtr p, string n, ulong v) { { byte* b = Name(n); V<SetULLFn>(p, SlotSetULL)(p, b, v); } }
        public static void SetRes(IntPtr p, string n, IntPtr res) { { byte* b = Name(n); V<SetPtrFn>(p, SlotSetD3D11)(p, b, res); } }
        public static void SetVoid(IntPtr p, string n, IntPtr v) { { byte* b = Name(n); V<SetPtrFn>(p, SlotSetVoid)(p, b, v); } }
        // 8-byte out buffers: a mis-guessed slot (e.g. a pointer getter) can't write past them
        public static uint GetI(IntPtr p, string n, out int v) { long x = 0; uint r; { byte* b = Name(n); r = V<GetIFn>(p, SlotGetI)(p, b, (int*)&x); } v = (int)x; return r; }
        public static uint GetUI(IntPtr p, string n, out uint v) { long x = 0; uint r; { byte* b = Name(n); r = V<GetUIFn>(p, SlotGetUI)(p, b, (uint*)&x); } v = (uint)x; return r; }
        public static uint GetF(IntPtr p, string n, out float v) { long x = 0; uint r; { byte* b = Name(n); r = V<GetFFn>(p, SlotGetF)(p, b, (float*)&x); } v = *(float*)&x; return r; }
        public static uint GetVoid(IntPtr p, string n, out IntPtr v) { long x = 0; uint r; { byte* b = Name(n); r = V<GetPtrFn>(p, SlotGetVoid)(p, b, (IntPtr*)&x); } v = (IntPtr)x; return r; }

        static void UseNaturalOrder()
        {
            SlotSetULL = 0; SlotSetF = 1; SlotSetUI = 3; SlotSetI = 4; SlotSetD3D11 = 5; SlotSetVoid = 7;
            SlotGetF = 9; SlotGetUI = 11; SlotGetI = 12; SlotGetVoid = 15;
        }

        /// <summary>Dev probe: confirms the vtable layout with a set/get round trip of each type (8-byte out buffers, so a wrong guess can't corrupt memory).</summary>
        public static bool LayoutOk;
        public static string ProbeLayout()
        {
            var sb = new StringBuilder();
            for (int attempt = 0; attempt < 2 && !LayoutOk; attempt++)
            {
                if (attempt == 1) UseNaturalOrder();
                var p = Allocate();
                if (p == IntPtr.Zero) return "AllocateParameters failed";
                try
                {
                    SetF(p, "Probe.F", 1.5f); SetI(p, "Probe.I", -7); SetUI(p, "Probe.UI", 12345u);
                    var rf = GetF(p, "Probe.F", out var f); var ri = GetI(p, "Probe.I", out var i); var ru = GetUI(p, "Probe.UI", out var u);
                    LayoutOk = Ok(rf) && Ok(ri) && Ok(ru) && f == 1.5f && i == -7 && u == 12345u;
                    sb.Append($"[{(attempt == 0 ? "msvc" : "natural")}] F={f}({R(rf)}) I={i}({R(ri)}) UI={u}({R(ru)}) ");
                }
                catch (Exception e) { sb.Append("probe threw " + e.Message + " "); }
                Destroy(p);
            }
            return sb.ToString() + (LayoutOk ? "layout ok" : "layout unknown");
        }
    }
}
