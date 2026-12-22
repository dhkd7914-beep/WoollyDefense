Shader "VfxForge/FlowSheet"
{
    Properties
    {
        _Slope("IlluGen slope",2D)="gray"{}
        _Eddy("IlluGen flow",2D)="gray"{}
        _Grain("IlluGen lace",2D)="gray"{}
        _Deep("Body",Color)=(.015,.20,.31,1)
        _Shallow("Transmission",Color)=(.16,.72,.86,1)
        _Breakup("Tearing",Range(0,2))=1
        _Froth("Foam",Range(0,2))=1
        _Finish("Finish",Float)=0
        _Water("Liquid optics",Range(0,1))=0
        _Roughness("Roughness",Range(.02,1))=.22
        _Current("Advection",Range(-3,3))=1
        _Refraction("Screen refraction",Range(0,2))=0
        _Density("Absorption",Range(.1,5))=1
        _Chop("Ripple strength",Range(0,2))=1
        _FoamTint("Aerated water",Color)=(.84,.97,1,1)
        [PerRendererData] _Age("Local seconds",Float)=0
        [PerRendererData] _Flash("Impact",Float)=0
    }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "Queue"="Transparent+8" "RenderType"="Transparent"}
        Pass
        {
            Tags {"LightMode"="UniversalForwardOnly"}
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Off ZWrite Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            TEXTURE2D(_Slope); SAMPLER(sampler_Slope);
            TEXTURE2D(_Eddy); SAMPLER(sampler_Eddy);
            TEXTURE2D(_Grain); SAMPLER(sampler_Grain);
            CBUFFER_START(UnityPerMaterial)
                float4 _Deep, _Shallow, _FoamTint;
                float _Water,_Roughness,_Current,_Refraction,_Density,_Chop;
                float _Age,_Flash,_Breakup,_Froth,_Finish;
            CBUFFER_END
            float4 _DuelGlow,_DuelPoint;
            struct I {float3 p:POSITION;float3 n:NORMAL;float4 uv:TEXCOORD0;};
            struct O {float4 p:SV_POSITION;float3 n:TEXCOORD0;float4 uv:TEXCOORD1;float3 ws:TEXCOORD2;};
            O vert(I i)
            {
                O o;
                o.ws=TransformObjectToWorld(i.p);
                o.p=TransformWorldToHClip(o.ws);
                o.n=TransformObjectToWorldNormal(i.n);
                o.uv=i.uv;
                return o;
            }
            #define TEX2D_A(uv) SAMPLE_TEXTURE2D(_Slope,sampler_Slope,uv).r
            #define TEX2D_E(uv) SAMPLE_TEXTURE2D(_Eddy,sampler_Eddy,uv).r
            #define TEX2D_B(uv) SAMPLE_TEXTURE2D(_Grain,sampler_Grain,uv).r
            half4 frag(O i):SV_Target
            {
                float4 vfSheet=i.uv;
                float3 vfNormal=i.n;
                float3 vfEye=normalize(_WorldSpaceCameraPos-i.ws);
                #include "FlowSurface.hlsl"
                clip(alpha-.012);
                return half4(color,alpha);
            }
            ENDHLSL
        }
    }
}
