Shader "GrooveCoaster/Sustain Body"
{
    Properties { [HideInInspector] _ZTest ("Depth Test", Float) = 4 }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest [_ZTest]
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "NoteBackgroundContrast.cginc"
            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; };
            struct v2f { float4 vertex : SV_POSITION; fixed4 color : COLOR; float4 screenPosition : TEXCOORD0; };
            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.screenPosition = ComputeScreenPos(o.vertex);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 color = i.color;
                fixed coverage = max(color.r, max(color.g, color.b));
                color.a *= coverage;
                half3 body = color.rgb / max(coverage, .001);
                color.rgb = ApplyNoteBackgroundContrast(body, i.screenPosition) * color.a;
                return color;
            }
            ENDCG
        }
    }
}
