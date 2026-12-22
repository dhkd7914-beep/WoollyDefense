// 잔상(분신) 재질: 빛을 더하는 빈 껍데기. 가장자리(프레넬)가 밝고 가운데는 옅다. _Alpha로 지운다.
Shader "VfxForge/Ghost"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1.9, 2.0, 2.2, 1)
        _Rim ("Rim Power", Float) = 2.5
        _Core ("Core", Range(0, 1)) = 0.25
        _Alpha ("Alpha", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Ghost"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Rim;
                half _Core;
                half _Alpha;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 viewWS : TEXCOORD1; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(p);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceViewDir(p);
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                half f = 1.0 - saturate(dot(normalize(i.normalWS), normalize(i.viewWS)));
                half k = (_Core + (1.0 - _Core) * pow(f, max(_Rim, 0.01))) * _Alpha;
                return half4(_Color.rgb * k, 0);
            }
            ENDHLSL
        }
    }
}
