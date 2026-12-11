using System.IO;
using UnityEngine;

namespace OnirismVR.VR
{
    /// <summary>
    /// The mod's own shaders, built with the game's Unity version (unity/ project, unity/build.sh) into an AssetBundle
    /// deployed next to the plugin: VR replacements for the game's most expensive per-eye effects.
    /// </summary>
    public static class VRShaders
    {
        static AssetBundle _bundle; static bool _tried;
        public static string Status = "not loaded";

        static AssetBundle Bundle()
        {
            if (_tried) return _bundle;
            _tried = true;
            var path = Path.Combine(Path.GetDirectoryName(typeof(VRShaders).Assembly.Location), "onirismvr.shaders");
            if (!File.Exists(path)) { Status = "onirismvr.shaders missing from the plugin folder"; VRLog.Warn("VR shaders: " + Status); return null; }
            _bundle = AssetBundle.LoadFromFile(path);
            Status = _bundle != null ? "loaded" : "could not load " + path;
            VRLog.Info("VR shaders: " + Status + (_bundle != null ? " (" + string.Join(", ", _bundle.GetAllAssetNames()) + ")" : ""));
            return _bundle;
        }

        /// <summary>A shader from the bundle by its file name (e.g. "BeautifyLite"), null when missing or unsupported.</summary>
        public static Shader Shader(string file)
        {
            var b = Bundle(); if (b == null) return null;
            var s = b.LoadAsset<Shader>($"assets/onirismvr/shaders/{file.ToLowerInvariant()}.shader");
            if (s == null || !s.isSupported) { VRLog.Warn($"VR shaders: {file} {(s == null ? "missing" : "not supported")}"); return null; }
            return s;
        }
    }
}
