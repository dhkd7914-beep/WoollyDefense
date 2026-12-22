// 얼음 결정 셰이더(crystal 겹, ice 재질을 입힌 shape 겹).
// 색 띠: 정면(두꺼운 곳) 짙은 파랑 → 몸 청록 → 가장자리 흰 테두리. 가장자리 밝힘(프레넬)을 불투명도에도 더해 테두리가 비지 않는다.
// 속 금 두 장을 시선 따라 밀어 깊이를 흉내 내고(_InnerMap), 깨지기 전 겉금이 칸 값 차례로 자란다(_CrackMap B, _CrackGrow).
// 시간은 Flow처럼 입자 나이(AgePercent / InvStartLifetime)라 찍을 때마다 같다. _CrackTime > 0이면 수명 끝 그 초 동안 금이 저절로 자란다.
// 정점 흐름: Position, Normal, Color, UV(xy) + Custom1.xy(zw), AgePercent + InvStartLifetime(TEXCOORD1.xy).
Shader "VfxForge/Ice"
{
    Properties
    {
        _Deep ("Deep color", Color) = (0.03, 0.14, 0.36, 1)
        _Body ("Body color", Color) = (0.25, 0.62, 0.92, 1)
        [HDR] _Rim ("Rim color", Color) = (0.82, 1.18, 1.2, 1)
        _Fresnel ("Fresnel power", Float) = 2.5
        _RimPow ("Rim intensity", Float) = 1.2
        _Alpha ("Alpha", Range(0, 1)) = 0.55
        _AlphaFresnel ("Alpha from fresnel", Range(0, 1)) = 0.45
        _Tiling ("Map tiling (u, v)", Vector) = (2, 3, 0, 0)
        _InnerMap ("Inner cracks (R coarse, G fine)", 2D) = "black" {}
        _InnerDepth ("Inner depth (layer 1, layer 2, layer 2 tiling, strength)", Vector) = (-0.2, -1.0, 2, 0.6)
        _CrackMap ("Surface cracks (R line, B order)", 2D) = "black" {}
        _CrackGrow ("Crack grow", Range(0, 1)) = 0
        _CrackTime ("Crack seconds before end of life", Float) = 0
        _Refract ("Refract", Float) = 0.02
        _SparkleMap ("Sparkle (RGB dir, A point)", 2D) = "black" {}
        _SparkleCut ("Sparkle cut", Range(0, 1)) = 0.96
        _Sparkle ("Sparkle intensity", Float) = 4
        _Glow ("Glow (base, burst, decay per second)", Vector) = (0.24, 1.4, 3.5, 0)
        _Sweep ("Sweep (start s, duration s, gain, width)", Vector) = (0.15, 0.25, 1.5, 0.12)
        _Frost ("Frost (amount, tip)", Vector) = (0, 0.3, 0, 0)
        _FrostMap ("Frost", 2D) = "black" {}
        _Flash ("White flash seconds at birth", Float) = 0
        _CamPush ("Camera Push (m)", Float) = 0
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
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _BLEND_ALPHA _BLEND_ADD _BLEND_PREMUL _BLEND_MULTIPLY
            #pragma shader_feature_local _FACET
            #pragma shader_feature_local _REFRACT

            #include "VfxForgeCommon.hlsl"
            #if defined(_REFRACT)
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #endif

            TEXTURE2D(_InnerMap); SAMPLER(sampler_InnerMap);
            TEXTURE2D(_CrackMap); SAMPLER(sampler_CrackMap);
            TEXTURE2D(_SparkleMap); SAMPLER(sampler_SparkleMap);
            TEXTURE2D(_FrostMap); SAMPLER(sampler_FrostMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _Deep;
                half4 _Body;
                half4 _Rim;
                float _Fresnel;
                float _RimPow;
                float _Alpha;
                float _AlphaFresnel;
                float4 _Tiling;
                float4 _InnerDepth;
                float _CrackGrow;
                float _CrackTime;
                float _Refract;
                float _SparkleCut;
                float _Sparkle;
                float4 _Glow;
                float4 _Sweep;
                float4 _Frost;
                float _Flash;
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
                float2 time : TEXCOORD1;     // x 나이(초), y 남은 수명(초)
                float3 normalWS : TEXCOORD2;
                float3 positionWS : TEXCOORD3;
                float4 screenPos : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(v.positionOS.xyz);
                float3 pushed = VfxCamPush(ws, _CamPush);
                o.positionCS = TransformWorldToHClip(pushed);
                o.color = v.color;
                o.uv = v.uv.xy;
                float inv = max(v.age.y, 1e-4);
                o.time = float2(v.age.x / inv, (1 - v.age.x) / inv);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionWS = ws;
                o.screenPos = ComputeScreenPos(o.positionCS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float age = i.time.x, left = i.time.y;
                float3 V = normalize(GetCameraPositionWS() - i.positionWS);
                float3 N = normalize(i.normalWS);
            #if defined(_FACET)
                // 매끈한 메시도 화면 미분으로 삼각형 면 노멀을 얻어 각지게
                N = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
            #endif
                if (dot(N, V) < 0) N = -N;
                float ndv = saturate(dot(N, V));
                float fres = pow(1 - ndv, _Fresnel);

                // 속 금: 면 위 두 방향(T, B)으로 시선을 옮겨 깊이 다른 두 장을 읽는다(시선에 따라 어긋나 표면 아래로 보인다)
                float3 T = normalize(cross(abs(N.y) < 0.95 ? float3(0, 1, 0) : float3(1, 0, 0), N));
                float3 B = cross(N, T);
                float2 vt = float2(dot(V, T), dot(V, B));
                float2 uv = i.uv * _Tiling.xy;
                float in1 = SAMPLE_TEXTURE2D(_InnerMap, sampler_InnerMap, uv + vt * _InnerDepth.x * 0.15).g;
                float in2 = SAMPLE_TEXTURE2D(_InnerMap, sampler_InnerMap, uv * _InnerDepth.z + 0.37 + vt * _InnerDepth.y * 0.15).r;
                float inner = (in1 * 0.55 + in2 * 0.45) * _InnerDepth.w;

                // 색 띠: 정면일수록 두꺼워 짙다
                half3 col = lerp(_Body.rgb, _Deep.rgb, smoothstep(0.3, 1.0, ndv));
                col += inner * (_Body.rgb * 0.9 + 0.2);
                col = lerp(col, _Rim.rgb, saturate(fres * _RimPow));

                // 속빛: 갓 솟을 때 밝았다 가라앉는다
                float glow = _Glow.x + _Glow.y * exp(-_Glow.z * age);
                col += _Body.rgb * glow * 0.6 + _Rim.rgb * glow * fres * 0.4;

                // 빛 쓸기: 한 번 밑에서 끝으로 지나간다
                if (_Sweep.y > 0)
                {
                    float s = (age - _Sweep.x) / _Sweep.y;
                    float band = 1 - smoothstep(0, max(_Sweep.w, 1e-3), abs(i.uv.y - (s * 1.3 - 0.15)));
                    col += _Rim.rgb * _Sweep.z * band * step(0, s) * step(s, 1);
                }

                // 겉금 자람: 칸 값(B)이 자람보다 작은 칸의 경계부터 보인다. 다 자라면 하얗게 질린다(깨짐 예고)
                float crack = _CrackGrow;
                if (_CrackTime > 0) crack = max(crack, pow(saturate(1 - left / _CrackTime), 0.7));
                float4 cm = SAMPLE_TEXTURE2D(_CrackMap, sampler_CrackMap, uv);
                float cracks = cm.r * step(cm.b, crack * 1.02) * step(0.001, crack);
                col = lerp(col, half3(1.5, 1.65, 1.7), cracks);
                col += smoothstep(0.75, 1.0, crack) * 1.2;

                // 반짝임: 드문 점의 방향이 (살짝 흔들리는) 시선과 맞을 때만
                float4 sp = SAMPLE_TEXTURE2D(_SparkleMap, sampler_SparkleMap, uv * 1.5);
                float3 dir = normalize(sp.rgb * 2 - 1 + 1e-4);
                float3 jig = normalize(V + float3(sin(age * 6.1), cos(age * 4.3), sin(age * 5.2 + 1.3)) * 0.35);
                float glint = smoothstep(_SparkleCut, 1.0, dot(dir, jig)) * sp.a;
                col += glint * _Sparkle;

                // 서리: 양만큼 + 끝 쪽(v 위) 서리
                float fr = SAMPLE_TEXTURE2D(_FrostMap, sampler_FrostMap, uv * 0.5).a;
                float cover = saturate(_Frost.x + _Frost.y * smoothstep(0.7, 1.0, i.uv.y));
                float frost = saturate(fr * 2.5) * cover;
                col = lerp(col, half3(0.86, 0.95, 1.0) * 1.1, frost * 0.85);

                // 태어날 때 흰 번쩍(조각의 첫 두어 장)
                if (_Flash > 0) col = lerp(col, half3(1.7, 1.8, 1.9), saturate(1 - age / _Flash));

                col *= i.color.rgb;
                float a = saturate(_Alpha + _AlphaFresnel * fres + cracks * 0.3 + frost * 0.4 + glint) * i.color.a;
            #if defined(_REFRACT)
                // 뒤 화면을 노멀만큼 비틀어 얼음 몸 색으로 물들여 깐다(알파 대신 섞어서 그린다)
                float2 suv = i.screenPos.xy / max(i.screenPos.w, 1e-5);
                float3 nv = mul((float3x3)UNITY_MATRIX_V, N);
                half3 bg = SampleSceneColor(suv + nv.xy * _Refract);
                col = lerp(bg * lerp(half3(1, 1, 1), _Body.rgb * 1.4, 0.35), col, a);
                a = i.color.a;
            #endif
                col = VfxToneAfterPost(col);
                return VfxBlendOut(col, saturate(a));
            }
            ENDHLSL
        }
    }
}
