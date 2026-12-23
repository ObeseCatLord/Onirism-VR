using HarmonyLib;
using OnirismVR.VR;
using OnirismVR.XR;
using UnityEngine;
using IT = InputManager.InputType;

namespace OnirismVR.Game
{
    /// <summary>
    /// Physical gadgets. The game has no "current gadget": each of its gadget inputs selects AND uses one fixed slot
    /// (GadgetCyclePrevious = slot 0, GadgetCycleNext = slot 1, GadgetUse = slot 2, Fire = the thrown ball in slot 3).
    /// In VR you pick the gadget (left B/Y tap, or flick the stick up/down in the weapon selector; the left-wrist HUD
    /// highlights it), then either reach to the pouch on your chest and grip to take it, or pull your free hand's
    /// trigger. Holding keeps the game's own hold (grenade fuse cooks, Carol shows it in hand); letting go throws it
    /// with your hand's real speed and direction (a gentle release lobs it the game's usual distance where you point).
    /// Potions and other utility gadgets are used as soon as you take them.
    /// </summary>
    public static class VRGadgets
    {
        public static int Selected;              // inventory gadget slot 0, 1 or 3 (slot 2 is the elixir: drunk at your mouth)
        public const int ElixirSlot = 2;
        static int _hand = -1, _slot = -1;       // hand holding a gadget / its slot
        static bool _viaTrigger;
        static Gadget _g;
        static float _origDisappear; static Vector3 _origThrow; static bool _patchedGadget; static Gadget _patchedG;
        // pending throw: applied to the spawned projectile
        static Gadget _pendingG; static Vector3 _pendingPos, _pendingVel; static float _pendingUntil;
        static readonly Vector3[] _velHist = new Vector3[6]; static int _velIdx;

        public static bool InHand(int hand) => _hand == hand;
        public static bool Holding => _hand >= 0;
        public static string Debug = "";

        static IT SlotInput(int slot) => slot == 0 ? IT.GadgetCyclePrevious : slot == 1 ? IT.GadgetCycleNext : slot == 2 ? IT.GadgetUse : IT.Fire;

        public static Gadget At(Inventory inv, int slot)
        {
            if (inv == null || inv.gadgets == null || slot < 0 || slot >= inv.gadgets.Count || inv.gadgets[slot] == null) return null;
            return slot < inv.gadgetsScript.Count && inv.gadgetsScript[slot] != null ? inv.gadgetsScript[slot] : inv.gadgets[slot].GetComponent<Gadget>();
        }

        public static bool Throwable(Gadget g) => g != null && (g.type == Gadget.GadgetType.Grenade || g.type == Gadget.GadgetType.Throwable) && !g.isToggled && !g.isVehicle && !g.isArmor;

        static bool Ready(Inventory inv, Gadget g) => g != null && g.amount > 0 && VRGameplay.Carol != null && VRGameplay.Carol.gadgetCooldownCountdown < 0 && !inv.spawningGadget
                                                       && (Time.time - g.timeUsed > g.cooldown || g.amount >= g.ammoUse);

        /// <summary>Next/previous available gadget slot.</summary>
        public static void Cycle(int dir)
        {
            var inv = VRGameplay.Inv; if (inv == null || inv.gadgets == null) return;
            int n = Mathf.Max(inv.gadgets.Count, 1);
            for (int k = 1; k <= n; k++)
            {
                int i = ((Selected + dir * k) % n + n) % n;
                if (i != ElixirSlot && At(inv, i) != null) { Selected = i; VRHaptics.Gadget(VRInputBridge.MoveHand); return; }
            }
        }

        static void Validate(Inventory inv)
        {
            if (Selected != ElixirSlot && At(inv, Selected) != null) return;
            for (int i = 0; i < 4; i++) if (i != ElixirSlot && At(inv, i) != null) { Selected = i; return; }
        }

        /// <summary>FrameStart (gameplay branch of VRInputBridge): take / hold / release. Writes the game inputs to press.</summary>
        public static void Update(XrHandState[] hands, bool[] held, int itemHand, bool gripZone0, bool gripZone1)
        {
            var inv = VRGameplay.Inv;
            if (inv == null || hands == null) { Drop(); return; }
            Validate(inv);
            if (_hand >= 0) { _velHist[_velIdx] = hands[_hand].Velocity; _velIdx = (_velIdx + 1) % _velHist.Length; }

            // elixir: grip a free hand at your mouth
            var rig = VRManager.Instance != null ? VRManager.Instance.Rig : null;
            for (int h = 0; h < 2 && rig != null; h++)
            {
                if (_hand == h || VRWeapons.Holds(h) || !hands[h].GripDown || !VRWeapons.AtMouth(rig, h)) continue;
                var e = At(inv, ElixirSlot);
                if (e == null) continue;
                if (Ready(inv, e)) { VRInputBridge.PulseInput(IT.GadgetUse); VRHaptics.HolsterDraw(h); Debug = "elixir"; }
                else VRHaptics.SwingDenied(h);
                return;
            }

            if (_hand < 0)
            {
                // take: grip at the chest pouch, or the free hand's trigger
                for (int h = 0; h < 2 && _hand < 0; h++)
                {
                    bool isItemHand = VRWeapons.Holds(h);
                    if (isItemHand) continue;
                    bool grip = hands[h].GripDown && (h == 0 ? gripZone0 : gripZone1);
                    bool trig = hands[h].TriggerDown && h == 1 - itemHand;
                    if (grip || trig) Take(inv, h, trig);
                }
            }
            if (_hand < 0) return;

            var hs = hands[_hand];
            bool still = _viaTrigger ? hs.Trigger > 0.4f : hs.Grip > 0.35f;
            if (_g == null || At(inv, _slot) != _g) { Drop(); return; }
            if (still && _g.canHold) { held[(int)SlotInput(_slot)] = true; return; }
            Release(hands);
        }

        static void Take(Inventory inv, int h, bool viaTrigger)
        {
            var g = At(inv, Selected);
            if (g == null) return;
            if (Selected == 3 && inv.activeWeapon != null) return;   // the ball slot is thrown with Fire: not while a gun is out
            if (!Ready(inv, g)) { VRHaptics.SwingDenied(h); return; }
            _hand = h; _slot = Selected; _g = g; _viaTrigger = viaTrigger;
            for (int i = 0; i < _velHist.Length; i++) _velHist[i] = Vector3.zero;
            // spawn right on release instead of half a second later
            if (_patchedGadget) RestoreGadget(_patchedG);   // an earlier take not finished yet: its values first, or they are lost
            _origDisappear = g.disappearDelay; _origThrow = g.throwVector; _patchedGadget = true; _patchedG = g;
            if (Throwable(g)) g.disappearDelay = 0f;
            VRHaptics.HolsterDraw(h);
            if (!g.canHold) { Release(null); return; }   // instant gadgets (potions...): used right away (one press)
        }

        static void Release(XrHandState[] hands)
        {
            var g = _g; int h = _hand;
            var m = VRManager.Instance;
            if (g != null && Throwable(g) && m != null && hands != null)
            {
                var rig = m.Rig;
                // release velocity: the fastest of the last few frames (the hand slows as it opens)
                Vector3 v = hands[h].Velocity;
                foreach (var hv in _velHist) if (hv.sqrMagnitude > v.sqrMagnitude) v = hv;
                float speed = v.magnitude;
                var cam = VRGameplay.Cam != null ? VRGameplay.Cam.transform : null;
                float gameSpeed = g.throwVector.magnitude > 0.1f ? g.throwVector.magnitude : 12f;
                Vector3 world;
                if (speed > 1.2f)
                {
                    // a real throw: your direction; speed scaled so ~5 m/s of real arm speed = the game's throw
                    Vector3 dir = rig.Origin.rotation * (v / speed);
                    world = dir * gameSpeed * Mathf.Clamp(speed / 5f * Plugin.Cfg.GadgetThrowStrength.Value, 0.35f, 2.2f);
                }
                else
                {
                    // a gentle release / trigger: the game's lob, aimed where the hand points
                    var aim = rig.Origin.rotation * hands[h].AimRotation;
                    var fwd = aim * Vector3.forward;
                    world = Quaternion.LookRotation(fwd, Vector3.up) * g.throwVector;
                }
                var rb = VRGameplay.Carol != null ? VRGameplay.Carol.rigidbody : null;
                if (rb != null) world += rb.linearVelocity;
                var palm = VRBody.PalmBone(h);
                _pendingG = g; _pendingVel = world; _pendingUntil = Time.time + 2f + g.useDelay;
                _pendingPos = palm != null ? palm.position : rig.ToWorldPoint(hands[h].GripPosition + Vector3.up * rig.FloorOffset);
                // Rigidbody gadgets without a Projectile get their velocity from throwVector (relative to the camera)
                if (cam != null) g.throwVector = Quaternion.Inverse(cam.rotation) * world;
                Debug = $"throw slot {_slot} speed real={speed:F1} world={world.magnitude:F1} gameSpeed={gameSpeed:F1}";
                VRHaptics.Gadget(h);
            }
            else if (g != null) { VRInputBridge.PulseInput(SlotInput(_slot)); Debug = $"use slot {_slot}"; }
            _hand = -1; _slot = -1; _g = null;
        }

        static void Drop()
        {
            _hand = -1; _slot = -1; _g = null;
        }

        /// <summary>Puts throwVector / disappearDelay back once the throw has been spawned (or timed out).</summary>
        public static void Tick()
        {
            if (_pendingG != null && Time.time > _pendingUntil) RestoreGadget(_pendingG);
            // taken but never thrown (used at once, or the gadget went away while held): its spawn delay comes back too
            if (_hand < 0 && _pendingG == null && _patchedGadget) RestoreGadget(_patchedG);
        }

        static void RestoreGadget(Gadget g)
        {
            if (g != null && _patchedGadget) { g.throwVector = _origThrow; g.disappearDelay = _origDisappear; }
            _pendingG = null; _patchedGadget = false; _patchedG = null;
        }

        // ---- the spawned throwable takes the hand's position and velocity
        public static void Apply(Harmony h)
        {
            var m = AccessTools.Method(typeof(Projectile), "Init");
            if (m != null) h.Patch(m, postfix: new HarmonyMethod(typeof(VRGadgets), nameof(ProjectileInit_Post)));
        }

        static void ProjectileInit_Post(Projectile __instance)
        {
            if (_pendingG == null || __instance == null || __instance.originGadget != _pendingG || __instance.origin != VRGameplay.Player) return;
            var t = __instance.transform;
            t.position = _pendingPos;
            if (_pendingVel.sqrMagnitude > 1e-4f) t.rotation = Quaternion.LookRotation(_pendingVel);
            __instance.projectileSpeed = 0f;
            var rb = __instance.GetComponent<Rigidbody>();
            if (rb != null && !rb.isKinematic) { rb.position = _pendingPos; rb.linearVelocity = _pendingVel; rb.angularVelocity = Random.insideUnitSphere * 6f; }
            RestoreGadget(_pendingG);
        }
    }
}
