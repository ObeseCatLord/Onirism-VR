using System;
using System.IO;
using System.Runtime.InteropServices;
using OnirismVR.XR;
using UnityEngine;
using UnityEngine.Rendering;

namespace OnirismVR.VR
{
    /// <summary>
    /// DLSS / DLAA per eye. Each eye renders at DLSS's input resolution with a sub-pixel jittered projection (Halton 2,3),
    /// Unity's motion vectors (unjittered) and depth are copied out of the camera's render, and on the render thread an
    /// NGX SuperSampling feature per eye (each keeps its own history) reconstructs the full-resolution eye image. The
    /// game's post effects run before DLSS on the jittered frame (display-referred input, non-HDR mode). DLAA = DLSS at
    /// 100% input resolution: anti-aliasing only.
    /// </summary>
    public static class VRDlss
    {
        public enum Mode { Off, DLAA, Quality, Balanced, Performance, UltraPerformance }
        static readonly float[] Ratio = { 1f, 1f, 0.667f, 0.58f, 0.5f, 0.333f };
        static readonly int[] PerfQuality = { 0, 5, 2, 1, 0, 3 };   // NVSDK_NGX_PerfQuality_Value: MaxPerf 0, Balanced 1, MaxQuality 2, UltraPerf 3, UltraQuality 4, DLAA 5
        static readonly string[] PresetHint = { "", "DLSS.Hint.Render.Preset.DLAA", "DLSS.Hint.Render.Preset.Quality", "DLSS.Hint.Render.Preset.Balanced", "DLSS.Hint.Render.Preset.Performance", "DLSS.Hint.Render.Preset.UltraPerformance" };

        public static Mode Current { get { RefreshMode(); return _mode; } }
        public static Mode Parse(string s) { try { return (Mode)Enum.Parse(typeof(Mode), s.Replace(" ", "").Replace("DLSS", "").Replace("FSR", "").Replace("NativeAA", "DLAA"), true); } catch { return Mode.Off; } }
        /// <summary>AMD FSR 3.1 (any GPU) instead of DLSS.</summary>
        public static bool IsFsr { get { RefreshMode(); return _fsr; } }
        // read several times per eye: parsed only when the setting changes (Enum.Parse and the string work allocated every call)
        static string _modeFor; static Mode _mode; static bool _fsr;
        static void RefreshMode()
        {
            var s = Plugin.Cfg.Upscaler.Value;
            if (ReferenceEquals(s, _modeFor)) return;
            _modeFor = s; _mode = Parse(s ?? ""); _fsr = s != null && s.StartsWith("FSR", StringComparison.Ordinal);
        }
        public static string Status = "off";
        public static bool Available => IsFsr ? _fsrAvailable : _dlssAvailable;
        static bool _dlssAvailable, _fsrAvailable;   // NGX initialized and DLSS supported / FidelityFX runtime ready
        static bool _initRequested, _fsrInitRequested, _failed;
        public static bool Suspended;            // projected-screen mode: the eyes show a dark void
        public static bool QuadViews;            // quad-view foveation: the eyes are composited from two renders each, no upscaler
        public static bool Active => Available && Current != Mode.Off && !_failed && !Suspended && !QuadViews && Plugin.Cfg.Msaa.Value <= 1;   // MSAA eye targets can't take DLSS's output

        /// <summary>Quad views switched on or off: while they run, the upscaler's camera motion vectors, input textures and
        /// features are given back (each of the four renders would otherwise draw a motion-vector pass nobody reads).</summary>
        public static void SetQuadViews(bool on)
        {
            if (on == QuadViews) return;
            QuadViews = on; _resetNext = true;
            if (!on) return;
            ReleaseTextures(); ReleaseCamera();
            if (_evtPtr == IntPtr.Zero) return;
            GL.IssuePluginEvent(_evtPtr, EvtFlushViews);
            if (Ngx.Initialized) GL.IssuePluginEvent(_evtPtr, EvtReleaseDlss);
            if (_fsrAvailable) GL.IssuePluginEvent(_evtPtr, EvtReleaseFsr);
        }

        // per eye
        static readonly RenderTexture[] _color = new RenderTexture[2], _depth = new RenderTexture[2], _mv = new RenderTexture[2], _umv = new RenderTexture[2], _mask = new RenderTexture[2];
        static readonly IntPtr[] _feature = new IntPtr[2];
        static readonly int[] _featW = new int[2], _featH = new int[2], _featOW = new int[2], _featOH = new int[2], _featMode = new int[2], _featPreset = new int[2];
        static int _frame;
        static bool _resetNext = true;

        struct Eval { public IntPtr Color, Out, Depth, Mv, UnityMv, Mask; public Matrix4x4 CurToPrevUnity; public float Jx, Jy; public int W, H, OW, OH, Mode, Preset; public bool Reset, Fsr; public Matrix4x4 CurToPrev; public Native.FsrParams FsrP; }
        static readonly Eval[] _eval = new Eval[8];
        static int _evalSlot;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void RenderEventFn(int eventId);
        static RenderEventFn _evtDelegate; static IntPtr _evtPtr;
        const int EvtInit = 1, EvtRelease = 2, EvtInitFsr = 3, EvtReleaseDlss = 4, EvtReleaseFsr = 5, EvtFlushViews = 6, EvtEvalBase = 100;
        static readonly IntPtr[] _evalParams = new IntPtr[2];   // NGX parameter map per eye, reused every frame (render thread)
        static IntPtr _device;
        public static bool InitOnMainThread = true;   // NGX init stalls when run inside a render-thread plugin event

        /// <summary>Main thread, once VR runs: start NGX on the render thread (needs Unity's D3D11 device).</summary>
        public static void EnsureInit(Texture anyUnityTexture)
        {
            if (Current == Mode.Off || (IsFsr ? _fsrInitRequested : _initRequested)) return;
            if (_device == IntPtr.Zero)
            {
                var tex = anyUnityTexture != null ? anyUnityTexture.GetNativeTexturePtr() : IntPtr.Zero;
                if (tex == IntPtr.Zero) { Status = "no D3D11 device"; return; }
                _device = D3D11.GetDevice(tex);
            }
            if (_evtDelegate == null) { _evtDelegate = OnRenderEvent; _evtPtr = Marshal.GetFunctionPointerForDelegate(_evtDelegate); }
            Status = "initializing";
            if (IsFsr) { _fsrInitRequested = true; GL.IssuePluginEvent(_evtPtr, EvtInitFsr); return; }
            _initRequested = true;
            if (InitOnMainThread) InitRT();
            else GL.IssuePluginEvent(_evtPtr, EvtInit);
        }

        static void InitFsrRT()
        {
            var dll = Path.Combine(PluginDir, "amd_fidelityfx_dx12.dll");
            if (!File.Exists(dll)) { Status = "amd_fidelityfx_dx12.dll missing from the plugin folder"; VRLog.Warn("FSR: " + Status); return; }
            _fsrAvailable = Native.FsrInit(_device, dll);
            Status = _fsrAvailable ? "ready" : "FSR: " + Native.FsrLastError;
            VRLog.Info("FSR 3.1: " + (_fsrAvailable ? "ready (D3D12 interop)" : Status));
        }

        static string PluginDir => Path.GetDirectoryName(typeof(VRDlss).Assembly.Location);

        static void OnRenderEvent(int id)
        {
            try
            {
                if (id == EvtInit) InitRT();
                else if (id == EvtInitFsr) InitFsrRT();
                else if (id == EvtRelease) { ReleaseFeatures(); ReleaseFsrRT(); Native.MotionFlush(); }
                else if (id == EvtReleaseDlss) ReleaseFeatures();
                else if (id == EvtReleaseFsr) ReleaseFsrRT();
                else if (id == EvtFlushViews) Native.MotionFlush();
                else if (id >= EvtEvalBase && id < EvtEvalBase + _eval.Length * 2) EvaluateRT((id - EvtEvalBase) / _eval.Length, (id - EvtEvalBase) % _eval.Length);
            }
            catch (Exception e) { _failed = true; Status = "error: " + e.Message; VRLog.Error("DLSS render thread: " + e); }
        }

        static void InitRT()
        {
            if (!File.Exists(Path.Combine(PluginDir, "nvngx_dlss.dll"))) { Status = "nvngx_dlss.dll missing from the plugin folder"; VRLog.Warn("DLSS: " + Status); return; }
            Ngx.TraceFile = Path.Combine(PluginDir, "ngx", "trace.txt");
            Directory.CreateDirectory(Path.Combine(PluginDir, "ngx"));
            if (!Ngx.Init(_device, PluginDir, Path.Combine(PluginDir, "ngx"))) { Status = Ngx.Status; VRLog.Warn("DLSS: " + Status); return; }
            string layout = Ngx.ProbeLayout();
            if (!Ngx.LayoutOk) { Status = "NGX parameter layout not recognized: " + layout; VRLog.Warn("DLSS: " + Status); return; }
            var caps = Ngx.Capabilities();
            int avail = 0, needsDriver = 0, initResult = 0;
            if (caps != IntPtr.Zero)
            {
                Ngx.GetI(caps, "SuperSampling.Available", out avail);
                Ngx.GetI(caps, "SuperSampling.NeedsUpdatedDriver", out needsDriver);
                Ngx.GetI(caps, "SuperSampling.FeatureInitResult", out initResult);
            }
            _dlssAvailable = avail != 0;
            Status = _dlssAvailable ? "ready" : $"DLSS not available (needsDriver={needsDriver}, init=0x{initResult:X8})";
            VRLog.Info($"DLSS: {Status}; NGX {Ngx.Status}, parameter layout: {layout}");
        }

        /// <summary>Render thread: frees the DLSS features (their history buffers are large) and parameter maps.</summary>
        static void ReleaseFeatures()
        {
            if (!Ngx.Initialized) return;
            for (int e = 0; e < 2; e++)
            {
                Ngx.Release(_feature[e]); _feature[e] = IntPtr.Zero;
                Ngx.Destroy(_evalParams[e]); _evalParams[e] = IntPtr.Zero;
            }
        }

        /// <summary>Render thread (it races with FSR evaluation anywhere else): frees the FSR contexts and shared textures.</summary>
        static void ReleaseFsrRT() { if (_fsrAvailable) Native.FsrShutdown(); }

        /// <summary>Input (render) size for an eye image of <paramref name="w"/> x <paramref name="h"/>.</summary>
        public static Vector2Int InputSize(int w, int h)
        {
            float r = Ratio[(int)Current];
            return new Vector2Int(Mathf.Max(64, Mathf.RoundToInt(w * r)) & ~1, Mathf.Max(64, Mathf.RoundToInt(h * r)) & ~1);
        }

        // GetNativeTexturePtr synchronises with the render thread (a stall every call): look each texture up once
        static readonly System.Collections.Generic.Dictionary<RenderTexture, IntPtr> _ptr = new System.Collections.Generic.Dictionary<RenderTexture, IntPtr>();
        static IntPtr Ptr(RenderTexture rt)
        {
            if (rt == null) return IntPtr.Zero;
            if (!_ptr.TryGetValue(rt, out var p) || p == IntPtr.Zero) { p = rt.GetNativeTexturePtr(); _ptr[rt] = p; }
            return p;
        }

        static RenderTexture Ensure(ref RenderTexture rt, int w, int h, int depth, RenderTextureFormat fmt, string name, bool uav = false)
        {
            if (rt != null && rt.width == w && rt.height == h && rt.format == fmt) return rt;
            if (rt != null) { _ptr.Remove(rt); rt.Release(); UnityEngine.Object.Destroy(rt); }
            rt = new RenderTexture(w, h, depth, fmt, RenderTextureReadWrite.Linear) { name = name, useMipMap = false, antiAliasing = 1, enableRandomWrite = uav };
            rt.Create();
            return rt;
        }

        static readonly string[] DlssInNames = { "OnirismVR_DlssIn0", "OnirismVR_DlssIn1" };
        static readonly string[] DlssDepthNames = { "OnirismVR_DlssDepth0", "OnirismVR_DlssDepth1" };
        static readonly string[] DlssMvNames = { "OnirismVR_DlssMv0", "OnirismVR_DlssMv1" };
        static readonly string[] UnityMvNames = { "OnirismVR_UnityMv0", "OnirismVR_UnityMv1" };
        static readonly string[] ReactiveNames = { "OnirismVR_Reactive0", "OnirismVR_Reactive1" };

        /// <summary>Main thread: the texture this eye's camera renders into (DLSS input size, with depth).</summary>
        public static RenderTexture ColorTarget(int eye, RenderTexture output)
        {
            var s = InputSize(output.width, output.height);
            var c = Ensure(ref _color[eye], s.x, s.y, 24, output.format, DlssInNames[eye]);
            Ensure(ref _depth[eye], s.x, s.y, 0, RenderTextureFormat.RFloat, DlssDepthNames[eye]);
            Ensure(ref _mv[eye], s.x, s.y, 0, RenderTextureFormat.RGHalf, DlssMvNames[eye], true);
            Ensure(ref _umv[eye], s.x, s.y, 0, RenderTextureFormat.RGHalf, UnityMvNames[eye]);
            if (ReactiveVegetation)
                Ensure(ref _mask[eye], s.x, s.y, 0, RenderTextureFormat.R8, ReactiveNames[eye]);
            return c;
        }

        // Halton(2,3) sub-pixel jitter; the sequence is long enough for the upscale ratio (8 * ratio^-2 phases)
        static float Halton(int i, int b) { float f = 1f, r = 0f; while (i > 0) { f /= b; r += f * (i % b); i /= b; } return r; }
        static Vector2 _jitter;

        /// <summary>Main thread, after SetFrustum: jitters the projection (motion vectors stay unjittered) and hooks the copy of depth / motion vectors.</summary>
        public static void BeforeRender(Camera cam, int eye)
        {
            var c = _color[eye];
            // another camera (scene change, cutscene camera): the history belongs to a different view
            if (eye == 0 && cam != _historyCam) { _historyCam = cam; _resetNext = true; }
            int phases = Mathf.Clamp(Mathf.CeilToInt(8f / (Ratio[(int)Current] * Ratio[(int)Current])), 8, 72);
            int idx = (_frame % phases) + 1;
            _jitter = new Vector2(Halton(idx, 2) - 0.5f, Halton(idx, 3) - 0.5f);
            var p = cam.projectionMatrix;
            cam.nonJitteredProjectionMatrix = p;
            p.m02 += 2f * _jitter.x / c.width;
            p.m12 += 2f * _jitter.y / c.height;
            cam.projectionMatrix = p;
            cam.useJitteredProjectionMatrixForTransparentRendering = true;
            if (cam != _mvCam) { ReleaseCamera(); _mvCam = cam; _mvAdded = (cam.depthTextureMode & DepthTextureMode.MotionVectors) == 0; }
            cam.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            BuildReactiveMask(cam, eye);
            // reprojection matrices for this eye's camera motion (unjittered GPU projection, render-texture convention)
            var vp = GL.GetGPUProjectionMatrix(cam.nonJitteredProjectionMatrix, true) * cam.worldToCameraMatrix;
            _curToPrev[eye] = (_havePrev[eye] && !_resetNext ? _prevVP[eye] : vp) * vp.inverse;
            // Unity's own "previous" matrix for this render (see UnityPrevMode), to take its camera term out of its vectors
            Matrix4x4 up;
            switch (UnityPrevMode)
            {
                case 0: up = _frameEndGpuRT; break;
                case 1: up = _frameEndGpu; break;
                case 2: up = _lastRenderVP; break;
                case 4: case 5:
                {
                    // Unity's own record (GL convention): bring it to the GPU convention our vp uses
                    var gl = cam.nonJitteredProjectionMatrix;
                    var fix = GL.GetGPUProjectionMatrix(gl, UnityPrevMode == 4) * gl.inverse;
                    up = fix * cam.previousViewProjectionMatrix;
                    break;
                }
                default: up = _havePrev[eye] ? _prevVP[eye] : vp; break;
            }
            _curToPrevUnity[eye] = (_haveFrameEnd ? up : vp) * vp.inverse;
            _lastRenderVP = vp; _lastUnityPrev = cam.previousViewProjectionMatrix;
            _prevVP[eye] = vp; _havePrev[eye] = true; _proj[eye] = cam.nonJitteredProjectionMatrix;
            _grabEye = eye; _grabCam = cam;
            if (!_hooked) { Camera.onPostRender += OnPostRender; _hooked = true; }
        }

        static readonly Matrix4x4[] _prevVP = new Matrix4x4[2], _curToPrev = new Matrix4x4[2];
        static Camera _historyCam;

        // the game camera renders a motion-vector pass only for the upscaler: taken off again while none runs (projected
        // screen, upscaler off, VR stopped)
        static Camera _mvCam; static bool _mvAdded;
        public static void ReleaseCamera()
        {
            if (_mvCam != null && _mvAdded) _mvCam.depthTextureMode &= ~DepthTextureMode.MotionVectors;
            _mvCam = null;
        }

        // ---- reactive mask: swaying vegetation (wind in the vertex shader, no motion vectors) would be reconstructed from
        // a history that doesn't match it, differently in each eye (wrong depth, smearing). Nearby vegetation is drawn into
        // a mask, depth-tested against the scene, and the upscaler takes the current frame there.
        static readonly CommandBuffer[] _maskCb = new CommandBuffer[2];
        static readonly bool[] _maskUsed = new bool[2];
        static readonly System.Collections.Generic.List<Renderer> _veg = new System.Collections.Generic.List<Renderer>();
        static float _nextVegScan; static Material _maskMat;
        public static bool ReactiveVegetation = false, MaskNoDepth; public static int MaskDepthMode = 0; public static float MaskDepthBias = -2000f, MaskSlopeBias = -2f;
        // right after the G-buffer the scene depth is the bound depth target (vegetation is deferred)
        public static CameraEvent MaskEvent = CameraEvent.AfterGBuffer;

        static bool IsSwaying(Material m)
        {
            if (m == null || m.shader == null) return false;
            var n = m.shader.name;
            return n.Contains("Vegetation") || n.Contains("Grass") || n.Contains("Foliage") || n.Contains("Tree") || m.IsKeywordEnabled("_WIND_ON");
        }

        static void BuildReactiveMask(Camera cam, int eye)
        {
            _maskUsed[eye] = false;
            if (!ReactiveVegetation || _mask[eye] == null) return;
            if (Time.unscaledTime >= _nextVegScan)
            {
                _nextVegScan = Time.unscaledTime + 5f;
                _veg.Clear();
                foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                    if ((r is MeshRenderer) && r.enabled && IsSwaying(r.sharedMaterial)) _veg.Add(r);
            }
            if (_veg.Count == 0) return;
            if (_maskMat == null)
            {
                _maskMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                _maskMat.SetInt("_SrcBlend", (int)BlendMode.One); _maskMat.SetInt("_DstBlend", (int)BlendMode.Zero);
                _maskMat.SetInt("_Cull", (int)CullMode.Off); _maskMat.SetInt("_ZWrite", 0); _maskMat.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                _maskMat.color = Color.white;
            }
            var cb = _maskCb[eye] ?? (_maskCb[eye] = new CommandBuffer { name = "OnirismVR reactive mask " + eye });
            cb.Clear();
            if (MaskNoDepth) cb.SetRenderTarget(_mask[eye]);
            else if (MaskDepthMode == 1) cb.SetRenderTarget(new RenderTargetIdentifier(_mask[eye]), new RenderTargetIdentifier(_color[eye]));
            else if (MaskDepthMode == 2) cb.SetRenderTarget(new RenderTargetIdentifier(_mask[eye]), new RenderTargetIdentifier(BuiltinRenderTextureType.CurrentActive));
            else if (MaskDepthMode == 3) cb.SetRenderTarget(new RenderTargetIdentifier(_mask[eye]), new RenderTargetIdentifier(BuiltinRenderTextureType.ResolvedDepth));
            else if (MaskDepthMode == 4) cb.SetRenderTarget(new RenderTargetIdentifier(_mask[eye]), new RenderTargetIdentifier(BuiltinRenderTextureType.Depth));
            else cb.SetRenderTarget(_mask[eye], BuiltinRenderTextureType.CameraTarget);
            _maskMat.SetInt("_ZTest", (int)(MaskNoDepth ? CompareFunction.Always : CompareFunction.LessEqual));
            cb.ClearRenderTarget(false, true, Color.clear);
            cb.SetGlobalDepthBias(MaskDepthBias, MaskSlopeBias);   // the mask geometry has no wind sway: meet the swaying surface
            var camPos = cam.transform.position; float range = 25f * Mathf.Max(VRManager.Instance != null ? VRManager.Instance.Rig.Scale : 1f, 0.3f);
            int n = 0;
            foreach (var r in _veg)
            {
                if (r == null || !r.enabled || !r.isVisible) continue;
                if ((r.bounds.ClosestPoint(camPos) - camPos).sqrMagnitude > range * range) continue;
                int subs = Mathf.Max(1, r.sharedMaterials.Length);
                for (int i = 0; i < subs; i++) cb.DrawRenderer(r, _maskMat, i, 0);
                if (++n >= 600) break;
            }
            cb.SetGlobalDepthBias(0f, 0f);
            if (n == 0) return;
            cam.AddCommandBuffer(MaskEvent, cb);
            _maskUsed[eye] = true;
        }
        static readonly bool[] _havePrev = new bool[2];
        static readonly Matrix4x4[] _proj = new Matrix4x4[2];
        static readonly Matrix4x4[] _unityPrevVP = new Matrix4x4[2], _unityCurVP = new Matrix4x4[2], _curToPrevUnity = new Matrix4x4[2];
        static Matrix4x4 _frameEndGpuRT, _frameEndGpu, _lastRenderVP, _lastUnityPrev; static bool _haveFrameEnd;
        /// <summary>
        /// Object motion: Unity's motion vectors do contain the moving objects (skinned characters, your hands and gun,
        /// projectiles), but their camera part uses Camera.previousViewProjectionMatrix, which for a camera rendered with
        /// custom per-eye projections is its flat-screen projection. That camera term is recomputed from depth with the same
        /// matrix (mode 5, verified: a still scene leaves exactly zero) and subtracted, and the remaining object motion is
        /// added to the exact per-eye camera motion. Other modes are kept for diagnosis (0/1: frame-end projection, 2: the
        /// other eye's render, 3: exact, 4: previousViewProjectionMatrix with the render-texture flip).
        /// </summary>
        public static int UnityPrevMode = 5;
        public static float UnityYSign = -1f, ObjectDeadzone = 0.35f;
        public static bool ObjectMotion = true; public static int DebugMotion;

        /// <summary>After the eyes, once the game camera is back to its own settings: what Unity will treat as "previous".</summary>
        public static void EndOfFrame(Camera cam)
        {
            if (cam == null) return;
            var w2c = cam.worldToCameraMatrix; var p = cam.projectionMatrix;
            _frameEndGpuRT = GL.GetGPUProjectionMatrix(p, true) * w2c;
            _frameEndGpu = GL.GetGPUProjectionMatrix(p, false) * w2c;
            _haveFrameEnd = true;
        }
        public static string ReprojTest(int eye)
        {
            var m = _curToPrevUnity[eye]; var sb = new System.Text.StringBuilder("curToPrevUnity:\n" + m);
            foreach (var n in new[] { new Vector4(0, 0, 0.01f, 1), new Vector4(0.5f, 0, 0.01f, 1), new Vector4(0, 0.5f, 0.01f, 1), new Vector4(0.5f, 0.5f, 0.0005f, 1) })
            { var q = m * n; sb.Append($"\n  ndc {n} -> {q} -> ({q.x / q.w:F3},{q.y / q.w:F3})"); }
            return sb.ToString();
        }
        public static string MatrixInfo(int eye) => $"unity previousViewProjectionMatrix:\n{_lastUnityPrev}" + $"ours cur:\n{_prevVP[eye]}unity _NonJitteredVP:\n{_unityCurVP[eye]}unity _PreviousVP:\n{_unityPrevVP[eye]}";
        static int _grabEye = -1; static Camera _grabCam; static bool _hooked;
        public static float JitterSignX = -1f, JitterSignY = -1f;

        /// <summary>Inside the eye's render (before the camera's temporaries are released): keep its depth.</summary>
        static readonly int DepthTexId = Shader.PropertyToID("_CameraDepthTexture"), MotionTexId = Shader.PropertyToID("_CameraMotionVectorsTexture"),
            PrevVPId = Shader.PropertyToID("_PreviousVP"), CurVPId = Shader.PropertyToID("_NonJitteredVP");
        static void OnPostRender(Camera cam)
        {
            if (cam != _grabCam || _grabEye < 0) return;
            var dt = Shader.GetGlobalTexture(DepthTexId);
            if (dt != null) Graphics.Blit(dt, _depth[_grabEye]);
            var mvt = Shader.GetGlobalTexture(MotionTexId);
            if (mvt != null) Graphics.Blit(mvt, _umv[_grabEye]);
            _unityPrevVP[_grabEye] = Shader.GetGlobalMatrix(PrevVPId);
            _unityCurVP[_grabEye] = Shader.GetGlobalMatrix(CurVPId);
            _grabEye = -1;
        }

        /// <summary>Main thread, after the eye's camera render: DLSS reconstructs into <paramref name="output"/> on the render thread.</summary>
        public static void AfterRender(Camera cam, int eye, RenderTexture output)
        {
            _grabEye = -1;
            if (_maskCb[eye] != null) cam.RemoveCommandBuffer(MaskEvent, _maskCb[eye]);
            cam.ResetProjectionMatrix();
            var c = _color[eye];
            int slot = _evalSlot = (_evalSlot + 1) % _eval.Length;
            _eval[slot] = new Eval
            {
                Color = Ptr(c), Out = Ptr(output), Depth = Ptr(_depth[eye]), Mv = Ptr(_mv[eye]),
                // pixel offsets, in the bottom-up texture space all inputs share
                Jx = JitterSignX * _jitter.x, Jy = JitterSignY * _jitter.y, CurToPrev = _curToPrev[eye], CurToPrevUnity = _curToPrevUnity[eye],
                UnityMv = ObjectMotion ? Ptr(_umv[eye]) : IntPtr.Zero,
                Mask = _maskUsed[eye] ? Ptr(_mask[eye]) : IntPtr.Zero,
                W = c.width, H = c.height, OW = output.width, OH = output.height, Mode = (int)Current, Preset = Plugin.Cfg.DlssPreset.Value, Reset = _resetNext,
                Fsr = IsFsr,
                FsrP = new Native.FsrParams
                {
                    sharpen = Plugin.Cfg.FsrSharpness.Value > 0.001f ? 1 : 0, sharpness = Plugin.Cfg.FsrSharpness.Value,
                    frameTimeMs = Mathf.Clamp(Time.unscaledDeltaTime * 1000f, 1f, 100f), cameraNear = cam.nearClipPlane, cameraFar = cam.farClipPlane,
                    fovY = 2f * Mathf.Atan(1f / Mathf.Max(_proj[eye].m11, 1e-4f)), reset = _resetNext ? 1 : 0,
                },
            };
            GL.IssuePluginEvent(_evtPtr, EvtEvalBase + eye * _eval.Length + slot);
            if (eye == 1) { _frame++; _resetNext = false; }
        }

        /// <summary>Dev aid: mean |motion| (input pixels) over the centre of an eye's motion vectors, and the centre depth.</summary>
        public static string MvStats(int eye)
        {
            var mv = _mv[eye]; var d = _depth[eye];
            if (mv == null) return "no motion vectors yet";
            var req = AsyncGPUReadback.Request(mv, 0, TextureFormat.RGHalf); req.WaitForCompletion();
            if (req.hasError) return "readback failed";
            var data = req.GetData<ushort>();
            int w = mv.width, h = mv.height; double sx = 0, sy = 0, ax = 0, ay = 0; int n = 0;
            double ox = 0, oy = 0; int on = 0;
            for (int i = 0; i < w * h; i++) { float a = Mathf.HalfToFloat(data[i * 2]), b = Mathf.HalfToFloat(data[i * 2 + 1]); if (a * a + b * b > 1f) { ox += a; oy += b; on++; } }
            for (int y = h / 4; y < h * 3 / 4; y += 2)
                for (int x = w / 4; x < w * 3 / 4; x += 2)
                {
                    int i = (y * w + x) * 2;
                    float mx = Mathf.HalfToFloat(data[i]), my = Mathf.HalfToFloat(data[i + 1]);
                    sx += mx; sy += my; ax += Mathf.Abs(mx); ay += Mathf.Abs(my); n++;
                }
            string depth = "";
            if (d != null) { var rd = AsyncGPUReadback.Request(d, 0, TextureFormat.RFloat); rd.WaitForCompletion(); if (!rd.hasError) depth = $" depthCentre={rd.GetData<float>()[(d.height / 2) * d.width + d.width / 2]:F5}"; }
            return $"eye {eye}: moving px {on} mean ({(on > 0 ? ox / on : 0):F1},{(on > 0 ? oy / on : 0):F1}); mean mv px=({sx / n:F2},{sy / n:F2}) mean|mv|=({ax / n:F2},{ay / n:F2}){depth} jitter={_jitter} status={Status}";
        }

        /// <summary>Dev aid: saves the eye's copied motion vectors (x/y as red/green, 0.5 = none, +-0.05 UV full range) and depth (x30) as PNGs.</summary>
        public static bool UnityDump;
        public static string DumpMask(int eye, string dir)
        {
            var m = _mask[eye]; if (m == null) return "no mask";
            var r = AsyncGPUReadback.Request(m, 0, TextureFormat.R8); r.WaitForCompletion();
            if (r.hasError) return "readback failed";
            var d = r.GetData<byte>(); var tex = new Texture2D(m.width, m.height, TextureFormat.R8, false);
            tex.LoadRawTextureData(d); tex.Apply();
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"mask{eye}.png"), tex.EncodeToPNG()); UnityEngine.Object.Destroy(tex);
            int on = 0; foreach (var b in d) if (b > 127) on++;
            return $"mask {eye}: {on * 100f / d.Length:F1}% of pixels, used={_maskUsed[eye]} vegetation={_veg.Count}";
        }

        public static string DumpInputs(int eye, string dir)
        {
            var mv = UnityDump ? _umv[eye] : _mv[eye]; var d = _depth[eye];
            if (mv == null || d == null) return "nothing";
            int w = mv.width, h = mv.height;
            var rm = AsyncGPUReadback.Request(mv, 0, TextureFormat.RGHalf); rm.WaitForCompletion();
            var rd = AsyncGPUReadback.Request(d, 0, TextureFormat.RFloat); rd.WaitForCompletion();
            if (rm.hasError || rd.hasError) return "readback failed";
            var m = rm.GetData<ushort>(); var dd = rd.GetData<float>();
            int near = 0, far = 0; for (int i = 0; i < dd.Length; i++) { if (dd[i] >= 0.999f) near++; else if (dd[i] <= 0f) far++; }
            var a = new Texture2D(w, h, TextureFormat.RGB24, false); var b = new Texture2D(w, h, TextureFormat.RGB24, false);
            var pa = new Color32[w * h]; var pb = new Color32[w * h];
            for (int i = 0; i < w * h; i++)
            {
                float x = Mathf.HalfToFloat(m[i * 2]), y = Mathf.HalfToFloat(m[i * 2 + 1]);
                float sc = UnityDump ? 2560f : 10f;
                pa[i] = new Color32((byte)Mathf.Clamp(128 + x * sc, 0, 255), (byte)Mathf.Clamp(128 + y * sc, 0, 255), 0, 255);
                byte v = (byte)Mathf.Clamp(dd[i] * 30f * 255f, 0, 255); pb[i] = new Color32(v, v, v, 255);
            }
            a.SetPixels32(pa); a.Apply(); b.SetPixels32(pb); b.Apply();
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"mv{eye}.png"), a.EncodeToPNG());
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"depth{eye}.png"), b.EncodeToPNG());
            UnityEngine.Object.Destroy(a); UnityEngine.Object.Destroy(b);
            return $"saved; depth at the near plane {100f * near / dd.Length:F2}%, at the far plane (sky) {100f * far / dd.Length:F2}%";
        }

        /// <summary>Dev aid: mean absolute horizontal+vertical gradient of an eye image (higher = sharper; jitter mistakes blur).</summary>
        public static string Sharpness(RenderTexture rt)
        {
            var r = AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32); r.WaitForCompletion();
            if (r.hasError) return "readback failed";
            var d = r.GetData<byte>(); int w = rt.width, h = rt.height; double g = 0; int n = 0;
            for (int y = h / 4; y < h * 3 / 4; y++)
                for (int x = w / 4; x < w * 3 / 4; x++)
                {
                    int i = (y * w + x) * 4;
                    g += Mathf.Abs(d[i + 1] - d[i + 5]) + Mathf.Abs(d[i + 1] - d[i + 1 + w * 4]); n++;
                }
            return $"sharpness {g / n:F2}";
        }

        /// <summary>History is invalid (camera cut, teleport, settings change): start over next frame.</summary>
        public static void ResetHistory() => _resetNext = true;

        static void EvaluateRT(int eye, int slot)
        {
            var e = _eval[slot];
            if (e.Fsr) { EvaluateFsrRT(eye, e); return; }
            if (!_dlssAvailable) return;
            if (_feature[eye] == IntPtr.Zero || _featW[eye] != e.W || _featH[eye] != e.H || _featOW[eye] != e.OW || _featOH[eye] != e.OH || _featMode[eye] != e.Mode || _featPreset[eye] != e.Preset)
            {
                Ngx.Release(_feature[eye]); _feature[eye] = IntPtr.Zero;
                var cp = Ngx.Allocate();
                Ngx.SetUI(cp, "CreationNodeMask", 1); Ngx.SetUI(cp, "VisibilityNodeMask", 1);
                Ngx.SetUI(cp, "Width", (uint)e.W); Ngx.SetUI(cp, "Height", (uint)e.H);
                Ngx.SetUI(cp, "OutWidth", (uint)e.OW); Ngx.SetUI(cp, "OutHeight", (uint)e.OH);
                Ngx.SetI(cp, "PerfQualityValue", PerfQuality[e.Mode]);
                // MVLowRes (motion vectors at input size) | DepthInverted (D3D reversed Z) | AutoExposure
                Ngx.SetI(cp, "DLSS.Feature.Create.Flags", (1 << 1) | (1 << 3) | (1 << 6));
                Ngx.SetI(cp, "DLSS.Enable.Output.Subrects", 0);
                if (e.Preset > 0) foreach (var h in PresetHint) if (h.Length > 0) Ngx.SetUI(cp, h, (uint)e.Preset);
                var r = Ngx.CreateFeature(1, cp, out _feature[eye]);
                Ngx.Destroy(cp);
                if (!Ngx.Ok(r)) { _failed = true; Status = $"DLSS feature creation failed {Ngx.R(r)} ({e.W}x{e.H} -> {e.OW}x{e.OH})"; VRLog.Warn(Status); return; }
                _featW[eye] = e.W; _featH[eye] = e.H; _featOW[eye] = e.OW; _featOH[eye] = e.OH; _featMode[eye] = e.Mode; _featPreset[eye] = e.Preset;
                e.Reset = true;
                if (eye == 1) VRLog.Info($"DLSS {(Mode)e.Mode}: {e.W}x{e.H} -> {e.OW}x{e.OH} per eye{(e.Preset > 0 ? ", preset " + e.Preset : "")}");
            }
            if (!Native.MotionReady && !Native.MotionInit(_device)) { _failed = true; Status = "motion vector shader: " + Native.LastError; VRLog.Warn(Status); return; }
            if (!Motion(e)) { _failed = true; Status = "motion vectors: " + Native.LastError; VRLog.Warn(Status); return; }
            // one parameter map per eye for the session (as NVIDIA's helpers use it): every value is rewritten each frame
            var p = _evalParams[eye];
            if (p == IntPtr.Zero && (p = _evalParams[eye] = Ngx.Allocate()) == IntPtr.Zero) { _failed = true; Status = "NGX AllocateParameters failed"; VRLog.Warn(Status); return; }
            Ngx.SetRes(p, "Color", e.Color); Ngx.SetRes(p, "Output", e.Out);
            Ngx.SetRes(p, "Depth", e.Depth); Ngx.SetRes(p, "MotionVectors", e.Mv);
            Ngx.SetRes(p, "DLSS.Input.Bias.Current.Color.Mask", e.Mask);   // null = no mask (the map is reused)
            Ngx.SetF(p, "Jitter.Offset.X", e.Jx); Ngx.SetF(p, "Jitter.Offset.Y", e.Jy);
            // our motion vectors are already the pixel offset to the previous position
            Ngx.SetF(p, "MV.Scale.X", 1f); Ngx.SetF(p, "MV.Scale.Y", 1f);
            Ngx.SetI(p, "Reset", e.Reset ? 1 : 0);
            Ngx.SetUI(p, "DLSS.Render.Subrect.Dimensions.Width", (uint)e.W); Ngx.SetUI(p, "DLSS.Render.Subrect.Dimensions.Height", (uint)e.H);
            Ngx.SetF(p, "Sharpness", 0f);
            Ngx.SetF(p, "DLSS.Pre.Exposure", 1f);
            var res = Ngx.Evaluate(_feature[eye], p);
            if (!Ngx.Ok(res)) { _failed = true; Status = "DLSS evaluate failed " + Ngx.R(res); VRLog.Warn(Status); }
            else if (Status == "ready") Status = "running";
        }

        static bool Motion(Eval e) =>
            Native.Motion(e.Depth, e.UnityMv, e.Mv, e.CurToPrev, e.CurToPrevUnity, new Vector4(e.UnityMv != IntPtr.Zero ? 1f : 0f, UnityYSign, ObjectDeadzone, DebugMotion), e.W, e.H);

        static void EvaluateFsrRT(int eye, Eval e)
        {
            if (!_fsrAvailable) return;
            if (!Native.MotionReady && !Native.MotionInit(_device)) { _failed = true; Status = "motion vector shader: " + Native.LastError; VRLog.Warn(Status); return; }
            if (!Motion(e)) { _failed = true; Status = "motion vectors: " + Native.LastError; VRLog.Warn(Status); return; }
            var p = e.FsrP; p.jitterX = e.Jx; p.jitterY = e.Jy;
            if (!Native.FsrEvaluate(eye, e.Color, e.Depth, e.Mv, e.Mask, e.Out, p)) { _failed = true; Status = "FSR: " + Native.FsrLastError; VRLog.Warn(Status); return; }
            if (Status == "ready") { Status = "running"; VRLog.Info($"FSR 3.1 {(Mode)e.Mode}: {e.W}x{e.H} -> {e.OW}x{e.OH} per eye"); }
        }

        /// <summary>Settings changed (mode/preset): features are recreated on the next evaluation; failures are retried.
        /// The upscaler no longer selected gives its GPU memory back (DLSS features / FSR contexts, the inputs when off).</summary>
        public static void SettingsChanged()
        {
            _failed = false; _resetNext = true;
            if (Available && (Status.StartsWith("DLSS feature") || Status.StartsWith("DLSS evaluate") || Status.StartsWith("FSR:") || Status == "running")) Status = "ready";
            bool off = Current == Mode.Off;
            if (off) { ReleaseTextures(); ReleaseCamera(); }
            if (_evtPtr == IntPtr.Zero) return;
            // queued after this frame's evaluations, so nothing in flight still uses them
            GL.IssuePluginEvent(_evtPtr, EvtFlushViews);   // the input textures may be replaced (other render size)
            if ((off || IsFsr) && Ngx.Initialized) GL.IssuePluginEvent(_evtPtr, EvtReleaseDlss);
            if ((off || !IsFsr) && _fsrAvailable) GL.IssuePluginEvent(_evtPtr, EvtReleaseFsr);
        }

        static void ReleaseTextures()
        {
            for (int e = 0; e < 2; e++)
            {
                foreach (var rt in new[] { _color[e], _depth[e], _mv[e], _umv[e], _mask[e] }) if (rt != null) { _ptr.Remove(rt); rt.Release(); UnityEngine.Object.Destroy(rt); }
                _color[e] = _depth[e] = _mv[e] = _umv[e] = _mask[e] = null;
                _maskCb[e]?.Release(); _maskCb[e] = null;
            }
        }

        public static void Shutdown()
        {
            VRDensityMask.Remove();
            ReleaseTextures(); ReleaseCamera();
            if (_evtPtr != IntPtr.Zero) GL.IssuePluginEvent(_evtPtr, EvtRelease);
        }
    }
}
