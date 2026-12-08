Shader "GCEditor/Panoramic Sky"
{
    Properties
    {
        _MainTex ("Panorama", 2D) = "black" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _Exposure ("Exposure", Float) = 1
        _Rotation ("Rotation", Float) = 0
        _Orthographic ("Orthographic", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Background+1" "RenderType"="Transparent" }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Tint;
            float _Exposure, _Rotation, _Orthographic;
            float4x4 _ViewRotation, _InverseProjection;
            struct v2f { float4 vertex:SV_POSITION; float2 screen:TEXCOORD0; };
            v2f vert(float4 vertex:POSITION)
            {
                v2f o;
                o.vertex=float4(vertex.x,vertex.y*_ProjectionParams.x,0,1);
                o.screen=vertex.xy;
                return o;
            }
            fixed4 frag(v2f i):SV_Target
            {
                float4 view=mul(_InverseProjection,float4(i.screen,1,1));
                float3 direction=_Orthographic>0.5?float3(0,0,-1):normalize(view.xyz/view.w);
                float3 ray=normalize(mul((float3x3)_ViewRotation,direction));
                float longitude=atan2(ray.x,ray.z)+_Rotation;
                float2 uv=float2(longitude/(2*UNITY_PI)+0.5,asin(clamp(ray.y,-1,1))/UNITY_PI+0.5);
                return tex2D(_MainTex,uv)*float4(_Tint.rgb*_Exposure,_Tint.a);
            }
            ENDCG
        }
    }
}
