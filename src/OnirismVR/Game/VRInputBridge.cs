using OnirismVR.XR;
using UnityEngine;
using IT = InputManager.InputType;

namespace OnirismVR.Game
{
    /// <summary>
    /// Translates VR controller state into the game's InputManager.InputType actions. The Harmony patches on
    /// InputManager.GetAxis/GetInput/GetInputDown/GetInputUp merge these values into what the game reads.
    ///
    /// Default (right-handed; Comfort.LeftHanded mirrors the sticks):
    ///   Left stick        move                       Left stick click   sprint
    ///   Right stick X     smooth turn                Right stick down/up  slide (dodge) / dive
    ///   Right stick click tap: sneak on/off, hold: prone / get up      Right A   jump / skip dialogue
    ///   Left A/X          interact / pick up / enter+exit vehicles
    ///   B or Y (hold)     the game's weapon selector, in that hand (stick L/R picks, up/down cycles gadgets)
    ///   Right B (tap)     slide / dash               Left B/Y (tap)     next gadget
    ///   Right trackpad press (Index)  map
    ///   Trigger           of the hand holding the gun/umbrella: fire / charge; the other hand's trigger: use gadget
    ///                     (gun + umbrella in both hands: firing puts the umbrella away)
    ///   Grip in a holster draw/stow: left hip, right hip, right shoulder = guns 1-3, back left = umbrella
    ///   Grip elsewhere    left: slide / dodge (near the held gun's front: two-handed hold), right: climb/grab
    ///   Menu              pause (hold 1.5 s: recenter + recalibrate height)
    ///   Real crouch       sneak, very low = prone
    ///   Menus             laser + trigger click, A confirm, B back; cutscenes: B (or Y) skips
    ///   Vehicles          see VRVehicles (grips steer, triggers drive, A fires, B lights)
    /// </summary>
    public static class VRInputBridge
    {
        const int N = 64;
        public static readonly float[] Axis = new float[N];
        public static readonly bool[] Held = new bool[N];
        public static readonly bool[] Down = new bool[N];
        public static readonly bool[] Up = new bool[N];
        static readonly bool[] _prevHeld = new bool[N];

        // Down lasts one frame, but vehicles read presses in FixedUpdate (50 a second): above 50 fps many frames have no
        // physics step and the press would be lost. This keeps it until a step has run.
        static readonly bool[] _stepDown = new bool[N];
        static readonly float[] _stepDownAt = new float[N];
        static float _lastFixedTime;

        /// <summary>A press as physics steps see it: true until one step has run (or 0.1 s passed, e.g. paused).</summary>
        public static bool DownForStep(int input) => _stepDown[input];

        static void UpdateStepPresses()
        {
            bool stepped = Time.fixedTime != _lastFixedTime;
            _lastFixedTime = Time.fixedTime;
            for (int i = 0; i < N; i++)
            {
                if (Down[i]) { _stepDown[i] = true; _stepDownAt[i] = Time.unscaledTime; }
                else if (stepped || Time.unscaledTime - _stepDownAt[i] > 0.1f) _stepDown[i] = false;
            }
        }

        public static bool Active;              // VR session focused and bridge enabled
        public static bool SuppressGameplay;    // e.g. weapon wheel or menu pointer open
        public static int LocalPlayerNumber;
        public static bool StickTurnConsumed;
        public static int MoveHand => Plugin.Cfg.LeftHanded.Value ? 1 : 0;
        public static int WeaponHand => Plugin.Cfg.LeftHanded.Value ? 0 : 1;

        public static bool GuardHeld { get; private set; }
        static float _guardTime;
        static int _guardHand = -1;

        static void UpdateGuard(XrHandState hand, int index)
        {
            // The shaft follows the grip pitched up 15 degrees. Compare in tracking space
            // so snap turns and recentering cannot change the gesture.
            var rig = VR.VRManager.Instance.Rig;
            Vector3 right = Vector3.Cross(Vector3.up, rig.HeadLocal.rotation * Vector3.forward).normalized;
            Vector3 shaft = hand.GripRotation * (Quaternion.Euler(-15f, 0, 0) * Vector3.forward);
            float sideways = Mathf.Abs(Vector3.Dot(right, shaft));
            if (_guardHand != index || sideways < 0.76f) _guardTime = 0f;
            _guardHand = index;
            if (sideways >= 0.87f) _guardTime += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            else if (_guardTime < 0.12f) _guardTime = 0f;
            GuardHeld = _guardTime >= 0.12f;
        }

        public static void Clear()
        {
            Active = GuardHeld = false;
            _guardTime = _chargeT = _dashUntil = _rollQueuedUntil = 0f;
            System.Array.Clear(_pulseUntil, 0, N);
            for (int i = 0; i < N; i++) { Axis[i] = 0; Held[i] = Down[i] = Up[i] = _stepDown[i] = false; }
        }

        public static void Update(XrHandState[] hands, bool focused)
        {
            for (int i = 0; i < N; i++) { _prevHeld[i] = Held[i]; Held[i] = false; Axis[i] = 0; }
            Active = focused && hands != null;
            GuardHeld = false;
            bool menu = VR.VRManager.Instance != null && VR.VRManager.Instance.MenuMode;
            bool cutscene = GameManager.manager != null && GameManager.manager.isInCutscene;
            bool charging = false;
            bool guarding = false;
            if (Active)
            {
                var mv = hands[MoveHand]; var wp = hands[WeaponHand];
                Vector2 move = Deadzone(mv.Stick, 0.15f);
                Axis[(int)IT.AxisX] = move.x;
                Axis[(int)IT.AxisY] = move.y;
                // Touch-style controllers have one menu button (left), in either handedness: a tap pauses, a hold released
                // within 0.6-1.5 s opens the map (a tick at 0.6 s), held longer it recenters (VRGameplay). Otherwise the
                // move hand's menu button pauses and the weapon hand's opens the map.
                bool singleMenu = VR.VRManager.Instance != null && VR.VRManager.Instance.Xr?.Input != null && VR.VRManager.Instance.Xr.Input.SingleMenuButton;
                bool menuBtn = hands[0].Menu || hands[1].Menu;
                if (singleMenu)
                {
                    float now = Time.unscaledTime;
                    if (menuBtn && !_menuWasDown) { _menuDownAt = now; _menuMapSent = false; }
                    float held = now - _menuDownAt;
                    if (menuBtn && !_menuMapSent && held > 0.6f) { _menuMapSent = true; VRHaptics.Tick(0, 0.25f); }   // map armed
                    bool released = !menuBtn && _menuWasDown;
                    bool tapped = released && held <= 0.6f;
                    if (released && held > 0.6f && held < 1.5f && !menu) PulseInput(IT.Map);
                    _menuWasDown = menuBtn;
                    if (tapped) { PulseInput(IT.Menu); PulseInput(IT.Start); }
                }
                else { Set(IT.Menu, mv.Menu); Set(IT.Start, mv.Menu); }
                if (!menu) Set(IT.PerformAction, mv.Primary);   // in menus the same button is the menu's Option 1

                if (cutscene || (menu && VRVehicles.Current != VRVehicles.Mode.None &&
                    !(MapUIController.controller != null && MapUIController.controller.mapToggled)))
                    Axis[(int)IT.AxisX] = Axis[(int)IT.AxisY] = 0f;
                // the new-game intro is a timed scene, not a cutscene: B / Y on either hand ends it
                if (VRIntroSkip.Running && (mv.SecondaryDown || wp.SecondaryDown || mv.MenuDown)) VRIntroSkip.Requested = true;
                UpdateSecondaryGestures(hands, menu || cutscene || VRVehicles.Driving || VRVehicles.Current != VRVehicles.Mode.None);
                if (cutscene)
                {
                    // Skip: B / Y on either controller (the game skips on Cancel release); A advances dialogue.
                    Set(IT.Cancel, mv.Secondary || wp.Secondary);
                    Set(IT.DialogueTextSkip, mv.Primary || wp.Primary);
                    _climbGrip = false;
                }
                else if (menu)
                {
                    // Menus/pause/shops/map: only menu-safe actions. Right B goes back, right A confirms (Lugh, see
                    // RewiredMenuInput), laser + trigger clicks (VRUI). B closes the map.
                    bool mapOpen = MapUIController.controller != null && MapUIController.controller.mapToggled;
                    if (mapOpen)
                    {
                        Set(IT.Map, wp.Secondary || mv.Secondary || wp.Menu);
                        Axis[(int)IT.CycleWeaponAxis] = Deadzone(wp.Stick, 0.2f).y;
                    }
                    else Set(IT.Cancel, wp.Secondary && !LughMouseInput.SuppressCancel);
                    Set(IT.DialogueTextSkip, wp.Primary);
                    _climbGrip = false;
                }
                else if (VRVehicles.Current == VRVehicles.Mode.Mech || VRVehicles.Current == VRVehicles.Mode.Turret || VRVehicles.Current == VRVehicles.Mode.Mount)
                {
                    // Keep stick locomotion independent of aim. A grabbed gun follows the gripping hand.
                    Set(IT.Fire, hands[VRVehicles.GunHand].TriggerHeld);
                    Set(IT.WeaponToggle, hands[1 - VRVehicles.GunHand].TriggerHeld);
                    Set(IT.Jump, wp.Primary || TwinControls.Jump);
                    Set(IT.Zoom, wp.Secondary);
                    Set(IT.Sprint, mv.StickClick);
                    VRVehicles.PressExtras(hands, Held);
                    _climbGrip = false;
                }
                else if (VRVehicles.Driving)
                {
                    Set(IT.Sprint, mv.StickClick);
                    // Grips steer and triggers drive: A fires turrets / vehicle weapons, B toggles lights.
                    Set(IT.Fire, wp.Primary);
                    Set(IT.Zoom, wp.Secondary);
                    VRVehicles.PressExtras(hands, Held);
                    _climbGrip = false;
                }
                else if (!SuppressGameplay)
                {
                    if (Tap[WeaponHand]) PulseRoll();                                     // slide / dash
                    if (wp.MenuDown && !singleMenu) { PulseInput(IT.Map); VRHaptics.Tick(WeaponHand, 0.25f); }   // Index: right trackpad press
                    if (Tap[MoveHand]) VRGadgets.Cycle(1);   // the game has no gadget cycling: VR keeps its own selection
                    Set(IT.Sprint, mv.StickClick);
                    Set(IT.PickUp, mv.Primary);
                    // triggers: the hand holding the gun/umbrella fires or charges, the other one uses gadgets
                    int ih = VRWeapons.HoldingItem ? VRWeapons.HeldHand : WeaponHand;
                    var item = hands[ih]; var free = hands[1 - ih];
                    // gadgets: grip at the chest pouch or the free hand's trigger takes the selected one, letting go throws it
                    VRGadgets.Update(hands, Held, ih, VRWeapons.Zone[0] == VRWeapons.ZoneGadget && !VRGunExtras.NearForegrip[0] && VRGunExtras.MagHand != 0,
                        VRWeapons.Zone[1] == VRWeapons.ZoneGadget && !VRGunExtras.NearForegrip[1] && VRGunExtras.MagHand != 1);
                    bool umbrella = VRGameplay.UmbrellaOut;
                    bool empty = VRGunExtras.EmptyNeedsReload;
                    if (empty && item.TriggerDown) VRGunExtras.DryFire(ih);
                    // gun in one hand, umbrella in the other: starting to fire puts the umbrella away
                    if (VRWeapons.Dual && item.TriggerDown && !empty) VRWeapons.DropOffhandUmbrella(VRGameplay.Inv);
                    Set(IT.Fire, item.TriggerHeld && !umbrella && !empty);
                    // the umbrella's trigger charges it (the game has no umbrella attacks while a gun is drawn: swings still hit)
                    charging = umbrella && item.TriggerHeld;
                    if (charging) _chargeT += Time.unscaledDeltaTime;
                    guarding = umbrella && item.PoseValid && !item.TriggerHeld && _chargeT == 0f &&
                        VRGameplay.PlayerMode && !VRClimb.Active && VRVehicles.Current == VRVehicles.Mode.None &&
                        move == Vector2.zero && Time.unscaledTime >= _dashUntil;
                    if (guarding) UpdateGuard(item, ih);
                    Set(IT.Melee, umbrella && item.TriggerHeld && (Plugin.Cfg.TriggerMeleeCombo.Value || _chargeT > 0.3f));
                    bool climbing = VRClimb.Active && Plugin.Cfg.HandClimbing.Value;
                    // climbing / hanging: A lets go (the game's Climb input); grips are your hands on the holds
                    if (climbing) { Set(IT.Climb, wp.Primary || VRClimb.ReleaseBars); VRClimb.ReleaseBars = false; }
                    else Set(IT.Jump, wp.Primary);
                    Set(IT.DialogueTextSkip, wp.Primary || item.TriggerHeld);
                    // the weapon hand's grip away from the holster zones (zones from last frame): climb/grab
                    if (wp.GripDown) _climbGrip = VRVehicles.Current == VRVehicles.Mode.None && VRWeapons.Zone[WeaponHand] == 0 && !AtMouth(WeaponHand) && !VRGunExtras.NearForegrip[WeaponHand] && VRGunExtras.MagHand != WeaponHand;
                    if (!wp.GripHeld) _climbGrip = false;
                    if (climbing) _climbGrip = false;
                    else Set(IT.Climb, _climbGrip);
                    // left grip in the open = slide / dodge (also right B, right stick down), except around the held gun's
                    // front, where the grip takes the gun in both hands
                    if (mv.GripDown && VRVehicles.Current == VRVehicles.Mode.None && VRWeapons.Zone[MoveHand] == 0 && !AtMouth(MoveHand) && !VRGameplay.LeftHandBusy && !VRGunExtras.NearForegrip[MoveHand]
                        && !VRGunExtras.NearGun[MoveHand] && VRGunExtras.MagHand != MoveHand && !climbing && !VRGadgets.InHand(MoveHand) && !VRWeapons.Holds(MoveHand))
                        PulseRoll();
                    VRPosture.Update(wp, Held);
                }
                else if (VRWeaponSelector.IsOpen)
                {
                    if (VRWeaponSelector.GadgetStep != 0) VRGadgets.Cycle(VRWeaponSelector.GadgetStep);
                    VRWeaponSelector.GadgetStep = 0;
                }
                // Vehicles take throttle from the triggers and steering from the wheel (see VRVehicles).
                if (!menu && !cutscene) VRVehicles.ApplyInput(hands);
            }
            if (!charging) _chargeT = 0f;
            if (!guarding) _guardTime = 0f;
            if (!Active || VRVehicles.Current != VRVehicles.Mode.None || SuppressGameplay || menu || cutscene)
            {
                _dashUntil = _rollQueuedUntil = 0f;
                _pulseUntil[(int)IT.Roll] = _pulseUntil[(int)IT.Dodge] = 0f;
            }
            else if (Time.unscaledTime < _dashUntil) Axis[(int)IT.AxisY] = 1f;
            if (Active) { FlushRoll(); for (int i = 0; i < N; i++) if (Time.unscaledTime < _pulseUntil[i]) Held[i] = true; }
            for (int i = 0; i < N; i++) { Down[i] = Held[i] && !_prevHeld[i]; Up[i] = !Held[i] && _prevHeld[i]; }
            UpdateStepPresses();
        }

        static bool AtMouth(int h) => VR.VRManager.Instance != null && VRWeapons.AtMouth(VR.VRManager.Instance.Rig, h);

        static void Set(IT t, bool v) { if (v) Held[(int)t] = true; }

        static bool _climbGrip;
        static bool _menuWasDown, _menuMapSent; static float _menuDownAt;
        static readonly float[] _pulseUntil = new float[N];
        /// <summary>One game Roll ("slide") tap: the game's Roll is a short tap (Down and Up in different physics steps,
        /// less than 0.3 s apart), held ~0.1 s. Dodge goes with it: the counter-dodge used while an enemy attack winds up.</summary>
        public static void PulseRoll()
        {
            _rollQueuedUntil = Time.unscaledTime + 0.35f; PulseInput(IT.Dodge);
            // the game only slides while moving: standing still it dashes the way you face (the stick pushed forward)
            if (Axis[(int)IT.AxisX] * Axis[(int)IT.AxisX] + Axis[(int)IT.AxisY] * Axis[(int)IT.AxisY] < 0.04f) _dashUntil = Time.unscaledTime + 0.45f;
        }
        static float _dashUntil;
        static float _rollQueuedUntil;
        // the game only starts a ground roll when Carol is on the ground at both the press and the release: a queued
        // slide is sent on the first grounded frame (or, after 0.35 s in the air, as is: an air roll when unlocked)
        static void FlushRoll()
        {
            if (_rollQueuedUntil <= 0f) return;
            var c = VRGameplay.Carol;
            if ((c != null && c.onGround) || Time.unscaledTime > _rollQueuedUntil) { PulseInput(IT.Roll); _rollQueuedUntil = 0f; }
        }
        /// <summary>Presses a game input for ~0.1 s (a tap the game sees in its Update and FixedUpdate).</summary>
        public static void PulseInput(IT t) { _pulseUntil[(int)t] = Time.unscaledTime + 0.12f; }
        static float _chargeT;

        // B/Y on each hand: a quick tap is an action (right: map, left: next gadget); holding opens the weapon
        // selector in that hand.
        public static readonly bool[] Tap = new bool[2];
        public static readonly bool[] SecondaryHoldStarted = new bool[2];
        static readonly float[] _secDownAt = { -1f, -1f };
        static readonly bool[] _secLong = new bool[2];
        const float HoldTime = 0.28f;

        static void UpdateSecondaryGestures(XrHandState[] hands, bool blocked)
        {
            float now = Time.unscaledTime;
            for (int h = 0; h < 2; h++)
            {
                Tap[h] = false; SecondaryHoldStarted[h] = false;
                var hs = hands[h];
                if (blocked) { _secDownAt[h] = -1f; _secLong[h] = false; continue; }
                if (hs.SecondaryDown) { _secDownAt[h] = now; _secLong[h] = false; }
                if (hs.Secondary && _secDownAt[h] >= 0 && !_secLong[h] && now - _secDownAt[h] > HoldTime) { _secLong[h] = true; SecondaryHoldStarted[h] = true; }
                if (!hs.Secondary && hs.PrevSecondary && _secDownAt[h] >= 0 && !_secLong[h]) Tap[h] = true;
                if (!hs.Secondary) _secDownAt[h] = -1f;
            }
        }

        public static bool PhysicallyCrouched => VRPosture.Physical > 0;

        static Vector2 Deadzone(Vector2 v, float dz)
        {
            float m = v.magnitude;
            if (m < dz) return Vector2.zero;
            return v / m * Mathf.Clamp01((m - dz) / (1 - dz));
        }

        public static bool Applies(int playerNumber) => Active && playerNumber == LocalPlayerNumber;
    }
}
