Shader "GrooveCoaster/Stage Screen Overlay"
{
    Properties
    {
        [HideInInspector] _DstBlend ("Destination blend", Float) = 10
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Background+1" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            Blend SrcAlpha [_DstBlend]
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; };
            struct v2f { float4 vertex : SV_POSITION; fixed4 color : COLOR; };
            v2f vert(appdata v)
            {
                v2f o;
                float2 position = float2(v.vertex.x, v.vertex.y * _ProjectionParams.x);
                #if defined(UNITY_REVERSED_Z)
                o.vertex = float4(position, 0, 1);
                #else
                o.vertex = float4(position, 1, 1);
                #endif
                o.color = v.color;
                return o;
            }
            fixed4 frag(v2f i) : SV_Target { return i.color; }
            ENDCG
        }
    }
}
