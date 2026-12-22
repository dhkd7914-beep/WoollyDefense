// 사람이 녹아 사라지는 재질. 머리부터 잡음 모양으로 갉아먹히고, 갉아먹히는 가장자리가 HDR로 빛난다.
// _Dissolve 0 = 다 보임, 1 = 다 사라짐. 잡음은 _Origin 기준 월드 좌표 삼면 투영(대본 dissolve[].noise).
// 맞는 몸 덧칠(대본 body[]): _FlashAmt 번쩍임, _RimColor 테두리 빛, _Tint 물들기, _Pattern 1 서리 2 그을림 3 감전 무늬(_PatternMap 삼면 투영).
Shader "VfxForge/Dissolve"
{
    Properties
    {
        _BaseMap ("Base", 2D) = "white" {}
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.3
        _ErodeMap ("Erode Noise", 2D) = "white" {}
        _NoiseScale ("Noise Size (m)", Float) = 0.45
        _Dissolve ("Dissolve", Range(0, 1)) = 0
        _EdgeWidth ("Edge Width", Range(0.001, 0.3)) = 0.07
        [HDR] _EdgeColor ("Edge Color", Color) = (6, 1.2, 0.3, 1)
        _Origin ("Origin (world)", Vector) = (0, 0, 0, 0)
        _Height ("Body Height (m)", Float) = 1.8
        _FlashAmt ("Flash", Range(0, 1)) = 0
        [HDR] _FlashColor ("Flash Color", Color) = (1, 1, 1, 1)
        [HDR] _RimColor ("Rim Color", Color) = (0, 0, 0, 1)
        _RimPow ("Rim Power", Float) = 2.5
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _TintAmt ("Tint Amount", Range(0, 1)) = 0
        _Pattern ("Pattern (0 none 1 frost 2 scorch 3 shock)", Float) = 0
        _PatternMap ("Pattern Map", 2D) = "gray" {}
        _PatternScale ("Pattern Size (m)", Float) = 0.35
        _PatternAmt ("Pattern Amount", Range(0, 1)) = 0
        [HDR] _PatternColor ("Pattern Color", Color) = (1, 1, 1, 1)
        _PatternPhase ("Pattern Phase", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        TEXTURE2D(_BaseMap);  SAMPLER(sampler_BaseMap);
        TEXTURE2D(_ErodeMap); SAMPLER(sampler_ErodeMap);
        TEXTURE2D(_PatternMap); SAMPLER(sampler_PatternMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Smoothness;
            float _NoiseScale;
            half _Dissolve;
            half _EdgeWidth;
            half4 _EdgeColor;
            float4 _Origin;
            float _Height;
            half _FlashAmt; half4 _FlashColor; half4 _RimColor; half _RimPow; half4 _Tint; half _TintAmt;
            half _Pattern; float _PatternScale; half _PatternAmt; half4 _PatternColor; float _PatternPhase;
        CBUFFER_END

        // 녹는 순서 값: 낮을수록 먼저 사라진다. 위쪽이 낮다(머리부터).
        half DissolveField(float3 positionWS, float3 normalWS)
        {
            float3 p = (positionWS - _Origin.xyz) / max(_NoiseScale, 0.01);
            float3 w = pow(abs(normalWS), 4.0); w /= max(w.x + w.y + w.z, 1e-4);
            half n = SAMPLE_TEXTURE2D(_ErodeMap, sampler_ErodeMap, p.yz).r * w.x
                   + SAMPLE_TEXTURE2D(_ErodeMap, sampler_ErodeMap, p.xz).r * w.y
                   + SAMPLE_TEXTURE2D(_ErodeMap, sampler_ErodeMap, p.xy).r * w.z;
            half h = saturate((positionWS.y - _Origin.y) / max(_Height, 0.1));
            return n * 0.7 + (1.0 - h) * 0.3;
        }

        // 0일 때 한 점도 안 지우고, 1일 때 다 지우게 문턱을 늘린다.
        half Threshold() { return lerp(-0.01, 1.01, _Dissolve); }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float2 uv : TEXCOORD2; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                return o;
            }

            half4 frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                float3 n = normalize(i.normalWS) * (front ? 1 : -1);
                half field = DissolveField(i.positionWS, normalize(i.normalWS));
                half t = Threshold();
                clip(field - t);
                half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                Light L = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half ndl = saturate(dot(n, L.direction));
                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                float3 hv = normalize(L.direction + v);
                half spec = pow(saturate(dot(n, hv)), lerp(8.0, 128.0, _Smoothness)) * _Smoothness;
                half3 lit = albedo.rgb * (SampleSH(n) + L.color * ndl * L.shadowAttenuation) + L.color * spec * ndl * L.shadowAttenuation * 0.5;
                // 맞는 몸 덧칠: 물들기 → 무늬 → 테두리 빛 → 번쩍임
                half fres = pow(1.0 - saturate(dot(n, v)), max(_RimPow, 0.1));
                lit = lerp(lit, lit * _Tint.rgb, _TintAmt);
                if (_Pattern > 0.5 && _PatternAmt > 0.001)
                {
                    float3 pp = (i.positionWS - _Origin.xyz) / max(_PatternScale, 0.01);
                    float3 w = pow(abs(normalize(i.normalWS)), 4.0); w /= max(w.x + w.y + w.z, 1e-4);
                    half pv = SAMPLE_TEXTURE2D(_PatternMap, sampler_PatternMap, pp.yz).r * w.x
                            + SAMPLE_TEXTURE2D(_PatternMap, sampler_PatternMap, pp.xz).r * w.y
                            + SAMPLE_TEXTURE2D(_PatternMap, sampler_PatternMap, pp.xy).r * w.z;
                    half pat;
                    if (_Pattern < 1.5) pat = smoothstep(1.0 - _PatternAmt, 1.0 - _PatternAmt + 0.12, pv + fres * 0.35);      // 서리: 반점, 테두리에 더
                    else if (_Pattern < 2.5) pat = smoothstep(1.0 - _PatternAmt, 1.0 - _PatternAmt + 0.2, pv);               // 그을림: 검은 얼룩
                    else pat = (1.0 - smoothstep(0.0, 0.05, abs(frac(pv * 5.0 + _PatternPhase) - 0.5))) * _PatternAmt;        // 감전: 흐르는 실금
                    lit = lerp(lit, _PatternColor.rgb, saturate(pat));
                }
                lit += _RimColor.rgb * fres;
                lit = lerp(lit, _FlashColor.rgb, _FlashAmt);
                half edge = 1.0 - saturate((field - t) / _EdgeWidth);
                edge *= step(0.001, _Dissolve);
                lit = lerp(lit, _EdgeColor.rgb, edge * edge);
                return half4(lit, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                float4 cs = TransformWorldToHClip(ApplyShadowBias(o.positionWS, o.normalWS, _LightDirection));
            #if UNITY_REVERSED_Z
                cs.z = min(cs.z, UNITY_NEAR_CLIP_VALUE);
            #else
                cs.z = max(cs.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                o.positionCS = cs;
                return o;
            }
            half4 frag(Varyings i) : SV_Target { clip(DissolveField(i.positionWS, normalize(i.normalWS)) - Threshold()); return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { clip(DissolveField(i.positionWS, normalize(i.normalWS)) - Threshold()); return 0; }
            ENDHLSL
        }
    }
}
