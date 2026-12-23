using OnirismVR.VR;
using OnirismVR.XR;
using UnityEngine;

namespace OnirismVR.Game
{
    /// <summary>
    /// Hand-over-hand climbing. Climbing starts when you grab a climbable surface with your hand (the game's automatic
    /// start when Carol merely walks into one is blocked); Carol turns to the wall and the game's own climb start snaps
    /// her onto it. Monkey bars are grabbed by reaching out and gripping near one (generous: ~30 cm, grip a moment early or
    /// late), and Carol drops when both hands let go. While she climbs or hangs, every hand you hold
    /// the grip on is anchored, and pulling it moves Carol the opposite way 1:1 (pull down to climb up, pull sideways
    /// to traverse, pull toward you along monkey bars). The rigidbody velocity the game would set from the stick is
    /// replaced while a hand is gripping; with no hand gripping the stick still works. A (jump) lets go / jumps off.
    /// </summary>
    public static class VRClimb
    {
        public static bool Climbing => Carol != null && Carol.climb != null && Carol.climb.climbing;
        public static bool OnBars => Carol != null && Carol.monkeyBar != null && Carol.monkeyBar.isGrabbing;
        public static bool Active => VRGameplay.PlayerMode && (Climbing || OnBars);
        /// <summary>Body velocity from your pulling hands (world units/s), valid while <see cref="Pulling"/>.</summary>
        public static Vector3 PullVelocity;
        public static bool Pulling;

        static CarolController Carol => VRGameplay.Carol;
        static readonly Collider[] _cols = new Collider[32];
        static readonly Vector3[] _last = new Vector3[2];
        static readonly bool[] _had = new bool[2];
        static readonly bool[] _gripping = new bool[2];
        static readonly Vector3[] _anchor = new Vector3[2];

        /// <summary>World point Carol's hand holds on to while that grip is held (the IK keeps her hand there).</summary>
        public static bool HandAnchor(int hand, out Vector3 world)
        {
            world = _anchor[hand];
            return _wasActive && _gripping[hand];
        }
        /// <summary>Unity's ClosestPoint only takes primitive and convex colliders (an error and the point itself otherwise).</summary>
        static Vector3 Nearest(Collider col, Vector3 p) =>
            col is BoxCollider || col is SphereCollider || col is CapsuleCollider || (col is MeshCollider mc && mc.convex) ? col.ClosestPoint(p) : col.bounds.ClosestPoint(p);
        static bool _wasActive;
        static float _travel;
        static Vector3 _smoothed;
        static Vector3 _fling; static int _flingFrames;
        public static float LastFlingSpeed;
        static float _gravity = 30f;          // measured on the first fling; Onirism's falls are ~3 g
        static float? _measureFrom;

        /// <summary>Released every hold while moving up fast: leave the wall with that momentum (the game's climb delay
        /// keeps Carol from re-grabbing at once, so she flies up and catches the wall or a ledge higher).</summary>
        static void TryFling(VRRig rig)
        {
            if (!Climbing || !Plugin.Cfg.ClimbFling.Value) return;
            float s = Mathf.Max(rig.Scale, 0.01f);
            float upReal = _smoothed.y / s;
            if (upReal < 1.3f) return;                                     // real m/s of upward body motion
            // Rise in proportion to your release speed (~35 cm per m/s, at Carol's scale), launched against the game's
            // own (strong, ~3 g) gravity so the hop really reaches that height.
            float g = Mathf.Max(_gravity, 9.81f);
            float rise = Mathf.Clamp(upReal * 0.35f * Plugin.Cfg.ClimbFlingStrength.Value, 0.25f, 2.0f) * s;
            float vUp = Mathf.Sqrt(2f * g * rise);
            var side = new Vector3(_smoothed.x, 0, _smoothed.z) * Plugin.Cfg.ClimbFlingStrength.Value;
            var v = new Vector3(side.x, vUp, side.z);
            var c = Carol;
            c.climb.climbing = false;
            // allowed to catch the wall again right at the top of the arc
            c.climb.climbTime = Time.time - c.climb.climbDelay + vUp / g;
            _fling = v; _flingFrames = 2;
            LastFlingSpeed = upReal;
            VRHaptics.SwingStart(0, upReal * 2f); VRHaptics.SwingStart(1, upReal * 2f);
            if (Plugin.Cfg.DevCommands.Value) VRLog.Info($"Climb fling: {upReal:F1} m/s up -> rise {rise:F2} launch {v} (gravity {g:F1})");
        }

        // ---- starting a climb by grabbing
        static float _grabUntil = -1f;
        static int _grabHand = -1;
        static Vector3 _grabPoint;
        public static string LastGrab = "";

        /// <summary>CarolController.CanClimb postfix: no automatic start; only a hand grab can begin a climb.</summary>
        internal static void CanClimb_Post(CarolController __instance, ref bool __result)
        {
            if (!__result || __instance != Carol || !Patches.VRActive || !Plugin.Cfg.HandClimbing.Value) return;
            if (__instance.climb.climbing) return;                     // keeps an ongoing climb going (and lets it end)
            if (Time.unscaledTime > _grabUntil) __result = false;
        }

        static void TryStartByGrab(VRRig rig, XrHandState[] hands)
        {
            var c = Carol; var p = VRGameplay.Player;
            if (c == null || p == null || c.climb == null || c.climb.climbing || !c.climb.unlocked || VRGameplay.Seated) return;
            for (int i = 0; i < 2; i++)
            {
                var h = hands[i];
                if (!h.PoseValid || !h.GripDown) continue;
                if (VRWeapons.Zone[i] != 0 || VRGunExtras.NearForegrip[i] || VRGunExtras.MagHand == i || VRGunExtras.SupportHand == i) continue;
                if (VRWeapons.Holds(i)) continue;
                var pb = VRBody.PalmBone(i);
                Vector3 palm = rig.ToWorldPoint(h.GripPosition + Vector3.up * rig.FloorOffset);
                float reach = 0.12f * rig.Scale;
                int nCols = Physics.OverlapSphereNonAlloc(palm, reach, _cols, c.climb.layer, QueryTriggerInteraction.Ignore);
                if (nCols == 0) continue;
                // nearest point on what you grabbed
                Vector3 best = default; float bd = float.MaxValue;
                for (int k = 0; k < nCols; k++)
                {
                    var col = _cols[k];
                    Vector3 q = Nearest(col, palm);
                    float d = Vector3.Distance(q, palm); if (d < bd) { bd = d; best = q; }
                }
                // face the surface and get within the game's climb reach so its own start (and snap) runs
                var pt = p.transform;
                Vector3 toWall = best - pt.position; toWall.y = 0;
                if (toWall.sqrMagnitude > 1e-4f)
                {
                    var face = Quaternion.LookRotation(toWall.normalized);
                    pt.rotation = face; if (c.rigidbody) c.rigidbody.rotation = face;
                    float limit = Mathf.Max(0.05f, c.climb.climbDistance * 0.7f);
                    float excess = toWall.magnitude - limit;
                    if (excess > 0 && c.rigidbody)
                    {
                        var dir = toWall.normalized; float dist = excess;
                        if (c.rigidbody.SweepTest(dir, out var hit, dist + 0.02f, QueryTriggerInteraction.Ignore)) dist = Mathf.Max(0, hit.distance - 0.02f);
                        c.rigidbody.position += dir * dist; pt.position += dir * dist;
                    }
                }
                _grabUntil = Time.unscaledTime + 0.4f;
                _grabHand = i; _grabPoint = best;
                LastGrab = $"hand {i} grabbed {_cols[0].name} at {best} (climbDistance {c.climb.climbDistance:F2})";
                if (Plugin.Cfg.DevCommands.Value) VRLog.Info("Climb grab: " + LastGrab);
                return;
            }
        }

        // ---- monkey bars: grabbed only by reaching out and gripping (generous), released by letting go
        static float _barsUntil = -1f;
        static readonly float[] _gripReleasedAt = { -9f, -9f };
        static float _noHandsSince = -1f;
        public static bool ReleaseBars;          // one-frame request: VRInputBridge sends the game's Climb (= let go)
        public static string LastBarGrab = "";
        static Collider _bar; static Vector3 _barPoint, _barAxis = Vector3.forward; static float _barLen;

        /// <summary>CarolController.CheckMonkeyBar prefix: without a recent hand grab, keep the game's re-grab delay
        /// running so walking/jumping under bars never grabs them by itself.</summary>
        internal static void CheckMonkeyBar_Pre(CarolController __instance)
        {
            if (__instance != Carol || !Patches.VRActive || !Plugin.Cfg.HandClimbing.Value) return;
            var mb = __instance.monkeyBar;
            if (mb == null || mb.isGrabbing) return;
            if (Time.unscaledTime <= _barsUntil) mb.grabTime = Time.time - mb.grabDelay - 1f;   // allowed now
            else mb.grabTime = Time.time;                                                       // not yet
        }

        static readonly float[] _lastBarTry = { -10f, -10f };
        static readonly Vector3[] _axes = new Vector3[3];
        static void TryGrabBars(VRRig rig, XrHandState[] hands)
        {
            var c = Carol; var p = VRGameplay.Player;
            if (c == null || p == null || c.monkeyBar == null || c.monkeyBar.isGrabbing || !c.monkeyBar.unlocked || VRGameplay.Seated) return;
            float now = Time.unscaledTime;
            for (int i = 0; i < 2; i++)
            {
                var h = hands[i];
                if (!h.PoseValid) continue;
                if (!h.GripHeld) { if (h.PrevGrip > 0.55f) _gripReleasedAt[i] = now; }
                // very generous: a hand that is gripping, or let go within the last quarter second
                bool gripping = h.GripHeld || now - _gripReleasedAt[i] < 0.35f;
                if (!gripping || VRWeapons.Holds(i)) continue;
                // one attempt per hand every half second: the game takes the grab within its window (_barsUntil) or not;
                // retrying every frame re-placed Carol, buzzed and allocated each frame
                if (now - _lastBarTry[i] < 0.5f) continue;
                Vector3 palm = rig.ToWorldPoint(h.GripPosition + Vector3.up * rig.FloorOffset);
                float radius = 0.4f * rig.Scale;
                // runs every frame a hand grips (gun foregrip, gadget...): no per-call array
                int nCols = Physics.OverlapSphereNonAlloc(palm, radius, _cols, c.monkeyBar.layer, QueryTriggerInteraction.Ignore);
                if (nCols == 0) continue;
                Vector3 best = default; float bd = float.MaxValue; Collider bestCol = null;
                for (int k = 0; k < nCols; k++)
                {
                    var col = _cols[k];
                    Vector3 q = Nearest(col, palm);
                    float d = Vector3.Distance(q, palm); if (d < bd) { bd = d; best = q; bestCol = col; }
                }
                _bar = bestCol; _barPoint = best;
                // the bar's long horizontal direction (you move along it)
                var ext = bestCol.bounds.extents;
                _barAxis = ext.x >= ext.z ? Vector3.right : Vector3.forward;
                var bt = bestCol.transform;
                _axes[0] = bt.right; _axes[1] = bt.up; _axes[2] = bt.forward;
                foreach (var ax in _axes)
                {
                    var flat = new Vector3(ax.x, 0, ax.z);
                    if (flat.sqrMagnitude < 0.5f) continue;
                    float len = Vector3.Scale(bt.lossyScale, new Vector3(Mathf.Abs(Vector3.Dot(ax, bt.right)), Mathf.Abs(Vector3.Dot(ax, bt.up)), Mathf.Abs(Vector3.Dot(ax, bt.forward)))).magnitude;
                    if (len > _barLen) { _barLen = len; _barAxis = flat.normalized; }
                }
                // make sure the game's own check (a ray straight up from Carol's head) reaches the bar: if it can't,
                // place Carol under the point you grabbed, hanging just below it
                var pt = p.transform;
                float headY = pt.position.y + c.settings.height * 0.9f;
                Vector3 under = new Vector3(best.x, pt.position.y, best.z);
                bool reach = best.y > headY && best.y - headY < c.monkeyBar.detectDistance * 0.9f
                             && new Vector2(best.x - pt.position.x, best.z - pt.position.z).magnitude < 0.15f * rig.Scale;
                if (!reach)
                {
                    under.y = best.y - c.settings.height * 0.9f - c.monkeyBar.detectDistance * 0.5f;
                    if (c.rigidbody) { c.rigidbody.position = under; c.rigidbody.linearVelocity = Vector3.zero; }
                    pt.position = under;
                }
                _barLen = 0;
                _barsUntil = now + 0.4f;
                _grabHand = i; _grabPoint = best; _grabUntil = now;     // anchor that hand on the bar
                _lastBarTry[i] = now;
                VRHaptics.Grab(i);
                if (Plugin.Cfg.DevCommands.Value) { LastBarGrab = $"hand {i} grabbed {bestCol.name} at {best}{(reach ? "" : " (placed under it)")}"; VRLog.Info("Bar grab: " + LastBarGrab); }
                return;
            }
        }

        /// <summary>AfterLateUpdate: measure how your gripping hands moved this frame.</summary>
        public static void Update(VRRig rig)
        {
            var hands = rig.Hands;
            if (VRGameplay.PlayerMode && hands != null && Plugin.Cfg.HandClimbing.Value && !Active) { TryStartByGrab(rig, hands); TryGrabBars(rig, hands); }
            // on the bars you have to hold on: both hands open for more than a third of a second and Carol drops
            if (OnBars && hands != null && Plugin.Cfg.HandClimbing.Value)
            {
                bool any = (hands[0].PoseValid && hands[0].GripHeld) || (hands[1].PoseValid && hands[1].GripHeld);
                if (any) _noHandsSince = -1f;
                else if (_noHandsSince < 0) _noHandsSince = Time.unscaledTime;
                else if (Time.unscaledTime - _noHandsSince > 0.33f) { ReleaseBars = true; _noHandsSince = -1f; }
            }
            else _noHandsSince = -1f;
            bool active = Active && hands != null && Plugin.Cfg.HandClimbing.Value;
            if (active != _wasActive)
            {
                _wasActive = active;
                if (active) { VRHaptics.Grab(0); VRHaptics.Grab(1); }
            }
            bool wasPulling = Pulling;
            Pulling = false; PullVelocity = Vector3.zero;
            if (!active) { _had[0] = _had[1] = false; _gripping[0] = _gripping[1] = false; _smoothed = Vector3.zero; return; }

            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-3f);
            Vector3 sum = Vector3.zero; int n = 0;
            for (int i = 0; i < 2; i++)
            {
                var h = hands[i];
                bool grip = h.PoseValid && h.GripHeld;
                if (grip && !_gripping[i])
                {
                    VRHaptics.Grab(i); _had[i] = false;
                    var pb = VRBody.PalmBone(i);
                    _anchor[i] = i == _grabHand && Time.unscaledTime < _grabUntil + 0.5f ? _grabPoint
                               : pb != null ? pb.position : rig.ToWorldPoint(h.GripPosition + Vector3.up * rig.FloorOffset);
                }
                _gripping[i] = grip;
                if (!grip) { _had[i] = false; continue; }
                Vector3 p = h.GripPosition;                    // tracking space: moves only with your real hand
                if (_had[i])
                {
                    var v = (p - _last[i]) / dt;
                    sum += rig.Origin.rotation * v * rig.Scale; n++;
                }
                _last[i] = p; _had[i] = true;
            }
            if (n == 0)
            {
                // let go of the last hold while pulling up hard: fling
                if (wasPulling && _gripping[0] == false && _gripping[1] == false) TryFling(rig);
                _smoothed = Vector3.zero;
                return;
            }
            var body = -sum / n;
            float max = 5f * rig.Scale;
            if (body.magnitude > max) body = body.normalized * max;
            PullVelocity = body; Pulling = true;
            _smoothed = Vector3.Lerp(_smoothed, body, 1f - Mathf.Exp(-dt / 0.06f));   // ~60 ms average: your release swing
            // a light pulse every ~10 cm of real pulling, so you feel the holds
            _travel += body.magnitude / Mathf.Max(rig.Scale, 0.01f) * dt;
            if (_travel > 0.1f) { _travel = 0; for (int i = 0; i < 2; i++) if (_gripping[i]) VRHaptics.Tick(i, 0.12f); }
        }

        /// <summary>CarolController.FixedUpdate postfix: your hands move Carol instead of the stick.</summary>
        internal static void FixedUpdate_Post(CarolController __instance)
        {
            if (__instance != Carol || !Patches.VRActive) return;
            var grb = __instance.rigidbody;
            if (_measureFrom.HasValue && grb != null && _flingFrames == 0)
            {
                // learn the game's effective gravity from the first fling (vertical velocity drop per second)
                float dv = _measureFrom.Value - grb.linearVelocity.y;
                if (dv > 0.05f) _gravity = Mathf.Lerp(_gravity, Mathf.Clamp(dv / Time.fixedDeltaTime, 9.81f, 45f), 0.5f);
                _measureFrom = null;
            }
            if (_flingFrames > 0)
            {
                _flingFrames--;
                var frb = __instance.rigidbody;
                if (frb != null && !frb.isKinematic) frb.linearVelocity = _fling;
                if (_flingFrames == 0 && frb != null) _measureFrom = frb.linearVelocity.y;
                return;
            }
            if (!Pulling) return;
            if (OnBars && _bar == null) return;
            var rb = __instance.rigidbody;
            if (rb == null || rb.isKinematic) return;
            if (Climbing) rb.linearVelocity = PullVelocity;
            else if (OnBars)
            {
                // move along the bar only, and stay centred under it, so the game's own check never loses the bar
                var v = rb.linearVelocity;
                var along = Vector3.Project(new Vector3(PullVelocity.x, 0, PullVelocity.z), _barAxis);
                var off = __instance.transform.position - _barPoint; off.y = 0;
                var across = off - Vector3.Project(off, _barAxis);
                var centre = -across / Mathf.Max(Time.fixedDeltaTime * 4f, 1e-3f);
                rb.linearVelocity = new Vector3(along.x + centre.x, v.y, along.z + centre.z);
            }
        }
    }
}
