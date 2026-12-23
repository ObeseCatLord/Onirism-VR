using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace OnirismVR.XR
{
    /// <summary>
    /// Owns the OpenXR instance/session/swapchains and bridges Unity's D3D11 render thread to the compositor.
    ///
    /// Threading model:
    ///  * Init + frame submission (xrBeginFrame / swapchain copies / xrEndFrame) run on Unity's render thread
    ///    via GL.IssuePluginEvent, because they touch the D3D11 immediate context that thread owns.
    ///  * xrWaitFrame, xrSyncActions, xrLocate* and event polling run on the main thread.
    /// </summary>
    public unsafe class XrRuntime
    {
        public static XrRuntime Instance { get; private set; }

        // --- public state ---
        public int InitState;               // 0 pending, 1 ready, -1 failed
        public string InitError;
        public bool InitRetryable;          // failure looks transient (runtime/headset not up yet)
        public string RuntimeName = "";
        public string SystemName = "";
        public XrSessionState SessionState = XrSessionState.Unknown;
        public bool SessionRunning;
        public bool IsFocused => SessionState == XrSessionState.Focused;
        public volatile bool ShouldQuit;
        public XrInput Input;
        public int EyeWidth, EyeHeight;
        /// <summary>Eye gaze (tracking space, Unity convention) when an eye tracker is present and delivering.</summary>
        public bool EyeTrackingSupported, GazeValid;
        public Pose Gaze;
        public int UiWidth, UiHeight;
        public long SwapchainFormat;
        public bool StageSpace;             // true if poses are floor-relative
        /// <summary>Height (m) the runtime moved the tracking origin down by (reference space changes), not yet taken
        /// into VRRig.FloorOffset, so the floor you calibrated on stays where it was.</summary>
        public float FloorShiftPending;
        public float LastSpaceChange = -100f;   // unscaled time of the last reference space change
        int _spaceChanges;

        // Per-frame (main thread)
        public bool FrameWaited;            // xrWaitFrame called, submission pending
        public bool FlipInLayer;
        public volatile bool FlipCopyFailed;
        public IntPtr DevFlipTarget; public volatile bool DevFlipDone;   // dev check: one flip copy of the left eye into a test texture   // render thread -> main thread: go back to the flip blit
        public IntPtr Device => _device;
        public IntPtr EyeImage(int eye) => _eyeImages[eye] != null && _eyeImages[eye].Length > 0 ? _eyeImages[eye][0] : IntPtr.Zero;            // XR_FB_composition_layer_image_layout enabled: bottom-up images are flipped by the compositor
        int _waitErrors;                    // a persistent failure is logged a few times, not every frame
        public XrFrameState FrameState;
        public readonly XrView[] Views = new XrView[2];
        public bool ViewsValid;
        public Pose Head; public bool HeadValid;
        public Pose RealHead;               // runtime head pose before any debug override

        // --- handles ---
        ulong _instance, _systemId, _session, _space, _viewSpace;
        bool _handExt, _handSourceExt;
        public XrHandTracking HandTracking;
        IntPtr _device;
        D3D11.Context _context;
        readonly ulong[] _eyeSwapchain = new ulong[2];
        readonly IntPtr[][] _eyeImages = new IntPtr[2][];
        ulong _uiSwapchain; IntPtr[] _uiImages;

        // --- render-thread plumbing ---
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void RenderEventFn(int eventId);
        static RenderEventFn _renderEventDelegate;   // keep alive
        static IntPtr _renderEventPtr;
        const int EventInit = 1, EventDestroy = 2, EventSubmitBase = 100, EventBeginFrame = 3;
        bool _begun;   // render thread: xrBeginFrame called for the frame being rendered

        public struct Submit
        {
            public long DisplayTime; public bool ShouldRender, EyesValid;
            public XrPosef Pose0, Pose1; public XrFovf Fov0, Fov1;
            public IntPtr Src0, Src1; public bool EyesBottomUp, FlipCopy;
            public bool UiEnabled, UiOpaque; public XrPosef UiPose; public float UiW, UiH; public IntPtr UiSrc;
        }
        readonly Submit[] _slots = new Submit[4];
        int _slotIndex;

        // Unmanaged composition-layer memory (stable for the render thread)
        XrCompositionLayerProjection* _projLayer;
        XrCompositionLayerProjectionView* _projViews;
        XrCompositionLayerQuad* _quadLayer;
        XrCompositionLayerImageLayoutFB* _flipLayout;
        void** _layerPtrs;

        public XrRuntime()
        {
            Instance = this;
            _renderEventDelegate = OnRenderEvent;
            _renderEventPtr = Marshal.GetFunctionPointerForDelegate(_renderEventDelegate);
            _projLayer = (XrCompositionLayerProjection*)Marshal.AllocHGlobal(sizeof(XrCompositionLayerProjection));
            _projViews = (XrCompositionLayerProjectionView*)Marshal.AllocHGlobal(sizeof(XrCompositionLayerProjectionView) * 2);
            _quadLayer = (XrCompositionLayerQuad*)Marshal.AllocHGlobal(sizeof(XrCompositionLayerQuad));
            _layerPtrs = (void**)Marshal.AllocHGlobal(sizeof(IntPtr) * 4);
            _flipLayout = (XrCompositionLayerImageLayoutFB*)Marshal.AllocHGlobal(sizeof(XrCompositionLayerImageLayoutFB));
            _flipLayout->type = (XrStructureType)XrCompositionLayerImageLayoutFB.Type; _flipLayout->next = null; _flipLayout->flags = XrCompositionLayerImageLayoutFB.VerticalFlip;
        }

        // ================================================================ init

        /// <summary>Main thread: kick off initialisation on the render thread using the device that owns <paramref name="anyUnityTexture"/>.</summary>
        public void BeginInit(Texture anyUnityTexture)
        {
            var tex = anyUnityTexture.GetNativeTexturePtr();
            if (tex == IntPtr.Zero) { InitState = -1; InitError = "No native texture pointer (graphics API not D3D11?)"; return; }
            _device = D3D11.GetDevice(tex);
            if (_device == IntPtr.Zero) { InitState = -1; InitError = "Could not get ID3D11Device"; return; }
            GL.IssuePluginEvent(_renderEventPtr, EventInit);
        }

        bool _ranBefore; string _lastInitError;

        void InitOnRenderThread()
        {
            try
            {
                CreateInstance();
                CreateSession();
                CreateSwapchains();
                InitState = 1; _ranBefore = true; _lastInitError = null;
            }
            catch (Exception e)
            {
                InitError = e.Message;
                var r = (e as OpenXRException)?.Result ?? XrResult.ErrorRuntimeFailure;
                InitRetryable = r == XrResult.ErrorRuntimeUnavailable || r == XrResult.ErrorFormFactorUnavailable
                                || r == XrResult.ErrorInitializationFailed || r == XrResult.ErrorInstanceLost
                                // a runtime that worked before is only restarting
                                || (_ranBefore && (r == XrResult.ErrorRuntimeFailure || r == XrResult.ErrorSessionLost || r == XrResult.ErrorSystemInvalid));
                // retried every 5 s: a flat session's log would fill with the same line
                if (InitRetryable) { if (e.Message != _lastInitError) VRLog.Warn("OpenXR not available yet: " + e.Message); _lastInitError = e.Message; }
                else VRLog.Error("OpenXR init failed: " + e);
                DestroyHandles();
                ReleaseGraphics();
                InitState = -1;
            }
        }

        /// <summary>Set by the render thread once BeginDestroy's teardown ran: a new init may start.</summary>
        public volatile bool Destroyed = true;

        /// <summary>Main thread, VR stopping (runtime gone or exiting): the session and instance (with their swapchains, spaces
        /// and actions) are destroyed on the render thread after the frames already queued, so VR can start again later
        /// (a restarted runtime) instead of staying off until the game restarts.</summary>
        public void BeginDestroy()
        {
            Destroyed = false;
            GL.IssuePluginEvent(_renderEventPtr, EventDestroy);
        }

        void DestroyOnRenderThread()
        {
            try { Native.MotionFlush(); } catch { }   // the native view caches hold the old swapchain and eye images
            DestroyHandles();
            SessionRunning = false; SessionState = XrSessionState.Unknown; FrameWaited = false; _begun = false; ShouldQuit = false; ViewsValid = false;
            _flipFailed = false; FlipCopyFailed = false; InitState = 0; DevFlipTarget = IntPtr.Zero;
            ReleaseGraphics();
            Destroyed = true;
            VRLog.Info("OpenXR session and instance destroyed");
        }

        void ReleaseGraphics()
        {
            if (_context != null) { D3D11.Release(_context.Ptr); _context = null; }
            if (_device != IntPtr.Zero) { D3D11.Release(_device); _device = IntPtr.Zero; }
        }

        void DestroyHandles()
        {
            try
            {
                HandTracking?.Destroy(); HandTracking = null;
                if (_session != 0) { XrNative.xrDestroySession(_session); _session = 0; }
                if (_instance != 0) { XrNative.xrDestroyInstance(_instance); _instance = 0; }
            }
            catch (Exception e) { VRLog.Warn("DestroyHandles: " + e.Message); }
        }

        void CreateInstance()
        {
            uint count = 0;
            XrNative.Check(XrNative.xrEnumerateInstanceExtensionProperties(null, 0, &count, null), "xrEnumerateInstanceExtensionProperties");
            var props = new XrExtensionProperties[count];
            for (int i = 0; i < count; i++) props[i].type = XrStructureType.ExtensionProperties;
            var available = new HashSet<string>();
            fixed (XrExtensionProperties* p = props)
            {
                XrNative.Check(XrNative.xrEnumerateInstanceExtensionProperties(null, count, &count, p), "xrEnumerateInstanceExtensionProperties");
                for (int i = 0; i < count; i++) available.Add(XrNative.ReadString(p[i].extensionName, 128));
            }
            VRLog.Info("OpenXR extensions: " + string.Join(", ", available));
            if (!available.Contains("XR_KHR_D3D11_enable"))
                throw new Exception("Runtime does not support XR_KHR_D3D11_enable");

            var exts = new List<string> { "XR_KHR_D3D11_enable" };
            bool hpProfile = available.Contains("XR_EXT_hp_mixed_reality_controller");
            if (hpProfile) exts.Add("XR_EXT_hp_mixed_reality_controller");
            // Eye tracking (Steam Frame, Quest Pro, Vive Pro Eye, Varjo...): the extension Valve documents for Steam Frame.
            bool eyeGazeExt = available.Contains("XR_EXT_eye_gaze_interaction");
            if (eyeGazeExt) exts.Add("XR_EXT_eye_gaze_interaction");
            // Finger tracking (Index controllers' finger sensing, or optical hand tracking)
            // the eye images can go to the compositor bottom-up as Unity renders them (no flip copy per eye)
            FlipInLayer = available.Contains("XR_FB_composition_layer_image_layout");
            if (FlipInLayer) exts.Add("XR_FB_composition_layer_image_layout");
            _handExt = available.Contains("XR_EXT_hand_tracking");
            if (_handExt) exts.Add("XR_EXT_hand_tracking");
            _handSourceExt = _handExt && available.Contains("XR_EXT_hand_tracking_data_source");
            if (_handSourceExt) exts.Add("XR_EXT_hand_tracking_data_source");
            var extPtrs = new IntPtr[exts.Count];
            for (int i = 0; i < exts.Count; i++) extPtrs[i] = Marshal.StringToHGlobalAnsi(exts[i]);
            try
            {
                var ci = new XrInstanceCreateInfo { type = XrStructureType.InstanceCreateInfo };
                XrNative.WriteString(ci.applicationInfo.applicationName, 128, "Onirism VR");
                ci.applicationInfo.applicationVersion = 1;
                XrNative.WriteString(ci.applicationInfo.engineName, 128, "Unity");
                ci.applicationInfo.engineVersion = 6000;
                ci.applicationInfo.apiVersion = XrConst.MakeVersion(1, 0, 0);
                fixed (IntPtr* ep = extPtrs)
                {
                    ci.enabledExtensionCount = (uint)exts.Count;
                    ci.enabledExtensionNames = (byte**)ep;
                    ulong inst;
                    XrNative.Check(XrNative.xrCreateInstance(&ci, &inst), "xrCreateInstance");
                    _instance = inst;
                }
            }
            finally { foreach (var p in extPtrs) Marshal.FreeHGlobal(p); }

            var ip = new XrInstanceProperties { type = XrStructureType.InstanceProperties };
            if (XrNative.xrGetInstanceProperties(_instance, &ip) >= 0)
                RuntimeName = XrNative.ReadString(ip.runtimeName, 128) + $" {ip.runtimeVersion >> 48}.{(ip.runtimeVersion >> 32) & 0xffff}.{ip.runtimeVersion & 0xffffffff}";

            var sgi = new XrSystemGetInfo { type = XrStructureType.SystemGetInfo, formFactor = XrConst.FormFactorHmd };
            ulong sys;
            XrNative.Check(XrNative.xrGetSystem(_instance, &sgi, &sys), "xrGetSystem (is the headset connected and the runtime running?)");
            _systemId = sys;
            var ht = new XrSystemHandTrackingPropertiesEXT { type = XrHandTracking.SystemProps };
            var eg = new XrSystemEyeGazeInteractionPropertiesEXT { type = XrStructureType.SystemEyeGazeInteractionPropertiesEXT, next = _handExt ? &ht : null };
            var sp = new XrSystemProperties { type = XrStructureType.SystemProperties, next = eyeGazeExt ? (void*)&eg : _handExt ? &ht : null };
            bool haveProperties = XrNative.xrGetSystemProperties(_instance, _systemId, &sp) >= 0;
            if (haveProperties)
                SystemName = XrNative.ReadString(sp.systemName, 256);
            EyeTrackingSupported = haveProperties && eyeGazeExt && eg.supportsEyeGazeInteraction != 0;
            _handExt &= haveProperties && ht.supportsHandTracking != 0;
            VRLog.Info("Hand tracking: " + (_handExt ? "supported" + (_handSourceExt ? " (controller data source)" : "") : "no"));
            VRLog.Info($"OpenXR runtime: {RuntimeName}, system: {SystemName}, eye tracking: {(EyeTrackingSupported ? "yes" : eyeGazeExt ? "extension present, no eye tracker" : "no")}");

            Input = new XrInput(_instance, hpProfile, EyeTrackingSupported);
        }

        void CreateSession()
        {
            var getReq = XrNative.GetProc<XrNative.PFN_xrGetD3D11GraphicsRequirementsKHR>(_instance, "xrGetD3D11GraphicsRequirementsKHR");
            if (getReq == null) throw new Exception("xrGetD3D11GraphicsRequirementsKHR missing");
            var req = new XrGraphicsRequirementsD3D11KHR { type = XrStructureType.GraphicsRequirementsD3D11KHR };
            XrNative.Check(getReq(_instance, _systemId, &req), "xrGetD3D11GraphicsRequirementsKHR");
            VRLog.Info($"D3D11 requirements: LUID {req.adapterLuid.HighPart:x}:{req.adapterLuid.LowPart:x}, min feature level 0x{req.minFeatureLevel:x}");

            var binding = new XrGraphicsBindingD3D11KHR { type = XrStructureType.GraphicsBindingD3D11KHR, device = _device };
            var sci = new XrSessionCreateInfo { type = XrStructureType.SessionCreateInfo, next = &binding, systemId = _systemId };
            ulong session;
            XrNative.Check(XrNative.xrCreateSession(_instance, &sci, &session), "xrCreateSession");
            _session = session;
            _context = new D3D11.Context(D3D11.GetImmediateContext(_device));

            // Reference spaces: prefer STAGE (floor origin), fall back to LOCAL.
            uint n = 0;
            XrNative.xrEnumerateReferenceSpaces(_session, 0, &n, null);
            var spaces = new XrReferenceSpaceType[n];
            fixed (XrReferenceSpaceType* ps = spaces) XrNative.xrEnumerateReferenceSpaces(_session, n, &n, ps);
            StageSpace = Array.IndexOf(spaces, XrReferenceSpaceType.Stage) >= 0;
            var rsci = new XrReferenceSpaceCreateInfo
            {
                type = XrStructureType.ReferenceSpaceCreateInfo,
                referenceSpaceType = StageSpace ? XrReferenceSpaceType.Stage : XrReferenceSpaceType.Local,
                poseInReferenceSpace = XrPosef.Identity,
            };
            ulong space;
            XrNative.Check(XrNative.xrCreateReferenceSpace(_session, &rsci, &space), "xrCreateReferenceSpace");
            _space = space;
            rsci.referenceSpaceType = XrReferenceSpaceType.View;
            XrNative.Check(XrNative.xrCreateReferenceSpace(_session, &rsci, &space), "xrCreateReferenceSpace(view)");
            _viewSpace = space;
            VRLog.Info("Tracking space: " + (StageSpace ? "STAGE" : "LOCAL"));

            Input.AttachToSession(_session);
            if (_handExt) HandTracking = XrHandTracking.TryCreate(_instance, _session, _handSourceExt);
        }

        void CreateSwapchains()
        {
            uint n = 0;
            XrNative.Check(XrNative.xrEnumerateViewConfigurationViews(_instance, _systemId, XrConst.ViewConfigStereo, 0, &n, null), "xrEnumerateViewConfigurationViews");
            var vcv = new XrViewConfigurationView[n];
            for (int i = 0; i < n; i++) vcv[i].type = XrStructureType.ViewConfigurationView;
            fixed (XrViewConfigurationView* p = vcv)
                XrNative.Check(XrNative.xrEnumerateViewConfigurationViews(_instance, _systemId, XrConst.ViewConfigStereo, n, &n, p), "xrEnumerateViewConfigurationViews");

            // the symmetric frustum is a little wider than the lens frustum (mostly horizontally): add pixels to keep density
            float sw = Plugin.Cfg.SymmetricProjection.Value ? 1.1f : 1f, sh = Plugin.Cfg.SymmetricProjection.Value ? 1.04f : 1f;
            float scale = Mathf.Clamp(Plugin.Cfg.RenderScale.Value, 0.3f, 2f);
            // developer testing: the simulated headset's tiny eyes can be enlarged to measure GPU cost at headset resolution
            if (float.TryParse(Environment.GetEnvironmentVariable("ONIRISMVR_EYE_SCALE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var devScale) && devScale > 0f)
                scale = Mathf.Clamp(devScale, 0.3f, 10f);
            EyeWidth = Mathf.Min((int)(vcv[0].recommendedImageRectWidth * scale * sw), (int)vcv[0].maxImageRectWidth) & ~1;
            EyeHeight = Mathf.Min((int)(vcv[0].recommendedImageRectHeight * scale * sh), (int)vcv[0].maxImageRectHeight) & ~1;
            VRLog.Info($"Recommended eye size {vcv[0].recommendedImageRectWidth}x{vcv[0].recommendedImageRectHeight}, using {EyeWidth}x{EyeHeight} (scale {scale})");

            XrNative.xrEnumerateSwapchainFormats(_session, 0, &n, null);
            var formats = new long[n];
            fixed (long* pf = formats) XrNative.xrEnumerateSwapchainFormats(_session, n, &n, pf);
            VRLog.Info("Swapchain formats: " + string.Join(",", formats));
            if (Array.IndexOf(formats, D3D11.DXGI_FORMAT_R8G8B8A8_UNORM_SRGB) >= 0) SwapchainFormat = D3D11.DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
            else if (Array.IndexOf(formats, D3D11.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB) >= 0) SwapchainFormat = D3D11.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB;
            else throw new Exception("No sRGB 8-bit swapchain format offered");

            for (int eye = 0; eye < 2; eye++)
                _eyeImages[eye] = MakeSwapchain(EyeWidth, EyeHeight, out _eyeSwapchain[eye]);

            UiWidth = Plugin.Cfg.UiResolutionX.Value; UiHeight = Plugin.Cfg.UiResolutionY.Value;
            _uiImages = MakeSwapchain(UiWidth, UiHeight, out _uiSwapchain);
        }

        IntPtr[] MakeSwapchain(int w, int h, out ulong swapchain)
        {
            var sci = new XrSwapchainCreateInfo
            {
                type = XrStructureType.SwapchainCreateInfo,
                usageFlags = XrConst.SwapchainUsageColorAttachment | XrConst.SwapchainUsageSampled | XrConst.SwapchainUsageTransferDst,
                format = SwapchainFormat, sampleCount = 1, width = (uint)w, height = (uint)h, faceCount = 1, arraySize = 1, mipCount = 1,
            };
            ulong sc;
            XrNative.Check(XrNative.xrCreateSwapchain(_session, &sci, &sc), "xrCreateSwapchain");
            swapchain = sc;
            uint n = 0;
            XrNative.Check(XrNative.xrEnumerateSwapchainImages(sc, 0, &n, null), "xrEnumerateSwapchainImages");
            var imgs = new XrSwapchainImageD3D11KHR[n];
            for (int i = 0; i < n; i++) imgs[i].type = XrStructureType.SwapchainImageD3D11KHR;
            fixed (XrSwapchainImageD3D11KHR* p = imgs)
                XrNative.Check(XrNative.xrEnumerateSwapchainImages(sc, n, &n, p), "xrEnumerateSwapchainImages");
            var result = new IntPtr[n];
            for (int i = 0; i < n; i++) result[i] = imgs[i].texture;
            return result;
        }

        /// <summary>Unity RenderTextureFormat matching the swapchain so CopyResource is legal.</summary>
        public RenderTextureFormat UnityColorFormat =>
            SwapchainFormat == D3D11.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB ? RenderTextureFormat.BGRA32 : RenderTextureFormat.ARGB32;

        // ================================================================ main-thread frame loop

        public void PollEvents()
        {
            if (_instance == 0) return;
            var buf = new XrEventDataBuffer();
            while (true)
            {
                buf.type = XrStructureType.EventDataBuffer; buf.next = null;
                var r = XrNative.xrPollEvent(_instance, &buf);
                if (r != XrResult.Success) break;
                switch (buf.type)
                {
                    case XrStructureType.EventDataSessionStateChanged:
                        var ev = *(XrEventDataSessionStateChanged*)&buf;
                        OnSessionState(ev.state);
                        break;
                    case XrStructureType.EventDataInstanceLossPending:
                        VRLog.Warn("OpenXR instance loss pending");
                        ShouldQuit = true;
                        break;
                    case XrStructureType.EventDataInteractionProfileChanged:
                        Input.RefreshInteractionProfiles(_session);
                        break;
                    case XrStructureType.EventDataReferenceSpaceChangePending:
                    {
                        var rc = *(XrEventDataReferenceSpaceChangePending*)&buf;
                        bool ours = rc.referenceSpaceType == (StageSpace ? XrReferenceSpaceType.Stage : XrReferenceSpaceType.Local);
                        float dy = rc.poseValid != 0 ? rc.poseInPreviousSpace.position.y : 0f;
                        if (ours) { LastSpaceChange = Time.unscaledTime; FloorShiftPending += dy; }
                        // the runtime can send these in bursts: the first few, then every 50th
                        if (++_spaceChanges <= 3 || _spaceChanges % 50 == 0)
                            VRLog.Info($"Reference space change #{_spaceChanges}: {rc.referenceSpaceType}{(ours ? " (ours)" : "")}, " +
                                       (rc.poseValid != 0 ? $"new origin at {ToUnity(rc.poseInPreviousSpace.position)} in the old one" : "no pose given"));
                        break;
                    }
                }
            }
        }

        void OnSessionState(XrSessionState s)
        {
            VRLog.Info($"Session state: {SessionState} -> {s}");
            SessionState = s;
            switch (s)
            {
                case XrSessionState.Ready:
                    var bi = new XrSessionBeginInfo { type = XrStructureType.SessionBeginInfo, primaryViewConfigurationType = XrConst.ViewConfigStereo };
                    var r = XrNative.xrBeginSession(_session, &bi);
                    SessionRunning = r >= 0;
                    if (!SessionRunning) VRLog.Error("xrBeginSession failed: " + r);
                    break;
                case XrSessionState.Stopping:
                    SessionRunning = false;
                    XrNative.xrEndSession(_session);
                    break;
                case XrSessionState.Exiting:
                case XrSessionState.LossPending:
                    SessionRunning = false;
                    ShouldQuit = true;
                    break;
            }
        }

        /// <summary>Main thread, start of frame. Blocks for frame pacing, then syncs input and locates head/hands.</summary>
        public void WaitFrame()
        {
            // a frame waited for but never submitted (an exception before AfterRender's submit) is ended without layers:
            // the runtime would otherwise block this xrWaitFrame for good
            if (FrameWaited) QueueSubmit(IntPtr.Zero, IntPtr.Zero, false, default, default, IntPtr.Zero);
            FrameWaited = false;
            if (!SessionRunning) { Input?.Sync(_session, false); return; }
            var wi = new XrFrameWaitInfo { type = XrStructureType.FrameWaitInfo };
            var fs = new XrFrameState { type = XrStructureType.FrameState };
            var r = XrNative.xrWaitFrame(_session, &wi, &fs);
            if (r < 0)
            {
                // a runtime that went away (service stopped or crashed) sends no state event: stop VR instead of failing
                // (and logging) every frame
                if (r == XrResult.ErrorSessionLost || r == XrResult.ErrorInstanceLost) { if (!ShouldQuit) VRLog.Error("xrWaitFrame: " + r + ": the VR runtime is gone"); ShouldQuit = true; }
                else if (_waitErrors++ < 10 || _waitErrors % 500 == 0) VRLog.Error($"xrWaitFrame: {r} ({_waitErrors}x)");
                return;
            }
            FrameState = fs;
            FrameWaited = true;
            GL.IssuePluginEvent(_renderEventPtr, EventBeginFrame);
            Input.Sync(_session, IsFocused);
            LocateTracking(fs.predictedDisplayTime);
            RealHead = Head;
            VRDebugInput.Apply(this);
        }

        void LocateTracking(long time)
        {
            var loc = new XrSpaceLocation { type = XrStructureType.SpaceLocation };
            if (XrNative.xrLocateSpace(_viewSpace, _space, time, &loc) >= 0 && (loc.locationFlags & XrConst.SpaceLocationOrientationValid) != 0)
            { Head = ToUnity(loc.pose); HeadValid = true; }
            else HeadValid = false;

            if (HandTracking != null && Plugin.Cfg.FingerTracking.Value) HandTracking.Locate(_space, time);
            else if (HandTracking != null) HandTracking.Active[0] = HandTracking.Active[1] = false;

            GazeValid = false;
            if (Input.GazeSpace != 0 && Input.GazeActive)
            {
                loc = new XrSpaceLocation { type = XrStructureType.SpaceLocation };
                if (XrNative.xrLocateSpace(Input.GazeSpace, _space, time, &loc) >= 0 && (loc.locationFlags & XrConst.SpaceLocationOrientationValid) != 0)
                { Gaze = ToUnity(loc.pose); GazeValid = true; }
            }

            for (int i = 0; i < 2; i++)
            {
                var h = Input.Hands[i];
                var vel = new XrSpaceVelocity { type = XrStructureType.SpaceVelocity };
                loc = new XrSpaceLocation { type = XrStructureType.SpaceLocation, next = &vel };
                const ulong both = XrConst.SpaceLocationOrientationValid | XrConst.SpaceLocationPositionValid;
                h.Velocity = h.AngularVelocity = Vector3.zero;
                bool ok = XrNative.xrLocateSpace(Input.GripSpaces[i], _space, time, &loc) >= 0
                          && (loc.locationFlags & both) == both;
                h.PoseValid = ok;
                if (ok)
                {
                    var p = ToUnity(loc.pose); h.GripPosition = p.position; h.GripRotation = p.rotation;
                    if ((vel.velocityFlags & XrConst.SpaceVelocityLinearValid) != 0) h.Velocity = ToUnity(vel.linearVelocity);
                    if ((vel.velocityFlags & XrConst.SpaceVelocityAngularValid) != 0) h.AngularVelocity = ToUnityAngular(vel.angularVelocity);
                }
                loc = new XrSpaceLocation { type = XrStructureType.SpaceLocation };
                if (XrNative.xrLocateSpace(Input.AimSpaces[i], _space, time, &loc) >= 0 && (loc.locationFlags & both) == both)
                { var p = ToUnity(loc.pose); h.AimPosition = p.position; h.AimRotation = p.rotation; }
                else { h.AimPosition = h.GripPosition; h.AimRotation = h.GripRotation; }
            }
        }

        /// <summary>Main thread, just before rendering: get per-eye poses/FOVs for this frame.</summary>
        /// <summary>
        /// Smallest centred frustum enclosing the headset's (often asymmetric) one. The game's image effects (fog,
        /// sky scattering, volumetrics, Beautify...) rebuild view rays from fieldOfView/aspect assuming a centred
        /// frustum; with the real asymmetric projection part of the view gets the effect wrong (the faint pale "box").
        /// Rendering this frustum and submitting it as the view's fov is exact for every effect; the compositor only
        /// shows the part your lenses see.
        /// </summary>
        public static XrFovf Symmetric(XrFovf f)
        {
            float h = Mathf.Max(Mathf.Abs(f.angleLeft), Mathf.Abs(f.angleRight));
            float v = Mathf.Max(Mathf.Abs(f.angleUp), Mathf.Abs(f.angleDown));
            return new XrFovf { angleLeft = -h, angleRight = h, angleUp = v, angleDown = -v };
        }

        public void LocateViews()
        {
            ViewsValid = false;
            if (!FrameWaited) return;
            var vli = new XrViewLocateInfo { type = XrStructureType.ViewLocateInfo, viewConfigurationType = XrConst.ViewConfigStereo, displayTime = FrameState.predictedDisplayTime, space = _space };
            var vs = new XrViewState { type = XrStructureType.ViewState };
            uint n = 0;
            fixed (XrView* pv = Views)
            {
                pv[0].type = pv[1].type = XrStructureType.View; pv[0].next = pv[1].next = null;
                if (XrNative.xrLocateViews(_session, &vli, &vs, 2, &n, pv) < 0) return;
            }
            const ulong both = XrConst.SpaceLocationOrientationValid | XrConst.SpaceLocationPositionValid;
            ViewsValid = (vs.viewStateFlags & both) == both;   // a view without a valid position would render from the origin
            if (Plugin.Cfg.SymmetricProjection.Value) { Views[0].fov = Symmetric(Views[0].fov); Views[1].fov = Symmetric(Views[1].fov); }
            if (ViewsValid && VRDebugInput.HeadOverridden)
            {
                // Re-base the eyes from the real head onto the scripted head.
                var inv = Quaternion.Inverse(RealHead.rotation);
                for (int i = 0; i < 2; i++)
                {
                    var p = ToUnity(Views[i].pose);
                    var lp = inv * (p.position - RealHead.position); var lr = inv * p.rotation;
                    Views[i].pose = ToXr(new Pose(Head.position + Head.rotation * lp, Head.rotation * lr));
                }
            }
        }

        /// <summary>Main thread, after eye cameras have been rendered. Queues compositor submission on the render thread.
        /// Must be called exactly once for every successful WaitFrame.</summary>
        public void QueueSubmit(IntPtr leftTex, IntPtr rightTex, bool uiEnabled, Pose uiPoseTracking, Vector2 uiSize, IntPtr uiTex, bool uiOpaque = false, bool eyesBottomUp = false, bool flipCopy = false)
        {
            if (!FrameWaited) return;
            FrameWaited = false;
            int slot = _slotIndex = (_slotIndex + 1) % _slots.Length;
            ref var s = ref _slots[slot];
            s.DisplayTime = FrameState.predictedDisplayTime;
            s.ShouldRender = FrameState.shouldRender != 0;
            s.EyesValid = ViewsValid && leftTex != IntPtr.Zero && rightTex != IntPtr.Zero;
            s.Pose0 = Views[0].pose; s.Pose1 = Views[1].pose; s.Fov0 = Views[0].fov; s.Fov1 = Views[1].fov;
            s.Src0 = leftTex; s.Src1 = rightTex; s.EyesBottomUp = eyesBottomUp; s.FlipCopy = flipCopy;
            s.UiEnabled = uiEnabled && uiTex != IntPtr.Zero; s.UiOpaque = uiOpaque;
            s.UiPose = ToXr(uiPoseTracking); s.UiW = uiSize.x; s.UiH = uiSize.y; s.UiSrc = uiTex;
            GL.IssuePluginEvent(_renderEventPtr, EventSubmitBase + slot);
        }

        public void Haptic(int hand, float amp, float seconds, float frequency = 0f) => Input?.Haptic(_session, hand, amp, seconds, frequency);

        public void RequestExit()
        {
            if (_session != 0 && SessionRunning) XrNative.xrRequestExitSession(_session);
        }

        // ================================================================ render thread

        void OnRenderEvent(int eventId)
        {
            try
            {
                if (eventId == EventInit) InitOnRenderThread();
                else if (eventId == EventDestroy) DestroyOnRenderThread();
                else if (eventId == EventBeginFrame) BeginFrameOnRenderThread();
                else if (eventId >= EventSubmitBase && eventId < EventSubmitBase + _slots.Length) SubmitOnRenderThread(ref _slots[eventId - EventSubmitBase]);
            }
            catch (Exception e) { VRLog.Error("Render thread: " + e); }
        }

        /// <summary>Render thread, right after the main thread's xrWaitFrame: the frame is begun before its rendering is
        /// queued, so the runtime sees the real begin-to-end span and the next xrWaitFrame need not wait for this frame's
        /// whole render-thread work (begin used to be issued together with the end).</summary>
        void BeginFrameOnRenderThread()
        {
            var fbi = new XrFrameBeginInfo { type = XrStructureType.FrameBeginInfo };
            var r = XrNative.xrBeginFrame(_session, &fbi);
            _begun = r >= 0;
            if (r < 0 && (_submitErrors++ < 10 || _submitErrors % 500 == 0)) VRLog.Error($"xrBeginFrame: {r} ({_submitErrors}x)");
        }

        void SubmitOnRenderThread(ref Submit s)
        {
            if (!_begun) { BeginFrameOnRenderThread(); if (!_begun) return; }
            _begun = false;
            XrResult r;

            uint layerCount = 0;
            if (s.ShouldRender)
            {
                if (DevFlipTarget != IntPtr.Zero && s.FlipCopy && s.Src0 != IntPtr.Zero) { DevFlipDone = Native.FlipCopy(DevFlipTarget, s.Src0) || true; DevFlipTarget = IntPtr.Zero; }
                bool ok = s.EyesValid && (CopyToSwapchain(_eyeSwapchain[0], _eyeImages[0], s.Src0, s.FlipCopy) & CopyToSwapchain(_eyeSwapchain[1], _eyeImages[1], s.Src1, s.FlipCopy));
                if (ok)
                {
                    for (int eye = 0; eye < 2; eye++)
                    {
                        var v = &_projViews[eye];
                        v->type = XrStructureType.CompositionLayerProjectionView; v->next = null;
                        v->pose = eye == 0 ? s.Pose0 : s.Pose1;
                        v->fov = eye == 0 ? s.Fov0 : s.Fov1;
                        v->subImage.swapchain = _eyeSwapchain[eye];
                        v->subImage.imageRect = new XrRect2Di { extent = new XrExtent2Di { width = EyeWidth, height = EyeHeight } };
                        v->subImage.imageArrayIndex = 0;
                    }
                    _projLayer->type = XrStructureType.CompositionLayerProjection; _projLayer->next = s.EyesBottomUp ? _flipLayout : null;
                    _projLayer->layerFlags = 0; _projLayer->space = _space; _projLayer->viewCount = 2; _projLayer->views = _projViews;
                    _layerPtrs[layerCount++] = _projLayer;
                }
                if (s.UiEnabled && CopyToSwapchain(_uiSwapchain, _uiImages, s.UiSrc))
                {
                    _quadLayer->type = XrStructureType.CompositionLayerQuad; _quadLayer->next = null;
                    _quadLayer->layerFlags = s.UiOpaque ? 0UL : XrConst.LayerBlendTextureSourceAlpha;
                    _quadLayer->space = _space; _quadLayer->eyeVisibility = 0;
                    _quadLayer->subImage.swapchain = _uiSwapchain;
                    _quadLayer->subImage.imageRect = new XrRect2Di { extent = new XrExtent2Di { width = UiWidth, height = UiHeight } };
                    _quadLayer->subImage.imageArrayIndex = 0;
                    _quadLayer->pose = s.UiPose;
                    _quadLayer->size = new XrExtent2Df { width = s.UiW, height = s.UiH };
                    _layerPtrs[layerCount++] = _quadLayer;
                }
            }

            var fei = new XrFrameEndInfo
            {
                type = XrStructureType.FrameEndInfo, displayTime = s.DisplayTime,
                environmentBlendMode = XrConst.BlendOpaque, layerCount = layerCount, layers = layerCount > 0 ? _layerPtrs : null,
            };
            r = XrNative.xrEndFrame(_session, &fei);
            if (r < 0 && (_submitErrors++ < 10 || _submitErrors % 500 == 0)) VRLog.Error($"xrEndFrame: {r} ({_submitErrors}x)");
        }
        int _submitErrors;   // render thread: a persistent failure is logged a few times, not every frame

        bool _flipFailed;
        bool CopyToSwapchain(ulong swapchain, IntPtr[] images, IntPtr src, bool flip = false)
        {
            if (src == IntPtr.Zero) return false;
            var ai = new XrSwapchainImageAcquireInfo { type = XrStructureType.SwapchainImageAcquireInfo };
            uint idx;
            if (XrNative.xrAcquireSwapchainImage(swapchain, &ai, &idx) < 0) return false;
            var wi = new XrSwapchainImageWaitInfo { type = XrStructureType.SwapchainImageWaitInfo, timeout = XrConst.InfiniteDuration };
            var wait = XrNative.xrWaitSwapchainImage(swapchain, &wi);
            if (wait != XrResult.Success)
            {
                // Only a successfully waited image can be released. Recreate the session
                // rather than reusing a swapchain with an outstanding acquisition.
                VRLog.Error("xrWaitSwapchainImage: " + wait);
                ShouldQuit = true;
                return false;
            }
            if (!flip) _context.CopyResource(images[idx], src);
            else if (!Native.FlipCopy(images[idx], src))
            {
                _context.CopyResource(images[idx], src);
                if (!_flipFailed) { _flipFailed = true; FlipCopyFailed = true; VRLog.Error("Flip copy failed: " + Native.LastError); }
            }
            var ri = new XrSwapchainImageReleaseInfo { type = XrStructureType.SwapchainImageReleaseInfo };
            var release = XrNative.xrReleaseSwapchainImage(swapchain, &ri);
            if (release == XrResult.Success) return true;
            VRLog.Error("xrReleaseSwapchainImage: " + release);
            ShouldQuit = true;
            return false;
        }

        // ================================================================ conversions (OpenXR RH -Z fwd  <->  Unity LH +Z fwd)

        public static Vector3 ToUnity(XrVector3f v) => new Vector3(v.x, v.y, -v.z);
        public static Vector3 ToUnityAngular(XrVector3f v) => new Vector3(-v.x, -v.y, v.z);
        public static Quaternion ToUnity(XrQuaternionf q) => new Quaternion(-q.x, -q.y, q.z, q.w);
        public static Pose ToUnity(XrPosef p) => new Pose(ToUnity(p.position), ToUnity(p.orientation));
        public static XrPosef ToXr(Pose p) => new XrPosef
        {
            position = new XrVector3f { x = p.position.x, y = p.position.y, z = -p.position.z },
            orientation = new XrQuaternionf { x = -p.rotation.x, y = -p.rotation.y, z = p.rotation.z, w = p.rotation.w },
        };

        public static Matrix4x4 Projection(XrFovf fov, float near, float far)
        {
            float l = Mathf.Tan(fov.angleLeft) * near, r = Mathf.Tan(fov.angleRight) * near;
            float t = Mathf.Tan(fov.angleUp) * near, b = Mathf.Tan(fov.angleDown) * near;
            return Matrix4x4.Frustum(l, r, b, t, near, far);
        }
    }
}
