using System;
using HarmonyLib;
using UnityEngine;

namespace OnirismVR.Game
{
    /// <summary>
    /// Onirism's menus (FuseBox.Lugh) run their own mouse module, reading the pointer through their input source.
    /// While a menu is shown in VR, the controller laser becomes that mouse: its position is where the laser hits
    /// the UI panel (in UI-texture pixels, the space Lugh's raycasters use), the right trigger is the click
    /// (RewiredMenuInput maps it onto Lugh's "Trigger" action) and the pointing hand's stick scrolls.
    /// </summary>
    public static class LughMouseInput
    {
        public static void Apply(Harmony h)
        {
            int n = 0;
            foreach (var tn in new[] { "FuseBox.Lugh.LughRewiredInputSource", "FuseBox.Lugh.LughLegacyInputSource" })
            {
                var t = AccessTools.TypeByName(tn);
                if (t == null) continue;
                n += P(h, t, "mousePresent", nameof(Present_Post));
                n += P(h, t, "mousePosition", nameof(Position_Post));
                n += P(h, t, "mouseScrollDelta", nameof(Scroll_Post));
            }
            // The keyboard/mouse module reads buttons from the legacy Unity-input source under remapped names: answer
            // its Lugh-level actions (Trigger = click/confirm, Cancel, ...) with the same VR mapping as Rewired.
            var legacy = AccessTools.TypeByName("FuseBox.Lugh.LughLegacyInputSource");
            foreach (var mn in new[] { "GetGamepadButtonDown", "GetGamepadButton", "GetGamepadButtonUp" })
            {
                var m = legacy != null ? AccessTools.Method(legacy, mn, new[] { typeof(string) }) : null;
                if (m == null) continue;
                string post = mn.EndsWith("Down") ? nameof(RewiredMenuInput.ButtonDown_Post) : mn.EndsWith("Up") ? nameof(RewiredMenuInput.ButtonUp_Post) : nameof(RewiredMenuInput.ButtonHeld_Post);
                try { h.Patch(m, postfix: new HarmonyMethod(typeof(RewiredMenuInput), post)); n++; }
                catch (Exception e) { Plugin.Log.LogWarning($"Lugh legacy patch {mn}: {e.Message}"); }
                if (Plugin.Cfg.DevCommands.Value) h.Patch(m, postfix: new HarmonyMethod(typeof(LughMouseInput), nameof(LughButton_Post)));
            }

            // While the laser is on the panel, the "mouse" (laser) owns the menu: the gamepad module must not take over
            // when the trigger fires Lugh's Trigger action (it would activate its own focused item, not the pointed one).
            var gm = AccessTools.TypeByName("FuseBox.Lugh.LughGamepadModule");
            var mm = AccessTools.TypeByName("FuseBox.Lugh.LughMouseModule");
            n += PM(h, gm, "IsRequested", nameof(GamepadRequested_Post));
            n += PM(h, mm, "IsRequested", nameof(MouseRequested_Post));
            n += PM(h, mm, "IsCancelled", nameof(MouseCancelled_Post));
            // Lugh presses whatever is focused; make sure that's the control under the laser (its own hover refocus
            // only runs on pointer motion, so focus can be stale e.g. right after a screen changes).
            var proc = mm != null ? AccessTools.Method(mm, "Process") : null;
            var ies = AccessTools.TypeByName("FuseBox.Lugh.ILughEventSystem");
            _getFocus = ies != null ? AccessTools.PropertyGetter(ies, "focus") : null;
            _focus = ies != null ? AccessTools.Method(ies, "Focus") : null;
            // Keep a click on one control even if an overlay (e.g. the keyboard-hint label that appears on a button in
            // mouse mode) becomes the topmost hit between press and release: Lugh would otherwise cancel the click.
            var lesType = AccessTools.TypeByName("FuseBox.Lugh.LughEventSystem");
            var targetM = lesType != null ? AccessTools.PropertyGetter(lesType, "target") : null;
            if (targetM != null)
                try { h.Patch(targetM, postfix: new HarmonyMethod(typeof(LughMouseInput), nameof(Target_Post))); n++; }
                catch (Exception e) { Plugin.Log.LogWarning("Lugh target patch: " + e.Message); }
            if (proc != null && _getFocus != null && _focus != null)
            {
                try { h.Patch(proc, prefix: new HarmonyMethod(typeof(LughMouseInput), nameof(MouseProcess_Pre))); n++; }
                catch (Exception e) { Plugin.Log.LogWarning("Lugh focus patch: " + e.Message); }
            }
            Plugin.Log.LogInfo($"Lugh mouse bridge: {n} methods patched");
            if (Plugin.Cfg.DevCommands.Value)
            {
                var src = AccessTools.TypeByName("FuseBox.Lugh.LughRewiredInputSource");
                foreach (var mn in new[] { "GetGamepadButtonDown", "GetGamepadButton", "GetGamepadButtonUp" })
                {
                    var m = src != null ? AccessTools.Method(src, mn, new[] { typeof(string) }) : null;
                    if (m != null) h.Patch(m, postfix: new HarmonyMethod(typeof(LughMouseInput), nameof(LughButton_Post)));
                }
                var es = AccessTools.TypeByName("FuseBox.Lugh.LughEventSystem");
                foreach (var m in es != null ? AccessTools.GetDeclaredMethods(es) : new System.Collections.Generic.List<System.Reflection.MethodInfo>())
                    if (m.Name == "SwitchModule" || m.Name == "Activate" || m.Name == "Focus" || m.Name == "Deactivate" || m.Name == "Trigger")
                        try { h.Patch(m, postfix: new HarmonyMethod(typeof(LughMouseInput), nameof(Module_Post))); } catch { }
            }
        }

        static int P(Harmony h, Type t, string prop, string post)
        {
            var g = AccessTools.PropertyGetter(t, prop);
            if (g == null || g.IsAbstract) return 0;
            try { h.Patch(g, postfix: new HarmonyMethod(typeof(LughMouseInput), post)); return 1; }
            catch (Exception e) { Plugin.Log.LogWarning($"Lugh patch {t.Name}.{prop}: {e.Message}"); return 0; }
        }

        static int PM(Harmony h, Type t, string method, string post)
        {
            var m = t != null ? AccessTools.Method(t, method) : null;
            if (m == null) return 0;
            try { h.Patch(m, postfix: new HarmonyMethod(typeof(LughMouseInput), post)); return 1; }
            catch (Exception e) { Plugin.Log.LogWarning($"Lugh patch {t.Name}.{method}: {e.Message}"); return 0; }
        }

        // Laser over a control: the mouse module clicks it. Laser on empty panel space: the trigger acts as the gamepad
        // confirm (title screen "press any key", or the focused item).
        static bool OverControl => Active && VR.VRManager.Instance.UI.PointerOverLughControl;
        // ---- B = back, everywhere: if the game's own Cancel didn't change the screen, press its visible Back button.
        // ---- B = back: press the screen's visible Back button immediately (and hold back the game's own Cancel for
        // that press, so there's never a double back). Without a Back button, Cancel goes to the game as usual.
        public static bool SuppressCancel;
        static System.Type _lughButtonType; static System.Reflection.MethodInfo _trigger;

        // ---- hints: the laser counts as a controller, so menus show the gamepad glyphs (A confirm, B back...)
        static System.Type _mouseT, _padT; static System.Reflection.FieldInfo _mouseScheme, _padScheme;
        static readonly System.Collections.Generic.Dictionary<UnityEngine.Object, object> _origScheme = new System.Collections.Generic.Dictionary<UnityEngine.Object, object>();
        static float _nextSchemeSync;

        static void SyncSchemes(bool vr)
        {
            if (_mouseT == null)
            {
                _mouseT = AccessTools.TypeByName("FuseBox.Lugh.LughMouseModule"); _padT = AccessTools.TypeByName("FuseBox.Lugh.LughGamepadModule");
                _mouseScheme = _mouseT != null ? AccessTools.Field(_mouseT, "controlScheme") : null;
                _padScheme = _padT != null ? AccessTools.Field(_padT, "controlScheme") : null;
            }
            if (_mouseScheme == null || _padScheme == null) return;
            object pad = null;
            foreach (var g in UnityEngine.Object.FindObjectsByType(_padT, FindObjectsInactive.Include, FindObjectsSortMode.None)) { pad = _padScheme.GetValue(g); break; }
            foreach (var m in UnityEngine.Object.FindObjectsByType(_mouseT, FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!_origScheme.ContainsKey(m)) _origScheme[m] = _mouseScheme.GetValue(m);
                _mouseScheme.SetValue(m, vr && pad != null ? pad : _origScheme[m]);
            }
        }

        static bool _schemesRunning, _schemesMenu;
        public static void Tick()
        {
            var m = VR.VRManager.Instance;
            // the scan walks every object (inactive ones too): when VR starts or stops, on entering a menu and once a second
            // while one is up, not all through gameplay where no Lugh screen is shown
            bool running = m != null && m.Running, menu = running && m.MenuMode;
            if (running != _schemesRunning || (menu && (!_schemesMenu || Time.unscaledTime >= _nextSchemeSync)))
            {
                _schemesRunning = running;
                _nextSchemeSync = Time.unscaledTime + 1f;
                try { SyncSchemes(running); } catch (Exception e) { VRLog.Warn("Lugh scheme: " + e.Message); }
            }
            _schemesMenu = menu;
            var h = m != null ? m.Rig.Hands?[VRInputBridge.WeaponHand] : null;
            if (h == null || !h.Secondary) SuppressCancel = false;
            if (m == null || !m.Running || !m.MenuMode || h == null || !h.SecondaryDown) return;
            if (GameManager.manager != null && GameManager.manager.isInCutscene) return;   // B skips the cutscene instead
            var back = FindBack();
            if (back == null) return;
            SuppressCancel = true;
            try { _trigger.Invoke(back, null); VRLog.Info("B: pressed " + back.name); VRHaptics.Tick(VRInputBridge.WeaponHand, 0.3f); }
            catch (Exception e) { VRLog.Warn("B back: " + (e.InnerException?.Message ?? e.Message)); }
        }

        /// <summary>The visible Back button of the topmost screen (highest canvas order, latest in hierarchy).</summary>
        static Component FindBack()
        {
            if (_lughButtonType == null) { _lughButtonType = AccessTools.TypeByName("FuseBox.Lugh.LughButton"); _trigger = _lughButtonType != null ? AccessTools.Method(_lughButtonType, "Trigger") : null; }
            if (_lughButtonType == null || _trigger == null) return null;
            Component best = null; int bestOrder = int.MinValue;
            Component resume = null; int resumeOrder = int.MinValue;
            foreach (Component c in UnityEngine.Object.FindObjectsByType(_lughButtonType, FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID))
            {
                var n = c.name.ToLowerInvariant();
                bool isBack = n.EndsWith(" back") || n == "back" || n.EndsWith("- back") || n.Contains("[btn] back");
                bool isResume = n.Contains("continue") || n.Contains("resume");   // pause menu: "Back to game"
                if (!isBack && !isResume) continue;
                var cg = c.GetComponentInParent<CanvasGroup>();
                if (cg != null && (cg.alpha < 0.05f || !cg.interactable)) continue;
                var canvas = c.GetComponentInParent<Canvas>();
                int order = canvas != null ? canvas.sortingOrder * 10000 + c.transform.GetSiblingIndex() : 0;
                if (isBack) { if (order >= bestOrder) { bestOrder = order; best = c; } }
                else if (order >= resumeOrder) { resumeOrder = order; resume = c; }
            }
            return best != null ? best : resume;
        }

        static GameObject _pressedControl; static int _releaseFrames;

        /// <summary>Lugh's pointer target must be the control under the laser (press uses focus, release checks the
        /// target's handler): overlays inside a control's area, like the keyboard-hint label shown on buttons in mouse
        /// mode, are resolved to that control.</summary>
        static void Target_Post(ref GameObject __result)
        {
            if (!Active) return;
            var candidate = _pressedControl != null ? _pressedControl : (OverControl ? VR.VRManager.Instance.UI.PointerControl : null);
            if (candidate == null || __result == candidate) return;
            var ui = VR.VRManager.Instance.UI;
            var crt = candidate.transform as RectTransform;
            bool inside = (__result != null && __result.transform.IsChildOf(candidate.transform))
                          || (crt != null && RectTransformUtility.RectangleContainsScreenPoint(crt, ui.PointerScreen, ui.UiCamera));
            if (inside) __result = candidate;
        }

        static System.Reflection.MethodInfo _getFocus, _focus;
        static void MouseProcess_Pre(object __instance, object system)
        {
            // track the control a VR trigger press started on (kept one extra frame for the release)
            var hh = VR.VRManager.Instance?.Rig.Hands?[VRInputBridge.WeaponHand];
            if (hh != null)
            {
                if (hh.TriggerDown && OverControl) { _pressedControl = VR.VRManager.Instance.UI.PointerControl; _releaseFrames = 2; }
                else if (hh.Trigger < 0.5f && _pressedControl != null && --_releaseFrames < 0) _pressedControl = null;
            }
            if (_pressedControl != null && system != null)
            {
                try { if (_getFocus.Invoke(system, null) as GameObject != _pressedControl) _focus.Invoke(system, new object[] { __instance, _pressedControl }); } catch { }
                return;
            }
            if (!OverControl || system == null) return;
            var ctl = VR.VRManager.Instance.UI.PointerControl;
            if (ctl == null) return;
            try
            {
                var cur = _getFocus.Invoke(system, null) as GameObject;
                if (cur != ctl) _focus.Invoke(system, new object[] { __instance, ctl });
            }
            catch (Exception e) { VRLog.Warn("Lugh focus: " + (e.InnerException?.Message ?? e.Message)); }
        }

        static void GamepadRequested_Post(ref bool __result) { if (OverControl) __result = false; }
        static void MouseRequested_Post(ref bool __result) { if (OverControl) __result = true; }
        static void MouseCancelled_Post(ref bool __result) { if (Active) __result = false; }

        /// <summary>Laser is on the menu panel right now.</summary>
        public static bool Active
        {
            get
            {
                var m = VR.VRManager.Instance;
                return m != null && m.Running && m.MenuMode && m.UI.PointerOnPanel;
            }
        }

        static readonly System.Collections.Generic.HashSet<string> _seen = new System.Collections.Generic.HashSet<string>();
        static void LughButton_Post(string __0, bool __result, System.Reflection.MethodBase __originalMethod)
        {
            if (__0 != null && _seen.Add(__0)) VRLog.Info($"Lugh action queried: '{__0}'");
            if (__result && Plugin.Cfg.DebugLogging.Value) VRLog.Info($"Lugh {__originalMethod.Name}('{__0}') = true");
        }
        static void Module_Post(System.Reflection.MethodBase __originalMethod, object[] __args)
        { if (Plugin.Cfg.DebugLogging.Value) VRLog.Info($"Lugh module change: {__originalMethod.Name}({string.Join(",", Array.ConvertAll(__args, a => a?.ToString() ?? "null"))})"); }

        static void Present_Post(ref bool __result) { if (Active) __result = true; }
        static void Position_Post(ref Vector2 __result) { if (Active) __result = VR.VRManager.Instance.UI.PointerScreen; }

        static void Scroll_Post(ref Vector2 __result)
        {
            if (!Active) return;
            var h = VR.VRManager.Instance.Rig.Hands?[VRInputBridge.WeaponHand];
            if (h != null && Mathf.Abs(h.Stick.y) > 0.3f) __result = new Vector2(0, h.Stick.y * 0.35f);
        }
    }
}
