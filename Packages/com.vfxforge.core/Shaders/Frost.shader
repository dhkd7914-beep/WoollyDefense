Shader "VfxForge/Frost"
{
    Properties
    {
        _Fault("IlluGen faults",2D)="black"{}
        _Fibre("IlluGen fibres",2D)="grey"{}
        [PerRendererData] _Growth("Reach glow age thaw",Vector)=(1.2,.6,1.91,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            ZWrite On
            Cull Back
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Fault); SAMPLER(sampler_Fault);
            TEXTURE2D(_Fibre); SAMPLER(sampler_Fibre);
            CBUFFER_START(UnityPerMaterial)
                float4 _Growth;
            CBUFFER_END
            struct I {float3 p:POSITION;float3 n:NORMAL;float4 uv:TEXCOORD0;};
            struct V {float4 pos:SV_POSITION; float3 p:TEXCOORD0;float4 uv:TEXCOORD1;float3 n:TEXCOORD2;};
            V vert(I i)
            {
                V o;o.p=i.p;o.uv=i.uv;o.n=TransformObjectToWorldNormal(i.n);o.pos=TransformObjectToHClip(i.p);return o;
            }
            half4 frag(V i):SV_Target
            {
                float main=1-step(.5,i.uv.w);
                float3 fault=SAMPLE_TEXTURE2D(_Fault,sampler_Fault,i.p.xy*.153+.5).rgb;
                float3 fibre=SAMPLE_TEXTURE2D(_Fibre,sampler_Fibre,i.uv.xy*float2(.17,.32)+i.p.z*.06+.2).rgb;
                float vein=saturate(fault.r*3+fault.g*.38);
                float thread=saturate(fibre.r*1.4);
                float d=_Growth.x-i.uv.z+.022*vein+.007*thread-.015;
                clip(d+main);
                float3 n=normalize(i.n);
                float fac=saturate(.46+.52*dot(n,float3(-.65,.74,-.25)));
                float rim=pow(saturate(1-abs(n.z)),2);
                float edge=1-smoothstep(.005,.034,min(i.uv.x,1-i.uv.x));
                float3 deep=lerp(float3(.035,.022,.18),float3(.015,.49,.81),fac*fac+.21*thread);
                float3 body=lerp(deep,float3(.39,.17,.94),saturate(-n.y*.81+rim*.32));
                float gate=smoothstep(-.085,.05,_Growth.x-length(i.p.xy)*.61);
                float flash=exp(-35*abs(d))*(1-main)+main*exp(-24*abs(_Growth.x-.46*length(i.p)));
                float glint=pow(saturate(dot(n,normalize(float3(.57*sin(_Growth.z*6),.48,-.8)))),20);
                float3 c=body*(1+thread*.63-main*.31)+float3(.32,.63,.96)*(rim+.26*edge+.13*thread);
                c+=float3(.39,1.25,1.58)*vein*gate*_Growth.y*(1.1+main*.65);
                c+=float3(.8,.9,1.5)*(glint+flash*.61+max(0,_Growth.y-.65)*(.49+.46*thread));
                c+=float3(1.85,1.16,.62)*edge*(main+glint);
                return half4(c*float3(.19,.24,.34)+.52*max(0,_Growth.y-.61),1);
            }
            ENDHLSL
        }
    }
}
