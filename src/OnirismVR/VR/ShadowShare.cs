using System;
using OnirismVR.XR;
using UnityEngine;
using UnityEngine.Rendering;

namespace OnirismVR.VR
{
    /// <summary>
    /// The sun's cascaded shadow map, rendered once per frame instead of once per eye. Both eye renders keep the camera at
    /// the first eye with the same projection, so Unity fits identical cascades; the first eye's map is copied aside on the
    /// GPU right after it is drawn (native event at LightEvent.AfterShadowMap), the second eye draws no shadow casters (the
    /// sun's per-layer shadow cull distances shrunk to nothing) and gets the copy back before its screen-space shadows.
    /// </summary>
    public static class ShadowShare
    {
        static Light _sun; static float _nextFind;
        static CommandBuffer _capture, _inject;
        static float[] _cullNone, _cullSaved;
        static MeshRenderer _dummy;
        public static int VRLayer => VRManager.VRLayer;
        public static bool DevOff;   // dev command "shadowshare 0"

        /// <summary>True when this frame's eyes can share the sun's shadow map.</summary>
        public static bool Ready(Camera cam)
        {
            if (!Native.TimingReady || Native.ShadowEventPtr == IntPtr.Zero || QualitySettings.shadows == ShadowQuality.Disable) return false;
            if ((cam.cullingMask & ~(1 << VRLayer)) == 0) return false;   // the dark space around the projected screen
            if ((_sun == null || !_sun.isActiveAndEnabled) && Time.unscaledTime >= _nextFind) FindSun();
            return _sun != null && _sun.isActiveAndEnabled && _sun.shadows != LightShadows.None && _sun.type == LightType.Directional;
        }

        static bool _sceneHooked; static int _misses;
        static void FindSun()
        {
            // scenes without a shadowed sun: 2 s, then backing off to 20 s; a new scene looks again at once
            if (!_sceneHooked) { _sceneHooked = true; UnityEngine.SceneManagement.SceneManager.sceneLoaded += (s, m) => { _nextFind = 0f; _misses = 0; }; }
            _nextFind = Time.unscaledTime + Mathf.Min(2f * (1 + _misses), 20f);
            Light sun = RenderSettings.sun;
            if (sun == null || !sun.isActiveAndEnabled || sun.shadows == LightShadows.None)
            {
                sun = null;
                foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l.type == LightType.Directional && l.isActiveAndEnabled && l.shadows != LightShadows.None && (sun == null || l.intensity > sun.intensity)) sun = l;
            }
            _misses = sun == null ? _misses + 1 : 0;
            if (sun == _sun) return;
            _sun = sun;
            if (sun == null) return;
            _cullSaved = sun.layerShadowCullDistances;   // the game's own (read once: the getter allocates)
            if (_cullSaved != null && _cullSaved.Length != 32) _cullSaved = null;
            VRLog.Info($"Shared shadows: sun '{sun.name}' ({sun.shadows}, {QualitySettings.shadowCascades} cascades, {QualitySettings.shadowDistance:F0} m)");
        }

        static void Ensure()
        {
            if (_capture != null) return;
            _capture = new CommandBuffer { name = "OnirismVR keep the shadow map" };
            _capture.IssuePluginEvent(Native.ShadowEventPtr, 10);
            _inject = new CommandBuffer { name = "OnirismVR reuse the shadow map" };
            _inject.IssuePluginEvent(Native.ShadowEventPtr, 11);
            // the second eye culls every caster away; Unity would then skip its shadow map entirely, so one invisible
            // millimetre caster on the VR layer keeps it (its speck is overwritten by the copy)
            _cullNone = new float[32];
            for (int i = 0; i < 32; i++) _cullNone[i] = 1e-4f;
            _cullNone[VRLayer] = 0f;   // 0: the shadow distance
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "OnirismVR_ShadowKeeper"; UnityEngine.Object.DontDestroyOnLoad(go);
            UnityEngine.Object.Destroy(go.GetComponent<Collider>());
            go.layer = VRLayer;
            _dummy = go.GetComponent<MeshRenderer>();
            _dummy.shadowCastingMode = ShadowCastingMode.ShadowsOnly; _dummy.receiveShadows = false;
            _dummy.enabled = false;
        }

        /// <summary>Main thread, right before eye <paramref name="eye"/>'s camera render.</summary>
        public static void Begin(int eye, Camera cam)
        {
            Ensure();
            if (eye == 0) { _sun.AddCommandBuffer(LightEvent.AfterShadowMap, _capture); return; }
            _sun.AddCommandBuffer(LightEvent.AfterShadowMap, _inject);
            _sun.layerShadowCullDistances = _cullNone;
            var t = cam.transform; float s = VRManager.Instance != null ? VRManager.Instance.Rig.Scale : 1f;
            _dummy.transform.SetPositionAndRotation(t.position + t.forward * 0.5f * s, Quaternion.identity);
            _dummy.transform.localScale = Vector3.one * 0.001f * s;
            _dummy.enabled = true;
        }

        /// <summary>Main thread, right after that render.</summary>
        public static void End(int eye)
        {
            if (_sun == null) return;
            if (eye == 0) { _sun.RemoveCommandBuffer(LightEvent.AfterShadowMap, _capture); return; }
            _sun.RemoveCommandBuffer(LightEvent.AfterShadowMap, _inject);
            _sun.layerShadowCullDistances = _cullSaved;
            _dummy.enabled = false;
        }

        public static string Describe()
        {
            var st = Native.ShadowStats(out var info);
            return $"sun={(_sun ? _sun.name : "none")} enabled={Plugin.Cfg.ShareShadows.Value && !DevOff}; since last: {st[0]} kept, {st[1]} reused, {st[2]} missed; {info}";
        }

        /// <summary>VR stopped: the GPU copy is freed (render thread).</summary>
        public static void Release()
        {
            if (_dummy != null) UnityEngine.Object.Destroy(_dummy.gameObject);
            _dummy = null; _capture?.Release(); _inject?.Release(); _capture = _inject = null; _sun = null;
            Native.ShadowRelease();
        }
    }
}
