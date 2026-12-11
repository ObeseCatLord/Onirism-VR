using OnirismVR.VR;
using OnirismVR.XR;
using System.Collections.Generic;
using UnityEngine;

namespace OnirismVR.Game
{
    /// <summary>
    /// Finger tracking: Carol's fingers copy yours. With XR_EXT_hand_tracking (Index controllers' finger sensing via
    /// the controller data source, or optical hand tracking) every finger bone is aimed along the matching tracked
    /// joint, expressed relative to the palm, so the pose carries over whatever Carol's proportions. Without joint data
    /// the curls are estimated from the controller: trigger (index), grip (other fingers), thumb resting on a button.
    /// Runs after the arm IK, so the palm is final.
    /// </summary>
    public static class VRFingers
    {
        class Bone
        {
            public Transform T;
            public Vector3 LocalAxis;      // bone -> next bone, in the bone's own frame (constant)
            public Vector3 RestPalm;       // straight bind-pose direction, in the palm frame
            public Quaternion Prev; public bool HavePrev;
        }

        // [hand][finger 0 thumb..4 little][segment 0..2]
        static readonly Bone[][][] _bones = new Bone[2][][];
        static readonly Transform[] _palm = new Transform[2];
        static readonly Vector3[] _fingerDir = new Vector3[2], _palmNormal = new Vector3[2];
        static int _boundFor = -1;
        public static string Status = "unbound";

        static readonly HumanBodyBones[,] Humanoid =
        {
            { HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftLittleProximal },
            { HumanBodyBones.RightThumbProximal, HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightRingProximal, HumanBodyBones.RightLittleProximal },
        };
        // first XR joint of each finger chain (thumb starts at its metacarpal: Unity's thumb proximal is the CMC bone)
        static readonly int[] XrFirst = { XrHandTracking.ThumbMeta, XrHandTracking.IndexMeta + 1, XrHandTracking.MiddleMeta + 1, XrHandTracking.RingMeta + 1, XrHandTracking.LittleMeta + 1 };

        public static bool Tracked(int hand) => XrRuntime.Instance?.HandTracking != null && XrRuntime.Instance.HandTracking.Active[hand];

        static void Bind()
        {
            _boundFor = VRBody.BindCount;
            int found = 0;
            var anim = VRGameplay.Player != null ? VRGameplay.Player.anim : null;
            var names = new System.Text.StringBuilder();
            for (int h = 0; h < 2; h++)
            {
                _bones[h] = null;
                _palm[h] = VRBody.PalmBone(h);
                if (_palm[h] == null) continue;
                VRBody.PalmAxes(h, out _fingerDir[h], out _palmNormal[h]);
                var hand = new Bone[5][];
                if (anim != null && anim.isHuman)
                {
                    for (int f = 0; f < 5; f++)
                    {
                        var b0 = anim.GetBoneTransform(Humanoid[h, f]);
                        var b1 = anim.GetBoneTransform(Humanoid[h, f] + 1);
                        var b2 = anim.GetBoneTransform(Humanoid[h, f] + 2);
                        if (b0 != null && b1 != null && b2 != null) hand[f] = MakeChain(new[] { b0, b1, b2 });
                    }
                }
                else BindByHierarchy(h, hand);
                for (int f = 0; f < 5; f++) if (hand[f] != null) { found++; names.Append($" {(h == 0 ? "L" : "R")}{f}:{hand[f][0].T.name}x{hand[f].Length}"); }
                _bones[h] = hand;
                ComputeRest(h);
            }
            Status = $"bound {found} fingers:" + names;
            VRLog.Info("Fingers: " + Status);
        }

        static Bone[] MakeChain(Transform[] chain)
        {
            var bones = new Bone[chain.Length];
            for (int s = 0; s < chain.Length; s++)
            {
                Transform next = s + 1 < chain.Length ? chain[s + 1] : (chain[s].childCount > 0 ? chain[s].GetChild(0) : null);
                Vector3 axis = next != null ? next.localPosition : chain[s].localPosition;   // last bone without an end bone: like its parent
                bones[s] = new Bone { T = chain[s], LocalAxis = axis.sqrMagnitude > 1e-10f ? axis.normalized : Vector3.right };
            }
            return bones;
        }

        /// <summary>
        /// Rigs without a humanoid avatar (Carol's): every bone chain hanging off the palm (not a held item) is a finger.
        /// The one pointing furthest from the fingers' direction is the thumb; the rest are ordered across the hand from
        /// the thumb side and spread over index..little (a 3-finger cartoon hand gets index, middle and little).
        /// </summary>
        static void BindByHierarchy(int h, Bone[][] hand)
        {
            var palm = _palm[h];
            var chains = new List<Transform[]>();
            foreach (Transform c in palm)
            {
                if (c.GetComponent<Renderer>() != null || c.GetComponentInChildren<Weapon>(true) != null || c.GetComponentInChildren<MeleeWeapon>(true) != null) continue;
                var list = new List<Transform>();
                for (var t = c; t != null && list.Count < 3; t = t.childCount > 0 ? t.GetChild(0) : null)
                {
                    // finger bones are bare transforms; held items (gadgets, phones...) carry components
                    if (t.GetComponents<Component>().Length > 1) break;
                    list.Add(t);
                }
                if (list.Count >= 2) chains.Add(list.ToArray());
            }
            if (chains.Count == 0) return;
            Vector3 f = _fingerDir[h], n = _palmNormal[h];
            Vector3 Dir(Transform[] ch) => (Quaternion.Inverse(palm.rotation) * (ch[ch.Length - 1].position - ch[0].position)).normalized;
            Vector3 Root(Transform[] ch) => Quaternion.Inverse(palm.rotation) * (ch[0].position - palm.position);
            int thumb = -1;
            if (chains.Count >= 2)
            {
                float worst = -1f;
                for (int i = 0; i < chains.Count; i++) { float ang = Vector3.Angle(Dir(chains[i]), f); if (ang > worst) { worst = ang; thumb = i; } }
            }
            Vector3 lateral = Vector3.Cross(f, n).normalized;
            if (thumb >= 0 && Vector3.Dot(Root(chains[thumb]), lateral) < 0) lateral = -lateral;   // + = thumb side
            var rest = new List<Transform[]>();
            for (int i = 0; i < chains.Count; i++) if (i != thumb) rest.Add(chains[i]);
            rest.Sort((x, y) => Vector3.Dot(Root(y), lateral).CompareTo(Vector3.Dot(Root(x), lateral)));   // thumb side first
            if (thumb >= 0) hand[0] = MakeChain(chains[thumb]);
            int[][] slots = { new int[0], new[] { 2 }, new[] { 1, 3 }, new[] { 1, 2, 4 }, new[] { 1, 2, 3, 4 } };
            var use = slots[Mathf.Min(rest.Count, 4)];
            for (int i = 0; i < use.Length; i++) hand[use[i]] = MakeChain(rest[i]);
        }

        /// <summary>Straight finger directions from the mesh bind pose (relative to the palm), for estimated curls.</summary>
        static void ComputeRest(int h)
        {
            var hand = _bones[h];
            foreach (var smr in VRGameplay.Player.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                var bones = smr.bones; var mesh = smr.sharedMesh;
                if (bones == null || mesh == null) continue;
                var bp = mesh.bindposes;
                int pi = System.Array.IndexOf(bones, _palm[h]);
                if (pi < 0 || pi >= bp.Length) continue;
                var palmRot = bp[pi].inverse.rotation;
                bool any = false;
                for (int f = 0; f < 5; f++)
                {
                    if (hand[f] == null) continue;
                    int len = hand[f].Length;
                    for (int s = 0; s < len; s++)
                    {
                        int a = System.Array.IndexOf(bones, hand[f][s].T);
                        int b = s < len - 1 ? System.Array.IndexOf(bones, hand[f][s + 1].T) : -1;
                        if (s == len - 1) { b = a; a = System.Array.IndexOf(bones, hand[f][s - 1].T); }
                        if (a < 0 || b < 0 || a >= bp.Length || b >= bp.Length) continue;
                        var d = (Vector3)bp[b].inverse.GetColumn(3) - (Vector3)bp[a].inverse.GetColumn(3);
                        if (d.sqrMagnitude < 1e-12f) continue;
                        hand[f][s].RestPalm = Quaternion.Inverse(palmRot) * d.normalized;
                        any = true;
                    }
                }
                if (any) return;
            }
            // no bind data: straight along the palm's finger direction
            for (int f = 0; f < 5; f++) if (hand[f] != null) foreach (var b in hand[f]) b.RestPalm = _fingerDir[h];
        }

        public static void Invalidate() => _boundFor = -1;

        /// <summary>Poses one hand's fingers (call after that arm's IK).</summary>
        /// <summary>The hand is holding something: the grip has to be right, so tracking stays out of it.</summary>
        public static bool HoldingSomething(int h) =>
            VRWeapons.Holds(h) || VRGadgets.InHand(h) || VRGunExtras.MagHand == h
            || (VRGunExtras.Supporting && VRGunExtras.SupportHand == h);

        public static void Apply(VRRig rig, int h)
        {
            if (_boundFor != VRBody.BindCount) Bind();
            var hand = _bones[h]; var palm = _palm[h];
            if (hand == null || palm == null) return;
            if (HoldingSomething(h))
            {
                // the right hand keeps the game's own grip animation; the left one copies it, mirrored (the game only ever
                // animates the right hand holding things)
                if (h == 0) MirrorGrip();
                foreach (var chain in hand) if (chain != null) foreach (var b in chain) b.HavePrev = false;
                return;
            }
            if (!Plugin.Cfg.FingerTracking.Value) return;
            var st = rig.Hands?[h];
            var ht = XrRuntime.Instance?.HandTracking;
            bool tracked = ht != null && ht.Active[h];
            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 30f);
            // XR palm frame (z = towards the fingers, y = back of the hand) -> Carol's palm frame
            var map = Quaternion.LookRotation(_fingerDir[h], -_palmNormal[h]);
            Quaternion invXrPalm = tracked ? Quaternion.Inverse(ht.Rot[h][XrHandTracking.Palm]) : Quaternion.identity;
            bool holding = VRWeapons.Holds(h);
            for (int f = 0; f < 5; f++)
            {
                var chain = hand[f]; if (chain == null) continue;
                float curl = tracked || st == null ? 0f : EstimatedCurl(st, f, holding);
                float bend = 0f;
                for (int s = 0; s < chain.Length; s++)
                {
                    var b = chain[s]; if (b.T == null) continue;
                    Vector3 wantPalm;
                    if (tracked)
                    {
                        int j = XrFirst[f] + Mathf.Min(s, 2);
                        var d = ht.Pos[h][j + 1] - ht.Pos[h][j];
                        if (d.sqrMagnitude < 1e-10f) continue;
                        wantPalm = map * (invXrPalm * d.normalized);
                    }
                    else
                    {
                        // estimated: rest direction rolled toward the palm by the cumulative joint angles
                        bend += curl * (f == 0 ? (s == 0 ? 25f : s == 1 ? 35f : 45f) : (s == 0 ? 70f : s == 1 ? 95f : 65f));
                        var toward = f == 0 ? (_palmNormal[h] + _fingerDir[h] * 0.6f).normalized : _palmNormal[h];
                        var q = Quaternion.FromToRotation(b.RestPalm, toward);
                        q.ToAngleAxis(out _, out var axis);
                        wantPalm = Quaternion.AngleAxis(bend, axis) * b.RestPalm;
                    }
                    var want = palm.rotation * wantPalm;
                    var cur = b.T.rotation * b.LocalAxis;
                    b.T.rotation = Quaternion.FromToRotation(cur, want) * b.T.rotation;
                    var local = b.T.localRotation;
                    if (b.HavePrev) { local = Quaternion.Slerp(b.Prev, local, k); b.T.localRotation = local; }
                    b.Prev = local; b.HavePrev = true;
                }
            }
        }

        /// <summary>Dev: each finger joint of the left hand in its palm frame vs the right hand's mirrored (should match).</summary>
        public static string FistCheck()
        {
            var sb = new System.Text.StringBuilder();
            if (_bones[0] == null || _bones[1] == null || _palm[0] == null || _palm[1] == null) return "unbound";
            for (int f = 0; f < 5; f++)
            {
                var l = _bones[0][f]; var r = _bones[1][f]; if (l == null || r == null) continue;
                for (int i = 0; i < Mathf.Min(l.Length, r.Length); i++)
                {
                    var pl = _palm[0].InverseTransformPoint(l[i].T.position); var pr = _palm[1].InverseTransformPoint(r[i].T.position);
                    var ql = Quaternion.Inverse(_palm[0].rotation) * l[i].T.rotation; var qr = Quaternion.Inverse(_palm[1].rotation) * r[i].T.rotation;
                    sb.Append($"\n  f{f}.{i} {l[i].T.name}: L {pl:F3} R mirrored {new Vector3(pr.x, pr.y, -pr.z):F3}  L axis {ql * l[i].LocalAxis:F2} R axis mirrored {Vector3.Scale(qr * r[i].LocalAxis, new Vector3(1, 1, -1)):F2}");
                }
            }
            return sb.ToString();
        }

        /// <summary>Left fingers = the right hand's (animated, not yet tracked this frame) finger rotations, mirrored.</summary>
        static void MirrorGrip()
        {
            var l = _bones[0]; var r = _bones[1];
            if (l == null || r == null) return;
            for (int f = 0; f < 5; f++)
            {
                if (l[f] == null || r[f] == null) continue;
                int n = Mathf.Min(l[f].Length, r[f].Length);
                for (int s = 0; s < n; s++)
                {
                    var q = r[f][s].T.localRotation;
                    l[f][s].T.localRotation = new Quaternion(-q.x, -q.y, q.z, q.w);   // reflection through the local XY plane
                }
            }
        }

        static float EstimatedCurl(XrHandState s, int finger, bool holding)
        {
            switch (finger)
            {
                case 0: return s.ThumbTouch ? 0.75f : 0.2f;
                case 1: return Mathf.Max(s.TriggerTouch ? 0.35f : 0.1f, s.Trigger);
                default:
                    float g = holding ? Mathf.Max(0.85f, s.Grip) : Mathf.Max(s.Grip, 0.15f);
                    return finger == 4 ? Mathf.Min(1f, g * 1.05f) : g;
            }
        }
    }
}
