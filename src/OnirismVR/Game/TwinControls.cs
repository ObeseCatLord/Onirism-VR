using OnirismVR.VR;
using UnityEngine;

namespace OnirismVR.Game
{
    // Each hand drives its own lever. Keep the original scooter pivots and restore them on exit.
    static class TwinControls
    {
        sealed class Lever
        {
            public Transform Part, Base;
            public Quaternion Rest;
            public Vector3 Start, Position, Grip;
            public bool Held;
            public float Push, Lift;
        }
        static readonly Lever[] Arms = { new(), new() };
        static Transform root;
        static bool marine;
        public static bool Bound => Arms[0].Part && Arms[1].Part;
        public static bool Left => Arms[0].Held;
        public static bool Active => Left || Arms[1].Held;
        public static float Turn, Travel, Lift, Heading;
        public static bool Jump => Active && !marine && Lift > .65f;

        public static void Release()
        {
            foreach (var arm in Arms)
            {
                if (arm.Base) Object.Destroy(arm.Base.gameObject);
                if (arm.Part)
                {
                    if (marine) arm.Part.localRotation = arm.Rest;
                    else Object.Destroy(arm.Part.gameObject);
                }
                arm.Part = arm.Base = null;
                arm.Push = arm.Lift = 0;
                arm.Held = false;
            }
            root = null;
        }

        static void Bind(Transform owner)
        {
            Release();
            root = owner;
            if (!root) return;
            var kit = CockpitModels.Find(root);
            if (kit == null || (kit.Style != "Marine" && kit.Style != "Twin")) return;
            marine = kit.Style == "Marine";
            if (marine)
            {
                var seat = VRGameplay.Player.transform.parent;
                foreach (var mesh in root.GetComponentsInChildren<MeshFilter>())
                {
                    if (mesh.name != "Throttle_Joy_Right (1)" || !mesh.sharedMesh || mesh.sharedMesh.vertexCount != 884) continue;
                    int i = Vector3.Dot(mesh.transform.position - seat.position, root.right) < 0 ? 0 : 1;
                    Arms[i].Part = mesh.transform;
                }
            }
            for (int i = 0; i < 2; i++)
            {
                var arm = Arms[i];
                if (!marine)
                {
                    var p = kit.Offset;
                    if (i == 0) p.x = -p.x;
                    arm.Base = kit.Install(root, "StickSocket", p)?.transform;
                    arm.Part = kit.Install(root, "PilotGrip", p)?.transform;
                }
                if (!arm.Part) continue;
                arm.Grip = marine ? new Vector3(-.098f,.178f,0) : new Vector3(0,.142f,0);
                arm.Position = arm.Part.localPosition;
                arm.Rest = arm.Part.localRotation;
            }
        }

        static float Axis(float value) => Mathf.Sign(value) * Mathf.Clamp01((Mathf.Abs(value) - .08f) / .92f);

        public static void Update(Transform owner, VRRig rig)
        {
            if (root != owner || (!owner && Active)) Bind(owner);
            if (!Bound) return;
            bool enabled = Plugin.Cfg.PhysicalSteering.Value && VRInputBridge.Active && !VRManager.Instance.MenuMode;
            var basis = Quaternion.Inverse(VRGameplay.SeatYaw(root)) * rig.Origin.rotation;
            bool wasHeld = Active;
            int count = 0;
            for (int i = 0; i < 2; i++)
            {
                var h = rig.Hands[i];
                var arm = Arms[i];
                if (!enabled || !h.PoseValid || !h.GripHeld) arm.Held = false;
                else if (!arm.Held && h.GripDown && Vector3.Distance(arm.Part.TransformPoint(arm.Grip),
                    rig.ToWorldPoint(h.GripPosition + Vector3.up * rig.FloorOffset)) < .12f * rig.Scale)
                {
                    arm.Held = true;
                    arm.Start = h.GripPosition;
                    VRHaptics.Grab(i);
                }
                if (arm.Held) count++;
                var delta = arm.Held ? basis * (h.GripPosition - arm.Start) : Vector3.zero;
                float push = Axis(delta.z / .11f), lift = Axis(delta.y / .075f);
                if (push == arm.Push && lift == arm.Lift) continue;
                arm.Push = push;
                arm.Lift = lift;
                var parent = arm.Part.parent.rotation;
                var frame = Quaternion.Inverse(parent) * root.rotation;
                var turn = Quaternion.Euler(push * 30, 0, marine ? (2*i-1) * lift * 25 : 0);
                arm.Part.localRotation = frame * turn * Quaternion.Inverse(frame) * arm.Rest;
                if (!marine) arm.Part.localPosition = arm.Position + root.InverseTransformVector(root.up * (.014f * lift));
            }
            if (!Active) return;
            Turn = (Arms[0].Push - Arms[1].Push) / count;
            Travel = (Arms[0].Push + Arms[1].Push) / count;
            Lift = (Arms[0].Lift + Arms[1].Lift) / count;
            if (!marine && Lift < -.5f) Travel = 0;
            if (!wasHeld) Heading = rig.Origin.eulerAngles.y;
            Heading += Turn * 95 * Time.deltaTime;
        }

        public static bool Pin(int i, VRRig rig, out Pose pose)
        {
            pose = default;
            var arm = Arms[i];
            if (!arm.Held || !arm.Part) return false;
            pose = VRBody.NaturalPalm(rig, i);
            pose.position = arm.Part.TransformPoint(arm.Grip);
            return true;
        }
    }
}
