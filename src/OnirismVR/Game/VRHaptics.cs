using System.Collections.Generic;
using OnirismVR.XR;
using UnityEngine;

namespace OnirismVR.Game
{
    /// <summary>
    /// Haptic patterns. Multi-pulse patterns are scheduled and played from the main loop (an OpenXR vibration
    /// replaces the previous one, so pulses are sent one after another). Everything scales with
    /// Comfort.HapticStrength.
    /// </summary>
    public static class VRHaptics
    {
        struct Pulse { public int Hand; public float At, Amp, Dur, Freq; }
        static readonly List<Pulse> _queue = new List<Pulse>();
        static readonly float[] _busyUntil = new float[2];
        public static int Played;                 // test counter
        public static string Last = "";            // test readout: last pattern name

        static float Strength => Plugin.Cfg.HapticsEnabled.Value ? Mathf.Clamp(Plugin.Cfg.HapticStrength.Value, 0f, 2f) : 0f;

        public static void Play(int hand, float amp, float seconds, float freq = 0f, float delay = 0f)
        {
            if (Strength <= 0f || hand < 0 || hand > 1) return;
            _queue.Add(new Pulse { Hand = hand, At = Time.realtimeSinceStartup + delay, Amp = amp, Dur = seconds, Freq = freq });
        }

        public static void Tick(XrRuntime xr)
        {
            if (_queue.Count == 0 || xr == null) return;
            float now = Time.realtimeSinceStartup;
            for (int i = 0; i < _queue.Count; i++)
            {
                var p = _queue[i];
                if (p.At > now) continue;
                _queue.RemoveAt(i--);
                xr.Haptic(p.Hand, Mathf.Clamp01(p.Amp * Strength), p.Dur, p.Freq);
                _busyUntil[p.Hand] = now + p.Dur;
                Played++;
            }
        }

        static void Mark(string name) => Last = name;

        // ---------------------------------------------------------------- patterns

        /// <summary>Hand enters a holster zone: faint tick so you can find it without looking.</summary>
        /// <summary>Hand entered a slot it can grab from: an unmistakable double knock.</summary>
        public static void HolsterHover(int hand) { Mark("holsterHover"); Play(hand, 0.9f, 0.05f, 160f); Play(hand, 0.65f, 0.04f, 160f, 0.09f); }
        /// <summary>Still in that slot: a light heartbeat, so you know grabbing will work.</summary>
        public static void HolsterLinger(int hand) { Play(hand, 0.35f, 0.025f, 180f); }

        /// <summary>Drawing from a holster: a light "catch" then a solid "clunk".</summary>
        public static void HolsterDraw(int hand) { Mark("holsterDraw"); Play(hand, 0.35f, 0.015f, 200f); Play(hand, 0.85f, 0.045f, 90f, 0.05f); }

        /// <summary>Putting away: a single softer clunk.</summary>
        public static void HolsterStow(int hand) { Mark("holsterStow"); Play(hand, 0.55f, 0.035f, 120f); }

        /// <summary>A swing becomes fast enough to hit (whoosh).</summary>
        public static void SwingStart(int hand, float speed) { Mark("swing"); Play(hand, Mathf.Clamp(0.15f + speed * 0.03f, 0.15f, 0.35f), 0.03f, 260f); }

        /// <summary>Umbrella connects: hard impact plus a shorter echo, stronger for faster swings.</summary>
        public static void MeleeImpact(int hand, float speed)
        {
            Mark("meleeImpact");
            float a = Mathf.Clamp(0.65f + speed * 0.06f, 0.65f, 1f);
            Play(hand, a, 0.07f, 70f);
            Play(hand, a * 0.45f, 0.05f, 55f, 0.085f);
        }

        /// <summary>Gun shot, shaped by the weapon: automatics are short ticks, charged/heavy shots kick harder.</summary>
        public static void Fire(int hand, Weapon w)
        {
            Mark("fire");
            float shake = w != null ? Mathf.Clamp01(w.cameraShakeValue * 2f) : 0.3f;
            if (w != null && w.automatic) { Play(hand, 0.35f + shake * 0.3f, 0.022f, 320f); return; }
            float kick = w != null && w.chargeWeapon ? 0.95f : 0.6f + shake * 0.35f;
            Play(hand, kick, 0.04f, 160f);
            Play(hand, kick * 0.35f, 0.035f, 80f, 0.045f);
            // two-handed recoil feel: the support hand gets a faint echo when close to the gun hand
            if (VRWeapons.SupportHandNearGun) Play(1 - hand, kick * 0.3f, 0.03f, 120f, 0.01f);
        }

        /// <summary>Called every frame while a charge weapon charges: rising rumble.</summary>
        public static void Charging(int hand, float t)
        {
            if (Time.realtimeSinceStartup < _busyUntil[hand]) return;
            Mark("charging");
            Play(hand, Mathf.Lerp(0.08f, 0.45f, Mathf.Clamp01(t)), 0.05f, Mathf.Lerp(60f, 200f, Mathf.Clamp01(t)));
        }

        /// <summary>Carol takes damage: both hands thump.</summary>
        public static void DamageTaken(float amount)
        {
            Mark("damage");
            float a = Mathf.Clamp(0.4f + amount * 0.02f, 0.4f, 1f);
            Play(0, a, 0.09f, 60f); Play(1, a, 0.09f, 60f);
        }

        /// <summary>Generic UI / grab feedback.</summary>
        /// <summary>Swinging during the cooldown / while the game blocks attacks: a dull, short thud (no hit).</summary>
        public static void SwingDenied(int hand) { Mark("swingDenied"); Play(hand, 0.18f, 0.02f, 70f); }
        /// <summary>Umbrella ready to strike again after a swing.</summary>
        public static void MeleeReady(int hand) { Mark("meleeReady"); Play(hand, 0.1f, 0.01f, 320f); }
        /// <summary>Posture change (sneak / prone / stand).</summary>
        public static void Posture(int hand, bool lower) { Mark("posture"); Play(hand, lower ? 0.3f : 0.22f, 0.03f, lower ? 110f : 180f); }
        /// <summary>Gadget switched.</summary>
        public static void Gadget(int hand) { Mark("gadget"); Play(hand, 0.25f, 0.015f, 240f); Play(hand, 0.2f, 0.015f, 300f, 0.04f); }

        public static void Tick(int hand, float amp = 0.15f) { Play(hand, amp, 0.012f, 250f); }
        public static void Grab(int hand) { Mark("grab"); Play(hand, 0.45f, 0.035f, 150f); }
    }
}
