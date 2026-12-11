using UnityEngine;
using UnityEngine.Rendering;

namespace OnirismVR.VR
{
    /// <summary>
    /// Radial density masking: foveated rendering without extra views, so the upscaler (DLSS / FSR) keeps running. Each eye
    /// is rendered once as usual, but outside a central circle (centred on your gaze with an eye tracker) only every other
    /// 2x2 pixel block goes through the G-buffer pass, and one in four further out: a near-plane depth pattern stamped
    /// before the G-buffer makes the game's geometry skip the rest. Right after the G-buffer each skipped pixel gets the
    /// G-buffer and depth of a rendered neighbour (lighting, AO, fog, volumetrics and the upscaler then see a whole scene;
    /// filling only the depth or the colour left the game's screen-space effects bleeding the holes into the image), and
    /// after the render the average final colour of its rendered neighbours (shader: unity/Assets/OnirismVR/Shaders/
    /// DensityMask.shader). Measured at Beyond resolution it costs more GPU time than the G-buffer pass it skips (this
    /// game's G-buffer isn't limited by pixel shading): an option, not the default.
    /// </summary>
    public static class VRDensityMask
    {
        static Material _mat; static bool _noShader;
        static Camera _cam;
        static CommandBuffer _mask, _fill;
        static readonly CommandBuffer[] _colour = new CommandBuffer[2];
        static readonly RenderTexture[] _colourFor = new RenderTexture[2];
        static Vector4 _size, _view, _radii;
        static readonly int SizeId = Shader.PropertyToID("_RdmSize"), ViewId = Shader.PropertyToID("_RdmView"), RadiiId = Shader.PropertyToID("_RdmRadii");
        static readonly int DepthId = Shader.PropertyToID("_RdmDepth"), ColourId = Shader.PropertyToID("_RdmColour"), SourceId = Shader.PropertyToID("_RdmSource");
        static readonly int[] GId = { Shader.PropertyToID("_RdmG0"), Shader.PropertyToID("_RdmG1"), Shader.PropertyToID("_RdmG2"), Shader.PropertyToID("_RdmG3") };
        public static string Status = "off";

        /// <summary>Before an eye's render (its target set): attaches or updates the camera's command buffers.
        /// <paramref name="centre"/>: centre of the full-resolution circle, as tangents in this eye's view.</summary>
        public static bool BeforeRender(Camera cam, XR.XrFovf fov, Vector2 centre)
        {
            if (_noShader) return false;
            if (_mat == null)
            {
                var sh = VRShaders.Shader("DensityMask");
                if (sh == null) { _noShader = true; Status = "shader missing"; VRLog.Warn("Density mask: shader missing, rendering without it"); return false; }
                _mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            }
            if (_cam != cam) { Remove(); _cam = cam; }
            var rt = cam.targetTexture;
            int w = rt != null ? rt.width : cam.pixelWidth, h = rt != null ? rt.height : cam.pixelHeight;
            float inner = Mathf.Clamp(Plugin.Cfg.FoveationInsetDegrees.Value, 10f, 45f);
            float tx = Mathf.Max(Mathf.Tan(-fov.angleLeft), Mathf.Tan(fov.angleRight)), ty = Mathf.Max(Mathf.Tan(fov.angleUp), Mathf.Tan(-fov.angleDown));
            // render textures are drawn upside down on D3D: pixel rows run from the top of the view
            var view = new Vector4(tx, ty, centre.x, -centre.y);
            var size = new Vector4(w, h, 1f / w, 1f / h);
            var radii = new Vector4(Mathf.Tan(inner * Mathf.Deg2Rad), Mathf.Tan(Mathf.Min(inner + 12f, 80f) * Mathf.Deg2Rad), 0f, 0f);
            // the gaze moves every frame: only the circle's centre changes (a global, read when the buffers run)
            if (view != _view) { _view = view; Shader.SetGlobalVector(ViewId, view); }
            if (_mask != null && size == _size && radii == _radii) return true;
            Detach();
            _size = size; _radii = radii;
            Shader.SetGlobalVector(SizeId, size); Shader.SetGlobalVector(RadiiId, radii);

            _mask = _mask ?? new CommandBuffer { name = "OnirismVR density mask" };
            _mask.Clear();
            _mask.DrawProcedural(Matrix4x4.identity, _mat, 0, MeshTopology.Triangles, 3);

            // after the G-buffer: pixel-exact copies of depth and the G-buffer to read from, then the skipped pixels
            // written from a neighbour (in HDR the fourth target, emission + ambient, is the camera target)
            _fill = _fill ?? new CommandBuffer { name = "OnirismVR density mask G-buffer fill" };
            _fill.Clear();
            _fill.GetTemporaryRT(DepthId, w, h, 0, FilterMode.Point, RenderTextureFormat.RFloat);
            _fill.Blit(BuiltinRenderTextureType.ResolvedDepth, DepthId);
            var g = new RenderTargetIdentifier[] { BuiltinRenderTextureType.GBuffer0, BuiltinRenderTextureType.GBuffer1, BuiltinRenderTextureType.GBuffer2, cam.allowHDR ? BuiltinRenderTextureType.CameraTarget : BuiltinRenderTextureType.GBuffer3 };
            for (int k = 0; k < 4; k++)
            {
                _fill.GetTemporaryRT(GId[k], w, h, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf);
                _fill.SetGlobalTexture(SourceId, g[k]);
                _fill.SetRenderTarget(GId[k]);
                _fill.DrawProcedural(Matrix4x4.identity, _mat, 2, MeshTopology.Triangles, 3);
            }
            _fill.SetRenderTarget(g, BuiltinRenderTextureType.CameraTarget);
            _fill.DrawProcedural(Matrix4x4.identity, _mat, 1, MeshTopology.Triangles, 3);
            for (int k = 0; k < 4; k++) _fill.ReleaseTemporaryRT(GId[k]);
            _fill.ReleaseTemporaryRT(DepthId);

            // first at each event: before the game's own buffers there (AO, decals...)
            AddFirst(cam, CameraEvent.BeforeGBuffer, _mask);
            AddFirst(cam, CameraEvent.AfterGBuffer, _fill);
            _colourFor[0] = _colourFor[1] = null;
            Status = $"{w}x{h}: full resolution within {inner:F0} deg of the centre, half to {inner + 12f:F0} deg, a quarter beyond";
            return true;
        }

        /// <summary>After the eye's render: the skipped pixels' final colour from the rendered ones around them.</summary>
        public static void AfterRender(int eye, RenderTexture target)
        {
            if (_cam == null || target == null) return;
            var cb = _colour[eye];
            if (cb == null || _colourFor[eye] != target)
            {
                cb = _colour[eye] ?? (_colour[eye] = new CommandBuffer { name = "OnirismVR density mask colour " + eye });
                cb.Clear();
                cb.GetTemporaryRT(ColourId, target.width, target.height, 0, FilterMode.Point, target.format);
                cb.CopyTexture(target, ColourId);
                cb.SetRenderTarget(target);
                cb.DrawProcedural(Matrix4x4.identity, _mat, 3, MeshTopology.Triangles, 3);
                cb.ReleaseTemporaryRT(ColourId);
                _colourFor[eye] = target;
            }
            Graphics.ExecuteCommandBuffer(cb);
        }

        static void AddFirst(Camera cam, CameraEvent ev, CommandBuffer cb)
        {
            var existing = cam.GetCommandBuffers(ev);
            foreach (var e in existing) cam.RemoveCommandBuffer(ev, e);
            cam.AddCommandBuffer(ev, cb);
            foreach (var e in existing) cam.AddCommandBuffer(ev, e);
        }

        static void Detach()
        {
            if (_cam == null) return;
            if (_mask != null) _cam.RemoveCommandBuffer(CameraEvent.BeforeGBuffer, _mask);
            if (_fill != null) _cam.RemoveCommandBuffer(CameraEvent.AfterGBuffer, _fill);
        }

        /// <summary>Mask off (another mode, projected screen, VR stopped): the camera renders whole again.</summary>
        public static void Remove()
        {
            if (_cam == null) return;
            Detach();
            _cam = null; _size = Vector4.zero;
            if (!_noShader) Status = "off";
        }
    }
}
