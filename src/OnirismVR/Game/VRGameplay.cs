using OnirismVR.VR;
using OnirismVR.XR;
using UnityEngine;

namespace OnirismVR.Game
{
    /// <summary>
    /// Per-frame glue between the VR rig and Onirism's local player. Runs right after all game LateUpdates
    /// (animation and the game's camera are final), before skinning and rendering.
    /// </summary>
    public static class VRGameplay
    {
        // ---- state read by patches / other modules ----
        public static Entity Player;
        public static CarolController Carol;
        public static Inventory Inv;
        public static CameraController Cam;
        public static bool PlayerMode;           // true: we are Carol. false: menus/cutscenes, follow the active camera
        public static bool Seated;               // parented to a vehicle seat / kinematic
        public static bool MuzzleAiming;
        public static bool BodyYawOverride;
        /// <summary>The umbrella is the held item (no gun drawn).</summary>
        public static bool UmbrellaOut => Inv != null && Inv.activeWeapon == null && MeleeVisible;
        /// <summary>The umbrella is out, alone or in the other hand next to a gun (VRWeapons.Dual).</summary>
        public static bool MeleeVisible => Inv != null && Inv.pickedMeleeWeapon != null && Inv.pickedMeleeWeapon.visible;
        public static bool LeftHandBusy;         // left hand grabbing something (wheel etc.)
        public static int PendingWeaponSlot = -1;
        public static float PlayerEyeHeight => _playerEyeHeight;

        static Entity _lastPlayer;
        static Vector3 _lastFeet;
        static bool _needRecenter = true;
        static float _carolEyeHeight = 1.45f;
        static float _playerEyeHeight;
        static bool _recalibrating; static float _calibLastY, _calibStill;
        static float _calibAccum; static int _calibFrames;
        static bool _snapLatch, _wasPlayerMode, _haveLastYaw;
        static float _lastPlayerYaw;
        static float _menuHoldTime;
        // seated: origin stored relative to the seat/root
        static Vector3 _seatLocalOrigin; static float _seatLocalYaw; static Transform _seatParent;
        static Transform _seatAnchor;
        // Seat frame = seat position + seat YAW only: vehicle pitch/roll (lean, bumps) never tilts your view or the wheel.
        public static Quaternion SeatYaw(Transform t) => Quaternion.Euler(0, t.eulerAngles.y, 0);
        // A tank's seat hangs from its gun turret, which chases your gaze: following its yaw would spin you for as long as
        // you look aside. The view turns with the hull instead.
        static Transform _hull;
        static Transform SeatHeading => _hull ? _hull : _seatParent;
        static Vector3 SeatToWorld(Vector3 local) => _seatParent.position + SeatYaw(SeatHeading) * local + CabinTilt;
        static Vector3 WorldToSeat(Vector3 world) => Quaternion.Inverse(SeatYaw(SeatHeading)) * (world - _seatParent.position - CabinTilt);
        // The horizon stays level, but the eyes keep their place in the cabin when it pitches or rolls: on a steep slope
        // they would otherwise hang behind the driver or outside the car.
        static Vector3 _eye, _cabEye;          // from the seat: in the level yaw frame, and in the cabin's own frame
        static Quaternion _cabInSeat = Quaternion.identity;
        /// <summary>The cabin's full rotation while seated.</summary>
        public static Quaternion Cabin => _seatAnchor ? _seatAnchor.rotation * _cabInSeat : Quaternion.identity;
        static Vector3 CabinTilt => _seatAnchor ? Cabin * _cabEye - SeatYaw(SeatHeading) * _eye : Vector3.zero;
        // camera-mode
        static Vector3 _lastCamPos; static Quaternion _lastCamRot;

        public static void RequestRecenter() { VRDlss.ResetHistory(); VRMainMenu.Reset(); _needRecenter = true; _eyePending = true; _recalibrating = true; _calibFrames = 0; _calibAccum = 0; _calibStill = 0f; }

        public static void AfterLateUpdate(VRRig rig, XrRuntime xr)
        {
            FindPlayer();
            var hands = rig.Hands;
            HandleRecenterGesture(hands);
            CalibrateHeight(rig);

            PlayerMode = Player != null && Cam != null && Cam.gameObject.activeInHierarchy && Cam.cameraComponent != null
                         && GameManager.manager != null && !GameManager.manager.isInCutscene;
            VRInputBridge.LocalPlayerNumber = Cam != null ? Cam.playerNumber : 0;
            // Back from a camera mode (map, cutscene, menus without a player): the rig followed another camera, so
            // re-align the play space to Carol instead of letting room-scale pull her toward the old head position.
            if (PlayerMode && !_wasPlayerMode) _needRecenter = true;
            _wasPlayerMode = PlayerMode;

            if (PlayerMode)
            {
                UpdateScale(rig);
                VRPosture.UpdateView(rig);
                UpdatePlayerRig(rig, hands);
                DriveGameCamera(rig);
                VRBody.Update(rig);
                VRWeapons.Update(rig, xr);
                VRGunExtras.Update(rig);
                VRClimb.Update(rig);
                VRVehicles.Update(rig, xr);
                HideFlatCrosshair();
                VRCrosshair.Update(rig);
                VRWristHud.Update(rig);
                VRGadgets.Tick();
                _lastPlayerYaw = Player.transform.eulerAngles.y; _haveLastYaw = true;   // after every VR/game yaw change this frame
            }
            else
            {
                MuzzleAiming = false;
                VRCrosshair.Hide();
                VRWristHud.Release();
                VRGunExtras.Update(rig);   // tidies up (scope/mag/support) outside player mode
                VRBody.Release();
                VRWeapons.Release();
                VRVehicles.Release();
            }
        }

        static void FindPlayer()
        {
            Player = null; Carol = null; Inv = null; Cam = null;
            if (Entity.players == null || Entity.players.Count == 0) return;
            var p = Entity.players[0];
            if (p == null || p.virtualPlayer || p.networkCarol || p.menuDummy) return;
            Player = p; Carol = p.carolController; Inv = p.inventory;
            Cam = Inv != null ? Inv.playerCam : null;
            if (Cam == null && Carol != null) Cam = Carol.playerCameraCon;
            if (Player != _lastPlayer) { _lastPlayer = Player; _needRecenter = true; VRBody.Invalidate(); VRWeapons.Invalidate(); }
        }

        // ------------------------------------------------------------------ scale / calibration

        static float _tallerFor, _tallerAccum, _calibBase; static int _tallerFrames;
        const float RaiseLimit = 0.45f;   // sitting -> standing

        /// <summary>
        /// Your standing eye height: averaged over the first frames with the headset on, then raised whenever you
        /// stand taller than that for a moment (the first frames are often taken while still bending or settling
        /// the headset, which made the view sit too high above Carol's body). Never lowered by crouching.
        /// </summary>
        static void CalibrateHeight(VRRig rig)
        {
            if (Plugin.Cfg.PlayerEyeHeight.Value > 0.5f) { _playerEyeHeight = Plugin.Cfg.PlayerEyeHeight.Value; return; }
            if (!rig.Tracking) return;
            float y = rig.HeadLocal.position.y;
            if (_playerEyeHeight <= 0 || _recalibrating)
            {
                // averaged only while the headset is on (session focused), still and looking roughly level for a second: a
                // headset on a desk or in the hand at 0.8-1.2 m was taken for a short player. A recalibration keeps the
                // old height until the new average is ready (it used to fall back to 1.65 m meanwhile).
                var xr = XrRuntime.Instance;
                float fwdY = (rig.HeadLocal.rotation * Vector3.forward).y;
                bool still = Mathf.Abs(y - _calibLastY) < 0.004f && Mathf.Abs(fwdY) < 0.35f;
                _calibLastY = y;
                if (y < 0.8f || xr == null || !xr.IsFocused || !still) { _calibAccum = 0; _calibFrames = 0; _calibStill = 0f; return; }
                _calibAccum += y; _calibFrames++; _calibStill += Time.unscaledDeltaTime;
                if (_calibStill >= 1f && _calibFrames >= 20)
                {
                    _playerEyeHeight = _calibBase = Mathf.Clamp(_calibAccum / _calibFrames, 1.2f, 2.1f);
                    _recalibrating = false;
                    VRLog.Info($"Calibrated player eye height: {_playerEyeHeight:F2} m");
                }
                return;
            }
            // standing taller than calibrated (calibrated while slouching or sitting): raise it, but never right after the
            // runtime moved its tracking origin, and by at most RaiseLimit over the first calibration, so a floor that
            // drifted can't keep shrinking you (Carol's hands and guns grew huge)
            float limit = Mathf.Min(2.1f, Mathf.Max(_calibBase + RaiseLimit, 1.75f));
            float sinceShift = Time.unscaledTime - Mathf.Max(rig.LastFloorFix, XrRuntime.Instance != null ? XrRuntime.Instance.LastSpaceChange : -100f);
            if (y > _playerEyeHeight + 0.03f && y < 2.2f && _playerEyeHeight < limit - 0.005f && sinceShift > 3f)
            {
                _tallerFor += Time.unscaledDeltaTime; _tallerAccum += y; _tallerFrames++;
                if (_tallerFor > 1f)
                {
                    float raised = Mathf.Clamp(_tallerAccum / _tallerFrames, 1.2f, limit);
                    VRLog.Info($"Player eye height raised to {raised:F2} m (standing taller than calibrated{(raised >= limit - 0.005f ? $"; limit {limit:F2} m, recenter to recalibrate" : "")})");
                    _playerEyeHeight = raised;
                    _tallerFor = 0; _tallerAccum = 0; _tallerFrames = 0;
                }
            }
            else { _tallerFor = 0; _tallerAccum = 0; _tallerFrames = 0; }
        }

        static int _eyeBind = -1;
        static float _carolEyeForward = 0.08f;
        static string _eyeSource = "default";
        public static float CarolEyeHeight => _carolEyeHeight;
        public static float CarolEyeForward => _carolEyeForward;
        public static string EyeSource => _eyeSource;

        /// <summary>
        /// World scale = Carol's eye height / your real eye height, so you see the world from Carol's height and it
        /// looks proportionally bigger (IPD and near clip scale with it). Carol's eye point comes from the game's own
        /// first-person camera placement (ModelData.FPSCameraPosition + FPSCamPositionOffset, tuned per outfit model);
        /// the head bone is only a fallback.
        /// </summary>
        /// <summary>Carol standing still and upright on the ground: the only time her body is measured (eye placement,
        /// neck offset), so a crouch, a jump or a running lean can't skew the measurements.</summary>
        public static bool PoseNeutral
        {
            get
            {
                var c = Carol; if (c == null || !c.onGround || Seated || c.onScooter) return false;
                if (c.sneak != null && c.sneak.sneaking) return false;
                if (c.dive != null && c.dive.isProne) return false;
                if (c.swim != null && c.swim.swimming) return false;
                if (c.climb != null && c.climb.climbing) return false;
                var rb = c.rigidbody;
                return rb == null || rb.linearVelocity.sqrMagnitude < 0.04f;
            }
        }

        static bool _eyePending = true;

        static void UpdateScale(VRRig rig)
        {
            // measured per model (and on a recenter you ask for): what it reads only changes with the model, and it bakes
            // every outfit mesh, so the automatic recenters (after the map, a cutscene, a teleport) don't redo it
            bool outfitChanged = VRBody.ModelVersion != _eyeBind;
            if (outfitChanged) _eyePending = true;
            if (Inv != null && Player.modelData != null && _eyePending && (PoseNeutral || _eyeBind < 0))
            {
                _eyePending = !PoseNeutral;   // a first measurement off a neutral pose is redone once Carol stands still
                _eyeBind = VRBody.ModelVersion;
                float s = Player.transform.lossyScale.y;
                Vector3 fps = Player.modelData.FPSCameraPosition + (Cam != null ? Cam.FPSCamPositionOffset : Vector3.zero);
                float boneEye = Inv.Head() != null ? Inv.Head().transform.position.y - Player.transform.position.y + 0.10f * s : -1f;
                string prev = $"{_carolEyeHeight:F3}";
                // some bulky outfits (bomb suit...) use an over-the-shoulder "first-person" camera: not an eye position
                bool fpsIsEye = Mathf.Abs(fps.x) < 0.15f * s && fps.z > -0.6f * s;
                if (fpsIsEye && fps.y > 0.3f * s && fps.y < 3f * s)
                {
                    _carolEyeHeight = fps.y;
                    // Forward offset from the head bone (the game's FPS camera sits slightly behind the head to avoid clipping).
                    _carolEyeForward = Inv.Head() != null
                        ? Mathf.Clamp(Vector3.Dot(Inv.Head().transform.position - Player.transform.position, Player.transform.forward) + 0.07f * s, 0f, 0.12f * s)
                        : 0.08f * s;
                    _eyeSource = "game first-person camera";
                }
                else if (boneEye > 0.3f * s)
                {
                    _carolEyeHeight = Mathf.Clamp(boneEye, 0.3f, 3f);
                    _carolEyeForward = 0.08f * s;
                    _eyeSource = "head bone";
                }
                // keep your eyes in front of collars / padding / hoods that surround the head of some outfits
                float clear = VRBody.FrontClearance(_carolEyeHeight, s);
                if (clear > -1f) _carolEyeForward = Mathf.Clamp(Mathf.Max(_carolEyeForward, clear + 0.03f * s), 0f, 0.45f * s);
                if (prev != $"{_carolEyeHeight:F3}" || outfitChanged)
                    VRLog.Info($"Carol eye height {_carolEyeHeight:F3} (forward {_carolEyeForward:F3}, outfit front at eye level {clear:F3}) from {_eyeSource}; head-bone estimate {boneEye:F3}");
            }
            float eye = _playerEyeHeight > 0 ? _playerEyeHeight : 1.65f;
            rig.Scale = _carolEyeHeight / eye * Plugin.Cfg.WorldScale.Value;
        }

        static void HandleRecenterGesture(XrHandState[] hands)
        {
            if (hands == null) return;
            // Hold the menu button for 1.5 s to recenter + recalibrate height (while standing straight).
            if (hands[0].Menu || hands[1].Menu) _menuHoldTime += Time.unscaledDeltaTime; else _menuHoldTime = 0;
            if (_menuHoldTime > 1.5f) { _menuHoldTime = -999f; RequestRecenter(); VRManager.Instance?.UI.Recenter(); VRLog.Info("Recenter requested"); }
        }

        // ------------------------------------------------------------------ player rig

        static void UpdatePlayerRig(VRRig rig, XrHandState[] hands)
        {
            var pt = Player.transform;
            Vector3 feet = pt.position;
            var rb = Carol != null ? Carol.rigidbody : null;
            bool seated = pt.parent != null || (rb != null && rb.isKinematic);

            if (_needRecenter)
            {
                _needRecenter = false;
                float yaw = pt.eulerAngles.y - rig.HeadYawLocal;
                rig.AlignHeadTo(BodyAnchor(pt), feet.y, yaw);
                _lastFeet = feet;
                Seated = false;
            }

            // Entering/leaving a seat: switch between attached and free-roam origin handling.
            if (seated != Seated || (seated && _seatAnchor != pt.parent))
            {
                Seated = seated;
                _seatAnchor = pt.parent;
                if (seated)
                {
                    _seatParent = pt;
                    _hull = CockpitControl.Hull(pt);
                    bool cockpit = CockpitControl.SeatEye(pt, out _eye);
                    _cabInSeat = Quaternion.identity; _cabEye = _eye;
                    if (cockpit && !_hull)
                    {
                        Component car = pt.GetComponentInParent<VehiclePlaneContainer>();
                        if (!car) car = pt.GetComponentInParent<VehicleContainer>();
                        _cabInSeat = Quaternion.Inverse(pt.parent.rotation) * CockpitModels.Cab(car.transform, pt.parent);
                        // The cabin may be modelled back to front.
                        float turn = Mathf.Abs(Mathf.DeltaAngle(Cabin.eulerAngles.y, SeatHeading.eulerAngles.y)) > 90 ? 180 : 0;
                        _cabEye = Quaternion.Euler(0, turn, 0) * _eye;
                    }
                    float facing = SeatHeading.eulerAngles.y;
                    // Put the head where Carol's head is when sitting, facing the vehicle's forward.
                    float yaw = facing - rig.HeadYawLocal;
                    Vector3 eye = Inv != null && Inv.Head() != null ? Inv.Head().transform.position : feet + Vector3.up * _carolEyeHeight;
                    var rot = Quaternion.Euler(0, yaw, 0);
                    Vector3 originPos = eye - rot * (rig.HeadLocal.position * rig.Scale) + pt.forward * (_carolEyeForward + Plugin.Cfg.HeadForwardOffset.Value * rig.Scale);
                    if (cockpit)
                        // The game slides Carol from where they stood into the seat after attaching them: measure from the seat.
                        originPos = pt.position + Cabin * _cabEye - rot * (rig.HeadLocal.position * rig.Scale);
                    _seatLocalOrigin = WorldToSeat(originPos);
                    _seatLocalYaw = yaw - facing;
                }
                else _lastFeet = feet;
            }

            // Riding a scooter: your view turns with the ride (like a seat), so handlebars stay in a stable frame.
            if (!Seated && Carol != null && Carol.onScooter && _haveLastYaw)
            {
                float d = Mathf.DeltaAngle(_lastPlayerYaw, pt.eulerAngles.y);
                if (Mathf.Abs(d) > 0.01f && Mathf.Abs(d) < 90f)
                {
                    Vector3 pivot = rig.ToWorldPoint(rig.HeadLocal.position);
                    rig.SetOriginPose(pivot + Quaternion.Euler(0, d, 0) * (rig.Origin.position - pivot), rig.Yaw + d);
                }
            }
            HandleTurning(rig, hands);

            if (Seated && _seatParent != null)
            {
                rig.SetOriginPose(SeatToWorld(_seatLocalOrigin), SeatHeading.eulerAngles.y + _seatLocalYaw);
                _lastFeet = feet;
                return;
            }

            // Follow Carol's locomotion (lowered while Carol sneaks/lies prone lower than you physically are).
            Vector3 delta = feet - _lastFeet;
            Vector3 o = rig.Origin.position + new Vector3(delta.x, 0, delta.z);
            o.y = feet.y - VRPosture.ViewDrop * rig.Scale;
            rig.SetOriginPose(o, rig.Yaw);

            // Climbing / hanging: your hands move Carol; walking around must not drag her along the wall.
            if (VRClimb.Active) { _lastFeet = pt.position; return; }

            // Room-scale leash: the head may lean a little; beyond that Carol is pulled under the head.
            Vector3 head = rig.ToWorldPoint(rig.HeadLocal.position);
            Vector3 anchor = BodyAnchor(pt);
            Vector3 diff = new Vector3(head.x - anchor.x, 0, head.z - anchor.z);
            float leash = Plugin.Cfg.RoomScaleLeash.Value * rig.Scale;
            if (diff.magnitude > leash)
            {
                Vector3 excess = diff - diff.normalized * leash;
                Vector3 moved = Vector3.zero;
                // A real step is at most ~0.5 m per frame; anything bigger is a discontinuity (teleport, respawn,
                // tracking glitch): re-align the view to Carol rather than dragging her across the level.
                if (excess.magnitude > 0.5f * rig.Scale) { _needRecenter = true; _lastFeet = pt.position; VRDlss.ResetHistory(); return; }
                if (Plugin.Cfg.RoomScale.Value && rb != null)
                {
                    float dist = excess.magnitude;
                    if (rb.SweepTest(excess / dist, out var hit, dist + 0.02f, QueryTriggerInteraction.Ignore))
                        dist = Mathf.Max(0, hit.distance - 0.02f);
                    moved = excess.normalized * dist;
                    rb.position += moved;
                    pt.position += moved;
                }
                // Whatever Carol couldn't follow (walls, room-scale off) pushes the play space back.
                Vector3 rest = excess - moved;
                rig.SetOriginPose(rig.Origin.position - rest, rig.Yaw);
            }
            _lastFeet = pt.position;
        }

        /// <summary>The game's screen-centre crosshair doesn't match a hand-aimed gun: VRCrosshair draws one in the world.</summary>
        static void HideFlatCrosshair()
        {
            var hud = Player != null ? Player.hud : null;
            if (hud == null || !Plugin.Cfg.WorldCrosshair.Value) return;
            if (hud.crossHairGroupGadget != null && hud.crossHairGroupGadget.activeSelf && Inv != null && Inv.activeWeapon != null) hud.crossHairGroupGadget.SetActive(false);
        }

        static Vector3 BodyAnchor(Transform pt) =>
            pt.position + pt.forward * (_carolEyeForward + Plugin.Cfg.HeadForwardOffset.Value * pt.lossyScale.y);

        static void HandleTurning(VRRig rig, XrHandState[] hands)
        {
            if (hands == null || !VRInputBridge.Active || VRInputBridge.SuppressGameplay || VRManager.Instance.MenuMode || VRVehicles.PickingExtra(hands)) return;
            float x = hands[VRInputBridge.WeaponHand].Stick.x;
            float delta = 0;
            if (Plugin.Cfg.SnapTurn.Value)
            {
                if (!_snapLatch && Mathf.Abs(x) > 0.7f) { _snapLatch = true; delta = Mathf.Sign(x) * Plugin.Cfg.SnapTurnAngle.Value; }
                else if (Mathf.Abs(x) < 0.35f) _snapLatch = false;
            }
            else if (Mathf.Abs(x) > 0.2f)
                delta = Mathf.Sign(x) * (Mathf.Abs(x) - 0.2f) / 0.8f * Plugin.Cfg.SmoothTurnSpeed.Value * Time.unscaledDeltaTime;
            if (delta == 0) return;

            if (Seated && _seatParent != null)
            {
                // Rotate around the head inside the seat frame.
                Vector3 headW = rig.ToWorldPoint(rig.HeadLocal.position);
                _seatLocalYaw += delta;
                var newOrigin = headW - Quaternion.Euler(0, SeatHeading.eulerAngles.y + _seatLocalYaw, 0) * (rig.HeadLocal.position * rig.Scale);
                _seatLocalOrigin = WorldToSeat(newOrigin);
                return;
            }
            Vector3 pivot = rig.ToWorldPoint(rig.HeadLocal.position);
            Vector3 o = pivot + Quaternion.Euler(0, delta, 0) * (rig.Origin.position - pivot);
            rig.SetOriginPose(o, rig.Yaw + delta);
            // Turn Carol with the view so the body stays under you.
            if (!Seated && Player != null) Player.transform.rotation = Quaternion.Euler(0, Player.transform.eulerAngles.y + delta, 0);
        }

        // ------------------------------------------------------------------ camera

        static void DriveGameCamera(VRRig rig)
        {
            var head = rig.ToWorld(rig.HeadLocal);
            Cam.transform.SetPositionAndRotation(head.position, head.rotation);
            // Keep the game's own yaw/pitch store consistent so the game's next camera move (body yaw while aiming,
            // lock-on, interaction raycasts) agrees with where we look.
            var e = head.rotation.eulerAngles;
            float pitch = Mathf.DeltaAngle(0, e.x);
            var a = Cam.angle;
            if (a != null)
            {
                var v = new Vector3(Mathf.Clamp(pitch - a.offset.x, a.min, a.max), e.y - a.offset.y, 0);
                a.angleTarget = v; a.angle = v;
            }
        }

        /// <summary>Movement basis for stick locomotion (used by the CarolController patches).</summary>
        public static bool TryGetMoveRotation(out Quaternion rot)
        {
            rot = Quaternion.identity;
            var m = VRManager.Instance; if (m == null || !PlayerMode) return false;
            var rig = m.Rig;
            if (Plugin.Cfg.HeadRelativeMovement.Value) rot = Quaternion.Euler(0, rig.HeadYawWorld, 0);
            else
            {
                var hand = rig.Hands[VRInputBridge.MoveHand];
                if (!hand.PoseValid) rot = Quaternion.Euler(0, rig.HeadYawWorld, 0);
                else
                {
                    var fwd = rig.Origin.rotation * (hand.AimRotation * Vector3.forward);
                    fwd.y = 0;
                    rot = fwd.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(fwd) : Quaternion.Euler(0, rig.HeadYawWorld, 0);
                }
            }
            return true;
        }

        // ------------------------------------------------------------------ camera mode (menus, cutscenes)

        /// <summary>Places the rig so the HMD sits at <paramref name="cam"/>; re-orients only on camera cuts.</summary>
        public static void FollowCamera(VRRig rig, Camera cam)
        {
            rig.Scale = 1f;
            var t = cam.transform;
            bool cut = Vector3.Distance(t.position, _lastCamPos) > 1.5f || Quaternion.Angle(t.rotation, _lastCamRot) > 25f;
            if (cut) VRDlss.ResetHistory();   // a new shot: the upscaler's history shows the previous one
            float yaw = cut ? t.eulerAngles.y - rig.HeadYawLocal : rig.Yaw;
            var rot = Quaternion.Euler(0, yaw, 0);
            rig.SetOriginPose(t.position - rot * rig.HeadLocal.position, yaw);
            _lastCamPos = t.position; _lastCamRot = t.rotation;
        }
    }
}
