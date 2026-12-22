// 화면 겹(screen 종류). 정점을 클립 공간 사각형으로 바로 내보내 카메라·겹 자리와 상관없이 화면 전체에 그린다.
// _Mode 0 impact_bw: 불투명까지 그린 화면을 밝기 문턱으로 흑백(만화 타격 컷). 1 radial_lines: 가운데로 모이는 집중선.
// 2 vignette: 가장자리를 색으로 덮는다. 3 ca: 색수차(빨강·파랑을 가운데에서 바깥으로 어긋나게).
// impact_bw·ca는 URP 설정의 Opaque Texture가 켜져 있어야 한다(꺼져 있으면 회색 화면). 정점 알파 = 세기(겹 곡선).
Shader "VfxForge/Screen"
{
    Properties
    {
        _Mode ("Mode", Float) = 2
        _Inner ("Inner (0 center ~ 1 corner)", Range(0, 1)) = 0.45
        _Width ("Line Width", Range(0.01, 1)) = 0.35
        _Lines ("Lines", Float) = 40
        _Offset ("CA Offset (screen UV)", Float) = 0.01
        _Threshold ("BW Threshold", Range(0, 1)) = 0.35
        _Invert ("BW Invert", Float) = 0
        _Seed ("Seed", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+100" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off ZTest Always Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Mode, _Inner, _Width, _Lines, _Offset, _Threshold, _Invert, _Seed;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = float4(v.uv * 2.0 - 1.0, 0.5, 1.0);
                o.color = v.color;
                return o;
            }

            float Hash(float x) { return frac(sin(x * 12.9898 + _Seed * 78.233) * 43758.5453); }

            half4 frag(Varyings i) : SV_Target
            {
                float2 suv = GetNormalizedScreenSpaceUV(i.positionCS);
                float aspect = _ScreenParams.x / max(_ScreenParams.y, 1.0);
                float2 c = (suv - 0.5) * float2(aspect, 1.0);
                float r = length(c) / length(float2(0.5 * aspect, 0.5));   // 0 가운데 ~ 1 귀퉁이
                half a = i.color.a;
                if (_Mode < 0.5)
                {
                    half3 col = SampleSceneColor(suv);
                #if !UNITY_COLORSPACE_GAMMA
                    col = LinearToSRGB(saturate(col));   // 문턱은 눈에 보이는 밝기로
                #endif
                    half lum = dot(col, half3(0.299, 0.587, 0.114));
                    half bw = step(_Threshold, lum);
                    bw = lerp(bw, 1.0 - bw, step(0.5, _Invert));
                    return half4(bw * i.color.rgb, a);
                }
                if (_Mode < 1.5)
                {
                    float ang = atan2(c.y, c.x) / 6.2831853 + 0.5;
                    float n = max(_Lines, 1.0);
                    float cell = floor(ang * n);
                    float rnd = Hash(cell);
                    float thick = _Width * (0.3 + 0.7 * rnd) * 0.5;
                    half stroke = step(abs(frac(ang * n) - 0.5), thick);
                    float start = _Inner + (1.0 - _Inner) * 0.35 * Hash(cell + 17.0);
                    half mask = smoothstep(start, start + 0.12, r);
                    return half4(i.color.rgb, a * stroke * mask);
                }
                if (_Mode < 2.5)
                    return half4(i.color.rgb, a * smoothstep(_Inner, 1.0, r));
                float2 d = (suv - 0.5) * _Offset * 2.0;
                half3 ca = half3(SampleSceneColor(suv + d).r, SampleSceneColor(suv).g, SampleSceneColor(suv - d).b);
                return half4(ca, a * saturate(0.25 + smoothstep(0.0, 1.0, r)));
            }
            ENDHLSL
        }
    }
}
