// Radial density masking (Valve's "The Lab" technique) for the game camera's deferred render (VRDensityMask.cs).
// Pass 0 (BeforeGBuffer): stamps the near-plane depth into a pattern of 2x2 pixel blocks outside a central circle, so the
// G-buffer pass skips those pixels: every other block in the middle ring, three in four outside it.
// Pass 1 (after the G-buffer): each skipped pixel gets the G-buffer and depth of one rendered neighbour (pixel-exact
// copies from pass 2), so lighting, ambient occlusion, fog, volumetrics and the upscaler see a whole scene.
// Pass 3 (after the render): each skipped pixel takes the average final colour of the rendered pixels around it.
Shader "Hidden/OnirismVR/DensityMask"
{
    CGINCLUDE
    #include "UnityCG.cginc"

    float4 _RdmSize;     // render target width, height, 1/width, 1/height
    float4 _RdmView;     // tan of the half field of view (x, y), centre of the full-resolution circle (tangents)
    float4 _RdmRadii;    // x: full resolution inside (tangent), y: half resolution inside, quarter outside

    struct v2f { float4 pos : SV_POSITION; };

    v2f vert(uint id : SV_VertexID)
    {
        // one triangle covering the target, at the near plane
        v2f o;
        float2 uv = float2((id << 1) & 2, id & 2);
        o.pos = float4(uv * 2.0 - 1.0, UNITY_NEAR_CLIP_VALUE, 1.0);
        return o;
    }

    // level of a pixel: 0 full resolution, 1 every other block, 2 one block in four
    int Level(float2 px)
    {
        float2 ndc = (px + 0.5) * _RdmSize.zw * 2.0 - 1.0;
        float r = length(ndc * _RdmView.xy - _RdmView.zw);
        return r < _RdmRadii.x ? 0 : r < _RdmRadii.y ? 1 : 2;
    }

    bool Skipped(float2 px)
    {
        if (any(px < 0.0) || any(px >= _RdmSize.xy)) return true;
        int2 q = (int2)px >> 1;
        int l = Level(px);
        return l == 0 ? false : l == 1 ? ((q.x + q.y) & 1) != 0 : ((q.x | q.y) & 1) != 0;
    }

    // rendered neighbours: the direct ones, the diagonal ones only when no direct one was rendered
    static const float2 Nb[8] = { float2(-2, 0), float2(2, 0), float2(0, -2), float2(0, 2), float2(-2, -2), float2(2, -2), float2(-2, 2), float2(2, 2) };
    ENDCG

    SubShader
    {
        Cull Off
        // 0: mask. The skipped pixels are marked as objects (stencil bit 7, Unity's "non-background"), so the deferred
        // passes that only touch objects treat them like the rest
        Pass
        {
            ZTest Always ZWrite On ColorMask 0
            Stencil { Ref 128 WriteMask 128 Comp Always Pass Replace }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            float4 frag(v2f i) : SV_Target
            {
                if (!Skipped(floor(i.pos.xy))) discard;
                return 0;
            }
            ENDCG
        }
        // 1: G-buffer and depth of the skipped pixels from one rendered neighbour (the farthest: no halos in front of the
        // background)
        Pass
        {
            ZTest Always ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            Texture2D _RdmDepth, _RdmG0, _RdmG1, _RdmG2, _RdmG3;
            struct Out { float4 g0 : SV_Target0; float4 g1 : SV_Target1; float4 g2 : SV_Target2; float4 g3 : SV_Target3; float depth : SV_Depth; };
            Out frag(v2f i)
            {
                float2 px = floor(i.pos.xy);
                if (!Skipped(px)) discard;
                #if UNITY_REVERSED_Z
                float d = 2.0;
                #else
                float d = -1.0;
                #endif
                float2 best = px; bool found = false;
                [unroll] for (int k = 0; k < 8; k++)
                {
                    if (k == 4 && found) break;
                    float2 p = px + Nb[k];
                    if (Skipped(p)) continue;
                    float s = _RdmDepth.Load(int3(p, 0)).r;
                    #if UNITY_REVERSED_Z
                    if (s < d) { d = s; best = p; }
                    #else
                    if (s > d) { d = s; best = p; }
                    #endif
                    found = true;
                }
                if (!found) discard;
                int3 b = int3(best, 0);
                Out o;
                o.g0 = _RdmG0.Load(b); o.g1 = _RdmG1.Load(b); o.g2 = _RdmG2.Load(b); o.g3 = _RdmG3.Load(b);
                o.depth = d;
                return o;
            }
            ENDCG
        }
        // 2: pixel-exact copy (a Blit may flip the camera's image vertically)
        Pass
        {
            ZTest Always ZWrite Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            Texture2D _RdmSource;
            float4 frag(v2f i) : SV_Target { return _RdmSource.Load(int3(floor(i.pos.xy), 0)); }
            ENDCG
        }
        // 3: final colour of the skipped pixels: the average of the rendered ones around them
        Pass
        {
            ZTest Always ZWrite Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            Texture2D _RdmColour;
            float4 frag(v2f i) : SV_Target
            {
                float2 px = floor(i.pos.xy);
                if (!Skipped(px)) discard;
                float4 sum = 0; float n = 0;
                [unroll] for (int k = 0; k < 8; k++)
                {
                    if (k == 4 && n > 0) break;
                    float2 p = px + Nb[k];
                    if (Skipped(p)) continue;
                    sum += _RdmColour.Load(int3(p, 0)); n += 1;
                }
                if (n == 0) discard;
                return sum / n;
            }
            ENDCG
        }
    }
}
