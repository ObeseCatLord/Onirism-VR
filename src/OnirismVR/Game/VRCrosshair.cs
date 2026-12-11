using OnirismVR.VR;
using UnityEngine;
using UnityEngine.UI;

namespace OnirismVR.Game
{
    /// <summary>
    /// World-space crosshair. Shows the game's own crosshair graphics (Hud.crossHairGroup: the crosshair sprite and
    /// its hit marker, mirrored every frame including colour and hit flashes) on a small world-space canvas that sits
    /// on whatever the held gun's barrel (or a hand-aimed vehicle turret) points at. It is placed at the hit distance,
    /// so both eyes converge on it like on the target, and scaled with distance to keep a constant apparent size.
    /// The flat screen-centre version is shrunk away while in VR. Only your eyes see it (VR layer).
    /// </summary>
    public static class VRCrosshair
    {
        static readonly float AngularSize = Mathf.Tan(4f * Mathf.Deg2Rad);
        const float Px = 100f;                 // canvas units across the reticle (the game's crosshair is 100 px)
        public static float DebugScale = 1f, DebugDist;
        public static string Debug = "";

        static GameObject _root;
        static Image _main, _marker, _ring;
        static readonly RaycastHit[] _hits = new RaycastHit[24];
        static Vector3 _smoothed; static bool _have;
        // the game's flat crosshair (shrunk to nothing while we show ours)
        static Transform _flat; static Vector3 _flatScale;

        public static void Update(VRRig rig)
        {
            if (!Plugin.Cfg.WorldCrosshair.Value || !VRGameplay.PlayerMode || VRWeaponSelector.IsOpen) { Hide(); return; }
            Track();
            Ray ray;
            Path path = null;
            if (VRGameplay.MuzzleAiming) { ray = VRWeapons.MuzzleRay; path = CurrentPath(); }
            else if (VRVehicles.Current != VRVehicles.Mode.None && VRVehicles.VehicleAimRotation(out var rot) && VRGameplay.Cam != null)
                ray = new Ray(VRGameplay.Cam.transform.position, rot * Vector3.forward);   // the game fires turrets along the camera ray
            else { Hide(); return; }

            if (_root == null) Create();
            var hud = VRGameplay.Player != null ? VRGameplay.Player.hud : null;
            MirrorGame(hud != null ? hud.crossHairGroup : null);

            float max = 240f * Mathf.Max(rig.Scale, 0.2f);
            Vector3 point = ray.GetPoint(Mathf.Min(max, 60f * rig.Scale));
            float best = float.MaxValue; Collider bestCol = null;
            var carol = VRGameplay.Player != null ? VRGameplay.Player.transform.root : null;
            if (path != null && VRGameplay.Inv != null && VRGameplay.Inv.activeWeapon != null)
            {
                // the measured flight path of this gun's shots (spawn offset, direction, drop), traced in short segments
                var exit = VRGameplay.Inv.activeWeapon.GetComponent<Weapon>().projectileExit.transform;
                Vector3 p0 = exit.position + exit.rotation * path.Offset, v = exit.rotation * path.Vel;
                float travelled = 0f; Vector3 prev = p0;
                // straight shots: one cast; arcing ones in steps growing from 50 ms (fine near the gun, longer far out
                // where the curve is gentle): at most 36 casts per frame, out to ~6 s of flight (was up to 79)
                bool straight = Mathf.Abs(path.Accel) < 1f;
                float dt = straight ? max / Mathf.Max(v.magnitude, 1f) : 0.05f;
                for (int k = 1; k < (straight ? 2 : 37) && travelled < max && best == float.MaxValue; k++)
                {
                    float tt = straight ? k * dt : dt * k * (1f + k / 16f);
                    Vector3 cur = p0 + v * tt + (straight ? 0f : 0.5f * path.Accel * tt * tt) * Vector3.up;
                    Vector3 seg = cur - prev; float len = seg.magnitude;
                    if (len > 1e-5f)
                    {
                        float rad = Mathf.Min(path.Radius, 0.6f * rig.Scale);
                        int n = rad > 0.005f
                            ? Physics.SphereCastNonAlloc(new Ray(prev, seg / len), rad, _hits, len, path.Mask, QueryTriggerInteraction.Ignore)
                            : Physics.RaycastNonAlloc(new Ray(prev, seg / len), _hits, len, path.Mask, QueryTriggerInteraction.Ignore);
                        float segBest = float.MaxValue;
                        for (int i = 0; i < n; i++)
                        {
                            var h = _hits[i];
                            if (h.collider == null || h.distance >= segBest || h.distance <= 0f) continue;
                            if (carol != null && h.collider.transform.root == carol) continue;
                            segBest = h.distance; bestCol = h.collider;
                            point = path.Radius > 0.005f && h.distance > 0f ? prev + seg / len * h.distance : h.point;
                        }
                        if (segBest < float.MaxValue) best = travelled + segBest;
                    }
                    travelled += len; prev = cur;
                    if (best == float.MaxValue && travelled <= 60f * rig.Scale) point = cur;
                }
            }
            else
            {
                int n = Physics.RaycastNonAlloc(ray, _hits, max, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var h = _hits[i];
                    if (h.collider == null || h.distance >= best) continue;
                    if (carol != null && h.collider.transform.root == carol) continue;
                    best = h.distance; point = h.point; bestCol = h.collider;
                }
            }
            if (DebugDist > 0) { point = ray.GetPoint(DebugDist); bestCol = null; }
            _aimPoint = point; _haveAim = true;
            // light smoothing against hand tremor, no lag on big moves
            _smoothed = _have && Vector3.Distance(_smoothed, point) < 0.5f * rig.Scale ? Vector3.Lerp(_smoothed, point, 0.6f) : point;
            _have = true;

            Vector3 eye = rig.ToWorldPoint(rig.HeadLocal.position);
            Vector3 toEye = eye - _smoothed;
            float dist = toEye.magnitude;
            float size = dist * AngularSize * DebugScale;
            var t = _root.transform;
            // pulled toward you by about its own size so bumpy surfaces don't swallow it (a few % of the distance:
            // stereo still puts it at the target's depth)
            t.position = _smoothed + toEye.normalized * Mathf.Min(Mathf.Max(size * 0.8f, 0.03f * rig.Scale), dist * 0.1f);
            t.rotation = Quaternion.LookRotation(-toEye.normalized, rig.Origin.up);
            t.localScale = Vector3.one * (size / Px);

            var ent = bestCol != null ? bestCol.GetComponentInParent<Entity>() : null;
            bool onTarget = ent != null && ent != VRGameplay.Player;
            if (onTarget) _main.color *= new Color(1f, 0.55f, 0.45f, 1f);
            _ring.color = onTarget ? new Color(1f, 0.45f, 0.35f, 0.95f) : new Color(1f, 0.95f, 0.8f, 0.9f);
            if (Plugin.Cfg.DevCommands.Value) Debug = $"dist={(best < float.MaxValue ? best : -1):F1} hit={(bestCol ? bestCol.name : "-")} inHead={Quaternion.Inverse(rig.Origin.rotation * rig.HeadLocal.rotation) * (t.position - eye)} game={(_main.enabled && _main.sprite ? _main.sprite.name : "fallback")}";
            if (!_root.activeSelf) _root.SetActive(true);
        }

        // ---------------------------------------------------------------- measured shot paths
        // Shots don't always leave along the barrel line: projectiles spawn a little off the muzzle, some fly along a
        // tilted "rotation" or arc under gravity. Each shot is watched for a moment and the flight (spawn offset and
        // initial velocity in the muzzle frame, vertical acceleration) is learned per gun, so the crosshair sits where
        // the shots actually go.
        class Path { public Vector3 Offset, Vel; public float Accel, Radius; public int Samples, Mask = Physics.DefaultRaycastLayers, Impacts; }
        class Shot { public Transform T; public Vector3 P0, ExitPos, Aim, Eye, Last; public Quaternion ExitRot; public float T0, Radius; public Weapon W; public Vector3 D1; public float T1 = -1; public int Mask; public bool Learned; }
        // per gun type (by name): a respawned gun of the same kind keeps what was learned, and destroyed guns leave no entries
        static readonly System.Collections.Generic.Dictionary<string, Path> _paths = new System.Collections.Generic.Dictionary<string, Path>();
        static readonly System.Collections.Generic.List<Shot> _shots = new System.Collections.Generic.List<Shot>();
        static readonly System.Collections.Generic.List<Collider> _cols = new System.Collections.Generic.List<Collider>();
        static readonly int[] _layerMasks = new int[32];
        public static string PathInfo = "";
        static Vector3 _aimPoint; static bool _haveAim;

        static Path CurrentPath()
        {
            var w = VRGameplay.Inv != null && VRGameplay.Inv.activeWeapon != null ? VRGameplay.Inv.activeWeapon.GetComponent<Weapon>() : null;
            return w != null && _paths.TryGetValue(w.name, out var p) && p.Samples > 0 ? p : null;
        }

        /// <summary>Weapon.EndInitProjectile postfix: a shot left the local player's gun.</summary>
        public static void ShotFired(Entity player, Weapon weapon, Projectile proj)
        {
            if (proj == null || weapon == null || weapon.projectileExit == null || player != VRGameplay.Player || _shots.Count > 16) return;
            if (_paths.TryGetValue(weapon.name, out var known) && known.Samples >= 8) return;   // learned: no more tracking per shot
            var exit = weapon.projectileExit.transform;
            // the projectile's collision size: fat shots hit the ground or an edge before a thin aiming ray would
            float radius = 0f;
            proj.GetComponentsInChildren(false, _cols);
            foreach (var col in _cols)
            {
                if (col.isTrigger && proj.GetComponent<Rigidbody>() == null && !(col is SphereCollider) && !(col is CapsuleCollider)) continue;
                float sc = Mathf.Max(col.transform.lossyScale.x, Mathf.Max(col.transform.lossyScale.y, col.transform.lossyScale.z));
                if (col is SphereCollider sph) radius = Mathf.Max(radius, sph.radius * sc);
                else if (col is CapsuleCollider cap) radius = Mathf.Max(radius, cap.radius * sc);
                else if (col is BoxCollider box) radius = Mathf.Max(radius, Mathf.Min(box.size.x, box.size.y) * 0.5f * sc);
            }
            // the layers this projectile actually collides with
            int layer = proj.gameObject.layer, mask = _layerMasks[layer];
            if (mask == 0)
            {
                for (int l = 0; l < 32; l++) if (!Physics.GetIgnoreLayerCollision(layer, l)) mask |= 1 << l;
                mask &= ~(1 << VRManager.VRLayer);
                _layerMasks[layer] = mask;
            }
            var rig = VRManager.Instance?.Rig;
            _shots.Add(new Shot { T = proj.transform, P0 = proj.transform.position, ExitPos = exit.position, ExitRot = exit.rotation, T0 = Time.time, W = weapon, Radius = radius,
                                  Mask = mask, Aim = _haveAim ? _aimPoint : Vector3.zero, Eye = rig != null ? rig.ToWorldPoint(rig.HeadLocal.position) : Vector3.zero, Last = proj.transform.position });
        }

        static void Track()
        {
            for (int i = _shots.Count - 1; i >= 0; i--)
            {
                var s = _shots[i];
                float t = Time.time - s.T0;
                bool alive = s.T != null && s.T.gameObject.activeInHierarchy;
                if (alive) s.Last = s.T.position;
                if (!alive || t > 3f) ReportImpact(s, alive);
                if (alive && s.T1 < 0 && t >= 0.06f)
                {
                    s.D1 = s.T.position - s.P0; s.T1 = t;
                    if (s.D1.sqrMagnitude < 1e-4f) { _shots.RemoveAt(i); continue; }   // didn't move (beam / stuck): no data
                    continue;
                }
                if (s.T1 > 0 && (t >= 0.22f || !alive))
                {
                    Vector3 vel; float acc = 0f;
                    if (alive && t > s.T1 + 0.05f)
                    {
                        Vector3 d2 = s.T.position - s.P0;
                        acc = 2f * (d2.y / t - s.D1.y / s.T1) / (t - s.T1);
                        if (Mathf.Abs(acc) < 0.5f) acc = 0f;
                        vel = d2 / t; vel.y = s.D1.y / s.T1 - 0.5f * acc * s.T1;
                    }
                    else vel = s.D1 / s.T1;
                    if (!s.Learned) { Learn(s, vel, acc); s.Learned = true; }
                    if (!alive || t > 3f) _shots.RemoveAt(i);   // reported above: long-lived shots must not pile up
                    continue;
                }
                if (t > 3f || !alive) _shots.RemoveAt(i);
            }
        }

        /// <summary>Where the shot ended vs where the crosshair was when it was fired (first shots of each gun, logged).</summary>
        static void ReportImpact(Shot s, bool timedOut)
        {
            if (s.W == null || s.Aim == Vector3.zero || !_paths.TryGetValue(s.W.name, out var p) || p.Impacts >= 4) return;
            p.Impacts++;
            Vector3 toAim = s.Aim - s.Eye, toHit = s.Last - s.Eye;
            var rig = VRManager.Instance?.Rig; if (rig == null) return;
            var head = rig.Origin.rotation * rig.HeadLocal.rotation;
            Vector3 a = Quaternion.Inverse(head) * toAim, b = Quaternion.Inverse(head) * toHit;
            float vA = Mathf.Atan2(a.y, new Vector2(a.x, a.z).magnitude) * Mathf.Rad2Deg, vB = Mathf.Atan2(b.y, new Vector2(b.x, b.z).magnitude) * Mathf.Rad2Deg;
            float hA = Mathf.Atan2(a.x, a.z) * Mathf.Rad2Deg, hB = Mathf.Atan2(b.x, b.z) * Mathf.Rad2Deg;
            Vector3 barrel = s.ExitRot * Vector3.forward;
            float aimOff = Vector3.Angle(barrel, s.Aim - s.ExitPos), flightOff = Vector3.Angle(barrel, s.Last - s.P0);
            VRLog.Info($"Shot check {s.W.name}: crosshair at {toAim.magnitude:F1} u, shot {(timedOut ? "still flying" : "ended")} at {toHit.magnitude:F1} u; " +
                       $"shot is {vB - vA:+0.0;-0.0} deg vertically / {hB - hA:+0.0;-0.0} deg horizontally from the crosshair (radius {s.Radius:F2}); " +
                       $"crosshair {aimOff:F1} deg off the barrel, flight {flightOff:F1} deg off the barrel");
        }

        static void Learn(Shot s, Vector3 vel, float acc)
        {
            var inv = Quaternion.Inverse(s.ExitRot);
            Vector3 vLocal = inv * vel, offLocal = inv * (s.P0 - s.ExitPos);
            if (!_paths.TryGetValue(s.W.name, out var p)) { p = new Path(); _paths[s.W.name] = p; }
            float k = p.Samples == 0 ? 1f : 0.35f;   // spread averages out over a few shots
            p.Vel = Vector3.Lerp(p.Vel, vLocal, k); p.Offset = Vector3.Lerp(p.Offset, offLocal, k); p.Accel = Mathf.Lerp(p.Accel, acc, k); p.Radius = Mathf.Lerp(p.Radius, s.Radius, k); p.Mask = s.Mask;
            p.Samples++;
            float angle = Vector3.Angle(Vector3.forward, p.Vel);
            PathInfo = $"{s.W.name}: speed {p.Vel.magnitude:F1}, {angle:F1} deg off the barrel, offset {p.Offset}, accel {p.Accel:F1}, radius {p.Radius:F2} ({p.Samples} shots)";
            if (p.Samples <= 2 && Plugin.Cfg.DevCommands.Value) VRLog.Info("Shot path " + PathInfo);
        }

        /// <summary>Copies the game's crosshair (sprite, colour) and hit marker (sprite, visibility) onto ours.</summary>
        static GameObject _mirrorGroup; static Image _gMain, _gMarker;
        static void MirrorGame(GameObject group)
        {
            Image gMain = null, gMarker = null;
            if (group != null)
            {
                // looked up once per crosshair group (string lookups every frame before)
                if (group != _mirrorGroup)
                {
                    _mirrorGroup = group; _gMain = _gMarker = null;
                    var c = group.transform.Find("crosshair"); if (c) _gMain = c.GetComponent<Image>();
                    var m = group.transform.Find("MARKERS/hitmarker"); if (m) _gMarker = m.GetComponent<Image>();
                }
                gMain = _gMain; gMarker = _gMarker;
                if (_flat != group.transform) { RestoreFlat(); _flat = group.transform; _flatScale = _flat.localScale; }
                if (_flat.localScale != Vector3.zero) _flat.localScale = Vector3.zero;   // the game keeps driving it (hit markers etc.), it just isn't drawn
            }
            bool game = gMain != null && gMain.sprite != null;
            _main.enabled = game; _ring.enabled = !game;
            if (game) { _main.sprite = gMain.sprite; _main.type = gMain.type; _main.material = VRUiQueue.Overlay(gMain.material); var col = gMain.color; col.a = Mathf.Max(col.a, 0.85f); _main.color = col; }
            bool marker = gMarker != null && gMarker.sprite != null && gMarker.isActiveAndEnabled;
            _marker.enabled = marker;
            if (marker) { _marker.sprite = gMarker.sprite; _marker.color = gMarker.color; if (gMarker.material != null && gMarker.material != gMarker.defaultMaterial) _marker.material = VRUiQueue.Overlay(gMarker.material); }
        }

        static void RestoreFlat()
        {
            if (_flat != null) _flat.localScale = _flatScale;
            _flat = null;
        }

        public static void Hide()
        {
            _have = false;
            if (_root != null && _root.activeSelf) _root.SetActive(false);
        }

        /// <summary>Gives the crosshair back to the flat HUD (VR stopped).</summary>
        public static void Release() { Hide(); RestoreFlat(); }

        static Image MakeImage(string name, float px)
        {
            var go = new GameObject(name, typeof(RectTransform)); go.layer = VRManager.VRLayer;
            go.transform.SetParent(_root.transform, false);
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(px, px);
            var img = go.AddComponent<Image>(); img.raycastTarget = false; img.preserveAspect = true;
            return img;
        }

        static void Create()
        {
            _root = new GameObject("OnirismVR_Crosshair");
            Object.DontDestroyOnLoad(_root);
            _root.layer = VRManager.VRLayer;
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 32000;
            _root.GetComponent<RectTransform>().sizeDelta = new Vector2(Px, Px);
            _ring = MakeImage("Ring", Px * 0.64f); _ring.sprite = VRWeaponSelector.MakeCircle(128, 0.72f);
            var dot = MakeImage("Dot", Px * 0.07f); dot.sprite = VRWeaponSelector.MakeCircle(64, 0f); dot.color = new Color(1f, 1f, 1f, 0.9f);   // always-visible centre
            _main = MakeImage("GameCrosshair", Px);
            _marker = MakeImage("GameHitMarker", Px);
            VRUiQueue.Apply(_root);
            _root.SetActive(false);
        }
    }
}
