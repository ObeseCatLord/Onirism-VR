using OnirismVR.XR;
using UnityEngine;

namespace OnirismVR.VR
{
    /// <summary>
    /// Maps OpenXR tracking space into the game world. The origin transform is the tracking-space floor origin;
    /// its localScale is the world scale (game meters per real meter). Gameplay code moves/rotates the origin.
    /// </summary>
    public class VRRig
    {
        public readonly Transform Origin;
        public readonly Transform Head, LeftHand, RightHand, LeftAim, RightAim;
        public float Scale = 1f;
        public float Yaw;                          // degrees, origin yaw
        public float FloorOffset;                  // added to tracking Y when no STAGE space (LOCAL origin is at the head)

        public Pose HeadLocal;                     // tracking space (unscaled meters)
        public XrHandState[] Hands => XrRuntime.Instance?.Input?.Hands;
        public bool Tracking;

        public VRRig()
        {
            Origin = new GameObject("VROrigin").transform;
            Object.DontDestroyOnLoad(Origin.gameObject);
            Head = Make("Head"); LeftHand = Make("LeftGrip"); RightHand = Make("RightGrip");
            LeftAim = Make("LeftAim"); RightAim = Make("RightAim");
        }

        Transform Make(string n)
        {
            var t = new GameObject(n).transform;
            t.SetParent(Origin, false);
            return t;
        }

        /// <summary>Main thread, after xrWaitFrame. Updates head/hand transforms from tracking.</summary>
        public void UpdateTracking(XrRuntime xr)
        {
            KeepFloor(xr);
            Tracking = xr.HeadValid;
            if (xr.HeadValid)
            {
                HeadLocal = xr.Head;
                HeadLocal.position.y += FloorOffset;
                Head.localPosition = HeadLocal.position; Head.localRotation = HeadLocal.rotation;
            }
            var h = xr.Input.Hands;
            SetHand(LeftHand, LeftAim, h[0]); SetHand(RightHand, RightAim, h[1]);
        }

        /// <summary>Unscaled time the floor was last kept in place (the runtime moved its tracking origin).</summary>
        public float LastFloorFix = -100f;
        float _prevT, _prevHeadY, _floorSeen; bool _prevHeadOk;
        readonly float[] _prevHandY = new float[2]; readonly bool[] _prevHandOk = new bool[2];

        /// <summary>
        /// The runtime can move its tracking origin mid-game (Monado re-solving the lighthouse universe, a recenter):
        /// heights then jump, which would rescale the world and break crouch detection. The shift it reports is taken
        /// out, and so is an unannounced one: the head and every tracked controller jumping by the same height within one
        /// frame, faster than a body moves.
        /// </summary>
        void KeepFloor(XrRuntime xr)
        {
            if (FloorOffset != _floorSeen) _prevHeadOk = false;   // set from outside (VR start): not a jump
            if (xr.FloorShiftPending != 0f) { FloorOffset += xr.FloorShiftPending; xr.FloorShiftPending = 0f; LastFloorFix = Time.unscaledTime; }
            var h = xr.Input.Hands;
            float now = Time.unscaledTime, dt = now - _prevT;
            float headY = xr.Head.position.y + FloorOffset;
            if (xr.HeadValid && _prevHeadOk && dt > 0f && dt < 0.1f && Time.frameCount - VRDebugInput.HeadSetFrame > 2)
            {
                float dy = headY - _prevHeadY;
                if (Mathf.Abs(dy) > Mathf.Max(0.06f, 4f * dt))
                {
                    int valid = 0, agree = 0;
                    for (int i = 0; i < 2; i++)
                        if (h[i].PoseValid && _prevHandOk[i])
                        {
                            valid++;
                            if (Mathf.Abs(h[i].GripPosition.y + FloorOffset - _prevHandY[i] - dy) < 0.03f) agree++;
                        }
                    if ((valid > 0 && agree == valid) || (valid == 0 && Mathf.Abs(dy) > 0.15f))
                    {
                        FloorOffset -= dy; headY -= dy; LastFloorFix = now;
                        VRLog.Info($"Tracking origin jumped {dy * 100f:F0} cm (head and {valid} controller(s) together): floor kept in place");
                    }
                }
            }
            _prevT = now; _prevHeadOk = xr.HeadValid; _prevHeadY = headY; _floorSeen = FloorOffset;
            for (int i = 0; i < 2; i++) { _prevHandOk[i] = h[i].PoseValid; _prevHandY[i] = h[i].GripPosition.y + FloorOffset; }
        }

        void SetHand(Transform grip, Transform aim, XrHandState s)
        {
            if (!s.PoseValid) return;
            grip.localPosition = s.GripPosition + Vector3.up * FloorOffset; grip.localRotation = s.GripRotation;
            aim.localPosition = s.AimPosition + Vector3.up * FloorOffset; aim.localRotation = s.AimRotation;
        }

        public void SetOriginPose(Vector3 pos, float yaw)
        {
            Yaw = yaw;
            Origin.SetPositionAndRotation(pos, Quaternion.Euler(0, yaw, 0));
            Origin.localScale = Vector3.one * Scale;
        }

        /// <summary>Tracking-space pose -> world pose.</summary>
        public Pose ToWorld(Pose local) => new Pose(Origin.TransformPoint(local.position), Origin.rotation * local.rotation);
        public Vector3 ToWorldPoint(Vector3 local) => Origin.TransformPoint(local);
        public Vector3 ToWorldVector(Vector3 local) => Origin.TransformVector(local);
        public Pose ToLocal(Pose world) => new Pose(Origin.InverseTransformPoint(world.position), Quaternion.Inverse(Origin.rotation) * world.rotation);

        /// <summary>Places the origin so the HMD lands at <paramref name="headWorld"/> with the given yaw (height kept from floor).</summary>
        public void AlignHeadTo(Vector3 headWorldXZ, float floorY, float yaw)
        {
            var rot = Quaternion.Euler(0, yaw, 0);
            Vector3 headOffset = rot * new Vector3(HeadLocal.position.x, 0, HeadLocal.position.z) * Scale;
            SetOriginPose(new Vector3(headWorldXZ.x - headOffset.x, floorY, headWorldXZ.z - headOffset.z), yaw);
        }

        public float HeadYawLocal => HeadLocal.rotation.eulerAngles.y;
        public float HeadYawWorld => Yaw + HeadYawLocal;
    }
}
