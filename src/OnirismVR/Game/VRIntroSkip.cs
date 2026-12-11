using System.Collections;
using HarmonyLib;
using UnityEngine;

namespace OnirismVR.Game
{
    /// <summary>
    /// The new-game intro is not a skippable cutscene: SceneLoaderSvc.CoLoadNewGameIntro loads the intro scene, waits a
    /// fixed time (WaitForSeconds(41)) and then loads the first level, reading no input at all. In VR the game's own
    /// coroutine runs wrapped: each WaitForSeconds it yields is waited out frame by frame instead, ending early when you
    /// press B or Y (VRInputBridge sets <see cref="Requested"/>). Everything else it does stays the game's own, so a game
    /// update that changes the sequence keeps working (at worst without the skip).
    /// </summary>
    public static class VRIntroSkip
    {
        public static bool Running, Requested;
        const float DefaultWait = 41f;
        static readonly AccessTools.FieldRef<WaitForSeconds, float> _seconds = Patches.TryFieldRef<WaitForSeconds, float>("m_Seconds");

        public static void Apply(Harmony h)
        {
            var m = AccessTools.Method(typeof(Onirism.SceneLoaderSvc), "CoLoadNewGameIntro");
            if (m == null) { Plugin.Log.LogWarning("CoLoadNewGameIntro not found: the intro can't be skipped"); return; }
            h.Patch(m, postfix: new HarmonyMethod(typeof(VRIntroSkip), nameof(CoLoadNewGameIntro_Post)));
        }

        static void CoLoadNewGameIntro_Post(ref IEnumerator __result)
        {
            if (Patches.VRActive && __result != null) __result = Wrap(__result);
        }

        static IEnumerator Wrap(IEnumerator game)
        {
            Requested = false;
            while (game.MoveNext())
            {
                if (!(game.Current is WaitForSeconds wait)) { yield return game.Current; continue; }
                float length = _seconds != null ? _seconds(wait) : DefaultWait;
                Running = true;
                float t = 0f;
                while (t < length && !Requested) { t += Time.deltaTime; yield return null; }
                Running = false;
                if (Requested)
                {
                    VRLog.Info($"Intro skipped after {t:F1} s");
                    try { Slate.Cutscene.lastCutscene?.Stop(); } catch { }
                }
                Requested = false;
            }
        }
    }
}
