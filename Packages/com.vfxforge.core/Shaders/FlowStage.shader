Shader "VfxForge/FlowStage"
{
    Properties { _Part("Part",Float)=1 }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "Queue"="Geometry"}
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Part;
            CBUFFER_END
            struct Input {float3 p:POSITION;float3 n:NORMAL;};
            struct Output {float4 p:SV_POSITION;float3 n:TEXCOORD0;float3 world:TEXCOORD1;};
            Output vert(Input i)
            {
                Output o;
                o.p=TransformObjectToHClip(i.p);
                o.world=TransformObjectToWorld(i.p);
                o.n=TransformObjectToWorldNormal(i.n);
                return o;
            }
            half4 frag(Output i):SV_Target
            {
                float3 n=SafeNormalize(i.n);
                float3 view=SafeNormalize(_WorldSpaceCameraPos-i.world);
                float rim=pow(1-saturate(abs(dot(view,n))),3);
                float diff=saturate(dot(n,normalize(float3(-.73,.68,.52))));
                float gloss=pow(saturate(dot(normalize(view+normalize(float3(-.56,.67,.3))),n)),18);
                float3 ink=_Part<1.5?float3(.035,.38,.42):(_Part<2.5?float3(.68,.115,.074):float3(.37,.47,.61));
                float3 c=ink*(.28+.87*diff)+(.075+ink*.46)*rim+(.068+.28*diff)*gloss;
                if(_Part>3.5)
                {
                    float radius=length(i.world.xz);
                    float edge=smoothstep(.0,.04,abs(radius-2.6));
                    float ring=1-smoothstep(.8,.96,abs(frac(radius+.5)*2-1));
                    c=float3(.004,.007,.014)+exp(-.16*radius*radius)*float3(.019,.023,.037);
                    c+=(1-edge)*float3(.036,.081,.103)+ring*.001;
                }
                return half4(c,1);
            }
            ENDHLSL
        }
    }
}
