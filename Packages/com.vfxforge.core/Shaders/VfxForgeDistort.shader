// 화면 왜곡(열기·충격파). 불투명까지 그린 화면(_CameraOpaqueTexture)을 판 가운데에서 바깥으로 밀어 다시 그린다.
// URP 설정의 Opaque Texture가 켜져 있어야 보인다. 텍스처 알파 = 왜곡 모양, r = 밀기 세기 흔들림, 정점 알파 = 세기.
// 정점 흐름: Position, Color, UV(xy) + Custom1.xy(zw: x 침식).
Shader "VfxForge/Distort"
{
    Properties
    {
        _BaseMap ("Mask", 2D) = "white" {}
        [HDR] _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Distort ("Strength (screen UV)", Float) = 0.03
        _ErodeMap ("Erode Noise", 2D) = "white" {}
        _ErodeSoft ("Erode Soft", Range(0.001, 1)) = 0.1
        _ScrollSpeed ("Scroll (xy)", Vector) = (0, 0, 0, 0)
        _SoftFade ("Soft Fade (m)", Float) = 0.5
        _CamPush ("Camera Push (m)", Float) = 0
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
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ERODE
            #pragma shader_feature_local _SCROLL
            #pragma shader_feature_local _SOFT

            #include "VfxForgeCommon.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            TEXTURE2D(_BaseMap);  SAMPLER(sampler_BaseMap);
            TEXTURE2D(_ErodeMap); SAMPLER(sampler_ErodeMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _Distort;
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
                float2 uvRaw : TEXCOORD1;
                float2 uvErode : TEXCOORD2;
                float2 custom : TEXCOORD3;
                float4 screenPos : TEXCOORD4;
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
                o.uvRaw = v.uv.xy;
                o.uvErode = TRANSFORM_TEX(v.uv.xy, _ErodeMap);
                o.custom = v.uv.zw;
                o.screenPos = ComputeScreenPos(o.positionCS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half mask = tex.a * i.color.a;
            #if defined(_ERODE)
                mask *= VfxErode(SAMPLE_TEXTURE2D(_ErodeMap, sampler_ErodeMap, i.uvErode).r, i.custom.x, _ErodeSoft);
            #endif
            #if defined(_SOFT)
                mask *= VfxSoftFade(i.screenPos, i.positionCS.z, _SoftFade);
            #endif
                float2 d = i.uvRaw - 0.5;
                float len = length(d);
                float2 dir = len > 1e-4 ? d / len : float2(0, 0);
                float2 suv = GetNormalizedScreenSpaceUV(i.positionCS);
                float2 off = dir * (_Distort * mask * lerp(0.6, 1.0, tex.r));
                off.x *= _ScreenParams.y / _ScreenParams.x;
                half3 col = SampleSceneColor(suv + off) * lerp(half3(1, 1, 1), _BaseColor.rgb * i.color.rgb, saturate(mask));
                return half4(col, saturate(mask * 4.0));
            }
            ENDHLSL
        }
    }
}
