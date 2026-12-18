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
        static VehicleContainer _mechCar, _turret, _mount, _classified;
        static bool _creature, _stationaryGun, _largeTurret;
        static Transform _handle, _seat;
        static VehicleContainer _seatCar;
        static VehiclePlaneContainer _seatPlane;
        static int _gunHand = -1;
        static Animator _seatAnimator;
        static int _vehicleLayer;
        static readonly int VehicleNumber = Animator.StringToHash("VehicleNumber");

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
        }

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
                if (t.IsChildOf(VRGameplay.Player.transform)) continue;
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

            if (v != _vehicle || pl != _plane || (!v && !pl && _control != null))
            {
                DetachCar();
                _vehicle = v; _plane = pl;
                if (pl) _flightDir = pl.transform.forward;
                if (v || pl) _control = CockpitControl.Bind(v ? v.transform : pl.transform);
            }
            Current = _mount != null ? Mode.Mount : v != null ? Mode.Car : pl != null ? Mode.Plane : (_mechCar != null || _mechPlane != null) ? Mode.Mech
                    : _turret != null ? Mode.Turret : scooter ? Mode.Scooter : Mode.None;
            var hands = rig.Hands;
            if (Current != Mode.Turret) _gunHand = -1;
            if (Current == Mode.Mount) _steer = _throttle = _angle = 0f;
            TwinControls.Update(_mechCar ? _mechCar.transform : _mechPlane ? _mechPlane.transform :
                _plane ? _plane.transform : null, rig);
            VRDashboard.Update(rig, _vehicle ?? _mechCar ?? _turret, _plane ?? _mechPlane);
            switch (Current)
            {
                case Mode.Car:
                    if (CarStyle == Style.FlightStick) UpdateBubbleJet(rig, hands);
                    else UpdateCar(rig, hands);
                    break;
                case Mode.Plane: UpdatePlane(rig, hands); break;
                case Mode.Scooter: OverrideAxes = false; VRGameplay.LeftHandBusy = false; break;
                case Mode.Turret:
                    UpdateTurret(hands);
                    VRGameplay.LeftHandBusy = _gunHand == 0;
                    OverrideAxes = false;
                    break;
                case Mode.Mount:
                case Mode.Mech: OverrideAxes = TwinControls.Active; VRGameplay.LeftHandBusy = TwinControls.Left; break;
                default: OverrideAxes = false; VRGameplay.LeftHandBusy = false; break;
            }
        }

        // ================================================================ car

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
            float max = CarStyle == Style.Bars ? 35f : Mathf.Clamp(Plugin.Cfg.SteeringMaxAngle.Value, 1f, 179f);
            int held = 0;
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
                    change += Vector3.SignedAngle(_previous[i], radial, _vehicle.transform.InverseTransformDirection(axis));
                _previous[i] = radial;
                held++;
            }
            var stick = hands[VRInputBridge.MoveHand].Stick;
            if (held > 0) _angle = Mathf.Clamp(_angle + change / held, -max, max);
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
            _vehicle = null; _plane = null;
            _flightDir = Vector3.zero;
            _angle = _bank = _steer = _throttle = 0;
            _pilot = -1; _stickHeld = _grab[0] = _grab[1] = false;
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

        // BubbleJet uses CarController despite the cockpit and backwards-facing seat.
        static void UpdateBubbleJet(VRRig rig, XrHandState[] hands)
        {
            ReadStick(rig, hands, _vehicle.transform, out float push, out float twist, out float lateral);
            var stick = hands[VRInputBridge.MoveHand].Stick;
            _steer = _stickHeld ? Mathf.Clamp(lateral + twist, -1, 1) : stick.x;
            _throttle = TriggerThrottle(hands);
            if (Mathf.Abs(_throttle) < .05f) _throttle = _stickHeld ? push : stick.y;
            OverrideAxes = true;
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
            if (Current == Mode.Mech && TwinControls.Active)
            {
                VRInputBridge.Axis[(int)IT.AxisY] = TwinControls.Travel;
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
            MonoBehaviour v = (MonoBehaviour)_vehicle ?? (MonoBehaviour)_plane ?? (MonoBehaviour)_mechCar ?? _mechPlane;
            var rb = v ? v.GetComponent<Rigidbody>() : null;
            if (rb) phys = $" speed={rb.linearVelocity.magnitude:F1} up={v.transform.up.y:F2} kinematic={rb.isKinematic}";
            return Describe0() + phys;
        }

        static string Describe0() =>
            $"mode={Current} style={CarStyle} gunHand={_gunHand} headAim={HeadAim} dash={VRDashboard.Anchor} steer={_steer:F2} throttle={_throttle:F2} wheelAngle={_angle:F0} grab=[{_grab[0]},{_grab[1]}] pilot={_pilot} flightDir={_flightDir} stickHeld={_stickHeld}";

    }
}
