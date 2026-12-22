// 파티클 셰이더. 섞기 넷(투명·더하기·미리 곱한 투명·어둡게 곱하기), 침식, 흐르기, 부드러운 닿기, 카메라 쪽 당기기, 그라데이션.
// 정점 흐름: Position, Color, UV(xy) + Custom1.xy(zw: x 침식, y 휩쓸기).
Shader "VfxForge/Particle"
{
    Properties
    {
        _BaseMap ("Base", 2D) = "white" {}
        [HDR] _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _ErodeMap ("Erode Noise", 2D) = "white" {}
        _ErodeSoft ("Erode Soft", Range(0.001, 1)) = 0.1
        _ScrollSpeed ("Scroll (xy)", Vector) = (0, 0, 0, 0)
        _SoftFade ("Soft Fade (m)", Float) = 0.5
        _CamPush ("Camera Push (m)", Float) = 0
        _GradientMap ("Gradient Map", 2D) = "white" {}
        [HideInInspector] _SrcBlend ("Src", Float) = 5
        [HideInInspector] _DstBlend ("Dst", Float) = 10
        [HideInInspector] _ZWrite ("ZWrite", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _BLEND_ALPHA _BLEND_ADD _BLEND_PREMUL _BLEND_MULTIPLY
            #pragma shader_feature_local _ERODE
            #pragma shader_feature_local _SCROLL
            #pragma shader_feature_local _SOFT
            #pragma shader_feature_local _GRADIENT

            #include "VfxForgeCommon.hlsl"

            TEXTURE2D(_BaseMap);     SAMPLER(sampler_BaseMap);
            TEXTURE2D(_ErodeMap);    SAMPLER(sampler_ErodeMap);
            TEXTURE2D(_GradientMap); SAMPLER(sampler_GradientMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float4 _ErodeMap_ST;
                half _ErodeSoft;
                float4 _ScrollSpeed;
                float _SoftFade;
                float _CamPush;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 uvErode : TEXCOORD1;
                float2 custom : TEXCOORD2;
                float4 screenPos : TEXCOORD3;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 ws = VfxCamPush(TransformObjectToWorld(v.positionOS.xyz), _CamPush);
                o.positionCS = TransformWorldToHClip(ws);
                o.color = v.color;
                float2 uv = TRANSFORM_TEX(v.uv.xy, _BaseMap);
            #if defined(_SCROLL)
                uv += _ScrollSpeed.xy * VfxTime();
            #endif
                o.uv = uv;
                o.uvErode = TRANSFORM_TEX(v.uv.xy, _ErodeMap);
                o.custom = v.uv.zw;
                o.screenPos = ComputeScreenPos(o.positionCS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half4 c = tex * _BaseColor * i.color;
            #if defined(_GRADIENT)
                c.rgb = SAMPLE_TEXTURE2D(_GradientMap, sampler_GradientMap, float2(saturate(tex.a), 0.5)).rgb * _BaseColor.rgb * i.color.rgb;
            #endif
            #if defined(_ERODE)
                c.a *= VfxErode(SAMPLE_TEXTURE2D(_ErodeMap, sampler_ErodeMap, i.uvErode).r, i.custom.x, _ErodeSoft);
            #endif
            #if defined(_SOFT)
                c.a *= VfxSoftFade(i.screenPos, i.positionCS.z, _SoftFade);
            #endif
                c.rgb = VfxToneAfterPost(c.rgb);
                return VfxBlendOut(c.rgb, saturate(c.a));
            }
            ENDHLSL
        }
    }
}
