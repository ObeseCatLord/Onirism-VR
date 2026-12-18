using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using B = OnirismVR.Game.VRButtonNames.Btn;

namespace OnirismVR.Game
{
    /// <summary>
    /// The tutorial popups are static localized lines naming keyboard keys ("Press [TAB] to ..."). In VR they are
    /// replaced by instructions for the VR controls, with the button names of the controllers you are using.
    /// </summary>
    public static class VRTutorials
    {
        static readonly Dictionary<string, Func<string>> Texts = new Dictionary<string, Func<string>>
        {
            ["TutorialMapscreen"] = () => (VR.VRManager.Instance?.Xr?.Input?.SingleMenuButton == true ? "Hold the menu button for about a second, then let go," : $"Press {Btn(W, B.Menu)}")
                                          + " to open the map. Pan with the movement stick and zoom with the other stick",
            ["TutorialMelee"] = () => "Reach over your left shoulder and grip to draw your umbrella (grip there again to put it back), then swing it at enemies. Stand still and hold it sideways to block. Once unlocked, hold the trigger to charge and release to strike. A swing has to be fast and long enough to hit. Draw it with the hand that has no gun to hold both: firing the gun puts the umbrella away",
            ["TutorialElixir"] = () => "Bring a free hand to your mouth and squeeze the grip to drink an elixir. Elixirs provide temporary buffs to you, they can be charged up by dealing damage",
            ["TutorialGadget"] = () => $"You can carry two Gadgets, from throwables to utility! Tap {Btn(M, B.Secondary)} to pick one (your left wrist shows it), then grip at the pouch on your chest (or pull your free hand's trigger) to take it, and throw it: let go mid-swing",
            ["TutorialAim"] = () => $"Grip at your left hip, right hip or right shoulder to draw a gun, point it and pull the trigger to shoot. Hold {Btn(W, B.Secondary)} or {Btn(M, B.Secondary)} to pick a gun into that hand",
            ["TutorialPickup"] = () => $"Press {Btn(M, B.Primary)} to pick up Toys, Items and interact with characters",
            ["TutorialDodgeRoll"] = () => $"Squeeze {Btn(M, B.Grip)} (away from your holsters and gun), tap {Btn(W, B.Secondary)} or push the right stick down to perform a Slide (a dash, standing still) and dodge enemy attacks",
            ["TutorialSneak"] = () => $"Crouch down in real life (or tap {Btn(W, B.StickClick)}) to Sneak around enemies",
            ["TutorialSprint"] = () => $"Hold {Btn(M, B.StickClick)} to sprint",
            ["TutorialLongjump"] = () => $"Press {Btn(W, B.Primary)} to jump during a sprint to do a long jump",
            ["TutorialHighjump"] = () => $"Press {Btn(W, B.Primary)} right after a slide ({Btn(M, B.Grip)}) to do a high jump",
            ["TutorialAirDash"] = () => $"Click {Btn(M, B.StickClick)} in the air to perform a Pixie Dash",
            ["TutorialChargegun"] = () => "Hold the trigger to Charge your Hairdryer for a more powerful shot and break down special obstacles",
            ["TutorialQuickmelee"] = () => $"Press {Btn(M, B.Primary)} when there is nothing to interact with to perform a quick melee attack",
            ["TutorialDive"] = () => $"Push the right stick up (or tap {Btn(W, B.StickClick)} in the air) to perform a dive. Get down low in real life (or hold {Btn(W, B.StickClick)}) to go prone",
            ["TutorialZoom"] = () => "In VR you see through Carol's eyes: lean in to look closer, and look through a gun's scope to zoom",
            ["TutorialChargeumbrella"] = () => "Hold the trigger with your umbrella drawn to Charge it for a more powerful strike and break down special obstacles",
            ["TutorialClimb"] = () => $"You can now Climb ladders and monkey bars, and attach to glowing yellow ledges: reach out and squeeze the grip to grab, then pull yourself up (or along the bars) hand over hand. Pull up fast and let go to fling yourself up; {Btn(W, B.Primary)} or opening both hands lets go",
        };

        /// <summary>Full VR controls reference (VR settings menu "Controls", README).</summary>
        public static string ControlsReference()
        {
            string Mv(B b) => Btn(M, b); string Wp(B b) => Btn(W, b);
            return
                "<b>Moving</b>\n" +
                $"Left stick: move   {Mv(B.StickClick)}: sprint   Right stick: turn\n" +
                $"{Wp(B.Primary)}: jump   {Mv(B.Grip)}, tap {Wp(B.Secondary)} or right stick down: slide / dash   Right stick up: dive\n" +
                $"Crouch for real (or tap {Wp(B.StickClick)}): sneak, get very low (or hold {Wp(B.StickClick)}): prone\n" +
                $"{Mv(B.Primary)}: interact / pick up / quick melee   Walk around your room to move Carol\n" +
                "<b>Weapons</b>\n" +
                "Grip at left hip / right hip / right shoulder: draw or stow guns 1-3\n" +
                "Grip over your left shoulder: umbrella. Stand still and hold sideways to block. Hold trigger to charge\n" +
                "Gun in one hand, umbrella in the other: both held, firing puts the umbrella away\n" +
                $"Trigger: fire   Free hand gripping a gun's front: two-handed   Look through scopes to zoom\n" +
                $"Hold {Wp(B.Secondary)} / {Mv(B.Secondary)}: weapon selector in that hand (point or stick left/right, let go)\n" +
                "<b>Gadgets</b>\n" +
                $"Tap {Mv(B.Secondary)}: next gadget (left wrist)   Selector open: stick up/down\n" +
                "Grip at your left chest pouch (or free hand's trigger): take it, throw and let go\n" +
                "Grip a free hand at your mouth: drink an elixir\n" +
                "<b>Climbing</b>\n" +
                $"Grip a wall or bar: grab, pull hand over hand, pull up fast + let go: fling   {Wp(B.Primary)}: let go\n" +
                "<b>Riding</b>\n" +
                "Mounts: move with sticks, point to aim. Vehicles: stick or grip to steer.\n" +
                "Look to aim turrets or grip a small gun to point it. Trigger fires.\n" +
                "<b>Other</b>\n" +
                (VR.VRManager.Instance?.Xr?.Input?.SingleMenuButton == true
                    ? "Menu button: tap = pause, hold ~1 s and let go = map, hold 1.5 s = recenter + height\n"
                    : $"{Wp(B.Menu)}: map   {Mv(B.Menu)}: pause (hold: recenter + height)\n") +
                $"Cutscenes and the intro: {Wp(B.Secondary)} / {Mv(B.Secondary)} skips   Menus: laser + trigger, {Wp(B.Primary)} ok, {Wp(B.Secondary)} back\n" +
                $"Jump while sprinting: long jump   Jump right after a slide: high jump   {Mv(B.StickClick)} in the air: Pixie Dash\n" +
                "Glance at your wrists: health and gadgets (left), weapon and ammo (right)";
        }

        const int M = -1, W = -2;   // move hand / weapon hand placeholders
        static string Btn(int hand, B b) => VRButtonNames.Name(hand == M ? VRInputBridge.MoveHand : VRInputBridge.WeaponHand, b);

        static readonly List<(Component panel, string key)> _shown = new List<(Component, string)>();

        public static void Apply(Harmony h)
        {
            var t = AccessTools.TypeByName("Onirism.Ui.TutorialPanel");
            var m = t != null ? AccessTools.Method(t, "SetLocKey") : null;
            if (m == null) { Plugin.Log.LogWarning("TutorialPanel.SetLocKey not found: tutorials keep keyboard text"); return; }
            h.Patch(m, postfix: new HarmonyMethod(typeof(VRTutorials), nameof(SetLocKey_Post)));
        }

        static void SetLocKey_Post(Component __instance, string locKey)
        {
            if (!Patches.VRActive || __instance == null || locKey == null || !Texts.ContainsKey(locKey)) return;
            _shown.RemoveAll(p => p.panel == null || p.panel == __instance);
            _shown.Add((__instance, locKey));
            Write(__instance, locKey);
        }

        /// <summary>Re-applies the VR text if the localizer rewrote it (it refreshes on enable / locale change).</summary>
        static float _next;
        public static void Tick()
        {
            if (_shown.Count == 0 || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.2f;
            for (int i = _shown.Count - 1; i >= 0; i--)
            {
                var (panel, key) = _shown[i];
                if (panel == null) { _shown.RemoveAt(i); continue; }
                if (panel.gameObject.activeInHierarchy) Write(panel, key);
            }
        }

        // each panel's text components, found once (every 0.2 s it walked all components with reflection)
        static readonly Dictionary<Component, List<UnityEngine.UI.Graphic>> _panelTexts = new Dictionary<Component, List<UnityEngine.UI.Graphic>>();

        static void Write(Component panel, string key)
        {
            if (!_panelTexts.TryGetValue(panel, out var texts))
            {
                texts = new List<UnityEngine.UI.Graphic>();
                foreach (var g in panel.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)) if (g is UnityEngine.UI.Text || g is TMPro.TMP_Text) texts.Add(g);
                if (_panelTexts.Count > 32) _panelTexts.Clear();
                _panelTexts[panel] = texts;
            }
            string text = null;
            foreach (var g in texts)
            {
                if (g == null) continue;
                var cur = g is TMPro.TMP_Text tmp ? tmp.text : ((UnityEngine.UI.Text)g).text;
                if (cur == null || cur.Length < 20 && !cur.Contains("[")) continue;   // speaker names, titles
                // the tutorial body is the text driven by the panel's TextLocalizer
                if (text == null) text = Texts[key]();
                if (cur == text) continue;
                if (g is TMPro.TMP_Text t) t.text = text; else ((UnityEngine.UI.Text)g).text = text;
            }
        }
    }
}
