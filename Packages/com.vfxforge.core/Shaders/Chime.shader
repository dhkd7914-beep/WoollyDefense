Shader "VfxForge/Chime"
{
    Properties
    {
        _Foil("IlluGen hammered leaf",2D)="grey"{}
        _Cells("IlluGen fracture cells",2D)="black"{}
        _Fault("IlluGen fracture distance",2D)="black"{}
        _Fracture("Use fracture fields",Float)=0
        _Depth("Write Depth",Float)=0
        [PerRendererData] _Chime("Seconds part index fade",Vector)=(0,0,0,1)
        [PerRendererData] _ChimeParams("Motion",Vector)=(0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+5" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            ZWrite [_Depth]
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            TEXTURE2D(_Foil); SAMPLER(sampler_Foil);
            TEXTURE2D(_Cells); SAMPLER(sampler_Cells);
            TEXTURE2D(_Fault); SAMPLER(sampler_Fault);
            CBUFFER_START(UnityPerMaterial)
                float4 _Chime,_ChimeParams;
                float _Fracture;
            CBUFFER_END
            struct InV {float3 p:POSITION;float2 uv:TEXCOORD0;float3 hinge:TEXCOORD1;float3 n:NORMAL;};
            struct OutV {float4 p:SV_POSITION;float2 uv:TEXCOORD0;float3 world:TEXCOORD1;float3 n:TEXCOORD2;};
            static const float turn=6.2831853;
            float lineAt(float q,float width)
            {
                float aa=max(fwidth(q)*.67,.0006);
                return 1-smoothstep(width,width+aa,abs(q));
            }
            float cordPhase(float s,float dt)
            {
                // Thread the leading end before untying the far strand.
                return turn*(s*_Chime.z+.198)+.16*sin(4.35*_Chime.x)+.21*dt;
            }
            float3 cord(float u)
            {
                float lockIn=_ChimeParams.x, pull=_ChimeParams.y;
                float angle=cordPhase(u,pull);
                float3 p=float3(.978*(sin(angle)+2*sin(2*angle)),.723*(cos(angle)-2*cos(2*angle)),
                    .862*sin(3*angle));
                p.y+=.314;
                p.xy*=1-.784*lockIn;
                p.z-=.04;
                float unthread=smoothstep(.024,.968,pull*1.318-.251*(1-u));
                float3 linePos=float3(-3.622+7.244*u,.88*sin(7.42*u+pull*5.2)+.394*(_ChimeParams.z-.28),-.39);
                linePos.x+=.676*_ChimeParams.z;
                return lerp(p,linePos,unthread);
            }
            OutV vert(InV i)
            {
                OutV o;
                float t=_Chime.x,part=_Chime.y,id=_Chime.z;
                float3 p=i.p,n=i.n;
                float u=i.uv.x,v=i.uv.y;
                float h=_ChimeParams.w;
                if(part>9.5)
                {
                    float3 tangent=normalize(cord(u+.00096)-cord(u-.00096)+float3(.00001,0,0));
                    float3 axis=normalize(cross(tangent,float3(0,0,1))+float3(.00001,0,0));
                    n=axis*p.y+cross(axis,tangent)*p.z;
                    float width=.113*(.74+.34*_ChimeParams.x+.32*exp2(-125*abs(h)));
                    width*=smoothstep(.0,.064,min(u,1-u));
                    p=cord(u)+n*width;
                }
                else if(part>8.5)
                {
                    float pressure=_ChimeParams.x*(1-_ChimeParams.y);
                    float recoil=_ChimeParams.z;
                    float x=2*u-1;
                    float hand=1-x*x;
                    // A once broad, level surface is crushed at the throat and snaps right.
                    p.x=3.43*x*(1-.67*pressure*hand)-.53*recoil*hand;
                    p.y=id*(.038+v*(1.13+.178*cos(5*x)));
                    p.y*=1-.86*pressure*hand;
                    p.y+=.174*sin(12*x+t*6)*(.84+.36*pressure)+recoil*.736*sin(6*x+h*9);
                    p.z+=.21*sin(5*x+t*5)+pressure*hand*(.71*cos(12*x)-.37);
                }
                else if(_Fracture>.5 && abs(part-4)<.01)
                {
                    float key=i.hinge.x;
                    float dt=h-.017*abs(id)-.066*key;
                    float split=smoothstep(0,.27,dt);
                    float fold=smoothstep(.22,.49,dt);
                    float angle=(key-.5)*1.36*split+fold*.69;
                    float2 pivot=i.hinge.yz;
                    float2 delta=(p.xy-pivot)*(1-.067*split);
                    p.x=pivot.x+delta.x*cos(angle)+split*(key-.5)*.64;
                    p.y=(pivot.y+delta.y+.055*split*(key-.32))*(1-.93*fold);
                    p.z+=delta.x*sin(angle)*.21-.17*split*key;
                }
                o.p=TransformObjectToHClip(p);
                o.uv=i.uv;o.world=TransformObjectToWorld(p);
                o.n=TransformObjectToWorldNormal(n);return o;
            }

            half4 frag(OutV i):SV_Target
            {
                float t=_Chime.x,k=_Chime.y,id=_Chime.z,a=_Chime.w;
                float h=_ChimeParams.w;
                float u=i.uv.x,v=i.uv.y;
                float x=2*u-1,y=2*v-1;
                float3 gold=float3(1.38,.627,.13);
                float3 ivory=float3(1.54,1.313,.839);
                float3 ink=float3(.011,.005,.051);
                float3 amethyst=float3(.279,.091,.669);
                float3 lilac=float3(.826,.588,1.21);
                float flash=exp2(-130*abs(h));
                float grain=SAMPLE_TEXTURE2D(_Foil,sampler_Foil,i.uv*.87+.035).r;
                float3 n=normalize(i.n);
                float3 view=GetWorldSpaceNormalizeViewDir(i.world);
                n*=dot(n,view)<0?-1:1;
                float highlight=pow(saturate(dot(n,normalize(view+float3(-.49,.694,-.517)))),15);
                float rim=pow(1-saturate(dot(n,view)),2);
                float lambert=saturate(dot(n,normalize(float3(-.46,.73,-.551))));
                float3 c=ink;
                if(k<2.5)
                {
                    float rib=.5+.5*cos(12*turn*u);
                    float plate=.11+.31*grain+.146*rib;
                    float3 bronze=gold*(.16+.452*lambert+.132*grain)+ivory*(.63*highlight+.124*rim);
                    c=bronze;
                    if(k<.5)
                    {
                        float enamel=step(.41,v)*(1-step(.842,v));
                        float3 coat=lerp(ink,amethyst,plate)*(.43+.63*lambert);
                        c=lerp(c,coat+ivory*.102*highlight,enamel);
                        float bands=lineAt(v-.483,.01)+lineAt(v-.776,.01)+lineAt(v-.693,.005);
                        float petals=lineAt(v-.585-.071*cos(12*turn*u),.0045);
                        c+=gold*(.65*bands+.72*petals);
                        c+=ivory*(lineAt(v-.264,.011)+enamel*.215*pow(rib,18));
                        c*=.87+.13*grain;
                    }
                    else if(k<1.5)c=ivory*(.45+.73*lambert)+amethyst*.25;
                    c+=_ChimeParams.x*ivory*(.22+.66*rim);
                }
                else if(k<3.5)
                {
                    float trace=lineAt(y,.039);
                    float edge=lineAt(abs(y)-.462,.014);
                    float marks=smoothstep(.43,.54,y)*(1-smoothstep(.78,.86,y))*pow(abs(cos(u*turn*49)),9);
                    c=amethyst*.534+trace*(id<.5?ivory:lilac)+gold*(edge+marks);
                    a*=saturate(trace+edge+marks+.43*exp2(-4*abs(y)));
                }
                else if(k<4.5)
                {
                    float s=id+id*.019+_ChimeParams.x*(u-.5);
                    float px=abs(x);
                    float apex=.943-.112*x*sin(14.2*id+4*_ChimeParams.x)-.121*px;
                    clip(apex-v);
                    float seam=lineAt(v,.018);
                    float gild=lineAt(px-.971,.012)+lineAt(v-apex,.008);
                    float coil=lineAt(v-.327-.22*cos(s*.72+t*3.12),.007);
                    float shear=_ChimeParams.x*_ChimeParams.y;
                    float2 shift=float2(.19*shear+.011*sin(id),.019*cos(s*2+t*13)*(1-_ChimeParams.z)+shear*(.121+.037*sin(4*id)));
                    float3 background=SampleSceneColor(saturate(GetNormalizedScreenSpaceUV(i.p)+shift));
                    c=background*(2.1+.37*grain+abs(shear)*1.52)+lerp(ink,amethyst,.06+.21*grain+.31*pow(px,4))*(1-.81*abs(shear));
                    c+=gold*(.456*gild+.28*coil)+lilac*(.154*lineAt(v-.099,.007));
                    c+=ivory*seam*(.766+1.11*flash);
                    c+=float3(.31,.23,.61)*flash*(1-smoothstep(.0,.72,v));
                    c+=lilac*exp2(-v*12)*(.124+.57*flash);
                    a*=.868+.114*px;
                    if(_Fracture>.5)
                    {
                        // Bottom panels turn through 180 degrees. Unfold both banks into
                        // one continuous field before they separate at the bell strike.
                        float side=_ChimeParams.x;
                        float2 uv=float2((id+6.5+side*(u-.5))/7,.5+side*v*.43);
                        float cell=SAMPLE_TEXTURE2D(_Cells,sampler_Cells,uv).r;
                        float crack=SAMPLE_TEXTURE2D(_Fault,sampler_Fault,uv).r;
                        float travel=length(float2((id+side*(u-.5))*.142,v*.52));
                        float dt=h+.295-.355*travel;
                        float open=smoothstep(-.052,.11,dt);
                        float strike=smoothstep(-.014,.063,h);
                        float split=open*strike;
                        float2 jitter=float2(cell-.5,frac(11.2*cell)-.5);
                        float2 ray=GetNormalizedScreenSpaceUV(i.p)+shift+(.045*open+.27*split)*jitter;
                        float3 refract=SampleSceneColor(saturate(ray));
                        float glint=exp2(-32*abs(dt))+.46*flash;
                        float3 facet=lerp(float3(.011,.029,.121),float3(.24,.43,.85),cell*cell);
                        float3 color=facet*(.48+.64*glint)+refract*(1.41+cell);
                        color+=lerp(float3(.11,.72,1.5),ivory,cell)*crack*(.96+1.62*glint);
                        color+=ivory*(.22*gild+.59*seam+glint*.23);
                        c=lerp(c,color,open);
                        // A cell loses its background sample as a unit. The edge opens
                        // first, then whole facets disappear in order from the seam.
                        float release=smoothstep(.26,.49,h-.017*abs(id)-.066*cell);
                        a*=1-.42*crack*split*smoothstep(.08,.36,h);
                        a*=1-release;
                    }
                }
                else if(k<5.5)
                {
                    float blade=lineAt(y,.094);
                    c=ivory*blade*1.17+lilac*(.82+flash)*exp2(-2.14*abs(y));
                    a*=saturate(.31+blade+exp2(-4*abs(y)))*(1-smoothstep(.768,1,abs(x)));
                }
                else if(k<6.5)
                {
                    float sine=.11*cos(turn*12*u-4*t);
                    float tick=lineAt(frac(u*54)-.5,.061)*smoothstep(.2,.66,y);
                    float stroke=lineAt(y-.32,.042)+lineAt(y+.53+sine,.058);
                    c=amethyst*.39+gold*(tick+.86*stroke)+lilac*lineAt(y,.015);
                    a*=saturate(.28+stroke+tick);
                }
                else if(k<7.5)
                {
                    float edge=lineAt(abs(x)-.962,.019),spine=lineAt(x,.024);
                    float bars=lineAt(abs(y)+.62*abs(x)-.593,.021)+lineAt(abs(y)+.53*abs(x)-.47,.009);
                    float3 enamel=lerp(ink,amethyst,.217+.23*grain+.36*lambert);
                    c=enamel*(.435+.62*step(0,x))+.41*lilac*highlight;
                    c+=gold*(.768*edge+.284*spine+.54*bars);
                    c+=lilac*(.363*pow(abs(x),5)+.198*rim);
                    c+=ivory*(.166*grain+.628*spine)*flash;
                }
                else if(k<8.5)
                {
                    float a0=u*turn;
                    float rosette=.504+.218*cos(6*a0);
                    float stroke=lineAt(v-.927,.011)+lineAt(v-.839,.004)+lineAt(v-.218,.011);
                    float petal=lineAt(v-rosette,.013)+lineAt(v-(1-rosette),.009);
                    float marks=lineAt(frac(u*36)-.5,.08)*smoothstep(.78,.913,v)*(1-step(.968,v));
                    c=ink*.36+gold*(stroke+petal*.776+marks)+lilac*lineAt(v-.348,.024);
                    c+=amethyst*.337*smoothstep(.54,.939,v);
                    a*=saturate(.55+stroke+petal+marks)*(1-smoothstep(.967,1,v));
                }
                else if(k<9.5)
                {
                    float2 coord=GetNormalizedScreenSpaceUV(i.p);
                    float shift=sin(x*6-h*7)*.038+.069*_ChimeParams.z;
                    c=SampleSceneColor(saturate(coord+float2(shift,.011*id)))*2.42;
                    float mask=saturate(1-.874*pow(abs(x),4));
                    c+=amethyst*(.136+.178*grain)+ink;
                    c+=gold*(.472*lineAt(v-.923,.009)+.576*lineAt(v,.013));
                    c+=lilac*lineAt(frac(v*4.36+.13*sin(12*x-3*t))-.5,.017)*.28;
                    c+=ivory*.31*flash;
                    a*=mask*min(.87,11*(1-v));
                }
                else
                {
                    float twist=frac(24*u+3*v+1.64*t);
                    float braidLine=lineAt(twist-.552,.062);
                    float chase=exp2(-17*abs(u-frac(t*.94)));
                    c=lerp(amethyst*.365,gold,.63*lambert+.181*grain);
                    c+=ivory*(.27*highlight+braidLine*.423+.19*rim+flash*.67);
                    c+=lilac*(chase*.691+.171*rim);
                }
                clip(a-.003);
                return half4(c*a,a);
            }
            ENDHLSL
        }
    }
}
