Shader "VfxForge/Sunder"
{
    Properties
    {
        _Strata("IlluGen cleavage",2D)="gray"{}
        _Molten("IlluGen vein",2D)="black"{}
        _Blade("IlluGen forging",2D)="white"{}
        _Mode("Part",Float)=0
        _Age("Elapsed seconds",Float)=0
        _Heat("Heat",Float)=1
        [HideInInspector] _Dst("Destination",Float)=0
        [HideInInspector] _Write("Depth",Float)=1
    }
    SubShader
    {
        Tags {"RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "DisableBatching"="True"}
        Pass
        {
            Tags {"LightMode"="UniversalForwardOnly"}
            Blend One [_Dst]
            ZWrite [_Write]
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Mode,_Age,_Heat,_Dst,_Write;
            CBUFFER_END
            TEXTURE2D(_Strata); SAMPLER(sampler_Strata);
            TEXTURE2D(_Molten); SAMPLER(sampler_Molten);
            TEXTURE2D(_Blade); SAMPLER(sampler_Blade);
            struct V { float4 pos:SV_POSITION; float3 ws:TEXCOORD0; float3 os:TEXCOORD1; float2 uv:TEXCOORD2; };
            V vert(float3 p:POSITION,float2 uv:TEXCOORD0)
            {
                V o;
                o.ws=TransformObjectToWorld(p);
                o.pos=TransformWorldToHClip(o.ws);
                o.os=p;
                o.uv=uv;
                return o;
            }
            float ridge(float x,float width)
            {
                return 1-smoothstep(width,width+max(fwidth(x),.0001),abs(x));
            }
            float3 furnace(float t)
            {
                return lerp(float3(.94,.018,.001),float3(1.73,.214,.003),smoothstep(.08,.66,t))
                    + float3(1.33,.853,.16)*smoothstep(.68,.99,t);
            }
            half4 frag(V i):SV_Target
            {
                float3 p=i.ws;
                float2 uv=i.uv;
                float age=_Age;
                if(_Mode<.5)
                {
                    clip(p.y-.006);
                    float3 view=GetWorldSpaceNormalizeViewDir(p);
                    float3 n=normalize(cross(ddy(p),ddx(p)));
                    if(dot(n,view)<0) n=-n;
                    float3 w=pow(abs(n),5);
                    w/=max(.001,w.x+w.y+w.z);
                    float3 center=TransformObjectToWorld(float3(0,0,0));
                    float3 q=p-center*.91+center.zzz*.41;
                    float3 striation=
                        w.x*SAMPLE_TEXTURE2D(_Strata,sampler_Strata,q.zy*float2(.46,.78)).rgb+
                        w.y*SAMPLE_TEXTURE2D(_Strata,sampler_Strata,q.xz*.57).rgb+
                        w.z*SAMPLE_TEXTURE2D(_Strata,sampler_Strata,q.xy*float2(.46,.78)).rgb;
                    float2 plane=float2(q.z*.69+q.x*.49,q.y*.52+q.x*.3);
                    float3 melt=SAMPLE_TEXTURE2D(_Molten,sampler_Molten,plane).rgb;
                    float vein=smoothstep(.284,.61,melt.r);
                    float facing=saturate(dot(n,normalize(float3(-.31,.76,-.55)))*.5+.5);
                    float rim=pow(1-saturate(dot(n,view)),3);
                    float core=exp(-abs(p.x)*1.65);
                    float depth=exp(-max(p.y,0)*3.15);
                    float inner=saturate(-n.x*sign(center.x));
                    float heat=_Heat;
                    float3 surface=(float3(.014,.009,.013)+striation*striation*.118)*(.16+.91*facing*facing);
                    surface*=1-.57*depth;
                    surface+=float3(.036,.022,.015)*saturate(n.y)*(.166+striation.r);
                    surface+=float3(.38,.086,.018)*rim*(.19+heat*.57);
                    float bands=sin(p.y*18+p.z*11.34+p.x*4.07+striation.r*4.35);
                    float seam=pow(saturate(bands),12)*.54;
                    float lava=(inner*.72+core*.45+depth*.59)*(.119+vein*1.26+seam*.86)+.45*vein;
                    float flash=1-smoothstep(.94,1.46,heat);
                    surface+=furnace(lava*.88)*lava*heat*(.93-.39*flash);
                    return half4(surface,1);
                }
                float across=abs(uv.x-.5)*2;
                if(_Mode<1.5 || (_Mode>3.5 && _Mode<4.5))
                {
                    float z=p.z-TransformObjectToWorld(float3(0,0,0)).z+3.23;
                    float dt=age-(z+.1)*.067;
                    clip(dt);
                    float3 lava=SAMPLE_TEXTURE2D(_Molten,sampler_Molten,p.xz*.65).rgb;
                    float3 chisel=SAMPLE_TEXTURE2D(_Strata,sampler_Strata,float2(z*.37,p.x*.56)).rgb;
                    float width=1-smoothstep(1.39,2.37,dt);
                    float k=abs(p.x+.091*sin(5.8*z)+.042*sin(14.7*z)+.045*(chisel.x-.34));
                    float thick=(.055+.233*smoothstep(.005,.146,dt))*(.37+chisel.r+.46*lava.r);
                    float front=1-smoothstep(.011,.219,dt);
                    float core=ridge(k,thick*width);
                    float lip=exp(-k*5.4)*(.95+lava.r*2+chisel.r);
                    float face=abs(p.x);
                    float crosscut=abs(frac((z-face*.72+sin(3.2*z)*.094+.099*sin(8.*p.x))*.842+.029*chisel.r)-.5);
                    float branch=ridge(crosscut,.018+.019*chisel.r)*(1-smoothstep(.52,1.618,face));
                    float vignette=(1-smoothstep(.68,.996,across))*smoothstep(-.56,-.04,z)*(1-smoothstep(6.09,7.04,z));
                    if(_Mode>3.5)
                    {
                        float h=max(p.y,0);
                        float crest=(.032+.382*front+.14*lava.r)*width;
                        return half4(furnace(front)*vignette*(1-smoothstep(0,max(.001,crest),h))*width*(.45+front*1.81)*smoothstep(0,.032,dt),0);
                    }
                    float cool=1-smoothstep(.81,2.313,dt);
                    float3 hot=furnace(core*.435+.35*lava.r+.65*front)*(core*.62+lip*.282+branch*.96)*cool;
                    return half4(hot*vignette,0);
                }
                if(_Mode>2.5 && _Mode<3.5)
                {
                    float d=abs(uv.y-.5)*2;
                    return half4(furnace(1-across)*_Heat*(1-smoothstep(.12,1,across))*(1-smoothstep(.2,.99,d))*1.74,0);
                }
                float u=atan2(-i.os.x,abs(i.os.z))/3.351032+.5;
                float head=smoothstep(.015,.236,age)*.827;
                float tail=smoothstep(.082,.346,age)*.825;
                float sweepMask=smoothstep(tail-.027,tail+.11,u)*(1-smoothstep(head-.039,head+.017,u));
                float3 pattern=SAMPLE_TEXTURE2D(_Blade,sampler_Blade,float2(uv.x*.86,u*1.43-age*.79)).rgb;
                float f=1-smoothstep(.19,.99,across);
                float3 light=furnace(f*.632+pattern.g*.32)*(f*.507+pattern.r*.097);
                if(_Mode>4.5)
                    light=furnace(.97)*ridge(across,.087)*.95;
                return half4(light*sweepMask*_Heat,0);
            }
            ENDHLSL
        }
    }
}
