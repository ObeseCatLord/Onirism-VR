using System.Collections.Generic;
using OnirismVR.VR;
using OnirismVR.XR;
using UnityEngine;
using UnityEngine.UI;

namespace OnirismVR.Game
{
    /// <summary>
    /// The game's own weapon selector (HUD "NewWeaponSelection": the arc of weapon icons it shows when you switch
    /// guns), held in your hand. Hold B/Y on either controller: the game's selector is lifted off the HUD onto a
    /// small panel in front of that hand, stays with you as you move and turn, and the gun you pick goes into that
    /// hand. Point at an icon or flick the stick left/right to choose, release to equip; stick up/down cycles gadgets.
    /// </summary>
    public static class VRWeaponSelector
    {
        public static bool IsOpen;
        public static int Hand = -1;
        public static int Hover => _hover;

        const float CanvasPx = 1000f;
        const float WidthMeters = 0.34f;          // real-world width of the icon arc
        static GameObject _root;                  // our world-space canvas
        static RectTransform _sel;                // the game's NewWeaponSelection
        static Transform _selParent; static int _selSibling; static Vector2 _selPos, _selAnchorMin, _selAnchorMax; static Vector3 _selScale; static int _selLayer;
        static readonly Dictionary<Transform, int> _layers = new Dictionary<Transform, int>();
        static LineRenderer _ray;
        static Pose _localPose;                   // panel pose in tracking space (follows you, not the hand jitter)
        static int _hover = -1;
        static float _restoreAt = -1f;
        static bool _stickLatch, _gadgetLatch;
        static Vector2 _arcCenter;

        public static void Update(VRRig rig, XrRuntime xr)
        {
            var inv = VRGameplay.Inv;
            var hands = rig.Hands;
            bool canUse = VRGameplay.PlayerMode && inv != null && hands != null && !VRVehicles.Driving
                          && VRVehicles.Current == VRVehicles.Mode.None && !VRManager.Instance.MenuMode;

            if (!IsOpen)
            {
                if (_restoreAt > 0 && Time.unscaledTime >= _restoreAt) Restore();
                else if (_restoreAt > 0 && _sel != null) Place(rig);      // keep following during the fade-out
                if (!canUse) return;
                for (int h = 0; h < 2; h++)
                    if (VRInputBridge.SecondaryHoldStarted[h] && hands[h].PoseValid) { Open(rig, inv, h); break; }
                return;
            }

            var hand = hands != null && Hand >= 0 ? hands[Hand] : null;
            if (!canUse || hand == null || !hand.PoseValid || _sel == null) { Close(false, inv); return; }
            Place(rig);
            ShowIcons(inv);

            // pointer: aim ray against the panel plane, nearest icon to the hit point
            var aim = rig.ToWorld(new Pose(hand.AimPosition + Vector3.up * rig.FloorOffset, hand.AimRotation));
            // the ray leaves Carol's hand (what you see), not the controller's aim origin (lower and further forward)
            var palmBone = VRBody.PalmBone(Hand);
            if (palmBone != null) aim.position = palmBone.position;
            var plane = new Plane(-_root.transform.forward, _root.transform.position);
            var ray = new Ray(aim.position, aim.rotation * Vector3.forward);
            Vector3 end = ray.GetPoint(0.3f * rig.Scale);
            int pointed = -1;
            if (plane.Raycast(ray, out float dist) && dist < 1.5f * rig.Scale)
            {
                end = ray.GetPoint(dist);
                Vector2 local = _root.transform.InverseTransformPoint(end);
                float best = 95f;
                var icons = Icons;
                for (int i = 0; icons != null && i < icons.Count; i++)
                {
                    if (!Available(inv, i)) continue;
                    Vector2 c = _root.transform.InverseTransformPoint(SlotOf(icons[i]).position);
                    float d = Vector2.Distance(local, c);
                    if (d < best) { best = d; pointed = i; }
                }
            }
            if (pointed >= 0) _hover = pointed;

            // stick: left/right steps through the guns, up/down cycles gadgets (VRInputBridge reads GadgetStep)
            float sx = hand.Stick.x, sy = hand.Stick.y;
            if (!_stickLatch && Mathf.Abs(sx) > 0.7f) { _stickLatch = true; Step(inv, sx > 0 ? 1 : -1); }
            else if (Mathf.Abs(sx) < 0.35f) _stickLatch = false;
            GadgetStep = 0;
            if (!_gadgetLatch && Mathf.Abs(sy) > 0.7f) { _gadgetLatch = true; GadgetStep = sy > 0 ? 1 : -1; VRHaptics.Gadget(Hand); }
            else if (Mathf.Abs(sy) < 0.35f) _gadgetLatch = false;

            if (_hover != _lastHover) { if (_hover >= 0) VRHaptics.Tick(Hand, 0.2f); _lastHover = _hover; }
            Highlight(inv);

            _ray.widthMultiplier = 0.003f * rig.Scale;
            _ray.SetPosition(0, aim.position); _ray.SetPosition(1, end);

            if (!hand.Secondary) Close(true, inv);
        }

        public static string SetLayer(int layer)
        {
            if (_root == null) return "no root";
            foreach (var t in _root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            return "layer " + layer;
        }

        public static string Describe(VRRig rig)
        {
            if (_root == null) return "no root";
            var head = rig.ToWorldPoint(rig.HeadLocal.position);
            int act = 0, total = 0;
            if (_sel != null) foreach (var g in _sel.GetComponentsInChildren<Graphic>(true)) { total++; if (g.isActiveAndEnabled && g.canvasRenderer.GetAlpha() > 0.01f && g.color.a > 0.01f) act++; }
            var cv = _root.GetComponent<Canvas>();
            return $"root active={_root.activeInHierarchy} layer={_root.layer} pos-head={_root.transform.position - head} lossy={_root.transform.lossyScale.x:E2} " +
                   $"canvas={cv.enabled}/{cv.renderMode} sel={(_sel ? _sel.parent == _root.transform : false)} graphics={act}/{total} camMask={(VRGameplay.Cam && VRGameplay.Cam.cameraComponent ? VRGameplay.Cam.cameraComponent.cullingMask : 0):X} vrLayer={VRManager.VRLayer}";
        }

        /// <summary>+1 / -1 for one frame when the stick is flicked up/down while the selector is open.</summary>
        public static int GadgetStep;
        static int _lastHover = -2;

        static List<GameObject> Icons => VRGameplay.Player != null && VRGameplay.Player.hud != null ? VRGameplay.Player.hud.switchIcon : null;
        static bool Available(Inventory inv, int i) => i < inv.pickedWeapons.Count && inv.pickedWeapons[i] != null;
        static Transform SlotOf(GameObject icon)
        {
            // icon -> mask -> Background -> WeaponSelect (n): the slot is the child of the selector root
            var t = icon.transform;
            while (t.parent != null && t.parent != _sel) t = t.parent;
            return t;
        }

        static void Step(Inventory inv, int dir)
        {
            int n = Icons != null ? Icons.Count : 0;
            if (n == 0) return;
            int start = _hover >= 0 ? _hover : Mathf.Max(0, inv.selectedPickedWeapon);
            for (int k = 1; k <= n; k++)
            {
                int i = ((start + dir * k) % n + n) % n;
                if (Available(inv, i)) { _hover = i; return; }
            }
        }

        static RectTransform FindSelector(Inventory inv)
        {
            var icons = Icons;
            if (icons == null) return null;
            foreach (var ic in icons)
            {
                if (ic == null) continue;
                for (var t = ic.transform; t != null; t = t.parent)
                    if (t.name.StartsWith("NewWeaponSelection")) return t as RectTransform;
            }
            return null;
        }

        static void Open(VRRig rig, Inventory inv, int h)
        {
            if (_restoreAt > 0) Restore();
            _sel = FindSelector(inv);
            if (_sel == null) { VRLog.Warn("Weapon selector: the game's NewWeaponSelection HUD was not found"); return; }
            if (_root == null) CreateRoot();
            try { inv.switchedGun = true; VRGameplay.Player.hud.PopulateGunIcons(); } catch { }

            // lift the game's selector onto our hand panel (remember everything to put it back)
            _selParent = _sel.parent; _selSibling = _sel.GetSiblingIndex(); _selPos = _sel.anchoredPosition; _selAnchorMin = _sel.anchorMin; _selAnchorMax = _sel.anchorMax; _selScale = _sel.localScale; _selLayer = _sel.gameObject.layer;
            _layers.Clear();
            foreach (var t in _sel.GetComponentsInChildren<Transform>(true)) { _layers[t] = t.gameObject.layer; t.gameObject.layer = VRManager.VRLayer; }
            _sel.SetParent(_root.transform, false);
            _sel.localScale = Vector3.one;
            // centre the arc of slots on the panel
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            foreach (Transform c in _sel)
            {
                var rt = c as RectTransform; if (rt == null) continue;
                min = Vector2.Min(min, rt.anchoredPosition); max = Vector2.Max(max, rt.anchoredPosition);
            }
            _arcCenter = min.x < max.x ? (min + max) * 0.5f : Vector2.zero;
            _sel.anchorMin = _sel.anchorMax = new Vector2(0.5f, 0.5f);
            _sel.anchoredPosition = -_arcCenter;
            float arcWidth = Mathf.Max(300f, max.x - min.x + 140f);

            // panel pose in tracking space: in front of and above the hand, facing your eyes
            var hand = rig.Hands[h];
            Vector3 hp = hand.AimPosition + Vector3.up * rig.FloorOffset;
            Vector3 fwd = hand.AimRotation * Vector3.forward; fwd.y = Mathf.Clamp(fwd.y, -0.3f, 0.3f);
            Vector3 pos = hp + fwd.normalized * 0.2f + Vector3.up * 0.19f;
            Vector3 toHead = rig.HeadLocal.position - pos;
            _localPose = new Pose(pos, Quaternion.LookRotation(-toHead.normalized, Vector3.up));
            _root.transform.localScale = Vector3.one * (WidthMeters / arcWidth);
            _root.SetActive(true);
            VRUiQueue.Apply(_root, true);
            Place(rig);

            Hand = h; IsOpen = true; _restoreAt = -1f;
            HideHeld(inv, true);
            _hover = inv.activeWeapon != null ? inv.selectedPickedWeapon : -1;
            _lastHover = _hover; _stickLatch = true; _gadgetLatch = true;
            _ray.enabled = true;
            VRInputBridge.SuppressGameplay = true;
            VRHaptics.Tick(h, 0.35f);
        }

        static void Place(VRRig rig)
        {
            var w = rig.ToWorld(_localPose);
            _root.transform.SetPositionAndRotation(w.position, w.rotation);
            _root.transform.localScale = Vector3.one * (WidthMeters * rig.Scale / Mathf.Max(ArcWidthPx(), 1f));
        }

        static float ArcWidthPx()
        {
            float lo = float.MaxValue, hi = float.MinValue;
            if (_sel == null) return 800f;
            foreach (Transform c in _sel) { var rt = c as RectTransform; if (rt == null) continue; lo = Mathf.Min(lo, rt.anchoredPosition.x); hi = Mathf.Max(hi, rt.anchoredPosition.x); }
            return lo < hi ? hi - lo + 140f : 800f;
        }

        /// <summary>The game shows the icons for 1.5 s after a switch: keep them up while the selector is open.</summary>
        static void ShowIcons(Inventory inv)
        {
            if (VRGameplay.Carol != null) VRGameplay.Carol.lastIconsShowed = Time.time;
            var icons = Icons;
            for (int i = 0; icons != null && i < icons.Count; i++)
                if (icons[i] != null && icons[i].activeSelf != Available(inv, i)) icons[i].SetActive(Available(inv, i));
            var colors = VRGameplay.Player != null && VRGameplay.Player.hud != null ? VRGameplay.Player.hud.colorIcons : null;
            for (int i = 0; colors != null && i < colors.Count; i++)
                if (colors[i] != null && !colors[i].activeSelf) colors[i].SetActive(true);
        }

        static void Highlight(Inventory inv)
        {
            var icons = Icons;
            for (int i = 0; icons != null && i < icons.Count; i++)
            {
                if (icons[i] == null) continue;
                bool h = i == _hover;
                var img = icons[i].GetComponent<Image>();
                if (img != null) img.color = new Color(1f, 1f, 1f, h ? 1f : 0.35f);
                SlotOf(icons[i]).localScale = Vector3.one * (h ? 1.25f : 1f);
            }
        }

        static void Close(bool select, Inventory inv)
        {
            IsOpen = false;
            HideHeld(inv, false);
            VRInputBridge.SuppressGameplay = false;
            GadgetStep = 0;
            if (_ray) _ray.enabled = false;
            int h = Hand;
            if (select && inv != null && _hover >= 0 && Available(inv, _hover))
            {
                int uh = VRWeapons.UmbrellaHand;   // an umbrella in the other hand stays out
                VRWeapons.ItemHand = h;
                if (inv.activeWeapon != inv.pickedWeapons[_hover]) VRWeapons.DrawGun(inv, _hover, uh >= 0 && uh != h);
                else if (uh == h) VRWeapons.HolsterUmbrella(inv, false);
                VRHaptics.HolsterDraw(h);
            }
            // let the game's own fade-out run briefly in your hand, then give the selector back to the HUD
            if (VRGameplay.Carol != null) VRGameplay.Carol.lastIconsShowed = Time.time - 1.0f;
            _restoreAt = Time.unscaledTime + 0.55f;
        }

        // the weapon in your hand is hidden while you choose (it sits right where the selector is)
        static readonly List<Renderer> _hidden = new List<Renderer>();
        static void HideHeld(Inventory inv, bool hide)
        {
            if (!hide)
            {
                foreach (var r in _hidden) if (r != null) r.forceRenderingOff = false;
                _hidden.Clear();
                return;
            }
            if (inv == null) return;
            void HideAll(GameObject go)
            {
                if (go == null) return;
                foreach (var r in go.GetComponentsInChildren<Renderer>(false)) if (!r.forceRenderingOff) { r.forceRenderingOff = true; _hidden.Add(r); }
            }
            if (inv.activeWeapon != null && VRWeapons.HeldHand == Hand) HideAll(inv.activeWeapon);
            if (VRWeapons.UmbrellaHand == Hand) HideAll(inv.pickedMelee);
        }

        static void Restore()
        {
            _restoreAt = -1f;
            if (_sel != null)
            {
                VRUiQueue.Restore(_sel.gameObject);
                var icons = Icons;
                if (icons != null) foreach (var ic in icons) if (ic != null) SlotOf(ic).localScale = Vector3.one;
                foreach (var kv in _layers) if (kv.Key != null) kv.Key.gameObject.layer = kv.Value;
                if (_selParent != null)
                {
                    _sel.SetParent(_selParent, false);
                    _sel.SetSiblingIndex(_selSibling);
                    _sel.anchorMin = _selAnchorMin; _sel.anchorMax = _selAnchorMax;
                    _sel.anchoredPosition = _selPos; _sel.localScale = _selScale;
                }
                else Object.Destroy(_sel.gameObject);   // its HUD is gone (scene change)
            }
            _layers.Clear();
            _sel = null; _selParent = null;
            if (_root) _root.SetActive(false);
        }

        public static void Release()
        {
            if (IsOpen) Close(false, VRGameplay.Inv);
            if (_restoreAt > 0) Restore();
        }

        static void CreateRoot()
        {
            _root = new GameObject("OnirismVR_WeaponSelector");
            Object.DontDestroyOnLoad(_root);
            _root.layer = VRManager.VRLayer;
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 30000;
            _root.GetComponent<RectTransform>().sizeDelta = new Vector2(CanvasPx, CanvasPx * 0.4f);
            // soft backdrop so the icons read against any scenery
            var bg = new GameObject("Backdrop", typeof(RectTransform));
            bg.layer = VRManager.VRLayer;
            bg.transform.SetParent(_root.transform, false);
            var brt = bg.GetComponent<RectTransform>(); brt.sizeDelta = new Vector2(CanvasPx * 0.95f, CanvasPx * 0.3f);
            var bimg = bg.AddComponent<Image>(); bimg.sprite = MakeCircle(128, 0f); bimg.type = Image.Type.Simple; bimg.color = new Color(0.05f, 0.05f, 0.08f, 0.55f);
            bimg.raycastTarget = false;
            _root.SetActive(false);

            var rayGo = new GameObject("OnirismVR_SelectorRay");
            Object.DontDestroyOnLoad(rayGo);
            rayGo.layer = VRManager.VRLayer;
            _ray = rayGo.AddComponent<LineRenderer>();
            _ray.positionCount = 2; _ray.useWorldSpace = true;
            _ray.material = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default"));
            _ray.startColor = new Color(1f, 0.85f, 0.5f, 0.9f); _ray.endColor = new Color(1f, 0.85f, 0.5f, 0.2f);
            _ray.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; _ray.receiveShadows = false;
            _ray.enabled = false;
        }

        /// <summary>Procedural anti-aliased disc (inner = 0) or ring sprite.</summary>
        public static Sprite MakeCircle(int size, float inner)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            float c = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = new Vector2(x - c, y - c).magnitude / c;
                    float a = Mathf.Clamp01((1f - d) * c * 0.5f);
                    if (inner > 0) a *= Mathf.Clamp01((d - inner) * c * 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            tex.SetPixels32(px); tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }
    }
}
