Shader "VfxForge/Tide"
{
    Properties
    {
        _SaltFlow("Current",2D)="gray"{}
        _SurfLace("Foam",2D)="gray"{}
        _SeaCaustic("Caustic",2D)="gray"{}
        [PerRendererData] _FlowTime("Seconds",Float)=0
    }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "Queue"="Geometry+30" "RenderType"="Opaque"}
        Pass
        {
            Tags {"LightMode"="UniversalForwardOnly"}
            ZWrite On
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_SaltFlow); SAMPLER(sampler_SaltFlow);
            TEXTURE2D(_SurfLace); SAMPLER(sampler_SurfLace);
            TEXTURE2D(_SeaCaustic); SAMPLER(sampler_SeaCaustic);
            CBUFFER_START(UnityPerMaterial)
                float _FlowTime;
            CBUFFER_END
            struct I{float3 p:POSITION;float3 n:NORMAL;float4 uv:TEXCOORD0;};
            struct V{float4 pos:SV_POSITION;float3 normal:TEXCOORD0;float4 data:TEXCOORD1;float3 ws:TEXCOORD2;};
            V vert(I i)
            {
                V o;
                o.ws=TransformObjectToWorld(i.p);
                o.pos=TransformWorldToHClip(o.ws);
                o.normal=TransformObjectToWorldNormal(i.n);
                o.data=i.uv;
                return o;
            }
            half4 frag(V i):SV_Target
            {
                float t=_FlowTime,u=i.data.x,v=i.data.y,id=i.data.z,seed=i.data.w;
                float3 n=SafeNormalize(i.normal);
                float3 dir=GetWorldSpaceNormalizeViewDir(i.ws);
                float view=saturate(abs(dot(n,dir)));
                float rim=pow(1-view,2);
                float light=saturate(dot(n,normalize(float3(-.45,.82,-.43)))*.5+.5);
                float spec=pow(saturate(dot(n,normalize(dir+float3(-.55,.8,-.21)))),29);
                float shift=v+.092*sin(4.2*u-7*t+8*seed);
                float flow=SAMPLE_TEXTURE2D(_SaltFlow,sampler_SaltFlow,frac(float2(u*.29-.73*t+seed,shift))).r;
                float l=SAMPLE_TEXTURE2D(_SurfLace,sampler_SurfLace,frac(float2(.4*u-.98*t+seed,v+flow*.22))).g;
                float c=SAMPLE_TEXTURE2D(_SeaCaustic,sampler_SeaCaustic,frac(float2(u*.37-t*.49+.02*flow,2*v+.05*l))).r;
                float3 white=float3(.64,1.32,1.6);
                float3 gold=float3(1.32,.715,.137);
                float3 deep=float3(.002,.030,.121);
                float3 lagoon=float3(.014,.61,.78);
                float ribbon=sin(6.283*(v*4+.18*flow+.07*u-.12*t));
                float cap=smoothstep(.64,.96,.44*l+.16*c+.41*light+.24*ribbon);
                float3 rgb=lerp(deep,lagoon,saturate(.65*light*light+.34*flow+.12*ribbon+.19*c));
                rgb=lerp(rgb,white,.76*cap)+white*(.55*rim+.17*smoothstep(.6,.94,c)+.93*spec);
                if(id>.5 && id<1.5) rgb=lerp(lagoon,white,.53+.34*flow+.38*spec);
                if(id>1.5 && id<2.5)
                {
                    float wave=frac(u*.62-.55*t);
                    float cut=smoothstep(.742,.749,v)*(1-smoothstep(.958,.989,v));
                    rgb=lerp(float3(.014,.072,.17),float3(.087,.48,.59),cut);
                    rgb+=white*(.047+.72*step(.965,wave)*light+.17*c+.43*rim+.47*spec);
                }
                if(id>2.5 && id<3.5) rgb=gold*(.29+.77*light+.24*flow)+float3(1,.92,.72)*(.89*spec+.27*rim);
                if(id>3.5 && id<4.5) rgb=deep*(.17+.4*light);
                if(id>4.5 && id<5.5) rgb=white*(.51+.46*light+.29*rim+.32*spec);
                if(id>5.5 && id<6.5)
                {
                    // Offset scale courses. The ridge curves along the stream.
                    float x=v*18;
                    float scallop=abs(frac(x)-.5);
                    float plate=frac(6.1*u+1.95*scallop*scallop+floor(x)*.5);
                    float border=smoothstep(.86,.99,plate);
                    rgb=lerp(deep,rgb,.49+.43*plate);
                    rgb+=float3(.14,.60,.55)*border*(.22+.65*light)+white*(.075*flow+.14*rim);
                }
                if(id>6.5 && id<7.5) rgb=lerp(float3(.032,.24,.34),float3(.47,1.04,.94),light*.58+.30*flow+.3*smoothstep(.78,.94,frac(6.1*u)));
                if(id>7.5) rgb=float3(3.8,1.53,.073);
                return half4(rgb,1);
            }
            ENDHLSL
        }
    }
}
