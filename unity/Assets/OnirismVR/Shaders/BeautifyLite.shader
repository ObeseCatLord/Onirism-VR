// VR replacement for Beautify's "Beautify Fast" pass as the game configures it: one texture fetch, no bloom chain.
// Same math as the game's compiled pass (BeautifyMobile, pass 1): colour clamped to [0, 8], Beautify's approximate
// gamma->linear->gamma round trip, vibrance (_ColorBoost.z), tint, contrast (_ColorBoost.y), brightness (_ColorBoost.x).
// Sharpening is left out because the game's sharpen relaxation is 0, which makes Beautify's own sharpen a no-op; the
// plugin only uses this pass while that (and every other Beautify feature but vibrance / contrast / tint) stays off.
Shader "Hidden/OnirismVR/BeautifyLite"
{
    Properties { _MainTex ("", 2D) = "white" {} }
    SubShader
    {
        ZTest Always Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _ColorBoost;   // x brightness, y contrast, z vibrance (Beautify's "saturate")
            float4 _TintColor;    // rgb tint, a amount

            float4 frag(v2f_img i) : SV_Target
            {
                float4 src = tex2D(_MainTex, i.uv);
                float3 c = min(max(src.rgb, 0.0), 8.0);
                // Beautify's round trip (polynomial gamma->linear, then linear->gamma)
                float3 lin = c * (c * (c * 0.305306011 + 0.682171111) + 0.012522878);
                c = max(1.055 * pow(max(lin, 0.0), 0.416666657) - 0.055, 0.0);
                // vibrance: less saturated colours are pushed harder
                float mx = max(c.r, max(c.g, c.b)), mn = min(c.r, min(c.g, c.b));
                float v = (1.0 - saturate(mx - mn)) * _ColorBoost.z;
                float luma = dot(c, float3(0.299, 0.587, 0.114));
                c *= 1.0 + v * (c - luma);
                c = lerp(c, c * _TintColor.rgb, _TintColor.a);
                c = ((c - 0.5) * _ColorBoost.y + 0.5) * _ColorBoost.x;
                return float4(c, src.a);
            }
            ENDCG
        }
    }
}
