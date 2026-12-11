using System;
using System.Collections.Generic;
using OnirismVR.Game;
using OnirismVR.XR;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace OnirismVR.VR
{
    /// <summary>
    /// Owns the VR lifecycle and hooks Unity's PlayerLoop so every VR step runs at exactly the right point:
    ///   PreUpdate (first)                -> xrWaitFrame, input sync, tracking
    ///   after ScriptRunBehaviourLateUpdate -> rig/body/weapons/camera (animation + game cameras are final)
    ///   before UpdateAllSkinnedMeshes    -> collapse the head bone (so it is skinned hidden)
    ///   before FinishFrameRendering      -> render both eyes with the game camera
    ///   after FinishFrameRendering       -> restore, submit to the compositor (render thread), mirror
    /// </summary>
    public class VRManager : MonoBehaviour
    {
        public static VRManager Instance { get; private set; }
        public bool Running { get; private set; }
        public VRRig Rig { get; private set; }
        public XrRuntime Xr { get; private set; }
        public StereoRenderer Stereo { get; private set; }
        public VRUI UI { get; private set; }
        public bool MenuMode => _menuMode;
        static Camera[] _camBuf = new Camera[16];   // Camera.allCameras allocated an array every call
        /// <summary>VR running and in a menu: a plain static for the input patches that run on every game input query.</summary>
        public static bool MenuInput;
        public bool ScreenMode => _theater;
        /// <summary>Unused layer for VR-only visuals (laser): rendered by the void camera and added to the game camera for the eyes.</summary>
        public static int VRLayer = 31;
        bool _theater;
        Camera _voidCam;

        enum State { Idle, Initializing, Running, Failed }
        State _state;
        Texture2D _probe;
        Camera _target;
        int _savedMask;
        float[] _savedCull, _cullGame, _cullVR; Camera _cullCam; float _nextCullRead;
        bool _menuMode;
        float _retryAt; int _retries; bool _quitting;

        struct VRFrameStart { } struct VRAfterLateUpdate { } struct VRBeforeSkinning { } struct VRRenderEyes { } struct VRAfterRender { } struct VRPhaseMark { }

        void Awake()
        {
            Instance = this;
            Rig = new VRRig();
            Stereo = new StereoRenderer();
            UI = new VRUI();
            for (int l = 31; l >= 8; l--) if (string.IsNullOrEmpty(LayerMask.LayerToName(l))) { VRLayer = l; break; }
            Stereo.BeforeEyeRender += (cam, eye) =>
            {
                if (eye == 0)
                {
                    VRBody.SetHairVisible(false); VRGunExtras.SetGunVisibleToEyes(false); _savedMask = cam.cullingMask;
                    if (cam != _voidCam) cam.cullingMask |= 1 << VRLayer;
                    // the game's cameras use per-layer cull distances: VR visuals (crosshair far away) must use the far plane
                    // (the getter allocates: read when the camera changes and every 5 s, not every frame)
                    if (cam != _cullCam || Time.unscaledTime >= _nextCullRead)
                    {
                        _cullCam = cam; _nextCullRead = Time.unscaledTime + 5f;
                        var c = cam.layerCullDistances;
                        if (c != null && c.Length > VRLayer && c[VRLayer] > 0f) { _cullGame = c; _cullVR = (float[])c.Clone(); _cullVR[VRLayer] = 0f; }
                        else _cullGame = _cullVR = null;
                    }
                    _savedCull = _cullGame;
                    if (_cullVR != null) cam.layerCullDistances = _cullVR;
                }
            };
            Stereo.AfterEyesRendered += cam =>
            {
                VRBody.SetHairVisible(true); VRGunExtras.SetGunVisibleToEyes(true);
                if (cam != _voidCam) cam.cullingMask = _savedMask;
                if (_savedCull != null) { cam.layerCullDistances = _savedCull; _savedCull = null; }
            };
            InstallPlayerLoop();
            Application.quitting += () => { _quitting = true; try { Xr?.RequestExit(); } catch { } };
        }

        // ================================================================ PlayerLoop

        void InstallPlayerLoop()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            bool ok = true;
            ok &= InsertAtStart(ref loop, typeof(PreUpdate), new PlayerLoopSystem { type = typeof(VRFrameStart), updateDelegate = Safe(FrameStart, "FrameStart") });
            ok &= InsertRelative(ref loop, typeof(PreLateUpdate), typeof(PreLateUpdate.ScriptRunBehaviourLateUpdate), after: true,
                new PlayerLoopSystem { type = typeof(VRAfterLateUpdate), updateDelegate = Safe(AfterLateUpdate, "AfterLateUpdate") });
            ok &= InsertRelative(ref loop, typeof(PostLateUpdate), typeof(PostLateUpdate.UpdateAllSkinnedMeshes), after: false,
                new PlayerLoopSystem { type = typeof(VRBeforeSkinning), updateDelegate = Safe(BeforeSkinning, "BeforeSkinning") });
            ok &= InsertRelative(ref loop, typeof(PostLateUpdate), typeof(PostLateUpdate.FinishFrameRendering), after: false,
                new PlayerLoopSystem { type = typeof(VRRenderEyes), updateDelegate = Safe(RenderEyes, "RenderEyes") });
            ok &= InsertRelative(ref loop, typeof(PostLateUpdate), typeof(PostLateUpdate.FinishFrameRendering), after: true,
                new PlayerLoopSystem { type = typeof(VRAfterRender), updateDelegate = Safe(AfterRender, "AfterRender") });
            // phase timers for the stats line: start and end of each of Unity's top-level phases
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                var ph = loop.subSystemList[i]; int idx = VRStats.PhaseIndex(ph.type);
                if (idx < 0) continue;
                var list = new List<PlayerLoopSystem>(ph.subSystemList ?? new PlayerLoopSystem[0]);
                list.Insert(0, new PlayerLoopSystem { type = typeof(VRPhaseMark), updateDelegate = () => VRStats.PhaseBegin(idx) });
                list.Add(new PlayerLoopSystem { type = typeof(VRPhaseMark), updateDelegate = () => VRStats.PhaseEnd(idx) });
                loop.subSystemList[i].subSystemList = list.ToArray();
            }
            PlayerLoop.SetPlayerLoop(loop);
            Plugin.Log.LogInfo("PlayerLoop hooks installed" + (ok ? "" : " (some insertion points missing!)"));
        }

        // per step: the first 3 failures with their stack, then one line every 10 s with the count (a persistent failure
        // used to go silent after 20)
        static readonly Dictionary<string, int> _errors = new Dictionary<string, int>(), _errorsLogged = new Dictionary<string, int>();
        static float _nextErrorSummary;
        public static void ReportError(string step, Exception e)
        {
            _errors.TryGetValue(step, out int n); _errors[step] = ++n;
            if (n <= 3) { Plugin.Log.LogError($"{step}: {e}"); _errorsLogged[step] = n; return; }
            if (Time.unscaledTime < _nextErrorSummary) return;
            _nextErrorSummary = Time.unscaledTime + 10f;
            foreach (var kv in _errors)
            {
                _errorsLogged.TryGetValue(kv.Key, out int logged);
                if (kv.Value > logged) { Plugin.Log.LogError($"{kv.Key} keeps failing: {kv.Value} times so far (last: {(kv.Key == step ? e.Message : "-")})"); _errorsLogged[kv.Key] = kv.Value; }
            }
        }

        static PlayerLoopSystem.UpdateFunction Safe(Action a, string name)
        {
            int slot = VRStats.HookIndex(name);
            return () =>
            {
                VRStats.HookBegin(slot);
                try { a(); }
                catch (Exception e) { ReportError(name, e); }
                VRStats.HookEnd(slot);
            };
        }

        static bool InsertAtStart(ref PlayerLoopSystem root, Type phase, PlayerLoopSystem sys)
        {
            for (int i = 0; i < root.subSystemList.Length; i++)
            {
                if (root.subSystemList[i].type != phase) continue;
                var list = new List<PlayerLoopSystem>(root.subSystemList[i].subSystemList ?? new PlayerLoopSystem[0]);
                list.Insert(0, sys);
                root.subSystemList[i].subSystemList = list.ToArray();
                return true;
            }
            return false;
        }

        static bool InsertRelative(ref PlayerLoopSystem root, Type phase, Type anchor, bool after, PlayerLoopSystem sys)
        {
            for (int i = 0; i < root.subSystemList.Length; i++)
            {
                if (root.subSystemList[i].type != phase) continue;
                var list = new List<PlayerLoopSystem>(root.subSystemList[i].subSystemList ?? new PlayerLoopSystem[0]);
                int idx = list.FindIndex(s => s.type == anchor);
                if (idx < 0) { list.Add(sys); root.subSystemList[i].subSystemList = list.ToArray(); return false; }
                list.Insert(after ? idx + 1 : idx, sys);
                root.subSystemList[i].subSystemList = list.ToArray();
                return true;
            }
            return false;
        }

        // ================================================================ lifecycle

        void StartInit()
        {
            _state = State.Initializing;
            if (Xr == null) Xr = new XrRuntime();
            Xr.InitState = 0; Xr.InitError = null;
            if (_probe == null) { _probe = new Texture2D(4, 4, TextureFormat.RGBA32, false); _probe.Apply(false, false); }
            if (_retries == 0) Plugin.Log.LogInfo("Starting OpenXR...");
            Xr.BeginInit(_probe);
        }

        void FinishInit()
        {
            // developer testing: render at a headset's eye size ("2798x2644") in the simulator, whose swapchain is smaller
            var devEye = Environment.GetEnvironmentVariable("ONIRISMVR_EYE_RENDER")?.Split('x');
            if (devEye != null && devEye.Length == 2 && int.TryParse(devEye[0], out var dw) && int.TryParse(devEye[1], out var dh))
                Stereo.Create(dw, dh, Xr.UnityColorFormat, Xr.EyeWidth, Xr.EyeHeight);
            else
            {
                bool layerFlip = Xr.FlipInLayer && Plugin.Cfg.CompositorFlip.Value;
                bool flipCopy = false;
                if (!layerFlip && Plugin.Cfg.CompositorFlip.Value)
                {
                    try { flipCopy = Native.FlipInit(Xr.Device); if (!flipCopy) Plugin.Log.LogWarning("flip copy: " + Native.LastError); }
                    catch (Exception e) { Plugin.Log.LogWarning("flip copy: " + e.Message); }
                }
                Stereo.Create(Xr.EyeWidth, Xr.EyeHeight, Xr.UnityColorFormat, flipInLayer: layerFlip, flipCopy: flipCopy);
            }
            UI.Create(Xr.UiWidth, Xr.UiHeight, Xr.UnityColorFormat);
            // render-thread / GPU frame timing (VR stats) and the shared shadow map need the D3D11 device natively
            try { var dev = D3D11.GetDevice(Stereo.EyePtr[0]); if (dev != IntPtr.Zero) { Native.TimingInit(dev); D3D11.Release(dev); } }
            catch (Exception e) { Plugin.Log.LogWarning("frame timing: " + e.Message); }
            Rig.FloorOffset = Xr.StageSpace ? 0f : (Plugin.Cfg.PlayerEyeHeight.Value > 0.5f ? Plugin.Cfg.PlayerEyeHeight.Value : 1.65f);
            _state = State.Running;
            Running = true; Game.Patches.VRActive = true;
            Plugin.Log.LogInfo($"VR running: {Xr.RuntimeName} / {Xr.SystemName}, eye {Xr.EyeWidth}x{Xr.EyeHeight}");
            LogEnvironment();
        }

        void LogEnvironment()
        {
            try
            {
                var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                Plugin.Log.LogInfo($"Render pipeline: {(rp == null ? "Built-in" : rp.GetType().FullName)}, color space {QualitySettings.activeColorSpace}");
            }
            catch (Exception e) { Plugin.Log.LogWarning("env: " + e.Message); }
        }

        // ================================================================ frame steps

        void FrameStart()
        {
            VRLog.Flush();
            VRDevCommands.Tick();
            switch (_state)
            {
                case State.Idle: StartInit(); return;
                case State.Initializing:
                    if (Xr.InitState == 1) FinishInit();
                    else if (Xr.InitState == -1)
                    {
                        _state = State.Failed;
                        if (Xr.InitRetryable)
                        {
                            _retryAt = Time.realtimeSinceStartup + 5f;
                            if (_retries++ == 0) Plugin.Log.LogWarning("No OpenXR runtime/headset yet (" + Xr.InitError + "). Playing flat; retrying every 5 s.");
                        }
                        else Plugin.Log.LogError("OpenXR failed to start: " + Xr.InitError + " — continuing flat-screen.");
                    }
                    return;
                case State.Failed:
                    if (Xr != null && Xr.InitRetryable && Xr.Destroyed && Time.realtimeSinceStartup >= _retryAt) StartInit();
                    return;
            }

            Xr.PollEvents();
            VRStats.BeginWait();
            Xr.WaitFrame();
            VRStats.EndWait(Xr.FrameWaited ? Xr.FrameState.predictedDisplayPeriod : 0);
            Rig.UpdateTracking(Xr);
            Game.VRHaptics.Tick(Xr);
            VRInputBridge.Update(Xr.Input.Hands, Xr.IsFocused);
            Game.LughMouseInput.Tick();   // before any game code reads this frame's input
            VRPerf.ApplyGlobal(Xr.SessionRunning);
            if (Xr.ShouldQuit) { Plugin.Log.LogWarning("Runtime requested exit; stopping VR" + (_quitting ? "." : " (it starts again when the runtime is back).")); Shutdown(); }
        }

        void AfterLateUpdate()
        {
            if (_state != State.Running) return;
            // each feature guarded on its own: one failing every frame must not stop the camera choice, the UI or the
            // settings menu below
            try { VRGameplay.AfterLateUpdate(Rig, Xr); } catch (Exception e) { ReportError("gameplay", e); }
            try { Game.VRHaptics.Tick(Xr); } catch (Exception e) { ReportError("haptics", e); }
            try { VRWeaponSelector.Update(Rig, Xr); } catch (Exception e) { ReportError("weapon selector", e); }
            try { VRTutorials.Tick(); } catch (Exception e) { ReportError("tutorials", e); }
            try { VRPerf.Tick(); } catch (Exception e) { ReportError("performance preset", e); }

            Stereo.Fade = CurrentFade();
            _target = PickCamera();
            // Not playing as Carol (main menu, map, loading, cutscenes by default): show the game as a flat projected
            // screen in a dark space instead of putting you inside a camera you don't control.
            bool cutscene = GameManager.manager != null && GameManager.manager.isInCutscene;
            // The main menu instead is a 3D stage: you stand in front of the save lamp with the menu floating before you.
            bool stage = false;
            try { stage = !VRGameplay.PlayerMode && VRMainMenu.Update(Rig, _target); } catch (Exception e) { ReportError("main menu stage", e); }
            if (VRGameplay.PlayerMode) VRMainMenu.Reset();
            _theater = !VRGameplay.PlayerMode && !stage && Plugin.Cfg.MenusOnScreen.Value && (!cutscene || Plugin.Cfg.CutscenesOnScreen.Value);
            try { if (!VRGameplay.PlayerMode && !_theater && !stage && _target != null) VRGameplay.FollowCamera(Rig, _target); } catch (Exception e) { ReportError("follow camera", e); }
            if (_theater) Rig.Scale = 1f;
            try { if (_target != null) VRPerf.ProcessCamera(_target); } catch (Exception e) { ReportError("camera effects", e); }

            // in a menu: no player, paused, a free cursor, or any game UI panel (pause, shops, toybox, dispensers, jobs...)
            bool inGameUi = false, pauseMenu = false;
            try { var ui = Onirism.Ui.UiManager.I; if (ui != null) { inGameUi = ui.isInUi; pauseMenu = ui.isInPauseMenu; } } catch { }
            // online the game never stops time for its pause menu: the menu itself counts
            bool paused = Time.timeScale < 0.01f || pauseMenu;
            _menuMode = !VRGameplay.PlayerMode || paused || inGameUi || (Cursor.visible && Cursor.lockState == CursorLockMode.None);
            MenuInput = _menuMode;
            try { UI.Update(Rig, Xr, _menuMode, _theater); } catch (Exception e) { ReportError("UI", e); }
            try { VRSettingsMenu.Update(Rig, UI, _menuMode && !cutscene && (paused || VRMainMenu.Active)); } catch (Exception e) { ReportError("VR settings", e); }
        }

        CameraController _fadeSource;

        /// <summary>The game fades by tinting CameraController.screen (a full-screen UI image); mirror it over the eyes.</summary>
        Color CurrentFade()
        {
            if (VRGameplay.Cam != null) _fadeSource = VRGameplay.Cam;
            var img = _fadeSource != null ? _fadeSource.screen : null;
            if (img == null || !img.isActiveAndEnabled) return Color.clear;
            var c = img.color;
            c.a = Mathf.Clamp01(c.a) * Mathf.Clamp01(img.canvasRenderer.GetAlpha());
            return c;
        }

        /// <summary>Renders only the VR layer (laser) over a dark backdrop: the space around the projected screen.</summary>
        Camera VoidCamera()
        {
            if (_voidCam != null) return _voidCam;
            var go = new GameObject("OnirismVR_VoidCamera"); DontDestroyOnLoad(go);
            _voidCam = go.AddComponent<Camera>();
            _voidCam.enabled = false;
            _voidCam.clearFlags = CameraClearFlags.SolidColor;
            _voidCam.backgroundColor = new Color(0.025f, 0.025f, 0.035f, 1f);
            _voidCam.cullingMask = 1 << VRLayer;
            _voidCam.nearClipPlane = 0.01f; _voidCam.farClipPlane = 100f;
            _voidCam.allowHDR = false;
            return _voidCam;
        }

        Camera PickCamera()
        {
            if (VRGameplay.PlayerMode && VRGameplay.Cam.cameraComponent != null) return VRGameplay.Cam.cameraComponent;
            var main = Camera.main;
            if (main != null && main.isActiveAndEnabled && main.targetTexture == null) return main;
            Camera best = null;
            int n = Camera.GetAllCameras(_camBuf.Length >= Camera.allCamerasCount ? _camBuf : (_camBuf = new Camera[Camera.allCamerasCount + 8]));
            for (int i = 0; i < n; i++)
            {
                var c = _camBuf[i];
                if (c == UI.UiCamera || c.targetTexture != null || !c.isActiveAndEnabled) continue;
                if (best == null || c.depth > best.depth) best = c;
            }
            return best;
        }

        void BeforeSkinning()
        {
            if (_state != State.Running) return;
            if (!VRStats.PendingThirdPerson) VRBody.BeforeSkinning();   // debug renders need the head
        }

        void RenderEyes()
        {
            if (_state != State.Running || !Xr.FrameWaited) return;
            Xr.LocateViews();
            VRDlss.EnsureInit(Stereo.Eyes[0]);
            if (VRDlss.Suspended != _theater) { VRDlss.Suspended = _theater; VRDlss.ResetHistory(); if (_theater) VRDlss.ReleaseCamera(); }
            VRStats.BeginRender();
            Native.TimingBegin();
            if (StereoRenderer.ProbeNoShadows) { _probeShadows = QualitySettings.shadows; QualitySettings.shadows = ShadowQuality.Disable; }
            if (_theater)
            {
                Stereo.RenderToTexture(_target, UI.Texture);
                Stereo.RenderEyes(VoidCamera(), Rig, Xr);
                Stereo.MirrorOverride = UI.Texture;
            }
            else { Stereo.MirrorOverride = null; Stereo.RenderEyes(_target, Rig, Xr); }
            if (StereoRenderer.ProbeNoShadows) QualitySettings.shadows = _probeShadows;
            VRStats.EndRender(Stereo.RenderedThisFrame);
        }
        ShadowQuality _probeShadows;

        void AfterRender()
        {
            if (_state != State.Running) return;
            Native.TimingEnd();   // the frame's rendering: eyes, upscaling and every other camera
            try { Stereo.RestoreAfterFrame(); VRBody.RestoreHead(); }
            finally
            {
                // every waited frame is ended (layers or not): a missing xrEndFrame would block the next xrWaitFrame
                if (Xr.FrameWaited)
                {
                    try
                    {
                        bool submitUi = UI.Visible && Xr.FrameState.shouldRender != 0;
                        if (submitUi) UI.PrepareSubmit();
                        var panel = UI.PanelLocal;
                        if (Xr.FlipCopyFailed && Stereo.FlipCopy) Stereo.FallBackToFlipBlit();
                        Xr.QueueSubmit(Stereo.RenderedThisFrame ? Stereo.EyePtr[0] : IntPtr.Zero,
                                       Stereo.RenderedThisFrame ? Stereo.EyePtr[1] : IntPtr.Zero,
                                       submitUi, ToStage(panel), UI.PanelSize, UI.Native.Ptr, _theater, Stereo.EyesBottomUp, Stereo.FlipCopy);
                    }
                    finally { if (Xr.FrameWaited) Xr.QueueSubmit(IntPtr.Zero, IntPtr.Zero, false, default, default, IntPtr.Zero); }
                }
            }
            Stereo.Mirror();
            VRStats.RenderPendingThirdPerson();
            VRStats.Tick(Stereo, UI);
        }

        /// <summary>Panel poses live in rig tracking space (which includes FloorOffset); convert back to the XR space.</summary>
        Pose ToStage(Pose p) => new Pose(p.position - Vector3.up * Rig.FloorOffset, p.rotation);

        void Shutdown()
        {
            Running = false; MenuInput = false; Game.Patches.VRActive = false;
            _state = State.Failed;
            if (Xr != null) Xr.InitRetryable = false;
            VRInputBridge.Clear();
            VRWeaponSelector.Release();
            VRCrosshair.Release();
            // the flat game takes over: its HUD sections, gun/umbrella poses and Carol's head back, VR-only visuals gone
            VRWristHud.Release();
            VRGunExtras.Release();
            VRWeapons.Release();
            // the flat game lowers its gun again (VR kept the hold countdown at infinity)
            try { var inv = VRGameplay.Inv; if (inv != null && float.IsPositiveInfinity(inv.rangedWeaponHoldCountDown)) inv.rangedWeaponHoldCountDown = 0f; } catch { }
            VRVehicles.Release();
            VRBody.Release();
            VRSettingsMenu.Update(Rig, UI, false);
            UI.RestoreAll();
            VRPerf.RestoreAll();
            VRDlss.Shutdown();
            ShadowShare.Release();
            // the OpenXR session and instance torn down after the frames already queued, the eye / UI images freed; unless
            // the game is quitting, VR comes back by itself when the runtime does (the 5 s retry)
            Stereo.Release();
            UI.ReleaseTextures();
            if (Xr != null)
            {
                Xr.BeginDestroy();
                Xr.InitRetryable = !_quitting;
                _retryAt = Time.realtimeSinceStartup + 5f; _retries = 0;
            }
        }
    }
}
