Shader "VfxForge/QuenchSea"
{
    Properties
    {
        _BasinSlope("Capillary wavelets",2D)="gray"{}
        _SlateGrain("Breakers",2D)="gray"{}
        _Mode("Fluid | sea | horizon",Float)=0
        [PerRendererData] _TimeFx("Time",Float)=0
        [PerRendererData] _Head("Incident source",Vector)=(0,0,0,0)
    }
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "Queue"="Geometry+4" "RenderType"="Opaque"}
        Pass
        {
            Tags{"LightMode"="UniversalForwardOnly"}
            ZWrite On Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BasinSlope); SAMPLER(sampler_BasinSlope);
            TEXTURE2D(_SlateGrain); SAMPLER(sampler_SlateGrain);
            CBUFFER_START(UnityPerMaterial)
                float _Mode,_TimeFx;
                float4 _Head;
            CBUFFER_END
            struct V{float4 pos:SV_POSITION;float3 p:TEXCOORD0;float3 n:TEXCOORD1;};
            V vert(float3 p:POSITION,float3 n:NORMAL)
            {
                if(_Mode<.5)
                {
                    p.xz=-p.xz;n.xz=-n.xz;
                    float edge=smoothstep(2.09,2.555,max(abs(p.x),abs(p.z)))*(1-smoothstep(.05,.24,p.y));
                    float active=smoothstep(1.59,1.71,_TimeFx)*(1-smoothstep(4.18,5.12,_TimeFx))*(1-edge);
                    p.y*=active;
                    n=normalize(lerp(float3(0,1,0),n,active));
                }
                V o;o.pos=TransformObjectToHClip(p);o.p=p;o.n=n;return o;
            }
            float hash2(float2 a)
            {
                float3 q=frac(a.xyx*float3(.1031,.103,.0973));
                q+=dot(q,q.yzx+33.33);return frac((q.x+q.y)*q.z);
            }
            float noise(float2 p)
            {
                float2 f=frac(p),b=floor(p);
                f=f*f*(3-2*f);
                return lerp(lerp(hash2(b),hash2(b+float2(1,0)),f.x),
                             lerp(hash2(b+float2(0,1)),hash2(b+1),f.x),f.y);
            }
            float fb(float2 p)
            {
                return .5*noise(p)+.26*noise(p*2.13+7)+.14*noise(p*4.23+1)+.069*noise(p*9.6)+.031*noise(p*19);
            }
            float3 sunset(float3 d)
            {
                float y=d.y;
                float x=d.x/max(.35,d.z);
                float2 sun=float2(.305,.049);
                float l=length(float2(x,y)-sun);
                float3 glow=float3(.93,.32,.095);
                float3 high=float3(.024,.061,.123);
                float3 sky=lerp(float3(.34,.43,.53),high,smoothstep(-.04,.32,y));
                sky+=glow*(.38*exp(-7*l)+.36*exp(-10*abs(y-.025)-2*abs(x-.31)));
                float2 uv=float2(x*3.5-_TimeFx*.011,y*17.0);
                float cloud=fb(uv+fb(uv*1.52));
                sky=lerp(sky,sky*float3(.38,.49,.64),smoothstep(.41,.72,cloud)*smoothstep(.032,.14,y));
                sky+=glow*(2.75*exp(-41*l)+5*(1-smoothstep(.008,.010,l)));
                float distA=fb(float2(x*5.9,2.6))+.061*(noise(float2(x*180,4.6))-.5);
                float distB=fb(float2(x*8.2,11.9))+.044*(noise(float2(x*219,9.7))-.5);
                float low=.002+.074*abs(x-.33);
                float back=low*.72+.105*distA-.036;
                float front=low+.083*distB-.053;
                float3 haze=float3(.107,.166,.225)+glow*.32*exp(-7*l);
                float relief=fb(float2(x*34+14*y,43*y+distB*.81));
                float slopes=smoothstep(.01,.046,y)*(.28+relief)*(.3+distB);
                sky=lerp(sky,haze*(1+.43*(relief-.5)),1-smoothstep(back-.00085,back+.00085,y));
                float3 rock=lerp(float3(.018,.044,.071),float3(.087,.14,.195),exp(-40*max(0,y)));
                rock+=float3(.034,.029,.024)*slopes*relief;
                sky=lerp(sky,rock,1-smoothstep(front-.00072,front+.00072,y));
                return lerp(float3(.116,.171,.225),sky,smoothstep(-.083,-.018,d.y));
            }
            float3 film(float3 c){return saturate((c*(2.51*c+.03))/(c*(2.43*c+.59)+.14));}
            float field(float2 a,float m){return SAMPLE_TEXTURE2D_LOD(_BasinSlope,sampler_BasinSlope,a,m).r;}
            float3 air(float3 ray,float3 toSource,float width)
            {
                float s=dot(ray,toSource);
                float3 miss=toSource-ray*s;
                float r=length(miss)/width;
                return float3(1,.235,.039)*(1.6*exp(-r*3.1)+.091*exp(-r*.93))*saturate(s);
            }
            float profile(float r,float c,float w)
            {
                float u=(r-c)/w;return exp(-u*u);
            }
            half4 frag(V i):SV_Target
            {
                float3 p=i.p;
                float3 eye=TransformWorldToObject(GetCameraPositionWS());
                float3 v=normalize(eye-p);
                float t=_TimeFx, age=t-1.6;
                float2 screen=GetNormalizedScreenSpaceUV(i.pos)-.5;
                float vig=1-.87*dot(screen,screen);
                float jet=1-smoothstep(-.021,.158,age);
                float flash=smoothstep(-.012,.024,age)*exp(-max(age,0)*13);
                float blaze=smoothstep(-.006,.138,age)*(1-smoothstep(.278,.86,age));
                float3 blast=float3(.18*age,.45+age*1.69,.1);
                float3 halo=air(-v,_Head.xyz-eye,.55)*jet+
                    air(-v,blast-eye,1.52)*(.64*blaze+2.5*flash);
                if(_Mode>1.5)
                    return half4(film((sunset(-v)*.51+halo)*vig),1);
                if(_Mode>.5)clip(max(abs(p.x),abs(p.z))-2.568);
                float2 x=p.xz;
                float r=length(x);
                float2 uv=x*float2(.095,.27)+float2(.031,-.09)*t;
                float lod=clamp(log2(1+length(eye-p)*.3),.6,4.5);
                float2 grad=float2(field(uv+float2(.004,0),lod)-field(uv-float2(.004,0),lod),
                                   field(uv+float2(0,.004),lod)-field(uv-float2(0,.004),lod));
                float2 W=x*float2(2.2,4.7);
                float2 swell=float2(sin(dot(W,float2(.78,.57))-t*2.65)+.7*sin(W.x*1.98+W.y*1.71+t*2),
                    sin(W.y*.88+W.x*.56-t*1.75)+.52*sin(W.y*2.41-W.x*1.94-t*4.75));
                grad=grad*float2(.15,.25)+swell*float2(.019,.034);
                float q=r-2.41*age;
                float wake=(sin(q*15.2)*exp(-1.63*abs(q))+.54*sin((q+.97)*22)*exp(-1.5*abs(q+.97)));
                float2 landing=x-float2(3.50,-2.10);
                float trail=length(landing)-1.73*(t-3.965);
                grad+=.118*sin(trail*27)*exp(-6.5*abs(trail))*landing/max(.02,length(landing))
                    *smoothstep(3.965,4.07,t)*(1-smoothstep(4.19,5.42,t));
                float foam=SAMPLE_TEXTURE2D_LOD(_SlateGrain,sampler_SlateGrain,x*.45-t*.013,lod).r;
                float drift=fb(x*.8-float2(.105,.07)*age);
                float reach=r+.57*(drift-.5)-.14*x.x;
                float wind=profile(reach,.38+3.27*age,.11+.11*max(0,age))*smoothstep(0,.14,age)*exp(-max(age,0)*.66);
                float wash=(profile(reach,.78+1.48*age,.49)+.62*profile(reach,1.21*age,.32))*
                           smoothstep(.03,.67,age)*(1-smoothstep(1.03,3.13,age));
                grad+=x/max(.001,r)*(.16*wake*smoothstep(.12,.57,age)+.145*wind);
                grad*=1-smoothstep(9,42,r);
                float3 n=normalize(i.n+float3(grad.x,0,grad.y));
                if(dot(n,v)<0)n=-n;
                float ndv=saturate(dot(n,v));
                float F=.0204+.9796*pow(1-ndv,5);
                float3 R=reflect(-v,n);
                float3 bent=refract(-v,n,1/1.333);
                float3 sky=sunset(R)*.51;
                float level=smoothstep(.017,.49,p.y);
                float3 under=lerp(float3(.004,.024,.037),float3(.014,.038,.049),level);
                // Through the back of the water jet one sees both sky and lake.
                float3 exitRay=normalize(bent*1.91+v*.91);
                float horizon=smoothstep(-.13,.13,exitRay.y);
                float3 transmitted=lerp(float3(.013,.033,.052),float3(.22,.29,.34),horizon);
                transmitted+=float3(.61,.49,.30)*pow(saturate(dot(exitRay,normalize(float3(.3,.12,1)))),94);
                under=lerp(under,transmitted,level*.71);
                under+=float3(.17,.21,.24)*pow(saturate(dot(bent,normalize(float3(.3,-.2,1)))),65)*level;
                float glare=pow(saturate(dot(R,normalize(float3(.49,.24,.89)))),36);
                float rim=pow(1-ndv,2);
                sky+=level*(float3(.66,.48,.27)*glare+float3(.25,.35,.43)*rim);
                float3 c=lerp(under,sky,F);
                c+=level*float3(1,.64,.36)*(.89*glare+.25*pow(saturate(n.x*.91+n.y*.42),12));
                float3 heat=float3(1,.241,.046);
                float3 toHead=_Head.xyz-p;
                float3 toBurst=blast-p;
                float ray=length(cross(R,toHead));
                float hot=length(cross(R,toBurst));
                float rh=exp(-3.6*ray)*4.2+.43*exp(-ray*1.74);
                float rb=exp(-1.85*hot)*6.1+exp(-hot*.81)*1.3;
                float mask=.31+1.21*foam;
                float bounce=(rh*jet*saturate(dot(R,toHead))+rb*(blaze+flash)*saturate(dot(R,toBurst)))*mask*(.15+F);
                bounce+=.18*jet/(.52+dot(toHead,toHead))+(blaze*.74+flash*2.3)/(.49+dot(toBurst,toBurst));
                float down=smoothstep(0,.24,age)*(1-smoothstep(.56,1.54,age));
                bounce+=.46*down*exp(-1.7*r-3.6*max(p.y,0))*(.64+foam);
                c+=heat*bounce;
                float torn=smoothstep(.34,.75,drift+.11*swell.x+.21*foam-.21*max(0,x.y)/max(.3,r));
                float suds=(wind*.51+wash*.27+level*.08)*smoothstep(.49,.74,foam)*torn;
                c=lerp(c,float3(.24,.35,.45)+heat*(flash+blaze*.29),saturate(suds));
                c=lerp(c,sunset(-v)*.51,smoothstep(10,21,r));
                return half4(film((c+halo)*vig),1);
            }
            ENDHLSL
        }
    }
}
