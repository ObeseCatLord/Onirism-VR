using System;
using HarmonyLib;

namespace OnirismVR.Game
{
    /// <summary>
    /// Developer testing only (General.DevCommands): lets levels load when the Steam client isn't running by
    /// giving the local player a dummy Steam ID instead of throwing "Steamworks is not initialized".
    /// </summary>
    public static class DevSteamFallback
    {
        public static void Apply(Harmony h)
        {
            if (!Plugin.Cfg.DevCommands.Value) return;
            try
            {
                var t = typeof(Onirism.Mp.LobbyControlSvc);
                h.Patch(AccessTools.PropertyGetter(t, "selfId"), finalizer: new HarmonyMethod(typeof(DevSteamFallback), nameof(SelfId_Fin)));
                h.Patch(AccessTools.PropertyGetter(t, "selfName"), finalizer: new HarmonyMethod(typeof(DevSteamFallback), nameof(SelfName_Fin)));
                Plugin.Log.LogInfo("DevCommands: offline Steam ID fallback enabled");
            }
            catch (Exception e) { Plugin.Log.LogWarning("DevSteamFallback: " + e.Message); }
        }

        static Exception SelfId_Fin(Exception __exception, ref Steamworks.CSteamID __result)
        {
            if (__exception is InvalidOperationException) { __result = new Steamworks.CSteamID(76561197960265729UL); return null; }
            return __exception;
        }

        static Exception SelfName_Fin(Exception __exception, ref string __result)
        {
            if (__exception is InvalidOperationException) { __result = "Player"; return null; }
            return __exception;
        }
    }
}
