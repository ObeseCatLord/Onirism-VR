using OnirismVR.XR;
using UnityEngine;
using IT = InputManager.InputType;

namespace OnirismVR.Game
{
    /// <summary>
    /// Standing / sneaking / prone, driven by your real posture and by the right stick:
    ///   * squat down -> Carol sneaks; get really low -> she goes prone; stand back up -> she gets up again;
    ///   * right thumbstick click: tap = sneak on/off (prone: stand up; in the air: the game's dive), hold = prone / get up.
    /// Sneaking goes through the game's own SneakToggle input (so in-air dives etc. behave as designed); prone uses
    /// CarolController.ToggleProne like the game's dive landing. When the game posture is lower than your real one
    /// (button crouch while standing) the view is lowered to match Carol.
    /// </summary>
    public static class VRPosture
    {
        public const int Stand = 0, Sneak = 1, Prone = 2;
        static int _physical;                 // posture your real head height asks for
        static float _physTimer;
        static bool _downLatch, _upLatch;
        static float _lastAction;
        static float _drop;                   // real meters the view is lowered by
        public static int Physical => _physical;
        public static float ViewDrop => _drop;

        public static int Current
        {
            get
            {
                var c = VRGameplay.Carol;
                if (c == null) return Stand;
                if (c.dive != null && c.dive.isProne) return Prone;
                return c.sneak != null && c.sneak.sneaking ? Sneak : Stand;
            }
        }

        /// <summary>FrameStart, gameplay input branch. <paramref name="held"/> receives the game actions to press.</summary>
        public static void Update(XrHandState posture, bool[] held)
        {
            var m = VR.VRManager.Instance;
            var carol = VRGameplay.Carol;
            if (m == null || carol == null || !VRGameplay.PlayerMode || VRGameplay.Seated || carol.onScooter) { _physTimer = 0; return; }
            int cur = Current;

            // ---- physical posture (head height relative to your calibrated standing eye height, with hysteresis)
            float eye = VRGameplay.PlayerEyeHeight;
            if (Plugin.Cfg.PhysicalCrouch.Value && eye > 0 && m.Rig.Tracking)
            {
                float r = m.Rig.HeadLocal.position.y / eye;
                int want = _physical;
                if (_physical == Stand) { if (r < 0.72f) want = r < 0.48f ? Prone : Sneak; }
                else if (_physical == Sneak) { if (r > 0.80f) want = Stand; else if (r < 0.48f) want = Prone; }
                else { if (r > 0.80f) want = Stand; else if (r > 0.56f) want = Sneak; }
                _physTimer = want != _physical ? _physTimer + Time.unscaledDeltaTime : 0f;
                if (_physTimer > 0.22f) { _physTimer = 0; _physical = want; Request(want, cur, held); cur = want; }
            }

            // ---- posture button (right thumbstick click): tap = sneak on/off (from prone: stand up), hold = prone
            if (posture.StickClickDown) { _clickAt = Time.unscaledTime; _clickLong = false; }
            if (posture.StickClick && _clickAt >= 0 && !_clickLong && Time.unscaledTime - _clickAt > 0.45f)
            {
                _clickLong = true;
                Request(cur == Prone ? Stand : Prone, cur, held);
            }
            if (!posture.StickClick && posture.PrevStickClick && _clickAt >= 0 && !_clickLong)
            {
                if (!carol.onGround) held[(int)IT.SneakToggle] = true;    // the game turns this into a dive in the air
                else Request(cur == Stand ? Sneak : Stand, cur, held);
            }
            if (!posture.StickClick) _clickAt = -1f;

            // ---- right stick down = roll, up = dive
            float y = posture.Stick.y;
            bool down = y < -0.75f, up = y > 0.75f;
            if (down && !_downLatch) VRInputBridge.PulseRoll();
            if (up && !_upLatch) held[(int)IT.Dive] = true;
            _downLatch = down || (_downLatch && y < -0.3f);
            _upLatch = up || (_upLatch && y > 0.3f);
        }

        static float _clickAt = -1f; static bool _clickLong;
        public static float LastRequest => _lastAction;

        // ---- sneaking with a gun drawn. CarolController.Update turns sneak off every frame while a weapon is drawn
        // (flat play: sneak + aim = go prone). In VR the gun is just in your hand, so that one rule is skipped while you
        // asked to sneak; every other way out (jump, sprint, swim, dodge, standing up) still works.
        static bool _wantSneak, _inCarolUpdate;
        internal static void CarolUpdate_Pre(CarolController __instance) { if (__instance == VRGameplay.Carol) _inCarolUpdate = true; }
        internal static void CarolUpdate_Post() => _inCarolUpdate = false;
        internal static void PauseCarolUpdate(bool pause) => _inCarolUpdate = !pause;
        internal static bool ToggleSneaking_Pre(CarolController __instance, bool toggle)
        {
            if (__instance != VRGameplay.Carol || !Patches.VRActive) return true;
            if (!toggle && _inCarolUpdate && _wantSneak && __instance.weaponDrawn && __instance.sneak != null && __instance.sneak.sneaking
                && (__instance.dive == null || !__instance.dive.isProne) && (__instance.swim == null || !__instance.swim.swimming))
                return false;
            if (!toggle && !_inCarolUpdate) _wantSneak = false;   // jumped, sprinted, dodged... the game ended the sneak
            return true;
        }

        static void Request(int target, int cur, bool[] held)
        {
            var carol = VRGameplay.Carol;
            if (carol == null || target == cur || Time.unscaledTime - _lastAction < 0.2f) return;
            _lastAction = Time.unscaledTime;
            _wantSneak = target == Sneak;
            try
            {
                if (target == Prone)
                {
                    if (carol.onGround) carol.ToggleProne(true);
                }
                else if (cur == Prone)
                {
                    carol.ToggleProne(false);
                    bool sneaking = carol.sneak != null && carol.sneak.sneaking;
                    if (target == Sneak && !sneaking) carol.ToggleSneaking(true);
                    if (target == Stand && sneaking) carol.ToggleSneaking(false);
                }
                else carol.ToggleSneaking(target == Sneak);   // direct: the game's SneakToggle input means "go prone" while aiming
            }
            catch (System.Exception e) { VRLog.Warn("posture: " + e.Message); }
            if (Plugin.Cfg.DevCommands.Value) VRLog.Info($"Posture {cur} -> {target}: now prone={carol.dive?.isProne} sneaking={carol.sneak?.sneaking} weaponDrawn={carol.weaponDrawn}");
            VRHaptics.Posture(VRInputBridge.WeaponHand, target > cur);
        }

        /// <summary>AfterLateUpdate: how far to lower the view so it matches Carol's posture (real meters).</summary>
        public static void UpdateView(VR.VRRig rig)
        {
            float eye = VRGameplay.PlayerEyeHeight;
            float target = 0f;
            if (VRGameplay.PlayerMode && !VRGameplay.Seated && eye > 0)
            {
                int cur = Current;
                float wantRatio = cur == Prone ? 0.38f : cur == Sneak ? 0.74f : 1f;
                float ratio = rig.HeadLocal.position.y / eye;
                target = Mathf.Max(0f, ratio - wantRatio) * eye;
            }
            _drop = Mathf.Lerp(_drop, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 6f));
        }
    }
}
