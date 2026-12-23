using OnirismVR.VR;
using OnirismVR.XR;
using UnityEngine;
using IT = InputManager.InputType;

namespace OnirismVR.Game
{
    public static class VRVehicles
    {
        public enum Mode { None, Car, Plane, Scooter, Mech, Turret, Mount }
        public enum Style { Stick, Wheel, Bars, FlightStick }
        static Style CarStyle => _control?.Style ?? Style.Stick;
        public static Mode Current;
        public static bool Driving => Current == Mode.Car || Current == Mode.Plane || Current == Mode.Mount;
        public static bool OverrideAxes;       // InputManager AxisX/AxisY come from us
        public static float Steer => _steer;
        public static float Throttle => _throttle;

        // car
        static VehicleContainer _vehicle;
        static CockpitControl _control;
        static float _angle;                   // current wheel angle (deg, + = right)
        static readonly bool[] _grab = new bool[2];
        static readonly Vector3[] _previous = new Vector3[2];
        static readonly Pose[] _handOnWheel = new Pose[2];
        static float _steer, _throttle;
        static VRRig _rig;
        // mech / turret
        static Transform _cockpit;   // whatever _control was bound for
        static VehicleContainer _mechCar, _turret, _mount, _classified;
        static bool _creature, _stationaryGun, _largeTurret;
        static Transform _handle, _seat;
        static VehicleContainer _seatCar;
        static VehiclePlaneContainer _seatPlane;
        static int _gunHand = -1;
        static Animator _seatAnimator;
        static int _vehicleLayer;
        static float _poseRetry;
        static readonly int VehicleNumber = Animator.StringToHash("VehicleNumber"), VehicleStart = Animator.StringToHash("VehicleStart"),
            VehicleStop = Animator.StringToHash("VehicleStop"), Idle = Animator.StringToHash("Vehicle.New State");

        // The third-person Vehicle layer owns the hips, legs and torso. Keep the game's
        // per-model pose selection even when first-person camera changes reset layer weights.
        static void SeatedPose(Transform seat, VehicleContainer car)
        {
            var plane = _seatPlane;
            if (!seat || (!car && !plane)) { _seatAnimator = null; return; }
            var anim = VRGameplay.Player.anim;
            if (!anim || !anim.isInitialized) return;
            if (_seatAnimator != anim)
            {
                _seatAnimator = anim;
                _vehicleLayer = anim.GetLayerIndex("Vehicle");
            }
            if (_vehicleLayer < 0) return;
            int number = car ? car.vehicleNumber : plane.vehicleNumber;
            if (anim.GetInteger(VehicleNumber) != number) anim.SetInteger(VehicleNumber, number);
            if (anim.GetLayerWeight(_vehicleLayer) < .999f) anim.SetLayerWeight(_vehicleLayer, 1);
            // The pose starts on a trigger. A stop trigger left over from an earlier ride, or a rebuilt animator
            // (outfit change), cancels it and leaves the body standing through the seat: start it again.
            if (anim.GetCurrentAnimatorStateInfo(_vehicleLayer).fullPathHash != Idle || anim.IsInTransition(_vehicleLayer))
                _poseRetry = Time.time + .25f;
            else if (Time.time >= _poseRetry)
            {
                _poseRetry = Time.time + 1;
                anim.ResetTrigger(VehicleStop);
                anim.SetTrigger(VehicleStart);
            }
        }

        internal static string PoseInfo()
        {
            var a = _seatAnimator; if (!a || _vehicleLayer < 0) return $"no pose (layer {_vehicleLayer})";
            var s = a.GetCurrentAnimatorStateInfo(_vehicleLayer); var c = a.GetCurrentAnimatorClipInfo(_vehicleLayer);
            return $"number={a.GetInteger(VehicleNumber)} weight={a.GetLayerWeight(_vehicleLayer):F2} idle={s.fullPathHash == Idle} t={s.normalizedTime:F1} clip={(c.Length > 0 ? c[0].clip.name : "-")}";
        }

        /// <summary>Part of someone sitting in the vehicle (you or a co-op player), not of the vehicle itself.</summary>
        internal static bool IsOccupant(Transform t) => t.GetComponentInParent<CarolController>(true) != null;

        static void Classify(VehicleContainer car)
        {
            _classified = car;
            _handle = null;
            _gunHand = -1;
            _creature = car && car.name.StartsWith("Horse", System.StringComparison.OrdinalIgnoreCase);
            _stationaryGun = _largeTurret = false;
            if (!car) return;
            // Deployable guns use VehicleContainer even when chairMode is unset.
            string model = car.name.ToLowerInvariant();
            _stationaryGun = car.chairMode || model.StartsWith("foldableturret") ||
                model.StartsWith("foldableartillery") || model == "turret" || model.StartsWith("turret(") || model.StartsWith("turret (");
            bool saddle = false, neck = false;
            foreach (var t in car.GetComponentsInChildren<Transform>(true))
            {
                if (IsOccupant(t)) continue;
                string n = t.name.ToLowerInvariant();
                saddle |= n == "saddle";
                neck |= n.StartsWith("neck");
                _largeTurret |= n == "seat" || n.Contains("turretseat") || n.Contains("chair");
                if (!_handle && (n.EndsWith("handle") || n.EndsWith("grip"))) _handle = t;
            }
            _creature |= saddle && neck;
            _largeTurret |= model.StartsWith("foldableartillery");
        }

        static void UpdateTurret(XrHandState[] hands)
        {
            if (_largeTurret || !VRInputBridge.Active || VRManager.Instance.MenuMode) { _gunHand = -1; return; }
            if (_gunHand >= 0 && hands[_gunHand].GripHeld && hands[_gunHand].PoseValid) return;
            _gunHand = -1;
            for (int i = 0; i < 2; i++)
            {
                var h = hands[i];
                if (!h.GripDown || !h.PoseValid) continue;
                var anchor = _handle ? _handle : _turret.weapon ? _turret.weapon.transform : null;
                if (!anchor || Vector3.Distance(HandWorld(h), anchor.position) > (_handle ? 0.4f : 0.85f) * _rig.Scale) continue;
                _gunHand = i;
                VRHaptics.Grab(i);
                break;
            }
        }

        public static int GunHand => _gunHand >= 0 ? _gunHand : VRInputBridge.WeaponHand;
        static VehiclePlaneContainer _mechPlane;
        // plane
        static VehiclePlaneContainer _plane;
        static Vector3 _flightDir;
        static bool _stickHeld;
        static int _pilot = -1;
        static Vector3 _neutral;
        static Quaternion _neutralRotation;
        static float _bank;

        public static void Update(VRRig rig, XrRuntime xr)
        {
            _rig = rig;
            var cam = VRGameplay.Cam;
            var pt = VRGameplay.Player.transform;

            // ---- which vehicle (if any) are we driving / riding / manning?
            VehicleContainer v = null; VehiclePlaneContainer pl = null;
            _mechCar = null; _mechPlane = null; _turret = null; _mount = null;
            var carol = VRGameplay.Carol;
            // Some stationary guns parent the player to a seat without switching camera modes.
            if (_seat != pt.parent)
            {
                _seat = pt.parent;
                _seatPlane = _seat ? _seat.GetComponentInParent<VehiclePlaneContainer>() : null;
                _seatCar = _seat ? _seat.GetComponentInParent<VehicleContainer>() : null;
            }
            SeatedPose(_seat, _seatCar);
            var car = _seatCar ? _seatCar : cam != null && cam.inVehicle ? cam.vehicle : null;
            if (_classified != car) Classify(car);
            if (car != null)
            {
                var vc = car;
                bool driver = vc.GetDriver() == carol;
                bool inside = pt.IsChildOf(vc.transform);
                if (_creature && (driver || inside)) _mount = vc;
                else if (_stationaryGun) { if (driver || inside) _turret = vc; }
                else if (vc.mechType || (vc.mech != null && vc.mech.isMech)) { if (driver) _mechCar = vc; }
                else if (driver) v = vc;
                else if (inside && vc.weapon != null) _turret = vc;      // passenger gunner seat
            }
            else if (cam != null && cam.inPlane && cam.plane != null && cam.plane.sitPoints != null && cam.plane.sitPoints.Count > 0
                     && cam.plane.sitPoints[0] != null && pt.parent == cam.plane.sitPoints[0].transform)
            {
                if (cam.plane.mech != null && cam.plane.mech.isMech) _mechPlane = cam.plane; else pl = cam.plane;
            }
            bool scooter = _mount == null && v == null && pl == null && _mechCar == null && _mechPlane == null && _turret == null && carol != null && carol.onScooter;

            var cockpit = v ? v.transform : pl ? pl.transform : _mechCar ? _mechCar.transform : null;
            if (v != _vehicle || pl != _plane || cockpit != _cockpit || (!cockpit && (_control != null || _vehicle is object || _plane is object)))
            {
                DetachCar();
                _vehicle = v; _plane = pl; _cockpit = cockpit;
                if (pl) _flightDir = pl.transform.forward;
                if (cockpit) _control = CockpitControl.Bind(cockpit);
            }
            Current = _mount != null ? Mode.Mount : v != null ? Mode.Car : pl != null ? Mode.Plane : (_mechCar != null || _mechPlane != null) ? Mode.Mech
                    : _turret != null ? Mode.Turret : scooter ? Mode.Scooter : Mode.None;
            var hands = rig.Hands;
            if (Current != Mode.Turret) _gunHand = -1;
            if (Current == Mode.Mount) _steer = _throttle = _angle = 0f;
            TwinControls.Update(_mechCar ? _mechCar.transform : _mechPlane ? _mechPlane.transform :
                _plane ? _plane.transform : null, rig);
            // not ??: a destroyed vehicle isn't a C# null and would hide the next one
            VRDashboard.Update(rig, _vehicle ? _vehicle : _mechCar ? _mechCar : _turret, _plane ? _plane : _mechPlane);
            switch (Current)
            {
                case Mode.Car:
                    UpdateCar(rig, hands);
                    break;
                case Mode.Plane: UpdatePlane(rig, hands); break;
                case Mode.Scooter: OverrideAxes = false; VRGameplay.LeftHandBusy = false; break;
                case Mode.Turret:
                    UpdateTurret(hands);
                    VRGameplay.LeftHandBusy = _gunHand == 0;
                    OverrideAxes = false;
                    break;
                case Mode.Mech:
                    if (CarStyle == Style.FlightStick) { UpdateBubbleJet(rig, hands); break; }
                    goto case Mode.Mount;
                case Mode.Mount: OverrideAxes = TwinControls.Active; VRGameplay.LeftHandBusy = TwinControls.Left; break;
                default: OverrideAxes = false; VRGameplay.LeftHandBusy = false; break;
            }
        }

        // ================================================================ car

        static readonly int[] _touched = { -1, -1 };
        static int _pressed = -1, _pressedFrame;
        static float _pressedUntil;

        static System.Collections.Generic.List<FiringManager> Extras(VehicleContainer car) => car && car.mech != null ? car.mech.extraAttack : null;

        /// <summary>The move hand's B / Y is held in a vehicle with several extra attacks: the other stick picks one, not a view turn.</summary>
        public static bool PickingExtra(XrHandState[] hands) =>
            (Current == Mode.Car || Current == Mode.Mech) && hands[VRInputBridge.MoveHand].Secondary &&
            (Extras(_vehicle ? _vehicle : _mechCar)?.Count ?? 0) > 1;

        /// <summary>
        /// Actions only some vehicles have. Jump: weapon-hand stick click (or the move hand's B / Y when that has no other use).
        /// Extra attacks: B / Y fires a single one; with several, hold it and push the weapon-hand stick up, left, right or
        /// down for the first to fourth. Each presses the input its prefab asks for. Cabin buttons do the same where fitted.
        /// </summary>
        public static void PressExtras(XrHandState[] hands, bool[] held)
        {
            var car = _vehicle ? _vehicle : _mechCar;
            if (!car) return;
            var mv = hands[VRInputBridge.MoveHand]; var wp = hands[VRInputBridge.WeaponHand];
            var guns = Extras(car);
            int count = guns?.Count ?? 0;
            int button = Time.unscaledTime < _pressedUntil || Time.frameCount <= _pressedFrame + 3 ? _pressed : -1;
            if (_touched[0] == VRDashboard.GunButton || _touched[1] == VRDashboard.GunButton) held[(int)IT.Fire] = true;
            if (button == VRDashboard.LightButton) held[(int)IT.Zoom] = true;
            if (car.canJump && (button == VRDashboard.JumpButton || wp.StickClick || (count == 0 && mv.Secondary))) held[(int)IT.Jump] = true;
            if (count == 0) return;
            int pick = button < VRDashboard.GunButton ? button : -1;
            if (mv.Secondary)
            {
                var s = wp.Stick;
                if (count == 1) pick = 0;
                else if (s.magnitude > .6f) pick = Mathf.Abs(s.y) >= Mathf.Abs(s.x) ? (s.y > 0 ? 0 : 3) : s.x < 0 ? 1 : 2;
            }
            if (pick >= 0 && pick < count && guns[pick] != null) held[(int)guns[pick].fireInput] = true;
        }

        /// <summary>
        /// A free hand's fingertips push the buttons in the cabin. Each works once per touch, except the gear lever's
        /// button, which fires the guns for as long as it is held.
        /// </summary>
        static void TouchButtons(VRRig rig, XrHandState[] hands)
        {
            int count = VRDashboard.ButtonCount;
            for (int h = 0; h < 2; h++)
            {
                var hand = hands[h];
                int nearest = -1;
                if (count > 0 && hand.PoseValid && !_grab[h] && VRInputBridge.Active && !VRManager.Instance.MenuMode)
                {
                    var tip = HandWorld(hand) + rig.ToWorld(new Pose(hand.AimPosition, hand.AimRotation)).rotation * Vector3.forward * (.08f * rig.Scale);
                    float best = float.MaxValue;
                    for (int i = 0; i < count; i++)
                    {
                        float d = Vector3.Distance(tip, VRDashboard.Button(i, out float reach));
                        // letting go takes more distance than pushing, so a resting hand doesn't press again
                        if (d < reach * rig.Scale * (_touched[h] == i ? 1.4f : 1f) && d < best) { best = d; nearest = i; }
                    }
                }
                if (nearest >= 0 && nearest != _touched[h])
                {
                    if (nearest != VRDashboard.GunButton) { _pressed = nearest; _pressedUntil = Time.unscaledTime + .12f; _pressedFrame = Time.frameCount; }
                    VRHaptics.Tick(h, .6f);
                }
                _touched[h] = nearest;
            }
        }

        internal static bool WheelHandle(int hand, out Vector3 point)
        {
            point = _control != null && _control.Available ? _control.Handle(hand) : default;
            return _control != null && _control.Available;
        }

        internal static string CarState()
        {
            var _vehicle = VRVehicles._vehicle ? VRVehicles._vehicle : _mechCar;
            if (!_vehicle) return "no car";
            var sb = new System.Text.StringBuilder($"{_vehicle.name} pos={_vehicle.transform.position:F1} yaw={_vehicle.transform.eulerAngles.y:F0} vel={_vehicle.rigidbody.linearVelocity:F1} hp={_vehicle.health} lights={(_vehicle.lights ? _vehicle.lights.activeSelf : false)} guns={_vehicle.fireCooldown:F2} t={Time.time:F1} steer={_steer:F2} grab={_grab[0]},{_grab[1]} touch={_touched[0]},{_touched[1]} throttle={_throttle:F1} jumped={(_vehicle.mech != null ? Time.time - _vehicle.mech.jumpTime : -1):F1}s ago up={_vehicle.transform.up.y:F2} wheels={_vehicle.settings.height:F2}/{_vehicle.settings.groundDistance:F2} shots:");
            var guns = Extras(_vehicle);
            if (_vehicle.mech != null && _vehicle.mech.isMech) sb.Append($" primary@{_vehicle.mech.primaryAttack?.fireCooldown:F1} secondary@{_vehicle.mech.secondaryAttack?.fireCooldown:F1}");
            if (guns != null) foreach (var g in guns) sb.Append($" {g.fireInput}@{g.fireCooldown:F1}");
            return sb.ToString();
        }

        static Vector3 HandWorld(XrHandState h) => _rig.ToWorldPoint(h.GripPosition + Vector3.up * _rig.FloorOffset);

        static bool CanGrab => _control != null && _control.Available && Plugin.Cfg.PhysicalSteering.Value &&
            VRInputBridge.Active && !VRManager.Instance.MenuMode;

        static void PinHand(int i, XrHandState h)
        {
            var pose = _rig.ToWorld(new Pose(h.GripPosition + Vector3.up * _rig.FloorOffset, h.GripRotation));
            _handOnWheel[i] = new Pose(_control.Handle(i), pose.rotation);
        }

        static void UpdateCar(VRRig rig, XrHandState[] hands)
        {
            TouchButtons(rig, hands);
            float max = CarStyle == Style.Bars ? 35f : Mathf.Clamp(Plugin.Cfg.SteeringMaxAngle.Value, 1f, 179f);
            int held = 0, turning = 0;
            float change = 0;
            bool enabled = CanGrab;
            for (int i = 0; i < 2; i++)
            {
                var h = hands[i];
                if (!enabled || !h.PoseValid || !h.GripHeld) { _grab[i] = false; continue; }
                var hand = HandWorld(h);
                var axis = _control.Axis;
                var radial = _vehicle.transform.InverseTransformDirection(Vector3.ProjectOnPlane(hand - _control.Center, axis));
                if (!_grab[i])
                {
                    if (!h.GripDown || Vector3.Distance(hand, _control.Handle(i)) > .115f * rig.Scale) continue;
                    VRHaptics.Grab(i);
                    _grab[i] = true;
                }
                else if (radial.sqrMagnitude > .0004f && _previous[i].sqrMagnitude > .0004f)
                {
                    change += Vector3.SignedAngle(_previous[i], radial, _vehicle.transform.InverseTransformDirection(axis));
                    turning++;
                }
                _previous[i] = radial;
                held++;
            }
            var stick = hands[VRInputBridge.MoveHand].Stick;
            if (held > 0) _angle = Mathf.Clamp(_angle + change / Mathf.Max(turning, 1), -max, max);
            else _angle = Mathf.MoveTowards(_angle, Mathf.Abs(stick.x) > .15f ? stick.x * max : 0, 300 * Time.unscaledDeltaTime);
            _steer = _angle / max;
            _throttle = TriggerThrottle(hands);
            if (Mathf.Abs(_throttle) < .05f && held == 0) _throttle = stick.y;
            OverrideAxes = true;
            VRGameplay.LeftHandBusy = _grab[0];
            if (_control == null || !_control.Available) return;
            _control.Turn(Quaternion.AngleAxis(_angle, _control.Axis));
            for (int i = 0; i < 2; i++) if (_grab[i]) PinHand(i, hands[i]);
        }

        static GameObject FixedMuzzle => Current == Mode.Plane && (!_plane.weapon || _plane.weaponTurnSpeed <= 0)
            ? _plane.projectileExit : Current == Mode.Car && !_vehicle.weapon ? _vehicle.projectileExit : null;
        static bool HeadAim => Current == Mode.Turret ? _largeTurret || _gunHand < 0 :
            (Current == Mode.Car && _vehicle && _vehicle.weapon) ||
            (Current == Mode.Plane && _plane && _plane.weapon && _plane.weaponTurnSpeed > 0);

        // The reticle and the game's weapon ray must have the same origin as well as direction.
        public static bool AimRay(out Ray ray)
        {
            ray = default;
            if (_rig == null || !VRInputBridge.Active || VRManager.Instance.MenuMode ||
                Current == Mode.None || Current == Mode.Scooter) return false;
            int wh = GunHand;
            var muzzle = FixedMuzzle;
            if (muzzle)
            {
                ray = new Ray(muzzle.transform.position, muzzle.transform.forward);
                return true;
            }
            Pose pose;
            if ((Current == Mode.Car || Current == Mode.Plane) && !HeadAim) return false;
            if (HeadAim) pose = _rig.ToWorld(_rig.HeadLocal);
            else
            {
                var h = _rig.Hands?[wh];
                if (h == null || !h.PoseValid) return false;
                pose = _rig.ToWorld(new Pose(h.AimPosition + Vector3.up * _rig.FloorOffset, h.AimRotation));
            }
            ray = new Ray(pose.position, pose.rotation * Vector3.forward);
            return true;
        }

        public static bool IsMine(MonoBehaviour v) =>
            v != null && (v == _mount || v == _vehicle || v == _plane || v == _mechCar || v == _mechPlane || v == _turret);

        /// <summary>Mechs walk relative to the camera yaw: use the same basis as on-foot locomotion.</summary>
        public static bool VehicleMoveRotation(out Quaternion rot)
        {
            rot = Quaternion.identity;
            if (Current == Mode.Mount && _mount != null && VRInputBridge.Active && !VRManager.Instance.MenuMode)
            {
                rot = Quaternion.Euler(0, _rig.Origin.eulerAngles.y, 0);
                return true;
            }
            if (Current != Mode.Mech || !VRInputBridge.Active || VRManager.Instance.MenuMode) return false;
            if (_stickHeld) { rot = Quaternion.Euler(0, _heading, 0); return true; }
            if (TwinControls.Active)
            {
                rot = Quaternion.Euler(0, TwinControls.Heading, 0);
                return true;
            }
            if (TwinControls.Bound) return VRGameplay.TryGetMoveRotation(out rot);
            var hand = _rig?.Hands?[VRInputBridge.MoveHand];
            if (Plugin.Cfg.PhysicalSteering.Value && hand != null && hand.GripHeld && hand.PoseValid)
            {
                var forward = _rig.Origin.rotation * (hand.AimRotation * Vector3.forward);
                forward.y = 0;
                if (forward.sqrMagnitude > 0.01f) { rot = Quaternion.LookRotation(forward); return true; }
            }
            return VRGameplay.TryGetMoveRotation(out rot);
        }

        static float TriggerThrottle(XrHandState[] hands) => Mathf.Clamp(hands[1].Trigger - hands[0].Trigger, -1f, 1f);

        static void DetachCar()
        {
            _control?.Dispose(); _control = null;
            _vehicle = null; _plane = null; _cockpit = null;
            _flightDir = Vector3.zero;
            _angle = _bank = _steer = _throttle = 0;
            _pilot = -1; _stickHeld = _grab[0] = _grab[1] = false;
            _touched[0] = _touched[1] = _pressed = -1;
        }

        static float Deflection(float x) => Mathf.Sign(x) * Mathf.Clamp01((Mathf.Abs(x) - .075f) / .925f);

        static void ReadStick(VRRig rig, XrHandState[] hands, Transform vehicle,
            out float pitch, out float yaw, out float roll)
        {
            if (!CanGrab || CarStyle != Style.FlightStick) _pilot = -1;
            else
            {
                if (_pilot >= 0 && (!hands[_pilot].GripHeld || !hands[_pilot].PoseValid)) _pilot = -1;
                for (int i = 0; _pilot < 0 && i < 2; i++)
                {
                    var h = hands[i];
                    if (!h.PoseValid || !h.GripDown || Vector3.Distance(HandWorld(h), _control.Handle(i)) > .13f * rig.Scale) continue;
                    _pilot = i;
                    _neutral = h.GripPosition;
                    _neutralRotation = h.GripRotation;
                    VRHaptics.Grab(i);
                }
            }
            _stickHeld = _pilot >= 0;
            pitch = yaw = roll = 0;
            var frame = vehicle.rotation * (_control?.Frame ?? Quaternion.identity);
            var turn = Quaternion.identity;
            if (_stickHeld)
            {
                var h = hands[_pilot];
                var basis = Quaternion.Inverse(VRGameplay.SeatYaw(vehicle) * _control.Frame) * rig.Origin.rotation;
                var delta = basis * (h.GripPosition - _neutral);
                pitch = Deflection(delta.z / .14f);
                roll = Deflection(delta.x / .14f);
                var twist = basis * h.GripRotation * Quaternion.Inverse(_neutralRotation) * Quaternion.Inverse(basis);
                yaw = Deflection(Mathf.DeltaAngle(0, 2 * Mathf.Atan2(twist.y, twist.w) * Mathf.Rad2Deg) / 35f);
                turn = Quaternion.Euler(pitch * 16, yaw * 35, -roll * 16);
            }
            if (_control != null && _control.Available)
                _control.Turn(frame * turn * Quaternion.Inverse(frame));
            if (_stickHeld) PinHand(_pilot, hands[_pilot]);
            VRGameplay.LeftHandBusy = _pilot == 0;
        }

        // The BubbleJet is a mech to the game: it walks relative to a heading, and the triggers are its weapons.
        static float _heading;
        static void UpdateBubbleJet(VRRig rig, XrHandState[] hands)
        {
            bool held = _stickHeld;
            ReadStick(rig, hands, _mechCar.transform, out float push, out float twist, out float lateral);
            OverrideAxes = _stickHeld;
            _throttle = push;
            _steer = Mathf.Clamp(lateral + twist, -1, 1);
            if (!_stickHeld) return;
            if (!held) _heading = rig.Origin.eulerAngles.y;
            _heading += _steer * 95 * Time.deltaTime;
        }

        static void UpdatePlane(VRRig rig, XrHandState[] hands)
        {
            ReadStick(rig, hands, _plane.transform, out float pitch, out float yaw, out float roll);
            var stick = hands[VRInputBridge.MoveHand].Stick;
            if (!_stickHeld) { pitch = -stick.y; yaw = stick.x; }
            if (TwinControls.Active) { pitch = -TwinControls.Lift; yaw = TwinControls.Turn; }
            _bank = -roll * 50;
            _steer = yaw;
            if (_plane.onGround) _flightDir = _plane.transform.forward;
            else if (!VRManager.Instance.MenuMode && (_stickHeld || TwinControls.Active || stick.sqrMagnitude > .04f))
            {
                var angles = Quaternion.LookRotation(_flightDir).eulerAngles;
                float dt = Time.deltaTime;
                float elevation = Mathf.Clamp(Mathf.DeltaAngle(0, angles.x) + pitch * 65 * dt, -80, 80);
                _flightDir = Quaternion.Euler(elevation, angles.y + (yaw * 95 + roll * 40) * dt, 0) * Vector3.forward;
            }
            _throttle = TriggerThrottle(hands);
            OverrideAxes = true;
            if (TwinControls.Active && Mathf.Abs(_throttle) < .05f) _throttle = TwinControls.Travel;
            VRGameplay.LeftHandBusy = _pilot == 0 || TwinControls.Left;
        }

        /// <summary>Rotation the plane's FixedUpdate should see as "camera" (it flies toward camera forward).</summary>
        public static bool PlaneFlightRotation(VehiclePlaneContainer pc, out Quaternion rot)
        {
            rot = Quaternion.identity;
            if (!VRInputBridge.Active || VRManager.Instance.MenuMode || Current != Mode.Plane || pc != _plane || _flightDir.sqrMagnitude < 1e-4f) return false;
            if (_stickHeld && !pc.onGround) pc.tilt = Mathf.MoveTowards(pc.tilt, _bank, 150 * Time.fixedDeltaTime);
            rot = Quaternion.LookRotation(_flightDir, Vector3.up);
            return true;
        }

        // ================================================================ shared

        /// <summary>Called from VRInputBridge each frame to publish steering/throttle as game axes.</summary>
        public static void ApplyInput(XrHandState[] hands)
        {
            if (Current == Mode.Mech && (TwinControls.Active || _stickHeld))
            {
                VRInputBridge.Axis[(int)IT.AxisY] = _stickHeld ? _throttle : TwinControls.Travel;
                VRInputBridge.Axis[(int)IT.AxisX] = 0;
                return;
            }
            if (!Driving || Current == Mode.Mount) return;
            VRInputBridge.Axis[(int)IT.AxisX] = _steer;
            VRInputBridge.Axis[(int)IT.AxisY] = _throttle;
        }

        public static void FilterCarMove(UnityStandardAssets.Vehicles.Car.CarController car, ref float steering, ref float accel, ref float footbrake)
        {
            if (!VRInputBridge.Active || VRManager.Instance.MenuMode || Current != Mode.Car || _vehicle == null || car.gameObject != _vehicle.gameObject) return;
            if (_stickHeld || _grab[0] || _grab[1]) steering = _steer;     // direct, unsmoothed wheel angle while held
        }

        public static bool HandOverride(int hand, out Pose pose)
        {
            pose = default;
            if (TwinControls.Pin(hand, _rig, out pose)) return true;
            if (Current == Mode.Turret && hand == _gunHand && _handle)
            {
                pose = VRBody.NaturalPalm(_rig, hand);
                pose.position = _handle.position;
                return true;
            }
            if (CarStyle == Style.FlightStick ? hand != _pilot : Current != Mode.Car || !_grab[hand]) return false;
            pose = _handOnWheel[hand];
            return true;
        }

        public static void Release()
        {
            TwinControls.Release();
            VRDashboard.Release();
            _seatAnimator = null; _seatPlane = null; _seatCar = null; _seat = null;
            Classify(null);
            DetachCar(); _mechCar = null; _mechPlane = null; _turret = null; _mount = null;
            Current = Mode.None; OverrideAxes = false; VRGameplay.LeftHandBusy = false;
        }

        public static string Describe()
        {
            string phys = "";
            MonoBehaviour v = _vehicle ? _vehicle : _plane ? _plane : _mechCar ? (MonoBehaviour)_mechCar : _mechPlane;
            var rb = v ? v.GetComponent<Rigidbody>() : null;
            if (rb) phys = $" speed={rb.linearVelocity.magnitude:F1} up={v.transform.up.y:F2} kinematic={rb.isKinematic}";
            return Describe0() + phys;
        }

        static string Describe0() =>
            $"mode={Current} style={CarStyle} gunHand={_gunHand} headAim={HeadAim} dash={VRDashboard.Anchor} steer={_steer:F2} throttle={_throttle:F2} wheelAngle={_angle:F0} grab=[{_grab[0]},{_grab[1]}] pilot={_pilot} flightDir={_flightDir} stickHeld={_stickHeld}";

    }
}
