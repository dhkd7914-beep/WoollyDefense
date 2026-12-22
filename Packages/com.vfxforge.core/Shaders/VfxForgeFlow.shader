// 흐르는 잡음 메시 셰이더(shape 겹). 잡음 두 장을 입자 나이(초)로 흘려 곱하고, 문턱·대비·뜨거운 심·양 끝 옅어짐·모서리 옅어짐.
// 흐름은 실시간(_Time)이 아니라 AgePercent / InvStartLifetime이라 찍기마다 같다.
// 정점 흐름: Position, Normal, Color, UV(xy) + Custom1.xy(zw: x 침식), AgePercent + InvStartLifetime(TEXCOORD1.xy).
Shader "VfxForge/Flow"
{
    Properties
    {
        _NoiseMap ("Noise", 2D) = "white" {}
        [HDR] _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _Tiling ("Tiling (uv1, uv2)", Vector) = (2, 1, 3, 2)
        _Flow ("Flow per second (uv1, uv2)", Vector) = (0, -0.6, 0.1, -1.1)
        _Edge ("Edge fade v0, v1", Vector) = (0.15, 0.35, 0, 0)
        _Twist ("Twist (turns at v=1)", Float) = 0
        _Power ("Contrast", Float) = 1.5
        _Cut ("Cut", Range(0, 1)) = 0.15
        _Feather ("Feather", Range(0.01, 1)) = 0.4
        _Hot ("Hot core", Float) = 1
        _Rim ("Rim fade", Float) = 0
        _Steps ("Toon steps (0 off)", Float) = 0
        _Foam ("Foam at cut edge", Float) = 0
        _FoamWidth ("Foam width", Float) = 0.12
        _FoamColor ("Foam color", Color) = (1, 1, 1, 1)
        _CamPush ("Camera Push (m)", Float) = 0
        [HideInInspector] _SrcBlend ("Src", Float) = 5
        [HideInInspector] _DstBlend ("Dst", Float) = 1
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

            #include "VfxForgeCommon.hlsl"

            TEXTURE2D(_NoiseMap); SAMPLER(sampler_NoiseMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _Tiling;
                float4 _Flow;
                float4 _Edge;
                float _Twist;
                float _Power;
                float _Cut;
                float _Feather;
                float _Hot;
                float _Rim;
                float _Steps;
                float _Foam;
                float _FoamWidth;
                half4 _FoamColor;
                float _CamPush;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
                float2 age : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float3 custom : TEXCOORD1;   // x 침식, y 나이(초)
                float3 normalWS : TEXCOORD2;
                float3 viewWS : TEXCOORD3;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(v.positionOS.xyz);
                float3 pushed = VfxCamPush(ws, _CamPush);
                o.positionCS = TransformWorldToHClip(pushed);
                o.color = v.color;
                o.uv = v.uv.xy;
                float seconds = v.age.x / max(v.age.y, 1e-4);
                o.custom = float3(v.uv.z, seconds, 0);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetCameraPositionWS() - ws;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = i.custom.y;
                float2 uv = i.uv;
                float2 tw = float2(uv.y * _Twist, 0);
                float n1 = SAMPLE_TEXTURE2D(_NoiseMap, sampler_NoiseMap, (uv + tw) * _Tiling.xy + _Flow.xy * t).r;
                float n2 = SAMPLE_TEXTURE2D(_NoiseMap, sampler_NoiseMap, (uv + tw * 0.7) * _Tiling.zw + _Flow.zw * t + 0.37).r;
                float n = saturate(n1 * (0.35 + n2 * 1.3));
                n = pow(n, _Power);

                // 옆선 양 끝 옅어짐
                float m = 1;
                if (_Edge.x > 0) m *= smoothstep(0, _Edge.x, uv.y);
                if (_Edge.y > 0) m *= smoothstep(0, _Edge.y, 1 - uv.y);
                n *= m;

                // 문턱: 사라질 때(침식) 문턱이 올라가며 잡음 모양으로 타 없어진다
                float cut = _Cut;
            #if defined(_ERODE)
                cut = lerp(_Cut, 1.0 + _Feather, saturate(i.custom.x));
            #endif
                // 문턱을 넘은 곳도 잡음 짙기를 남겨 결이 보이게(꽉 찬 판이 되지 않게)
                float a = smoothstep(cut, cut + _Feather, n) * saturate(0.25 + n * 1.25);

                if (_Rim > 0)
                {
                    float ndv = abs(dot(normalize(i.normalWS), normalize(i.viewWS)));
                    a *= pow(saturate(ndv), _Rim);
                }
                // 툰: 알파를 계단으로 끊는다(반올림이라 1/(2·steps) 아래는 0 → 칼같은 가장자리)
                if (_Steps > 0) a = round(a * _Steps) / _Steps;

                half3 col = _BaseColor.rgb * i.color.rgb;
                float heat = a * a;
                col = col * (1 + _Hot * heat) + _Hot * heat * heat * 0.6;
                // 물거품: 문턱 바로 위(물과 공기의 경계)를 foam 색으로
                if (_Foam > 0)
                {
                    float f = saturate(1 - (n - cut) / max(_FoamWidth, 1e-3)) * step(0.001, a);
                    if (_Steps > 0) f = step(0.5, f);
                    col = lerp(col, _FoamColor.rgb * _BaseColor.rgb / max(max(_BaseColor.r, _BaseColor.g), max(_BaseColor.b, 1e-3)), saturate(f * _Foam));
                }
                col = VfxToneAfterPost(col);
                return VfxBlendOut(col, saturate(a * i.color.a * _BaseColor.a));
            }
            ENDHLSL
        }
    }
}
