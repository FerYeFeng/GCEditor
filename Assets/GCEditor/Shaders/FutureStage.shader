Shader "GrooveCoaster/Future Stage"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _StageTextureTransform ("Stage Texture Scale and Offset", Vector) = (1,1,0,0)
        _Color ("Color", Color) = (1,1,1,1)
        _Tint ("Timeline Tint", Color) = (1,1,1,1)
        _ReplaceTimelineColor ("Timeline Sets Main Color", Float) = 0
        _SrcBlend ("Source Blend", Float) = 5
        _DstBlend ("Destination Blend", Float) = 10
        _SrcBlendAlpha ("Source Alpha Blend", Float) = 5
        _DstBlendAlpha ("Destination Alpha Blend", Float) = 10
        _ZWrite ("Depth Write", Float) = 0
        _ZTest ("Depth Test", Float) = 4
        _Cull ("Cull", Float) = 0
        _BlendOp ("Blend Operation", Float) = 0
        _BlendOpAlpha ("Alpha Blend Operation", Float) = 0
        _AlphaClip ("Alpha Clip", Float) = 0
        _Cutoff ("Cutoff", Float) = 0.5
        _Emission ("Emission", Color) = (0,0,0,0)
        _EmissionMap ("Emission Texture", 2D) = "white" {}
        _Matcap ("View Normal Texture", Float) = 0
        _BackTex ("Back Texture", 2D) = "white" {}
        _TwoSidedTexture ("Distinct Back Texture", Float) = 0
        _EmissionOnly ("Emission Only", Float) = 0
        _Premultiply ("Premultiply Alpha", Float) = 0
        _Additive ("Additive Fog", Float) = 0
        _IgnoreFog ("Ignore Scene Fog", Float) = 0
        _Opacity ("Graph Opacity", Float) = 1
        _UVTiling ("Graph UV Tiling", Vector) = (1,1,0,0)
        _UVScroll ("Graph UV Scroll", Vector) = (0,0,0,0)
        _ChartTime ("Chart Time", Float) = 0
        _Lighting ("Standard Lighting", Float) = 0
        _Metallic ("Metallic", Range(0,1)) = 0
        _Smoothness ("Smoothness", Range(0,1)) = 0.5
        _ParticleColorMode ("Particle Color Mode", Float) = 0
        _VertexColor ("Use Vertex Color", Float) = 1
        _CameraFade ("Camera Fade", Float) = 0
        _CameraFadeRange ("Camera Fade Range", Vector) = (0,1,0,0)
        _Modulate ("Multiply Blend", Float) = 0
        _RadialRing ("Radial Ring Mask", Float) = 0
        _RingWidth ("Radial Ring Width", Range(0,1)) = 0.5
        _DepthBias ("Depth Bias", Float) = 0
        _UntexturedToon ("Untextured Toon Shading", Float) = 0
        _PreserveTextureColor ("Preserve Texture Color", Float) = 0
        _StagePoints ("Stage Surface Lights", Float) = 0
        _ToonShadow ("Toon Shadow", Color) = (.4,.4,.4,1)
        _ToonThreshold ("Toon Threshold", Float) = 0
        _SoftParticleDisc ("Soft Billboard Mask", Float) = 0
        _CyberGrid ("Cyber Grid", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Blend [_SrcBlend] [_DstBlend], [_SrcBlendAlpha] [_DstBlendAlpha]
        BlendOp [_BlendOp], [_BlendOpAlpha]
        ZWrite [_ZWrite]
        ZTest [_ZTest]
        Cull [_Cull]
        Offset 0, [_DepthBias]
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            #include "UnityPBSLighting.cginc"
            sampler2D _MainTex;
            sampler2D _EmissionMap;
            sampler2D _BackTex;
            float4 _StageTextureTransform, _EmissionMap_ST;
            float4 _BackTex_ST;
            float4 _Color, _Tint, _Emission;
            float _ReplaceTimelineColor, _IgnoreFog;
            float _AlphaClip, _Cutoff, _EmissionOnly, _Premultiply, _Additive, _Matcap;
            float _TwoSidedTexture;
            float _Opacity, _ChartTime, _Lighting, _Metallic, _Smoothness;
            float _ParticleColorMode, _VertexColor, _CameraFade, _Modulate;
            float _RadialRing, _RingWidth, _UntexturedToon;
            float _StagePoints, _PreserveTextureColor;
            float _ToonThreshold, _SoftParticleDisc, _CyberGrid;
            float4 _ToonShadow;
            float4 _UVTiling, _UVScroll, _CameraFadeRange;
            struct appdata { float4 vertex:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; fixed4 color:COLOR; };
            struct v2f
            {
                float4 position:SV_POSITION;
                float2 uv:TEXCOORD0;
                fixed4 color:COLOR;
                float3 viewNormal:TEXCOORD2;
                float2 emissionUV:TEXCOORD3;
                float2 backUV:TEXCOORD4;
                float3 worldNormal:TEXCOORD5;
                float3 worldPosition:TEXCOORD6;
                float eyeDepth:TEXCOORD7;
            };
            v2f vert(appdata v)
            {
                v2f o;
                o.position = UnityObjectToClipPos(v.vertex);
                if (_StagePoints > .5)
                {
                    float3 view = UnityObjectToViewPos(v.vertex);
                    float scale = length(mul((float3x3)unity_ObjectToWorld, float3(1,0,0)));
                    view.xy += (v.uv * 2 - 1) * (.075 * scale);
                    o.position = mul(UNITY_MATRIX_P, float4(view, 1));
                }
                o.uv = (v.uv * _UVTiling.xy + _ChartTime * _UVScroll.xy) *
                    _StageTextureTransform.xy + _StageTextureTransform.zw;
                o.color = lerp(fixed4(1,1,1,1), v.color, _VertexColor);
                o.viewNormal = mul((float3x3)UNITY_MATRIX_IT_MV, v.normal);
                o.emissionUV = TRANSFORM_TEX(v.uv, _EmissionMap);
                o.backUV = TRANSFORM_TEX(v.uv, _BackTex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldPosition = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.eyeDepth = -UnityObjectToViewPos(v.vertex).z;
                return o;
            }
            float3 FutureNormal(float3 value)
            {
                return dot(value, value) > 1e-12 ? value * rsqrt(dot(value, value)) : float3(0,0,1);
            }
            half3 FutureRGBtoHSV(half3 value)
            {
                half4 k = half4(0, -1.0/3.0, 2.0/3.0, -1);
                half4 p = lerp(half4(value.bg,k.wz), half4(value.gb,k.xy), step(value.b,value.g));
                half4 q = lerp(half4(p.xyw,value.r), half4(value.r,p.yzx), step(p.x,value.r));
                half delta = q.x - min(q.w,q.y);
                return half3(abs(q.z + (q.w-q.y)/(6*delta+1e-4)), delta/(q.x+1e-4), q.x);
            }
            half3 FutureHSVtoRGB(half3 value)
            {
                half3 p = abs(frac(value.xxx + half3(0,2.0/3.0,1.0/3.0))*6-3);
                return value.z * lerp(half3(1,1,1), saturate(p-1), value.y);
            }
            half4 ParticleColor(half4 surface, half4 vertex)
            {
                if (_ParticleColorMode < .5) return surface * vertex;
                half3 rgb = surface.rgb;
                if (_ParticleColorMode < 1.5) rgb += vertex.rgb;
                else if (_ParticleColorMode < 2.5) rgb -= vertex.rgb;
                else if (_ParticleColorMode < 3.5)
                    rgb = lerp(1-2*(1-rgb)*(1-vertex.rgb), 2*rgb*vertex.rgb, step(rgb,.5));
                else if (_ParticleColorMode < 4.5)
                    rgb = FutureHSVtoRGB(half3(FutureRGBtoHSV(vertex.rgb).xy, FutureRGBtoHSV(rgb).z));
                else rgb = abs(rgb-vertex.rgb);
                return half4(rgb, surface.a * vertex.a);
            }
            half3 StandardColor(half3 albedo, v2f i)
            {
                float3 normal = FutureNormal(i.worldNormal);
                float3 view = FutureNormal(UnityWorldSpaceViewDir(i.worldPosition));
                UnityGI gi;
                UNITY_INITIALIZE_OUTPUT(UnityGI, gi);
                gi.light.dir = FutureNormal(UnityWorldSpaceLightDir(i.worldPosition));
                gi.light.color = _LightColor0.rgb;
                gi.indirect.diffuse = max(0, ShadeSH9(half4(normal,1)));
                Unity_GlossyEnvironmentData environment = UnityGlossyEnvironmentSetup(
                    _Smoothness, view, normal, lerp(unity_ColorSpaceDielectricSpec.rgb, albedo, _Metallic));
                gi.indirect.specular = Unity_GlossyEnvironment(
                    UNITY_PASS_TEXCUBE(unity_SpecCube0), unity_SpecCube0_HDR, environment);
                SurfaceOutputStandard surface;
                UNITY_INITIALIZE_OUTPUT(SurfaceOutputStandard, surface);
                surface.Albedo = albedo;
                surface.Normal = normal;
                surface.Metallic = _Metallic;
                surface.Smoothness = _Smoothness;
                surface.Occlusion = 1;
                surface.Alpha = 1;
                return LightingStandard(surface, view, gi).rgb;
            }
            half4 frag(v2f i, fixed facing : VFACE):SV_Target
            {
                float2 uv = i.uv;
                if (_Matcap > .5)
                    uv = FutureNormal(i.viewNormal).xy * .5 + .5;
                half4 surface = tex2D(_MainTex,uv);
                if (_TwoSidedTexture > .5 && facing < 0)
                    surface = tex2D(_BackTex, i.backUV);
                half4 mainColor = lerp(_Color, _Tint, _ReplaceTimelineColor);
                half4 color = ParticleColor(surface * mainColor, i.color)
                    * lerp(_Tint, half4(1,1,1,1), _ReplaceTimelineColor);
                if (_PreserveTextureColor > 0)
                {
                    half textureValue = max(surface.r, max(surface.g, surface.b));
                    half3 visibleTint = lerp(_Tint.rgb, half3(1,1,1), .28);
                    color.rgb = lerp(color.rgb, lerp(surface.rgb, textureValue * visibleTint, .65),
                        _PreserveTextureColor * (1 - min(_Tint.r, min(_Tint.g, _Tint.b))));
                }
                color.a *= _Opacity;
                if (_SoftParticleDisc > .5)
                    color.a *= 1 - smoothstep(.25, 1, length(i.uv * 2 - 1));
                if (_CyberGrid > .5)
                {
                    float2 grid = i.uv * 12;
                    float2 edge = abs(frac(grid - .5) - .5);
                    float2 footprint = fwidth(grid);
                    float2 gridMask = (1 - smoothstep(.012, max(footprint, .035), edge)) *
                        (1 - smoothstep(.12, .45, footprint));
                    color.a *= .035 + .55 * max(gridMask.x, gridMask.y);
                }
                if (_StagePoints > .5)
                {
                    float radius = length(i.uv * 2 - 1);
                    float phase = dot(i.worldPosition, float3(.023,.041,.017));
                    color.a *= (1 - smoothstep(.15, 1, radius)) *
                        (.72 + .28 * sin(_ChartTime * 5 + phase));
                }
                if (_RadialRing > .5)
                {
                    float radius = length(i.uv * 2 - 1);
                    float edge = max(fwidth(radius), 1e-4);
                    float outer = 1-smoothstep(1-edge, 1+edge, radius);
                    float hole = 1-saturate(_RingWidth);
                    float inner = hole > 0 ? 1-smoothstep(hole-edge, hole+edge, radius) : 0;
                    color.a *= max(0, outer-inner);
                }
                if (_CameraFade > .5)
                    color.a *= saturate((i.eyeDepth-_CameraFadeRange.x) /
                        max(1e-5, _CameraFadeRange.y-_CameraFadeRange.x));
                if (_AlphaClip > 0.5) clip(color.a - _Cutoff);
                if (_Lighting > .5) color.rgb = StandardColor(color.rgb, i);
                if (_UntexturedToon > .5)
                {
                    float shade = dot(FutureNormal(i.viewNormal), normalize(float3(-.4,.65,-1)));
                    color.rgb = lerp(_ToonShadow.rgb * _Tint.rgb, color.rgb,
                        smoothstep(_ToonThreshold - .04, _ToonThreshold + .04, shade));
                }
                color.rgb = lerp(color.rgb + tex2D(_EmissionMap, i.emissionUV).rgb * _Emission.rgb * _Tint.rgb * i.color.rgb,
                    color.rgb * _Emission.rgb, _EmissionOnly);
                color.rgb *= lerp(1, color.a, _Premultiply);
                color.rgb = lerp(color.rgb, lerp(half3(1,1,1),color.rgb,color.a), _Modulate);
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                // FUTURE blends perspective and orthographic projections.
                // Clip Z does not represent a consistent distance across that blend.
                UNITY_CALC_FOG_FACTOR_RAW(max(0, i.eyeDepth));
                half3 fogColor = unity_FogColor.rgb * (1 - _Additive);
                color.rgb = lerp(fogColor, color.rgb, lerp(saturate(unityFogFactor), 1, _IgnoreFog));
                #endif
                return color;
            }
            ENDCG
        }
    }
}
