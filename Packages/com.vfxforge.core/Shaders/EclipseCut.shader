Shader "VfxForge/EclipseCut"
{
    Properties
    {
        _Magma("IlluGen lava",2D)="black"{}
        _Ash("IlluGen ash",2D)="grey"{}
        _Blade("IlluGen hamon",2D)="grey"{}
        [PerRendererData] _Eclipse("Time part side alpha",Vector)=(0,0,1,1)
        [PerRendererData] _SinceCut("Local time relative to contact",Float)=0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+4" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            ZWrite Off
            Cull Off
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Magma); SAMPLER(sampler_Magma);
            TEXTURE2D(_Ash); SAMPLER(sampler_Ash);
            TEXTURE2D(_Blade); SAMPLER(sampler_Blade);
            CBUFFER_START(UnityPerMaterial)
                float4 _Eclipse;
                float _SinceCut;
            CBUFFER_END
            struct I {float3 pos:POSITION;float2 uv:TEXCOORD0;};
            struct V {float4 pos:SV_POSITION;float3 p:TEXCOORD0;float2 uv:TEXCOORD1;};
            V vert(I i)
            {
                V o;
                o.pos=TransformObjectToHClip(i.pos);
                o.p=i.pos; o.uv=i.uv;return o;
            }
            float ash(float2 uv){return SAMPLE_TEXTURE2D(_Ash,sampler_Ash,frac(uv)).r;}
            float magma(float2 uv){return SAMPLE_TEXTURE2D(_Magma,sampler_Magma,frac(uv)).r;}
            float hamon(float2 uv){return SAMPLE_TEXTURE2D(_Blade,sampler_Blade,frac(uv)).g;}
            float strokeMask(float d,float w){return 1-smoothstep(w*.45,w+.001,abs(d));}
            float3 gold(){return float3(3.05,.285,.124);}
            float3 scarlet(){return float3(1.14,.0037,.027);}
            float3 pearl(){return float3(5.35,3.26,2.94);}
            half4 frag(V i, FRONT_FACE_TYPE front:FRONT_FACE_SEMANTIC):SV_Target
            {
                float t=_Eclipse.x,k=_Eclipse.y,side=_Eclipse.z,a=_Eclipse.w;
                float h=_SinceCut, strike=1-smoothstep(.002,.019,abs(h));
                float split=smoothstep(.0,.075,h),gone=smoothstep(.4,1.08,h);
                float2 q=i.p.xy*side;
                float3 c=0;
                float opacity=1;
                if(k<2.5)
                {
                    if(k<1.5 && !IS_FRONT_VFACE(front,true,false))discard;
                    float2 probe=k<.5?q:(k<1.5?float2(q.x,i.p.z):q);
                    float2 uv=.5+.39*probe;
                    float soot=ash(uv+float2(.073*t,.023*t));
                    float m=magma(uv*.95+float2(.013*soot,.039*t));
                    float2 dir=normalize(q+float2(1.e-6,0));
                    float2 sun=float2(-.84,.5426);
                    float diamond=exp(-6.4*length(dir-sun));
                    float moment=smoothstep(.28,.72,t)*(1-smoothstep(.74,.86,t));
                    float day=1-smoothstep(.13,.76,t);
                    float body=saturate(1-.78*smoothstep(.71,.836,t)+1.7*smoothstep(-.05,.007,h)-.93*smoothstep(.05,.35,h));
                    // The halves recede along the cut, leaving one unbroken red contour.
                    float erode=1.33-gone*2.43-.82*probe.x*side-.13*sin(probe.y*5+3*t)-.035*soot;
                    float edge=strokeMask(erode,.034)*smoothstep(.39,.63,h);
                    if(k<.5)
                    {
                        float3 n=normalize(float3(q,i.p.z));
                        float grazing=abs(n.z);
                        float rim=exp(-grazing*7.8);
                        float angle=dot(dir,sun);
                        float tide=length(q+sun*day*1.43)-.989+.003*sin(q.y*51+t*8);
                        float lit=smoothstep(-.012,.008,tide);
                        float crater=ash(.42+.42*n.xy+float2(.046*n.z,.035*t));
                        float3 ink=float3(.0022,.0007,.006)+float3(.021,.003,.032)*crater;
                        c=ink+float3(.12,.003,.015)*pow(1-grazing,2)*(1.6+soot);
                        float rivers=saturate(1.47*m+.44*soot);
                        float3 fire=lerp(float3(.013,.002,.024),scarlet(),.086+crater*.2+rivers*.33)+
                            gold()*(.018+.31*rivers*rivers);
                        c+=lit*fire*(.28+.72*smoothstep(-.58,.95,angle))*(1-.82*split);
                        c+=strokeMask(tide,.018)*pearl()*(.23+.22*day);
                        c+=(gold()*(.25+diamond*.85+day*.31)+scarlet()*.66)*rim*body;
                        c+=pearl()*diamond*moment*rim*2;
                        float scald=exp(-abs(q.y)*(28-14*split));
                        c+=scald*split*(gold()*(.11+.47*m)+scarlet()*.28);
                        c+=strike*(float3(.16,.002,.006)+pearl()*exp(-22*abs(q.y)));
                        c+=gold()*edge;
                    }
                    else if(k<1.5)
                    {
                        float r=length(probe);
                        float b=hamon(float2(.5+.38*probe.x,.36+.32*i.p.z+.04*t));
                        float a0=atan2(probe.y,probe.x+.00001);
                        float orbit=strokeMask(r-.86,.014)*smoothstep(-.2,.5,sin(a0*3+2*h));
                        float swirl=sin(3*a0-15*r+5*h+.28*sin(a0*7));
                        float vortex=exp(-r*2.3)*(.4+.34*swirl);
                        float crescent=length(probe+float2(.14*sin(h*4),.27));
                        float ember=strokeMask(crescent-.49,.029)*smoothstep(.42,.71,r);
                        c=float3(.004,.001,.013)+scarlet()*(.025+.29*m+.052*b)+gold()*(.1*orbit+.44*vortex);
                        c+=pearl()*(.63*strokeMask(1-r,.024)+.14*ember+.038*orbit);
                        c+=float3(.73,.017,.068)*smoothstep(.83,.98,swirl)*smoothstep(.2,.8,r);
                        c+=scarlet()*exp(-8*abs(1-r))*.73;
                        c*=1-.49*smoothstep(.15,.8,h);
                        c+=edge*gold();
                    }
                    else
                    {
                        float r=max(0,length(q)-.98);
                        float2 ray=dir*(.38+.32*r);
                        float flare=ash(ray+.5+float2(.051*t,-.048*t));
                        float ridges=hamon(float2(.5+.34*dir.y+.026*r,.44+.36*dir.x-.054*r+.022*t));
                        float flow=ash(dir*1.54+float2(.016*t,.012*t)-r*.15);
                        float filament=pow(saturate(.79*flow+.96*ridges+.45*flare),2.3);
                        float outflow=exp(-r*(5.9+6.3*(1-filament)));
                        float shade=exp(-3.5*r);
                        float solar=smoothstep(.04,.45,t)*(1-smoothstep(.72,.9,t));
                        float curtain=1-smoothstep(.47,1.14,r);
                        c=scarlet()*(.25+filament)*outflow+gold()*.31*exp(-22*r);
                        c+=gold()*(.39*filament*filament)*exp(-r*9.7);
                        c+=pearl()*exp(-92*r)*.38;
                        c+=pearl()*moment*exp(-8*r)*(diamond*diamond*4.6);
                        c+=float3(.52,.003,.017)*solar*pow(filament,3)*shade;
                        c*=curtain*(body*.66+strike*1.6)*(1-.7*smoothstep(.17,.6,h));
                        opacity=shade*.36*curtain;
                        a*=smoothstep(.934,.996,length(q));
                    }
                    a*=smoothstep(-.04,.036,erode);
                }
                else if(k<4.5)
                {
                    float x=i.p.x, y=i.p.y;
                    float taper=saturate(1-x*x);
                    float start=smoothstep(-.015,.034,h);
                    float retract=smoothstep(.08,.56,h);
                    float cursor=h*11.8;
                    float lead=cursor-x;
                    float2 uv=float2(.53+.425*x-.037*t,.47+.34*y);
                    float silk=hamon(uv);
                    float g=ash(uv*1.4+.07*silk);
                    float tail=1-smoothstep(.45,1.28,abs(x+.22*retract)+.47*retract);
                    if(k<3.5)
                    {
                        float span=sin(3.14159*saturate((x+1)*.5));
                        float curve=(.27*x*x*x-.035*x)*(.9+retract*.8);
                        float arc=y-curve;
                        float height=.048+.18*exp(-abs(lead-.41)*3.4)+.17*start*(1-smoothstep(.066,.29,h));
                        float bevel=arc/max(.003,(.13+.87*taper)*height);
                        float burnish=hamon(float2(.48+x*.4-.16*h,.37+bevel*.085));
                        float core=strokeMask(arc,.008+.015*taper*(1-retract)+strike*.018);
                        float comb=sin(34*bevel+5*x+sin(16*x+9*h)*.37);
                        float brush=smoothstep(-1.48,-.6,bevel+burnish*.62)*(1-smoothstep(-.1,.13,bevel));
                        brush*=.62+.36*comb;
                        float ink=smoothstep(-1.67,-1.09,bevel)*(1-smoothstep(.16,.36,bevel));
                        float serration=.36+.55*burnish+.19*g;
                        float under=strokeMask(bevel+.72+.32*burnish,.054)+strokeMask(bevel+.54+.36*burnish,.015);
                        float over=strokeMask(arc-.046*taper,.005)*taper;
                        c=float3(3.4,4.32,5.72)*(core*(.56+1.24*strike)+over*.14);
                        c+=gold()*(.096*exp(-abs(arc)*15)+brush*serration*.23);
                        c+=scarlet()*(.23*exp(-abs(arc)*9)+brush*.4+under*.6);
                        float razor=strokeMask(arc+.092*taper*(1.32+x),.0055);
                        c+=float3(1.55,.23,.096)*razor*tail*taper;
                        c+=float3(.16,.36,.9)*strokeMask(arc-.019*taper,.016)*taper;
                        c+=strike*pearl()*.64*exp(-abs(arc)*9);
                        c+=pearl()*strokeMask(arc,.08)*exp(-abs(lead)*19);
                        c*=tail*(1-.86*retract);
                        opacity=saturate(ink+exp(-abs(arc)*12)*.52)*tail;
                        a*=smoothstep(-.06,.036,lead)*smoothstep(.008,.16,span);
                    }
                    else
                    {
                        // A single connected sweep peels away from the upper edge and crosses at the blade tip.
                        float throwDist=smoothstep(-.033,.37,h);
                        float f=abs(y-(.06+.92*throwDist)*taper*(.75+.42*x)-x*x*x*.248);
                        float w=.015+(.07+.17*silk)*taper*(1-throwDist*.8);
                        float flame=saturate(1-f/max(w,.001));
                        float second=strokeMask(f-.14*taper,.009);
                        c=(scarlet()*(.85*flame+.34*second)+gold()*(strokeMask(f,.012)+.26*flame*silk))*(1-throwDist)*taper;
                        opacity=flame*.7;
                        a*=smoothstep(-.085,.17,lead);
                    }
                }
                else
                {
                    float2 d=abs(i.p.xy);
                    float l=length(d);
                    float spec=exp(-35*l)*3.3;
                    spec+=exp(-d.x*190-d.y*6)+exp(-d.y*181-d.x*4);
                    spec+=exp(-abs(i.p.x-i.p.y*.43)*131-d.y*11)*.65;
                    c=pearl()*spec+gold()*exp(-11*l)*.53;
                    opacity=0;
                }
                return half4(c*a,a*opacity);
            }
            ENDHLSL
        }
    }
}
