using System.Collections.Generic;
using OnirismVR.VR;
using UnityEngine;

namespace OnirismVR.Game
{
    /// <summary>
    /// First-person full body: the game keeps animating Carol (legs, locomotion, seated poses); after
    /// animation we turn the body toward the head, IK both arms onto the controllers and hide the head
    /// locally so the eyes can sit inside it.
    /// </summary>
    public static class VRBody
    {
        class Arm
        {
            public Transform Upper, Fore, Hand, Palm;   // Palm = weapon socket (may equal Hand)
            public float LenUpper, LenFore;
            public Quaternion PalmFromAim = Quaternion.identity;   // palm bone rotation relative to the controller aim pose
            public Vector3 FingerDir = new Vector3(-1, 0, 0), PalmNormal = new Vector3(0, -1, 0);   // palm bone frame
            public bool Valid => Upper && Fore && Hand;
        }

        static readonly Arm[] _arms = { new Arm(), new Arm() };
        static Transform _head, _hide;   // _hide = bone collapsed for your eyes (the neck when there is one)
        static Vector3 _headScale;
        static bool _headHidden;
        static readonly List<Renderer> _hair = new List<Renderer>();
        static bool _bound;
        static Entity _boundTo;
        static float _nextRebind;

        /// <summary>Palm rotation as animated by the game this frame (before our IK), and whether the animator drives it.</summary>
        public static readonly Quaternion[] AnimPalmRot = { Quaternion.identity, Quaternion.identity };
        public static readonly bool[] PalmAnimated = new bool[2];
        static readonly Quaternion[] _ikPalmRot = { Quaternion.identity, Quaternion.identity };
        public static Quaternion PalmFromAim(int hand) => _arms[hand].PalmFromAim;
        public static void PalmAxes(int hand, out Vector3 fingers, out Vector3 palmNormal) { fingers = _arms[hand].FingerDir; palmNormal = _arms[hand].PalmNormal; }

        // spine: hips -> spine -> chest -> upper chest -> neck. The game animates the legs and hips; the chain above
        // is bent/twisted so the neck sits under your real head.
        static readonly List<Transform> _spine = new List<Transform>();
        static Transform _neck;
        static Vector3 _neckFromEye;   // neck relative to the eye point, Carol's frame (world units at bind scale / lossy scale)
        public static string SpineInfo = "";

        public static void Invalidate() { RestoreHead(); _bound = false; }
        public static void Release() { RestoreHead(); }

        public static Transform Forearm(int hand) => _arms[hand].Fore;
        public static Transform PalmBone(int hand) => _arms[hand].Palm != null ? _arms[hand].Palm : _arms[hand].Hand;

        /// <summary>Increments on every (re)bind, e.g. after an outfit swap.</summary>
        public static int BindCount;
        /// <summary>Increments only when Carol's model (head bone) changes, not on hair/accessory reloads.</summary>
        public static int ModelVersion;
        static Transform _lastModelHead;
        static GameObject _boundHair; static int _boundHairChildren;
        static float _nextHairCheck;
        static int _bindFailures;
        static readonly List<Renderer> _hairCheck = new List<Renderer>();

        /// <summary>The game loads hairstyles and accessories asynchronously (and on outfit swaps): rebind when they change.</summary>
        static bool HairChanged()
        {
            if (Time.unscaledTime < _nextHairCheck) return false;
            _nextHairCheck = Time.unscaledTime + 0.5f;
            var h = VRGameplay.Inv != null ? VRGameplay.Inv.currentHairstyle : null;
            if (h != _boundHair) return true;
            if (h == null) return false;
            h.GetComponentsInChildren(true, _hairCheck);
            return _hairCheck.Count != _boundHairChildren;
        }

        static void Bind()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();   // reads every outfit mesh: its cost goes in the log
            _bound = true; BindCount++; _boundTo = VRGameplay.Player;
            RestoreHead();
            foreach (var arm in _arms) { arm.Upper = arm.Fore = arm.Hand = arm.Palm = null; }
            var inv = VRGameplay.Inv; var anim = VRGameplay.Player.anim;
            _head = inv.Head() != null ? inv.Head().transform : null;
            if (_head != null && !_head.gameObject.activeInHierarchy)
            {
                // stale reference after an outfit swap: use the active bone of the same name in Carol's current model
                var name = _head.name; _head = null;
                foreach (var t in VRGameplay.Player.GetComponentsInChildren<Transform>(false))
                    if (t.name == name) { _head = t; break; }
            }
            if (anim != null && anim.isHuman)
            {
                Fill(_arms[0], anim.GetBoneTransform(HumanBodyBones.LeftUpperArm), anim.GetBoneTransform(HumanBodyBones.LeftLowerArm), anim.GetBoneTransform(HumanBodyBones.LeftHand));
                Fill(_arms[1], anim.GetBoneTransform(HumanBodyBones.RightUpperArm), anim.GetBoneTransform(HumanBodyBones.RightLowerArm), anim.GetBoneTransform(HumanBodyBones.RightHand));
                if (_head == null) _head = anim.GetBoneTransform(HumanBodyBones.Head);
            }
            if (_head != _lastModelHead) { _lastModelHead = _head; ModelVersion++; }
            if (!_arms[0].Valid) FillFromChain(_arms[0], inv.UpperArmL(), inv.PalmL());
            if (!_arms[1].Valid) FillFromChain(_arms[1], inv.UpperArmR(), inv.PalmR());
            // Outfit swaps can leave Inventory.armBone pointing at a bone outside the current palm's chain:
            // derive the arm from the palm upward instead (by name, else parent/grandparent).
            if (!_arms[0].Valid) FillFromPalm(_arms[0], inv.PalmL());
            if (!_arms[1].Valid) FillFromPalm(_arms[1], inv.PalmR());
            _arms[0].Palm = inv.PalmL() != null ? inv.PalmL().transform : _arms[0].Hand;
            _arms[1].Palm = inv.PalmR() != null ? inv.PalmR().transform : _arms[1].Hand;
            foreach (var a in _arms)
                if (a.Valid) { a.LenUpper = Vector3.Distance(a.Upper.position, a.Fore.position); a.LenFore = Vector3.Distance(a.Fore.position, a.Hand.position); }
            for (int i = 0; i < 2; i++) if (_arms[i].Valid) ComputePalmMapping(_arms[i], i);

            _hair.Clear();
            _boundHair = inv.currentHairstyle;
            if (_boundHair != null) _boundHair.GetComponentsInChildren(true, _hair);
            _boundHairChildren = _hair.Count;
            // Collapse from the neck: outfit collars, hoods and helmets are often weighted to the neck and would otherwise
            // fill the first-person view (bomb suit, hazmat...). Arms hang off the collarbones, not the neck.
            _hide = _head;
            for (var t = _head != null ? _head.parent : null; t != null && t != VRGameplay.Player.transform; t = t.parent)
            {
                var n = t.name.ToLowerInvariant();
                if (n.Contains("neck")) { _hide = t; continue; }
                break;
            }
            BindSpine(anim);
            // head gear (helmets, hats, masks...) that isn't skinned to the head: decided from how the mesh is rigged, never
            // from the current pose (a crouch or an odd animation frame must not turn the body into "head gear"):
            // most vertices weighted to the neck/head bones, or lying above the neck in the bind pose
            int gear = 0;
            if (_hide != null)
            {
                var headBones = new HashSet<Transform>(_hide.GetComponentsInChildren<Transform>(true));
                var up = VRGameplay.Player.transform.up;
                foreach (var smr in VRGameplay.Player.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    var mesh = smr.sharedMesh;
                    if (mesh == null || _hair.Contains(smr) || !mesh.isReadable) continue;
                    var bones = smr.bones; if (bones == null || bones.Length == 0) continue;
                    var weights = mesh.boneWeights; int n = weights.Length;
                    if (n == 0) continue;
                    int onHead = 0;
                    for (int i = 0; i < n; i++) { int bi = weights[i].boneIndex0; if (bi >= 0 && bi < bones.Length && bones[bi] != null && headBones.Contains(bones[bi])) onHead++; }
                    bool gearMesh = onHead > n * 0.7f;
                    if (!gearMesh)
                    {
                        int ni = System.Array.IndexOf(bones, _hide); var bp = mesh.bindposes;
                        if (ni >= 0 && ni < bp.Length)
                        {
                            Vector3 upMesh = smr.transform.InverseTransformDirection(up).normalized;
                            float neckH = Vector3.Dot((Vector3)bp[ni].inverse.GetColumn(3), upMesh);
                            var verts = mesh.vertices; int above = 0;
                            for (int i = 0; i < verts.Length; i++) if (Vector3.Dot(verts[i], upMesh) > neckH) above++;
                            gearMesh = verts.Length > 0 && above > verts.Length * 0.85f;
                        }
                    }
                    if (gearMesh) { _hair.Add(smr); gear++; }
                }
            }
            VRLog.Info($"Body bound: hide={N(_hide)}, head gear={gear}, human={(anim ? anim.isHuman : false)}, head={N(_head)}, L=[{N(_arms[0].Upper)},{N(_arms[0].Fore)},{N(_arms[0].Hand)},{N(_arms[0].Palm)}] " +
                       $"R=[{N(_arms[1].Upper)},{N(_arms[1].Fore)},{N(_arms[1].Hand)},{N(_arms[1].Palm)}] hair={_hair.Count} ({sw.Elapsed.TotalMilliseconds:F1} ms)");
        }

        static string N(Object o) => o ? o.name : "-";

        /// <summary>
        /// Maps the controller onto Carol's palm bone from her bind pose (T-pose): the fingers continue the arm
        /// (forearm -> palm, else straight out sideways) and the palm faces the floor. In VR the fingers point along
        /// the controller's aim ray and the palm faces inward (OpenXR: right palm -X, left palm +X), i.e. your real
        /// hand pose holding the controller, independent of how the rig's bones happen to be oriented.
        /// </summary>
        static void ComputePalmMapping(Arm a, int side)
        {
            Transform palm = a.Palm != null ? a.Palm : a.Hand;
            Vector3 fLocal = new Vector3(-1, 0, 0), nLocal = new Vector3(0, -1, 0);   // Carol's rig, as measured
            string how = "default";
            foreach (var smr in VRGameplay.Player.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                var bones = smr.bones; var mesh = smr.sharedMesh;
                if (bones == null || mesh == null) continue;
                var bp = mesh.bindposes;
                int pi = System.Array.IndexOf(bones, palm);
                if (pi < 0 || pi >= bp.Length) continue;
                var palmBind = bp[pi].inverse;                                  // palm -> mesh space at bind time
                Vector3 palmPos = palmBind.GetColumn(3);
                Quaternion palmRot = palmBind.rotation;
                Vector3 meshDown = smr.transform.InverseTransformDirection(-VRGameplay.Player.transform.up).normalized;
                int fi = System.Array.IndexOf(bones, a.Fore);
                Vector3 fMesh;
                if (fi >= 0 && fi < bp.Length) { fMesh = palmPos - (Vector3)bp[fi].inverse.GetColumn(3); how = "bind forearm->palm"; }
                else { fMesh = Vector3.ProjectOnPlane(palmPos, meshDown); fMesh = Vector3.Project(fMesh, smr.transform.InverseTransformDirection(VRGameplay.Player.transform.right)); how = "bind sideways"; }
                if (fMesh.sqrMagnitude < 1e-8f) continue;
                var f = Quaternion.Inverse(palmRot) * fMesh.normalized;
                var n = Vector3.ProjectOnPlane(Quaternion.Inverse(palmRot) * meshDown, f);
                if (n.sqrMagnitude < 1e-6f) continue;
                fLocal = f.normalized; nLocal = n.normalized;
                break;
            }
            a.FingerDir = fLocal; a.PalmNormal = nLocal;
            Vector3 palmFacing = side == 1 ? Vector3.left : Vector3.right;   // aim/grip space
            a.PalmFromAim = Quaternion.Euler(Plugin.Cfg.HandPitch.Value, 0, 0) * Quaternion.LookRotation(Vector3.forward, palmFacing)
                            * Quaternion.Inverse(Quaternion.LookRotation(fLocal, nLocal));
            VRLog.Info($"Hand {(side == 0 ? "L" : "R")} mapping via {how}: fingers={fLocal} palmNormal={nLocal}");
        }

        static Mesh _bake;

        /// <summary>
        /// How far in front of Carol's origin (world units, along her forward) the visible outfit reaches around eye
        /// height, ignoring the hidden head/neck, the arms and the hair: the eyes must sit in front of that. -1 = nothing.
        /// </summary>
        public static float FrontClearance(float eyeHeight, float s)
        {
            var p = VRGameplay.Player != null ? VRGameplay.Player.transform : null;
            if (p == null || _hide == null) return -1f;
            if (_bake == null) _bake = new Mesh();
            float best = -1f;
            var skip = new HashSet<Transform>();
            foreach (var t in _hide.GetComponentsInChildren<Transform>(true)) skip.Add(t);
            foreach (var a in _arms) if (a.Upper != null) foreach (var t in a.Upper.GetComponentsInChildren<Transform>(true)) skip.Add(t);
            var position = p.position;
            var right = p.right;
            var forward = p.forward;
            float eyeY = position.y + eyeHeight;
            foreach (var smr in p.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (!smr.enabled || smr.sharedMesh == null || _hair.Contains(smr)) continue;
                var bones = smr.bones; var bw = smr.sharedMesh.boneWeights;
                try { smr.BakeMesh(_bake, true); } catch { continue; }
                var verts = _bake.vertices;
                var m = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                bool weights = bw != null && bw.Length == verts.Length && bones != null;
                for (int i = 0; i < verts.Length; i++)
                {
                    if (weights)
                    {
                        int bi = bw[i].boneIndex0;
                        if (bi >= 0 && bi < bones.Length && bones[bi] != null && skip.Contains(bones[bi])) continue;
                    }
                    var w = m.MultiplyPoint3x4(verts[i]);
                    if (Mathf.Abs(w.y - eyeY) > 0.12f * s) continue;
                    var d = w - position;
                    if (Mathf.Abs(Vector3.Dot(d, right)) > 0.14f * s) continue;
                    best = Mathf.Max(best, Vector3.Dot(d, forward));
                }
            }
            foreach (var mf in p.GetComponentsInChildren<MeshFilter>(false))
            {
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled || mf.sharedMesh == null || skip.Contains(mf.transform) || _hair.Contains(mr)) continue;
                if (VRGameplay.Inv != null && ((VRGameplay.Inv.activeWeapon != null && mf.transform.IsChildOf(VRGameplay.Inv.activeWeapon.transform))
                    || (VRGameplay.Inv.pickedMelee != null && mf.transform.IsChildOf(VRGameplay.Inv.pickedMelee.transform)))) continue;
                Vector3[] verts;
                try { verts = mf.sharedMesh.vertices; } catch { continue; }   // non-readable mesh: use its bounds
                var m = mf.transform.localToWorldMatrix;
                if (verts == null || verts.Length == 0) { var b = mr.bounds; verts = new[] { mf.transform.InverseTransformPoint(b.center + forward * Vector3.Dot(b.extents, new Vector3(Mathf.Abs(forward.x), Mathf.Abs(forward.y), Mathf.Abs(forward.z)))) }; }
                foreach (var v in verts)
                {
                    var w = m.MultiplyPoint3x4(v);
                    if (Mathf.Abs(w.y - eyeY) > 0.12f * s) continue;
                    var d = w - position;
                    if (Mathf.Abs(Vector3.Dot(d, right)) > 0.14f * s) continue;
                    best = Mathf.Max(best, Vector3.Dot(d, forward));
                }
            }
            if (Plugin.Cfg.DevCommands.Value)
            {
                var names = new List<string>();
                foreach (var r in p.GetComponentsInChildren<Renderer>(false)) if (r.enabled && r.bounds.max.y > eyeY - 0.3f * s && !skip.Contains(r.transform)) names.Add($"{r.name}({r.GetType().Name},{r.bounds.center - p.position})");
                VRLog.Info("Outfit renderers near eye level: " + string.Join("; ", names));
            }
            return best;
        }

        /// <summary>World pose the palm bone should take for the controller of <paramref name="hand"/>.</summary>
        public static Pose NaturalPalm(VRRig rig, int hand)
        {
            var h = rig.Hands[hand];
            var aimRot = rig.Origin.rotation * h.AimRotation;
            return new Pose(rig.ToWorldPoint(h.GripPosition + Vector3.up * rig.FloorOffset), aimRot * _arms[hand].PalmFromAim);
        }

        static void Fill(Arm a, Transform u, Transform f, Transform h) { a.Upper = u; a.Fore = f; a.Hand = h; }

        static void FillFromPalm(Arm a, GameObject palmGo)
        {
            if (palmGo == null) return;
            var palm = palmGo.transform;
            Transform fore = null, upper = null;
            for (var t = palm.parent; t != null && (fore == null || upper == null); t = t.parent)
            {
                var n = t.name.ToLowerInvariant();
                if (fore == null && (n.Contains("forearm") || n.Contains("lowerarm") || n.Contains("elbow"))) fore = t;
                else if (fore != null && upper == null && (n.Contains("upperarm") || n.Contains("uparm") || n.EndsWith("arm"))) upper = t;
                if (n.Contains("spine") || n.Contains("pelvis") || n.Contains("ribcage")) break;
            }
            if (fore == null && palm.parent != null) fore = palm.parent;
            if (upper == null && fore != null && fore.parent != null) upper = fore.parent;
            if (fore != null && upper != null) { a.Upper = upper; a.Fore = fore; a.Hand = palm; }
        }

        /// <summary>Upper arm -> ... -> palm socket: forearm is the upper arm's child on the path, hand is the next.</summary>
        static void FillFromChain(Arm a, GameObject upper, GameObject palm)
        {
            if (upper == null || palm == null) return;
            var path = new List<Transform>();
            for (var t = palm.transform; t != null; t = t.parent) { path.Add(t); if (t == upper.transform) break; }
            path.Reverse();
            if (path.Count < 3 || path[0] != upper.transform) return;
            a.Upper = path[0]; a.Fore = path[1]; a.Hand = path.Count >= 4 ? path[2] : path[path.Count - 1];
        }

        public static void Update(VRRig rig)
        {
            // Bones are resolved by Inventory.Initialize a little after spawn (and again on outfit swaps): retry until valid.
            if (!_bound || _boundTo != VRGameplay.Player || HairChanged()
                || ((!_arms[0].Valid || !_arms[1].Valid || _head == null || !_head.gameObject.activeInHierarchy || !_arms[1].Hand.gameObject.activeInHierarchy) && Time.unscaledTime >= _nextRebind))
            {
                if (_boundTo != VRGameplay.Player) _bindFailures = 0;
                Bind();
                // an outfit that never yields valid arms: retries back off (each bind reads every outfit mesh, ~5 ms)
                bool ok = _arms[0].Valid && _arms[1].Valid && _head != null;
                _bindFailures = ok ? 0 : _bindFailures + 1;
                _nextRebind = Time.unscaledTime + Mathf.Min(1f * (1 << Mathf.Min(_bindFailures, 5)), 30f);
            }
            if (!Plugin.Cfg.ShowBody.Value) return;
            var hands = rig.Hands;
            if (hands == null) return;

            if (!VRGameplay.Seated) TurnBodyTowardHead(rig);
            AlignSpineToHead(rig);   // seated too: the driving poses lean the chest into your view
            if (VRGameplay.Seated) VRFeet.Update();

            for (int i = 0; i < 2; i++)
            {
                var pb = PalmBone(i);
                if (pb != null)
                {
                    AnimPalmRot[i] = pb.rotation;
                    PalmAnimated[i] = Quaternion.Angle(pb.rotation, _ikPalmRot[i]) > 0.05f;   // the animator rewrote it this frame
                }
                if (!hands[i].PoseValid || !_arms[i].Valid) continue;
                if (i == 0 && VRGameplay.LeftHandBusy && VRVehicles.HandOverride(0, out var p0)) { SolveArm(_arms[i], p0, rig, i); continue; }
                if (i == 1 && VRVehicles.HandOverride(1, out var p1)) { SolveArm(_arms[i], p1, rig, i); continue; }
                var target = NaturalPalm(rig, i);
                if (VRClimb.HandAnchor(i, out var hold)) target.position = hold;   // the hand stays on the hold you grabbed
                VRWeapons.AdjustPalm(rig, i, ref target);
                SolveArm(_arms[i], target, rig, i);
                if (pb != null) _ikPalmRot[i] = pb.rotation;
                VRFingers.Apply(rig, i);
            }
        }

        static void BindSpine(Animator anim)
        {
            _spine.Clear(); _neck = null;
            if (anim != null && anim.isHuman)
            {
                foreach (var b in new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest })
                { var t = anim.GetBoneTransform(b); if (t != null) _spine.Add(t); }
                _neck = anim.GetBoneTransform(HumanBodyBones.Neck);
            }
            else
            {
                // no avatar (Carol's rig): the bones between the pelvis/hips and the lowest neck bone
                _neck = _hide != null ? _hide : _head;
                for (var t = _neck != null ? _neck.parent : null; t != null && t != VRGameplay.Player.transform; t = t.parent)
                {
                    var n = t.name.ToLowerInvariant();
                    if (n.Contains("pelvis") || n.Contains("hips") || n.Contains("hip")) break;
                    _spine.Insert(0, t);
                }
                if (_spine.Count > 6) _spine.RemoveRange(0, _spine.Count - 6);
            }
            if (_neck == null) _neck = _head;
            if (_neck == null || _spine.Count == 0) { _spine.Clear(); return; }
            _neckMeasuredFor = -1f;
            var s0 = VRGameplay.Player.transform.lossyScale.y;
            _neckFromEye = new Vector3(0, -0.19f * s0, -0.05f * s0);   // until measured on a neutral pose
        }

        /// <summary>How far the hips were moved from the game's seated pose this frame.</summary>
        public static Vector3 SeatSlide { get; private set; }
        static float _neckMeasuredFor = -1f;
        static void MeasureNeck()
        {
            // neck relative to the first-person eye point, in Carol's frame, measured on the bind pose; outfits with odd
            // rigs, or a pose that was not neutral after all, keep the default (a little behind and below the eyes)
            var pt = VRGameplay.Player.transform;
            float s = pt.lossyScale.y;
            var local = pt.InverseTransformPoint(_neck.position) * s;   // world-scale offset in Carol's yaw frame
            var eye = new Vector3(0, VRGameplay.CarolEyeHeight, VRGameplay.CarolEyeForward);
            var d = local - eye;
            if (d.y < -0.28f * s || d.y > -0.08f * s || d.z < -0.12f * s || d.z > 0.03f * s) return;   // try again later
            _neckMeasuredFor = VRGameplay.CarolEyeHeight;
            _neckFromEye = new Vector3(0, d.y, d.z);
            SpineInfo = $"spine=[{string.Join(",", _spine.ConvertAll(t => t.name))}] neck={N(_neck)} neckFromEye={_neckFromEye}";
            VRLog.Info("Spine: " + SpineInfo);
        }

        /// <summary>
        /// Upper body follows your head; legs stay the game's. Twists the spine toward where you look (limited), then
        /// bends it so the neck lands under your real head position. The game's run/idle lean (which threw the chest
        /// forward of your eyes when running) is replaced by your actual posture.
        /// </summary>
        static void AlignSpineToHead(VRRig rig)
        {
            if (_spine.Count == 0 || _neck == null || !rig.Tracking) return;
            if (Mathf.Abs(_neckMeasuredFor - VRGameplay.CarolEyeHeight) > 1e-4f && VRGameplay.PoseNeutral) MeasureNeck();
            var pt = VRGameplay.Player.transform;
            var head = rig.ToWorld(rig.HeadLocal);
            // twist: chest yaw toward the head yaw, at most 60 deg off the hips
            float twist = Mathf.Clamp(Mathf.DeltaAngle(pt.eulerAngles.y, head.rotation.eulerAngles.y), -60f, 60f);
            if (Mathf.Abs(twist) > 0.5f)
            {
                var per = Quaternion.AngleAxis(twist / _spine.Count, pt.up);
                foreach (var b in _spine) b.rotation = per * b.rotation;
            }
            // bend: neck under the head (the eye -> neck offset rides on the head's yaw and pitch, like a real neck)
            var yawPitch = Quaternion.Euler(Mathf.Clamp(Mathf.DeltaAngle(0, head.rotation.eulerAngles.x), -60f, 70f), head.rotation.eulerAngles.y, 0);
            Vector3 target = head.position + yawPitch * _neckFromEye;
            var root = _spine[0];
            for (int i = 0; i < _spine.Count; i++)
            {
                Vector3 v = _neck.position - root.position, w = target - root.position;
                if (v.sqrMagnitude < 1e-8f || w.sqrMagnitude < 1e-8f) break;
                var full = Quaternion.FromToRotation(v, w);
                full.ToAngleAxis(out float ang, out var axis);
                if (ang > 180f) ang -= 360f;
                ang = Mathf.Clamp(ang, -55f, 55f) / (_spine.Count - i);   // spread over the remaining joints
                if (Mathf.Abs(ang) < 0.01f) continue;
                var b = _spine[i];
                // rotate about the joint so the remaining chain swings toward the target
                b.rotation = Quaternion.AngleAxis(ang, axis) * b.rotation;
            }
            // In a seat the eyes are fixed by the cockpit: slide the hips by whatever bending could not cover, so the
            // chest never ends up in front of your eyes. Never lift them: a head above the neck blocks nothing, and hips off
            // the seat cannot reach the pedals. The feet are placed afterwards.
            var hips = root.parent;
            if (VRGameplay.Seated && hips != null && hips != pt)
            {
                var cabin = VRGameplay.Cabin;
                var shift = Quaternion.Inverse(cabin) * (target - _neck.position); shift.y = Mathf.Min(shift.y, 0.03f * pt.lossyScale.y);
                // With pedals to reach, only as far back as VRFeet allows for.
                if (VRFeet.Active) { var back = Vector3.ClampMagnitude(new Vector3(shift.x, 0, shift.z), VRFeet.Slack); shift = new Vector3(back.x, shift.y, back.z); }
                SeatSlide = cabin * Vector3.ClampMagnitude(shift, 0.35f * pt.lossyScale.y);
                hips.position += SeatSlide;
            }
        }

        public static string SpineDebug(VRRig rig)
        {
            if (_neck == null) return "no neck";
            var head = rig.ToWorld(rig.HeadLocal);
            var pt = VRGameplay.Player.transform;
            return $"neck-head(Carol frame)={Quaternion.Inverse(pt.rotation) * (_neck.position - head.position)} chestTwist={Mathf.DeltaAngle(pt.eulerAngles.y, head.rotation.eulerAngles.y):F0}";
        }

        static void TurnBodyTowardHead(VRRig rig)
        {
            var pt = VRGameplay.Player.transform;
            bool moving = Mathf.Abs(VRInputBridge.Axis[(int)InputManager.InputType.AxisX]) + Mathf.Abs(VRInputBridge.Axis[(int)InputManager.InputType.AxisY]) > 0.1f;
            if (moving || VRGameplay.Inv.activeWeapon != null || (VRGameplay.Carol != null && VRGameplay.Carol.onScooter)) return;   // game faces Carol while moving / aiming / riding
            float headYaw = rig.HeadYawWorld;
            float diff = Mathf.DeltaAngle(pt.eulerAngles.y, headYaw);
            // Continuous, eased follow: within a small comfort zone the body stays put, beyond it it glides after the
            // head (the further you look, the faster it follows), so it never pops in increments.
            float zone = Mathf.Min(Plugin.Cfg.BodyTurnThreshold.Value, 25f);
            float excess = Mathf.Sign(diff) * Mathf.Max(0f, Mathf.Abs(diff) - zone);
            if (Mathf.Abs(excess) < 0.01f) return;
            float y = pt.eulerAngles.y + excess * (1f - Mathf.Exp(-Time.unscaledDeltaTime * 5f));
            var r = Quaternion.Euler(0, y, 0);
            pt.rotation = r;
            var rb = VRGameplay.Carol != null ? VRGameplay.Carol.rigidbody : null;
            if (rb != null && !rb.isKinematic) rb.rotation = r;
        }

        /// <summary>Re-solves one arm onto a palm pose (e.g. the support hand riding on a rifle's foregrip after the gun moved).</summary>
        public static void ResolveArm(VRRig rig, int hand, Pose palm)
        {
            if (hand < 0 || hand > 1 || !_arms[hand].Valid || !Plugin.Cfg.ShowBody.Value) return;
            SolveArm(_arms[hand], palm, rig, hand);
            var pb = PalmBone(hand); if (pb != null) _ikPalmRot[hand] = pb.rotation;
        }

        /// <summary>Two-bone IK placing the palm socket at <paramref name="palmTarget"/>.</summary>
        static void SolveArm(Arm a, Pose palmTarget, VRRig rig, int side)
        {
            // Convert palm target into a hand-bone target (palm socket is a child of the hand).
            Transform palm = a.Palm != null ? a.Palm : a.Hand;
            Quaternion palmToHand = Quaternion.Inverse(palm.rotation) * a.Hand.rotation;
            Vector3 palmToHandPos = Quaternion.Inverse(palm.rotation) * (a.Hand.position - palm.position);
            Quaternion handRot = palmTarget.rotation * palmToHand;
            Vector3 target = palmTarget.position + palmTarget.rotation * palmToHandPos;

            Vector3 A = a.Upper.position;
            float la = a.LenUpper, lb = a.LenFore;
            Vector3 toT = target - A;
            float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(la - lb) + 1e-3f, la + lb - 1e-3f);
            Vector3 dir = toT.sqrMagnitude > 1e-8f ? toT.normalized : a.Upper.forward;

            // Elbow hint: down, out to the side and slightly back relative to the body.
            var body = VRGameplay.Player.transform;
            float sideSign = side == 0 ? -1f : 1f;
            Vector3 hint = body.TransformDirection(new Vector3(0.6f * sideSign, -1f, -0.35f));
            Vector3 perp = hint - Vector3.Dot(hint, dir) * dir;
            if (perp.sqrMagnitude < 1e-6f) perp = body.up - Vector3.Dot(body.up, dir) * dir;
            perp.Normalize();

            float cosA = Mathf.Clamp((la * la + d * d - lb * lb) / (2 * la * d), -1f, 1f);
            float sinA = Mathf.Sqrt(1 - cosA * cosA);
            Vector3 elbow = A + la * (dir * cosA + perp * sinA);

            a.Upper.rotation = Quaternion.FromToRotation(a.Fore.position - A, elbow - A) * a.Upper.rotation;
            a.Fore.rotation = Quaternion.FromToRotation(a.Hand.position - a.Fore.position, target - a.Fore.position) * a.Fore.rotation;
            a.Hand.rotation = handRot;
        }

        // ---------------------------------------------------------------- head hiding
        // Called right before Unity skins meshes (so the collapsed head is what gets skinned and rendered),
        // and restored after rendering so animation, cloth and gameplay always see a normal head.

        public static void BeforeSkinning()
        {
            if (!VRGameplay.PlayerMode || !Plugin.Cfg.HideHead.Value || _hide == null || _headHidden) return;
            _headScale = _hide.localScale;
            _hide.localScale = _headScale * 0.0001f;
            _headHidden = true;
        }

        public static void RestoreHead()
        {
            if (!_headHidden) return;
            if (_hide != null) _hide.localScale = _headScale;
            _headHidden = false;
        }

        public static void SetHairVisible(bool visible)
        {
            if (!Plugin.Cfg.HideHead.Value) return;
            foreach (var r in _hair) if (r != null) r.forceRenderingOff = !visible;
        }
    }
}
