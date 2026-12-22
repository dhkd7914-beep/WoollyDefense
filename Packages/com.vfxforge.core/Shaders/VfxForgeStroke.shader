Shader "VfxForge/Stroke"
{
    Properties
    {
        _Intensity ("Intensity", Float) = 1
        _Draw ("Draw fraction", Range(0,1)) = 0
        [HideInInspector] _Cull ("Cull", Float) = 2
        [HideInInspector] _Ribbon ("Ribbon", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "VfxForgeCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Intensity;
                float _Draw;
                float _Ribbon;
                float _Cull;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
                float2 age : TEXCOORD1;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float3 path : TEXCOORD0;
            };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.path = float3(v.uv.x, v.age.x, v.uv.y);
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                // 수명에 비례해 앞 끝만 부드럽게 열고 완성된 뒤에는 끝 단면까지 모두 보인다.
                float u = i.path.x;
                float front = _Draw > 0 ? saturate(i.path.y / max(_Draw, 1e-5)) : 1;
                float mask = saturate((front * 1.025 - u) / 0.025);
                if (_Ribbon > 0.5)
                {
                    float edge = min(i.path.z, 14 * min(u, 1-u));
                    mask *= 0.14 + 0.86 * pow(saturate(1 - edge), 5);
                }
                return half4(VfxToneAfterPost(i.color.rgb * _Intensity), i.color.a * mask);
            }
            ENDHLSL
        }
    }
}
