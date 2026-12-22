Shader "WoollyDefense/FieldEdge"
{
    Properties
    {
        [PerRendererData] _MainTex ("Field", 2D) = "white" {}
        _FieldScale ("Viewport", Vector) = (1, 1, 0, 0)
        _StoneRect ("Stone bounds", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma multi_compile_local _ FIELD_STONE
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float4 _FieldScale, _StoneRect;
            struct FieldInput { float4 position : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct FieldVertex { float4 position : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };

            FieldVertex vert(FieldInput v)
            {
                FieldVertex o;
                o.position = UnityObjectToClipPos(v.position);
                o.color = v.color;
                o.uv = (v.uv - float2(.5, 0)) * _FieldScale.xy + float2(.5, 0);
                return o;
            }

            half4 frag(FieldVertex i) : SV_Target
            {
                #if defined(FIELD_STONE)
                // 타일맵의 위치와 승급 색을 그대로 사용하고, 돌 모서리의 잔디만 가린다.
                float2 p = abs(i.uv * _MainTex_TexelSize.zw - _StoneRect.xy);
                float2 corner = max(0, p - _StoneRect.zw + 16);
                half alpha = 1 - smoothstep(14.5, 16, length(corner));
                return half4(tex2D(_MainTex, i.uv).rgb * i.color.rgb, i.color.a * alpha);
                #else
                // 원화의 바깥에서만 가장자리 색을 부드럽게 이어서 상단과 양옆의 여백을 채운다.
                float2 edge = float2(abs(i.uv.x - .5) - .5, i.uv.y - 1) * _MainTex_TexelSize.zw;
                float2 feather = max(0, edge + float2(26, 48) * _FieldScale.zw);
                float outside = max(feather.x, feather.y);
                float2 uv = saturate(i.uv) * 2 - i.uv;
                float level = min(7.5, log2(1 + outside * .52));
                half3 color = tex2Dlod(_MainTex, float4(uv, 0, level)).rgb;
                return half4(color * (1 - .49 * smoothstep(0, 230, outside)), 1);
                #endif
            }
            ENDCG
        }
    }
}
