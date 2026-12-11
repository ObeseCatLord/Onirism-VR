using System.Collections.Generic;
using OnirismVR.VR;
using UnityEngine;
using UnityEngine.UI;

namespace OnirismVR.Game
{
    /// <summary>
    /// Wrist HUD: the game's own health section (face, bar, HP) and gadget section (Hud.gadgetIconContainer: icons, counts,
    /// cooldowns, grenade fuse) are lifted onto small world-space panels on Carol's left wrist, and the weapon/ammo section
    /// (the parent of Hud.ammoText) onto the right one, like VRWeaponSelector does with the weapon wheel. The game's slide-in/out
    /// Animation on each section is paused (its clips would keep writing the position); the panels show when you glance
    /// at your wrist instead. The selected gadget (VRGadgets) is enlarged.
    /// </summary>
    public static class VRWristHud
    {
        class Section
        {
            public string Name;
            public GameObject Canvas; public CanvasGroup Group;
            public RectTransform Root;
            public Transform Parent; public int Sibling;
            public Vector2 AnchorMin, AnchorMax, Pos; public Vector3 Scale;
            public Animation Anim; public bool AnimWasEnabled;
            public readonly Dictionary<Transform, int> Layers = new Dictionary<Transform, int>();
            public Bounds Bounds; public float NextBounds;

            public float Alpha;
            public int Hand;
            public float WorldW, WorldH;
            public float WidthMeters;           // real meters (scaled with Carol); PerItem: per gadget slot
            public bool PerItem, Want, HasContent; public int Order, Items;
            public string ShowClip;
            public readonly List<(RectTransform rt, Vector2 pos, Vector3 scale, int sibling)> Moved = new List<(RectTransform, Vector2, Vector3, int)>();
        }

        // left wrist, top to bottom: health, gadgets; right wrist: weapon/ammo (the stamina bar and the pearl / dream
        // stone pickup counters stay on the floating HUD)
        static readonly Section _health = new Section { Name = "health", Hand = 0, Order = 0, WidthMeters = 0.15f };
        static readonly Section _gadgets = new Section { Name = "gadgets", Hand = 0, Order = 2, WidthMeters = 0.05f, PerItem = true, ShowClip = "ammobar_up" };
        static readonly Section _ammo = new Section { Name = "ammo", Hand = 1, Order = 0, WidthMeters = 0.12f, ShowClip = "ammobar_down" };
        static readonly Section[] _all = { _health, _gadgets, _ammo };
        public static string Debug = "";

        public static void Update(VRRig rig)
        {
            var hud = VRGameplay.Player != null ? VRGameplay.Player.hud : null;
            if (!Plugin.Cfg.WristHud.Value || hud == null || !VRGameplay.PlayerMode) { Release(); return; }
            int left = Plugin.Cfg.LeftHanded.Value ? 1 : 0;
            foreach (var sec in _all) sec.Hand = sec == _health || sec == _gadgets ? left : 1 - left;
            Track(_health, hud.hpText != null ? hud.hpText.transform.parent as RectTransform : null);
            Track(_gadgets, hud.gadgetIconContainer != null ? hud.gadgetIconContainer.transform as RectTransform : null);
            Track(_ammo, hud.ammoText != null ? hud.ammoText.transform.parent as RectTransform : null);
            var inv = VRGameplay.Inv;
            bool hudShown = hud.gameObject.activeInHierarchy && (_health.Parent == null || _health.Parent.gameObject.activeInHierarchy);
            bool anyGadget = false;
            if (inv != null && inv.gadgets != null) foreach (var g in inv.gadgets) if (g != null) { anyGadget = true; break; }
            _health.Want = hudShown;
            _gadgets.Want = hudShown && anyGadget;
            _ammo.Want = hudShown && inv != null && inv.activeWeapon != null && (_ammo.Parent == null || _ammo.Parent.gameObject.activeInHierarchy);
            PlaceWrist(rig, 0); PlaceWrist(rig, 1);
            HighlightGadget(hud);
        }

        /// <summary>(Re)lifts a section when the game's HUD object changes (scene loads rebuild the HUD).</summary>
        static void Track(Section s, RectTransform root)
        {
            if (root == s.Root && s.Root != null) return;
            Restore(s);
            if (root == null) return;
            if (s.Canvas == null) Create(s);
            s.Root = root; s.Parent = root.parent; s.Sibling = root.GetSiblingIndex();
            s.AnchorMin = root.anchorMin; s.AnchorMax = root.anchorMax; s.Pos = root.anchoredPosition; s.Scale = root.localScale;
            s.Anim = root.GetComponent<Animation>();
            if (s.Anim != null && s.ShowClip == null) VRLog.Info($"Wrist HUD: {s.Name} keeps its animation running");
            if (s.Anim != null && s.ShowClip != null)
            {
                s.AnimWasEnabled = s.Anim.enabled;
                // freeze the section in its fully shown pose: the game's show clip (the gadget section plays the ammo
                // bar's clips the other way round) sampled at its end, then the Animation paused
                var clips = new List<string>();
                foreach (AnimationState st in s.Anim) clips.Add(st.name);
                string show = s.ShowClip;
                var state = s.Anim[show];
                if (state != null)
                {
                    s.Anim.Stop();
                    state.enabled = true; state.weight = 1f; state.normalizedTime = 1f;
                    s.Anim.Sample();
                    state.enabled = false;
                }
                s.Anim.enabled = false;
                VRLog.Info($"Wrist HUD: {s.Name} animation clips [{string.Join(", ", clips)}], froze on '{show}' ({(state != null ? "ok" : "missing")})");
            }
            s.Layers.Clear();
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) { s.Layers[t] = t.gameObject.layer; t.gameObject.layer = VRManager.VRLayer; }
            root.SetParent(s.Canvas.transform, false);
            root.localScale = Vector3.one;
            root.localRotation = Quaternion.identity;
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            s.NextBounds = 0;
            VRUiQueue.Apply(root.gameObject, true);
            if (s == _gadgets) LayoutGadgets(s);
            VRLog.Info($"Wrist HUD: {s.Name} section '{root.name}' lifted onto the {(s.Hand == 0 ? "left" : "right")} wrist");
        }

        /// <summary>
        /// On the HUD the gadget slots sit around the big elixir ring; squeezed onto a wrist they ended up underneath it.
        /// On the wrist they form a row (gadgets, then the elixir on the right, the selected gadget drawn on top).
        /// The original positions are put back with the section.
        /// </summary>
        static void LayoutGadgets(Section s)
        {
            var hud = VRGameplay.Player != null ? VRGameplay.Player.hud : null;
            if (hud == null || hud.gadgets == null) return;
            var slots = new List<(int idx, RectTransform rt)>();
            for (int i = 0; i < hud.gadgets.Count; i++)
            {
                var icon = hud.gadgets[i] != null && hud.gadgets[i].icon != null ? hud.gadgets[i].icon.transform : null;
                if (icon == null) continue;
                var t = icon;
                while (t.parent != null && t.parent != s.Root) t = t.parent;
                var rt = t as RectTransform;
                if (rt == null || t.parent != s.Root || slots.Exists(x => x.rt == rt)) continue;
                slots.Add((i, rt));
            }
            if (slots.Count < 2) return;
            // gadgets left to right, the elixir (slot 2) last
            slots.Sort((a, b) => (a.idx == VRGadgets.ElixirSlot ? 99 : a.idx).CompareTo(b.idx == VRGadgets.ElixirSlot ? 99 : b.idx));
            float spacing = 0f;
            foreach (var (idx, rt) in slots) spacing = Mathf.Max(spacing, Mathf.Max(rt.rect.width, rt.rect.height) * Mathf.Abs(rt.localScale.x));
            spacing = Mathf.Clamp(spacing, 80f, 220f) * 1.05f;
            for (int k = 0; k < slots.Count; k++)
            {
                var rt = slots[k].rt;
                s.Moved.Add((rt, rt.anchoredPosition, rt.localScale, rt.GetSiblingIndex()));
                rt.localPosition = new Vector3((k - (slots.Count - 1) * 0.5f) * spacing, 0f, rt.localPosition.z);
                rt.SetAsLastSibling();
            }
            s.NextBounds = 0;
        }

        // per wrist: how far the sleeve / arm reaches above the watch's base (real meters, measured), and its fade
        static readonly float[] _clear = { -1f, -1f }, _nextClear = new float[2], _alpha = new float[2];
        static readonly int[] _clearBind = { -1, -1 }, _clearSamples = new int[2];
        static readonly List<Section> _stack = new List<Section>();

        /// <summary>
        /// One wrist's watch, placed like eduke32 VR's: off the controller's aim pose (11 cm back from its tip, over the
        /// wrist), read like a watch with the arm across the chest (text along the forearm, its top edge away from you),
        /// the face tilted 35 degrees toward the eyes. Raised just above Carol's sleeve. Several sections stack upward.
        /// </summary>
        static void PlaceWrist(VRRig rig, int hand)
        {
            _stack.Clear();
            foreach (var s in _all)
            {
                if (s.Hand != hand || s.Root == null || s.Canvas == null) continue;
                if (Time.unscaledTime >= s.NextBounds)
                {
                    s.NextBounds = Time.unscaledTime + 0.5f;
                    VRUiQueue.Apply(s.Root.gameObject, true);   // icons the game adds later
                    var b = s == _gadgets ? GadgetBounds(s.Root, out s.Items) : s == _health ? HealthBounds(s.Root, out s.Items) : VisibleBounds(s.Root, out s.Items);
                    s.HasContent = s.Items > 0 && b.size.x > 1f && b.size.y > 1f;
                    if (s.HasContent) s.Bounds = b;
                }
                s.Root.anchoredPosition = -(Vector2)s.Bounds.center;
                if (s.Want && s.HasContent) _stack.Add(s); else Show(s, false);
            }
            var h = rig.Hands?[hand];
            if (_stack.Count == 0 || h == null || !h.PoseValid) { foreach (var s in _stack) Show(s, false); _alpha[hand] = 0f; return; }
            _stack.Sort((a, b) => a.Order.CompareTo(b.Order));

            float scale = rig.Scale;
            var aim = rig.ToWorld(new Pose(h.AimPosition + Vector3.up * rig.FloorOffset, h.AimRotation));
            Vector3 ax = aim.rotation * Vector3.right, ay = aim.rotation * Vector3.up, az = aim.rotation * Vector3.forward;
            float side = hand == 0 ? 1f : -1f;                           // toward your body when the arm is across the chest
            Vector3 normal = (ay * Mathf.Cos(35f * Mathf.Deg2Rad) + ax * side * Mathf.Sin(35f * Mathf.Deg2Rad)).normalized;
            Vector3 along = hand == 0 ? az : -az;                          // text: toward the fingers on the left, the elbow on the right
            Vector3 up = Vector3.Cross(along, normal).normalized;         // text up: away from you
            if (Vector3.Dot(up, ax * -side) < 0f) up = -up;

            // sizes (world) and the stack's footprint
            float total = 0f, widest = 0f, gap = 0.008f * scale;
            foreach (var s in _stack)
            {
                float wm = (s.PerItem ? Mathf.Clamp(s.Items * s.WidthMeters, 0.08f, 0.22f) : s.WidthMeters) * scale;
                s.WorldW = wm; s.WorldH = wm * s.Bounds.size.y / Mathf.Max(s.Bounds.size.x, 1f);
                total += s.WorldH; widest = Mathf.Max(widest, wm);
            }
            total += gap * (_stack.Count - 1);

            Vector3 basePos = aim.position - az * 0.11f * scale;            // over the wrist
            if (_clearBind[hand] != VRBody.BindCount) { _clearBind[hand] = VRBody.BindCount; _clear[hand] = -1f; _clearSamples[hand] = 0; }
            if (_alpha[hand] > 0.5f && _clearSamples[hand] < 6 && Time.unscaledTime >= _nextClear[hand])
            {
                float c = MeasureClearance(basePos, along, normal, up, widest * 0.5f, total * 0.5f, scale);
                if (c >= 0f) { _clear[hand] = _clear[hand] < 0f ? c : Mathf.Min(_clear[hand], c); _clearSamples[hand]++; }
                _nextClear[hand] = Time.unscaledTime + 1.5f;
            }
            Vector3 centre = basePos + normal * Mathf.Max(0.035f, _clear[hand] + 0.015f) * scale;

            // visible when the face is turned toward you and you look at it
            Vector3 eye = rig.ToWorldPoint(rig.HeadLocal.position);
            Vector3 toEye = eye - centre; float dist = toEye.magnitude; toEye /= Mathf.Max(dist, 1e-4f);
            Vector3 look = rig.Origin.rotation * (rig.HeadLocal.rotation * Vector3.forward);
            float facing = Vector3.Dot(normal, toEye), gaze = Vector3.Angle(look, -toEye);
            float target = Mathf.Clamp01((facing - 0.25f) / 0.3f) * Mathf.Clamp01((55f - gaze) / 15f) * (dist < 1.0f * scale ? 1f : 0f);
            _alpha[hand] = Mathf.MoveTowards(_alpha[hand], target, Time.unscaledDeltaTime * 6f);

            var rot = Quaternion.LookRotation(-normal, up);                // the canvas shows its face against forward
            float y = total * 0.5f;
            foreach (var s in _stack)
            {
                var t = s.Canvas.transform;
                t.SetPositionAndRotation(centre + up * (y - s.WorldH * 0.5f), rot);
                t.localScale = Vector3.one * (s.WorldW / Mathf.Max(s.Bounds.size.x, 1f));
                y -= s.WorldH + gap;
                s.Alpha = _alpha[hand];
                Show(s, true);
            }
        }

        static void Show(Section s, bool want)
        {
            if (!want) s.Alpha = 0f;
            if (s.Group != null) s.Group.alpha = s.Alpha;
            bool on = want && s.Alpha > 0.01f;
            if (s.Canvas != null && s.Canvas.activeSelf != on) s.Canvas.SetActive(on);
        }

        static readonly List<SkinnedMeshRenderer> _skins = new List<SkinnedMeshRenderer>();
        static readonly List<Vector3> _verts = new List<Vector3>();
        static Mesh _bake; static int _skinsBind = -1;

        /// <summary>
        /// How far Carol's posed arm and sleeve stick out of the back of the wrist under the panel's footprint (real meters,
        /// -1 if nothing). Several samples are taken and the smallest kept: in any one pose her chest or other arm can be
        /// right under the panel too.
        /// </summary>
        static float MeasureClearance(Vector3 basePos, Vector3 along, Vector3 back, Vector3 across, float halfAlong, float halfAcross, float scale)
        {
            var p = VRGameplay.Player; if (p == null) return -1f;
            if (_skinsBind != VRBody.BindCount) { _skinsBind = VRBody.BindCount; _skins.Clear(); p.GetComponentsInChildren(false, _skins); }
            if (_bake == null) _bake = new Mesh();
            float best = -1f, reach = 0.15f * scale;
            foreach (var smr in _skins)
            {
                if (smr == null || !smr.enabled || !smr.gameObject.activeInHierarchy || smr.forceRenderingOff) continue;
                if (!smr.bounds.Intersects(new Bounds(basePos, Vector3.one * (reach * 2f + halfAlong * 2f)))) continue;
                try { smr.BakeMesh(_bake, true); } catch { continue; }
                _bake.GetVertices(_verts);
                var m = smr.transform.localToWorldMatrix;
                foreach (var lv in _verts)
                {
                    Vector3 d = m.MultiplyPoint3x4(lv) - basePos;
                    float h = Vector3.Dot(d, back);
                    if (h <= best * scale || h > reach) continue;
                    if (Mathf.Abs(Vector3.Dot(d, along)) > halfAlong || Mathf.Abs(Vector3.Dot(d, across)) > halfAcross) continue;
                    best = h / scale;
                }
            }
            return best;
        }

        /// <summary>The gadget slots' icons (with a margin): the elixir's lightning glow is far bigger than the panel.</summary>
        static Bounds GadgetBounds(RectTransform root, out int count)
        {
            count = 0;
            var hud = VRGameplay.Player != null ? VRGameplay.Player.hud : null;
            if (hud == null || hud.gadgets == null) return VisibleBounds(root, out count);
            var inv = root.worldToLocalMatrix; var corners = _corners;
            bool any = false; Vector3 min = Vector3.zero, max = Vector3.zero;
            foreach (var g in hud.gadgets)
            {
                var icon = g != null ? g.icon : null;
                if (icon == null || !icon.gameObject.activeInHierarchy) continue;
                count++;
                icon.rectTransform.GetWorldCorners(corners);
                Vector3 c = (corners[0] + corners[2]) * 0.5f;
                foreach (var w in corners)
                {
                    var l = inv.MultiplyPoint3x4(c + (w - c) * 1.6f);
                    if (!any) { min = max = l; any = true; } else { min = Vector3.Min(min, l); max = Vector3.Max(max, l); }
                }
            }
            if (!any) return VisibleBounds(root, out count);
            var b = new Bounds(); b.SetMinMax(min, max); return b;
        }

        /// <summary>Carol's face, the health bar and the HP number (the section also holds far-off decorations).</summary>
        static Bounds HealthBounds(RectTransform root, out int count)
        {
            count = 0;
            var hud = VRGameplay.Player != null ? VRGameplay.Player.hud : null;
            if (hud == null) return VisibleBounds(root, out count);
            var inv = root.worldToLocalMatrix; var corners = _corners;
            bool any = false; Vector3 min = Vector3.zero, max = Vector3.zero;
            _healthGraphics[0] = hud.CarolHealthFace; _healthGraphics[1] = hud.HpPercent; _healthGraphics[2] = hud.overHpPercent; _healthGraphics[3] = hud.HpPercentRed; _healthGraphics[4] = hud.hpText;
            foreach (Graphic g in _healthGraphics)
            {
                if (g == null || !g.gameObject.activeInHierarchy || !g.transform.IsChildOf(root)) continue;
                count++;
                g.rectTransform.GetWorldCorners(corners);
                foreach (var w in corners) { var l = inv.MultiplyPoint3x4(w); if (!any) { min = max = l; any = true; } else { min = Vector3.Min(min, l); max = Vector3.Max(max, l); } }
            }
            if (!any) return VisibleBounds(root, out count);
            var b = new Bounds(); b.SetMinMax(min, max); b.Expand(new Vector3(20f, 20f, 0f)); return b;
        }

        /// <summary>Bounds (root space) of the graphics that are actually drawn: sizes the panel to its content.</summary>
        static Bounds VisibleBounds(RectTransform root, out int count)
        {
            count = 0;
            var inv = root.worldToLocalMatrix;
            var corners = _corners;
            bool any = false; Vector3 min = Vector3.zero, max = Vector3.zero;
            root.GetComponentsInChildren(false, _graphics);
            foreach (var g in _graphics)
            {
                if (!g.enabled || g.color.a < 0.05f || g.rectTransform.rect.width < 1f) continue;
                if (g is Image img && img.sprite == null && !(g is Text)) continue;
                if (g is Text tx && string.IsNullOrEmpty(tx.text)) continue;
                bool hidden = false;
                for (var t = g.transform; t != null; t = t.parent)
                {
                    if (!t.gameObject.activeSelf || t.localScale.x < 0.01f) { hidden = true; break; }
                    if (t.TryGetComponent<CanvasGroup>(out var cg) && cg.alpha < 0.05f) { hidden = true; break; }   // faded out by the game
                    if (t == root) break;
                }
                if (hidden) continue;
                count++;
                g.rectTransform.GetWorldCorners(corners);
                foreach (var c in corners)
                {
                    var l = inv.MultiplyPoint3x4(c);
                    if (!any) { min = max = l; any = true; } else { min = Vector3.Min(min, l); max = Vector3.Max(max, l); }
                }
            }
            if (!any) return new Bounds();
            var b = new Bounds(); b.SetMinMax(min, max); return b;
        }

        static Transform _lastBig;
        static readonly Vector3[] _corners = new Vector3[4];
        static readonly Graphic[] _healthGraphics = new Graphic[5];
        static readonly List<Graphic> _graphics = new List<Graphic>();
        static readonly List<Text> _texts = new List<Text>();
        static readonly List<Text> _hints = new List<Text>();
        static float _nextHints;
        static void HighlightGadget(Hud hud)
        {
            if (_gadgets.Root == null || hud.gadgets == null) return;
            // the game shrinks the gadget slots (0.21) next to the elixir's: on the wrist every gadget icon is drawn at
            // the elixir icon's size, the selected one a bit bigger
            float elixir = 0f;
            int ei = VRGadgets.ElixirSlot;
            if (ei >= 0 && ei < hud.gadgets.Count && hud.gadgets[ei] != null && hud.gadgets[ei].icon != null)
            {
                var eh = hud.gadgets[ei].icon.transform.parent;
                if (eh != null) { if (eh.localScale != Vector3.one) eh.localScale = Vector3.one; elixir = hud.gadgets[ei].icon.transform.lossyScale.x; }
            }
            for (int i = 0; i < hud.gadgets.Count; i++)
            {
                var slot = hud.gadgets[i];
                var holder = slot != null && slot.icon != null ? slot.icon.transform.parent : null;
                if (holder == null || i == ei) continue;
                float sel = i == VRGadgets.Selected ? 1.15f : 1f;
                float rest = holder.localScale.x > 1e-4f ? slot.icon.transform.lossyScale.x / holder.localScale.x : 0f;   // everything but the holder
                var target = Vector3.one * (elixir > 0f && rest > 1e-9f ? Mathf.Clamp(elixir * sel / rest, 0.2f, 20f) : 1.8f * sel);
                if ((holder.localScale - target).sqrMagnitude > 1e-8f) holder.localScale = target;   // a write dirties the canvas
            }
            // the game's button hints under the slots ("PadUp", "Mouth"...) mean nothing in VR
            if (Time.unscaledTime < _nextHints) return;
            _nextHints = Time.unscaledTime + 1f;
            _gadgets.Root.GetComponentsInChildren(false, _texts);
            foreach (var t in _texts)
            {
                if (!t.enabled || string.IsNullOrEmpty(t.text)) continue;
                bool word = false;
                foreach (char ch in t.text) if (char.IsLetter(ch) && ch != 'x' && ch != 'X') { word = true; break; }
                if (word) { t.enabled = false; _hints.Add(t); }
            }
        }

        static void Restore(Section s)
        {
            if (s.Root != null)
            {
                // the selected gadget's enlargement (HighlightGadget) stays on the wrist
                var hud = VRGameplay.Player != null ? VRGameplay.Player.hud : null;
                if (s == _gadgets && hud != null && hud.gadgets != null)
                    foreach (var slot in hud.gadgets) if (slot != null && slot.icon != null && slot.icon.transform.parent != null) slot.icon.transform.parent.localScale = Vector3.one;
                for (int i = s.Moved.Count - 1; i >= 0; i--)
                {
                    var m = s.Moved[i];
                    if (m.rt == null) continue;
                    m.rt.anchoredPosition = m.pos; m.rt.localScale = m.scale; m.rt.SetSiblingIndex(m.sibling);
                }
                s.Moved.Clear();
                if (s == _gadgets) { foreach (var t in _hints) if (t != null) t.enabled = true; _hints.Clear(); }
                VRUiQueue.Restore(s.Root.gameObject);
                foreach (var kv in s.Layers) if (kv.Key != null) kv.Key.gameObject.layer = kv.Value;
                if (s.Parent != null)
                {
                    s.Root.SetParent(s.Parent, false);
                    s.Root.SetSiblingIndex(s.Sibling);
                    s.Root.anchorMin = s.AnchorMin; s.Root.anchorMax = s.AnchorMax;
                    s.Root.anchoredPosition = s.Pos; s.Root.localScale = s.Scale;
                    if (s.Anim != null) s.Anim.enabled = s.AnimWasEnabled;
                }
                else Object.Destroy(s.Root.gameObject);   // its HUD is gone (scene change)
            }
            s.Layers.Clear();
            s.Root = null; s.Parent = null; s.Anim = null;
            if (s.Canvas != null && s.Canvas.activeSelf) s.Canvas.SetActive(false);
        }

        public static void Release() { foreach (var sec in _all) Restore(sec); }

        /// <summary>Dev aid: renders a wrist panel head-on (orthographic, 512 px) to BepInEx/OnirismVR_debug/wrist{n}.png.</summary>
        public static string Shot(int which)
        {
            var s = _all[Mathf.Clamp(which, 0, _all.Length - 1)];
            if (s.Canvas == null || s.Root == null) return "no panel";
            bool wasActive = s.Canvas.activeSelf; float a = s.Group.alpha;
            s.Canvas.SetActive(true); s.Group.alpha = 1f;
            var go = new GameObject("OnirismVR_WristShot"); var cam = go.AddComponent<Camera>();
            var rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32);
            try
            {
                var t = s.Canvas.transform;
                float w = s.Bounds.size.x * t.lossyScale.x, h = s.Bounds.size.y * t.lossyScale.y;
                cam.orthographic = true; cam.orthographicSize = Mathf.Max(w, h) * 0.6f;
                cam.transform.SetPositionAndRotation(t.position - t.forward * 0.3f, t.rotation);
                cam.nearClipPlane = 0.001f; cam.farClipPlane = 1f;
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.2f, 0.25f, 0.3f, 1f);
                cam.cullingMask = 1 << VRManager.VRLayer; cam.targetTexture = rt; cam.enabled = false;
                cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var tex = new Texture2D(512, 512, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 512, 512), 0, 0); tex.Apply();
                RenderTexture.active = prev;
                var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug"); System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"wrist{which}.png"), tex.EncodeToPNG());
                Object.Destroy(tex);
                return $"saved ({w:F3} x {h:F3} m world)";
            }
            finally
            {
                Object.Destroy(go); rt.Release(); Object.Destroy(rt);
                s.Canvas.SetActive(wasActive); s.Group.alpha = a;
            }
        }

        static int _glanceN;
        public static string Glance(VRRig rig, int which)
        {
            var s = _all[Mathf.Clamp(which, 0, _all.Length - 1)];
            if (s.Canvas == null) return "no panel";
            var eye = rig.ToWorldPoint(rig.HeadLocal.position);
            bool act = s.Canvas.activeSelf; float a = s.Group.alpha; s.Canvas.SetActive(true); s.Group.alpha = 1f;
            var t = s.Canvas.transform; var pf = VRGameplay.Player.transform;
            var palm = VRBody.PalmBone(s.Hand); var fore = VRBody.Forearm(s.Hand);
            Vector3 L(Vector3 v) => Quaternion.Inverse(pf.rotation) * v;   // in Carol's frame: x right, y up, z forward
            string geo = palm && fore ? $"arm={L((palm.position - fore.position).normalized)} faceNormal(toward viewer)={L(-t.forward)} up={L(t.up)} right={L(t.right)} toEye={L((eye - t.position).normalized)}" : "";
            var r = $"alpha={s.Alpha:F2} {geo} " + VRStats.DumpLookAt(eye, s.Canvas.transform.position, 35f, $"glance{which}_{_glanceN++}");
            s.Canvas.SetActive(act); s.Group.alpha = a;
            return r;
        }

        public static string Describe(VRRig rig)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var s in _all)
            {
                sb.Append($"\n  {s.Name}: root={(s.Root ? s.Root.name : "-")} parent={(s.Parent ? s.Parent.name : "-")} anim={(s.Anim ? s.Anim.name : "-")} bounds={s.Bounds.center}/{s.Bounds.size} alpha={s.Alpha:F2} sleeveClear={_clear[s.Hand]:F3}x{_clearSamples[s.Hand]} items={s.Items} size={s.WorldW / Mathf.Max(VRManager.Instance.Rig.Scale, 0.01f):F3}x{s.WorldH / Mathf.Max(VRManager.Instance.Rig.Scale, 0.01f):F3}m active={(s.Canvas ? s.Canvas.activeSelf : false)}");
                if (s.Canvas) sb.Append($" pos-eye={s.Canvas.transform.position - rig.ToWorldPoint(rig.HeadLocal.position)}");
                if (s.Root) foreach (var g in s.Root.GetComponentsInChildren<Graphic>(true)) sb.Append($"\n    {g.name}({g.GetType().Name}) active={g.isActiveAndEnabled} {(g is Text tx ? "'" + tx.text + "'" : "")}");
            }
            return sb.ToString();
        }

        static void Create(Section s)
        {
            s.Canvas = new GameObject("OnirismVR_Wrist_" + s.Name);
            Object.DontDestroyOnLoad(s.Canvas);
            s.Canvas.layer = VRManager.VRLayer;
            var c = s.Canvas.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace; c.sortingOrder = 29000;
            s.Canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(400, 400);
            s.Group = s.Canvas.AddComponent<CanvasGroup>();
            s.Group.interactable = false; s.Group.blocksRaycasts = false;
            s.Canvas.SetActive(false);
        }
    }
}
