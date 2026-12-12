using OnirismVR.VR;
using OnirismVR.XR;
using UnityEngine;
using IT = InputManager.InputType;

namespace OnirismVR.Game
{
    /// <summary>
    /// Immersive vehicle controls.
    ///  * Cars/boats/buggies (VehicleContainer driver): a virtual steering wheel in front of the seat. Grab it with
    ///    either/both grips and turn it. Right trigger = throttle, left trigger = brake/reverse; left stick steers
    ///    when no hand is on the wheel.
    ///  * Planes (VehiclePlaneContainer driver): hold the right grip and point the controller where you want to fly
    ///    (release to hold course). Triggers = throttle up/down, left stick X steers while taxiing.
    ///  * Scooters (ride-on gadgets): grip with both hands to hold the handlebars; turning the bars steers.
    /// </summary>
    public static class VRVehicles
    {
        public enum Mode { None, Car, Plane, Scooter, Mech, Turret }
        public enum Style { Wheel, Handlebar }
        public static Style CarStyle = Style.Wheel;
        public static Mode Current;
        public static bool Driving => Current == Mode.Car || Current == Mode.Plane;
        public static bool OverrideAxes;       // InputManager AxisX/AxisY come from us
        public static float Steer => _steer;
        public static float Throttle => _throttle;

        // car
        static VehicleContainer _vehicle;
        static Transform _wheelRoot;           // wheel center, +Z = vehicle forward (tilted toward the driver)
        static LineRenderer _rim, _spokes;
        static float _angle;                   // current wheel angle (deg, + = right)
        static readonly bool[] _grab = new bool[2];
        static readonly float[] _grabStartHandAngle = new float[2];
        static float _grabStartWheelAngle;
        static readonly Pose[] _handOnWheel = new Pose[2];
        static float _steer, _throttle;
        static Vector3 _wheelSeatPos;          // wheel center in the driver's yaw-only seat frame
        static VRRig _rig;
        // mech / turret
        static VehicleContainer _mechCar, _turret;
        static VehiclePlaneContainer _mechPlane;
        // plane
        static VehiclePlaneContainer _plane;
        static Vector3 _flightDir;
        static bool _stickHeld;
        static LineRenderer _guide;
        // scooter
        static bool _bars;
        static LineRenderer _barLine;

        public static void Update(VRRig rig, XrRuntime xr)
        {
            _rig = rig;
            var cam = VRGameplay.Cam;
            var pt = VRGameplay.Player.transform;

            // ---- which vehicle (if any) are we driving / riding / manning?
            VehicleContainer v = null; VehiclePlaneContainer pl = null;
            _mechCar = null; _mechPlane = null; _turret = null;
            var carol = VRGameplay.Carol;
            if (cam != null && cam.inVehicle && cam.vehicle != null)
            {
                var vc = cam.vehicle;
                bool driver = vc.GetDriver() == carol;
                bool inside = pt.IsChildOf(vc.transform);
                if (vc.chairMode) { if (driver || inside) _turret = vc; }
                else if (vc.mechType || (vc.mech != null && vc.mech.isMech)) { if (driver) _mechCar = vc; }
                else if (driver) v = vc;
                else if (inside && vc.weapon != null) _turret = vc;      // passenger gunner seat
            }
            else if (cam != null && cam.inPlane && cam.plane != null && cam.plane.sitPoints != null && cam.plane.sitPoints.Count > 0
                     && cam.plane.sitPoints[0] != null && pt.parent == cam.plane.sitPoints[0].transform)
            {
                if (cam.plane.mech != null && cam.plane.mech.isMech) _mechPlane = cam.plane; else pl = cam.plane;
            }
            bool scooter = v == null && pl == null && _mechCar == null && _mechPlane == null && _turret == null && carol != null && carol.onScooter;

            if (v != _vehicle) { DetachCar(); if (v != null) AttachCar(v, rig); }
            if (pl != _plane) { _plane = pl; if (pl != null) { _flightDir = pl.transform.forward; VRLog.Info($"Flying {pl.name}: hold right grip and point to steer"); } }
            var prevMode = Current;
            if (_guide != null && pl == null) _guide.enabled = false;
            Current = v != null ? Mode.Car : pl != null ? Mode.Plane : (_mechCar != null || _mechPlane != null) ? Mode.Mech
                    : _turret != null ? Mode.Turret : scooter ? Mode.Scooter : Mode.None;
            if (Current != prevMode && (Current == Mode.Mech || Current == Mode.Turret))
                VRLog.Info($"{Current}: {(_mechCar ? _mechCar.name : _mechPlane ? _mechPlane.name : _turret ? _turret.name : "?")} - point the right controller to aim, trigger fires");
            if (!scooter && !(Current == Mode.Car && CarStyle == Style.Handlebar)) SetBars(false);

            var hands = rig.Hands;
            switch (Current)
            {
                case Mode.Car: UpdateCar(rig, xr, hands); break;
                case Mode.Plane: UpdatePlane(rig, xr, hands); break;
                case Mode.Scooter: UpdateScooter(rig, xr, hands); break;
                case Mode.Mech:
                case Mode.Turret: OverrideAxes = false; VRGameplay.LeftHandBusy = false; break;
                default: OverrideAxes = false; VRGameplay.LeftHandBusy = false; break;
            }
        }

        // ================================================================ car

        static Vector3 WheelLocal(Vector3 world) => Quaternion.Inverse(_wheelRoot.rotation) * (world - _wheelRoot.position);
        static Vector3 HandWorld(XrHandState h) => _rig.ToWorldPoint(h.GripPosition + Vector3.up * _rig.FloorOffset);

        static void UpdateCar(VRRig rig, XrRuntime xr, XrHandState[] hands)
        {
            if (CarStyle == Style.Handlebar) { UpdateHandlebarVehicle(rig, xr, hands); return; }
            PlaceWheel();
            float radius = Plugin.Cfg.SteeringWheelRadius.Value * rig.Scale;
            for (int i = 0; i < 2; i++)
            {
                var h = hands[i];
                Vector3 local = WheelLocal(HandWorld(h));
                bool near = Mathf.Abs(new Vector2(local.x, local.y).magnitude - radius) < 0.12f * rig.Scale && Mathf.Abs(local.z) < 0.15f * rig.Scale;
                if (!_grab[i] && h.PoseValid && h.GripDown && near && Plugin.Cfg.PhysicalSteering.Value)
                {
                    _grab[i] = true; VRHaptics.Grab(i);
                    RebaseGrabs(hands);
                }
                else if (_grab[i] && (!h.GripHeld || !h.PoseValid || !Plugin.Cfg.PhysicalSteering.Value)) { _grab[i] = false; RebaseGrabs(hands); }
            }

            int grabbing = (_grab[0] ? 1 : 0) + (_grab[1] ? 1 : 0);
            float max = Mathf.Clamp(Plugin.Cfg.SteeringMaxAngle.Value, 1f, 179f);
            if (grabbing > 0)
            {
                float sum = 0;
                for (int i = 0; i < 2; i++)
                {
                    if (!_grab[i]) continue;
                    Vector3 local = WheelLocal(HandWorld(hands[i]));
                    sum += Mathf.DeltaAngle(_grabStartHandAngle[i], Mathf.Atan2(local.x, local.y) * Mathf.Rad2Deg);
                }
                _angle = Mathf.Clamp(_grabStartWheelAngle + sum / grabbing, -max, max);
            }
            else
            {
                float stick = hands[VRInputBridge.MoveHand].Stick.x;   // self-centering; stick fallback
                _angle = Mathf.Abs(stick) > 0.15f ? Mathf.MoveTowards(_angle, stick * max, 400f * Time.unscaledDeltaTime)
                                                  : Mathf.MoveTowards(_angle, 0, 220f * Time.unscaledDeltaTime);
            }
            _steer = Mathf.Clamp(_angle / max, -1f, 1f);
            _throttle = TriggerThrottle(hands);
            if (Mathf.Abs(_throttle) < 0.05f && grabbing == 0) _throttle = Mathf.Clamp(hands[VRInputBridge.MoveHand].Stick.y, -1f, 1f);
            OverrideAxes = true;
            VRGameplay.LeftHandBusy = _grab[0];

            for (int i = 0; i < 2; i++)
            {
                if (!_grab[i]) continue;
                float a = (_grabStartHandAngle[i] + (_angle - _grabStartWheelAngle)) * Mathf.Deg2Rad;
                Vector3 rim = _wheelRoot.position + _wheelRoot.rotation * new Vector3(Mathf.Sin(a) * radius, Mathf.Cos(a) * radius, 0);
                var grip = rig.ToWorld(new Pose(hands[i].GripPosition + Vector3.up * rig.FloorOffset, hands[i].GripRotation));
                _handOnWheel[i] = new Pose(rim, grip.rotation);
            }
            DrawWheel(radius);
        }

        /// <summary>Jetski / seascooter / snowmobile / bikes: grip with both hands and turn the bars.</summary>
        static void UpdateHandlebarVehicle(VRRig rig, XrRuntime xr, XrHandState[] hands)
        {
            bool both = Plugin.Cfg.PhysicalSteering.Value && hands[0].GripHeld && hands[1].GripHeld && hands[0].PoseValid && hands[1].PoseValid;
            if (both && !_bars) { VRHaptics.Grab(0); VRHaptics.Grab(1); }
            SetBars(both);
            float max = 1f;
            if (both)
            {
                var pt = VRGameplay.Player.transform;
                Vector3 l = HandWorld(hands[0]), r = HandWorld(hands[1]);
                Vector3 bar = r - l; bar.y = 0;
                float angle = Vector3.SignedAngle(Vector3.ProjectOnPlane(pt.right, Vector3.up), bar, Vector3.up);
                _steer = Mathf.Clamp(angle / 35f, -max, max);
                if (_barLine != null) { _barLine.SetPosition(0, l); _barLine.SetPosition(1, r); _barLine.widthMultiplier = 0.02f * rig.Scale; }
            }
            else
            {
                float stick = hands[VRInputBridge.MoveHand].Stick.x;
                _steer = Mathf.Abs(stick) > 0.15f ? stick : Mathf.MoveTowards(_steer, 0, 4f * Time.unscaledDeltaTime);
            }
            _throttle = TriggerThrottle(hands);
            if (Mathf.Abs(_throttle) < 0.05f && !both) _throttle = Mathf.Clamp(hands[VRInputBridge.MoveHand].Stick.y, -1f, 1f);
            OverrideAxes = true;
            VRGameplay.LeftHandBusy = both;
        }

        static readonly string[] HandlebarNames = { "jetski", "seascooter", "snowmobile", "bike", "moto", "quad", "sled", "scooter" };
        static Style StyleFor(GameObject go)
        {
            var n = go.name.ToLowerInvariant();
            foreach (var k in HandlebarNames) if (n.Contains(k)) return Style.Handlebar;
            return Style.Wheel;
        }

        /// <summary>Rotation vehicle weapons/turrets should see as "camera": the right controller's pointing, unless
        /// that hand is busy steering (then the head aims, as in the flat game).</summary>
        public static bool VehicleAimRotation(out Quaternion rot)
        {
            rot = Quaternion.identity;
            if (_rig == null || Current == Mode.None || Current == Mode.Scooter) return false;
            int wh = VRInputBridge.WeaponHand;
            var h = _rig.Hands?[wh];
            if (h == null || !h.PoseValid) return false;
            if (Current == Mode.Car && (_grab[wh] || (CarStyle == Style.Handlebar && _bars))) return false;
            rot = _rig.ToWorld(new Pose(h.AimPosition + Vector3.up * _rig.FloorOffset, h.AimRotation)).rotation;
            return true;
        }

        public static bool IsMine(MonoBehaviour v) =>
            v != null && (v == _vehicle || v == _plane || v == _mechCar || v == _mechPlane || v == _turret);

        /// <summary>Mechs walk relative to the camera yaw: use the same basis as on-foot locomotion.</summary>
        public static bool VehicleMoveRotation(out Quaternion rot)
        {
            rot = Quaternion.identity;
            if (Current != Mode.Mech || !VRInputBridge.Active || VRManager.Instance.MenuMode) return false;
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

        static void RebaseGrabs(XrHandState[] hands)
        {
            _grabStartWheelAngle = _angle;
            for (int i = 0; i < 2; i++)
            {
                Vector3 local = WheelLocal(HandWorld(hands[i]));
                _grabStartHandAngle[i] = Mathf.Atan2(local.x, local.y) * Mathf.Rad2Deg;
            }
        }

        static void AttachCar(VehicleContainer v, VRRig rig)
        {
            _vehicle = v;
            _steer = _angle = 0; _grab[0] = _grab[1] = false;
            if (_wheelRoot == null) CreateVisual();
            var pt = VRGameplay.Player.transform;
            var yaw = VRGameplay.SeatYaw(pt);
            var head = rig.ToWorld(rig.HeadLocal);
            Vector3 pos = head.position + yaw * new Vector3(0, -0.32f * rig.Scale, 0.42f * rig.Scale);
            _wheelSeatPos = Quaternion.Inverse(yaw) * (pos - pt.position);
            _wheelRoot.SetParent(null, true);
            PlaceWheel();
            CarStyle = StyleFor(v.gameObject);
            _wheelRoot.gameObject.SetActive(Plugin.Cfg.PhysicalSteering.Value && CarStyle == Style.Wheel);
            VRLog.Info($"Driving {v.name}: {(CarStyle == Style.Wheel ? "virtual steering wheel attached" : "handlebars (grip with both hands)")}");
        }

        /// <summary>Keep the wheel in the driver's yaw-only seat frame (same frame as the seated play space).</summary>
        static void PlaceWheel()
        {
            var pt = VRGameplay.Player.transform;
            var yaw = VRGameplay.SeatYaw(pt);
            _wheelRoot.SetPositionAndRotation(pt.position + yaw * _wheelSeatPos, yaw * Quaternion.Euler(-25f, 0, 0));
        }

        static void DetachCar()
        {
            if (_wheelRoot != null) _wheelRoot.gameObject.SetActive(false);
            _vehicle = null;
            _grab[0] = _grab[1] = false;
        }

        // ================================================================ plane

        static void UpdatePlane(VRRig rig, XrRuntime xr, XrHandState[] hands)
        {
            int wh = VRInputBridge.WeaponHand;
            var h = hands[wh];
            if (h.GripDown) VRHaptics.Grab(wh);
            _stickHeld = h.GripHeld && h.PoseValid;
            if (_stickHeld)
            {
                var aim = rig.ToWorld(new Pose(h.AimPosition + Vector3.up * rig.FloorOffset, h.AimRotation));
                Vector3 target = aim.rotation * Vector3.forward;
                _flightDir = Vector3.Slerp(_flightDir, target, 1f - Mathf.Exp(-6f * Time.deltaTime)).normalized;
            }
            _steer = Mathf.Clamp(hands[VRInputBridge.MoveHand].Stick.x, -1f, 1f);
            if (_stickHeld && _plane.onGround)
            {
                Vector3 heading = Vector3.ProjectOnPlane(_plane.transform.forward, Vector3.up);
                Vector3 target = Vector3.ProjectOnPlane(_flightDir, Vector3.up);
                if (target.sqrMagnitude > 0.01f)
                    _steer = Mathf.Clamp(Vector3.SignedAngle(heading, target, Vector3.up) / 35f, -1f, 1f);
            }
            _throttle = TriggerThrottle(hands);
            // guide line: where the craft is heading (bright while you hold the stick)
            if (_guide == null)
            {
                var go = new GameObject("OnirismVR_FlightGuide"); Object.DontDestroyOnLoad(go);
                _guide = go.AddComponent<LineRenderer>();
                _guide.positionCount = 2; _guide.useWorldSpace = true;
                _guide.material = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default"));
                _guide.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            _guide.enabled = h.PoseValid;
            var from = rig.ToWorldPoint(h.AimPosition + Vector3.up * rig.FloorOffset);
            _guide.SetPosition(0, from); _guide.SetPosition(1, from + _flightDir * (1.2f * rig.Scale));
            _guide.widthMultiplier = 0.006f * rig.Scale;
            var c = _stickHeld ? new Color(0.5f, 0.9f, 1f, 0.9f) : new Color(0.5f, 0.9f, 1f, 0.25f);
            _guide.startColor = c; _guide.endColor = new Color(c.r, c.g, c.b, 0f);
            OverrideAxes = true;
            VRGameplay.LeftHandBusy = false;
        }

        /// <summary>Rotation the plane's FixedUpdate should see as "camera" (it flies toward camera forward).</summary>
        public static bool PlaneFlightRotation(VehiclePlaneContainer pc, out Quaternion rot)
        {
            rot = Quaternion.identity;
            if (!VRInputBridge.Active || VRManager.Instance.MenuMode || Current != Mode.Plane || pc != _plane || _flightDir.sqrMagnitude < 1e-4f) return false;
            rot = Quaternion.LookRotation(_flightDir, Vector3.up);
            return true;
        }

        // ================================================================ scooter

        static void UpdateScooter(VRRig rig, XrRuntime xr, XrHandState[] hands)
        {
            OverrideAxes = false;
            VRGameplay.LeftHandBusy = false;
            bool both = Plugin.Cfg.PhysicalSteering.Value && hands[0].GripHeld && hands[1].GripHeld && hands[0].PoseValid && hands[1].PoseValid;
            if (both && !_bars) { VRHaptics.Grab(0); VRHaptics.Grab(1); }
            SetBars(both);
            if (!both) return;
            var pt = VRGameplay.Player.transform;
            Vector3 l = HandWorld(hands[0]), r = HandWorld(hands[1]);
            Vector3 bar = r - l; bar.y = 0;
            float angle = Vector3.SignedAngle(Vector3.ProjectOnPlane(pt.right, Vector3.up), bar, Vector3.up);
            // Pushing the right grip forward (bar rotates counter-clockwise seen from above) turns left.
            _steer = Mathf.Clamp(angle / 40f, -1f, 1f);
            _throttle = 1f;
            if (_barLine != null) { _barLine.SetPosition(0, l); _barLine.SetPosition(1, r); _barLine.widthMultiplier = 0.02f * rig.Scale; }
        }

        static void SetBars(bool on)
        {
            _bars = on;
            if (on && _barLine == null)
            {
                var go = new GameObject("OnirismVR_Handlebar"); Object.DontDestroyOnLoad(go);
                _barLine = go.AddComponent<LineRenderer>();
                _barLine.positionCount = 2; _barLine.useWorldSpace = true;
                _barLine.material = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default"));
                _barLine.startColor = _barLine.endColor = new Color(0.12f, 0.12f, 0.14f, 1f);
                _barLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            if (_barLine != null && _barLine.enabled != on) _barLine.enabled = on;
        }

        /// <summary>CarolController.Update postfix: handlebar steering for ride-on gadgets.</summary>
        public static void ApplyScooter(CarolController c)
        {
            if (Current != Mode.Scooter || !_bars || !VRInputBridge.Active || VRManager.Instance.MenuMode) return;
            c.travelRotation = Quaternion.Euler(0, c.transform.eulerAngles.y, 0);
            c.axisX = _steer;
            c.axisY = _throttle;
        }

        // ================================================================ shared

        /// <summary>Called from VRInputBridge each frame to publish steering/throttle as game axes.</summary>
        public static void ApplyInput(XrHandState[] hands)
        {
            if (!Driving) return;
            VRInputBridge.Axis[(int)IT.AxisX] = _steer;
            VRInputBridge.Axis[(int)IT.AxisY] = _throttle;
        }

        public static void FilterCarMove(UnityStandardAssets.Vehicles.Car.CarController car, ref float steering, ref float accel, ref float footbrake)
        {
            if (!VRInputBridge.Active || VRManager.Instance.MenuMode || Current != Mode.Car || _vehicle == null || car.gameObject != _vehicle.gameObject) return;
            if (_bars || _grab[0] || _grab[1]) steering = _steer;     // direct, unsmoothed wheel angle while held
        }

        public static bool HandOverride(int hand, out Pose pose)
        {
            pose = default;
            if (Current != Mode.Car || !_grab[hand]) return false;
            pose = _handOnWheel[hand];
            return true;
        }

        public static void Release()
        {
            if (_guide != null) _guide.enabled = false;
            _stickHeld = false;
            _steer = _throttle = 0;
            DetachCar(); _plane = null; _mechCar = null; _mechPlane = null; _turret = null; SetBars(false);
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
            $"mode={Current} style={CarStyle} steer={_steer:F2} throttle={_throttle:F2} wheelAngle={_angle:F0} grab=[{_grab[0]},{_grab[1]}] bars={_bars} flightDir={_flightDir} stickHeld={_stickHeld}";

        static float _rimRadius;
        static void CreateVisual()
        {
            _rimRadius = -1f;
            _wheelRoot = new GameObject("OnirismVR_SteeringWheel").transform;
            Object.DontDestroyOnLoad(_wheelRoot.gameObject);
            var mat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default"));
            _rim = NewLine("Rim", mat, 49, true);
            _spokes = NewLine("Spokes", mat, 5, false);
            _wheelRoot.gameObject.SetActive(false);
        }

        static LineRenderer NewLine(string n, Material m, int count, bool loop)
        {
            var go = new GameObject(n); go.transform.SetParent(_wheelRoot, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false; lr.loop = loop; lr.positionCount = count; lr.material = m;
            lr.startColor = lr.endColor = new Color(0.12f, 0.12f, 0.14f, 1f);
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return lr;
        }

        static void DrawWheel(float radius)
        {
            if (_rim == null || !_wheelRoot.gameObject.activeSelf) return;
            float s = _wheelRoot.lossyScale.x > 0 ? 1f / _wheelRoot.lossyScale.x : 1f;
            float r = radius * s;
            float rot = _angle * Mathf.Deg2Rad;
            if (_rimRadius != r)
            {
                _rimRadius = r;
                for (int i = 0; i < 49; i++)
                {
                    float a = i / 48f * Mathf.PI * 2f;
                    _rim.SetPosition(i, new Vector3(Mathf.Sin(a) * r, Mathf.Cos(a) * r, 0));
                }
            }
            _rim.widthMultiplier = 0.028f * radius / Mathf.Max(Plugin.Cfg.SteeringWheelRadius.Value, 0.01f);
            _spokes.SetPosition(0, Rot(new Vector3(-r, 0, 0), rot));
            _spokes.SetPosition(1, Vector3.zero);
            _spokes.SetPosition(2, Rot(new Vector3(r, 0, 0), rot));
            _spokes.SetPosition(3, Vector3.zero);
            _spokes.SetPosition(4, Rot(new Vector3(0, -r, 0), rot));
            _spokes.widthMultiplier = _rim.widthMultiplier * 0.8f;
        }

        static Vector3 Rot(Vector3 p, float a) => new Vector3(p.x * Mathf.Cos(a) + p.y * Mathf.Sin(a), -p.x * Mathf.Sin(a) + p.y * Mathf.Cos(a), 0);
    }
}
