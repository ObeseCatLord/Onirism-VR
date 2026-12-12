using System.Collections.Generic;
using OnirismVR.Game;
using OnirismVR.XR;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OnirismVR.VR
{
    /// <summary>
    /// Screen-space UI in VR: every overlay canvas is retargeted to an offscreen UI camera rendering into a
    /// transparent texture, which the compositor shows as a quad layer (sharp text, no reprojection blur, zero
    /// cost for the eye cameras). A controller laser drives Unity's EventSystem on that panel.
    /// </summary>
    public class VRUI
    {
        public RenderTexture Texture;
        RenderTexture _submit;
        public IntPtrHolder Native = new IntPtrHolder();
        public Camera UiCamera;
        public bool Visible = true;
        public Pose PanelLocal;             // tracking space (unscaled meters)
        public Vector2 PanelSize;
        public bool Interactive;

        public class IntPtrHolder { public System.IntPtr Ptr; }

        readonly Dictionary<Canvas, (RenderMode mode, Camera cam, float dist)> _captured = new Dictionary<Canvas, (RenderMode, Camera, float)>();
        float _nextScan;
        bool _panelPlaced;
        bool _wasInteractive;
        float _hudYaw, _hudY; Vector3 _hudPos;
        int _layerMask;

        // pointer
        PointerEventData _ped;
        EventSystem _pedSystem;
        readonly List<RaycastResult> _hits = new List<RaycastResult>();
        GameObject _hover, _pressed, _isLughFor;
        bool _isLughTarget;
        RectTransform _cursor;
        Canvas _cursorCanvas;
        bool _pointerOnPanel;

        /// <summary>VR stopped: the panel's images are freed (a new session creates them again).</summary>
        public void ReleaseTextures()
        {
            if (UiCamera != null) { UiCamera.targetTexture = null; UiCamera.enabled = false; }
            foreach (var rt in new[] { Texture, _submit }) if (rt != null) { rt.Release(); Object.Destroy(rt); }
            Texture = _submit = null; Native.Ptr = System.IntPtr.Zero;
        }

        public void Create(int w, int h, RenderTextureFormat fmt)
        {
            Texture = new RenderTexture(w, h, 24, fmt, RenderTextureReadWrite.sRGB) { name = "OnirismVR_UI", useMipMap = false };
            Texture.Create();
            if (Plugin.Cfg.FlipVertical.Value)
            {
                _submit = new RenderTexture(w, h, 0, fmt, RenderTextureReadWrite.sRGB) { name = "OnirismVR_UISubmit", useMipMap = false };
                _submit.Create();
                Native.Ptr = _submit.GetNativeTexturePtr();
            }
            else Native.Ptr = Texture.GetNativeTexturePtr();
            PanelSize = new Vector2(Plugin.Cfg.UiWidth.Value, Plugin.Cfg.UiWidth.Value * h / w);
            if (UiCamera != null) { UiCamera.targetTexture = Texture; UiCamera.enabled = true; return; }   // VR started again

            var go = new GameObject("OnirismVR_UICamera");
            Object.DontDestroyOnLoad(go);
            go.transform.position = new Vector3(0, -20000f, 0);
            UiCamera = go.AddComponent<Camera>();
            UiCamera.clearFlags = CameraClearFlags.SolidColor;
            UiCamera.backgroundColor = new Color(0, 0, 0, 0);
            UiCamera.nearClipPlane = 0.1f; UiCamera.farClipPlane = 5f;
            UiCamera.fieldOfView = 60f;
            UiCamera.depth = -100;
            UiCamera.allowHDR = false; UiCamera.allowMSAA = false;
            UiCamera.targetTexture = Texture;
            UiCamera.useOcclusionCulling = false;
            _layerMask = 1 << 5;
            UiCamera.cullingMask = _layerMask;

            // Cursor canvas
            var cgo = new GameObject("OnirismVR_Cursor");
            Object.DontDestroyOnLoad(cgo);
            cgo.layer = 5;
            _cursorCanvas = cgo.AddComponent<Canvas>();
            _cursorCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            _cursorCanvas.worldCamera = UiCamera;
            _cursorCanvas.planeDistance = 0.5f;
            _cursorCanvas.sortingOrder = 32767;
            var dot = new GameObject("Dot", typeof(RectTransform)); dot.layer = 5;
            dot.transform.SetParent(cgo.transform, false);
            _cursor = dot.GetComponent<RectTransform>();
            _cursor.sizeDelta = new Vector2(22, 22);
            _cursor.anchorMin = _cursor.anchorMax = Vector2.zero;
            var img = dot.AddComponent<Image>(); img.sprite = VRWeaponSelector.MakeCircle(64, 0f); img.color = new Color(1f, 0.9f, 0.55f, 0.95f);
            img.raycastTarget = false;
            dot.SetActive(false);

            PanelSize = new Vector2(Plugin.Cfg.UiWidth.Value, Plugin.Cfg.UiWidth.Value * h / w);
        }

        /// <summary>Main thread, before canvases are rebuilt for the frame.</summary>
        public bool Theater;
        public void Recenter() => _panelPlaced = false;

        public void Update(VRRig rig, XrRuntime xr, bool menuMode, bool theater)
        {
            if (theater != Theater)
            {
                Theater = theater; _panelPlaced = false;
                // projected screen: the game image is drawn into the texture first, menus render on top of it
                UiCamera.clearFlags = theater ? CameraClearFlags.Depth : CameraClearFlags.SolidColor;
            }
            // new canvases are captured the frame they appear (CanvasScaler.OnEnable, scene loads); the full scan is only a
            // slow fallback (it was every 0.3 s)
            if (!_sceneHooked) { _sceneHooked = true; UnityEngine.SceneManagement.SceneManager.sceneLoaded += (s, m) => ScanRequested = true; }
            if (ScanRequested || Time.unscaledTime >= _nextScan) { ScanRequested = false; _nextScan = Time.unscaledTime + 2f; ScanCanvases(); }

            Interactive = menuMode;
            float dist = theater ? Plugin.Cfg.ScreenDistance.Value : menuMode ? Plugin.Cfg.UiDistance.Value : Plugin.Cfg.HudDistance.Value;
            float width = theater ? Plugin.Cfg.ScreenWidth.Value : menuMode ? Plugin.Cfg.UiWidth.Value : Plugin.Cfg.HudWidth.Value;
            PanelSize = new Vector2(width, width * Texture.height / Texture.width);

            // Placement: menus are world-locked in front of you and re-placed when you look far away;
            // the HUD lazily follows head yaw.
            var head = rig.HeadLocal;
            float headYaw = head.rotation.eulerAngles.y;
            float panelYaw = PanelLocal.rotation.eulerAngles.y;
            bool modeChanged = menuMode != _wasInteractive || !_panelPlaced;
            _wasInteractive = menuMode;
            float threshold = theater ? 70f : menuMode ? 55f : 35f;
            float wantY = theater ? head.position.y - 0.1f : menuMode ? head.position.y : head.position.y - 0.25f;
            // only place against a tracked head (the first frames report the origin)
            if (!(rig.Tracking && head.position.y > 0.3f)) { UpdatePointer(rig, xr); return; }
            if (!menuMode && !theater)
            {
                // HUD: glides after your head continuously (yaw with a small dead zone, position and height smoothed),
                // never jumping in increments.
                if (!_panelPlaced || modeChanged) { _hudYaw = headYaw; _hudPos = head.position; _hudY = wantY; }
                float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                float dYaw = Mathf.DeltaAngle(_hudYaw, headYaw);
                float excess = Mathf.Sign(dYaw) * Mathf.Max(0f, Mathf.Abs(dYaw) - 12f);
                _hudYaw += excess * (1f - Mathf.Exp(-dt * 3.5f));
                _hudPos = Vector3.Lerp(_hudPos, head.position, 1f - Mathf.Exp(-dt * 8f));
                _hudY = Mathf.Lerp(_hudY, wantY, 1f - Mathf.Exp(-dt * 4f));
                var yr = Quaternion.Euler(0, _hudYaw, 0);
                var p = _hudPos + yr * Vector3.forward * dist; p.y = _hudY;
                PanelLocal = new Pose(p, yr * Quaternion.Euler(12f, 0, 0));
                _panelPlaced = true;
            }
            else if (!_panelPlaced || modeChanged || Mathf.Abs(Mathf.DeltaAngle(panelYaw, headYaw)) > threshold
                     || Vector3.Distance(Flat(PanelLocal.position), Flat(head.position)) > dist * 2f || Mathf.Abs(PanelLocal.position.y - wantY) > 0.5f)
            {
                // menus / projected screen: world-locked, re-placed only when you turn far away
                var yawRot = Quaternion.Euler(0, headYaw, 0);
                PanelLocal = new Pose(head.position + yawRot * Vector3.forward * dist + Vector3.up * (wantY - head.position.y), yawRot);
                _panelPlaced = true;
            }

            UpdatePointer(rig, xr);
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

        public static bool ScanRequested;
        static bool _sceneHooked;
        static readonly List<Canvas> _dead = new List<Canvas>();
        static readonly HashSet<Canvas> _otherPlayers = new HashSet<Canvas>();
        /// <summary>CanvasScaler.OnEnable postfix: a canvas (menu, HUD, popup) just appeared.</summary>
        public static void CanvasScalerEnabled_Post() => ScanRequested = true;

        void ScanCanvases()
        {
            // Restore entries that died.
            _dead.Clear();
            foreach (var kv in _captured) if (kv.Key == null) _dead.Add(kv.Key);
            foreach (var c in _dead) _captured.Remove(c);
            _otherPlayers.RemoveWhere(c => c == null);

            foreach (var c in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (c == null || !c.isRootCanvas || c == _cursorCanvas || _captured.ContainsKey(c) || _otherPlayers.Contains(c)) continue;
                bool overlay = c.renderMode == RenderMode.ScreenSpaceOverlay;
                bool camSpace = c.renderMode == RenderMode.ScreenSpaceCamera && (c.worldCamera == null || c.worldCamera != UiCamera);
                if (!overlay && !camSpace) continue;
                // local split-screen: another player's HUD stays on the monitor (looked up once per canvas)
                var hud = c.GetComponentInChildren<Hud>(true);
                if (hud != null && hud.player != null && Entity.players != null && Entity.players.Count > 1 && !Game.Patches.IsLocal(hud.player))
                { _otherPlayers.Add(c); continue; }
                _captured[c] = (c.renderMode, c.worldCamera, c.planeDistance);
                c.renderMode = RenderMode.ScreenSpaceCamera;
                c.worldCamera = UiCamera;
                c.planeDistance = 1f;
                int layerBit = 1 << c.gameObject.layer;
                if ((_layerMask & layerBit) == 0) { _layerMask |= layerBit; UiCamera.cullingMask = _layerMask; }
                VRLog.Debug($"UI: captured canvas '{c.name}' (layer {c.gameObject.layer}, order {c.sortingOrder})");
            }
        }

        /// <summary>VR stopped: canvases back to the screen, laser and cursor gone, the UI camera off (it drew every frame).</summary>
        public void RestoreAll()
        {
            ClearHover();
            foreach (var kv in _captured)
            {
                if (kv.Key == null) continue;
                kv.Key.renderMode = kv.Value.mode; kv.Key.worldCamera = kv.Value.cam; kv.Key.planeDistance = kv.Value.dist;
            }
            _captured.Clear();
            if (_laser) _laser.enabled = false;
            SetCursor(false, default);
            if (UiCamera) UiCamera.enabled = false;
        }

        // ---------------------------------------------------------------- laser pointer

        void UpdatePointer(VRRig rig, XrRuntime xr)
        {
            var es = EventSystem.current;
            var hands = rig.Hands;
            int hi = VRInputBridge.WeaponHand;
            _pointerOnPanel = false;
            SetLaser(false, default, default, rig);
            if (!Interactive || hands == null || !hands[hi].PoseValid) { SetCursor(false, default); ClearHover(); return; }

            var h = hands[hi];
            // Everything in tracking space (the panel lives there).
            Vector3 o = h.AimPosition + Vector3.up * rig.FloorOffset;
            Vector3 d = h.AimRotation * Vector3.forward;
            if (VRSettingsMenu.Pointer(o, d, h, hi, out var settingsHit))
            {
                SetLaser(true, o, settingsHit, rig, true);
                SetCursor(false, default); ClearHover();
                return;
            }
            var normal = PanelLocal.rotation * Vector3.forward;
            float denom = Vector3.Dot(d, normal);
            float t = denom > 1e-4f ? Vector3.Dot(PanelLocal.position - o, normal) / denom : -1f;
            Vector3 hit = t > 0 ? o + d * t : o + d * 3f;
            Vector3 local = Quaternion.Inverse(PanelLocal.rotation) * (hit - PanelLocal.position);
            var uv = new Vector2(local.x / PanelSize.x + 0.5f, local.y / PanelSize.y + 0.5f);
            bool onPanel = t > 0 && uv.x >= 0 && uv.x <= 1 && uv.y >= 0 && uv.y <= 1;
            SetLaser(true, o, onPanel ? hit : o + d * 3f, rig, onPanel);
            if (!onPanel) { SetCursor(false, default); ClearHover(); return; }
            _pointerOnPanel = true;

            var screen = new Vector2(uv.x * Texture.width, uv.y * Texture.height);
            PointerScreen = screen;
            SetCursor(true, screen);
            if (h.TriggerDown) Game.VRHaptics.Tick(hi, 0.3f);
            UpdateLughHover(screen, hi);
            if (es == null || _pedSystem != es) ClearHover();
            if (es == null) return;   // Lugh menus get the pointer through LughMouseInput
            if (_ped == null || _pedSystem != es) { _ped = new PointerEventData(es); _pedSystem = es; }
            _ped.Reset();
            _ped.delta = screen - _ped.position;
            _ped.position = screen;
            _ped.button = PointerEventData.InputButton.Left;
            _hits.Clear();
            es.RaycastAll(_ped, _hits);
            var first = FirstValid(_hits);
            _ped.pointerCurrentRaycast = first;
            var target = first.gameObject;
            if (!ReferenceEquals(target, _isLughFor)) { _isLughFor = target; _isLughTarget = target != null && IsLugh(target); }   // once per element
            if (target != null && _isLughTarget)
            {
                CancelPress();
                if (target != _hover) { Game.VRHaptics.Tick(hi, 0.1f); _hover = target; }
                return;
            }

            // Hover enter/exit
            if (target != _hover)
            {
                if (_hover != null) ExecuteEvents.ExecuteHierarchy(_hover, _ped, ExecuteEvents.pointerExitHandler);
                if (target != null)
                {
                    ExecuteEvents.ExecuteHierarchy(target, _ped, ExecuteEvents.pointerEnterHandler);
                    var sel = ExecuteEvents.GetEventHandler<ISelectHandler>(target);
                    if (sel != null) es.SetSelectedGameObject(sel);
                    Game.VRHaptics.Tick(hi, 0.1f);
                }
                _hover = target;
            }

            if (h.TriggerDown && target != null)
            {
                _ped.pressPosition = screen;
                _ped.pointerPressRaycast = first;
                var down = ExecuteEvents.ExecuteHierarchy(target, _ped, ExecuteEvents.pointerDownHandler);
                _pressed = down != null ? down : ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
                _ped.pointerPress = _pressed;
                _ped.rawPointerPress = target;
                var drag = ExecuteEvents.GetEventHandler<IDragHandler>(target);
                _ped.pointerDrag = drag;
                if (drag != null) ExecuteEvents.Execute(drag, _ped, ExecuteEvents.beginDragHandler);
            }
            else if (h.TriggerHeld && _ped.pointerDrag != null)
            {
                _ped.dragging = true;
                ExecuteEvents.Execute(_ped.pointerDrag, _ped, ExecuteEvents.dragHandler);
            }
            if (h.TriggerUp)
            {
                if (_pressed != null)
                {
                    ExecuteEvents.Execute(_pressed, _ped, ExecuteEvents.pointerUpHandler);
                    var click = target != null ? ExecuteEvents.GetEventHandler<IPointerClickHandler>(target) : null;
                    if (click == _pressed) ExecuteEvents.Execute(click, _ped, ExecuteEvents.pointerClickHandler);
                }
                if (_ped.pointerDrag != null) ExecuteEvents.Execute(_ped.pointerDrag, _ped, ExecuteEvents.endDragHandler);
                _pressed = null; _ped.pointerPress = null; _ped.rawPointerPress = null; _ped.pointerDrag = null; _ped.dragging = false;
            }

            // Scroll with the pointing hand's stick.
            float sy = h.Stick.y;
            if (Mathf.Abs(sy) > 0.3f && target != null)
            {
                _ped.scrollDelta = new Vector2(0, sy * 60f * Time.unscaledDeltaTime);
                ExecuteEvents.ExecuteHierarchy(target, _ped, ExecuteEvents.scrollHandler);
            }
        }

        public Vector2 PointerScreen;
        // ---- what's under the laser (works without a Unity EventSystem: Lugh menus have their own)
        public bool PointerOverLughControl;
        public GameObject PointerControl;
        public string PointerTarget = "";
        readonly List<RaycastResult> _lughHits = new List<RaycastResult>();
        PointerEventData _lughPed;
        GameObject _lughHover;

        void UpdateLughHover(Vector2 screen, int hand)
        {
            GameObject best = LughRaycast(screen);
            if (best != null) { FinishHover(best, hand); return; }
            if (_lughPed == null) _lughPed = new PointerEventData(null);
            _lughPed.position = screen;
            int bestOrder = int.MinValue; int bestDepth = int.MinValue;
            foreach (var kv in _captured)
            {
                var c = kv.Key;
                if (c == null || !c.isActiveAndEnabled) continue;
                var gr = c.GetComponent<GraphicRaycaster>(); if (gr == null || !gr.isActiveAndEnabled) continue;
                _lughHits.Clear();
                gr.Raycast(_lughPed, _lughHits);
                foreach (var r in _lughHits)
                    if (r.gameObject != null && (r.sortingOrder > bestOrder || (r.sortingOrder == bestOrder && r.depth > bestDepth)))
                    { best = r.gameObject; bestOrder = r.sortingOrder; bestDepth = r.depth; }
            }
            FinishHover(best, hand);
        }

        GameObject _hoverBest, _hoverControl;
        void FinishHover(GameObject best, int hand)
        {
            // the hierarchy walk (component lists, type names) only when the laser moves onto another element
            if (!ReferenceEquals(best, _hoverBest))
            {
                _hoverBest = best;
                _hoverControl = best != null ? LughControlOf(best) : null;
                PointerTarget = _hoverControl != null ? _hoverControl.name : best != null ? best.name : "";
            }
            var control = _hoverControl;
            PointerOverLughControl = control != null;
            PointerControl = control;
            if (control != _lughHover) { if (control != null) Game.VRHaptics.Tick(hand, 0.12f); _lughHover = control; }
        }

        // Lugh's own raycast (the exact test its mouse module uses), through each live LughEventSystem's actor.
        static System.Reflection.MethodInfo _lughRaycast;
        static System.Type _lughEsType;
        static System.Reflection.MethodInfo _getActor;
        static bool _lughInit;
        // finding the event systems scans every object (~1 ms): twice a second, not every frame the laser is on a menu
        static Object[] _lughSystems; static float _nextLughScan;
        static readonly object[] _raycastArgs = new object[2];
        static GameObject LughRaycast(Vector2 at)
        {
            if (!_lughInit)
            {
                _lughInit = true;
                var util = HarmonyLib.AccessTools.TypeByName("FuseBox.Lugh.LughModuleUtility");
                _lughEsType = HarmonyLib.AccessTools.TypeByName("FuseBox.Lugh.LughEventSystem");
                _lughRaycast = util != null ? HarmonyLib.AccessTools.Method(util, "Raycast") : null;
                _getActor = _lughEsType != null ? HarmonyLib.AccessTools.PropertyGetter(_lughEsType, "actor") : null;
            }
            if (_lughRaycast == null || _lughEsType == null) return null;
            try
            {
                if (_lughSystems == null || Time.unscaledTime >= _nextLughScan)
                {
                    _lughSystems = Object.FindObjectsByType(_lughEsType, FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                    _nextLughScan = Time.unscaledTime + 0.5f;
                }
                foreach (var es in _lughSystems)
                {
                    if (es == null || (es is Component c && !c.gameObject.activeInHierarchy)) continue;   // gone since the scan
                    _raycastArgs[0] = at; _raycastArgs[1] = _getActor?.Invoke(es, null);
                    if (_lughRaycast.Invoke(null, _raycastArgs) is GameObject go && go != null) return go;
                }
            }
            catch { }
            return null;
        }

        /// <summary>The interactive Lugh control (button, toggle, slider...) containing <paramref name="go"/>, if any.</summary>
        static GameObject LughControlOf(GameObject go)
        {
            for (var t = go.transform; t != null; t = t.parent)
                foreach (var mb in t.GetComponents<MonoBehaviour>())
                {
                    if (mb == null) continue;
                    for (var ty = mb.GetType(); ty != null && ty != typeof(MonoBehaviour); ty = ty.BaseType)
                        if (ty.FullName == "FuseBox.Lugh.LughControl" || ty.FullName == "FuseBox.Lugh.LughSelectable") return t.gameObject;
                }
            return null;
        }

        /// <summary>Element handled by Onirism's Lugh UI framework (it gets the laser as its mouse instead).</summary>
        static bool IsLugh(GameObject go)
        {
            for (var t = go.transform; t != null; t = t.parent)
                foreach (var mb in t.GetComponents<MonoBehaviour>())
                    if (mb != null && (mb.GetType().FullName ?? "").StartsWith("FuseBox.Lugh.")) return true;
            return false;
        }

        // ---- laser beam (VR-only layer: visible in-game and in the dark space around the projected screen)
        LineRenderer _laser;
        void SetLaser(bool on, Vector3 fromLocal, Vector3 toLocal, VRRig rig, bool onPanel = false)
        {
            if (!on) { if (_laser) _laser.enabled = false; return; }
            if (_laser == null)
            {
                var go = new GameObject("OnirismVR_Laser"); Object.DontDestroyOnLoad(go);
                go.layer = VRManager.VRLayer;
                _laser = go.AddComponent<LineRenderer>();
                _laser.positionCount = 2; _laser.useWorldSpace = true;
                _laser.material = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default"));
                _laser.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; _laser.receiveShadows = false;
            }
            _laser.enabled = true;
            _laser.SetPosition(0, rig.ToWorldPoint(fromLocal));
            _laser.SetPosition(1, rig.ToWorldPoint(toLocal));
            _laser.widthMultiplier = 0.004f * rig.Scale;
            var c = onPanel ? new Color(1f, 0.85f, 0.5f, 0.85f) : new Color(1f, 1f, 1f, 0.35f);
            _laser.startColor = c; _laser.endColor = new Color(c.r, c.g, c.b, onPanel ? 0.6f : 0f);
        }

        static RaycastResult FirstValid(List<RaycastResult> hits)
        {
            foreach (var r in hits) if (r.gameObject != null) return r;
            return default;
        }

        void CancelPress()
        {
            if (_ped == null || (_pressed == null && _ped.pointerDrag == null)) return;
            var pressed = _pressed;
            var drag = _ped.pointerDrag;
            _pressed = null;
            _ped.pointerPress = _ped.rawPointerPress = _ped.pointerDrag = null;
            _ped.dragging = false;
            if (pressed != null) ExecuteEvents.Execute(pressed, _ped, ExecuteEvents.pointerUpHandler);
            if (drag != null) ExecuteEvents.Execute(drag, _ped, ExecuteEvents.endDragHandler);
        }

        void ClearHover()
        {
            CancelPress();
            if (_hover != null && _ped != null) ExecuteEvents.ExecuteHierarchy(_hover, _ped, ExecuteEvents.pointerExitHandler);
            _hover = null;
        }

        void SetCursor(bool on, Vector2 screen)
        {
            if (_cursor == null) return;
            if (_cursor.gameObject.activeSelf != on) _cursor.gameObject.SetActive(on);
            if (on)
            {
                var scale = _cursorCanvas.transform.lossyScale.x;
                var canvasRt = (RectTransform)_cursorCanvas.transform;
                _cursor.anchoredPosition = new Vector2(screen.x / Texture.width * canvasRt.rect.width, screen.y / Texture.height * canvasRt.rect.height);
            }
        }

        public bool PointerOnPanel => _pointerOnPanel;

        /// <summary>After the UI camera rendered (end of frame): prepare the texture handed to the compositor.</summary>
        public void PrepareSubmit()
        {
            if (_submit != null) StereoRenderer.FlipBlit(Texture, _submit);
        }
    }
}
