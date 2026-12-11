using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace OnirismVR.VR
{
    /// <summary>
    /// Beautify as the game sets it up does, per eye: a bloom chain at 0.01 intensity (invisible), a sharpen pass whose
    /// relaxation of 0 makes it a no-op, and vibrance. In VR its render callbacks are taken over (so the effect keeps its
    /// place in the camera's effect chain) by one pass with the same colour math (Hidden/OnirismVR/BeautifyLite), as long
    /// as nothing else of Beautify is in use; otherwise Beautify runs as usual.
    /// </summary>
    public static class VRBeautify
    {
        public static bool DevOff;   // dev: "beautifylite 0" compares against the real thing
        static Material _mat; static bool _noShader;
        static readonly Dictionary<Behaviour, (bool ok, float until)> _eligible = new Dictionary<Behaviour, (bool, float)>();
        static FieldInfo _bMat, _relax, _sharpen, _dither, _bloomIntensity, _quality;
        static readonly int ColorBoostId = Shader.PropertyToID("_ColorBoost"), TintId = Shader.PropertyToID("_TintColor");

        public static void Apply(Harmony h)
        {
            var t = AccessTools.TypeByName("BeautifyEffect.Beautify");
            if (t == null) return;
            _bMat = AccessTools.Field(t, "bMat"); _relax = AccessTools.Field(t, "_sharpenRelaxation"); _sharpen = AccessTools.Field(t, "_sharpen");
            _dither = AccessTools.Field(t, "_dither"); _bloomIntensity = AccessTools.Field(t, "_bloomIntensity"); _quality = AccessTools.Field(t, "_quality");
            var skip = new HarmonyMethod(typeof(VRBeautify), nameof(Skip_Pre));
            foreach (var m in new[] { "OnPreCull", "OnPreRender", "OnPostRender" })
                try { h.Patch(AccessTools.Method(t, m), prefix: skip); } catch (Exception e) { VRLog.Warn($"Beautify {m} patch: {e.Message}"); }
            try { h.Patch(AccessTools.Method(t, "OnRenderImage"), prefix: new HarmonyMethod(typeof(VRBeautify), nameof(OnRenderImage_Pre))); }
            catch (Exception e) { VRLog.Warn("Beautify OnRenderImage patch: " + e.Message); }
        }

        public static bool Active => Game.Patches.VRActive && !DevOff && Plugin.Cfg.VrShaders.Value && Plugin.Cfg.VrPerformancePreset.Value;

        /// <summary>Only vibrance / contrast / brightness / tint (and an invisible bloom) in use: the one-pass version is exact.</summary>
        static bool Eligible(Behaviour b)
        {
            float now = Time.unscaledTime;
            if (_eligible.TryGetValue(b, out var e) && now < e.until) return e.ok;
            bool ok = false;
            try
            {
                var m = _bMat.GetValue(b) as Material;
                if (m != null && _quality.GetValue(b).ToString() == "BestPerformance")
                {
                    ok = true;
                    foreach (var k in m.shaderKeywords) if (k != "BEAUTIFY_BLOOM") { ok = false; break; }
                    if (m.IsKeywordEnabled("BEAUTIFY_BLOOM") && (float)_bloomIntensity.GetValue(b) > 0.05f) ok = false;
                    if ((float)_relax.GetValue(b) > 0f && (float)_sharpen.GetValue(b) > 0f) ok = false;
                    if ((float)_dither.GetValue(b) > 0f) ok = false;
                }
            }
            catch { ok = false; }
            if (!_eligible.TryGetValue(b, out var prev) || prev.ok != ok) VRLog.Info($"Beautify on '{b.name}': {(ok ? "VR one-pass version" : "the game's own (features in use the VR version doesn't cover)")}");
            _eligible[b] = (ok, now + 1f);
            return ok;
        }

        static bool Replaces(Behaviour b)
        {
            if (!Active || !b.enabled) return false;
            if (_mat == null && !_noShader)
            {
                var s = VRShaders.Shader("BeautifyLite");
                if (s == null) _noShader = true; else _mat = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
            }
            return _mat != null && Eligible(b);
        }

        static bool Skip_Pre(Behaviour __instance) => !Replaces(__instance);

        static bool OnRenderImage_Pre(Behaviour __instance, RenderTexture source, RenderTexture destination)
        {
            if (!Replaces(__instance)) return true;
            var m = _bMat.GetValue(__instance) as Material;
            _mat.SetVector(ColorBoostId, m.GetVector(ColorBoostId));
            _mat.SetColor(TintId, m.GetColor(TintId));
            Graphics.Blit(source, destination, _mat);
            return false;
        }
    }
}
