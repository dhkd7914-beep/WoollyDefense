// 칼날 호 셰이더. 메시 UV.x = 호를 따라 0→1, UV.y = 안→밖.
// 휩쓸기(Custom1.y 또는 _Sweep)보다 큰 UV.x는 보이지 않고, 휩쓸기 앞에 머리 빛을 둔다. 밝은 칼날(더하기)과 먹 칼날(미리 곱한 투명) 모두 그린다.
Shader "VfxForge/Arc"
{
    Properties
    {
        _BaseMap ("Cross Profile", 2D) = "white" {}
        [HDR] _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _ErodeMap ("Erode Noise", 2D) = "white" {}
        _ErodeSoft ("Erode Soft", Range(0.001, 1)) = 0.15
        _ScrollSpeed ("Scroll (xy)", Vector) = (0, 0, 0, 0)
        _SoftFade ("Soft Fade (m)", Float) = 0.5
        _CamPush ("Camera Push (m)", Float) = 0
        _GradientMap ("Gradient Map", 2D) = "white" {}
        _Sweep ("Sweep (no particle)", Range(0, 1)) = 0
        _SweepSoft ("Sweep Edge", Range(0.001, 0.5)) = 0.05
        _HeadGlow ("Head Glow", Float) = 0
        [HDR] _HeadColor ("Head Color", Color) = (1, 1, 1, 1)
        _HeadWidth ("Head Width", Range(0.001, 1)) = 0.15
        _TailFade ("Tail Fade", Range(0, 1)) = 0.5
        _TailCurve ("Tail Fade Curve", Range(0.2, 8)) = 1
        _EdgeFade ("Edge-on Fade", Range(0, 1)) = 0
        _ErodeSweep ("Erode Tail First", Range(0, 1)) = 0
        _Warp ("Streak Warp (v)", Range(0, 0.5)) = 0
        _WarpFreq ("Warp Waves Along", Float) = 3
        _WarpSeed ("Warp Seed", Float) = 0
        _FadeByErode ("Fade By Erode Only", Range(0, 1)) = 0
        [HideInInspector] _SrcBlend ("Src", Float) = 1
        [HideInInspector] _DstBlend ("Dst", Float) = 10
        [HideInInspector] _ZWrite ("ZWrite", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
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
                half _Sweep;
                half _SweepSoft;
                half _HeadGlow;
                half4 _HeadColor;
                half _HeadWidth;
                half _TailFade;
                half _TailCurve;
                half _EdgeFade;
                half _ErodeSweep;
                half _Warp;
                float _WarpFreq;
                float _WarpSeed;
                half _FadeByErode;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uvRaw : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float2 uvErode : TEXCOORD2;
                float2 custom : TEXCOORD3;
                float4 screenPos : TEXCOORD4;
                float3 normalWS : TEXCOORD5;
                float3 positionWS : TEXCOORD6;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 ws = VfxCamPush(TransformObjectToWorld(v.positionOS.xyz), _CamPush);
                o.positionCS = TransformWorldToHClip(ws);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionWS = ws;
                o.color = v.color;
                o.uvRaw = v.uv.xy;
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
                half u = i.uvRaw.x;
                half sweep = max(i.custom.y, _Sweep);
                // 꼬리부터 갉아먹기: 침식 양을 u에 따라 기울인다(꼬리 u=0이 먼저 1에 닿고 머리 u=1이 마지막).
                half erodeAmt = saturate(i.custom.x * (1.0 + _ErodeSweep) - _ErodeSweep * u);
                // 결 일렁임: 결마다(v) 다르게, 길이를 따라(u) 물결치고, 사라지며 더 흐른다.
                float2 uv = i.uv, uvE = i.uvErode;
                if (_Warp > 0.0)
                {
                    float w = (VfxValueNoise(float2(u * _WarpFreq + _WarpSeed, i.uvRaw.y * 4.0 + i.custom.x * 1.5)) - 0.5) * 2.0 * _Warp;
                    uv.y += w; uvE.y += w;
                }
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv);
                half4 c = tex * _BaseColor * i.color;
            #if defined(_GRADIENT)
                c.rgb = SAMPLE_TEXTURE2D(_GradientMap, sampler_GradientMap, float2(saturate(tex.a), 0.5)).rgb * _BaseColor.rgb * i.color.rgb;
            #endif
                // 휩쓸기 앞은 안 보이고, 꼬리 쪽(u=0)은 _TailFade만큼 옅다(_TailCurve가 크면 머리 쪽만 밝고 가운데부터 빨리 옅어진다).
                c.a *= saturate((sweep - u) / max(_SweepSoft, 0.001));
                c.a *= lerp(1.0 - _TailFade, 1.0, pow(saturate(u / max(sweep, 0.001)), max(_TailCurve, 0.01)));
                // 판을 모서리로 볼수록 옅게: 납작한 판 티를 없앤다(메시 베기용).
                float3 vdir = normalize(GetCameraPositionWS() - i.positionWS);
                half facing = abs(dot(normalize(i.normalWS), vdir));
                c.a *= lerp(1.0, saturate(facing * 2.5), _EdgeFade);
                half head = saturate(1.0 - abs(sweep - u) / max(_HeadWidth, 0.001)) * _HeadGlow;
            #if defined(_BLEND_PREMUL)
                // 먹(덮어 그리기): 앞머리에 빛을 더하면 먹이 바랜다. 대신 붓끝에 먹이 고여 덜 비친다.
                c.a = saturate(c.a * (1.0 + head));
            #else
                c.rgb += _HeadColor.rgb * head;
            #endif
            #if defined(_ERODE)
                c.a *= VfxErode(SAMPLE_TEXTURE2D(_ErodeMap, sampler_ErodeMap, uvE).r, erodeAmt, _ErodeSoft);
            #endif
            #if defined(_SOFT)
                c.a *= VfxSoftFade(i.screenPos, i.positionCS.z, _SoftFade);
            #endif
                // 사라지는 동안 시간표가 줄인 알파(1→0)를 침식 양(0→1)으로 되돌린다: 둘 다 사라지기 구간에서 곧게 가므로
                // 1이면 밝기를 지킨 채 침식만으로 사라진다.
                c.a *= lerp(1.0, 1.0 / max(1.0 - i.custom.x, 0.05), _FadeByErode);
                c.rgb = VfxToneAfterPost(c.rgb);
                return VfxBlendOut(c.rgb, saturate(c.a));
            }
            ENDHLSL
        }
    }
}
