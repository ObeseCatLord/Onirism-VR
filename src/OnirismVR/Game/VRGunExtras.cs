using System.Collections.Generic;
using OnirismVR.VR;
using OnirismVR.XR;
using UnityEngine;

namespace OnirismVR.Game
{
    /// <summary>
    /// Long-gun extras:
    ///  * Picture-in-picture scopes for every weapon the game lets you zoom with (Weapon.canZoom): a scope camera
    ///    looking down the barrel renders into a lens at the back of the weapon's scope (its "*Scope" part, else the
    ///    top rear of the gun). Magnification = the game's own zoom (default FOV / Weapon.zoomValue), so the lens shows
    ///    a truly magnified view whatever its distance from your eye. The flat game's full-screen scope filter is off.
    ///  * Support hand: on rifles, bazookas, miniguns and scoped long guns, grip the front underside with your other
    ///    hand to hold it two-handed; the barrel then aims along the line between your hands.
    ///  * Manual reload for clip-fed guns (the flat game reloads automatically): grab a magazine from the pouch at the
    ///    front of your belt with your free hand and push it into the gun's magazine well. An empty gun dry-fires.
    /// </summary>
    public static class VRGunExtras
    {
        // ------------------------------------------------------------------ state
        static Weapon _for;                    // weapon the cached geometry belongs to
        static Vector3 _lensLocal, _wellLocal, _foreLocal;   // in the weapon root's local space
        static float _lensRadiusLocal;
        static bool _hasScopePart;

        public static bool Supporting { get; private set; }
        public static int SupportHand { get; private set; } = -1;
        public static int MagHand { get; private set; } = -1;
        public static readonly bool[] NearForegrip = new bool[2];
        /// <summary>The free hand is around the held gun's front (30 cm): its grip reaches for the gun, never slides.</summary>
        public static readonly bool[] NearGun = new bool[2];
        static bool _supportSteers;   // the two-handed hold aims the gun (long guns)

        // ------------------------------------------------------------------ helpers
        static bool IsLongGun(Weapon w)
        {
            switch (w.weaponHoldType)
            {
                case Weapon.WeaponHoldType.Bubbler:
                case Weapon.WeaponHoldType.TwoHand:
                case Weapon.WeaponHoldType.Bazooka:
                case Weapon.WeaponHoldType.Minigun:
                    return true;
                case Weapon.WeaponHoldType.Pistol:
                case Weapon.WeaponHoldType.Revolver:
                case Weapon.WeaponHoldType.DualWield:
                    return false;
                default:
                    return w.canZoom;
            }
        }

        public static bool ManualReloadApplies(Weapon w) => w != null && Plugin.Cfg.ManualReload.Value && w.clipsize > 1;

        /// <summary>True when the held gun must be reloaded by hand before it can fire again.</summary>
        public static bool EmptyNeedsReload
        {
            get
            {
                var inv = VRGameplay.Inv;
                var w = inv != null && inv.activeWeapon != null ? inv.activeWeapon.GetComponent<Weapon>() : null;
                return ManualReloadApplies(w) && w.clipCount <= 0;
            }
        }

        static void Measure(Weapon w)
        {
            _for = w;
            var root = w.transform;
            var exit = w.projectileExit != null ? w.projectileExit.transform : null;
            Vector3 muzzle = exit != null ? root.InverseTransformPoint(exit.position) : Vector3.forward * 0.5f;
            Vector3 barrel = exit != null ? root.InverseTransformDirection(exit.forward).normalized : Vector3.forward;
            Vector3 up = VRWeapons.GunUpLocalFor(w, barrel);

            // whole-gun bounds in root space (along barrel / up)
            float minB = 0, maxB = 0, maxU = 0, minU = 0; bool any = false;
            Transform scope = null;
            foreach (var r in w.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                if (scope == null && r.name.ToLowerInvariant().Contains("scope")) scope = r.transform;
                foreach (var c in Corners(r))
                {
                    var p = root.InverseTransformPoint(c);
                    float b = Vector3.Dot(p, barrel), u = Vector3.Dot(p, up);
                    if (!any) { minB = maxB = b; minU = maxU = u; any = true; }
                    else { minB = Mathf.Min(minB, b); maxB = Mathf.Max(maxB, b); minU = Mathf.Min(minU, u); maxU = Mathf.Max(maxU, u); }
                }
            }
            float len = Mathf.Max(0.1f, maxB - minB);

            _hasScopePart = scope != null;
            if (scope != null)
            {
                // rear end of the scope part, on its axis
                var r = scope.GetComponent<Renderer>();
                float sMin = float.MaxValue; Vector3 sum = Vector3.zero; int n = 0; float rad = 0;
                var pts = new List<Vector3>();
                foreach (var c in Corners(r)) { var p = root.InverseTransformPoint(c); pts.Add(p); sum += p; n++; sMin = Mathf.Min(sMin, Vector3.Dot(p, barrel)); }
                var centre = sum / Mathf.Max(n, 1);
                foreach (var p in pts) rad = Mathf.Max(rad, Vector3.ProjectOnPlane(p - centre, barrel).magnitude);
                _lensLocal = centre + barrel * (sMin - Vector3.Dot(centre, barrel));
                _lensRadiusLocal = Mathf.Clamp(rad * 0.32f, 0.012f, 0.04f);   // world AABB corners overestimate the tube radius
            }
            else
            {
                // no separate scope part (AWP...): the top rear third of the gun
                _lensLocal = barrel * (minB + len * 0.3f) + up * (maxU + 0.01f);
                _lensRadiusLocal = 0.022f;
            }
            _foreLocal = muzzle * 0.58f + barrel * 0f - up * Mathf.Max(0.03f, (Vector3.Dot(muzzle, up) - minU) * 0.5f);
            _wellLocal = barrel * (minB + len * 0.45f) - up * Mathf.Max(0.04f, -minU * 0.6f);
            VRLog.Info($"Gun '{w.name}': scope={(scope ? scope.name : "none")} zoom={w.canZoom}/{w.zoomValue} long={IsLongGun(w)} clip={w.clipsize} lens={_lensLocal} r={_lensRadiusLocal:F3} fore={_foreLocal} well={_wellLocal}");
        }

        static IEnumerable<Vector3> Corners(Renderer r)
        {
            var b = r.bounds;   // world AABB is enough for these rough placements
            for (int i = 0; i < 8; i++)
                yield return b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
        }

        /// <summary>Dev aid: world positions of the foregrip / magazine well of the held gun.</summary>
        public static bool DebugPoint(string which, out Vector3 world)
        {
            world = default;
            var inv = VRGameplay.Inv; var w = inv != null && inv.activeWeapon != null ? inv.activeWeapon.GetComponent<Weapon>() : null;
            if (w == null) return false;
            if (w != _for) Measure(w);
            world = w.transform.TransformPoint(which == "well" ? _wellLocal : which == "lens" ? _lensLocal : _foreLocal);
            return true;
        }

        public static string Describe() => $"support={Supporting}/{SupportHand} mag={MagHand} near={NearForegrip[0]}/{NearForegrip[1]} empty={EmptyNeedsReload} scope={(_lens != null && _lens.activeSelf)} fov={(_scopeCam ? _scopeCam.fieldOfView : 0):F2} scopeRenders={_scopeRenders}/{_scopeFrames} (full {ScopeShadowRenders}, light {ScopeLightRenders}) detail={_scopeDetail}";
        static int _scopeRenders, _scopeFrames;   // dev readout: frames the scope was rendered / frames a scoped gun was held

        // ------------------------------------------------------------------ support hand (called by VRWeapons while posing the gun)

        /// <summary>Barrel direction for a two-handed hold (main hand to support hand), or false.</summary>
        public static bool SupportAim(VRRig rig, Weapon w, int mainHand, out Vector3 dir)
        {
            dir = default;
            if (!Supporting || !_supportSteers || SupportHand < 0 || SupportHand == mainHand) return false;
            var hands = rig.Hands;
            if (!hands[SupportHand].PoseValid || !hands[mainHand].PoseValid) return false;
            Vector3 a = rig.ToWorldPoint(hands[mainHand].GripPosition + Vector3.up * rig.FloorOffset);
            Vector3 b = rig.ToWorldPoint(hands[SupportHand].GripPosition + Vector3.up * rig.FloorOffset);
            var d = b - a;
            if (d.sqrMagnitude < 1e-6f) return false;
            dir = d.normalized;
            return true;
        }

        // ------------------------------------------------------------------ per frame, after the gun is posed

        public static void Update(VRRig rig)
        {
            var inv = VRGameplay.Inv;
            var hands = rig.Hands;
            var w = inv != null && inv.activeWeapon != null ? inv.activeWeapon.GetComponent<Weapon>() : null;
            SuppressFlatScope();
            if (!VRGameplay.PlayerMode || w == null || hands == null || !VRGameplay.MuzzleAiming || VRVehicles.Driving)
            {
                EndSupport(false); DropMag(false); HideScope();
                NearGun[0] = NearGun[1] = false;
                return;
            }
            if (w != _for) { EndSupport(false); DropMag(false); Measure(w); }
            var wt = w.transform;
            int main = VRWeapons.HeldHand, off = 1 - main;
            float s = rig.Scale;

            // ---- support hand
            Vector3 fore = wt.TransformPoint(_foreLocal);
            Vector3 offPalm = rig.ToWorldPoint(hands[off].GripPosition + Vector3.up * rig.FloorOffset);
            // any gun can be held with both hands (the free hand gripping its front); a long gun's barrel then follows the
            // line between your hands, a short one keeps aiming with the gun hand (too short a lever to steer steadily)
            bool twoHand = Plugin.Cfg.TwoHandedGrip.Value && VRWeapons.UmbrellaHand != off;
            _supportSteers = IsLongGun(w);
            NearForegrip[off] = twoHand && hands[off].PoseValid && Vector3.Distance(offPalm, fore) < 0.14f * s && MagHand < 0;
            NearForegrip[main] = false;
            NearGun[off] = hands[off].PoseValid && Vector3.Distance(offPalm, fore) < 0.3f * s; NearGun[main] = false;
            if (!Supporting && NearForegrip[off] && hands[off].GripDown && VRWeapons.Zone[off] == 0)
            {
                Supporting = true; SupportHand = off; VRHaptics.Grab(off);
            }
            if (Supporting && (!hands[SupportHand].GripHeld || SupportHand != off || !twoHand || Vector3.Distance(offPalm, fore) > 0.35f * s))
                EndSupport(true);
            if (Supporting)
            {
                // the support hand rides on the foregrip
                var palm = VRBody.NaturalPalm(rig, SupportHand);
                palm.position = fore;
                VRBody.ResolveArm(rig, SupportHand, palm);
            }

            // ---- manual reload
            if (ManualReloadApplies(w))
            {
                if (MagHand >= 0)
                {
                    var mh = hands[MagHand];
                    if (!mh.GripHeld) DropMag(true);
                    else
                    {
                        PlaceMag(rig);
                        Vector3 well = wt.TransformPoint(_wellLocal);
                        Vector3 magPos = rig.ToWorldPoint(mh.GripPosition + Vector3.up * rig.FloorOffset);
                        if (Vector3.Distance(magPos, well) < 0.14f * s) Insert(w);
                    }
                }
            }
            else DropMag(false);

            // ---- scope
            if (w.canZoom && Plugin.Cfg.Scopes.Value) RenderScope(rig, w);
            else HideScope();
        }

        /// <summary>VR stopped: no scope lens, magazine or support grip left behind.</summary>
        public static void Release() { EndSupport(false); DropMag(false); HideScope(); }

        static void EndSupport(bool haptic)
        {
            if (Supporting && haptic && SupportHand >= 0) VRHaptics.HolsterStow(SupportHand);
            Supporting = false; SupportHand = -1;
        }

        // ------------------------------------------------------------------ magazine

        static GameObject _mag;

        /// <summary>Free hand gripped the ammo pouch (front of the belt).</summary>
        public static void GrabMagazine(int hand)
        {
            var inv = VRGameplay.Inv;
            var w = inv != null && inv.activeWeapon != null ? inv.activeWeapon.GetComponent<Weapon>() : null;
            if (!ManualReloadApplies(w) || VRWeapons.Holds(hand)) return;
            DropMag(false);
            MagHand = hand;
            if (w.clipProp != null)
            {
                try
                {
                    // made under an inactive holder and stripped of its scripts before it ever becomes active: the prop's own
                    // Awake / OnEnable (a timed self-destruct, a network spawn...) never run for this hand-held copy
                    if (_magHolder == null) { _magHolder = new GameObject("OnirismVR_MagHolder"); _magHolder.SetActive(false); Object.DontDestroyOnLoad(_magHolder); }
                    _mag = Object.Instantiate(w.clipProp, _magHolder.transform);
                    foreach (var mb in _mag.GetComponentsInChildren<MonoBehaviour>(true)) try { Object.DestroyImmediate(mb); } catch { if (mb) mb.enabled = false; }
                    foreach (var rb in _mag.GetComponentsInChildren<Rigidbody>(true)) { rb.isKinematic = true; rb.detectCollisions = false; }
                    foreach (var c in _mag.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                    foreach (var a in _mag.GetComponentsInChildren<Animator>(true)) a.enabled = false;
                    _mag.transform.SetParent(null, true);
                }
                catch { _mag = null; }
            }
            VRHaptics.Grab(hand);
        }

        static void PlaceMag(VRRig rig)
        {
            if (_mag == null || MagHand < 0) return;
            var palm = VRBody.PalmBone(MagHand);
            var p = VRBody.NaturalPalm(rig, MagHand);
            _mag.transform.SetPositionAndRotation(palm != null ? palm.position : p.position, p.rotation);
        }

        static void DropMag(bool haptic)
        {
            if (_mag != null) Object.Destroy(_mag);
            _mag = null;
            if (haptic && MagHand >= 0) VRHaptics.SwingDenied(MagHand);
            MagHand = -1;
        }

        /// <summary>Dev command: empty the held gun(s), then put a magazine in by hand.</summary>
        internal static string HandReloadDev()
        {
            var inv = VRGameplay.Inv;
            var w = inv != null && inv.activeWeapon != null ? inv.activeWeapon.GetComponent<Weapon>() : null;
            if (w == null) return "no gun";
            string Clips() => $"{w.clipCount}/{w.clipsize}" + (w.secondary != null ? $" + {w.secondary.clipCount}/{w.secondary.clipsize}" : "");
            string start = Clips();
            w.clipCount = 0; if (w.secondary != null) w.secondary.clipCount = 0;
            GrabMagazine(1 - VRWeapons.HeldHand);
            string grabbed = $"applies={ManualReloadApplies(w)} mag={MagHand}";
            Insert(w);
            return $"{start} -> emptied -> {grabbed} -> {Clips()}";
        }

        static void Insert(Weapon w)
        {
            int h = MagHand;
            DropMag(false);
            try
            {
                int full = (int)(w.clipsize * w.GetClipMult());
                _allowReload = true;
                if (w.secondary != null) { w.secondary.Reload(); w.secondary.fireCooldownTime = w.secondary.fireCooldown; }   // dual guns: both at once
                if (w.clipCount != full) w.Reload();               // the game's own reload: refill, gun animation, old clip drops
                _allowReload = false;
                w.clipCount = full;
                w.fireCooldownTime = w.fireCooldown;               // no extra reload delay: you just did it by hand
            }
            catch (System.Exception e) { _allowReload = false; VRLog.Warn("reload: " + e.Message); }
            VRHaptics.HolsterDraw(h);
            VRHaptics.HolsterDraw(VRWeapons.HeldHand);
        }

        // the game's automatic reloads are skipped while manual reload applies (see Patches)
        static bool _allowReload;
        internal static bool AutoReload_Pre(Weapon __instance)
        {
            if (_allowReload || !Patches.VRActive || __instance == null || __instance.player == null || __instance.player != VRGameplay.Player) return true;
            return !ManualReloadApplies(__instance);
        }
        internal static bool InventoryReload_Pre(Weapon weapon) => AutoReload_Pre(weapon);

        static float _lastDry;
        /// <summary>Trigger pulled on an empty gun: dry click.</summary>
        public static void DryFire(int hand)
        {
            if (Time.unscaledTime - _lastDry < 0.2f) return;
            _lastDry = Time.unscaledTime;
            VRHaptics.SwingDenied(hand);
        }

        // ------------------------------------------------------------------ scope

        static GameObject _magHolder;
        static Camera _scopeCam;
        public static Camera ScopeCamera => _scopeCam;
        static RenderTexture _scopeRT, _scopeRTFull, _scopeRTSmall;
        // the lens only gets the full picture (640 px, 2x MSAA, shadows) while it is big in your view (aiming through it);
        // otherwise a small one without a shadow map of its own, which the scope camera would otherwise render every frame
        static bool _scopeDetail, _scopeHasImage, _gunRenderersScoped; static Weapon _gunRenderersFor;
        public static int ScopeShadowRenders, ScopeLightRenders;   // dev readout
        public static int ScopeDevMode;   // dev: 0 by lens size, 1 always full, 2 always light
        static GameObject _lens, _lensRim;
        static Material _lensMat, _rimMat, _lineMat, _alphaMat;
        const int ScopeRes = 640;

        // the game camera's full-screen scope filter, looked up once per camera (every frame it allocated the component list)
        static CameraController _filterFor; static Behaviour _flatScopeFilter;
        static void SuppressFlatScope()
        {
            var cam = VRGameplay.Cam;
            if (cam == null || !Patches.VRActive) return;
            if (cam != _filterFor)
            {
                _filterFor = cam; _flatScopeFilter = null;
                foreach (var b in cam.GetComponents<Behaviour>())
                    if (b != null && b.GetType().Name == "CameraFilterPack_Vision_SniperScore") { _flatScopeFilter = b; break; }
            }
            if (_flatScopeFilter != null && _flatScopeFilter.enabled) _flatScopeFilter.enabled = false;
        }

        static void RenderScope(VRRig rig, Weapon w)
        {
            var game = VRGameplay.Cam != null ? VRGameplay.Cam.cameraComponent : null;
            if (game == null || w.projectileExit == null) { HideScope(); return; }
            EnsureScope();
            var wt = w.transform;
            var exit = w.projectileExit.transform;
            Vector3 barrel = exit.forward;
            Vector3 up = Vector3.ProjectOnPlane(wt.rotation * VRWeapons.GunUpLocalFor(w, wt.InverseTransformDirection(barrel)), barrel).normalized;
            if (up.sqrMagnitude < 1e-4f) up = Vector3.up;
            Vector3 lens = wt.TransformPoint(_lensLocal);
            float radius = Mathf.Max(_lensRadiusLocal * wt.lossyScale.x, 0.02f * rig.Scale);

            // magnification from the game's own zoom; field of view from the lens' size as seen from your eye
            Vector3 eye = rig.ToWorldPoint(rig.HeadLocal.position);
            float dist = Mathf.Max(Vector3.Distance(eye, lens), radius * 2f);
            float lensAngle = 2f * Mathf.Atan(radius / dist) * Mathf.Rad2Deg;
            float baseFov = 60f;
            try { if (SaveManager.manager != null) baseFov = SaveManager.manager.GetFOV(); } catch { }
            float mag = Mathf.Max(1.5f, baseFov / Mathf.Max(w.zoomValue, 1f));   // the game's own zoom
            float fov = Mathf.Clamp(lensAngle / mag * 1.0f, 0.3f, 40f);

            // the scope camera looks down the barrel from just ahead of the muzzle (never sees the gun itself). It is a whole
            // extra scene render (with its own shadows): skipped while the lens is outside your view (gun at your side,
            // looking away); it renders again the frame the lens comes into view
            _scopeFrames++;
            float lensPx = lensAngle * PixelsPerDegree();
            // a lens a few dozen pixels wide keeps its last picture; a small (non-aiming) lens is refreshed every other frame
            bool due = !_scopeHasImage || ScopeDevMode != 0 || (lensPx >= 40f && (_scopeDetail || (Time.frameCount & 1) == 0));
            if (due && LensInView(rig, eye, lens, radius))
            {
                _scopeRenders++; _scopeHasImage = true;
                _scopeDetail = _scopeDetail ? lensPx > 170f : lensPx > 220f;   // hysteresis: no flicker at the threshold
                if (ScopeDevMode != 0) _scopeDetail = ScopeDevMode == 1;
                var rt = _scopeDetail ? _scopeRTFull : _scopeRTSmall;
                if (_scopeRT != rt) { _scopeRT = rt; _lensMat.mainTexture = rt; }
                var shadows = QualitySettings.shadows;
                if (!_scopeDetail) QualitySettings.shadows = ShadowQuality.Disable;
                Vector3 camPos = lens + barrel * (Vector3.Dot(exit.position - lens, barrel) + 0.03f * rig.Scale);
                _scopeCam.CopyFrom(game);   // (copies the game camera's transform too: placed below)
                _scopeCam.enabled = false;
                _scopeCam.targetTexture = _scopeRT;
                _scopeCam.rect = new Rect(0, 0, 1, 1);
                _scopeCam.ResetProjectionMatrix();
                _scopeCam.fieldOfView = fov; _scopeCam.aspect = 1f;
                _scopeCam.nearClipPlane = 0.05f * rig.Scale;
                _scopeCam.cullingMask = game.cullingMask & ~(1 << VRManager.VRLayer);
                _scopeCam.depthTextureMode = DepthTextureMode.None;   // the game camera's depth / motion vectors: nothing reads them here
                _scopeCam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(barrel, up));
                try { _scopeCam.Render(); } catch (System.Exception e) { VRLog.Warn("scope render: " + e.Message); }
                finally { QualitySettings.shadows = shadows; }
                if (_scopeDetail) ScopeShadowRenders++; else ScopeLightRenders++;
                DrawReticle();
            }

            // aiming down the scope: the rest of the gun (stock, receiver) would fill your view, so only the lens is drawn
            var headFwd = rig.Origin.rotation * rig.HeadLocal.rotation * Vector3.forward;
            ScopedIn = dist < 0.22f * rig.Scale && Vector3.Angle(headFwd, barrel) < 30f;
            if (ScopedIn != _wasScopedIn) { _wasScopedIn = ScopedIn; VRHaptics.Tick(VRWeapons.HeldHand, 0.12f); }
            if (ScopedIn != _gunRenderersScoped || w != _gunRenderersFor)
            {
                _gunRenderersScoped = ScopedIn; _gunRenderersFor = w;
                _gunRenderers.Clear();
                if (ScopedIn) w.GetComponentsInChildren(false, _gunRenderers);
            }

            // the lens faces back toward you
            _lens.SetActive(true); _lensRim.SetActive(true);
            var rot = Quaternion.LookRotation(-barrel, up);
            _lens.transform.SetPositionAndRotation(lens, rot);
            _lens.transform.localScale = Vector3.one * radius;
            _lensRim.transform.SetPositionAndRotation(lens + barrel * (radius * 0.05f), rot);
            _lensRim.transform.localScale = Vector3.one * radius * 1.14f;
        }

        /// <summary>Eye image pixels per degree of view (horizontal), to size the lens picture.</summary>
        static float PixelsPerDegree()
        {
            var xr = XrRuntime.Instance;
            if (xr == null || !xr.ViewsValid) return 20f;
            var f = xr.Views[0].fov;
            float deg = (f.angleRight - f.angleLeft) * Mathf.Rad2Deg;
            return deg > 1f ? xr.EyeWidth / deg : 20f;
        }

        /// <summary>The lens can be on screen this frame: inside the headset's field of view (either eye, generous margin for
        /// the lens size, the eye offsets and the late view update).</summary>
        static bool LensInView(VRRig rig, Vector3 eye, Vector3 lens, float radius)
        {
            var xr = XrRuntime.Instance;
            if (xr == null || !xr.ViewsValid) return true;
            float tan = 0f;
            for (int i = 0; i < 2; i++)
            {
                var f = xr.Views[i].fov;
                tan = Mathf.Max(tan, Mathf.Max(Mathf.Max(Mathf.Abs(Mathf.Tan(f.angleLeft)), Mathf.Abs(Mathf.Tan(f.angleRight))),
                                               Mathf.Max(Mathf.Abs(Mathf.Tan(f.angleUp)), Mathf.Abs(Mathf.Tan(f.angleDown)))));
            }
            if (tan <= 0f) return true;
            var local = Quaternion.Inverse(rig.Origin.rotation * rig.HeadLocal.rotation) * (lens - eye);
            float margin = radius * 2f + 0.06f * rig.Scale;
            float reach = Mathf.Max(local.z, 0f) * tan + margin;
            return local.z > -margin && Mathf.Abs(local.x) <= reach && Mathf.Abs(local.y) <= reach;
        }

        public static bool ScopedIn;
        static bool _wasScopedIn;
        static readonly List<Renderer> _gunRenderers = new List<Renderer>();

        /// <summary>Eye renders: hide the gun body while you look through its scope (restored right after).</summary>
        public static void SetGunVisibleToEyes(bool visible)
        {
            if (!ScopedIn) return;
            foreach (var r in _gunRenderers) if (r != null) r.forceRenderingOff = !visible;
        }

        public static string AimScopeDev(VRRig rig, XrRuntime xr)
        {
            var inv = VRGameplay.Inv; var w = inv != null && inv.activeWeapon != null ? inv.activeWeapon.GetComponent<Weapon>() : null;
            if (w == null) return "no gun";
            if (w != _for) Measure(w);
            int h = VRWeapons.HeldHand;
            var hand = xr.Input.Hands[h];
            Vector3 lensT = rig.Origin.InverseTransformPoint(w.transform.TransformPoint(_lensLocal)) - Vector3.up * rig.FloorOffset;
            Vector3 off = lensT - hand.GripPosition;
            var head = xr.Head;
            Vector3 want = head.position + head.rotation * Vector3.forward * 0.09f;
            var headYaw = Quaternion.Euler(0, head.rotation.eulerAngles.y, 0);
            var gripTarget = want - off;
            XR.VRDebugInput.SetHand(h, Quaternion.Inverse(headYaw) * (gripTarget - head.position), Vector3.zero);
            return "lens moved before the eye";
        }

        static void HideScope()
        {
            ScopedIn = false; _scopeHasImage = false;
            _gunRenderersScoped = false; _gunRenderersFor = null; _gunRenderers.Clear();
            if (_lens != null && _lens.activeSelf) { _lens.SetActive(false); _lensRim.SetActive(false); }
        }

        static void DrawReticle()
        {
            var prev = RenderTexture.active;
            RenderTexture.active = _scopeRT;
            GL.PushMatrix(); GL.LoadOrtho();
            _lineMat.SetPass(0);
            GL.Begin(GL.QUADS);
            void Rect(float x0, float y0, float x1, float y1, Color c) { GL.Color(c); GL.Vertex3(x0, y0, 0); GL.Vertex3(x0, y1, 0); GL.Vertex3(x1, y1, 0); GL.Vertex3(x1, y0, 0); }
            var k = new Color(0.02f, 0.02f, 0.02f, 1f);
            float th = 1.6f / _scopeRT.width;
            Rect(0.0f, 0.5f - th, 0.47f, 0.5f + th, k); Rect(0.53f, 0.5f - th, 1f, 0.5f + th, k);
            Rect(0.5f - th, 0.0f, 0.5f + th, 0.47f, k); Rect(0.5f - th, 0.53f, 0.5f + th, 1f, k);
            // thicker posts toward the edge
            Rect(0.0f, 0.5f - th * 3, 0.3f, 0.5f + th * 3, k); Rect(0.7f, 0.5f - th * 3, 1f, 0.5f + th * 3, k);
            Rect(0.5f - th * 3, 0.0f, 0.5f + th * 3, 0.3f, k);
            Rect(0.5f - th * 1.5f, 0.5f - th * 1.5f, 0.5f + th * 1.5f, 0.5f + th * 1.5f, new Color(1f, 0.15f, 0.1f, 1f));
            GL.End();
            // scene renders leave arbitrary alpha; the lens may blend with it (Sprites fallback): force it to 1
            _alphaMat.SetPass(0);
            GL.Begin(GL.QUADS); GL.Color(new Color(0, 0, 0, 1));
            GL.Vertex3(0, 0, 0); GL.Vertex3(0, 1, 0); GL.Vertex3(1, 1, 0); GL.Vertex3(1, 0, 0);
            GL.End();
            GL.PopMatrix();
            RenderTexture.active = prev;
        }

        static void EnsureScope()
        {
            if (_scopeCam != null) return;
            var go = new GameObject("OnirismVR_ScopeCamera");
            Object.DontDestroyOnLoad(go);
            _scopeCam = go.AddComponent<Camera>();
            _scopeCam.enabled = false;
            _scopeRTFull = new RenderTexture(ScopeRes, ScopeRes, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "OnirismVR_Scope", antiAliasing = 2 };
            _scopeRTFull.Create();
            _scopeRTSmall = new RenderTexture(ScopeRes / 2, ScopeRes / 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "OnirismVR_ScopeSmall", antiAliasing = 1 };
            _scopeRTSmall.Create();
            _scopeRT = _scopeRTSmall;

            _lineMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            _lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            _lineMat.SetInt("_ZWrite", 0); _lineMat.SetInt("_Cull", 0);
            _lineMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
            _lineMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);

            // lens: opaque disc showing the scope image (ignores the render's alpha); rim: black ring around it
            var unlit = Shader.Find("Unlit/Texture");
            _lensMat = new Material(unlit != null ? unlit : Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave, mainTexture = _scopeRT };
            _alphaMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            _alphaMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One); _alphaMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            _alphaMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always); _alphaMat.SetInt("_ZWrite", 0); _alphaMat.SetInt("_Cull", 0);
            VRLog.Info("Scope lens shader: " + _lensMat.shader.name);
            _rimMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            _rimMat.SetColor("_Color", new Color(0.03f, 0.03f, 0.035f, 1f));
            _rimMat.SetInt("_Cull", 0);
            _lens = MakeDisc("OnirismVR_ScopeLens", _lensMat, true);
            _lensRim = MakeDisc("OnirismVR_ScopeRim", _rimMat, false);
        }

        static GameObject MakeDisc(string name, Material mat, bool uv)
        {
            const int Seg = 40;
            var verts = new Vector3[Seg + 1]; var uvs = new Vector2[Seg + 1]; var cols = new Color[Seg + 1]; var tris = new int[Seg * 6];
            verts[0] = Vector3.zero; uvs[0] = new Vector2(0.5f, 0.5f); cols[0] = Color.white;
            for (int i = 0; i < Seg; i++)
            {
                float a = i * Mathf.PI * 2f / Seg;
                // seen from the eye the disc's front faces -Z of its transform (LookRotation(-barrel))... we draw both sides
                verts[i + 1] = new Vector3(-Mathf.Cos(a), Mathf.Sin(a), 0f);
                uvs[i + 1] = new Vector2(0.5f + 0.5f * Mathf.Cos(a), 0.5f + 0.5f * Mathf.Sin(a));
                cols[i + 1] = Color.white;
                tris[i * 3] = 0; tris[i * 3 + 1] = i + 1; tris[i * 3 + 2] = (i + 1) % Seg + 1;
                int b = Seg * 3 + i * 3; tris[b] = 0; tris[b + 1] = (i + 1) % Seg + 1; tris[b + 2] = i + 1;   // double-sided
            }
            var mesh = new Mesh { name = name, vertices = verts, uv = uvs, colors = cols, triangles = tris };
            mesh.RecalculateBounds();
            var go = new GameObject(name);
            Object.DontDestroyOnLoad(go);
            go.layer = VRManager.VRLayer;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
            go.SetActive(false);
            return go;
        }
    }
}
