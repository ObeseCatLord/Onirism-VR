using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace OnirismVR
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.onirismvr.vr";
        public const string Name = "OnirismVR";
        public const string Version = "0.2.2";

        public static ManualLogSource Log;
        public static VRConfig Cfg;
        public static Harmony Harmony;
        public static string PluginDir;

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryW(string path);

        void Awake()
        {
            Log = Logger;
            if (Array.Exists(Environment.GetCommandLineArgs(), arg => string.Equals(arg, "-novr", StringComparison.OrdinalIgnoreCase)))
            {
                Log.LogInfo("Desktop mode requested with -novr.");
                return;
            }
            VRLog.Init();
            Cfg = new VRConfig(Config);
            // developer test sessions switch settings through commands (upscaler, foveation, effects...): they stay in
            // memory and are never written into the user's config file
            if (Cfg.DevCommands.Value) { VR.VRDevCommands.LogGameErrors(); Config.SaveOnConfigSet = false; Log.LogInfo("DevCommands on: setting changes this session are not saved to the config file"); }
            PluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            Log.LogInfo($"{Name} {Version} — Unity {Application.unityVersion}, gfx {SystemInfo.graphicsDeviceType}");

            if (!Cfg.Enabled.Value) { Log.LogInfo("VR disabled in config."); return; }
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11)
            {
                Log.LogError($"OnirismVR needs Direct3D 11 (current: {SystemInfo.graphicsDeviceType}). Add -force-d3d11 to the launch options.");
                return;
            }

            // Make sure our bundled Khronos loader is the one P/Invoke resolves.
            var loader = Path.Combine(PluginDir, "openxr_loader.dll");
            if (File.Exists(loader) && LoadLibraryW(loader) == IntPtr.Zero)
                Log.LogWarning("Failed to preload " + loader + " (error " + Marshal.GetLastWin32Error() + ")");

            Harmony = new Harmony(Guid);
            try { Game.Patches.ApplyAll(Harmony); }
            catch (System.Exception e) { Log.LogError("Patching failed part-way (VR still starts): " + e); }

            var go = new GameObject("OnirismVR");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<VR.VRManager>();
        }
    }
}
