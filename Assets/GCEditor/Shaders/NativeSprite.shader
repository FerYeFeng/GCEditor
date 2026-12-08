Shader "GrooveCoaster/Native Sprite"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        [HideInInspector] _FrameUv ("Frame UV Bounds", Vector) = (0, 0, 1, 1)
        [HideInInspector] _DstBlend ("Destination Blend", Float) = 10
        [HideInInspector] _BlackAsAlpha ("Black As Alpha", Float) = 0
        [Toggle(_NOTE_CONTRAST)] _NoteContrast ("Note Contrast", Float) = 0
        [HideInInspector] _ZTest ("Depth Test", Float) = 4
        [HideInInspector] _SelectionColor ("Selection", Color) = (0,0,0,0)
        [HideInInspector] _EditorHidden ("Hidden Note Outline", Float) = 0
        [HideInInspector] _EditorUnspawned ("Unspawned Note Outline", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest [_ZTest]
            Blend One [_DstBlend]
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_local _ _NOTE_CONTRAST
            #pragma multi_compile_local _ _NATIVE_VERTEX_STATE
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _FrameUv;
            float4 _MainTex_TexelSize,_SelectionColor;
            float _BlackAsAlpha,_EditorHidden,_EditorUnspawned;
            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                #if defined(_NATIVE_VERTEX_STATE)
                float4 frameBounds : TEXCOORD1;
                float4 editorState : TEXCOORD2;
                #endif
            };
            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                #if defined(_NOTE_CONTRAST)
                float4 screenPosition : TEXCOORD1;
                #endif
                #if defined(_NATIVE_VERTEX_STATE)
                float4 frameBounds : TEXCOORD2;
                float3 editorState : TEXCOORD3;
                #endif
            };
            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                #if defined(_NOTE_CONTRAST)
                o.screenPosition = ComputeScreenPos(o.vertex);
                #endif
                o.uv = v.uv;
                o.color = v.color;
                #if defined(_NATIVE_VERTEX_STATE)
                o.frameBounds=v.frameBounds;
                o.editorState=v.editorState.xyz;
                #endif
                return o;
            }
            #if defined(_NOTE_CONTRAST)
            #include "NoteBackgroundContrast.cginc"
            #endif
            float selectionMask(float2 uv,float4 frameBounds)
            {
                if(any(uv<frameBounds.xy)||any(uv>frameBounds.zw))return 0;
                float4 c=tex2D(_MainTex,uv);
                return c.a*max(c.r,max(c.g,c.b));
            }
            fixed4 frag(v2f i) : SV_Target
            {
                #if defined(_NATIVE_VERTEX_STATE)
                float4 frameBounds=i.frameBounds;
                float4 selectionColor=float4(1,.18,.7,i.editorState.x);
                float hidden=i.editorState.y,unspawned=i.editorState.z;
                #else
                float4 frameBounds=_FrameUv,selectionColor=_SelectionColor;
                float hidden=_EditorHidden,unspawned=_EditorUnspawned;
                #endif
                fixed4 source = tex2D(_MainTex, clamp(i.uv, frameBounds.xy, frameBounds.zw));
                // The padded quad reserves room for outlines without stretching the artwork.
                if(any(i.uv<frameBounds.xy)||any(i.uv>frameBounds.zw))source=0;
                fixed4 color = source * i.color;
                fixed coverage = max(color.r, max(color.g, color.b));
                // Some artwork stores coverage in RGB as well as the texture alpha.
                if (_BlackAsAlpha > .5)
                {
                    color.rgb /= max(coverage, .001);
                    color.a *= coverage;
                }
                #if defined(_NOTE_CONTRAST)
                color.rgb = ApplyNoteBackgroundContrast(color.rgb, i.screenPosition);
                #endif
                color.rgb *= color.a;
                if(selectionColor.a>.01||hidden>.5||unspawned>.5)
                {
                    float2 d=max(_MainTex_TexelSize.xy*2,(frameBounds.zw-frameBounds.xy)*.025);
                    float outside=0;
                    [unroll]for(int x=-1;x<=1;x++)
                    [unroll]for(int y=-1;y<=1;y++)
                        outside=max(outside,selectionMask(i.uv+float2(x,y)*d,frameBounds));
                    float alpha=saturate((outside-selectionMask(i.uv,frameBounds))*4)*i.color.a;
                    float gradient=saturate((i.uv.y-frameBounds.y)/max(.001,frameBounds.w-frameBounds.y));
                    float3 hiddenTint=lerp(float3(1,.9,.1),float3(1,.15,.08),gradient);
                    float3 outline=hidden>.5?hiddenTint:float3(.65,.65,.68);
                    if(selectionColor.a<=.01)alpha*=.7;
                    if(selectionColor.a>.01)
                        outline=lerp(float3(.05,1,1),selectionColor.rgb,gradient);
                    if(hidden>.5)color.rgb=lerp(color.rgb,hiddenTint*color.a,.8);
                    color*=hidden>.5?.85:lerp(1,.35,saturate(unspawned));
                    color.rgb=color.rgb*(1-alpha)+outline*alpha;
                    color.a=max(color.a,alpha);
                }
                return color;
            }
            ENDCG
        }
    }
}
