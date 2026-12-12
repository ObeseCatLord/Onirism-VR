using HarmonyLib;
using System;
using System.Collections;
using System.Reflection;
using OnirismVR.VR;
using OnirismVR.XR;
using UnityEngine;

namespace OnirismVR.Game
{
    /// <summary>
    /// Guns follow the weapon-hand controller (shots leave the real muzzle along the controller's aim ray),
    /// gripping at the hip draws the umbrella, and physically swinging the umbrella deals damage through a
    /// game-native Damage hitbox so knockback, crates, kill icons etc. all behave like the real thing.
    /// </summary>
    public static class VRWeapons
    {
        static MeleeWeapon _hitboxOwner;
        static GameObject _hitbox;
        static Damage _hitboxDamage;
        static float _swingActiveUntil, _nextSwing;
        static Vector3 _lastTip; static bool _haveTip;
        static float _shaftLength = 0.8f;
        static Vector3 _shaftAxisLocal = Vector3.forward;
        static Transform _shaftRoot, _shaftTipT;   // live shaft: melee root (in the palm) -> tip bone

        /// <summary>Current shaft in world space. The umbrella is skinned and its bones are animated by its own
        /// Animator, so the direction is measured live from the tip bone rather than cached once.</summary>
        public static bool LiveShaft(out Vector3 basePos, out Vector3 dir, out float len)
        {
            basePos = Vector3.zero; dir = Vector3.forward; len = _shaftLength;
            var inv = VRGameplay.Inv; if (inv == null || inv.pickedMelee == null) return false;
            var root = inv.pickedMelee.transform;
            basePos = root.position;
            if (_shaftRoot == root && _shaftTipT != null)
            {
                var d = _shaftTipT.position - basePos;
                len = d.magnitude;
                if (len > 1e-3f) { dir = d / len; return true; }
            }
            dir = root.TransformDirection(_shaftAxisLocal).normalized;
            len = _shaftLength * root.lossyScale.x;
            return true;
        }
        static GameObject _lastActiveWeapon;

        /// <summary>Hand currently holding the gun / umbrella (set by the holster you draw from or the hand that opened
        /// the weapon selector). Its trigger fires or swings; the other hand's trigger uses gadgets.</summary>
        public static int ItemHand = -1;
        public static int HeldHand => ItemHand >= 0 ? ItemHand : VRInputBridge.WeaponHand;
        public static bool HoldingItem => VRGameplay.Inv != null && (VRGameplay.Inv.activeWeapon != null || VRGameplay.UmbrellaOut);
        /// <summary>A gun in one hand and the umbrella in the other. Pulling the gun's trigger puts the umbrella away.</summary>
        public static bool Dual => VRGameplay.Inv != null && VRGameplay.Inv.activeWeapon != null && VRGameplay.MeleeVisible;
        /// <summary>Hand holding the umbrella (the other one when a gun is drawn), -1 when it isn't out.</summary>
        public static int UmbrellaHand => !VRGameplay.MeleeVisible ? -1 : VRGameplay.Inv.activeWeapon != null ? 1 - HeldHand : HeldHand;
        /// <summary>This hand holds the gun or the umbrella.</summary>
        public static bool Holds(int h) => (HoldingItem && h == HeldHand) || h == UmbrellaHand;

        public static Damage HitboxDamage => _hitboxDamage;
        public static bool IsVRHitbox(Damage d) => d != null && d == _hitboxDamage;
        public static bool HitboxActive => _hitbox != null && _hitbox.activeSelf;
        public static float LastSwingSpeed, LastHipDistance, CurrentSwingSpeed;

        public static void Invalidate() { DestroyHitbox(); RestoreUmbrellaLocal(); _lastActiveWeapon = null; _upFor = null; }

        public static void Release()
        {
            if (_hitbox != null) _hitbox.SetActive(false);
            RestoreWeaponLocal();
            RestoreUmbrellaLocal();
        }

        // ---- gun roll: learned from the game's own hold animation (the gun is a child of the right palm with identity
        // local rotation, so the animated palm tells which way is "up" for this gun); fallback = your thumb direction.
        static Weapon _upFor; static Vector3 _gunUpLocal; static bool _upMeasured;

        static Vector3 GunUpLocal(Inventory inv, Weapon w, Vector3 barrelLocal)
        {
            if (w != _upFor)
            {
                _upFor = w; _upMeasured = false;
                _gunUpLocal = Quaternion.Inverse(VRBody.PalmFromAim(1)) * Vector3.up;   // palm-local controller-up, right hand
            }
            var rp = inv.weaponBone != null ? inv.weaponBone.transform : null;
            if (rp != null && w.transform.parent == rp && VRBody.PalmAnimated[1])
            {
                var anim = VRBody.AnimPalmRot[1];
                Vector3 barrelW = anim * barrelLocal;
                if (Mathf.Abs(barrelW.y) < 0.6f)          // the game's aiming pose, not a reload/holster flourish
                {
                    var m = Quaternion.Inverse(anim) * Vector3.up;
                    _gunUpLocal = _upMeasured ? Vector3.Slerp(_gunUpLocal, m, 0.15f) : m;
                    _upMeasured = true;
                }
            }
            var up = Vector3.ProjectOnPlane(_gunUpLocal, barrelLocal);
            return up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up;
        }

        public static bool GunUpMeasured => _upMeasured;
        /// <summary>The gun's "up" in its own space (as Carol holds it), for any code that needs the gun's roll.</summary>
        public static Vector3 GunUpLocalFor(Weapon w, Vector3 barrelLocal) => VRGameplay.Inv != null ? GunUpLocal(VRGameplay.Inv, w, barrelLocal) : Vector3.up;

        public static void Update(VRRig rig, XrRuntime xr)
        {
            var inv = VRGameplay.Inv; if (inv == null) return;
            var hands = rig.Hands; if (hands == null) return;
            if (ItemHand < 0) ItemHand = VRInputBridge.WeaponHand;
            int ih = ItemHand;
            var hand = hands[ih];

            if (inv.activeWeapon != _lastActiveWeapon) { RestoreWeaponLocal(); _lastActiveWeapon = inv.activeWeapon; }

            // ---------------- gun: barrel exactly down the controller's aim ray, roll as the game holds it
            VRGameplay.MuzzleAiming = false;
            if (inv.activeWeapon != null && hand.PoseValid && !VRVehicles.Driving)
            {
                inv.rangedWeaponHoldCountDown = float.PositiveInfinity;   // never auto-lower while VR-aiming
                var w = inv.activeWeapon.GetComponent<Weapon>();
                if (w != null && w.projectileExit != null)
                {
                    var aim = rig.ToWorld(new Pose(hand.AimPosition + Vector3.up * rig.FloorOffset, hand.AimRotation));
                    var wt = inv.activeWeapon.transform;
                    Vector3 barrel = Quaternion.Inverse(wt.rotation) * w.projectileExit.transform.forward;
                    Vector3 up = GunUpLocal(inv, w, barrel);
                    Quaternion rootRot = aim.rotation * Quaternion.Inverse(Quaternion.LookRotation(barrel, up));
                    // two-handed: the barrel follows the line from your gun hand to your support hand
                    if (VRGunExtras.SupportAim(rig, w, ih, out var supportDir))
                        rootRot = Quaternion.LookRotation(supportDir, aim.rotation * Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(barrel, up));
                    var palm = VRBody.PalmBone(ih);
                    Vector3 rootPos = palm != null ? palm.position : aim.position;
                    // Guns are modelled to sit in the right palm, their root to one side of the gun's centre plane. A gun
                    // can't be mirrored, so in the left hand that side is wrong: move the gun across, so its centre plane
                    // sits where the mirror image of the right-hand grip puts it.
                    if (ih == 0)
                    {
                        Vector3 side = Vector3.Cross(barrel, up).normalized;
                        rootPos -= 2f * (rootRot * Vector3.Scale(wt.lossyScale, side * GunPlane(w, wt, barrel, up, side)));
                    }
                    wt.SetPositionAndRotation(rootPos, rootRot);
                    VRGameplay.MuzzleAiming = true;
                    _vrGun = inv.activeWeapon; _vrGunPos = rootPos - VRGameplay.Player.transform.position; _vrGunRot = rootRot; _vrGunFrame = Time.frameCount;
                    MuzzleRay = new Ray(w.projectileExit.transform.position, w.projectileExit.transform.forward);
                }
            }

            // ---------------- umbrella: shaft out of the top of your fist, in whichever hand holds it
            if (_keepOut && !Dual) _keepOut = false;
            int uh = UmbrellaHand;
            if (uh >= 0 && inv.pickedMelee != null && hands[uh].PoseValid && !VRVehicles.Driving) PoseUmbrella(rig, inv, hands[uh], uh);
            else RestoreUmbrellaLocal();

            // ---------------- holsters (real-body space), either hand
            SupportHandNearGun = inv.activeWeapon != null && !Dual && hands[1 - ih].PoseValid && hand.PoseValid
                                 && Vector3.Distance(hands[1 - ih].GripPosition, hand.GripPosition) < 0.22f;
            for (int h = 0; h < 2; h++)
            {
                int zone = HolsterZone(rig, h);
                bool can = zone != 0 && ZoneHasAction(inv, zone, h);
                if (can && (zone != _lastZone[h] || !_lastCan[h])) { VRHaptics.HolsterHover(h); _lingerAt[h] = Time.unscaledTime + 0.4f; }
                else if (can && Time.unscaledTime >= _lingerAt[h]) { VRHaptics.HolsterLinger(h); _lingerAt[h] = Time.unscaledTime + 0.35f; }
                _lastZone[h] = zone; _lastCan[h] = can;
                if (hands[h].GripDown && zone != 0 && zone != ZoneGadget && !VRWeaponSelector.IsOpen && VRVehicles.Current == VRVehicles.Mode.None && !VRClimb.Active)
                    HolsterGrab(inv, h, zone);
            }

            // ---------------- charge weapons rumble while charging
            if (inv.activeWeapon != null)
            {
                var cw = inv.activeWeapon.GetComponent<Weapon>();
                if (cw != null && cw.chargeWeapon && cw.charging) VRHaptics.Charging(ih, cw.timeCharging / 1.5f);
            }

            // ---------------- physical melee
            uh = UmbrellaHand;
            UpdateMelee(rig, xr, inv, uh >= 0 ? hands[uh] : hand, uh >= 0 ? uh : ih);
        }

        public static Ray MuzzleRay;

        // ---- a gun's centre plane (its mirror plane), measured once per gun from its silhouette seen from above around
        // the grip: the muzzle (one of two barrels...) and the model's bounds (a side magazine...) both proved unreliable
        static readonly System.Collections.Generic.Dictionary<string, float> _gunPlane = new System.Collections.Generic.Dictionary<string, float>();
        static int _probeLayer = -2;

        /// <summary>Position of the gun's centre plane along <paramref name="side"/> (gun units, root = 0).</summary>
        static float GunPlane(Weapon w, Transform wt, Vector3 barrel, Vector3 up, Vector3 side)
        {
            if (!_planesLoaded) LoadPlanes();
            if (_gunPlane.TryGetValue(w.name, out var p)) return p;
            string how;
            float? m = null;
            try { m = MeasurePlane(wt, barrel, up, side); } catch (Exception e) { VRLog.Warn("gun plane: " + e.Message); }
            if (m.HasValue) { p = m.Value; how = "silhouette"; }
            else { p = Vector3.Dot(wt.InverseTransformPoint(w.projectileExit.transform.position), side); how = "muzzle (no silhouette)"; }
            _gunPlane[w.name] = p;
            VRLog.Info($"Gun '{w.name}': centre plane {p:F3} to the side of its grip ({how}); left hand moves it across");
            if (m.HasValue) SavePlane(w.name, p);
            return p;
        }

        // measured planes are kept on disk: the measurement (a small render and a synchronous read-back) is a hitch the
        // first time a gun is held in the left hand, now once ever instead of once per game session
        const string PlanesVersion = "v1";
        static bool _planesLoaded;
        static string PlanesFile => System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "OnirismVR_gunplanes.txt");
        static void LoadPlanes()
        {
            _planesLoaded = true;
            try
            {
                if (!System.IO.File.Exists(PlanesFile)) return;
                var lines = System.IO.File.ReadAllLines(PlanesFile);
                if (lines.Length == 0 || lines[0] != PlanesVersion) { System.IO.File.Delete(PlanesFile); return; }   // measured another way: again
                for (int i = 1; i < lines.Length; i++)
                {
                    int eq = lines[i].LastIndexOf('=');
                    if (eq > 0 && float.TryParse(lines[i].Substring(eq + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
                        _gunPlane[lines[i].Substring(0, eq)] = v;
                }
            }
            catch (Exception e) { VRLog.Warn("gun planes file: " + e.Message); }
        }
        static void SavePlane(string gun, float p)
        {
            try
            {
                if (!System.IO.File.Exists(PlanesFile)) System.IO.File.WriteAllText(PlanesFile, PlanesVersion + "\n");
                System.IO.File.AppendAllText(PlanesFile, gun + "=" + p.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\n");
            }
            catch (Exception e) { VRLog.Warn("gun planes file: " + e.Message); }
        }

        static float? MeasurePlane(Transform wt, Vector3 barrel, Vector3 up, Vector3 side)
        {
            if (_probeLayer == -2)
            {
                _probeLayer = -1;
                for (int l = VRManager.VRLayer - 1; l >= 8; l--) if (string.IsNullOrEmpty(LayerMask.LayerToName(l))) { _probeLayer = l; break; }
            }
            var rends = new System.Collections.Generic.List<(Renderer r, int layer)>();
            foreach (var r in wt.GetComponentsInChildren<Renderer>(false))
                if (r.enabled && !(r is ParticleSystemRenderer) && !(r is TrailRenderer) && !(r is LineRenderer)) rends.Add((r, r.gameObject.layer));
            if (rends.Count == 0) return null;
            // a free layer when the game leaves one; otherwise the mod's own UI layer with its panels off for this render
            int layer = _probeLayer >= 0 ? _probeLayer : VRManager.VRLayer;
            var hidden = new System.Collections.Generic.List<Renderer>();
            var canvases = new System.Collections.Generic.List<Canvas>();
            if (_probeLayer < 0)
            {
                foreach (var c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                    if (c.enabled && c.gameObject.layer == layer) { c.enabled = false; canvases.Add(c); }
                foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                    if (r.enabled && !r.forceRenderingOff && r.gameObject.layer == layer && !r.transform.IsChildOf(wt)) { r.forceRenderingOff = true; hidden.Add(r); }
            }
            const int N = 160;
            float scale = Mathf.Max(wt.lossyScale.x, 1e-5f), half = 0.4f * scale;
            var go = new GameObject("OnirismVR_GunPlaneProbe");
            var cam = go.AddComponent<Camera>();
            var rt = RenderTexture.GetTemporary(N, N, 24, RenderTextureFormat.ARGB32);
            Texture2D tex = null;
            try
            {
                foreach (var (r, _) in rends) r.gameObject.layer = layer;
                cam.enabled = false; cam.orthographic = true; cam.orthographicSize = half; cam.aspect = 1f;
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(1f, 0f, 1f, 1f);
                cam.cullingMask = 1 << layer; cam.allowMSAA = false; cam.allowHDR = false;
                cam.renderingPath = RenderingPath.Forward;
                Vector3 upW = wt.TransformDirection(up).normalized, barrelW = wt.TransformDirection(barrel).normalized;
                // from below, only what hangs under the grip point (the handle in the fist): image x = side, y = barrel
                cam.nearClipPlane = 1f - 0.3f * scale; cam.farClipPlane = 1f + 0.01f * scale;
                go.transform.SetPositionAndRotation(wt.position - upW * 1f, Quaternion.LookRotation(upW, barrelW));
                cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, N, N), 0, 0, false);
                RenderTexture.active = prev;
            }
            finally
            {
                foreach (var (r, l) in rends) if (r != null) r.gameObject.layer = l;
                foreach (var r in hidden) if (r != null) r.forceRenderingOff = false;
                foreach (var c in canvases) if (c != null) c.enabled = true;
                cam.targetTexture = null; RenderTexture.ReleaseTemporary(rt); UnityEngine.Object.Destroy(go);
            }
            if (Plugin.Cfg.DevCommands.Value)
                try { var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug"); System.IO.Directory.CreateDirectory(dir);
                      System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "plane_" + wt.name.Replace(' ', '_') + ".png"), tex.EncodeToPNG()); } catch { }
            var px = tex.GetPixels32(); UnityEngine.Object.Destroy(tex);
            // rows within 8 cm (gun units) of the grip along the barrel: the handle's centre, side to side
            float rowHalf = 0.08f * scale / (2f * half) * N;
            int y0 = Mathf.Max(0, Mathf.FloorToInt(N / 2f - rowHalf)), y1 = Mathf.Min(N - 1, Mathf.CeilToInt(N / 2f + rowHalf));
            double sum = 0; int filled = 0;
            for (int y = y0; y <= y1; y++)
                for (int x = 0; x < N; x++)
                {
                    var c = px[y * N + x];
                    if (Mathf.Abs(c.r - 255) + c.g + Mathf.Abs(c.b - 255) > 60) { sum += x; filled++; }
                }
            if (Plugin.Cfg.DevCommands.Value) VRLog.Info($"gun plane probe '{wt.name}': layer {layer}, {rends.Count} renderers, {filled} handle pixels in rows {y0}-{y1}, centre column {(filled > 0 ? sum / filled : -1):F1} of {N}");
            if (filled < 15) return null;
            float xWorld = ((float)(sum / filled) + 0.5f) / N * 2f * half - half;
            return xWorld / scale;
        }

        // The game animates Carol in the physics step, which runs before its weapon code: by the time a shot reads the
        // muzzle, the gun has been carried back to the flat game's aiming pose (shots went 3-5 deg off where your hand
        // points). The VR pose is re-applied right before the weapon reads it (Weapon.Update and the Fire coroutine).
        static GameObject _vrGun; static Vector3 _vrGunPos; static Quaternion _vrGunRot; static int _vrGunFrame = -10;
        public static void ReapplyGunPose(Weapon w)
        {
            if (w == null || _vrGun == null || w.gameObject != _vrGun || Time.frameCount - _vrGunFrame > 2 || VRGameplay.Player == null || !VRGameplay.MuzzleAiming) return;
            w.transform.SetPositionAndRotation(VRGameplay.Player.transform.position + _vrGunPos, _vrGunRot);
        }

        // umbrella: the game's own grip (umbrella local pose in the right palm) is kept, and the palm is turned so the
        // shaft points where you hold it. In the left hand the same grip is mirrored onto the left palm.
        static Transform _umT; static Vector3 _umLocalPos; static Quaternion _umLocalRot; static bool _umPosed;

        static void CaptureUmbrella(Transform um)
        {
            if (_umT == um) return;
            RestoreUmbrellaLocal(); _umT = um; _umLocalPos = um.localPosition; _umLocalRot = um.localRotation;
        }

        static Vector3 MirrorZ(Vector3 v) => new Vector3(v.x, v.y, -v.z);   // right palm frame -> left palm frame (Carol's rig)

        static Vector3 DesiredShaft(VRRig rig, XrHandState hand)
        {
            var grip = rig.Origin.rotation * hand.GripRotation;
            return grip * Quaternion.Euler(-15f, 0, 0) * Vector3.forward;   // like a sword: along the axis through your fist
        }

        /// <summary>Called by VRBody before the arm IK: turns the holding palm (minimally from your natural hand pose)
        /// so the umbrella, gripped exactly as the game holds it, points along your controller.</summary>
        public static void AdjustPalm(VRRig rig, int handIdx, ref Pose palm)
        {
            var inv = VRGameplay.Inv;
            if (inv != null && handIdx == HeldHand && handIdx == 0 && inv.activeWeapon != null && !VRVehicles.Driving) { MirrorGunGrip(rig, inv, ref palm); return; }
            if (inv == null || handIdx != UmbrellaHand || inv.pickedMelee == null || VRVehicles.Driving) return;
            var hand = rig.Hands[handIdx]; if (!hand.PoseValid) return;
            var um = inv.pickedMelee.transform;
            CaptureUmbrella(um);
            if (!LiveShaft(out _, out var shaftW, out _)) return;
            Vector3 axisUm = Quaternion.Inverse(um.rotation) * shaftW;
            Vector3 axisPalm = _umLocalRot * axisUm;                 // shaft in the gripping palm's frame
            if (handIdx == 0) axisPalm = MirrorZ(axisPalm);
            Vector3 d = DesiredShaft(rig, hand);
            var target = Quaternion.FromToRotation(palm.rotation * axisPalm, d) * palm.rotation;
            // a little weight: the umbrella (and the hand holding it) trails your controller slightly and can't turn
            // faster than a real attack swing
            if (_inertHand != handIdx || Time.frameCount - _inertFrame > 2) _inert = target;
            else
            {
                float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                float ang = Quaternion.Angle(_inert, target);
                float step = Mathf.Min(ang * (1f - Mathf.Exp(-dt * Plugin.Cfg.MeleeInertia.Value)), Plugin.Cfg.MeleeMaxTurnRate.Value * dt);
                _inert = Quaternion.RotateTowards(_inert, target, step);
            }
            _inertHand = handIdx; _inertFrame = Time.frameCount;
            palm.rotation = _inert;
            InertShaft = _inert * axisPalm;
        }

        /// <summary>A rotation held in the right palm, as the mirror-image hold in the left palm (Carol's palms share their
        /// finger and palm-normal axes; the thumb side is local Z, flipped). <paramref name="a"/>/<paramref name="b"/> are the
        /// item's axes that define its shape (barrel and up, shaft and hook): they are mirrored, the third axis follows.</summary>
        static Quaternion MirrorInPalm(Quaternion g, Vector3 a, Vector3 b) =>
            Quaternion.LookRotation(MirrorZ(g * a), MirrorZ(g * b)) * Quaternion.Inverse(Quaternion.LookRotation(a, b));

        /// <summary>
        /// Gun in the left hand: the game only ever holds guns in the right palm. The left palm takes the mirror image of
        /// the right hand's grip around the same gun pose, so the left fist closes on the handle the same way.
        /// </summary>
        static void MirrorGunGrip(VRRig rig, Inventory inv, ref Pose palm)
        {
            var w = inv.activeWeapon.GetComponent<Weapon>(); var hand = rig.Hands[0];
            if (w == null || w.projectileExit == null || !hand.PoseValid) return;
            var wt = inv.activeWeapon.transform;
            Vector3 barrel = Quaternion.Inverse(wt.rotation) * w.projectileExit.transform.forward;
            Vector3 up = GunUpLocal(inv, w, barrel);
            var aim = rig.Origin.rotation * hand.AimRotation;
            var gunRot = aim * Quaternion.Inverse(Quaternion.LookRotation(barrel, up));
            // where this gun would sit in a right palm placed on this controller, then mirrored into the left palm
            var rightPalm = aim * VRBody.PalmFromAim(1);
            var inRight = Quaternion.Inverse(rightPalm) * gunRot;
            var inLeft = MirrorInPalm(inRight, barrel, up);
            palm.rotation = gunRot * Quaternion.Inverse(inLeft);
        }

        static Quaternion _inert = Quaternion.identity; static int _inertHand = -1, _inertFrame;
        static Vector3 InertShaft;

        static void PoseUmbrella(VRRig rig, Inventory inv, XrHandState hand, int ih)
        {
            var um = inv.pickedMelee.transform;
            CaptureUmbrella(um);
            var palm = VRBody.PalmBone(ih);
            if (palm == null) return;
            if (um.parent == palm)
            {
                // right hand (the game's socket): the game's own grip, untouched
                if (_umPosed) { um.localPosition = _umLocalPos; um.localRotation = _umLocalRot; _umPosed = false; }
                return;
            }
            // other hand: mirror the grip onto that palm, then correct the axis exactly
            _umPosed = true;
            if (!LiveShaft(out _, out var shaftW, out _)) return;
            Vector3 axisUm = Quaternion.Inverse(um.rotation) * shaftW;
            Quaternion rot = palm.rotation * MirrorInPalm(_umLocalRot, axisUm, UmbrellaHookLocal(um, axisUm));
            // the offset is in the palm bone's own (scaled) units, like the game's localPosition
            Vector3 pos = palm.TransformPoint(MirrorZ(_umLocalPos));
            // the last few degrees to your controller: turned about your fist, so the handle stays in it
            var fix = Quaternion.FromToRotation(rot * axisUm, Time.frameCount - _inertFrame <= 1 ? InertShaft : DesiredShaft(rig, hand));
            um.SetPositionAndRotation(palm.position + fix * (pos - palm.position), fix * rot);
        }

        // the handle's hook direction (umbrella space, perpendicular to the shaft): mirroring keeps the hook's plane
        static Transform _hookFor; static Vector3 _hookLocal;
        static Vector3 UmbrellaHookLocal(Transform um, Vector3 shaftLocal)
        {
            if (_hookFor == um) return _hookLocal;
            _hookFor = um;
            _hookLocal = Vector3.ProjectOnPlane(Mathf.Abs(shaftLocal.y) < 0.9f ? Vector3.up : Vector3.right, shaftLocal).normalized;
            // the handle in the fist sits off the shaft toward the hook. Baked (posed) meshes: the game's meshes aren't readable,
            // and a guessed hook direction turned the umbrella ~30 degrees about its shaft in the left hand, into the palm.
            var pts = new System.Collections.Generic.List<Vector3>();
            var baked = new Mesh();
            foreach (var r in um.GetComponentsInChildren<Renderer>(true))
            {
                Vector3[] v = null;
                try
                {
                    if (r is SkinnedMeshRenderer smr) { smr.BakeMesh(baked, true); v = baked.vertices; }
                    else if (r is MeshRenderer) { var mf = r.GetComponent<MeshFilter>(); if (mf != null && mf.sharedMesh != null && mf.sharedMesh.isReadable) v = mf.sharedMesh.vertices; }
                }
                catch { }
                if (v == null) continue;
                foreach (var p in v) pts.Add(um.InverseTransformPoint(r.transform.TransformPoint(p)));
            }
            UnityEngine.Object.Destroy(baked);
            if (pts.Count >= 16)
            {
                // the part in the fist: around the game's grip point (the umbrella root sits in the palm), off the shaft
                float r = 0.05f / Mathf.Max(um.lossyScale.x, 1e-4f);
                Vector3 sum = Vector3.zero; int n = 0;
                foreach (var q in pts) if (q.magnitude < r) { sum += Vector3.ProjectOnPlane(q, shaftLocal); n++; }
                if (n > 4 && sum.sqrMagnitude > 1e-8f) _hookLocal = sum.normalized;
                VRLog.Info($"Umbrella hook (umbrella space) {_hookLocal:F2} from {n} of {pts.Count} vertices around the grip");
            }
            else VRLog.Warn("Umbrella hook: no mesh to measure, guessing (the left-hand grip may be turned)");
            return _hookLocal;
        }

        static void RestoreUmbrellaLocal()
        {
            if (!_umPosed) return;
            _umPosed = false;
            if (_umT != null) { _umT.localPosition = _umLocalPos; _umT.localRotation = _umLocalRot; }
        }

        static readonly int[] _lastZone = new int[2];
        static readonly bool[] _lastCan = new bool[2];
        static readonly float[] _lingerAt = new float[2];

        /// <summary>Gripping in this zone would do something (draw, stow, take).</summary>
        static bool ZoneHasAction(Inventory inv, int zone, int h)
        {
            if (VRWeaponSelector.IsOpen || VRVehicles.Current != VRVehicles.Mode.None || VRClimb.Active) return false;
            switch (zone)
            {
                case ZoneBackLeft: return inv.pickedMelee != null;
                case ZonePouch: return true;
                case ZoneGadget: return VRGadgets.At(inv, VRGadgets.Selected) != null;
                default:
                {
                    int slot = ZoneSlot(zone);
                    GameObject gun = slot >= 0 && slot < inv.pickedWeapons.Count ? inv.pickedWeapons[slot] : null;
                    return gun != null || (inv.activeWeapon != null && ItemHand == h);
                }
            }
        }
        public static bool SupportHandNearGun;
        public static readonly int[] Zone = new int[2];

        // holster zones
        public const int ZoneNone = 0, ZoneLeftHip = 1, ZoneRightHip = 2, ZoneRightShoulder = 3, ZoneBackLeft = 4, ZonePouch = 5, ZoneGadget = 6;
        static readonly string[] ZoneNames = { "-", "left hip", "right hip", "right shoulder", "back left", "ammo pouch", "gadget pouch" };
        public static string ZoneName(int z) => z >= 0 && z < ZoneNames.Length ? ZoneNames[z] : "?";
        /// <summary>Gun slot (Inventory.pickedWeapons index) stored in a holster zone, -1 for the umbrella / none.</summary>
        public static int ZoneSlot(int z) => z == ZoneLeftHip ? 0 : z == ZoneRightHip ? 1 : z == ZoneRightShoulder ? 2 : -1;

        /// <summary>Ammo pouch centre in tracking space (dev aid / debugging).</summary>
        public static Vector3 PouchCenter;
        /// <summary>Last computed zone centres (tracking space), dev aid.</summary>
        public static readonly Vector3[] ZoneCenters = new Vector3[8];

        static void HolsterGrab(Inventory inv, int h, int zone)
        {
            if (zone == ZonePouch) { VRGunExtras.GrabMagazine(h); return; }
            int uh = UmbrellaHand;
            bool gunHere = inv.activeWeapon != null && ItemHand == h;
            if (zone == ZoneBackLeft)
            {
                if (uh == h) HolsterUmbrella(inv);                                   // put it back (a gun in the other hand stays)
                else if (inv.activeWeapon != null && !gunHere) ShowUmbrella(inv);    // gun in the other hand: hold both
                else { ItemHand = h; DrawUmbrella(inv); }                            // the gun in this hand goes away
                if (uh == h) VRHaptics.HolsterStow(h); else VRHaptics.HolsterDraw(h);
                return;
            }
            int slot = ZoneSlot(zone);
            GameObject gun = slot >= 0 && slot < inv.pickedWeapons.Count ? inv.pickedWeapons[slot] : null;
            if (gunHere && (gun == null || inv.activeWeapon == gun))
            {
                // put the held gun away; an umbrella in the other hand becomes the held item
                StowGun(inv);
                if (uh >= 0) { ItemHand = uh; ShowUmbrella(inv); }
                VRHaptics.HolsterStow(h);
            }
            else if (gun != null) { ItemHand = h; DrawGun(inv, slot, uh >= 0 && uh != h); VRHaptics.HolsterDraw(h); }
        }

        // ---- your real torso, estimated from the headset alone (tracking space, meters): Carol's skeleton, her yaw
        // while running/aiming and the arm IK never move the holsters. The torso yaw trails the head yaw (look around
        // freely, the belt stays put; turn your body and it follows), the neck sits behind/below the eyes, so looking
        // down at your hip doesn't push the holsters forward.
        static float _torsoYaw; static bool _torsoInit; static int _torsoFrame = -1;
        public static Vector3 TorsoNeck; public static Quaternion TorsoRot = Quaternion.identity;

        public static void UpdateTorso(VRRig rig)
        {
            if (_torsoFrame == Time.frameCount) return;
            _torsoFrame = Time.frameCount;
            var head = rig.HeadLocal;
            float headYaw = head.rotation.eulerAngles.y;
            if (!_torsoInit) { _torsoYaw = headYaw; _torsoInit = true; }
            float d = Mathf.DeltaAngle(_torsoYaw, headYaw);
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            // outside a 35 deg comfort zone the torso catches up quickly; inside it drifts slowly toward the head
            float excess = Mathf.Sign(d) * Mathf.Max(0f, Mathf.Abs(d) - 35f);
            _torsoYaw += excess + (d - excess) * (1f - Mathf.Exp(-dt * 0.6f));
            TorsoRot = Quaternion.Euler(0, _torsoYaw, 0);
            TorsoNeck = head.position + head.rotation * new Vector3(0, -0.07f, -0.09f);
        }

        /// <summary>
        /// Holster zones on your real body (tracking space) in the torso frame above: hips at ~56% of your calibrated
        /// eye height (Carol's chibi hips are far lower relative to her eyes, so her skeleton can't be used), shoulders
        /// reached over the shoulder, the gadget pouch on the left chest, the ammo pouch at the front of the belt.
        /// Zones are generous ellipsoids (wider than tall) so reaching for them doesn't need precision.
        /// </summary>
        public static int HolsterZone(VRRig rig, int hand)
        {
            var h = rig.Hands[hand];
            if (!h.PoseValid || VRGameplay.Player == null) { Zone[hand] = 0; return 0; }
            UpdateTorso(rig);
            bool holsters = Plugin.Cfg.Holsters.Value;
            float eye = VRGameplay.PlayerEyeHeight > 0 ? VRGameplay.PlayerEyeHeight : 1.6f;
            var yawRot = TorsoRot;
            Vector3 neck = TorsoNeck;
            Vector3 neckXZ = new Vector3(neck.x, 0, neck.z);
            Vector3 hip = neckXZ + Vector3.up * (eye * 0.56f) + yawRot * new Vector3(0, 0, -0.02f);
            Vector3 shoulder = new Vector3(neck.x, Mathf.Min(neck.y, eye - 0.1f), neck.z) + yawRot * new Vector3(0, -0.02f, -0.1f);
            Vector3 handPos = h.GripPosition + Vector3.up * rig.FloorOffset;
            float r = Plugin.Cfg.HipGrabRadius.Value;
            int best = 0; float bestD = float.MaxValue;
            var inv = Quaternion.Inverse(yawRot);
            void Try(int z, Vector3 c, float radius, float vertical)
            {
                ZoneCenters[z] = c;
                var o = inv * (handPos - c);
                o.y *= radius / vertical;   // ellipsoid: "vertical" is the half-height
                float dd = o.magnitude;
                if (dd < radius && dd < bestD) { best = z; bestD = dd; }
            }
            if (holsters)
            {
                Try(ZoneLeftHip, hip + yawRot * new Vector3(-0.19f, 0, 0), r * 1.1f, r * 0.75f);
                Try(ZoneRightHip, hip + yawRot * new Vector3(0.19f, 0, 0), r * 1.1f, r * 0.75f);
                Try(ZoneRightShoulder, shoulder + yawRot * new Vector3(0.15f, 0, 0), r, r * 1.2f);
                Try(ZoneBackLeft, shoulder + yawRot * new Vector3(-0.15f, 0, 0), r, r * 1.2f);
            }
            // gadget pouch: left chest (either hand, when it is free)
            bool free = !Holds(hand);
            if (free && VRGameplay.Inv != null && VRGadgets.At(VRGameplay.Inv, VRGadgets.Selected) != null)
                Try(ZoneGadget, neckXZ + Vector3.up * (neck.y - 0.2f) + yawRot * new Vector3(-0.09f, 0, 0.12f), r * 0.75f, r * 0.75f);
            // ammo pouch at the front of the belt: only for the free hand while a clip-fed gun needs hand reloading
            var held = VRGameplay.Inv != null && VRGameplay.Inv.activeWeapon != null ? VRGameplay.Inv.activeWeapon.GetComponent<Weapon>() : null;
            PouchCenter = neckXZ + Vector3.up * (eye * 0.6f) + yawRot * new Vector3(0, 0, 0.12f);
            if (!Holds(hand) && VRGunExtras.ManualReloadApplies(held)) Try(ZonePouch, PouchCenter, r * 0.8f, r * 0.8f);
            LastHipDistance = bestD;
            Zone[hand] = best;
            return best;
        }

        /// <summary>Your mouth (tracking space): a free hand gripping here drinks an elixir.</summary>
        public static bool AtMouth(VRRig rig, int hand)
        {
            var h = rig.Hands[hand];
            if (!h.PoseValid) return false;
            var mouth = rig.HeadLocal.position + rig.HeadLocal.rotation * new Vector3(0, -0.08f, 0.06f);
            return Vector3.Distance(h.GripPosition + Vector3.up * rig.FloorOffset, mouth) < 0.14f;
        }

        public static int FirstGunSlot(Inventory inv)
        {
            int sel = inv.selectedPickedWeapon;
            if (sel >= 0 && sel < inv.pickedWeapons.Count && inv.pickedWeapons[sel] != null) return sel;
            for (int i = 0; i < inv.pickedWeapons.Count; i++) if (inv.pickedWeapons[i] != null) return i;
            return -1;
        }

        /// <summary>The umbrella as the held item: a gun in the same hand is put away.</summary>
        public static void DrawUmbrella(Inventory inv)
        {
            StowGun(inv);
            if (inv.pickedMelee == null || inv.pickedMeleeWeapon == null) return;
            inv.pickedMelee.SetActive(true);
            inv.pickedMeleeWeapon.ToggleVisible(true, true);
            inv.pickedMeleeWeapon.lastTriggered = Time.time;
        }

        /// <summary>The umbrella out without touching the gun (it goes in the other hand), no draw animation.</summary>
        public static void ShowUmbrella(Inventory inv)
        {
            if (inv.pickedMelee == null || inv.pickedMeleeWeapon == null) return;
            inv.pickedMelee.SetActive(true);
            if (!inv.pickedMeleeWeapon.visible) inv.pickedMeleeWeapon.ToggleVisible(true, false);
            inv.pickedMeleeWeapon.lastTriggered = Time.time;
            _keepOut = inv.activeWeapon != null;
        }

        public static void HolsterUmbrella(Inventory inv, bool anim = true)
        {
            _keepOut = false;
            if (inv.pickedMeleeWeapon != null && inv.pickedMeleeWeapon.visible) inv.pickedMeleeWeapon.ToggleVisible(false, anim);
        }

        // The game puts the umbrella away every frame a gun is drawn (Inventory.LateUpdate's aiming code). While you hold
        // both that is skipped; everything else (cutscenes, vehicles, menus) still puts it away and ends the double hold.
        static bool _keepOut;

        public static void Apply(Harmony h)
        {
            try
            {
                h.Patch(AccessTools.Method(typeof(MeleeWeapon), "ToggleVisible"), prefix: new HarmonyMethod(typeof(VRWeapons), nameof(ToggleVisible_Pre)));
                h.Patch(AccessTools.Method(typeof(MeleeWeapon), "Holster"), prefix: new HarmonyMethod(typeof(VRWeapons), nameof(MeleeHolster_Pre)));
            }
            catch (Exception e) { VRLog.Warn("umbrella + gun patches: " + e.Message + " (drawing the umbrella will put the gun away)"); }
        }

        static bool KeepingOut(MeleeWeapon m)
        {
            if (!_keepOut) return false;
            var inv = VRGameplay.Inv;
            if (!Patches.VRActive || inv == null || m != inv.pickedMeleeWeapon) return false;
            if (inv.activeWeapon == null || !VRGameplay.PlayerMode || VRVehicles.Current != VRVehicles.Mode.None || VRVehicles.Driving
                || (GameManager.manager != null && GameManager.manager.isInCutscene)) { _keepOut = false; return false; }
            return true;
        }

        static bool ToggleVisible_Pre(MeleeWeapon __instance, bool toggle) => toggle || !KeepingOut(__instance);
        static bool MeleeHolster_Pre(MeleeWeapon __instance) => !KeepingOut(__instance);

        /// <summary>Started firing the gun with the umbrella in the other hand: the umbrella goes, that hand is free.</summary>
        public static void DropOffhandUmbrella(Inventory inv)
        {
            int uh = UmbrellaHand;
            if (!Dual) return;
            HolsterUmbrella(inv, false);
            VRHaptics.HolsterStow(uh);
        }

        /// <summary>
        /// Puts the drawn gun away at once. The game's own holster (DrawWeapon(null)) keeps it in Carol's lowered hand
        /// until a timer runs out, still visible but no longer usable; in VR it has to leave the hand.
        /// </summary>
        public static void StowGun(Inventory inv)
        {
            var g = inv.activeWeapon;
            if (g == null) return;
            inv.DrawWeapon(null);
            if (inv.activeWeapon != null) return;   // the game refused (scooter, forced transformation...)
            HideGun(g);
        }

        static void HideGun(GameObject g)
        {
            var w = g.GetComponent<Weapon>();
            g.SetActive(false);
            if (w != null && w.secondary != null) w.secondary.gameObject.SetActive(false);
        }

        /// <summary>Draws a gun into ItemHand. <paramref name="keepUmbrella"/>: the umbrella stays out in the other hand.</summary>
        public static void DrawGun(Inventory inv, int slot, bool keepUmbrella = false)
        {
            if (slot < 0 || slot >= inv.pickedWeapons.Count || inv.pickedWeapons[slot] == null) return;
            keepUmbrella &= VRGameplay.MeleeVisible;
            if (!keepUmbrella) HolsterUmbrella(inv, false);
            if (inv.activeWeapon != null && inv.activeWeapon != inv.pickedWeapons[slot]) HideGun(inv.activeWeapon);
            inv.selectedPickedWeapon = slot;
            inv.rangedWeaponHoldCountDown = float.PositiveInfinity;
            inv.DrawWeapon(inv.pickedWeapons[slot]);
            inv.weaponSwitchDelayCountdown = inv.weaponSwitchDelay;
            if (keepUmbrella) ShowUmbrella(inv);   // drawing a gun puts the umbrella away in the game
            try { inv.PopulateGunIcons(); } catch { }
        }

        static void RestoreWeaponLocal()
        {
            if (_lastActiveWeapon == null) return;
            var t = _lastActiveWeapon.transform;
            t.localPosition = Vector3.zero; t.localRotation = Quaternion.identity;
            _lastActiveWeapon = null;   // once: Release() runs every frame in menus and cutscenes
        }

        // ---------------------------------------------------------------- melee

        static void UpdateMelee(VRRig rig, XrRuntime xr, Inventory inv, XrHandState hand, int wh)
        {
            var mw = inv.pickedMeleeWeapon;
            // The game also uses lastTriggered to time the charged attack on release.
            // Keep the umbrella visible while guarding without resetting a live charge.
            if (mw != null && VRGameplay.MeleeVisible && !mw.charging && !VRInputBridge.Held[(int)InputManager.InputType.Melee])
                mw.lastTriggered = Time.time;
            if (!VRGameplay.MeleeVisible || mw == null || !hand.PoseValid || VRInputBridge.GuardHeld || VRGameplay.Player.blocking || VRVehicles.Current != VRVehicles.Mode.None) { if (_hitbox) _hitbox.SetActive(false); _haveTip = false; _havePrevShaft = false; _stroke = Stroke.Idle; return; }
            if (_hitboxOwner != mw) BuildHitbox(mw, inv);
            if (_hitbox == null) return;

            // Tip speed from frame-to-frame motion (includes locomotion; subtract Carol's own velocity).
            LiveShaft(out var shaftBase, out var shaftDir, out var shaftLen);
            Vector3 tip = shaftBase + shaftDir * shaftLen;
            // keep the hitbox along the live shaft (world space; collider sizes undo the parent scale)
            var ht = _hitbox.transform;
            ht.SetPositionAndRotation(shaftBase + shaftDir * (shaftLen * 0.55f), Quaternion.FromToRotation(Vector3.up, shaftDir));
            var hcol = _hitbox.GetComponent<CapsuleCollider>();
            float ls = Mathf.Max(ht.lossyScale.y, 1e-4f);
            if (hcol != null) { hcol.height = shaftLen * 0.95f / ls; hcol.radius = Mathf.Max(0.04f, shaftLen * 0.14f) / ls; }
            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-3f);
            Vector3 vel = _haveTip ? (tip - _lastTip) / dt : Vector3.zero;
            var rb = VRGameplay.Carol != null ? VRGameplay.Carol.rigidbody : null;
            if (rb != null) vel -= rb.linearVelocity;
            _lastTip = tip; _haveTip = true;
            float speed = vel.magnitude / Mathf.Max(rig.Scale, 0.01f);   // in real-world m/s
            CurrentSwingSpeed = speed;
            if (speed > LastSwingSpeed || Time.frameCount % 30 == 0) LastSwingSpeed = speed;

            // ---- swing strokes: a hit only counts once the tip has travelled a real swing (distance at speed), and
            // strokes are paced by the umbrella's own attack timing (its combo hit duration), like the attack animation.
            var p = VRGameplay.Player;
            float now = Time.time;
            float start = Plugin.Cfg.MeleeSwingSpeed.Value;
            bool canAttack = p.CanAttack() && p.CanAttackMelee();
            switch (_stroke)
            {
                case Stroke.Idle:
                    if (speed > start)
                    {
                        if (now < _nextSwing || !canAttack)
                        {
                            if (now - _lastDenied > 0.25f) { _lastDenied = now; VRHaptics.SwingDenied(wh); }
                            if (Plugin.Cfg.DevCommands.Value) VRLog.Info($"Swing gated: speed={speed:F1} cooldown={_nextSwing - now:F2}s canAttack={canAttack}");
                        }
                        else { _stroke = Stroke.Building; _strokeStart = now; _strokePath = 0f; VRHaptics.Tick(wh, 0.08f); }
                    }
                    break;
                case Stroke.Building:
                    _strokePath += speed * dt;
                    if (speed < start * 0.5f || now - _strokeStart > 0.6f) { _stroke = Stroke.Idle; break; }   // a flick, not a swing
                    if (_strokePath >= Plugin.Cfg.MeleeSwingDistance.Value)
                    {
                        _stroke = Stroke.Active;
                        _hitboxDamage.amount = _hitboxDamage.amountOriginal;   // Init re-applies co-op scaling every enable
                        _sweptThisSwing.Clear();
                        _hitbox.SetActive(true);          // OnEnable -> Damage.Init(): fresh hit list = new swing
                        mw.SetDamageOrigin(_hitbox.transform, p);
                        VRHaptics.SwingStart(wh, speed);
                        if (Plugin.Cfg.DevCommands.Value) VRLog.Info($"Swing active: {speed:F1} m/s after {_strokePath:F2} m");
                    }
                    break;
                case Stroke.Active:
                    if (speed < start * 0.5f || now - _strokeStart > 0.6f)
                    {
                        _stroke = Stroke.Idle;
                        _hitbox.SetActive(false);
                        _nextSwing = _strokeStart + _swingCooldown;   // the next stroke may begin one attack-length later
                        _readyBuzzPending = true;
                    }
                    break;
            }
            if (_hitbox.activeSelf) SweepSwing(shaftBase, shaftDir, shaftLen);
            _prevShaftBase = shaftBase; _prevShaftTip = shaftBase + shaftDir * shaftLen; _havePrevShaft = true;
            if (_readyBuzzPending && now >= _nextSwing) { _readyBuzzPending = false; VRHaptics.MeleeReady(wh); }
        }

        enum Stroke { Idle, Building, Active }
        static Stroke _stroke;
        static float _strokeStart, _strokePath, _lastDenied, _swingCooldown = 0.45f;
        static bool _readyBuzzPending;
        public static float SwingCooldown => _swingCooldown;
        public static string StrokeState => $"{_stroke} path={_strokePath:F2} cooldownLeft={Mathf.Max(0, _nextSwing - Time.time):F2}/{_swingCooldown:F2}";

        /// <summary>Time one regular attack of this weapon takes (its standing combo hits), used to pace VR swings.</summary>
        static float AttackCooldown(MeleeWeapon mw)
        {
            float sum = 0; int n = 0;
            try
            {
                var atk = mw.StandingAttack;
                if (atk != null && atk.hits != null)
                    foreach (var h in atk.hits)
                    {
                        if (h == null) continue;
                        float d = h.useCustomTimeUntilNextAttackAvailable ? h.timeUntilNextAttackAvailable : h.attackDuration;
                        if (d > 0.05f) { sum += d; n++; }
                    }
            }
            catch { }
            // a single combo hit is very short; one full swing of the regular attack is ~1.5 of them
            float c = n > 0 ? Mathf.Max(0.32f, sum / n * 1.6f) : 0.45f;
            return Mathf.Clamp(c * Plugin.Cfg.MeleeCooldownScale.Value, 0.15f, 1.5f);
        }

        static void BuildHitbox(MeleeWeapon mw, Inventory inv)
        {
            DestroyHitbox();
            _hitboxOwner = mw;
            Damage template = FindTemplate(mw);
            if (template == null) { VRLog.Warn("No melee Damage template found; physical melee disabled for this weapon."); return; }

            var root = inv.pickedMelee.transform;
            FindShaft(root);

            // Built active so Damage.Awake runs now (OnEnable skips Init on the Awake frame); its own kinematic body
            // must exist first so Awake's GetComponentInParent<Rigidbody>() doesn't pick up Carol's.
            _hitbox = new GameObject("OnirismVR_MeleeHitbox");
            _hitbox.transform.SetParent(root, false);
            _hitbox.transform.localPosition = _shaftAxisLocal * (_shaftLength * 0.55f);
            _hitbox.transform.localRotation = Quaternion.FromToRotation(Vector3.up, _shaftAxisLocal);
            var rb = _hitbox.AddComponent<Rigidbody>();
            rb.isKinematic = true; rb.useGravity = false; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            _hitboxDamage = _hitbox.AddComponent<Damage>();
            CopyDamage(template, _hitboxDamage);
            _hitboxDamage.hitOnce = true;
            _hitboxDamage.amountOriginal = _hitboxDamage.amount;   // Awake cached the pre-copy value
            _hitboxDamage.damageSpeedScaling = 0f;                 // VR swing speed gates damage instead
            _hitboxDamage.minimumSpeedForDamage = 0f;
            _hitboxDamage.noRigidBody = true;
            _hitbox.SetActive(false);
            var col = _hitbox.AddComponent<CapsuleCollider>();
            col.isTrigger = true; col.direction = 1; col.height = _shaftLength * 0.95f; col.radius = 0.09f;
            _swingCooldown = AttackCooldown(mw);
            VRLog.Info($"Melee hitbox built from '{template.name}': amount={_hitboxDamage.amount} shaft={_shaftLength:F2}m axis={_shaftAxisLocal} swing pace={_swingCooldown:F2}s");
        }

        static readonly AccessTools.FieldRef<Meleetrail, Transform> _trailBase = Patches.TryFieldRef<Meleetrail, Transform>("_base");
        static readonly AccessTools.FieldRef<Meleetrail, Transform> _trailTip = Patches.TryFieldRef<Meleetrail, Transform>("_tip");

        /// <summary>Shaft direction/length in the melee weapon's local space: the game's swing-trail base->tip if
        /// present (exact), else a child named *tip*, else bounds of non-skinned meshes.</summary>
        static void FindShaft(Transform root)
        {
            _shaftRoot = root; _shaftTipT = null;
            string how = "default";
            Vector3 baseL = Vector3.zero, tipL = Vector3.zero; bool ok = false;
            if (_trailBase != null && _trailTip != null) foreach (var t in root.GetComponentsInChildren<Meleetrail>(true))
            {
                var tb = _trailBase(t); var tt = _trailTip(t);
                if (tb == null || tt == null) continue;
                baseL = root.InverseTransformPoint(tb.position); tipL = root.InverseTransformPoint(tt.position);
                if ((tipL - baseL).sqrMagnitude > 1e-6f) { ok = true; how = $"trail {tb.name}->{tt.name}"; _shaftTipT = tt; break; }
            }
            if (!ok)
            {
                // Skinned weapon (the umbrella is a CAT bone chain along the shaft): the bone farthest from the root is the tip.
                Transform tipBone = null; float best = 0f;
                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (smr.bones != null)
                        foreach (var bone in smr.bones)
                        {
                            if (bone == null) continue;
                            float d = root.InverseTransformPoint(bone.position).magnitude;
                            if (d > best) { best = d; tipBone = bone; }
                        }
                if (tipBone != null && best > 0.05f)
                {
                    tipL = root.InverseTransformPoint(tipBone.position); baseL = Vector3.zero; ok = true; how = "skinned bone " + tipBone.name;
                    _shaftTipT = tipBone;
                }
            }
            if (!ok)
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t != root && t.name.ToLowerInvariant().Contains("tip"))
                    { tipL = root.InverseTransformPoint(t.position); baseL = Vector3.zero; ok = tipL.sqrMagnitude > 1e-6f; how = "child " + t.name; if (ok) { _shaftTipT = t; break; } }
            if (ok)
            {
                _shaftAxisLocal = (tipL - baseL).normalized;
                _shaftLength = Mathf.Max(0.2f, Vector3.Dot(tipL, _shaftAxisLocal));
            }
            else
            {
                var b = new Bounds(Vector3.zero, Vector3.zero); bool any = false;
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    var mb = mf.sharedMesh.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        var lp = root.InverseTransformPoint(mf.transform.TransformPoint(c));
                        if (!any) { b = new Bounds(lp, Vector3.zero); any = true; } else b.Encapsulate(lp);
                    }
                }
                if (any)
                {
                    Vector3 far = b.max.sqrMagnitude > b.min.sqrMagnitude ? b.max : b.min;
                    var e = b.size; int axis = e.x > e.y ? (e.x > e.z ? 0 : 2) : (e.y > e.z ? 1 : 2);
                    _shaftAxisLocal = Vector3.zero; _shaftAxisLocal[axis] = Mathf.Sign(far[axis]);
                    _shaftLength = Mathf.Max(0.3f, Mathf.Abs(far[axis]));
                    how = "mesh bounds";
                }
            }
            var names = new System.Collections.Generic.List<string>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (names.Count < 25) names.Add(t.name);
            VRLog.Info($"Melee shaft via {how}: axis={_shaftAxisLocal} length={_shaftLength:F2}; hierarchy: {string.Join(",", names)}");
        }

        /// <summary>Dev aid: umbrella bones relative to the hand + live shaft vs controller forward.</summary>
        public static string Describe(VRRig rig)
        {
            var inv = VRGameplay.Inv; if (inv == null || inv.pickedMelee == null) return "no melee";
            var palm = VRBody.PalmBone(HeldHand);
            var sb = new System.Text.StringBuilder();
            LiveShaft(out var b, out var d, out var l);
            var h = rig.Hands[HeldHand];
            sb.Append($"hand={HeldHand} gunUpMeasured={_upMeasured} ");
            var grip = rig.ToWorld(new Pose(h.GripPosition + Vector3.up * rig.FloorOffset, h.GripRotation));
            sb.Append($"shaftDir={d} len={l:F2} tip={(_shaftTipT ? _shaftTipT.name : "-")} gripFwd={grip.rotation * Vector3.forward} dot={Vector3.Dot(d, grip.rotation * Vector3.forward):F2} " +
                      $"hitbox={(_hitbox ? _hitbox.transform.position.ToString() : "-")} palm={(palm ? palm.position.ToString() : "-")}");
            foreach (var smr in inv.pickedMelee.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var bone in smr.bones)
                    if (bone && palm) sb.Append($"\n  {bone.name}: {palm.InverseTransformPoint(bone.position)}");
            return sb.ToString();
        }

        // ---- swept hit detection (frame-rate independent; feeds the game's own trigger handler)
        static Vector3 _prevShaftBase, _prevShaftTip; static bool _havePrevShaft;
        static readonly Collider[] _overlap = new Collider[32];
        static readonly System.Collections.Generic.HashSet<Collider> _sweptThisSwing = new System.Collections.Generic.HashSet<Collider>();
        // a typed delegate (no argument array, no reflection per swept collider); null if a game update renamed it
        static readonly Action<Damage, Collider> _onTriggerEnter = MakeTrigger();
        static Action<Damage, Collider> MakeTrigger()
        {
            try { var m = AccessTools.Method(typeof(Damage), "OnTriggerEnter", new[] { typeof(Collider) }); return m != null ? AccessTools.MethodDelegate<Action<Damage, Collider>>(m) : null; }
            catch (Exception e) { VRLog.Warn("Damage.OnTriggerEnter: " + e.Message); return null; }
        }

        static void SweepSwing(Vector3 baseNow, Vector3 dir, float len)
        {
            if (!_havePrevShaft || _hitboxDamage == null || _onTriggerEnter == null) return;
            var carolRoot = VRGameplay.Player.transform.root;
            Vector3 tipNow = baseNow + dir * len;
            float radius = Mathf.Max(0.04f, len * 0.14f);
            const int Steps = 5;
            for (int i = 1; i <= Steps; i++)
            {
                float t = i / (float)Steps;
                Vector3 b = Vector3.Lerp(_prevShaftBase, baseNow, t), tip = Vector3.Lerp(_prevShaftTip, tipNow, t);
                // skip the part of the shaft inside the hand
                Vector3 b2 = Vector3.Lerp(b, tip, 0.25f);
                int n = Physics.OverlapCapsuleNonAlloc(b2, tip, radius, _overlap, ~0, QueryTriggerInteraction.Collide);
                for (int k = 0; k < n; k++)
                {
                    var c = _overlap[k];
                    if (c == null || c.transform.root == carolRoot || c.gameObject == _hitbox || !_sweptThisSwing.Add(c)) continue;
                    if (c.GetComponentInParent<Entity>() == null && c.GetComponentInParent<Crate>() == null) continue;
                    try { _onTriggerEnter(_hitboxDamage, c); } catch (Exception e) { VRLog.Warn("sweep: " + e.Message); }
                }
            }
        }

        static Damage FindTemplate(MeleeWeapon mw)
        {
            try
            {
                var atk = mw.StandingAttack;
                if (atk != null && atk.hits != null)
                    foreach (var h in atk.hits)
                        if (h?.instantiatedObject != null) { var d = h.instantiatedObject.GetComponentInChildren<Damage>(true); if (d) return d; }
                if (mw.attacks != null)
                    foreach (var o in mw.attacks)
                        if (o?.hitEffect != null) { var d = o.hitEffect.GetComponentInChildren<Damage>(true); if (d) return d; }
            }
            catch (Exception e) { VRLog.Warn("FindTemplate: " + e.Message); }
            return mw.GetComponentInChildren<Damage>(true);
        }

        static void CopyDamage(Damage src, Damage dst)
        {
            foreach (var f in typeof(Damage).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (f.IsLiteral || f.IsInitOnly) continue;
                try
                {
                    var v = f.GetValue(src);
                    if (v is IList list) { f.SetValue(dst, Activator.CreateInstance(f.FieldType)); foreach (var x in list) ((IList)f.GetValue(dst)).Add(x); }
                    else if (v is Component || v is GameObject) { if (f.Name == "effect" || f.Name.Contains("Effect") || f.Name.Contains("effect")) f.SetValue(dst, v); }
                    else f.SetValue(dst, v);
                }
                catch { }
            }
        }

        static void DestroyHitbox()
        {
            if (_hitbox != null) UnityEngine.Object.Destroy(_hitbox);
            _hitbox = null; _hitboxDamage = null; _hitboxOwner = null;
        }
    }
}
