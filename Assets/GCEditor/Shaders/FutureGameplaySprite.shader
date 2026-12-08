Shader "GrooveCoaster/Future Gameplay Sprite"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        [MaterialToggle] PixelSnap ("Pixel snap", Float) = 0
        [HideInInspector] _RendererColor ("Renderer Color", Color) = (1,1,1,1)
        [HideInInspector] _Flip ("Flip", Vector) = (1,1,1,1)
        [PerRendererData] _AlphaTex ("External Alpha", 2D) = "white" {}
        [PerRendererData] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Overlay+500" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" }
        Cull Off
        ZWrite Off
        ZTest Always
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex NoteSpriteVert
            #pragma fragment NoteSpriteFrag
            #pragma target 3.0
            #pragma multi_compile_local _ _NOTE_CONTRAST
            #pragma multi_compile_instancing
            #pragma multi_compile _ PIXELSNAP_ON
            #pragma multi_compile _ ETC1_EXTERNAL_ALPHA
            #include "UnitySprites.cginc"
            #if defined(_NOTE_CONTRAST)
            #include "NoteBackgroundContrast.cginc"
            #endif
            struct NoteVaryings
            {
                v2f sprite;
                #if defined(_NOTE_CONTRAST)
                float4 screenPosition : TEXCOORD1;
                #endif
            };
            NoteVaryings NoteSpriteVert(appdata_t input)
            {
                NoteVaryings result;
                result.sprite = SpriteVert(input);
                #if defined(_NOTE_CONTRAST)
                result.screenPosition = ComputeScreenPos(result.sprite.vertex);
                #endif
                return result;
            }
            fixed4 NoteSpriteFrag(NoteVaryings i) : SV_Target
            {
                fixed4 color = SampleSpriteTexture(i.sprite.texcoord) * i.sprite.color;
                #if defined(_NOTE_CONTRAST)
                color.rgb = ApplyNoteBackgroundContrast(color.rgb, i.screenPosition);
                #endif
                color.rgb *= color.a;
                return color;
            }
            ENDCG
        }
    }
}
