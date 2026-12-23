using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using IT = InputManager.InputType;

namespace OnirismVR.Game
{
    /// <summary>
    /// All Harmony patches. Each is applied individually so a game update that renames one method only
    /// disables that feature instead of the whole mod.
    /// </summary>
    public static class Patches
    {
        /// <summary>VR running: a plain static (set by VRManager) for patches that run on every call of hot game methods.</summary>
        public static bool VRActive;

        static bool LuxReflection_Pre(Camera currentCam) => !VRActive || currentCam == null || currentCam != VRGunExtras.ScopeCamera;
        static bool Reflection_Pre() { if (!VRActive) return true; var c = Camera.current; return c == null || c != VRGunExtras.ScopeCamera; }

        static void Guard(string feature, Action apply)
        {
            try { apply(); }
            catch (Exception e) { Plugin.Log.LogWarning($"{feature}: not patched ({e.GetType().Name}: {e.Message}); the rest of the mod still runs"); }
        }

        /// <summary>A private field accessor, or null (feature off) when a game update renamed the field.</summary>
        internal static AccessTools.FieldRef<T, F> TryFieldRef<T, F>(string field)
        {
            try { return AccessTools.FieldRefAccess<T, F>(field); }
            catch (Exception e) { Plugin.Log.LogWarning($"{typeof(T).Name}.{field} not found ({e.Message})"); return null; }
        }

        public static void ApplyAll(Harmony h)
        {
            var self = typeof(Patches);
            // each feature's patches on their own: a game update that renames one member only disables that feature
            Guard("dev Steam fallback", () => DevSteamFallback.Apply(h));
            Guard("menu input (Rewired)", () => RewiredMenuInput.Apply(h));
            Guard("menu pointer (Lugh)", () => LughMouseInput.Apply(h));
            Guard("tutorial texts", () => VRTutorials.Apply(h));
            Guard("intro skip", () => VRIntroSkip.Apply(h));
            Guard("VR Beautify", () => VR.VRBeautify.Apply(h));
            Guard("gadgets", () => VRGadgets.Apply(h));
            Guard("weapons", () => VRWeapons.Apply(h));
            // planar reflections (Lux water, mirrors) re-render the scene for every camera that sees them:
            // not for the scope's lens picture (a few centimetres of glass; a whole reflection render each time)
            Guard("scope reflections", () =>
            {
                h.Patch(AccessTools.Method(typeof(LuxWater.LuxWater_PlanarReflection), "RenderHelpCameras"), prefix: new HarmonyMethod(typeof(Patches), nameof(LuxReflection_Pre)));
                h.Patch(AccessTools.Method(typeof(MirrorReflection), "OnWillRenderObject"), prefix: new HarmonyMethod(typeof(Patches), nameof(Reflection_Pre)));
            });
            Guard("canvas capture", () => h.Patch(AccessTools.Method(typeof(UnityEngine.UI.CanvasScaler), "OnEnable"), postfix: new HarmonyMethod(typeof(VR.VRUI), nameof(VR.VRUI.CanvasScalerEnabled_Post))));
            try { h.Patch(AccessTools.Method(typeof(Weapon), "EndInitProjectile"), postfix: new HarmonyMethod(typeof(Patches), nameof(EndInitProjectile_Post))); }
            catch (Exception e) { Plugin.Log.LogWarning("shot path learning: " + e.Message); }
            // hand-over-hand climbing
            try { h.Patch(AccessTools.Method(typeof(CarolController), "FixedUpdate"), postfix: new HarmonyMethod(typeof(VRClimb), nameof(VRClimb.FixedUpdate_Post))); }
            catch (Exception e) { Plugin.Log.LogWarning("hand climbing: " + e.Message); }
            try { h.Patch(AccessTools.Method(typeof(CarolController), "CanClimb"), postfix: new HarmonyMethod(typeof(VRClimb), nameof(VRClimb.CanClimb_Post))); }
            catch (Exception e) { Plugin.Log.LogWarning("grab to climb: " + e.Message); }
            try { h.Patch(AccessTools.Method(typeof(CarolController), "CheckMonkeyBar"), prefix: new HarmonyMethod(typeof(VRClimb), nameof(VRClimb.CheckMonkeyBar_Pre))); }
            catch (Exception e) { Plugin.Log.LogWarning("grab bars: " + e.Message); }
            // manual reload: the game's automatic refills are skipped for clip-fed guns (VRGunExtras reloads by hand)
            Patch(h, typeof(Weapon), "SpawnClipFunction", prefixType: typeof(VRGunExtras), prefix: nameof(VRGunExtras.AutoReload_Pre));
            Patch(h, typeof(Inventory), "Reload", prefixType: typeof(VRGunExtras), prefix: nameof(VRGunExtras.InventoryReload_Pre));
            try
            {
                h.Patch(AccessTools.Method(typeof(CarolController), "ToggleSneaking"), prefix: new HarmonyMethod(typeof(VRPosture), nameof(VRPosture.ToggleSneaking_Pre)));
                h.Patch(AccessTools.Method(typeof(CarolController), "Update"), prefix: new HarmonyMethod(typeof(VRPosture), nameof(VRPosture.CarolUpdate_Pre)), postfix: new HarmonyMethod(typeof(VRPosture), nameof(VRPosture.CarolUpdate_Post)));
            }
            catch (Exception e) { Plugin.Log.LogWarning("armed sneak: " + e.Message); }
            // --- input ---
            Patch(h, typeof(InputManager), "GetAxis", postfix: nameof(GetAxis_Post));
            Patch(h, typeof(InputManager), "GetInput", postfix: nameof(GetInput_Post));
            Patch(h, typeof(InputManager), "GetInputDown", postfix: nameof(GetInputDown_Post));
            Patch(h, typeof(InputManager), "GetInputUp", postfix: nameof(GetInputUp_Post));
            Patch(h, typeof(InputManager), "WeaponNumberPressed", prefix: nameof(WeaponNumberPressed_Pre));
            // --- camera ---
            Patch(h, typeof(CameraController), "ProcessFov", prefix: nameof(SkipIfLocalVR));
            Patch(h, typeof(CameraController), "ShakeCamera", prefix: nameof(SkipIfLocalVR));
            Patch(h, typeof(CameraController), "ShakeCam", prefix: nameof(SkipIfLocalVR));
            Patch(h, typeof(CameraController), "DetectCameraPlayerClipping", prefix: nameof(DetectClipping_Pre));
            // one per camera state (follow, locked, side-scroller)
            foreach (var move in new[] { "Normal_MoveCamera", "LockedCamera_MoveCamera", "LazyBox_MoveCamera" })
                Patch(h, typeof(CameraController), move, prefix: nameof(MoveCamera_Pre), postfix: nameof(MoveCamera_Post));
            // --- movement direction (controller-relative locomotion) ---
            Patch(h, typeof(CarolController), "Update", prefix: nameof(CarolMove_Pre), postfix: nameof(CarolUpdate_Post));
            Patch(h, typeof(CarolController), "FixedUpdate", prefix: nameof(CarolMove_Pre), postfix: nameof(CarolMove_Post));
            Patch(h, typeof(CarolController), "UpdateInventory", prefix: nameof(UpdateInventory_Pre), postfix: nameof(UpdateInventory_Post));
            // --- weapons ---
            try
            {
                var moveNext = AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(Weapon), "Fire"));
                h.Patch(moveNext, prefix: new HarmonyMethod(self, nameof(Fire_Pre)), postfix: new HarmonyMethod(self, nameof(Fire_Post)),
                    finalizer: new HarmonyMethod(self, nameof(Fire_Finalizer)));
                Plugin.Log.LogInfo("Patched Weapon.Fire (muzzle aiming)");
            }
            catch (Exception e) { Plugin.Log.LogError("Patch Weapon.Fire failed (guns will aim with the head): " + e.Message); }
            Patch(h, typeof(Hud), "GetAssistAngle", postfix: nameof(GetAssistAngle_Post));
            Patch(h, typeof(Weapon), "Update", prefix: nameof(WeaponUpdate_Pre));
            // --- vehicles ---
            Patch(h, typeof(UnityStandardAssets.Vehicles.Car.CarController), "Move", prefix: nameof(CarMove_Pre));
            Patch(h, typeof(VehiclePlaneContainer), "FixedUpdate", prefix: nameof(PlaneFixed_Pre), postfix: nameof(CarolMove_Post));
            // vehicle weapons / turrets aim with the right controller; mechs walk relative to the locomotion basis
            foreach (var vt in new[] { typeof(VehicleContainer), typeof(VehiclePlaneContainer) })
            {
                Patch(h, vt, "Update", prefix: nameof(VehicleAim_Pre), postfix: nameof(CarolMove_Post));
                Patch(h, vt, "LateUpdate", prefix: nameof(VehicleAim_Pre), postfix: nameof(CarolMove_Post));
                Patch(h, vt, "AimProjectile", prefix: nameof(VehicleAim_Pre), postfix: nameof(CarolMove_Post));
            }
            Patch(h, typeof(VehicleContainer), "FixedUpdate", prefix: nameof(VehicleMove_Pre), postfix: nameof(CarolMove_Post));
            Patch(h, typeof(VehicleContainer), "AimProjectile", postfix: nameof(VehicleShot_Post));
            Patch(h, typeof(VehiclePlaneContainer), "AimProjectile", postfix: nameof(VehicleShot_Post));
            // --- prompts: the game shows controller prompts; gadget labels name the actual VR buttons ---
            Patch(h, typeof(InputManager), "Update", postfix: nameof(InputManagerUpdate_Post));
            Patch(h, typeof(Hud), "UpdateGadgetKeys", postfix: nameof(UpdateGadgetKeys_Post));
            // --- feedback ---
            Patch(h, typeof(Weapon), "Fire", postfix: nameof(FireFunction_Post));   // per-shot coroutine (FireFunction and FireRoutine both start it)
            Patch(h, typeof(Damage), "OnTriggerEnter", prefix: nameof(DamageTrigger_Pre));
            foreach (var m in AccessTools.GetDeclaredMethods(typeof(Entity)))
                // only the two overloads taking the Damage (the others forward to them): every hit is seen once, and the
                // Damage is injected by name instead of Harmony boxing every argument of every hit in the game
                if (m.Name == "DamageStart" && Array.Exists(m.GetParameters(), p => p.Name == "sourceDamage" && p.ParameterType == typeof(Damage)))
                    try { h.Patch(m, prefix: new HarmonyMethod(self, nameof(DamageStart_Pre))); } catch (Exception e) { Plugin.Log.LogError("Patch DamageStart: " + e.Message); }
        }

        static void Patch(Harmony h, Type t, string method, string prefix = null, string postfix = null, Type prefixType = null)
        {
            try
            {
                var m = AccessTools.Method(t, method);
                if (m == null) { Plugin.Log.LogError($"Patch target missing: {t.Name}.{method}"); return; }
                h.Patch(m,
                    prefix: prefix != null ? new HarmonyMethod(prefixType ?? typeof(Patches), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(Patches), postfix) : null);
            }
            catch (Exception e) { Plugin.Log.LogError($"Patch {t.Name}.{method} failed: {e.Message}"); }
        }

        internal static bool IsLocal(Entity e) => e != null && Entity.players != null && Entity.players.Count > 0 && Entity.players[0] == e && !e.virtualPlayer && !e.networkCarol;
        static bool IsLocal(CameraController c) => c != null && IsLocal(c.player);

        // ================================================================ input

        static bool IsLookAxis(IT t) => t == IT.CameraAxisX || t == IT.CameraAxisY || t == IT.CameraAxisXMouse || t == IT.CameraAxisYMouse
                                        || t == IT.CameraAxisXAim || t == IT.CameraAxisYAim || t == IT.CameraAxisXMouseAim || t == IT.CameraAxisYMouseAim
                                        || t == IT.CameraZoom || t == IT.CameraZoomKeyboard;

        static bool Blocked(IT t) => VRInputBridge.SuppressGameplay && (t == IT.Fire || t == IT.Jump || t == IT.Melee || t == IT.WeaponToggle || t == IT.Roll);

        static void GetAxis_Post(int playerNumber, IT type, ref float __result)
        {
            if (!VRActive || playerNumber != VRInputBridge.LocalPlayerNumber) return;
            if (type == IT.CycleWeaponAxis)
            {
                __result = VRInputBridge.Active ? VRInputBridge.Axis[(int)type] : 0f;
                return;
            }
            if (IsLookAxis(type)) { __result = 0f; return; }
            if (!VRInputBridge.Active) return;
            if (VRVehicles.OverrideAxes && (type == IT.AxisX || type == IT.AxisY)) { __result = VRInputBridge.Axis[(int)type]; return; }
            float v = VRInputBridge.Axis[(int)type];
            if (Mathf.Abs(v) > Mathf.Abs(__result)) __result = v;
        }

        static void GetInput_Post(int playerNumber, IT type, ref bool __result)
        {
            if (!VRInputBridge.Applies(playerNumber)) return;
            if (Blocked(type)) { __result = false; return; }
            // A stationary guard is a held Dodge query only. A Down edge triggers a dodge.
            __result |= VRInputBridge.Held[(int)type] || (type == IT.Dodge && VRInputBridge.GuardHeld);
        }

        static void GetInputDown_Post(int playerNumber, IT type, ref bool __result)
        {
            if (!VRInputBridge.Applies(playerNumber)) return;
            if (Blocked(type)) { __result = false; return; }
            __result |= Time.inFixedTimeStep ? VRInputBridge.DownForStep((int)type) : VRInputBridge.Down[(int)type];
        }

        static void GetInputUp_Post(int playerNumber, IT type, ref bool __result)
        {
            if (!VRInputBridge.Applies(playerNumber)) return;
            __result |= VRInputBridge.Up[(int)type];
        }

        static bool WeaponNumberPressed_Pre(int playerNumber, ref int __result)
        {
            if (!VRActive || playerNumber != VRInputBridge.LocalPlayerNumber || VRGameplay.PendingWeaponSlot < 0) return true;
            __result = VRGameplay.PendingWeaponSlot;
            VRGameplay.PendingWeaponSlot = -1;
            return false;
        }

        // ================================================================ camera

        static bool SkipIfLocalVR(CameraController __instance) => !(VRActive && IsLocal(__instance));

        static readonly AccessTools.FieldRef<CameraController, Renderer[]> _hideList =
            TryFieldRef<CameraController, Renderer[]>("playerCameraCollisionRenderItemsToHide");

        static bool DetectClipping_Pre(CameraController __instance)
        {
            if (!(VRActive && IsLocal(__instance))) return true;
            if (_hideList != null) _hideList(__instance) = null;   // never hide the whole body in VR; VRBody hides just the head
            return false;
        }

        struct SpineState { public Transform a, b, c; public Quaternion ra, rb, rc; public Quaternion playerRot; public Transform player; }

        static void MoveCamera_Pre(CameraController __instance, out SpineState __state)
        {
            __state = default;
            if (!(VRActive && IsLocal(__instance))) return;
            var spine = __instance.player.inventory.Spine();
            if (spine == null) return;
            var bb = spine.transform;
            __state.a = bb; __state.ra = bb.localRotation;
            if (bb.childCount > 0) { __state.b = bb.GetChild(0); __state.rb = __state.b.localRotation; }
            if (bb.parent != null) { __state.c = bb.parent; __state.rc = __state.c.localRotation; }
            __state.player = __instance.player.transform; __state.playerRot = __state.player.rotation;
        }

        static void MoveCamera_Post(CameraController __instance, SpineState __state)
        {
            if (__state.a == null) return;
            // Undo the camera-pitch spine bend: VR arms aim themselves.
            __state.a.localRotation = __state.ra;
            if (__state.b) __state.b.localRotation = __state.rb;
            if (__state.c) __state.c.localRotation = __state.rc;
            // Body yaw is handled by VRBody (the game snaps it to camera yaw while a gun is out).
            if (VRGameplay.BodyYawOverride) __state.player.rotation = __state.playerRot;
        }

        // Movement relative to the left controller (or head): temporarily point the camera that way while
        // CarolController reads it, then restore.
        struct CamRot { public Transform t; public Quaternion r; public Vector3 position; public bool moved; }

        static CamRot _carolMove;   // the turn in effect during the current Carol update

        static void CarolMove_Pre(CarolController __instance, out CamRot __state)
        {
            __state = _carolMove = default;
            if (!VRActive || !IsLocal(__instance.player) || __instance.playerCamera == null) return;
            if (!VRGameplay.TryGetMoveRotation(out var rot)) return;
            var t = __instance.playerCamera.transform;
            __state.t = t; __state.r = t.rotation;
            _carolMove = __state;
            t.rotation = rot;
        }

        // Carol's update also runs her weapons and gadgets: those aim with the real camera (throws went where you walk),
        // and what they do to her posture isn't her own per-frame sneak rule (VRPosture).
        static void UpdateInventory_Pre(CarolController __instance, out CamRot __state)
        {
            __state = default;
            if (!VRActive || __instance != VRGameplay.Carol) return;
            VRPosture.PauseCarolUpdate(true);
            if (_carolMove.t == null) return;
            __state.t = _carolMove.t; __state.r = _carolMove.t.rotation;
            _carolMove.t.rotation = _carolMove.r;
        }

        static void UpdateInventory_Post(CarolController __instance, CamRot __state)
        {
            if (!VRActive || __instance != VRGameplay.Carol) return;
            VRPosture.PauseCarolUpdate(false);
            CarolMove_Post(__state);
        }

        static void CarolMove_Post(CamRot __state)
        {
            if (__state.t == null) return;
            if (__state.moved) __state.t.SetPositionAndRotation(__state.position, __state.r);
            else __state.t.rotation = __state.r;
        }

        static void CarolUpdate_Post(CarolController __instance, CamRot __state)
        {
            CarolMove_Post(__state);
            if (!VRActive || !IsLocal(__instance.player)) return;
            var cc = __instance.playerCameraCon;
            if (cc != null && cc.screenOverlay != null && cc.screenOverlay.enabled && Plugin.Cfg.DisableCameraFilters.Value)
                cc.screenOverlay.enabled = false;
        }

        // ================================================================ weapons

        static void WeaponUpdate_Pre(Weapon __instance)
        {
            if (VRActive && __instance != null && IsLocal(__instance.player)) VRWeapons.ReapplyGunPose(__instance);
        }

        static void Fire_Pre(object __instance, out bool __state)
        {
            // only the local player's gun (Fire runs for every weapon: NPCs', other players')
            if (VRActive && __instance is Weapon fw && VRGameplay.Inv != null && VRGameplay.Inv.activeWeapon != null && fw.gameObject == VRGameplay.Inv.activeWeapon) VRWeapons.ReapplyGunPose(fw);
            __state = Onirism.Dev.CameraControlFlags.freezeRotation;
            if (VRActive && VRGameplay.MuzzleAiming) Onirism.Dev.CameraControlFlags.freezeRotation = true;
        }

        static void Fire_Post(bool __state) => Onirism.Dev.CameraControlFlags.freezeRotation = __state;

        static Exception Fire_Finalizer(Exception __exception, bool __state)
        {
            Onirism.Dev.CameraControlFlags.freezeRotation = __state;
            return __exception;
        }

        static void GetAssistAngle_Post(Hud __instance, ref float __result)
        {
            // only the VR player's aim (a split-screen partner keeps the game's aim assist)
            if (VRActive && Plugin.Cfg.DisableAimAssist.Value && __instance != null && IsLocal(__instance.player)) __result = 0f;
        }

        // ================================================================ vehicles

        static void PlaneFixed_Pre(VehiclePlaneContainer __instance, out CamRot __state)
        {
            __state = default;
            if (!VRActive || !VRVehicles.IsMine(__instance)) return;
            if (!VRVehicles.PlaneFlightRotation(__instance, out var rot) && !VRVehicles.VehicleMoveRotation(out rot)) return;
            var cam = VRGameplay.Cam; if (cam == null) return;
            __state.t = cam.transform; __state.r = cam.transform.rotation;
            cam.transform.rotation = rot;
        }

        static void VehicleAim_Pre(MonoBehaviour __instance, out CamRot __state)
        {
            __state = default;
            if (!VRActive || !VRVehicles.IsMine(__instance) || !VRVehicles.AimRay(out var ray)) return;
            var cam = VRGameplay.Cam; if (cam == null) return;
            VehicleAimSwaps++;
            __state.t = cam.transform; __state.r = cam.transform.rotation;
            __state.moved = true; __state.position = cam.transform.position;
            cam.transform.SetPositionAndRotation(ray.origin, Quaternion.LookRotation(ray.direction));
        }

        static void VehicleShot_Post(MonoBehaviour __instance)
        {
            if (!VRActive || !VRVehicles.IsMine(__instance)) return;
            VehicleShots++;
            VRHaptics.Fire(VRVehicles.GunHand, null);
        }

        static void VehicleMove_Pre(MonoBehaviour __instance, out CamRot __state)
        {
            __state = default;
            if (!VRActive || !VRVehicles.IsMine(__instance)) return;
            if (__instance is VehicleContainer car) StepPresses(car);
            if (!VRVehicles.VehicleMoveRotation(out var rot)) return;
            var cam = VRGameplay.Cam; if (cam == null) return;
            __state.t = cam.transform; __state.r = cam.transform.rotation;
            cam.transform.rotation = rot;
        }

        /// <summary>A vehicle's Update copies single-shot presses for its physics step, which may not come in that frame.</summary>
        static void StepPresses(VehicleContainer car)
        {
            int n = VRInputBridge.LocalPlayerNumber;
            if (car.playerInputsDown == null || n < 0 || n >= car.playerInputsDown.Count || !VRInputBridge.Applies(n)) return;
            var down = car.playerInputsDown[n];
            KeepPress(down, IT.Fire); KeepPress(down, IT.WeaponToggle);
            if (car.mech?.extraAttack != null) foreach (var gun in car.mech.extraAttack) if (gun != null) KeepPress(down, gun.fireInput);
        }

        static void KeepPress(System.Collections.Generic.Dictionary<IT, bool> down, IT type)
        {
            if (VRInputBridge.DownForStep((int)type) && !Blocked(type)) down[type] = true;
        }

        static void EndInitProjectile_Post(Entity player, Weapon weapon, Projectile projectileInstance)
        {
            if (VRActive) VRCrosshair.ShotFired(player, weapon, projectileInstance);
        }

        public static int FireCount, MeleeHitCount;

        static void FireFunction_Post(Weapon __instance)
        {
            if (!VRActive || !IsLocal(__instance.player)) return;
            FireCount++;
            VRHaptics.Fire(VRWeapons.HeldHand, __instance);
        }


        public static int MeleeContactCount;
        static void DamageTrigger_Pre(Damage __instance, Collider collider)
        {
            if (!VRActive || !VRWeapons.IsVRHitbox(__instance)) return;
            MeleeContactCount++;
            if (Plugin.Cfg.DevCommands.Value) VRLog.Info($"VR melee contact: {(collider ? collider.name : "?")} root={(collider ? collider.transform.root.name : "?")} layer={(collider ? LayerMask.LayerToName(collider.gameObject.layer) : "?")}");
        }

        static void InputManagerUpdate_Post(InputManager __instance)
        {
            if (!VRActive || __instance.players == null) return;
            int pn = VRInputBridge.LocalPlayerNumber;
            // the game maps entity numbers to controllers (split-screen): index through that like it does
            var map = __instance.entityNumberToController;
            if (map != null && pn >= 0 && pn < map.Count) pn = map[pn];
            if (pn < 0 || pn >= __instance.players.Count) return;
            var pc = __instance.players[pn];
            if (pc.usingController) return;
            pc.usingController = true;          // VR controllers: show controller prompts, never keyboard keys
            var p = VRGameplay.Player;
            if (p != null && p.hud != null) try { p.hud.UpdateGadgetKeys(); } catch { }
        }

        static void UpdateGadgetKeys_Post(Hud __instance)
        {
            if (!VRActive || __instance.player == null || !IsLocal(__instance.player)) return;
            int mh = VRButtonNames.Move;
            var next = VRButtonNames.Name(mh, VRButtonNames.Btn.Secondary);
            // gadget slots: VR picks one (tap B/Y) and you take it from the chest pouch; the elixir is drunk at the mouth
            if (__instance.gadgetInput1) __instance.gadgetInput1.text = next;
            if (__instance.gadgetInput2) __instance.gadgetInput2.text = next;
            if (__instance.gadgetInputElixer) __instance.gadgetInputElixer.text = "Mouth";
        }

        static float _lastDamageHaptic;
        public static int OtherDamageCount, VehicleAimSwaps, VehicleShots;
        static void DamageStart_Pre(Entity __instance, float damage, Damage sourceDamage)
        {
            if (VRActive && __instance != null && !IsLocal(__instance))
            {
                OtherDamageCount++;
                // the game calls DamageStart directly from Damage.ColliderHitEffect: find our hitbox among the args
                if (sourceDamage != null && VRWeapons.IsVRHitbox(sourceDamage))
                {
                    MeleeHitCount++;
                    VRHaptics.MeleeImpact(VRWeapons.UmbrellaHand >= 0 ? VRWeapons.UmbrellaHand : VRWeapons.HeldHand, VRWeapons.CurrentSwingSpeed);
                    if (Plugin.Cfg.DevCommands.Value) VRLog.Info($"VR melee hit {__instance.name} for {damage}");
                }
                if (Plugin.Cfg.DevCommands.Value) VRLog.Info($"Damage to {__instance.name} type={__instance.type} team={__instance.team}: {damage}");
                return;
            }
            if (!VRActive || !IsLocal(__instance) || damage <= 0f || Time.unscaledTime - _lastDamageHaptic < 0.15f) return;
            _lastDamageHaptic = Time.unscaledTime;
            VRHaptics.DamageTaken(damage);
        }

        static void CarMove_Pre(UnityStandardAssets.Vehicles.Car.CarController __instance, ref float steering, ref float accel, ref float footbrake)
        {
            if (!VRActive) return;
            VRVehicles.FilterCarMove(__instance, ref steering, ref accel, ref footbrake);
        }
    }
}
