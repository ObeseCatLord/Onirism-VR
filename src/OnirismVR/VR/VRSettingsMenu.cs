using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using OnirismVR.Game;
using UnityEngine;
using UnityEngine.UI;

namespace OnirismVR.VR
{
    /// <summary>
    /// In-headset VR settings: a panel floating to the left of the pause menu / main menu. Point the laser and pull
    /// the trigger to change an option; changes apply immediately and are saved to BepInEx/config/com.onirismvr.vr.cfg.
    /// </summary>
    public static class VRSettingsMenu
    {
        class Row
        {
            public string Label;
            public Func<string> Value;
            public Action Click;
            public RectTransform Rt; public Image Bg; public Text Text;
        }

        const float PxW = 520f, RowH = 46f, Pad = 14f;
        const float WidthMeters = 0.62f;
        static GameObject _root;
        static RectTransform _panel;
        static Text _title;
        static readonly List<Row> _rows = new List<Row>();
        static bool _expanded;
        static int _hover = -1;
        static Pose _local;                       // tracking space
        public static bool Visible { get; private set; }

        static string OnOff(ConfigEntry<bool> e) => e.Value ? "On" : "Off";
        static string EffectsPreset(VRConfig c) =>
            c.AmbientOcclusion.Value == "Game" && c.Volumetrics.Value == "Game" ? "Game" : c.AmbientOcclusion.Value == "Off" && c.Volumetrics.Value == "Off" ? "Low" : "VR";
        static string Fingers()
        {
            var ht = XR.XrRuntime.Instance?.HandTracking;
            return ht != null && (ht.Active[0] || ht.Active[1]) ? "On (tracked)" : "On (from buttons)";
        }
        static bool _help;
        static GameObject _helpRoot;
        static void Flip(ConfigEntry<bool> e) => e.Value = !e.Value;
        static void Cycle(ConfigEntry<float> e, params float[] values)
        {
            int i = Array.FindIndex(values, v => Mathf.Abs(v - e.Value) < 1e-3f);
            e.Value = values[(i + 1) % values.Length];
        }

        static void CycleS(ConfigEntry<string> e, params string[] values)
        {
            int i = Array.IndexOf(values, e.Value);
            e.Value = values[(i + 1) % values.Length];
        }

        static void BuildRows()
        {
            var c = Plugin.Cfg;
            _rows.Clear();
            void Add(string label, Func<string> value, Action click) => _rows.Add(new Row { Label = label, Value = value, Click = click });
            Add("Turning", () => c.SnapTurn.Value ? $"Snap {c.SnapTurnAngle.Value:F0}°" : $"Smooth {c.SmoothTurnSpeed.Value:F0}°/s", () =>
            {
                if (!c.SnapTurn.Value && c.SmoothTurnSpeed.Value < 200f) c.SmoothTurnSpeed.Value = 220f;
                else if (!c.SnapTurn.Value) { c.SnapTurn.Value = true; c.SnapTurnAngle.Value = 30f; }
                else if (c.SnapTurnAngle.Value < 40f) c.SnapTurnAngle.Value = 45f;
                else { c.SnapTurn.Value = false; c.SmoothTurnSpeed.Value = 140f; }
            });
            Add("Move direction", () => c.HeadRelativeMovement.Value ? "Head" : "Left controller", () => Flip(c.HeadRelativeMovement));
            Add("Holsters", () => OnOff(c.Holsters), () => Flip(c.Holsters));
            Add("Real crouch = sneak/prone", () => OnOff(c.PhysicalCrouch), () => Flip(c.PhysicalCrouch));
            Add("Climbing", () => !c.HandClimbing.Value ? "Stick" : c.ClimbFling.Value ? "Hands + fling" : "Hands", () =>
            {
                if (!c.HandClimbing.Value) { c.HandClimbing.Value = true; c.ClimbFling.Value = true; }
                else if (c.ClimbFling.Value) c.ClimbFling.Value = false;
                else c.HandClimbing.Value = false;
            });
            Add("Two-handed rifles", () => OnOff(c.TwoHandedGrip), () => Flip(c.TwoHandedGrip));
            Add("Manual reload", () => OnOff(c.ManualReload), () => Flip(c.ManualReload));
            Add("Finger tracking", () => !c.FingerTracking.Value ? "Off" : Fingers(), () => Flip(c.FingerTracking));
            Add("Wrist HUD", () => OnOff(c.WristHud), () => Flip(c.WristHud));
            Add("Haptics", () => c.HapticsEnabled.Value ? $"{c.HapticStrength.Value * 100f:F0}%" : "Off", () =>
            {
                if (!c.HapticsEnabled.Value) { c.HapticsEnabled.Value = true; c.HapticStrength.Value = 0.5f; }
                else if (c.HapticStrength.Value < 0.9f) c.HapticStrength.Value = 1f;
                else if (c.HapticStrength.Value < 1.4f) c.HapticStrength.Value = 1.5f;
                else c.HapticsEnabled.Value = false;
            });
            Add("Left-handed", () => OnOff(c.LeftHanded), () => Flip(c.LeftHanded));
            Add("Cutscenes on a screen", () => OnOff(c.CutscenesOnScreen), () => Flip(c.CutscenesOnScreen));
            Add("Effects", () => EffectsPreset(c), () =>
            {
                string next = EffectsPreset(c) == "VR" ? "Low" : EffectsPreset(c) == "Low" ? "Game" : "VR";
                c.AmbientOcclusion.Value = next == "Low" ? "Off" : next;
                c.Volumetrics.Value = next == "Low" ? "Off" : next;
                // the VR preset keeps reflections the user set to VR in the config (it used to switch them off)
                c.Reflections.Value = next == "Game" ? "Game" : next == "VR" && c.Reflections.Value == "VR" ? "VR" : "Off";
                VRPerf.RefreshAO();
            });
            Add("Upscaler", () => c.Upscaler.Value + (c.Upscaler.Value != "Off" && !VRDlss.Active ? $" ({VRDlss.Status})" : ""), () =>
            {
                CycleS(c.Upscaler, "Off", "DLAA", "DLSS Quality", "DLSS Balanced", "DLSS Performance", "DLSS UltraPerformance", "FSR NativeAA", "FSR Quality", "FSR Balanced", "FSR Performance", "FSR UltraPerformance");
                VRDlss.SettingsChanged();
            });
            Add("FSR sharpening", () => c.FsrSharpness.Value < 0.01f ? "Off" : $"{c.FsrSharpness.Value * 100f:F0}%", () => Cycle(c.FsrSharpness, 0.3f, 0.6f, 0f));
            Add("DLSS model", () => c.DlssPreset.Value == 11 ? "Transformer (K)" : c.DlssPreset.Value == 10 ? "Transformer (J)" : c.DlssPreset.Value == 0 ? "Default" : "Preset " + c.DlssPreset.Value, () =>
            {
                c.DlssPreset.Value = c.DlssPreset.Value == 0 ? 11 : c.DlssPreset.Value == 11 ? 10 : 0;
                VRDlss.SettingsChanged();
            });
            Add("Foveated rendering", () =>
            {
                bool tracker = VRManager.Instance?.Xr?.EyeTrackingSupported == true;
                switch (c.FoveatedRendering.Value)
                {
                    case "Auto": return tracker ? "Auto: quad views, eye-tracked" : "Auto: off (no eye tracker)";
                    case "EyeTracked": return tracker ? "Quad views, eye-tracked" : "Quad views (no tracker: centre)";
                    case "Fixed": return "Quad views, centre";
                    case "DensityMask": return tracker ? "Density mask, eye-tracked" : "Density mask, centre";
                    default: return c.FoveatedRendering.Value;
                }
            }, () => CycleS(c.FoveatedRendering, "Auto", "EyeTracked", "Fixed", "DensityMask", "Off"));
            Add("Controls", () => _help ? "Hide" : "Show", () => { _help = !_help; if (_helpRoot != null) _helpRoot.SetActive(_help); });
            Add("Recenter + recalibrate height", () => "Stand straight, click", () => { VRGameplay.RequestRecenter(); VRManager.Instance?.UI.Recenter(); });
        }

        /// <summary>Main thread, after VRUI placed the menu panel.</summary>
        public static void Update(VRRig rig, VRUI ui, bool show)
        {
            Visible = show && rig.Tracking;
            if (!Visible) { if (_root != null && _root.activeSelf) _root.SetActive(false); _hover = -1; return; }
            if (_root == null) Create();
            if (!_root.activeSelf) { _root.SetActive(true); _expanded = false; Layout(); }

            // to the left of the menu panel, turned toward you
            var p = ui.PanelLocal;
            Vector3 left = p.rotation * Vector3.left;
            Vector3 pos = p.position + left * (ui.PanelSize.x * 0.5f + WidthMeters * 0.55f) + p.rotation * Vector3.back * 0.6f;
            Vector3 toHead = rig.HeadLocal.position - pos; toHead.y = 0;
            _local = new Pose(pos, Quaternion.LookRotation(-toHead.normalized, Vector3.up));
            var w = rig.ToWorld(_local);
            _root.transform.SetPositionAndRotation(w.position, w.rotation);
            _root.transform.localScale = Vector3.one * (WidthMeters * rig.Scale / PxW);

            // the row values (string formatting for 17 rows) refresh 4 times a second and right after a click
            if (Time.unscaledTime >= _nextRows) { _nextRows = Time.unscaledTime + 0.25f; for (int i = 0; i < _rows.Count; i++) if (_rows[i].Text != null) _rows[i].Text.text = Format(_rows[i]); }
            if (_help && _helpText != null && Time.frameCount % 30 == 0) _helpText.text = VRTutorials.ControlsReference();
            if (_help && _helpText != null && string.IsNullOrEmpty(_helpText.text)) _helpText.text = VRTutorials.ControlsReference();
        }

        static float _nextRows;

        /// <summary>Dev aid: tracking-space point of a row (-1 = title).</summary>
        public static Vector3 RowTarget(int row)
        {
            float top = _panel.sizeDelta.y * 0.5f - Pad;
            float y = top - RowH * (row + 1.5f);
            return _local.position + _local.rotation * new Vector3(0, y * WidthMeters / PxW, 0);
        }

        static string Format(Row r) => r.Value != null ? $"{r.Label}:  <b>{r.Value()}</b>" : r.Label;

        /// <summary>Laser hit test in tracking space (called by VRUI before its own panel). Returns true when the laser is
        /// on this panel; a trigger press activates the row under it.</summary>
        public static bool Pointer(Vector3 o, Vector3 d, XR.XrHandState hand, int handIdx, out Vector3 hit)
        {
            hit = default;
            if (!Visible || _root == null) return false;
            var normal = _local.rotation * Vector3.forward;
            float denom = Vector3.Dot(d, normal);
            if (denom < 1e-4f) return false;
            float t = Vector3.Dot(_local.position - o, normal) / denom;
            if (t <= 0) return false;
            hit = o + d * t;
            Vector3 lp = Quaternion.Inverse(_local.rotation) * (hit - _local.position);
            Vector2 px = new Vector2(lp.x, lp.y) * (PxW / WidthMeters);           // panel pixels, origin at centre
            Vector2 size = _panel.sizeDelta;
            if (Mathf.Abs(px.x) > size.x * 0.5f || Mathf.Abs(px.y) > size.y * 0.5f) { SetHover(-1); return false; }

            // which row (title row = toggle expand)
            float yFromTop = size.y * 0.5f - px.y;
            int row = Mathf.FloorToInt((yFromTop - Pad) / RowH) - 1;   // -1 = title
            int count = _expanded ? _rows.Count : 0;
            if (row >= count) row = -2;
            SetHover(row);
            if (hand.TriggerDown)
            {
                if (row == -1) { _expanded = !_expanded; Layout(); VRHaptics.Tick(handIdx, 0.35f); }
                else if (row >= 0) { try { _rows[row].Click(); } catch (Exception e) { VRLog.Warn("VR setting: " + e.Message); } VRHaptics.Tick(handIdx, 0.35f); _nextRows = 0f; }
            }
            return true;
        }

        static void SetHover(int row)
        {
            if (row == _hover) return;
            _hover = row;
            if (row != -2 && row >= -1) VRHaptics.Tick(VRInputBridge.WeaponHand, 0.12f);
            for (int i = 0; i < _rows.Count; i++) if (_rows[i].Bg != null) _rows[i].Bg.color = i == row ? new Color(1f, 0.78f, 0.4f, 0.55f) : new Color(1, 1, 1, 0.06f);
            if (_title != null) _title.color = row == -1 ? new Color(1f, 0.85f, 0.5f) : Color.white;
        }

        static void Layout()
        {
            foreach (var r in _rows) if (r.Rt != null) r.Rt.gameObject.SetActive(_expanded);
            int n = _expanded ? _rows.Count : 0;
            _panel.sizeDelta = new Vector2(PxW, Pad * 2 + RowH * (n + 1));
            _title.text = _expanded ? "VR Settings  ▲" : "VR Settings  ▼";
            float top = _panel.sizeDelta.y * 0.5f - Pad;
            _title.rectTransform.anchoredPosition = new Vector2(0, top - RowH * 0.5f);
            for (int i = 0; i < _rows.Count; i++) _rows[i].Rt.anchoredPosition = new Vector2(0, top - RowH * (i + 1.5f));
            _hover = -3; SetHover(-2);
        }

        static Font _font;
        static Text MakeText(Transform parent, string name, int size, TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(RectTransform)); go.layer = VRManager.VRLayer;
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = _font; t.fontSize = size; t.alignment = anchor; t.color = Color.white; t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Overflow; t.raycastTarget = false;
            t.rectTransform.sizeDelta = new Vector2(PxW - Pad * 2 - 16, RowH);
            return t;
        }

        static void Create()
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildRows();
            _root = new GameObject("OnirismVR_Settings");
            UnityEngine.Object.DontDestroyOnLoad(_root);
            _root.layer = VRManager.VRLayer;
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace; canvas.sortingOrder = 31000;
            _root.GetComponent<RectTransform>().sizeDelta = new Vector2(PxW, PxW);

            var bg = new GameObject("Panel", typeof(RectTransform)); bg.layer = VRManager.VRLayer;
            bg.transform.SetParent(_root.transform, false);
            _panel = bg.GetComponent<RectTransform>();
            var bgi = bg.AddComponent<Image>(); bgi.color = new Color(0.06f, 0.05f, 0.1f, 0.88f); bgi.raycastTarget = false;
            _title = MakeText(_panel, "Title", 30, TextAnchor.MiddleCenter);
            _title.fontStyle = FontStyle.Bold;
            foreach (var r in _rows)
            {
                var go = new GameObject("Row", typeof(RectTransform)); go.layer = VRManager.VRLayer;
                go.transform.SetParent(_panel, false);
                r.Rt = go.GetComponent<RectTransform>(); r.Rt.sizeDelta = new Vector2(PxW - Pad * 2, RowH - 6);
                r.Bg = go.AddComponent<Image>(); r.Bg.color = new Color(1, 1, 1, 0.06f); r.Bg.raycastTarget = false;
                r.Text = MakeText(r.Rt, "Text", 24, TextAnchor.MiddleLeft);
                r.Text.text = Format(r);
            }
            // controls reference, to the left of the settings
            _helpRoot = new GameObject("Controls", typeof(RectTransform)); _helpRoot.layer = VRManager.VRLayer;
            _helpRoot.transform.SetParent(_root.transform, false);
            var hrt = _helpRoot.GetComponent<RectTransform>();
            hrt.sizeDelta = new Vector2(HelpW, HelpH);
            hrt.anchoredPosition = new Vector2(-(PxW * 0.5f + 12f + HelpW * 0.5f), 0);
            var hbg = _helpRoot.AddComponent<Image>(); hbg.color = new Color(0.06f, 0.05f, 0.1f, 0.9f); hbg.raycastTarget = false;
            _helpText = MakeText(hrt, "Text", 21, TextAnchor.UpperLeft);
            _helpText.horizontalOverflow = HorizontalWrapMode.Wrap; _helpText.verticalOverflow = VerticalWrapMode.Overflow;
            _helpText.rectTransform.sizeDelta = new Vector2(HelpW - Pad * 2, HelpH - Pad * 2);
            _helpText.lineSpacing = 1.1f;
            _helpRoot.SetActive(_help);
            Layout();
            _root.SetActive(false);
        }

        const float HelpW = 860f, HelpH = 760f;
        static Text _helpText;
    }
}
