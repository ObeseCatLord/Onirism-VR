using System;
using OnirismVR.XR;
using UnityEngine;

namespace OnirismVR.VR
{
    /// <summary>
    /// Renders the game's own camera once per eye into eye textures, reusing all of its components
    /// (post effects, command buffers, the game's render callbacks). The camera's automatic render is
    /// suppressed for the frame so the scene is drawn exactly twice.
    /// </summary>
    public class StereoRenderer
    {
        public readonly RenderTexture[] Eyes = new RenderTexture[2];       // what the camera renders into (may be MSAA)
        readonly RenderTexture[] _submit = new RenderTexture[2];           // flipped/resolved copies handed to OpenXR
        public readonly IntPtr[] EyePtr = new IntPtr[2];
        public bool EyesBottomUp;           // submitted as rendered, flipped by the compositor
        public bool FlipCopy;               // submitted as rendered, flipped by the native copy into the swapchain
        public Camera Target;               // camera rendered this frame
        public bool RenderedThisFrame;

        Camera _suppressed;
        bool _suppressedWasEnabled;

        /// <summary>Developer aid: force a (left-eye) field of view to reproduce wide asymmetric headsets in the simulator.</summary>
        public static XrFovf? DebugFov;
        public static bool DebugNoFovSync;

        public Color Fade;                  // full-view fade drawn over each eye (alpha = strength)
        Material _fadeMat;

        public event Action<Camera, int> BeforeEyeRender;  // (camera, eye)

        // dev probe ("eyecost"): main-thread time of the eye renders, optionally without any scene objects
        public static bool ProbeNoShadows, ProbeEmpty;
        public static double ProbeMs; public static int ProbeRenders;
        static readonly System.Diagnostics.Stopwatch _probeSw = new System.Diagnostics.Stopwatch();
        static void TimedRender(Camera cam)
        {
            int mask = cam.cullingMask;
            if (ProbeEmpty) cam.cullingMask = 0;
            _probeSw.Restart(); cam.Render(); _probeSw.Stop();
            ProbeMs += _probeSw.Elapsed.TotalMilliseconds; ProbeRenders++;
            if (ProbeEmpty) cam.cullingMask = mask;
        }
        public event Action<Camera> AfterEyesRendered;

        /// <param name="sw">submitted (swapchain) size when it differs from the render size: dev measurements only</param>
        /// <param name="flipInLayer">the runtime flips bottom-up images itself (XR_FB_composition_layer_image_layout): the eye
        /// images are handed over as rendered, without a flip copy (two full-resolution blits and two targets saved)</param>
        /// <param name="flipCopy">otherwise the eye images are flipped while being copied into the headset's images (one native
        /// draw per eye instead of a flip blit into an extra texture plus a copy)</param>
        public void Create(int w, int h, RenderTextureFormat fmt, int sw = 0, int sh = 0, bool flipInLayer = false, bool flipCopy = false)
        {
            if (sw <= 0 || sh <= 0) { sw = w; sh = h; }
            bool direct = Plugin.Cfg.FlipVertical.Value && sw == w && sh == h && Plugin.Cfg.Msaa.Value <= 1;
            EyesBottomUp = flipInLayer && direct;
            FlipCopy = !EyesBottomUp && flipCopy && direct;
            _fmt = fmt;
            for (int i = 0; i < 2; i++)
            {
                var rt = new RenderTexture(w, h, 24, fmt, RenderTextureReadWrite.sRGB)
                {
                    name = "OnirismVR_Eye" + i,
                    antiAliasing = Mathf.Max(1, Plugin.Cfg.Msaa.Value),
                    useMipMap = false, autoGenerateMips = false,
                    enableRandomWrite = Plugin.Cfg.Msaa.Value <= 1,   // DLSS writes its output straight into the eye image (UAV)
                };
                rt.Create();
                Eyes[i] = rt;
                if (!EyesBottomUp && !FlipCopy && (Plugin.Cfg.FlipVertical.Value || sw != w || sh != h))
                {
                    _submit[i] = new RenderTexture(sw, sh, 0, fmt, RenderTextureReadWrite.sRGB) { name = "OnirismVR_Submit" + i, useMipMap = false };
                    _submit[i].Create();
                    EyePtr[i] = _submit[i].GetNativeTexturePtr();
                }
                else EyePtr[i] = rt.GetNativeTexturePtr();
            }
            VRLog.Info($"Eye buffers {w}x{h} {fmt} msaa={Eyes[0].antiAliasing}" + (sw != w || sh != h ? $", submitted at {sw}x{sh}" : "") +
                       (EyesBottomUp ? ", flipped by the compositor (no flip copy)" : FlipCopy ? ", flipped while copied into the headset's images" : _submit[0] != null ? ", flip copy" : ""));
        }

        RenderTextureFormat _fmt;

        /// <summary>VR stopped: the eye images and the quad-view targets are freed (a new session creates them again).</summary>
        public void Release()
        {
            for (int i = 0; i < 2; i++)
            {
                foreach (var rt in new[] { Eyes[i], _submit[i], _per[i], _ins[i] }) if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
                Eyes[i] = _submit[i] = _per[i] = _ins[i] = null;
                EyePtr[i] = IntPtr.Zero;
            }
            RenderedThisFrame = false; FlipCopy = EyesBottomUp = false;
        }

        /// <summary>The flip copy failed on the render thread: back to a flip blit into submit textures.</summary>
        public void FallBackToFlipBlit()
        {
            if (!FlipCopy) return;
            FlipCopy = false;
            for (int i = 0; i < 2; i++)
            {
                _submit[i] = new RenderTexture(Eyes[i].width, Eyes[i].height, 0, _fmt, RenderTextureReadWrite.sRGB) { name = "OnirismVR_Submit" + i, useMipMap = false };
                _submit[i].Create();
                EyePtr[i] = _submit[i].GetNativeTexturePtr();
            }
            VRLog.Warn("Eye images: flip copy unavailable, using a flip blit");
        }

        /// <summary>Called just before Unity's FinishFrameRendering. Renders both eyes with the given camera.</summary>
        public void RenderEyes(Camera cam, VRRig rig, XrRuntime xr)
        {
            RenderedThisFrame = false;
            Target = cam;
            if (cam == null || !xr.ViewsValid || xr.FrameState.shouldRender == 0) return;

            var t = cam.transform;
            t.GetPositionAndRotation(out var savedPos, out var savedRot);
            var savedTarget = cam.targetTexture;
            var savedRect = cam.rect;
            float savedNear = cam.nearClipPlane;
            float savedFov = cam.fieldOfView;
            float near = Mathf.Max(0.01f, Plugin.Cfg.NearClip.Value * rig.Scale);
            float far = cam.farClipPlane;
            var fovMode = FoveationMode(xr);
            bool foveated = fovMode == Foveation.EyeTracked || fovMode == Foveation.Fixed;   // quad views
            if (fovMode != Foveation.DensityMask) VRDensityMask.Remove();
            VRDlss.SetQuadViews(foveated);
            // the sun's shadow map is rendered once (first eye) and reused by the second eye when both eyes fit the same
            // cascades: same projection (symmetric frustum) and the camera kept at the first eye, the second eye's view
            // given as a view matrix (Unity fits the cascades to the camera's transform)
            var fov0 = EyeFov(xr, 0); var fov1 = EyeFov(xr, 1);
            // not with quad views: sharing per pair worked but measured +0.18 ms GPU there (this game's shadow maps are cheap)
            bool share = !foveated && Plugin.Cfg.ShareShadows.Value && !ShadowShare.DevOff && ShadowShare.Ready(cam) && SameFov(fov0, fov1);
            Pose pose1 = default;
            Pose pose0 = default;
            try
            {
                cam.rect = new Rect(0, 0, 1, 1);
                cam.nearClipPlane = near;
                if (foveated)
                {
                    for (int eye = 0; eye < 2; eye++)
                        _poses[eye] = rig.ToWorld(new Pose(XrRuntime.ToUnity(xr.Views[eye].pose.position) + Vector3.up * rig.FloorOffset, XrRuntime.ToUnity(xr.Views[eye].pose.orientation)));
                    _fovs[0] = fov0; _fovs[1] = fov1;
                    RenderQuadViews(cam, _poses, _fovs, near, far, xr, share);
                }
                else for (int eye = 0; eye < 2; eye++)
                {
                    var view = xr.Views[eye];
                    view.fov = eye == 0 ? fov0 : fov1;
                    var pose = rig.ToWorld(new Pose(XrRuntime.ToUnity(view.pose.position) + Vector3.up * rig.FloorOffset, XrRuntime.ToUnity(view.pose.orientation)));
                    if (eye == 0) pose0 = pose; else pose1 = pose;
                    BeforeEyeRender?.Invoke(cam, eye);
                    if (share && eye == 1)
                    {
                        // camera stays at the first eye (same cascades); this eye's view by matrix
                        t.SetPositionAndRotation(pose0.position, pose0.rotation);
                        cam.worldToCameraMatrix = ViewMatrix(pose);
                    }
                    else t.SetPositionAndRotation(pose.position, pose.rotation);
                    SetFrustum(cam, view.fov, near, far);
                    bool dlss = VRDlss.Active;
                    cam.targetTexture = dlss ? VRDlss.ColorTarget(eye, Eyes[eye]) : Eyes[eye];   // DLSS / FSR: input size, jittered
                    if (dlss) VRDlss.BeforeRender(cam, eye);
                    bool masked = fovMode == Foveation.DensityMask && VRDensityMask.BeforeRender(cam, view.fov, GazeTangent(xr, eye, out _));
                    if (share) ShadowShare.Begin(eye, cam);
                    try { TimedRender(cam); }
                    finally { if (share) ShadowShare.End(eye); }
                    if (masked) VRDensityMask.AfterRender(eye, cam.targetTexture);
                    if (dlss) VRDlss.AfterRender(cam, eye, Eyes[eye]);
                    if (share && eye == 1) cam.ResetWorldToCameraMatrix();
                    DrawFade(Eyes[eye]);
                }
                if (ShareTestPending && share && !foveated && !VRDlss.Active) { ShareTestPending = false; ShareTest(cam, pose0, pose1, fov1, near, far); }
                RenderedThisFrame = true;
                if (_submit[0] != null)
                    for (int eye = 0; eye < 2; eye++) FlipBlit(Eyes[eye], _submit[eye]);
            }
            catch (Exception e) { VRManager.ReportError("eye render", e); }
            finally
            {
                cam.ResetWorldToCameraMatrix();
                cam.fieldOfView = savedFov;
                cam.ResetAspect();
                cam.ResetProjectionMatrix();
                cam.targetTexture = savedTarget;
                cam.rect = savedRect;
                cam.nearClipPlane = savedNear;
                // In player mode the saved pose already is the HMD pose (VRGameplay.DriveGameCamera); in camera
                // mode we must not disturb the game's camera or the rig would chase its own tail.
                t.SetPositionAndRotation(savedPos, savedRot);
            }
            if (VRDlss.Active) VRDlss.EndOfFrame(cam);
            AfterEyesRendered?.Invoke(cam);

            // Suppress the automatic render of this camera for the rest of the frame.
            _suppressed = cam;
            _suppressedWasEnabled = cam.enabled;
            cam.enabled = false;
        }

        /// <summary>Dev aid ("sharetest"): the second eye rendered three ways in the same frame. A: camera at that eye
        /// with its own shadow map (no sharing); B: camera at the first eye, view by matrix, own shadow map; C: as B with
        /// the first eye's shadow map. A-B shows what the camera position alone changes, B-C whether the shared map fits.</summary>
        public static bool ShareTestPending;
        void ShareTest(Camera cam, Pose pose0, Pose pose1, XrFovf fov, float near, float far)
        {
            var t = cam.transform; var e = Eyes[1];
            RenderTexture Rt() => RenderTexture.GetTemporary(e.width, e.height, 24, RenderTextureFormat.ARGB32);
            RenderTexture a = Rt(), b = Rt(), c = Rt();
            BeforeEyeRender?.Invoke(cam, 1);
            t.SetPositionAndRotation(pose1.position, pose1.rotation); cam.ResetWorldToCameraMatrix(); SetFrustum(cam, fov, near, far);
            cam.targetTexture = a; cam.Render();
            t.SetPositionAndRotation(pose0.position, pose0.rotation); cam.worldToCameraMatrix = ViewMatrix(pose1);
            cam.targetTexture = b; cam.Render();
            ShadowShare.Begin(1, cam); cam.targetTexture = c;
            try { cam.Render(); } finally { ShadowShare.End(1); }
            cam.ResetWorldToCameraMatrix();
            var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug"); System.IO.Directory.CreateDirectory(dir);
            VRStats.Dump(a, System.IO.Path.Combine(dir, "share_A.png")); VRStats.Dump(b, System.IO.Path.Combine(dir, "share_B.png")); VRStats.Dump(c, System.IO.Path.Combine(dir, "share_C.png"));
            VRLog.Info($"sharetest: A-B (camera position only) {Diff(a, b)}; B-C (shared shadow map) {Diff(b, c)}; C vs eye {Diff(c, e)}; {ShadowShare.Describe()}");
            RenderTexture.ReleaseTemporary(a); RenderTexture.ReleaseTemporary(b); RenderTexture.ReleaseTemporary(c);
        }

        public static string Diff(RenderTexture x, RenderTexture y)
        {
            var rx = UnityEngine.Rendering.AsyncGPUReadback.Request(x, 0, TextureFormat.RGBA32); var ry = UnityEngine.Rendering.AsyncGPUReadback.Request(y, 0, TextureFormat.RGBA32);
            rx.WaitForCompletion(); ry.WaitForCompletion();
            if (rx.hasError || ry.hasError) return "readback failed";
            var dx = rx.GetData<byte>(); var dy = ry.GetData<byte>();
            double sum = 0; int max = 0, over = 0, n = Math.Min(dx.Length, dy.Length) / 4;
            for (int i = 0; i < n; i++)
            {
                int d = Math.Abs(dx[i * 4] - dy[i * 4]) + Math.Abs(dx[i * 4 + 1] - dy[i * 4 + 1]) + Math.Abs(dx[i * 4 + 2] - dy[i * 4 + 2]);
                sum += d; if (d > max) max = d; if (d > 24) over++;
            }
            return $"mean {sum / Math.Max(1, n) / 3:F2}/255, max {max / 3}, {over * 100f / Math.Max(1, n):F2}% px off by >8";
        }

        XrFovf EyeFov(XrRuntime xr, int eye)
        {
            var fov = xr.Views[eye].fov;
            if (DebugFov.HasValue)
            {
                var f = DebugFov.Value; fov = eye == 0 ? f : new XrFovf { angleLeft = -f.angleRight, angleRight = -f.angleLeft, angleUp = f.angleUp, angleDown = f.angleDown };
                if (Plugin.Cfg.SymmetricProjection.Value) fov = XrRuntime.Symmetric(fov);
            }
            return fov;
        }
        static bool SameFov(XrFovf a, XrFovf b) =>
            Mathf.Abs(a.angleLeft - b.angleLeft) + Mathf.Abs(a.angleRight - b.angleRight) + Mathf.Abs(a.angleUp - b.angleUp) + Mathf.Abs(a.angleDown - b.angleDown) < 1e-5f;

        /// <summary>Unity's world-to-camera matrix for an eye pose (camera space looks down -Z).</summary>
        public static Matrix4x4 ViewMatrix(Pose p) => Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(p.position, p.rotation, Vector3.one).inverse;

        /// <summary>
        /// Image effects (fog, volumetrics, Beautify, sky scattering...) rebuild view rays from fieldOfView/aspect rather
        /// than the projection matrix: give them the frustum actually rendered (centred when SymmetricProjection is on,
        /// which makes them exact), else only a box in the middle of the view matches the real projection.
        /// </summary>
        static void SetFrustum(Camera cam, XrFovf fov, float near, float far)
        {
            float tl = Mathf.Tan(fov.angleLeft), tr = Mathf.Tan(fov.angleRight);
            float tu = Mathf.Tan(fov.angleUp), td = Mathf.Tan(fov.angleDown);
            float halfV = Mathf.Max(Mathf.Abs(tu), Mathf.Abs(td)), halfH = Mathf.Max(Mathf.Abs(tl), Mathf.Abs(tr));
            if (!DebugNoFovSync)
            {
                cam.fieldOfView = 2f * Mathf.Atan(halfV) * Mathf.Rad2Deg;
                cam.aspect = halfH / Mathf.Max(halfV, 1e-4f);
            }
            cam.projectionMatrix = XrRuntime.Projection(fov, near, far);
        }

        // ================================================================ foveated rendering
        // Steam Frame's native foveation (XR_FB_foveation + XR_META_foveation_eye_tracked) works through Vulkan
        // fragment density maps, which a D3D11 game can't use. Instead each eye is drawn twice: the whole view at
        // reduced resolution, and a full-resolution inset aimed where you look (gaze from XR_EXT_eye_gaze_interaction,
        // the eye-tracking extension Valve documents for Steam Frame; screen centre without an eye tracker). The inset
        // camera is turned toward the gaze with a centred frustum, so every image effect stays exact in it too, and it is
        // composited back with a perspective-correct, feathered quad.

        public enum Foveation { Off, EyeTracked, Fixed, DensityMask }
        public static Vector2? DebugGaze;            // dev aid: gaze as view-space tangents
        public Vector2 GazeTan;                      // last inset centre (tangents), for diagnostics
        public bool GazeFromEyes;
        readonly RenderTexture[] _per = new RenderTexture[2], _ins = new RenderTexture[2];
        Material _compMat, _alphaMat;

        public static Foveation FoveationMode(XrRuntime xr)
        {
            switch (Plugin.Cfg.FoveatedRendering.Value)
            {
                // quad views where an eye tracker can aim the inset (e.g. Steam Frame), else the upscaler alone
                case "Auto": return xr != null && xr.EyeTrackingSupported ? Foveation.EyeTracked : Foveation.Off;
                case "EyeTracked": return Foveation.EyeTracked;
                case "Fixed": return Foveation.Fixed;
                case "DensityMask": return Foveation.DensityMask;
                default: return Foveation.Off;
            }
        }

        RenderTexture Ensure(ref RenderTexture rt, int w, int h)
        {
            w = Mathf.Max(16, w); h = Mathf.Max(16, h);
            if (rt != null && rt.width == w && rt.height == h) return rt;
            if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
            var e = Eyes[0];
            rt = new RenderTexture(w, h, 24, e.format, RenderTextureReadWrite.sRGB) { name = "OnirismVR_Fov", antiAliasing = Mathf.Max(1, Plugin.Cfg.Msaa.Value), useMipMap = false };
            rt.Create();
            return rt;
        }

        /// <summary>Where you look, as tangents in this eye's view (the centre without an eye tracker).</summary>
        public static Vector2 GazeTangent(XrRuntime xr, int eye, out bool fromEyes)
        {
            fromEyes = false;
            if (DebugGaze.HasValue) return DebugGaze.Value;
            if (!xr.GazeValid) return Vector2.zero;
            var eyeRot = XrRuntime.ToUnity(xr.Views[eye].pose.orientation);
            var d = Quaternion.Inverse(eyeRot) * (xr.Gaze.rotation * Vector3.forward);
            if (d.z <= 0.2f) return Vector2.zero;
            fromEyes = true;
            return new Vector2(d.x / d.z, d.y / d.z);
        }

        readonly Pose[] _poses = new Pose[2]; readonly XrFovf[] _fovs = new XrFovf[2];
        readonly Quaternion[] _insetLocal = new Quaternion[2];
        readonly float[] _insetA = new float[2];

        /// <summary>
        /// Quad views: per eye the whole view at low resolution plus a full-resolution inset where you look. Both
        /// peripheries are drawn first, then both insets: each pair has one frustum, so the sun's shadow map can be shared
        /// per pair like the two eyes do without foveation (camera kept at the left view, the right one given by matrix).
        /// </summary>
        void RenderQuadViews(Camera cam, Pose[] poses, XrFovf[] fovs, float near, float far, XrRuntime xr, bool share)
        {
            var t = cam.transform;
            float a = Mathf.Tan(Mathf.Clamp(Plugin.Cfg.FoveationInsetDegrees.Value, 10f, 45f) * Mathf.Deg2Rad);   // inset half-size (tangent)
            float ang = Mathf.Atan(a);
            var insetFov = new XrFovf { angleLeft = -ang, angleRight = ang, angleUp = ang, angleDown = -ang };
            // Both eyes share camera effects, even on headsets with asymmetric frusta.
            int iw = 1, ih = 1;
            for (int eye = 0; eye < 2; eye++)
            {
                var f = fovs[eye];
                iw = Mathf.Max(iw, Mathf.RoundToInt(2f * a * Eyes[eye].width / (Mathf.Tan(f.angleRight) - Mathf.Tan(f.angleLeft))));
                ih = Mathf.Max(ih, Mathf.RoundToInt(2f * a * Eyes[eye].height / (Mathf.Tan(f.angleUp) - Mathf.Tan(f.angleDown))));
            }
            for (int eye = 0; eye < 2; eye++)
            {
                var fov = fovs[eye];
                float tl = Mathf.Tan(fov.angleLeft), tr = Mathf.Tan(fov.angleRight), tu = Mathf.Tan(fov.angleUp), td = Mathf.Tan(fov.angleDown);
                // the periphery is drawn at the inset's size (its resolution follows from the inset's): the game's effects
                // keep buffers sized to the camera's target, and two sizes alternating every render made them re-create those
                // each time until the GPU ran out of memory (measured: 180-380 ms frames at Beyond resolution)
                Ensure(ref _per[eye], iw, ih);
                Ensure(ref _ins[eye], iw, ih);
                bool fromEyes = false;
                var g = FoveationMode(xr) == Foveation.EyeTracked ? GazeTangent(xr, eye, out fromEyes) : DebugGaze ?? Vector2.zero;
                if (eye == 0) GazeFromEyes = fromEyes;
                float gx = Mathf.Clamp(g.x, tl + a * 0.5f, tr - a * 0.5f), gy = Mathf.Clamp(g.y, td + a * 0.5f, tu - a * 0.5f);
                if (eye == 0) GazeTan = new Vector2(gx, gy);
                // the inset camera is turned toward the gaze with a centred frustum, so every image effect stays exact in it
                _insetLocal[eye] = Quaternion.LookRotation(new Vector3(gx, gy, 1f).normalized, Vector3.up);
                _insetA[eye] = a;
            }

            for (int pass = 0; pass < 2; pass++)
            {
                Pose first = default;
                for (int eye = 0; eye < 2; eye++)
                {
                    if (pass == 0) BeforeEyeRender?.Invoke(cam, eye);
                    var view = new Pose(poses[eye].position, pass == 0 ? poses[eye].rotation : poses[eye].rotation * _insetLocal[eye]);
                    if (share && eye == 1)
                    {
                        // camera stays at the left view of this pair (same cascades); this one's view by matrix
                        t.SetPositionAndRotation(first.position, first.rotation);
                        cam.worldToCameraMatrix = ViewMatrix(view);
                    }
                    else { t.SetPositionAndRotation(view.position, view.rotation); first = view; }
                    SetFrustum(cam, pass == 0 ? fovs[eye] : insetFov, near, far);   // with sharing both eyes' are the same
                    cam.targetTexture = pass == 0 ? _per[eye] : _ins[eye];
                    if (share) ShadowShare.Begin(eye, cam);
                    try { TimedRender(cam); }
                    finally { if (share) ShadowShare.End(eye); }
                    if (share && eye == 1) cam.ResetWorldToCameraMatrix();
                    if (pass == 1) ForceOpaqueAlpha(_ins[eye]);
                }
            }

            // composite: periphery stretched over the eye, inset projected where it belongs with soft edges
            var prev = RenderTexture.active;
            for (int eye = 0; eye < 2; eye++)
            {
                Graphics.Blit(_per[eye], Eyes[eye]);
                RenderTexture.active = Eyes[eye];
                GL.Clear(true, false, Color.clear);
                DrawInset(_ins[eye], XrRuntime.Projection(fovs[eye], near, far), _insetLocal[eye], _insetA[eye]);
                DrawFade(Eyes[eye]);
            }
            RenderTexture.active = prev;
            t.SetPositionAndRotation(poses[0].position, poses[0].rotation);
        }

        /// <summary>Scene renders may leave arbitrary alpha; the composite blends with alpha, so force it to 1 (additive 0,0,0,1).</summary>
        void ForceOpaqueAlpha(RenderTexture rt)
        {
            if (_alphaMat == null)
            {
                _alphaMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                _alphaMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                _alphaMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
                _alphaMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                _alphaMat.SetInt("_ZWrite", 0);
                _alphaMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            }
            var prev = RenderTexture.active; RenderTexture.active = rt;
            GL.PushMatrix(); GL.LoadOrtho(); _alphaMat.SetPass(0);
            GL.Begin(GL.QUADS); GL.Color(new Color(0, 0, 0, 1));
            GL.Vertex3(0, 0, 0); GL.Vertex3(0, 1, 0); GL.Vertex3(1, 1, 0); GL.Vertex3(1, 0, 0);
            GL.End(); GL.PopMatrix();
            RenderTexture.active = prev;
        }

        void DrawInset(RenderTexture ins, Matrix4x4 eyeProj, Quaternion insetLocal, float a)
        {
            if (_compMat == null) _compMat = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave };
            _compMat.mainTexture = ins;
            GL.PushMatrix();
            GL.LoadProjectionMatrix(GL.GetGPUProjectionMatrix(eyeProj, false));   // same orientation convention as Graphics.Blit
            GL.modelview = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.Rotate(insetLocal);   // camera space looks down -Z
            _compMat.SetPass(0);
            const int N = 8; const float Feather = 0.14f;
            GL.Begin(GL.QUADS);
            for (int i = 0; i < N - 1; i++)
                for (int j = 0; j < N - 1; j++)
                {
                    Vtx(i, j, N, a, Feather); Vtx(i, j + 1, N, a, Feather); Vtx(i + 1, j + 1, N, a, Feather); Vtx(i + 1, j, N, a, Feather);
                }
            GL.End();
            GL.PopMatrix();
        }

        static void Vtx(int i, int j, int n, float a, float feather)
        {
            float u = i / (float)(n - 1), v = j / (float)(n - 1);
            float edge = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v));
            GL.Color(new Color(1, 1, 1, Mathf.Clamp01(edge / feather)));
            GL.TexCoord2(u, v);
            GL.Vertex3((2f * u - 1f) * a, (2f * v - 1f) * a, 1f);
        }

        Camera _suppressed2; bool _suppressed2Enabled;

        /// <summary>Projected-screen mode: render the game camera flat (its normal FOV, 16:9) into <paramref name="rt"/>.
        /// Its automatic render is suppressed for the frame.</summary>
        public void RenderToTexture(Camera cam, RenderTexture rt)
        {
            VRDensityMask.Remove();
            if (cam == null)
            {
                var prev = RenderTexture.active; RenderTexture.active = rt; GL.Clear(true, true, Color.black); RenderTexture.active = prev;
                return;
            }
            var savedTarget = cam.targetTexture; var savedRect = cam.rect; int savedMask = cam.cullingMask;
            try
            {
                cam.targetTexture = rt; cam.rect = new Rect(0, 0, 1, 1);
                cam.cullingMask &= ~(1 << VRManager.VRLayer);   // the laser belongs to your eyes, not the screen image
                cam.ResetProjectionMatrix(); cam.ResetAspect();
                cam.Render();
            }
            catch (Exception e) { VRLog.Error("Screen render failed: " + e.Message); }
            finally { cam.targetTexture = savedTarget; cam.rect = savedRect; cam.cullingMask = savedMask; cam.ResetAspect(); }
            _suppressed2 = cam; _suppressed2Enabled = cam.enabled; cam.enabled = false;
        }

        /// <summary>Called right after FinishFrameRendering.</summary>
        public void RestoreAfterFrame()
        {
            if (_suppressed != null) _suppressed.enabled = _suppressedWasEnabled;
            _suppressed = null;
            if (_suppressed2 != null) _suppressed2.enabled = _suppressed2Enabled;
            _suppressed2 = null;
        }

        void DrawFade(RenderTexture rt)
        {
            if (Fade.a < 0.004f) return;
            if (_fadeMat == null)
            {
                _fadeMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                _fadeMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _fadeMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _fadeMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                _fadeMat.SetInt("_ZWrite", 0);
                _fadeMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            }
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.PushMatrix(); GL.LoadOrtho();
            _fadeMat.SetPass(0);
            GL.Begin(GL.QUADS); GL.Color(Fade);
            GL.Vertex3(0, 0, 0); GL.Vertex3(0, 1, 0); GL.Vertex3(1, 1, 0); GL.Vertex3(1, 0, 0);
            GL.End(); GL.PopMatrix();
            RenderTexture.active = prev;
        }

        /// <summary>Vertical flip copy: Unity's D3D render textures are bottom-up, OpenXR D3D swapchains top-down.</summary>
        public static void FlipBlit(RenderTexture src, RenderTexture dst) =>
            Graphics.Blit(src, dst, new Vector2(1f, -1f), new Vector2(0f, 1f));

        public RenderTexture MirrorOverride;   // projected-screen mode mirrors the screen, not the dark eye view

        static float _nextCoopCheck; static bool _coop;
        static bool LocalCoop()
        {
            if (Time.unscaledTime < _nextCoopCheck) return _coop;
            _nextCoopCheck = Time.unscaledTime + 1f;
            try { _coop = !NetworkManagerOnirism.onlineEnabled && Entity.players != null && Entity.players.Count > 1; } catch { _coop = false; }
            return _coop;
        }

        public void Mirror()
        {
            if (!RenderedThisFrame || !Plugin.Cfg.MirrorToDesktop.Value) return;
            // local split-screen: the monitor belongs to the other player(s), whose half the mirror would cover
            if (LocalCoop()) return;
            Graphics.Blit(MirrorOverride != null ? MirrorOverride : Eyes[0], (RenderTexture)null);
        }
    }
}
