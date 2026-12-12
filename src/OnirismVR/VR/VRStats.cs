using System.Diagnostics;
using System.IO;
using UnityEngine;

namespace OnirismVR.VR
{
    /// <summary>Frame timing log + optional eye image dumps (developer aids).</summary>
    public static class VRStats
    {
        static readonly Stopwatch _sw = Stopwatch.StartNew();
        static double _waitMs, _renderMs, _frameStart;
        static int _frames, _rendered;
        static float _logStart = -1f, _nextDump = float.MaxValue;
        static double _t0;
        // stutter diagnostics: frame-to-frame time (xrWaitFrame returns), frames that missed the runtime's display period,
        // main-thread time per frame (after the wait), garbage collections
        static double _lastFrame, _worstMs, _mainMs, _periodMs;
        static int _late, _gcBase = -1;

        public static void ForceDump() => _nextDump = 0f;

        // ---- where the main thread goes: Unity's top-level phases (game code, physics, animation, rendering) and the
        // mod's own PlayerLoop hooks (FrameStart includes the xrWaitFrame wait)
        static readonly System.Type[] _phaseTypes =
        {
            typeof(UnityEngine.PlayerLoop.EarlyUpdate), typeof(UnityEngine.PlayerLoop.FixedUpdate), typeof(UnityEngine.PlayerLoop.PreUpdate),
            typeof(UnityEngine.PlayerLoop.Update), typeof(UnityEngine.PlayerLoop.PreLateUpdate), typeof(UnityEngine.PlayerLoop.PostLateUpdate),
        };
        static readonly string[] _phaseNames = { "early", "physics", "preUpdate", "update", "lateUpdate", "postLate+render" };
        static readonly double[] _phaseMs = new double[6], _phaseT0 = new double[6];
        static readonly System.Collections.Generic.List<string> _hookNames = new System.Collections.Generic.List<string>();
        static readonly double[] _hookMs = new double[16], _hookT0 = new double[16];
        public static int PhaseIndex(System.Type t) => System.Array.IndexOf(_phaseTypes, t);
        public static void PhaseBegin(int i) => _phaseT0[i] = _sw.Elapsed.TotalMilliseconds;
        public static void PhaseEnd(int i) => _phaseMs[i] += _sw.Elapsed.TotalMilliseconds - _phaseT0[i];
        public static int HookIndex(string name) { int i = _hookNames.IndexOf(name); if (i < 0 && _hookNames.Count < 16) { _hookNames.Add(name); i = _hookNames.Count - 1; } return i; }
        public static void HookBegin(int i) { if (i >= 0) _hookT0[i] = _sw.Elapsed.TotalMilliseconds; }
        public static void HookEnd(int i) { if (i >= 0) _hookMs[i] += _sw.Elapsed.TotalMilliseconds - _hookT0[i]; }

        public static void BeginWait() => _t0 = _sw.Elapsed.TotalMilliseconds;
        public static void EndWait(long displayPeriodNs)
        {
            var now = _sw.Elapsed.TotalMilliseconds; _waitMs += now - _t0; _frames++;
            if (displayPeriodNs > 0) _periodMs = displayPeriodNs / 1e6;
            if (_lastFrame > 0)
            {
                double dt = now - _lastFrame;
                if (dt > _worstMs) _worstMs = dt;
                if (_periodMs > 0 && dt > _periodMs * 1.5) _late++;
            }
            _lastFrame = _frameStart = now;
        }
        public static void BeginRender() => _t0 = _sw.Elapsed.TotalMilliseconds;
        public static void EndRender(bool rendered)
        {
            double ms = _sw.Elapsed.TotalMilliseconds - _t0;
            _renderMs += ms; if (rendered) _rendered++;
        }

        public static void Tick(StereoRenderer stereo, VRUI ui)
        {
            _mainMs += _sw.Elapsed.TotalMilliseconds - _frameStart;
            float t = Time.realtimeSinceStartup;
            if (_logStart < 0f) _logStart = t;
            float span = t - _logStart;
            if (span >= 10f && _frames > 0)
            {
                int gcs = System.GC.CollectionCount(0);
                VRLog.Info($"VR stats: {_frames / span:F1} fps, {_rendered} stereo frames, avg XR wait and input {_waitMs / _frames:F2} ms, avg eye render (CPU) {_renderMs / Mathf.Max(1, _rendered):F2} ms, " +
                           $"main thread {_mainMs / _frames:F2} ms/frame, worst frame {_worstMs:F1} ms, {_late} late frames (> 1.5x {_periodMs:F1} ms), {(_gcBase >= 0 ? gcs - _gcBase : 0)} GCs");
                {
                    var sb = new System.Text.StringBuilder("VR stats: per frame:");
                    for (int i = 0; i < _phaseMs.Length; i++) { sb.Append($" {_phaseNames[i]} {_phaseMs[i] / _frames:F2}"); _phaseMs[i] = 0; }
                    sb.Append(" ms | mod hooks:");
                    for (int i = 0; i < _hookNames.Count; i++) { sb.Append($" {_hookNames[i]} {_hookMs[i] / _frames:F2}"); _hookMs[i] = 0; }
                    VRLog.Info(sb.Append(" ms").ToString());
                }
                var tm = XR.Native.TimingRead();
                if (!double.IsNaN(tm.gpu)) VRLog.Info($"VR stats: rendering on the GPU {tm.gpu:F2} ms/frame (worst {tm.gpuMax:F1}), render thread {tm.rt:F2} ms/frame");
                _frames = _rendered = _late = 0; _waitMs = _renderMs = _mainMs = _worstMs = 0; _logStart = t; _gcBase = gcs;
            }
            if ((Plugin.Cfg.DebugDumpEyes.Value || _nextDump == 0f) && t >= _nextDump && stereo.Eyes[0] != null)
            {
                _nextDump = Plugin.Cfg.DebugDumpEyes.Value ? t + 30f : float.MaxValue;
                var dir = Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug");
                Directory.CreateDirectory(dir);
                Dump(stereo.Eyes[0], Path.Combine(dir, $"eyeL_{(int)t:D5}.png"));
                Dump(stereo.Eyes[1], Path.Combine(dir, $"eyeR_{(int)t:D5}.png"));
                if (ui.Texture != null) Dump(ui.Texture, Path.Combine(dir, $"ui_{(int)t:D5}.png"));
            }
        }

        /// <summary>Renders Carol from an outside viewpoint (front-right) to check body/arm/weapon poses.</summary>
        static readonly System.Collections.Generic.Queue<float> _pending3p = new System.Collections.Generic.Queue<float>();
        public static bool PendingThirdPerson => _pending3p.Count > 0;

        /// <summary>Queued: rendered at the end of a frame in which the head was not collapsed.</summary>
        public static string QueueThirdPerson(float yawOffset) { _pending3p.Enqueue(yawOffset); return "queued"; }

        public static void RenderPendingThirdPerson()
        {
            while (_pending3p.Count > 0) { var y = _pending3p.Dequeue(); VRLog.Info($"3p({y}) -> {DumpThirdPerson(y)}"); }
            while (_pendingHand.Count > 0) { var h = _pendingHand.Dequeue(); VRLog.Info($"handshot({h.hand},{h.view}) -> {HandShot(h.hand, h.view)}"); }
        }

        static readonly System.Collections.Generic.Queue<(int hand, string view)> _pendingHand = new System.Collections.Generic.Queue<(int, string)>();
        /// <summary>Dev: close-up of a hand as posed this frame: "eye" from the headset, "out"/"in"/"top" from around it.</summary>
        public static string QueueHandShot(int hand, string view) { _pendingHand.Enqueue((hand, view)); return "queued"; }

        static string HandShot(int hand, string view)
        {
            var m = VRManager.Instance; var palm = Game.VRBody.PalmBone(hand); var p = Game.VRGameplay.Player;
            if (m == null || palm == null || p == null) return "no hand";
            float s = m.Rig.Scale;
            Vector3 eye = m.Rig.ToWorldPoint(m.Rig.HeadLocal.position), t = palm.position;
            Vector3 lat = p.transform.right * (hand == 0 ? -1f : 1f);
            if (view == "out") eye = t + lat * 0.3f * s + Vector3.up * 0.05f * s;
            else if (view == "in") eye = t - lat * 0.3f * s + Vector3.up * 0.05f * s;
            else if (view == "top") eye = t + Vector3.up * 0.35f * s + p.transform.forward * 0.01f * s;
            else if (view == "near") eye = t + (eye - t).normalized * 0.16f * s;   // your view, from just in front of your face
            else if (view == "back" || view == "palm" || view == "end")
            {
                // only the hands and what they hold: hair, head and clothes hid most of these close-ups
                var off = new System.Collections.Generic.List<Renderer>();
                var inv = Game.VRGameplay.Inv;
                foreach (var r in p.GetComponentsInChildren<Renderer>(false))
                {
                    if (!r.enabled || r.forceRenderingOff || r.name == "Crl_Newhands") continue;
                    if (inv != null && ((inv.activeWeapon != null && r.transform.IsChildOf(inv.activeWeapon.transform)) || (inv.pickedMelee != null && r.transform.IsChildOf(inv.pickedMelee.transform)))) continue;
                    r.forceRenderingOff = true; off.Add(r);
                }
                try
                {
                    // camera fixed in the palm frame, mirrored for the left hand: a correct mirror grip renders as the flipped image
                    float zs = hand == 0 ? -1f : 1f;
                    Vector3 c = view == "back" ? new Vector3(-0.03f, 0.2f, 0f) : view == "palm" ? new Vector3(-0.03f, -0.2f, 0f) : new Vector3(-0.03f, 0f, -0.2f * zs);
                    return DumpLookAt(palm.TransformPoint(c), palm.TransformPoint(new Vector3(-0.03f, 0f, 0f)), 50f, $"hand{hand}_{view}_{_handN++}",
                                      palm.TransformDirection(view == "end" ? Vector3.down : Vector3.left), 0.3f);
                }
                finally { foreach (var r in off) r.forceRenderingOff = false; }
            }
            else if (view == "front") eye = t + p.transform.forward * 0.3f * s - Vector3.up * 0.08f * s;
            else if (view == "below") eye = t - Vector3.up * 0.3f * s + p.transform.forward * 0.06f * s;
            return DumpLookAt(eye, t, 30f, $"hand{hand}_{view}_{_handN++}");
        }
        static int _handN;

        public static string DumpThirdPerson(float yawOffset = 35f)
        {
            var p = Game.VRGameplay.Player; if (p == null) return "no player";
            var go = new GameObject("OnirismVR_DebugCam");
            var cam = go.AddComponent<Camera>();
            cam.enabled = false; cam.fieldOfView = 50f; cam.nearClipPlane = 0.05f;
            var pt = p.transform; float s = pt.lossyScale.y;
            Vector3 chest = pt.position + Vector3.up * 0.55f * s;
            Vector3 dir = Quaternion.Euler(0, yawOffset, 0) * pt.forward;
            go.transform.position = chest + dir * 1.6f * s + Vector3.up * 0.25f * s;
            go.transform.LookAt(chest);
            var rt = RenderTexture.GetTemporary(800, 800, 24, RenderTextureFormat.ARGB32);
            // Sky objects (AzureSky moon etc.) are placed around the main camera; hide them for the outside view.
            var hidden = new System.Collections.Generic.List<Renderer>();
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                var n = r.name.ToLowerInvariant();
                if (r.enabled && (n.Contains("moon") || n.Contains("sun") || n.Contains("sky"))) { r.enabled = false; hidden.Add(r); }
            }
            cam.targetTexture = rt; cam.Render();
            foreach (var r in hidden) r.enabled = true;
            var dir2 = Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug");
            Directory.CreateDirectory(dir2);
            var file = Path.Combine(dir2, $"third_{(int)Time.realtimeSinceStartup:D5}_{(int)yawOffset}.png");
            Dump(rt, file);
            cam.targetTexture = null; RenderTexture.ReleaseTemporary(rt); Object.Destroy(go);
            return file;
        }

        /// <summary>Dev aid: what the eye sees looking straight at <paramref name="target"/> (narrow FOV, 800 px).</summary>
        public static string DumpLookAt(Vector3 eye, Vector3 target, float fov, string name, Vector3? up = null, float nearFrac = 0.55f)
        {
            var go = new GameObject("OnirismVR_DebugCam2");
            var cam = go.AddComponent<Camera>();
            cam.enabled = false; cam.fieldOfView = fov; cam.nearClipPlane = Mathf.Max(0.005f, Vector3.Distance(eye, target) * nearFrac);
            go.transform.position = eye; go.transform.LookAt(target, up ?? Vector3.up);
            var rt = RenderTexture.GetTemporary(800, 800, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt; cam.Render();
            var dir2 = Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug"); Directory.CreateDirectory(dir2);
            var file = Path.Combine(dir2, name + ".png");
            Dump(rt, file);
            cam.targetTexture = null; RenderTexture.ReleaseTemporary(rt); Object.Destroy(go);
            return file;
        }

        internal static void Dump(RenderTexture rt, string path)
        {
            var prev = RenderTexture.active;
            var tmp = RenderTexture.GetTemporary(rt.width, rt.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(rt, tmp);
            RenderTexture.active = tmp;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(tmp);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.Destroy(tex);
            VRLog.Info("Dumped " + path);
        }
    }
}
