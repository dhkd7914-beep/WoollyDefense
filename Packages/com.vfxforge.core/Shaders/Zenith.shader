Shader "VfxForge/Zenith"
{
    Properties
    {
        _Rock("Strata",2D)="white"{}
        _Vein("Caustics",2D)="white"{}
        _Gold("Engraving",2D)="white"{}
        _Salt("Stream",2D)="white"{}
        _Field("Time, charge, phase and surface",Vector)=(0,1,0,0)
        [HideInInspector] _Write("Depth",Float)=1
        [HideInInspector] _Dst("Destination",Float)=0
    }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "DisableBatching"="True"}
        Pass
        {
            Tags {"LightMode"="UniversalForwardOnly"}
            Cull Off
            Blend One [_Dst]
            ZWrite [_Write]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Field;
                float _Write,_Dst;
            CBUFFER_END
            TEXTURE2D(_Rock); SAMPLER(sampler_Rock);
            TEXTURE2D(_Vein); SAMPLER(sampler_Vein);
            TEXTURE2D(_Gold); SAMPLER(sampler_Gold);
            TEXTURE2D(_Salt); SAMPLER(sampler_Salt);
            struct V
            {
                float4 pos:SV_Position;
                float3 os:TEXCOORD0;
                float3 ws:TEXCOORD1;
                float2 uv:TEXCOORD2;
                float3 n:TEXCOORD3;
            };
            V vert(float3 p:POSITION,float2 uv:TEXCOORD0,float3 n:NORMAL)
            {
                V o;
                if(_Field.w>4.5)
                {
                    // Stretch the sphere into a tapered curtain from the palm to the seal.
                    float h=.5-p.y*.01;
                    float rr=length(p.xz);
                    p.xz*=lerp(19,145,h)/max(.001,rr);
                }
                o.ws=TransformObjectToWorld(p);
                o.os=p;
                o.uv=uv;
                o.n=TransformObjectToWorldNormal(n);
                o.pos=TransformWorldToHClip(o.ws);
                return o;
            }
            float stroke(float x,float w)
            {
                return 1-smoothstep(w,w+max(.001,fwidth(x)),abs(x));
            }
            half4 frag(V i):SV_Target
            {
                float t=_Field.x;
                float g=_Field.y;
                float p=_Field.z;
                float k=_Field.w;
                float3 cold=float3(.119,1.31,2.84);
                float3 ice=float3(1.2,2.08,2.87);
                float3 violet=float3(.46,.105,1.381);
                float3 gold=float3(1.86,.83,.193);
                float3 view=GetWorldSpaceNormalizeViewDir(i.ws);
                float3 n=normalize(cross(ddy(i.ws),ddx(i.ws)));
                if(dot(n,view)<0) n=-n;
                float rim=pow(1-saturate(dot(n,view)),4);
                float3 dir=normalize(float3(.53,.71,.56));
                float face=.51+.49*dot(n,dir);
                float3 q=i.os*.011;
                float strike=smoothstep(3.077,3.099,t)*(1-smoothstep(3.099,3.143,t));
                float2 slice=q.xy+q.z*float2(.37,.71)+p;
                float rock=SAMPLE_TEXTURE2D(_Rock,sampler_Rock,slice*.71).r;
                float vein=SAMPLE_TEXTURE2D(_Vein,sampler_Vein,slice+float2(.04*t,0)).g;
                float salt=SAMPLE_TEXTURE2D(_Salt,sampler_Salt,i.uv*1.37+float2(.24*t,-.41*t)).g;
                float etch=SAMPLE_TEXTURE2D(_Gold,sampler_Gold,i.uv).r;
                if(k<.5 || (k>3.5 && k<4.5))
                {
                    clip(i.ws.y-.006);
                    float3 base=float3(.012,.009,.036)+float3(.083,.088,.226)*face*face*(.741+rock);
                    float spec=pow(saturate(dot(n,normalize(view+dir))),19);
                    base+=float3(.119,.122,.281)*spec;
                    float edge=smoothstep(.44,.923,vein);
                    float cut=pow(saturate(1-abs(dot(n,normalize(i.n)))),2);
                    float pulse=pow(.5+.5*sin((q.y+.14*q.z)*5+4*p-7*t),4);
                    float3 gem=violet*(.031+.125*pulse)+cold*.31*edge*(.27+.73*pulse);
                    float3 accent=lerp(violet,cold,face)*(.29*rim+.28*cut);
                    float2 palm=q.xy*.97;
                    float traces=stroke(abs(palm.x)-(.052+.824*abs(palm.y)),.013)
                        +stroke(palm.y+.109-.29*cos(4*palm.x),.011);
                    float lines=step(.5,abs(n.y)+abs(n.z))*traces*(1-smoothstep(.58,.89,length(palm)));
                    float3 runes=k<.5 && abs(p-.19)<.002 ? gold*lines*.39:0;
                    float3 charge=ice*(.06+.292*edge+.22*rim)*strike;
                    return half4(base+(gem+accent+runes)*g+charge,1);
                }
                if(k<1.5)
                {
                    float spec=pow(saturate(dot(n,normalize(view+dir))),15);
                    float3 hue=gold*(.123+.195*face+.169*etch+.237*rim+.986*spec);
                    return half4(hue*(.79+g*.19),1);
                }
                if(k<2.5)
                {
                    float d=abs(dot(view,normalize(i.n)));
                    float radial=length(i.os.xy)*.02;
                    float iris=stroke(radial-.666,.021)+.61*stroke(radial-.746,.014);
                    return half4((violet*.24+cold*(.069+salt*.4)+ice*(pow(d,16)+.22*rim+.31*iris))*g,1);
                }
                if(k<3.5)
                {
                    clip(i.os.y-2.3);
                    float r=length(i.os.xz)/99;
                    float a=atan2(q.z,q.x);
                    float fil=stroke(r-.925,.006)+stroke(r-.764,.004)+stroke(r-.947,.001);
                    float crest=abs(cos(a*6));
                    float arc=stroke(r-.76-.153*crest,.006);
                    float blade=stroke(sin(a*12),.08)*smoothstep(.73,.82,r)*(1-smoothstep(.85,.886,r));
                    float3 colour=violet*(fil*.55+.54*arc)+cold*(.286*blade+.113*fil);
                    colour+=gold*stroke(r-.889,.002)*step(.94,crest);
                    if(p>.01)
                    {
                        float d=r-.91+.069*salt;
                        float spray=exp(-abs(d)*25);
                        colour=cold*(.23*spray+stroke(d,.007)*.31)+violet*spray*.69+ice*stroke(r-.936,.002)*.77;
                    }
                    else colour+=(violet*.84+cold*.45)*exp(-abs(r-frac(.772*t))*23)*(.17+.41*salt);
                    float cracks=pow(.5+.5*sin(23*a+3*salt+3*r),9);
                    float bed=(1-smoothstep(.51,.98,r))*(.223+cracks*.72+salt*.338);
                    colour+=(cold*bed+gold*stroke(r-.763,.028))*strike*1.1;
                    return half4(colour*g,0);
                }
                float h=saturate(.5+i.os.y*.01);
                float a=atan2(i.os.z,i.os.x);
                float wind=sin(2*h+a*3-3*t);
                float streams=pow(.5+.5*sin(13*a+3.6*h+.28*wind),16);
                float blades=pow(.5+.5*cos(5*a+h*9),7);
                float impulse=.41+.59*pow(.5+.5*cos(13*h+t*31+3*a),4);
                float mask=smoothstep(.031,.24,h)*(1-smoothstep(.93,.997,h));
                float3 veil=cold*(.018+streams*.5)*impulse+violet*(.04+blades*.26);
                return half4(veil*mask*g,0);
            }
            ENDHLSL
        }
    }
}
