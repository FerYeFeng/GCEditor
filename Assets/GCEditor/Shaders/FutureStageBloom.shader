Shader "Hidden/GrooveCoaster/Future Stage Bloom"
{
    Properties { _MainTex ("Source", 2D) = "white" {} _Glow ("Glow", 2D) = "black" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex, _Glow;
        float4 _MainTex_TexelSize, _Step;
        half _Threshold, _Strength, _Brightness;
        float4 _ModFlip;
        half3 Highlights(float2 uv)
        {
            half3 c = tex2D(_MainTex, uv).rgb;
            half value = max(c.r, max(c.g,c.b));
            return c * saturate((value - _Threshold) * 1.4);
        }
        half4 Prefilter(v2f_img i) : SV_Target
        {
            float2 d = _MainTex_TexelSize.xy;
            return half4((Highlights(i.uv+d) + Highlights(i.uv-d) +
                Highlights(i.uv+d*float2(1,-1)) + Highlights(i.uv+d*float2(-1,1))) * .25, 1);
        }
        half4 Blur(v2f_img i) : SV_Target
        {
            float2 d = _Step.xy;
            return tex2D(_MainTex,i.uv)*.4 +
                (tex2D(_MainTex,i.uv+d)+tex2D(_MainTex,i.uv-d))*.24 +
                (tex2D(_MainTex,i.uv+2*d)+tex2D(_MainTex,i.uv-2*d))*.06;
        }
        half4 Composite(v2f_img i) : SV_Target
        {
            half4 c = tex2D(_MainTex,i.uv);
            c.rgb += tex2D(_Glow,i.uv).rgb * _Strength;
            return c;
        }
        half4 Brightness(v2f_img i) : SV_Target
        {
            half4 c = tex2D(_MainTex, lerp(i.uv, 1 - i.uv, _ModFlip.xy));
            c.rgb *= _Brightness;
            return c;
        }
        ENDCG
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Prefilter
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Blur
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Composite
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Brightness
            ENDCG
        }
    }
}
