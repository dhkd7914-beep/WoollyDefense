Shader "VfxForge/Leviathan"
{
    Properties
    {
        _Mode ("Surface",Float) = 0
        _Age ("Local age",Float) = 0
        _Alpha ("Opacity",Float) = 1
        _Phase ("Wave",Float) = 0
        _Write ("Write Depth",Float) = 1
        _SaltFlow ("Current",2D) = "white" {}
        _SeaCaustic ("Caustics",2D) = "white" {}
        _SurfLace ("Spindrift",2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+40" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite [_Write]
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_SeaCaustic); SAMPLER(sampler_SeaCaustic);
            TEXTURE2D(_SaltFlow); SAMPLER(sampler_SaltFlow);
            TEXTURE2D(_SurfLace); SAMPLER(sampler_SurfLace);
            CBUFFER_START(UnityPerMaterial)
            float _Mode, _Age, _Phase, _Alpha, _Write;
            CBUFFER_END
            struct VertIn { float3 pos:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; float2 part:TEXCOORD1; };
            struct Vary
            {
                float4 clipPos:SV_POSITION;
                float3 ws:TEXCOORD0;
                float3 norm:TEXCOORD1;
                float3 rest:TEXCOORD2;
                float2 part:TEXCOORD3;
                float2 uv:TEXCOORD4;
            };
            Vary Vert(VertIn v)
            {
                Vary o;
                float3 p=v.pos;
                o.rest=p; o.uv=v.uv; o.part=v.part;
                float3 n=v.normal;
                if (_Mode<2.5)
                {
                    float beat=_Age*3.78;
                    if (abs(v.part.x-1)<.3)
                    {
                        float s,c;
                        sincos(.43*sin(beat+.55)-.17,s,c);
                        float2 d=float2(abs(p.x)-.92,p.y+.31);
                        p.xy=float2(sign(p.x)*(.92+c*d.x-s*d.y),-.31+s*d.x+c*d.y);
                        n.xy=float2(c*n.x-sign(p.x)*s*n.y,sign(p.x)*s*n.x+c*n.y);
                    }
                    float tail=saturate((-p.z+.39)*.206);
                    float slope = -.064*p.z-.34*tail*sin(beat+.46*p.z);
                    p.y+=-.032*p.z*p.z+.88*tail*tail*sin(beat+.46*p.z);
                    n.z-=slope*n.y;
                }
                else if (_Mode>3.5)
                {
                    float a = 46*v.uv.y+_Age*4;
                    p.y *= 1+.063*sin(a)+.027*sin(2.56*a);
                    if (_Mode>4.5) p.y -= .24*_Phase*_Phase;
                }
                o.ws=TransformObjectToWorld(p);
                o.clipPos=TransformWorldToHClip(o.ws);
                o.norm=TransformObjectToWorldNormal(n);
                return o;
            }
            float4 Frag(Vary i):SV_Target
            {
                float3 p=i.rest;
                float t=_Age;
                float3 view=normalize(_WorldSpaceCameraPos.xyz-i.ws);
                float3 n=normalize(i.norm);
                float rim=pow(1-saturate(abs(dot(view,n))),3.4);
                if (_Mode<2.5)
                {
                    if (_Mode<.5) clip(i.ws.y+.003);
                    float2 uv=float2(.18*p.z,.21*p.y+.13*abs(p.x));
                    float marbling=SAMPLE_TEXTURE2D(_SeaCaustic,sampler_SeaCaustic,uv+float2(.025*t,.05*t)).r;
                    float flow=SAMPLE_TEXTURE2D(_SaltFlow,sampler_SaltFlow,uv*1.4-float2(.077*t,.12*t)).r;
                    if(_Mode>1.5)
                        return float4(float3(.002,.025,.057)+float3(.018,.27,.43)*(marbling+.021+.17*abs(p.x)),_Alpha*.52);
                    float key=saturate(.36+.57*dot(n,normalize(float3(.5,.8,.54))));
                    float gloss=pow(saturate(dot(n,normalize(view+float3(-.37,.84,.43)))),33);
                    float3 blue=lerp(float3(.002,.005,.036),float3(.007,.129,.21),key);
                    float3 white=lerp(float3(.105,.34,.54),float3(.71,.97,1.08),key);
                    float3 gilt=float3(2.33,1.32,.345);
                    float3 lightSea=float3(.1,1.35,1.84);
                    float3 albedo=blue+lightSea*(.31*marbling+.029*flow);
                    float id=i.part.x;
                    if (id<.5)
                    {
                        float u=i.part.y;
                        // The jaw line widens at the corner. Throat folds fan out to either side.
                        float jaw = .13-.42*smoothstep(.03,.214,u)+.083*smoothstep(.22,.37,u);
                        float edge=p.y-jaw+.032*sin(21*u);
                        float belly = 1-smoothstep(-.047,.008,edge+.23*smoothstep(.38,.62,u));
                        float folds=cos(39*atan2(abs(p.x),max(.12,-p.y)+.54)-.16*p.z);
                        white*=1-.42*smoothstep(.55,.97,folds)*(1-smoothstep(.4,.67,u));
                        albedo=lerp(albedo,white,belly);
                        albedo=lerp(albedo,float3(.002,.007,.028),(1-smoothstep(.022,.042,abs(edge)))*(1-smoothstep(.21,.24,u)));
                        float wave=.132*sin(12*u+.16)+.047*sin(37*u);
                        float tracery=abs(p.y-.09-wave);
                        float flare=smoothstep(.19,.34,u)*(1-smoothstep(.71,.97,u));
                        albedo+=gilt*flare*(1-smoothstep(.008,.028,tracery));
                        albedo+=lightSea*(1-smoothstep(.02,.05,abs(edge-.068)))*(1-smoothstep(.17,.31,u));
                        albedo+=lightSea*.37*(1-smoothstep(.012,.078,abs(tracery-.094)))*flare;
                    }
                    else if(id<2.5)
                    {
                        float edge=smoothstep(.025,.12,abs(p.x))*(1-smoothstep(.58,.93,i.part.y+.065*sin(p.z*13)));
                        albedo=lerp(albedo,white,edge*(id<1.5?.92:.51));
                        albedo+=gilt*.65*(1-smoothstep(.003,.03,abs(i.part.y-.83+.072*sin(p.z*9))));
                    }
                    if(id>3.5) albedo=id>5.5?3.6:(id>4.5?float3(.001,.004,.02):gilt);
                    else albedo+=lightSea*(.73*rim+.23*gloss)+float3(.38,.26,.16)*gloss;
                    if (_Mode>.5) albedo=albedo*1.15+lightSea*(.028+.34*rim);
                    return float4(albedo,1);
                }
                clip(i.ws.y+.009);
                float2 uv=i.uv;
                float a=uv.x,b=uv.y;
                float c=SAMPLE_TEXTURE2D(_SaltFlow,sampler_SaltFlow,float2(3.5*b,a*.73-.53*t)).r;
                float3 foam=SAMPLE_TEXTURE2D(_SurfLace,sampler_SurfLace,float2(3*b,a-.87*t)).rgb;
                float lip=1-abs(2*a-1);
                float span=sin(3.14159265*b);
                float h=saturate(p.y);
                float3 deep=float3(.002,.086,.198);
                float3 aqua=float3(.022,.64,.91);
                float3 whitecap=float3(.56,1.23,1.37);
                float3 rgb=lerp(deep,aqua,.27+.58*h+.12*foam.b);
                float alpha;
                if (_Mode<3.5)
                {
                    float core=1-smoothstep(.01,.19,abs(a-.69+c*.13));
                    rgb=lerp(aqua,whitecap,core*.79);
                    alpha=lip*.35+core;
                }
                else
                {
                    float factor=(_Mode>4.5?saturate(a*1.18):h);
                    float lace=smoothstep(.95,1.36,factor+.37*c+.18*foam.g);
                    rgb=rgb*.61+foam*.14;
                    rgb=lerp(rgb,whitecap,lace);
                    alpha=saturate((.18+.41*h+.205*lace)*smoothstep(.0,.25,span));
                    if(_Mode>4.5) alpha*=1-smoothstep(.86,1,a);
                    else alpha*=smoothstep(0,.13,lip);
                }
                return float4(rgb,saturate(_Alpha*alpha));
            }
            ENDHLSL
        }
    }
}
