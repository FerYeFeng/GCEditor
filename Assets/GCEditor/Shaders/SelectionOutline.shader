Shader "GrooveCoaster/Selection Outline"
{
    SubShader
    {
        Tags { "DisableBatching"="True" }
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
            #include "UnityCG.cginc"
            #include "StageWireVertex.cginc"
            sampler2D _GCOutlineTexture;
            float4 _GCOutlineTexture_ST,_GCSelectionTexel;
            float4x4 _GCSelectionView,_GCSelectionProjection;
            float4 _GCSelectionViewport,_GCSelectionScreen;
            float _GCSelectionNear;
            sampler2D _GCSelectionMask;
            struct Input {float4 vertex:POSITION;float2 uv:TEXCOORD0;float4 wire:TEXCOORD1;};
            struct Output {float4 vertex:SV_POSITION;float2 uv:TEXCOORD0;};
            Output MaskVertex(Input v)
            {
                Output o;o.vertex=StageClipPositionWithMatrices(v.vertex,v.wire,
                    mul(_GCSelectionView,unity_ObjectToWorld),_GCSelectionProjection,
                    _GCSelectionNear,_GCSelectionScreen.xy);
                o.uv=v.uv*_GCOutlineTexture_ST.xy+_GCOutlineTexture_ST.zw;return o;
            }
            fixed4 MaskFragment(Output i):SV_Target
            {clip(tex2D(_GCOutlineTexture,i.uv).a-.08);return 1;}
            Output CompositeVertex(float4 vertex:POSITION)
            {
                Output o;o.vertex=vertex;o.uv=0;
                return o;
            }
            float Mask(float2 uv)
            {
                if(any(uv<0)||any(uv>1))return 0;
                return tex2D(_GCSelectionMask,uv).a;
            }
            fixed4 CompositeFragment(Output i):SV_Target
            {
                // Both surfaces use the same raster orientation. Subtract the destination
                // viewport origin before sampling the viewport-sized selection mask.
                float2 uv=(i.vertex.xy-_GCSelectionViewport.xy)*_GCSelectionTexel.xy;
                float center=Mask(uv),outer=center;
                // Include small offsets so thin wire contours remain connected.
                [unroll] for(int radius=1;radius<=3;radius++)
                {
                    float2 step=_GCSelectionTexel.xy*radius;
                    outer=max(outer,Mask(uv+float2(step.x,0)));
                    outer=max(outer,Mask(uv-float2(step.x,0)));
                    outer=max(outer,Mask(uv+float2(0,step.y)));
                    outer=max(outer,Mask(uv-float2(0,step.y)));
                    outer=max(outer,Mask(uv+step));
                    outer=max(outer,Mask(uv-step));
                    outer=max(outer,Mask(uv+float2(step.x,-step.y)));
                    outer=max(outer,Mask(uv+float2(-step.x,step.y)));
                }
                float alpha=max(saturate(outer-center),center*.14);
                return fixed4(1,.57,.08,alpha);
            }
        ENDCG
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex MaskVertex
            #pragma fragment MaskFragment
            ENDCG
        }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex CompositeVertex
            #pragma fragment CompositeFragment
            ENDCG
        }
    }
}
