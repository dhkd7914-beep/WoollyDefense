Shader "VfxForge/Umbra"
{
    Properties
    {
        _Disk ("Speed, intensity, angle, horizontal", Vector) = (1,1,0,0)
        _Life ("Open, close, seed", Vector) = (.1,.1,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One OneMinusSrcAlpha
            Cull Off
            ZWrite Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "VfxForgeCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Disk, _Life;
            CBUFFER_END
            struct A { float4 pos:POSITION; half4 color:COLOR; float4 uv:TEXCOORD0; float2 age:TEXCOORD1; };
            struct V { float4 pos:SV_POSITION; half4 color:COLOR; float4 data:TEXCOORD0; };
            V vert(A v)
            {
                V o;
                o.pos=TransformObjectToHClip(v.pos.xyz);
                o.color=v.color;
                o.data=float4(v.uv.xy*2-1,v.age);
                return o;
            }
            float hash(float2 p)
            {
                float3 q=frac(p.xyx*float3(.1031,.11369,.13787));
                q+=dot(q,q.yzx+19.19);
                return frac((q.x+q.y)*q.z);
            }
            float noise(float2 p)
            {
                float2 cell=floor(p),f=frac(p);
                f=f*f*(3-2*f);
                return lerp(lerp(hash(cell),hash(cell+float2(1,0)),f.x),
                            lerp(hash(cell+float2(0,1)),hash(cell+1),f.x),f.y);
            }
            float2 rot(float2 p,float a)
            {
                float c,s; sincos(a,s,c);
                return float2(c*p.x-s*p.y,s*p.x+c*p.y);
            }
            float gauss(float x) { return exp2(-x*x); }
            float dust(float2 p,float d)
            {
                float2 q=rot(p,d);
                float2 r=rot(p,-d*.45);
                return noise(q*10)*.48+noise(q*27+r*9)*.31+noise(r*65)*.15+noise(r*143)*.06;
            }
            half4 frag(V i):SV_Target
            {
                float age=i.data.z, t=age/max(.001,i.data.w)*_Disk.x;
                float grow=saturate(age/max(.001,_Life.x));
                float shut=saturate((1-age)/max(.001,_Life.y));
                float k=max(.005,(1-pow(1-grow,3)) * (1-pow(1-shut,2.3)));
                float2 p=rot(i.data.xy/k,_Disk.z+.095*sin(t*1.75));
                float r=length(p);
                clip(1-r);
                float2 v=p/max(r,.0001);
                float phase=_Life.z+t*(1.7/(.3+r));
                float warp=dust(v*.34+r,phase*.35+r*2.4);
                float a=atan2(p.y,p.x+1e-6);
                float3 tint=max(.001,i.color.rgb);
                float3 outer=lerp(tint*.35,tint*2.1,smoothstep(.22,.78,warp));
                float3 hot=float3(1,.84,.57);
                float alpha=0;
                float3 light=0;
                if(_Disk.w>.5)
                {
                    float f=dust(p*1.4,phase+4*r);
                    float lanes=.5+.5*sin(7*a+40*r+phase*3+12*f);
                    float edge=1-smoothstep(.65,.99,r);
                    float curl=pow(saturate(f+.28*lanes),4)*edge;
                    light=outer*(1.85*curl+.42*gauss((r-.75)*75));
                    light+=hot*(gauss((r-.735)*340)*.77 + gauss((r-.47)*280)*.32);
                    light+=float3(.86,.78,1)*smoothstep(.71,.93,f+.16*lanes)*edge*1.2;
                    alpha=edge*.71;
                }
                else
                {
                    // The far side of the disk bends up around the shadow, the near side crosses it.
                    float R=.346+.006*(warp-.5)+.003*sin(3*a+t*3);
                    float d=r-R;
                    float shadow=1-smoothstep(-.002,.009,d);
                    float crown=exp2(-abs(d)*16)*(.5+warp);
                    float plume=gauss((d-.082)*5.9)*(1-shadow);
                    float f=dust(p+.09*v,phase*.47+r*3.2);
                    float feather=pow(saturate((warp-.31)*2),3);
                    light=outer*(.12+1.24*feather+f*.26)*plume;
                    light+=outer*(1.8*crown+gauss((d-.022)*138)*1.4);
                    light+=float3(1,.93,.84)*(gauss(d*128)*3+gauss((d-.049)*345)*1.15);
                    light+=hot*gauss((d+.01)*209)*1.5;
                    float x=p.x;
                    float bend=exp2(-x*x*17);
                    float y=p.y+.073*bend+.015*sin(x*5+t);
                    float thick=.025+.027*(1-abs(x));
                    float2 disc=float2(x,y*4.0);
                    float dr=length(disc);
                    float gas=dust(float2(x*.52,y*4),t*1.72+dr*2.6);
                    float fil=.5+.5*sin(237*y+gas*10.0+dr*15);
                    float streak=gauss(y/thick)*(.12+gas*gas*1.33+fil*.55);
                    streak*=1-smoothstep(.5,.98,abs(x));
                    float far=gauss((p.y-.37*bend-.045)*65)*bend;
                    float Doppler=1.0-.49*x;
                    light+=lerp(tint,hot,saturate(1.7*gas*gas))*(streak*1.8+.72*far)*Doppler;
                    light+=float3(.95,.89,1)*(gauss(y*185)*1.7+gauss((y-.03)*380))*(1-smoothstep(.2,.92,abs(x)));
                    light+=tint*.7*gauss((d-.38)*210)*(.18+.82*smoothstep(.52,.77,warp));
                    light+=float3(1,.72,.56)*gauss((d-.53)*415)*(.18+.82*pow(saturate(cos(a*36)),28));
                    // Keep the inner shadow clear. Only the thin foreground ribbon transits it.
                    float inside=1-smoothstep(R-.033,R-.009,r);
                    light*=lerp(1,.005+.42*gauss(y*27),inside);
                    light+=hot*gauss(y*148)*inside*1.14;
                    alpha=max(shadow,.86*saturate(crown+streak));
                }
                float mask=i.color.a*(1-smoothstep(.89,1,r));
                return half4(VfxToneAfterPost(light*_Disk.y)*mask,alpha*mask);
            }
            ENDHLSL
        }
    }
}
