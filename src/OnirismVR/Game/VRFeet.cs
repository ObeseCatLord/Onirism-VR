using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OnirismVR.VR;
using UnityEngine;
using IT = InputManager.InputType;

namespace OnirismVR.Game
{
    /// <summary>
    /// Puts the seated driver's feet on the pedals and presses them with the throttle, brake or rudder. The game's
    /// animation owns the rest of the body. Vehicles without a row in Pedals.csv keep its leg pose.
    /// </summary>
    static class VRFeet
    {
        enum Role { Gas, Brake, Clutch, RudderL, RudderR, RestL, RestR }

        sealed class Pedal
        {
            public Role Role;
            public Transform Hinge;       // null for a footrest
            public string Tint;
            public Quaternion Rest;
            public Vector3 Point;         // footrest: seat frame. Pedal: middle of the plate, seen from the hinge
            public float Swing;           // which way the plate turns: away from the driver
            public float Press, Tilt;     // footrest: how far the toes point up
        }

        sealed class Leg
        {
            public Transform Thigh, Shin, Foot;
            public float Upper, Lower;
            public Vector3 Ankle;         // the foot in the shin's frame, unsquashed
            public Vector3 Forward, Up;   // of the foot, in its bone's frame
            public float Ball, Sole;      // from the foot bone to the ball of the foot, and down to the sole
            public bool Valid => Thigh && Shin && Foot;
        }

        // Shared with model_trims.py: where the plate sits from its hinge, and how far it leans back.
        static readonly Vector3 Hung = new(0, -.072f, -.034f), Floor = new(0, .070f, -.034f);
        const float Lean = 38f, Travel = 13f;
        /// <summary>How far looking around may slide the hips back from the pedals.</summary>
        public const float Slack = .06f;
        public static bool Active => _root && _pedals.Count > 0;

        static readonly Dictionary<string, List<string[]>> Rows = Read();
        static readonly List<Pedal> _pedals = new();
        static readonly Leg[] _legs = { new Leg(), new Leg() };
        static Transform _root, _seat;
        static Quaternion _cab, _cabInSeat;
        static int _model = -1;
        static float _settled;   // seconds the driver has sat still in the seat; -1 once the pedals are fitted
        static float _onBrake;   // the right foot's way from the throttle (0) to the brake (1)

        static Dictionary<string, List<string[]>> Read()
        {
            var rows = new Dictionary<string, List<string[]>>();
            using var file = new StreamReader(typeof(VRFeet).Assembly.GetManifestResourceStream("Pedals.csv"));
            while (file.ReadLine() is string line)
            {
                var row = line.Trim().Split(',');
                if (row.Length < 7) continue;
                if (!rows.TryGetValue(row[0], out var list)) rows[row[0]] = list = new();
                list.Add(row);
            }
            return rows;
        }

        public static void Bind(Transform root)
        {
            Release();
            if (!Rows.TryGetValue(CockpitControl.Id(root.name), out var rows)) return;
            _root = root;
            _seat = CockpitModels.DriverSeat(root);
            if (!_seat) return;
            _cab = CockpitModels.Cab(root, _seat) * CockpitModels.Facing(root);
            _cabInSeat = Quaternion.Inverse(_seat.rotation) * _cab;
            foreach (var row in rows)
            {
                float At(int i) => float.Parse(row[i], CultureInfo.InvariantCulture);
                var at = new Vector3(At(3), At(4), At(5));
                var pedal = new Pedal { Role = (Role)System.Enum.Parse(typeof(Role), row[1], true), Point = at };
                if (row[2].Length > 0)
                {
                    var part = CockpitModels.Pedal(root, row[2], row[6], at);
                    if (!part) continue;
                    pedal.Hinge = part.transform; pedal.Tint = row[6];
                    pedal.Rest = pedal.Hinge.localRotation;
                    pedal.Point = row[2].StartsWith("PedalHung") ? Hung : Floor;
                    pedal.Swing = Mathf.Sign(pedal.Point.y);
                }
                else pedal.Tilt = At(6);
                _pedals.Add(pedal);
            }
        }

        public static void Release()
        {
            foreach (var p in _pedals) if (p.Hinge) Object.Destroy(p.Hinge.gameObject);
            _pedals.Clear();
            _root = _seat = null;
            _onBrake = _settled = 0;
        }

        static Pedal Find(Role role)
        {
            foreach (var p in _pedals) if (p.Role == role) return p;
            return null;
        }

        /// <summary>After the game's animation and before skinning.</summary>
        public static void Update()
        {
            if (!_root || _pedals.Count == 0) return;
            bool live = VRInputBridge.Active && !VRManager.Instance.MenuMode;
            float drive = live ? Mathf.Clamp(VRInputBridge.Axis[(int)IT.AxisY], -1, 1) : 0;
            float steer = live ? Mathf.Clamp(VRInputBridge.Axis[(int)IT.AxisX], -1, 1) : 0;
            float ease = 1 - Mathf.Exp(-14 * Time.deltaTime);
            foreach (var p in _pedals)
            {
                float goal = p.Role switch
                {
                    Role.Gas => drive, Role.Brake => -drive,
                    Role.RudderR => steer, Role.RudderL => -steer, _ => 0
                };
                // rudder pedals are linked: one comes back as the other goes forward
                goal = p.Role == Role.RudderL || p.Role == Role.RudderR ? goal : Mathf.Max(0, goal);
                p.Press = Mathf.Lerp(p.Press, goal, ease);
                if (p.Hinge) p.Hinge.localRotation = p.Rest * Quaternion.Euler(p.Press * Travel * p.Swing, 0, 0);
            }
            if (!Plugin.Cfg.ShowBody.Value || !VRGameplay.Player || VRGameplay.Player.transform.parent != _seat) return;
            if (_model != VRBody.BindCount || !_legs[0].Valid || !_legs[1].Valid) BindLegs();

            _cab = _seat.rotation * _cabInSeat;
            Pedal gas = Find(Role.Gas), brake = Find(Role.Brake);
            // With a clutch or a footrest on the left, the right foot works both pedals. Karts brake with the left.
            var left = Find(Role.RudderL) ?? Find(Role.Clutch) ?? Find(Role.RestL);
            bool shared = left != null && gas != null && brake != null;
            left ??= brake;
            var right = Find(Role.RudderR) ?? gas ?? Find(Role.RestR);
            if (_settled >= 0)
            {
                bool still = VRGameplay.Player.transform.localPosition.sqrMagnitude * _seat.lossyScale.sqrMagnitude < 1e-3f;
                _settled = still ? _settled + Time.deltaTime : 0;
                if (_settled > .6f)
                {
                    _settled = -1;
                    Extend(left, _legs[0]); Extend(right, _legs[1]);
                    if (shared) Extend(brake, _legs[1]);
                }
            }
            if (left != null) Place(_legs[0], left, null, 0, -1);
            if (shared)
            {
                float want = drive < -.05f ? 1 : drive > .05f ? 0 : Mathf.Round(_onBrake);
                _onBrake = Mathf.MoveTowards(_onBrake, want, 7 * Time.deltaTime);
            }
            else _onBrake = 0;
            if (right != null) Place(_legs[1], right, shared ? brake : null, _onBrake, 1);
        }

        /// <summary>Carol's legs are short: bolt a block on a pedal that is out of reach, as thick as needed.</summary>
        static void Extend(Pedal p, Leg leg)
        {
            if (p == null || !p.Hinge || !leg.Valid) return;
            // Measured with the pedal pressed down.
            var turn = p.Hinge.localRotation;
            p.Hinge.localRotation = p.Rest * Quaternion.Euler(Travel * p.Swing, 0, 0);
            Spot(p, out var point, out var foot);
            var normal = foot * Vector3.up;
            // Looking down at the pedals draws the hips back and lets them rise towards the game's seated pose.
            var slide = Quaternion.Inverse(_cab) * VRBody.SeatSlide;
            var hip = leg.Thigh.position + _cab * new Vector3(-slide.x, Mathf.Clamp(.015f - slide.y, 0, .08f), -slide.z - Slack);
            var from = point - foot * Vector3.forward * leg.Ball + normal * leg.Sole - hip;
            float reach = (leg.Upper + leg.Lower) * .96f, depth = 0;   // leaves the knee a little bent
            while (depth < .15f && (from + normal * depth).magnitude > reach) depth += .004f;
            var along = p.Hinge.InverseTransformVector(normal * depth);
            p.Hinge.localRotation = turn;
            if (depth < .008f) return;
            var block = CockpitModels.Pedal(_root, "PedalBlock", p.Tint, Vector3.zero);
            if (!block) return;
            var t = block.transform;
            t.SetParent(p.Hinge, true);
            t.localPosition = p.Point; t.localRotation = Quaternion.Euler(Lean, 0, 0);
            t.localScale = new Vector3(1, 1, depth / .05f);
            p.Point += along;
            VRLog.Info($"{_root.name} {p.Role} pedal extended by {depth:F3}");
        }

        static void Spot(Pedal p, out Vector3 point, out Quaternion foot)
        {
            if (p.Hinge)
            {
                point = p.Hinge.TransformPoint(p.Point);
                // toes up along the plate
                foot = p.Hinge.rotation * Quaternion.Euler(Lean - 90, 0, 0);
                return;
            }
            point = _seat.position + _cab * p.Point;
            foot = _cab * Quaternion.Euler(-p.Tilt, 0, 0);
        }

        static void Place(Leg leg, Pedal on, Pedal other, float t, int side)
        {
            if (!leg.Valid) return;
            // The crab's driving animation shortens the shins to hide them.
            if (leg.Ankle != Vector3.zero) { leg.Shin.localScale = Vector3.one; leg.Foot.localPosition = leg.Ankle; }
            Spot(on, out var point, out var rot);
            if (other != null && t > 0)
            {
                Spot(other, out var p2, out var r2);
                float s = Mathf.SmoothStep(0, 1, t);
                point = Vector3.Lerp(point, p2, s) + _cab * new Vector3(0, .012f, -.03f) * Mathf.Sin(s * Mathf.PI);
                rot = Quaternion.Slerp(rot, r2, s);
            }
            // The ball of the foot rests on the point.
            var target = point - rot * Vector3.forward * leg.Ball + rot * Vector3.up * leg.Sole;
            var hip = leg.Thigh.position;
            var to = target - hip;
            float a = leg.Upper, b = leg.Lower;
            float d = Mathf.Clamp(to.magnitude, Mathf.Abs(a - b) + 1e-3f, (a + b) * .995f);
            var dir = to.normalized;
            // Knees up and slightly apart.
            var hint = Vector3.ProjectOnPlane(_cab * new Vector3(.22f * side, 1, .25f), dir).normalized;
            float cos = Mathf.Clamp((a * a + d * d - b * b) / (2 * a * d), -1, 1);
            var knee = hip + a * (dir * cos + hint * Mathf.Sqrt(1 - cos * cos));
            var ankle = hip + dir * d;
            leg.Thigh.rotation = Quaternion.FromToRotation(leg.Shin.position - hip, knee - hip) * leg.Thigh.rotation;
            leg.Shin.rotation = Quaternion.FromToRotation(leg.Foot.position - leg.Shin.position, ankle - leg.Shin.position) * leg.Shin.rotation;
            leg.Foot.rotation = rot * Quaternion.Inverse(Quaternion.LookRotation(leg.Forward, leg.Up));
        }

        static void BindLegs()
        {
            _model = VRBody.BindCount;
            var player = VRGameplay.Player.transform;
            var anim = VRGameplay.Player.anim;
            for (int i = 0; i < 2; i++)
            {
                var leg = _legs[i];
                leg.Thigh = leg.Shin = leg.Foot = null;
                if (anim && anim.isHuman)
                {
                    leg.Thigh = anim.GetBoneTransform(i == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                    leg.Shin = anim.GetBoneTransform(i == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                    leg.Foot = anim.GetBoneTransform(i == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                }
                else
                {
                    string s = i == 0 ? "lthigh" : "rthigh";
                    foreach (var t in player.GetComponentsInChildren<Transform>(false))
                        if (t.name.ToLowerInvariant().EndsWith(s) && t.childCount > 0) { leg.Thigh = t; break; }
                    leg.Shin = Child(leg.Thigh, "calf");
                    leg.Foot = Child(leg.Shin, "foot");
                }
                if (!leg.Valid) continue;
                leg.Ankle = Vector3.zero;
                Measure(leg, player);
                if (leg.Ankle != Vector3.zero) { leg.Shin.localScale = Vector3.one; leg.Foot.localPosition = leg.Ankle; }
                leg.Upper = Vector3.Distance(leg.Thigh.position, leg.Shin.position);
                leg.Lower = Vector3.Distance(leg.Shin.position, leg.Foot.position);
            }
            VRLog.Info($"Legs bound: {(_legs[0].Valid && _legs[1].Valid ? "" : "INCOMPLETE ")}thigh={_legs[1].Upper:F3} shin={_legs[1].Lower:F3} ball={_legs[1].Ball:F3} sole={_legs[1].Sole:F3}");
        }

        static Transform Child(Transform parent, string part)
        {
            if (parent) foreach (Transform t in parent) if (t.name.ToLowerInvariant().Contains(part)) return t;
            return null;
        }

        // The foot bone's axes and size, from the outfit's bind pose.
        static void Measure(Leg leg, Transform player)
        {
            float s = player.lossyScale.y;
            leg.Forward = Quaternion.Inverse(leg.Foot.rotation) * player.forward;
            leg.Up = Quaternion.Inverse(leg.Foot.rotation) * player.up;
            leg.Ball = .13f * s; leg.Sole = .02f * s;
            float reach = 0, drop = 0; bool axes = false;
            foreach (var smr in player.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                var mesh = smr.sharedMesh; var bones = smr.bones;
                int k = bones == null || !mesh ? -1 : System.Array.IndexOf(bones, leg.Foot);
                if (k < 0 || k >= mesh.bindposeCount) continue;
                var bind = mesh.bindposes[k];
                int shin = System.Array.IndexOf(bones, leg.Shin);
                if (leg.Ankle == Vector3.zero && leg.Foot.parent == leg.Shin && shin >= 0 && shin < mesh.bindposeCount)
                    leg.Ankle = (mesh.bindposes[shin] * bind.inverse).GetColumn(3);
                var rot = bind.rotation;
                var f = rot * smr.transform.InverseTransformDirection(player.forward);
                var u = rot * smr.transform.InverseTransformDirection(player.up);
                if (!axes) { leg.Forward = f.normalized; leg.Up = u.normalized; axes = true; }
                if (!mesh.isReadable) continue;
                var weights = mesh.boneWeights; var verts = mesh.vertices;
                float scale = leg.Foot.lossyScale.y;
                for (int i = 0; i < weights.Length; i++)
                {
                    int bone = weights[i].boneIndex0;
                    if (bone < 0 || bone >= bones.Length || !bones[bone] || !bones[bone].IsChildOf(leg.Foot)) continue;
                    var v = bind.MultiplyPoint3x4(verts[i]) * scale;
                    reach = Mathf.Max(reach, Vector3.Dot(v, leg.Forward));
                    drop = Mathf.Max(drop, -Vector3.Dot(v, leg.Up));
                }
            }
            if (reach > .05f * s && reach < .5f * s) { leg.Ball = reach * .72f; leg.Sole = Mathf.Clamp(drop, 0, .25f * s); }
        }

        internal static string Describe()
        {
            if (!_root) return "no pedals";
            var sb = new System.Text.StringBuilder($"brakeFoot={_onBrake:F2}");
            var inv = Quaternion.Inverse(_cab);
            foreach (var p in _pedals)
            {
                Spot(p, out var point, out _);
                var q = inv * (point - _seat.position);
                sb.Append($" | {p.Role} press={p.Press:F2} at {q:F3}");
            }
            for (int i = 0; i < 2; i++)
                if (_legs[i].Valid)
                {
                    var leg = _legs[i];
                    var ball = leg.Foot.position + leg.Foot.rotation * (leg.Forward * leg.Ball - leg.Up * leg.Sole);
                    sb.Append($" | {(i == 0 ? "L" : "R")} ball {inv * (ball - _seat.position):F3} hip {inv * (leg.Thigh.position - _seat.position):F3} stretch={Vector3.Distance(leg.Thigh.position, leg.Foot.position) / (leg.Upper + leg.Lower):F2}");
                }
            return sb.ToString();
        }
    }
}
