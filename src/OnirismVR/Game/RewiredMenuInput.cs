using System;
using System.Collections.Generic;
using HarmonyLib;
using OnirismVR.XR;

namespace OnirismVR.Game
{
    /// <summary>
    /// Menus (FuseBox.Lugh, shops, dialogs) read Rewired directly by action name instead of going through
    /// InputManager. While a menu is up, VR buttons are merged into Rewired.Player's string queries:
    ///   confirm (Trigger) -> right A, cancel/back -> right B, tab/page left/right -> left/right grip,
    ///   Option 1/2 (gamepad X/Y glyphs) -> left X/Y, tab (LB/RB) -> grips, page (LT/RT) -> triggers,
    ///   horizontal/vertical/navigation -> either stick.
    /// Unknown action names are logged once (DevCommands) so the mapping can be extended.
    /// </summary>
    public static class RewiredMenuInput
    {
        static readonly HashSet<string> _seen = new HashSet<string>();

        public static void Apply(Harmony h)
        {
            var t = AccessTools.TypeByName("Rewired.Player");
            if (t == null) { Plugin.Log.LogWarning("Rewired.Player not found; controller menu navigation disabled (laser still works)"); return; }
            int n = 0;
            foreach (var m in AccessTools.GetDeclaredMethods(t))
            {
                var ps = m.GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(string)) continue;
                string post = null;
                // the game reads gameplay input through these too (InputManager.GetInput -> Player.GetButton): the kind
                // (held / down / up) is chosen here once instead of comparing the method name on every call
                if (m.ReturnType == typeof(bool) && m.Name.StartsWith("Get") && m.Name.Contains("Button"))
                    post = m.Name.Contains("Down") || m.Name.Contains("Repeating") ? nameof(ButtonDown_Post) : m.Name.Contains("Up") ? nameof(ButtonUp_Post) : nameof(ButtonHeld_Post);
                else if (m.ReturnType == typeof(float) && (m.Name == "GetAxis" || m.Name == "GetAxisRaw")) post = nameof(Axis_Post);
                if (post == null) continue;
                try { h.Patch(m, postfix: new HarmonyMethod(typeof(RewiredMenuInput), post)); n++; }
                catch (Exception e) { Plugin.Log.LogWarning($"Rewired patch {m.Name}: {e.Message}"); }
            }
            Plugin.Log.LogInfo($"Rewired menu input: {n} methods patched");
        }

        static bool Active(out XrHandState[] hands)
        {
            hands = null;
            var m = VR.VRManager.Instance;
            if (m == null || !m.Running || !m.MenuMode || !VRInputBridge.Active) return false;
            hands = m.Rig.Hands;
            return hands != null;
        }

        static void Note(string name)
        {
            if (name == null || !_seen.Add(name)) return;
            if (Plugin.Cfg.DevCommands.Value || Plugin.Cfg.DebugLogging.Value) VRLog.Info($"Rewired action queried in menu: '{name}'");
        }

        enum Kind { None, Confirm, Cancel, PrevPage, NextPage, Option1, Option2, Up, Down, Left, Right }

        static readonly Dictionary<string, Kind> _kinds = new Dictionary<string, Kind>();

        static Kind Classify(string name)
        {
            if (_kinds.TryGetValue(name, out var k)) return k;
            var s = name.ToLowerInvariant();
            if (s.StartsWith("ui - ")) s = s.Substring(5);
            k = Kind.None;
            // Lugh's actual action names (logged from the game): Trigger, Cancel, Option 1/2, Tab/Shoulder L/R, Page/Trigger L/R.
            if (s == "trigger") k = Kind.Confirm;
            else if (s == "trigger left" || s == "page left" || s == "tab left" || s == "shoulder left") k = Kind.PrevPage;
            else if (s == "trigger right" || s == "page right" || s == "tab right" || s == "shoulder right") k = Kind.NextPage;
            else if (s == "option 1") k = Kind.Option1;
            else if (s == "option 2") k = Kind.Option2;
            else if (s == "register") k = Kind.None;
            else if (s.Contains("cancel") || s.Contains("back") || s == "menu exit") k = Kind.Cancel;
            else if (s.Contains("submit") || s.Contains("confirm") || s.Contains("accept") || s == "select" || s.Contains("register")) k = Kind.Confirm;
            else if ((s.Contains("tab") || s.Contains("page")) && s.Contains("left")) k = Kind.PrevPage;
            else if ((s.Contains("tab") || s.Contains("page")) && s.Contains("right")) k = Kind.NextPage;
            else if (s.EndsWith(" up") || s == "up" || s.Contains("navigate up") || s.Contains("ui up")) k = Kind.Up;
            else if (s.EndsWith(" down") || s == "down" || s.Contains("navigate down") || s.Contains("ui down")) k = Kind.Down;
            else if (s.EndsWith(" left") || s == "left") k = Kind.Left;
            else if (s.EndsWith(" right") || s == "right") k = Kind.Right;
            _kinds[name] = k;
            return k;
        }

        static bool IsTrigger(string action) { var a = action.ToLowerInvariant(); return a.Contains("page") || a.Contains("trigger"); }

        static UnityEngine.Vector2 Stick(XrHandState[] h)
        {
            var a = h[0].Stick; var b = h[1].Stick;
            return a.sqrMagnitude >= b.sqrMagnitude ? a : b;
        }

        internal static void ButtonHeld_Post(string __0, ref bool __result) { if (!__result && VR.VRManager.MenuInput) Button(__0, ref __result, false, false); }
        internal static void ButtonDown_Post(string __0, ref bool __result) { if (!__result && VR.VRManager.MenuInput) Button(__0, ref __result, true, false); }
        internal static void ButtonUp_Post(string __0, ref bool __result) { if (!__result && VR.VRManager.MenuInput) Button(__0, ref __result, false, true); }

        static void Button(string __0, ref bool __result, bool down, bool up)
        {
            if (!Active(out var h)) return;
            Note(__0);
            var k = Classify(__0);
            if (k == Kind.None) return;
            int wh = VRInputBridge.WeaponHand, mh = VRInputBridge.MoveHand;
            var st = Stick(h);
            switch (k)
            {
                case Kind.Confirm:
                {
                    // A confirms the selected item; the trigger clicks where the laser points (Lugh's mouse module).
                    bool laser = LughMouseInput.Active;
                    __result = down ? (h[wh].PrimaryDown || (laser && h[wh].TriggerDown))
                             : up ? ((!h[wh].Primary && h[wh].PrevPrimary) || (laser && h[wh].TriggerUp))
                             : (h[wh].Primary || (laser && h[wh].Trigger > 0.5f));
                    break;
                }
                case Kind.Cancel:
                    if (LughMouseInput.SuppressCancel) break;   // B already pressed the screen's Back button
                    __result = down ? h[wh].SecondaryDown : up ? (!h[wh].Secondary && h[wh].PrevSecondary) : h[wh].Secondary; break;
                // The game shows gamepad glyphs; gamepad X/Y sit on the left like Touch's X/Y: map them there.
                case Kind.Option1: __result = down ? h[mh].PrimaryDown : up ? (!h[mh].Primary && h[mh].PrevPrimary) : h[mh].Primary; break;
                case Kind.Option2: __result = down ? h[mh].SecondaryDown : up ? (!h[mh].Secondary && h[mh].PrevSecondary) : h[mh].Secondary; break;
                // LB/RB (tabs) = grips, LT/RT (pages) = triggers (the right trigger only when it isn't clicking with the laser)
                case Kind.PrevPage: __result = IsTrigger(__0) ? (down ? h[mh].TriggerDown : !up && h[mh].TriggerHeld) : (down ? h[mh].GripDown : !up && h[mh].GripHeld); break;
                case Kind.NextPage:
                    __result = IsTrigger(__0) ? (!LughMouseInput.Active && (down ? h[wh].TriggerDown : !up && h[wh].TriggerHeld))
                                              : (down ? h[wh].GripDown : !up && h[wh].GripHeld); break;
                case Kind.Up: __result = !up && Edge(0, st.y > 0.6f, down); break;
                case Kind.Down: __result = !up && Edge(1, st.y < -0.6f, down); break;
                case Kind.Left: __result = !up && Edge(2, st.x < -0.6f, down); break;
                case Kind.Right: __result = !up && Edge(3, st.x > 0.6f, down); break;
            }
        }

        // Stick-as-dpad with key-repeat style edges.
        static readonly bool[] _dirPrev = new bool[4];
        static readonly int[] _dirFrame = new int[4];
        static readonly bool[] _dirDownThisFrame = new bool[4];
        static readonly float[] _dirRepeatAt = new float[4];
        static bool Edge(int i, bool held, bool wantDown)
        {
            int f = UnityEngine.Time.frameCount;
            if (_dirFrame[i] != f)
            {
                _dirFrame[i] = f;
                float now = UnityEngine.Time.unscaledTime;
                bool d = held && (!_dirPrev[i] || now >= _dirRepeatAt[i]);
                if (d) _dirRepeatAt[i] = now + (_dirPrev[i] ? 0.12f : 0.4f);
                _dirDownThisFrame[i] = d;
                _dirPrev[i] = held;
            }
            return wantDown ? _dirDownThisFrame[i] : held;
        }

        static void Axis_Post(string __0, ref float __result)
        {
            if (!Active(out var h)) return;
            Note(__0);
            var s = __0.ToLowerInvariant();
            var st = Stick(h);
            float v = 0;
            if (s.Contains("horizontal") || s.EndsWith(" x") || s.Contains("navigate x")) v = st.x;
            else if (s.Contains("vertical") || s.EndsWith(" y") || s.Contains("navigate y")) v = st.y;
            else return;
            if (UnityEngine.Mathf.Abs(v) > UnityEngine.Mathf.Abs(__result)) __result = v;
        }
    }
}
