using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace OnirismVR.VR
{
    /// <summary>
    /// VR performance preset. The scene is drawn twice per frame, so screen-space effects that are expensive,
    /// or that break in stereo (DoF, lens dirt, vignette, motion-ish blurs), are disabled on the game camera, and
    /// ambient occlusion is switched to a VR-friendly configuration.
    /// </summary>
    public static class VRPerf
    {
        static readonly HashSet<int> _processed = new HashSet<int>();
        static readonly List<Behaviour> _disabled = new List<Behaviour>();
        static float _origShadowDist = -1, _origLodBias = -1;
        static int _origCascades = -1;
        static float _nextProbeScan;

        /// <summary>
        /// Realtime reflection probes that refresh every frame re-render the scene six times each, every frame. In VR
        /// they are time-sliced instead (one face per frame): the same reflections, a fraction of the cost.
        /// </summary>
        // ---- terrain billboards: billboarded detail grass/flowers turn to face whichever camera draws them, so in
        // multi-pass stereo every flower faces each eye separately (wrong depth). In VR they become fixed waving grass.
        static readonly Dictionary<TerrainData, DetailPrototype[]> _origDetails = new Dictionary<TerrainData, DetailPrototype[]>();

        static readonly List<TerrainData> _deadTerrains = new List<TerrainData>();

        static void FixTerrainBillboards()
        {
            foreach (var t in Terrain.activeTerrains)
            {
                var td = t != null ? t.terrainData : null;
                if (td == null || _origDetails.ContainsKey(td)) continue;
                var protos = td.detailPrototypes; bool changed = false;
                var copy = new DetailPrototype[protos.Length];
                for (int i = 0; i < protos.Length; i++)
                {
                    copy[i] = new DetailPrototype(protos[i]);
                    if (protos[i].renderMode == DetailRenderMode.GrassBillboard) { protos[i].renderMode = DetailRenderMode.Grass; changed = true; }
                }
                _origDetails[td] = copy;
                if (!changed) continue;
                td.detailPrototypes = protos;
                VRLog.Info($"Terrain '{t.name}': billboard details made fixed waving grass for stereo");
            }
        }

        static void RestoreTerrainBillboards()
        {
            foreach (var kv in _origDetails) if (kv.Key != null) { try { kv.Key.detailPrototypes = kv.Value; } catch { } }
            _origDetails.Clear();
        }

        static bool _sceneHooked;

        static float _nextAoCheck;
        static bool _restoring;   // RestoreAll: every effect set up as "Game"
        public static void Tick()
        {
            // a freshly loaded scene is processed on its first frame (in the load hitch): every-frame probes would otherwise
            // run at full cost, and the terrain detail rebuild land in gameplay, up to 5 s later
            if (!_sceneHooked) { _sceneHooked = true; UnityEngine.SceneManagement.SceneManager.sceneLoaded += (s, m) => _nextProbeScan = 0f; }
            // the game's CameraController switches Kino Obscurance back on whenever a camera starts (on top of HBAO: two AO
            // passes per eye), and Hx follows the volumetric lights around you: checked every second
            if (Time.unscaledTime >= _nextAoCheck) { _nextAoCheck = Time.unscaledTime + 1f; PeriodicFx(); }
            GateIdleEffects();
            if (Time.unscaledTime < _nextProbeScan) return;
            _nextProbeScan = Time.unscaledTime + 30f;   // a new scene is scanned on its first frame (above)
            _deadTerrains.Clear();
            foreach (var kv in _origDetails) if (kv.Key == null) _deadTerrains.Add(kv.Key);
            foreach (var k in _deadTerrains) _origDetails.Remove(k);
            FixTerrainBillboards();
            if (!Plugin.Cfg.VrPerformancePreset.Value) return;
            foreach (var p in Object.FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None))
                if (p.mode == UnityEngine.Rendering.ReflectionProbeMode.Realtime && p.refreshMode == UnityEngine.Rendering.ReflectionProbeRefreshMode.EveryFrame
                    && p.timeSlicingMode == UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.NoTimeSlicing)
                {
                    p.timeSlicingMode = UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.IndividualFaces;
                    VRLog.Info($"Reflection probe '{p.name}' time-sliced for VR");
                }
        }

        // Component type names (namespace-agnostic) to disable outright.
        static readonly string[] HbaoTypes = { "HBAO", "HBAO_Core", "Obscurance" };
        static readonly List<Behaviour> _aoComponents = new List<Behaviour>();
        static readonly Dictionary<Behaviour, object> _aoOriginal = new Dictionary<Behaviour, object>();
        static string _aoApplied;
        static readonly string[] SsrTypes = { "ScreenSpaceReflections", "SSR", "StochasticSSR", "ShinySSRR" };
        static readonly string[] VolumetricTypes = { "HxVolumetricImageEffect", "HxVolumetricCamera" };
        static readonly string[] StereoBreakers = { "ScreenOverlay", "MotionBlur", "CameraMotionBlur", "MirrorFlipCamera", "DepthOfField", "LensFlare", "SunShafts" };
        // Beautify bool properties to switch off.
        static readonly string[] BeautifyOff = { "depthOfField", "lensDirt", "vignetting", "frame", "chromaticAberration", "blur", "outline", "sunFlares", "anamorphicFlares", "purkinje", "eyeAdaptation" };

        static int _qualityLevel = -1;
        static int _origVSync = -1, _origFrameRate = int.MinValue;

        /// <param name="paced">the VR session is running: xrWaitFrame paces the frames</param>
        public static void ApplyGlobal(bool paced)
        {
            // The compositor paces frames: Unity must never also wait on vsync or a frame cap. While the session isn't
            // running (headset idle, session stopping) nothing paces, so the game's own settings apply meanwhile.
            if (_origVSync < 0) { _origVSync = QualitySettings.vSyncCount; _origFrameRate = Application.targetFrameRate; }
            int vsync = paced ? 0 : _origVSync, fps = paced ? -1 : _origFrameRate;
            if (QualitySettings.vSyncCount != vsync) QualitySettings.vSyncCount = vsync;
            if (Application.targetFrameRate != fps) Application.targetFrameRate = fps;
            if (!Plugin.Cfg.VrPerformancePreset.Value) return;
            // the game's graphics menu switches quality level, which resets these to that level's values: take those as
            // the originals (and restore them when VR stops) instead of keeping the old level's
            int level = QualitySettings.GetQualityLevel();
            if (level != _qualityLevel)
            {
                if (_qualityLevel >= 0) { _origShadowDist = _origLodBias = _origBasemap = -1f; _origCascades = _origPixelLights = -1; VRLog.Info($"Quality level {level}: VR limits re-applied on its settings"); }
                _qualityLevel = level;
            }
            if (Plugin.Cfg.ShadowDistance.Value > 0)
            {
                if (_origShadowDist < 0) _origShadowDist = QualitySettings.shadowDistance;
                float sd = Mathf.Min(_origShadowDist, Plugin.Cfg.ShadowDistance.Value);
                if (QualitySettings.shadowDistance != sd) QualitySettings.shadowDistance = sd;
            }
            if (Plugin.Cfg.LodBias.Value > 0)
            {
                if (_origLodBias < 0) _origLodBias = QualitySettings.lodBias;
                if (QualitySettings.lodBias != Plugin.Cfg.LodBias.Value) QualitySettings.lodBias = Plugin.Cfg.LodBias.Value;
            }
            // Shadow cascades are rendered per eye in multi-pass: 2 cascades at the VR shadow distance look the same.
            if (_origCascades < 0) _origCascades = QualitySettings.shadowCascades;
            int cascades = Mathf.Min(_origCascades, 2);
            if (QualitySettings.shadowCascades != cascades) QualitySettings.shadowCascades = cascades;
            // The game shades every terrain with its full splat shaders (CTS / InTerra triplanar, tessellated) out to 1 km on
            // every quality level, twice per frame in VR: beyond 150 m the pre-baked base map looks the same at headset density.
            if (_origBasemap < 0) _origBasemap = QualitySettings.terrainBasemapDistance;
            float basemap = Mathf.Min(_origBasemap, 150f);
            if (QualitySettings.terrainBasemapDistance != basemap) QualitySettings.terrainBasemapDistance = basemap;
            // up to 150 per-pixel lights on Ultra: only forward-rendered things use them (water, refraction, lit particles),
            // each extra light another pass per eye
            if (_origPixelLights < 0) _origPixelLights = QualitySettings.pixelLightCount;
            int lights = Mathf.Min(_origPixelLights, 8);
            if (QualitySettings.pixelLightCount != lights) QualitySettings.pixelLightCount = lights;
        }

        public static void ProcessCamera(Camera cam)
        {
            if (cam != null && cam != _breakerCam) { _breakerCam = cam; _breakerComps = cam.GetComponents<Behaviour>(); }
            if (cam == null || !Plugin.Cfg.VrPerformancePreset.Value || !_processed.Add(cam.GetInstanceID())) return;
            var names = new List<string>();
            var off_ = new List<string>();
            _disabled.RemoveAll(x => x == null);
            foreach (var b in cam.GetComponents<Behaviour>())
            {
                if (b == null) continue;
                var tn = b.GetType().Name;
                names.Add(tn + (b.enabled ? "" : "(off)"));
                if (!b.enabled) continue;
                if (tn == "HxVolumetricCamera" || tn == "ShinySSRR") { if (!_aoComponents.Contains(b)) _aoComponents.Add(b); ApplyFx(b); if (!b.enabled) off_.Add(tn); continue; }
                if (tn == "HxVolumetricImageEffect" && Plugin.Cfg.Volumetrics.Value == "Off") { b.enabled = false; _disabled.Add(b); off_.Add(tn); continue; }
                if (Matches(tn, HbaoTypes)) { if (!_aoComponents.Contains(b)) _aoComponents.Add(b); ApplyAO(b); if (!b.enabled) off_.Add(tn); continue; }
                if (ShouldDisableEffect(tn)) { b.enabled = false; _disabled.Add(b); off_.Add(tn); continue; }
                if (b is CameraFilterPack_AAA_Blood_Hit bh) { if (!_bloodHits.Contains(bh)) _bloodHits.Add(bh); continue; }
                if (b is LuxWater.LuxWater_UnderWaterBlur wb) { if (!_waterBlurs.Contains(wb)) _waterBlurs.Add(wb); continue; }
                if (Plugin.Cfg.DisableBeautifyHeavy.Value && tn == "Beautify") TrimBeautify(b);
                if (tn == "PostProcessingBehaviour") TrimPostProcessing(b as UnityEngine.PostProcessing.PostProcessingBehaviour);
            }
            VRLog.Info($"Camera '{cam.name}' components: {string.Join(", ", names)}");
            if (off_.Count > 0) VRLog.Info($"VR preset disabled on '{cam.name}': " + string.Join(", ", off_));
        }

        // ------------------------------------------------------------------ full-screen passes with nothing to draw
        // Each OnRenderImage effect is a full-resolution pass per eye even when it changes nothing: the blood-hit filter
        // (always on; its hit amounts are 0 except just after a hit), Lux Water's underwater blur (a plain copy above
        // water), and FXAA on top of DLSS / FSR (which anti-alias themselves and are degraded by it). They are switched
        // off while idle, only when that changes (the blur re-creates its materials when enabled).
        static readonly List<CameraFilterPack_AAA_Blood_Hit> _bloodHits = new List<CameraFilterPack_AAA_Blood_Hit>();
        static readonly List<LuxWater.LuxWater_UnderWaterBlur> _waterBlurs = new List<LuxWater.LuxWater_UnderWaterBlur>();
        static readonly HashSet<Behaviour> _gatedOff = new HashSet<Behaviour>();
        static bool _fxaaOff;

        static void GateIdleEffects()
        {
            if (!Plugin.Cfg.VrPerformancePreset.Value) return;
            for (int i = _bloodHits.Count - 1; i >= 0; i--)
            {
                var b = _bloodHits[i];
                if (b == null) { _bloodHits.RemoveAt(i); continue; }
                bool want = b.Hit_Full > 0.001f || b.Hit_Up > 0.001f || b.Hit_Right > 0.001f || b.Hit_Down > 0.001f || b.Hit_Left > 0.001f;
                Gate(b, want);
            }
            var water = LuxWater.LuxWater_UnderWaterRendering.instance;
            bool under = water != null && water.activeWaterVolume > -1;
            for (int i = _waterBlurs.Count - 1; i >= 0; i--)
            {
                var b = _waterBlurs[i];
                if (b == null) { _waterBlurs.RemoveAt(i); continue; }
                Gate(b, under);
            }
            bool fxaaOff = VRDlss.Active;
            if (fxaaOff != _fxaaOff)
            {
                _fxaaOff = fxaaOff;
                foreach (var kv in _ppCopies) if (kv.Key != null && kv.Value != null && kv.Value.antialiasing != null) kv.Value.antialiasing.enabled = !fxaaOff && _ppAaOn[kv.Key];
            }
        }

        static void Gate(Behaviour b, bool want)
        {
            if (want) { if (_gatedOff.Remove(b)) b.enabled = true; }
            else if (b.enabled) { b.enabled = false; _gatedOff.Add(b); }
        }

        // ------------------------------------------------------------------ ambient occlusion
        // AO is computed per eye (each eye is a full render with its own depth), so it is geometrically right in
        // stereo; what hurts in VR is cost (two renders at high resolution) and the temporal filter, whose history
        // would alternate between the eyes. "VR" mode: HBAO at its fastest quality, half resolution, no temporal or
        // colour bleeding, narrow blur, applied to ambient light only (deferred, before reflections) and faded out
        // with distance; Kino Obscurance downsampled with few samples.

        /// <summary>Re-applies the AO mode to every known AO component (setting changed in the VR menu).</summary>
        public static void RefreshAO()
        {
            _aoComponents.RemoveAll(b => b == null);
            foreach (var b in _aoComponents) { ApplyAO(b); ApplyFx(b); }
        }

        // ------------------------------------------------------------------ volumetric fog / reflections
        // Both keep a temporal history per camera; with the eyes rendered one after the other that history alternates
        // between two viewpoints (ghosting / shimmer), so VR mode turns the temporal parts off and lowers the
        // resolution of the expensive passes instead.

        static object Get(object o, string f) => o.GetType().GetField(f, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(o);
        static void Set(object o, string f, object v)
        {
            var fi = o.GetType().GetField(f, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (fi != null) fi.SetValue(o, fi.FieldType.IsEnum && !(v.GetType().IsEnum) ? System.Enum.ToObject(fi.FieldType, v) : v);
        }

        static readonly string[] HxFields = { "TemporalSampling", "resolution" };
        static readonly string[] SsrFields = { "downsampling", "sampleCount", "temporalFilter", "animatedJitter", "blurDownsampling" };

        // Hx draws nothing without a volumetric light, fog volume or particle system near the camera, yet its passes
        // (depth downsample, volume buffer, blur, upsample) still run per eye. Its camera component is switched off
        // while there is none within its light range (Hx turns its image effect off with it), after 3 s without any.
        static readonly List<HxVolumetricLight> _hxLights = new List<HxVolumetricLight>();
        static readonly List<HxDensityVolume> _hxVolumes = new List<HxDensityVolume>();
        static readonly Dictionary<Behaviour, float> _hxWorkUntil = new Dictionary<Behaviour, float>();
        public static bool HxGateDevOff;   // dev: leave Hx alone (A/B measurements)
        static bool HxHasWork(Behaviour b)
        {
            bool work;
            try
            {
                var hx = (HxVolumetricCamera)b;
                var p = b.transform.position; var r = Vector3.one * Mathf.Max(hx.MaxLightDistance, hx.MaxDirectionalRayDistance);
                _hxLights.Clear(); _hxVolumes.Clear();
                HxVolumetricCamera.LightOctree?.GetObjects(p - r, p + r, _hxLights);
                HxDensityVolume.DensityOctree?.GetObjects(p - r, p + r, _hxVolumes);
                work = HxVolumetricCamera.ActiveDirectionalLights.Count > 0 || HxVolumetricCamera.AllParticleSystems.Count > 0 || _hxLights.Count > 0 || _hxVolumes.Count > 0;
            }
            catch { work = true; }
            float now = Time.unscaledTime;
            if (work) _hxWorkUntil[b] = now + 3f;
            return _hxWorkUntil.TryGetValue(b, out var until) && now < until;
        }

        static void GateHx(Behaviour b, bool gameEnabled)
        {
            bool want = gameEnabled && HxHasWork(b);
            if (b.enabled != want) { b.enabled = want; VRLog.Info($"Volumetric light on '{b.name}' {(want ? "on: volumetric lights / fog volumes nearby" : "off: nothing nearby for it to draw")}"); }
        }

        /// <summary>Every second: Kino Obscurance kept off next to HBAO (the game turns it back on), Hx gated on nearby work.</summary>
        static readonly List<Behaviour> _deadFx = new List<Behaviour>();
        static int _fxTicks;
        static void PeriodicFx()
        {
            RecheckBreakers();
            // every 30 s: settings remembered for components that no longer exist (scene changes) are dropped
            if (++_fxTicks % 30 == 0)
            {
                _deadFx.Clear();
                foreach (var kv in _aoOriginal) if (kv.Key == null) _deadFx.Add(kv.Key);
                _beautifyOff.RemoveAll(x => x.b == null);
                foreach (var b in _deadFx) { _aoOriginal.Remove(b); _hxWorkUntil.Remove(b); }
                _disabled.RemoveAll(x => x == null);
            }
            _aoComponents.RemoveAll(x => x == null);
            foreach (var b in _aoComponents)
            {
                var tn = b.GetType().Name;
                if (tn == "Obscurance") ApplyAO(b);
                else if (tn == "HxVolumetricCamera" && !HxGateDevOff && Plugin.Cfg.Volumetrics.Value == "VR" && _aoOriginal.TryGetValue(b, out var o)) GateHx(b, (bool)((object[])o)[0]);
            }
        }

        static void ApplyFx(Behaviour b)
        {
            var tn = b.GetType().Name;
            bool hx = tn == "HxVolumetricCamera", ssr = tn == "ShinySSRR";
            if (!hx && !ssr) return;
            string mode = _restoring ? "Game" : hx ? Plugin.Cfg.Volumetrics.Value : Plugin.Cfg.Reflections.Value;
            try
            {
                object target = b;
                if (ssr)
                {
                    // settings may live in a profile asset: VR mode works on a private copy (the asset itself is never changed),
                    // the other modes get the game's own profile back
                    var prof = Get(b, "_profile") as Object;
                    if (prof != null && _profileCopies.TryGetValue(prof, out var own)) { Set(b, "_profile", own); _profileCopies.Remove(prof); Object.Destroy(prof); prof = own; }
                    if (prof != null && mode == "VR") { var copy = Object.Instantiate(prof); _profileCopies[copy] = prof; Set(b, "_profile", copy); }
                }
                var fields = hx ? HxFields : SsrFields;
                if (!_aoOriginal.ContainsKey(b))
                {
                    var snap = new object[fields.Length + 1]; snap[0] = b.enabled;
                    for (int i = 0; i < fields.Length; i++) snap[i + 1] = Get(target, fields[i]);
                    _aoOriginal[b] = snap;
                }
                var o = (object[])_aoOriginal[b];
                for (int i = 0; i < fields.Length; i++) if (o[i + 1] != null) Set(target, fields[i], o[i + 1]);
                if (mode == "Off") { b.enabled = false; return; }
                if (mode == "Game") { b.enabled = (bool)o[0]; return; }
                if (hx) GateHx(b, (bool)o[0]); else b.enabled = (bool)o[0];
                if (hx)
                {
                    Set(b, "TemporalSampling", false);
                    if (o[2] != null && System.Convert.ToInt32(o[2]) < 1) Set(b, "resolution", 1);   // at least half resolution
                }
                else
                {
                    Set(b, "temporalFilter", false); Set(b, "animatedJitter", false);
                    if (o[1] is int d) Set(b, "downsampling", Mathf.Max(d, 2));
                    if (o[2] is int sc) Set(b, "sampleCount", Mathf.Min(sc, 16));
                    if (o[5] is int bd) Set(b, "blurDownsampling", Mathf.Max(bd, 2));
                    var prof = Get(b, "_profile");
                    if (prof != null) { Set(prof, "temporalFilter", false); Set(prof, "animatedJitter", false); if (Get(prof, "downsampling") is int pd) Set(prof, "downsampling", Mathf.Max(pd, 2)); if (Get(prof, "sampleCount") is int ps) Set(prof, "sampleCount", Mathf.Min(ps, 16)); }
                }
            }
            catch (System.Exception e) { VRLog.Warn($"{tn} setup: " + e.Message); }
        }

        static readonly Dictionary<Object, Object> _profileCopies = new Dictionary<Object, Object>();   // copy -> the game's

        static void ApplyAO(Behaviour b)
        {
            string mode = _restoring ? "Game" : Plugin.Cfg.AmbientOcclusion.Value;
            try
            {
                if (b is HorizonBasedAmbientOcclusion.HBAO h)
                {
                    if (!_aoOriginal.ContainsKey(b)) _aoOriginal[b] = new object[] { h.enabled, h.GetQuality(), h.GetResolution(), h.IsTemporalFilterEnabled(), h.IsColorBleedingEnabled(), h.GetBlurType(), h.GetPipelineStage(), h.GetAoMaxDistance(), h.GetDeinterleaving() };
                    var o = (object[])_aoOriginal[b];
                    if (mode == "Off") { h.enabled = false; return; }
                    if (mode == "Game")
                    {
                        h.SetQuality((HorizonBasedAmbientOcclusion.HBAO.Quality)o[1]); h.SetResolution((HorizonBasedAmbientOcclusion.HBAO.Resolution)o[2]);
                        h.EnableTemporalFilter((bool)o[3]); h.EnableColorBleeding((bool)o[4]); h.SetBlurType((HorizonBasedAmbientOcclusion.HBAO.BlurType)o[5]);
                        h.SetPipelineStage((HorizonBasedAmbientOcclusion.HBAO.PipelineStage)o[6]); h.SetAoMaxDistance((float)o[7]); h.SetDeinterleaving((HorizonBasedAmbientOcclusion.HBAO.Deinterleaving)o[8]);
                        h.enabled = (bool)o[0]; return;
                    }
                    h.SetQuality(HorizonBasedAmbientOcclusion.HBAO.Quality.Lowest);
                    h.SetResolution(HorizonBasedAmbientOcclusion.HBAO.Resolution.Half);
                    h.SetDeinterleaving(HorizonBasedAmbientOcclusion.HBAO.Deinterleaving.Disabled);
                    h.EnableTemporalFilter(false);
                    h.EnableColorBleeding(false);
                    h.SetBlurType(HorizonBasedAmbientOcclusion.HBAO.BlurType.Narrow);
                    h.SetPipelineStage(HorizonBasedAmbientOcclusion.HBAO.PipelineStage.BeforeReflections);
                    h.SetAoMaxDistance(Mathf.Min((float)o[7] > 0 ? (float)o[7] : 150f, 60f));
                    h.enabled = (bool)o[0];
                    return;
                }
                if (b.GetType().Name == "Obscurance")
                {
                    var t = b.GetType();
                    var fDown = t.GetField("_downsampling", BindingFlags.Instance | BindingFlags.NonPublic);
                    var fCount = t.GetField("_sampleCount", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (!_aoOriginal.ContainsKey(b)) _aoOriginal[b] = new object[] { b.enabled, fDown?.GetValue(b), fCount?.GetValue(b) };
                    var o = (object[])_aoOriginal[b];
                    if (mode == "Off") { b.enabled = false; return; }
                    if (mode == "Game") { if (fDown != null) fDown.SetValue(b, o[1]); if (fCount != null) fCount.SetValue(b, o[2]); b.enabled = (bool)o[0]; return; }
                    // the player camera runs HBAO too: one AO is plenty in VR (each one is a full pass per eye)
                    var hbao = b.GetComponent<HorizonBasedAmbientOcclusion.HBAO>();
                    if (hbao != null && hbao.enabled) { b.enabled = false; return; }
                    if (fDown != null) fDown.SetValue(b, true);
                    if (fCount != null) fCount.SetValue(b, System.Enum.ToObject(fCount.FieldType, 1));   // Low
                    b.enabled = (bool)o[0];
                }
            }
            catch (System.Exception e) { VRLog.Warn("AO setup: " + e.Message); }
        }

        // effects the game switches on later (after the camera was processed) are caught by a check every second
        static Camera _breakerCam; static Behaviour[] _breakerComps;
        static void RecheckBreakers()
        {
            if (_breakerComps == null || _breakerCam == null || !Plugin.Cfg.VrPerformancePreset.Value) return;
            foreach (var b in _breakerComps)
            {
                if (b == null || !b.enabled) continue;
                var tn = b.GetType().Name;
                if (!ShouldDisableEffect(tn)) continue;
                b.enabled = false;
                if (!_aoOriginal.ContainsKey(b) && !_disabled.Contains(b)) _disabled.Add(b);
                VRLog.Info($"VR preset: '{tn}' switched on by the game on '{_breakerCam.name}', off again for VR");
            }
        }

        static bool ShouldDisableEffect(string typeName)
        {
            return (Plugin.Cfg.Reflections.Value == "Off" && Matches(typeName, SsrTypes)) ||
                   (Plugin.Cfg.DisableCameraFilters.Value &&
                    (Matches(typeName, StereoBreakers) || typeName.StartsWith("CameraFilterPack_Blur") ||
                     typeName.StartsWith("CameraFilterPack_Distortion")));
        }

        static bool Matches(string tn, string[] list)
        {
            foreach (var s in list) if (tn == s) return true;
            return false;
        }

        // ------------------------------------------------------------------ post-processing stack v1
        // The game's PostProcessingBehaviour profile can run temporal AA (its jittered history is shared by both eyes in
        // multi-pass stereo: smearing, and it re-jitters our per-eye projection), motion blur, depth of field, its own
        // SSR / AO (on top of HBAO), grain and chromatic aberration. VR keeps colour grading, bloom, eye adaptation,
        // fog, vignette and dithering, and swaps TAA for FXAA. Works on a private copy of the profile.
        static readonly Dictionary<UnityEngine.PostProcessing.PostProcessingBehaviour, UnityEngine.PostProcessing.PostProcessingProfile> _ppOriginal =
            new Dictionary<UnityEngine.PostProcessing.PostProcessingBehaviour, UnityEngine.PostProcessing.PostProcessingProfile>();

        static readonly Dictionary<UnityEngine.PostProcessing.PostProcessingBehaviour, UnityEngine.PostProcessing.PostProcessingProfile> _ppCopies =
            new Dictionary<UnityEngine.PostProcessing.PostProcessingBehaviour, UnityEngine.PostProcessing.PostProcessingProfile>();
        static readonly Dictionary<UnityEngine.PostProcessing.PostProcessingBehaviour, bool> _ppAaOn = new Dictionary<UnityEngine.PostProcessing.PostProcessingBehaviour, bool>();

        static void TrimPostProcessing(UnityEngine.PostProcessing.PostProcessingBehaviour pp)
        {
            if (pp == null || pp.profile == null || _ppOriginal.ContainsKey(pp)) return;
            try
            {
                var orig = pp.profile;
                var p = Object.Instantiate(orig);
                var off = new List<string>();
                void Off(UnityEngine.PostProcessing.PostProcessingModel m, string n) { if (m != null && m.enabled) { m.enabled = false; off.Add(n); } }
                Off(p.motionBlur, "motion blur"); Off(p.depthOfField, "depth of field"); Off(p.screenSpaceReflection, "SSR");
                Off(p.ambientOcclusion, "AO"); Off(p.grain, "grain"); Off(p.chromaticAberration, "chromatic aberration");
                if (p.antialiasing != null && p.antialiasing.enabled && p.antialiasing.settings.method == UnityEngine.PostProcessing.AntialiasingModel.Method.Taa)
                {
                    var st = p.antialiasing.settings; st.method = UnityEngine.PostProcessing.AntialiasingModel.Method.Fxaa; p.antialiasing.settings = st;
                    off.Add("TAA (-> FXAA)");
                }
                _ppOriginal[pp] = orig;
                _ppCopies[pp] = p; _ppAaOn[pp] = p.antialiasing != null && p.antialiasing.enabled;
                if (p.antialiasing != null && VRDlss.Active) p.antialiasing.enabled = false;
                _fxaaOff = VRDlss.Active;
                pp.profile = p;
                VRLog.Info($"Post-processing profile '{orig.name}' for VR: off = {(off.Count > 0 ? string.Join(", ", off) : "none")}; kept: " +
                           $"bloom={p.bloom.enabled} grading={p.colorGrading.enabled} eyeAdapt={p.eyeAdaptation.enabled} fog={p.fog.enabled} vignette={p.vignette.enabled} AA={(p.antialiasing.enabled ? p.antialiasing.settings.method.ToString() : "off")}");
            }
            catch (System.Exception e) { VRLog.Warn("post-processing trim: " + e.Message); }
        }

        static readonly Dictionary<Behaviour, object> _beautifyQuality = new Dictionary<Behaviour, object>();

        // switched off for VR while they were on: back on when VR stops
        static readonly List<(Behaviour b, MemberInfo m)> _beautifyOff = new List<(Behaviour, MemberInfo)>();

        static void TrimBeautify(Behaviour b)
        {
            var t = b.GetType();
            // Beautify's cheaper path (bloom/sharpen at lower cost); restored when VR stops
            var q = t.GetProperty("quality", BindingFlags.Instance | BindingFlags.Public);
            if (q != null && q.CanWrite && !_beautifyQuality.ContainsKey(b))
            {
                try { _beautifyQuality[b] = q.GetValue(b); q.SetValue(b, System.Enum.ToObject(q.PropertyType, 1)); } catch { }
            }
            foreach (var n in BeautifyOff)
            {
                var p = t.GetProperty(n, BindingFlags.Instance | BindingFlags.Public);
                if (p != null && p.PropertyType == typeof(bool) && p.CanWrite) { try { if ((bool)p.GetValue(b)) { p.SetValue(b, false); _beautifyOff.Add((b, p)); } } catch { } continue; }
                var f = t.GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null && f.FieldType == typeof(bool)) { try { if ((bool)f.GetValue(b)) { f.SetValue(b, false); _beautifyOff.Add((b, f)); } } catch { } }
            }
        }

        public static void RestoreAll()
        {
            foreach (var b in _disabled) if (b) b.enabled = true;   // only ones VR switched off while they were on
            _breakerCam = null; _breakerComps = null;
            // the game's own AO / volumetrics / reflections back, without touching the saved settings
            _restoring = true;
            try { RefreshAO(); } finally { _restoring = false; }
            _aoComponents.Clear();
            foreach (var kv in _ppOriginal) if (kv.Key != null) kv.Key.profile = kv.Value;
            _ppOriginal.Clear(); _ppCopies.Clear(); _ppAaOn.Clear(); _fxaaOff = false;
            foreach (var b in _gatedOff) if (b) b.enabled = true;
            _gatedOff.Clear(); _bloodHits.Clear(); _waterBlurs.Clear();
            foreach (var kv in _beautifyQuality)
                if (kv.Key != null) try { kv.Key.GetType().GetProperty("quality").SetValue(kv.Key, kv.Value); } catch { }
            _beautifyQuality.Clear();
            foreach (var (b, m) in _beautifyOff)
                if (b != null) try { if (m is PropertyInfo p) p.SetValue(b, true); else ((FieldInfo)m).SetValue(b, true); } catch { }
            _beautifyOff.Clear();
            if (_origCascades >= 0) QualitySettings.shadowCascades = _origCascades;
            _disabled.Clear(); _processed.Clear();
            RestoreTerrainBillboards();
            if (_origShadowDist >= 0) QualitySettings.shadowDistance = _origShadowDist;
            if (_origLodBias >= 0) QualitySettings.lodBias = _origLodBias;
            if (_origBasemap >= 0) QualitySettings.terrainBasemapDistance = _origBasemap;
            if (_origPixelLights >= 0) QualitySettings.pixelLightCount = _origPixelLights;
            _origBasemap = -1f; _origPixelLights = -1; _origShadowDist = _origLodBias = -1f; _origCascades = -1; _qualityLevel = -1;
            // the flat game's own frame pacing back
            if (_origVSync >= 0) { QualitySettings.vSyncCount = _origVSync; Application.targetFrameRate = _origFrameRate; }
            _origVSync = -1;
        }
        static float _origBasemap = -1f; static int _origPixelLights = -1;
    }
}
