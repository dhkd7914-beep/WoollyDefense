Shader "VfxForge/Ember"
{
    Properties
    {
        _Heat("IlluGen flame",2D)="white"{}
        _Cinder("IlluGen fissures",2D)="black"{}
        _Lava("IlluGen basalt",2D)="black"{}
        _Phase("Seconds, gain, heavy",Vector)=(0,1,0,0)
        [HideInInspector] _Mode("Layer",Float)=0
        [HideInInspector] _Unit("Inverse half length",Float)=1
        [HideInInspector] _Side("Arc normal",Float)=1
        [HideInInspector] _Write("Depth",Float)=0
        [HideInInspector] _Dst("Destination",Float)=10
    }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "DisableBatching"="True"}
        Pass
        {
            Tags {"LightMode"="UniversalForwardOnly"}
            Blend One [_Dst]
            Cull Off
            ZWrite [_Write]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Phase;
                float _Unit,_Mode,_Side,_Write,_Dst;
            CBUFFER_END
            TEXTURE2D(_Heat); SAMPLER(sampler_Heat);
            TEXTURE2D(_Cinder); SAMPLER(sampler_Cinder);
            TEXTURE2D(_Lava); SAMPLER(sampler_Lava);

            struct V
            {
                float4 position:SV_POSITION;
                float3 p:TEXCOORD0;
                float3 ws:TEXCOORD1;
                float2 uv:TEXCOORD2;
            };

            V vert(float3 p:POSITION,float2 uv:TEXCOORD0)
            {
                V o;
                o.p=p*_Unit;
                float u=.5+.5*o.p.x;
                float t=_Phase.x;
                if(_Mode>1.5 && _Mode<2.5)
                {
                    // Stretched ground wake. Both outer edges stay on the floor.
                    float age=t-u*.25;
                    float d=abs(2*uv.x-1);
                    float edge=sin(3.14159*d);
                    float lift=smoothstep(-.018,.034,age)*(1-smoothstep(.044,.213,age));
                    float bell=.56+.19*sin(24*u-16*t)+.24*cos(41*u+12*uv.x);
                    p.y+=lift*edge*bell*.131/_Unit;
                }
                if(_Mode>3.5 && _Mode<4.5)
                {
                    // Match the exported outer radius, which narrows by 15% at the arc tips.
                    float span=sin(uv.y*3.14159);
                    p.xz*=.888+.125*span*span+.010*span;
                    p.y+=(uv.x-.5)*.022*span/_Unit;
                }
                if(_Mode>4.5 && _Mode<5.5)
                {
                    // Raise the inner lip into a curved flame sheet attached to the horizontal sweep.
                    float a=uv.y;
                    float wave=.84+.14*sin(45*a+11*t)+.19*cos(17*a-19*t);
                    p.y+=(1-uv.x)*wave*(.214+.056*sin(35*a-15*t))/_Unit;
                }
                if(_Mode>5.5 && _Mode<6.5)
                {
                    p.z*=1.88;
                    p.x*=1.23;
                }
                if(_Mode>6.5)
                {
                    p.z*=1.51;
                    p.y+=.32*sin(u*4.2+7*t)*smoothstep(.22,.72,u)*sin(u*3.14159)/_Unit;
                }
                o.ws=TransformObjectToWorld(p);
                // Keep the contact on the near face of the armour, still depth-tested.
                if(_Mode>5.5)
                    o.ws+=GetWorldSpaceNormalizeViewDir(o.ws)*.265;
                o.position=TransformWorldToHClip(o.ws);
                o.uv=uv;
                return o;
            }
            float band(float x,float w)
            {
                return 1-smoothstep(w,w+max(.001,fwidth(x)),abs(x));
            }
            float3 fire(float x)
            {
                float3 red=lerp(float3(.15,.001,.005),float3(.92,.023,.003),smoothstep(0,.45,x));
                red=lerp(red,float3(1.85,.283,.009),smoothstep(.45,.74,x));
                return red+smoothstep(.717,1,x)*float3(1.185,1.36,.43);
            }
            half4 frag(V i):SV_Target
            {
                float t=_Phase.x;
                float gain=_Phase.y;
                float u=saturate(.5+.5*i.p.x);
                float v=i.uv.x;
                float b=abs(2*v-1);
                float3 glow=SAMPLE_TEXTURE2D(_Heat,sampler_Heat,float2(v*.85+t*.61,u*1.52-t*1.24)).rgb;
                float3 seam=SAMPLE_TEXTURE2D(_Cinder,sampler_Cinder,float2(v*.7+.065,u*1.27)).rgb;
                float3 lava=SAMPLE_TEXTURE2D(_Lava,sampler_Lava,i.uv*1.17).rgb;
                if(_Mode<.5)
                {
                    clip(i.ws.y-.004);
                    float3 n=normalize(cross(ddy(i.ws),ddx(i.ws)));
                    float3 dir=GetWorldSpaceNormalizeViewDir(i.ws);
                    if(dot(n,dir)<0) n=-n;
                    float3 p=i.ws-TransformObjectToWorld(float3(0,0,0));
                    float2 plane=float2(p.x+p.z*.77,p.y-p.z*.29);
                    float3 grain=SAMPLE_TEXTURE2D(_Lava,sampler_Lava,plane*.96).rgb;
                    float3 rock=SAMPLE_TEXTURE2D(_Cinder,sampler_Cinder,p.xz*.678+p.y*1.12).rgb;
                    float crown=saturate(dot(n,normalize(float3(.29,.812,-.45)))*.6+.46);
                    float rim=pow(1-saturate(dot(n,dir)),4);
                    float3 stone=float3(.011,.008,.015)+rock*.065*crown+float3(.068,.028,.012)*crown*crown;
                    float depth=exp(-9*i.ws.y);
                    float fissure=smoothstep(.19,.623,grain.r+rock.g*.08)*(.16+.86*depth)+.811*depth+rim*.38;
                    return half4(stone+gain*fissure*fire(fissure*.85),1);
                }
                if(_Mode<1.5)
                {
                    float age=t-u*.243;
                    float front=smoothstep(-.011,.018,age)*(1-smoothstep(.019,.196,age));
                    float shift=.5+.074*sin(34*u)+.026*sin(124*u)+seam.g*.076;
                    float k=abs(v-shift);
                    float width=.05+.098*lava.r+.019*seam.g+.021*front;
                    float split=1-smoothstep(width,width+.014,k);
                    float flank=exp(-k*7.2)*(1-smoothstep(.58,.97,b));
                    float fork=band(frac(4.1*u-abs(v-.5)*1.31+sin(17*u)*.133+glow.g*.035)-.5,.029)*(1-smoothstep(.36,.93,b));
                    float pulse=1-smoothstep(.427,1.28,age);
                    float chip=1-smoothstep(.003,.038,abs(k-width));
                    float hot=split*(.71+.21*seam.r)+flank*.47+fork*.91+chip*.49+front*.517*flank;
                    float a=gain*smoothstep(-.013,.015,age)*saturate(hot)*(.211+.789*pulse);
                    return half4(fire(hot*(.505+.239*pulse)+front*.21)*a*1.14,a*.84);
                }
                if(_Mode<2.5)
                {
                    float age=t-u*.25;
                    float arrival=age-.034*b+.014*sin(6*v)-.008*glow.g;
                    float lead=smoothstep(-.017,.018,arrival);
                    float trail=1-smoothstep(.061,.278,arrival);
                    float width=.216+.61*smoothstep(-.021,.165,age);
                    float k=abs(b-width+.046*sin(11*u)+.09*glow.g);
                    float hot=1-smoothstep(.052,.273+glow.g*.066,k);
                    float press=1-smoothstep(.013,.119,arrival);
                    float rip=saturate(glow.r*.39+seam.r*.29+glow.g*.34);
                    float wake=1-smoothstep(.019,.82+glow.g*.14,b);
                    float a=lead*trail*gain*(1-smoothstep(.62,.999,b));
                    float f=hot*.539+rip*.324+press*.308+wake*.28;
                    return half4(fire(f)*a*(.47+.79*hot+.397*press),a*.69);
                }
                if(_Mode<5.5)
                {
                    float a=.5+atan2(_Side*i.p.x,_Side*i.p.z)/3.617;
                    float head=.554+.48*smoothstep(.0,.161,t);
                    float tail=.009+.921*smoothstep(.025,.433,t);
                    float edge=smoothstep(tail-.035,tail+.148,a)*(1-smoothstep(head-.033,head+.019,a));
                    float hot=1-smoothstep(.008,.227,abs(a-head+.071));
                    float2 uv=float2(a*2.4-t*1.78,v*.577+t*1.03);
                    float3 flow=SAMPLE_TEXTURE2D(_Heat,sampler_Heat,uv).rgb;
                    float3 fleck=SAMPLE_TEXTURE2D(_Cinder,sampler_Cinder,uv*float2(1.464,.813)).rgb;
                    float shred=saturate(flow.g*.67+fleck.g*.39);
                    float power=edge*gain;
                    if(_Mode>3.5 && _Mode<4.5)
                    {
                        float h=1-smoothstep(.32,1,b);
                        return half4(fire(.872+.097*hot)*power*h,power*h*.7);
                    }
                    if(_Mode>4.5)
                    {
                        float tongue=1-smoothstep(.35,.56,1-v-shred*.987);
                        float taper=smoothstep(.03,.214,v)*tongue;
                        float a2=power*taper*(.77+.21*hot);
                        return half4(fire(.134+.325*v+.331*shred)*a2,a2*.672);
                    }
                    float burn=smoothstep(.073,.312,v+shred*.11);
                    float press=burn*power*(.59+.322*flow.r);
                    float f=.151+.47*v+.173*shred+.164*hot;
                    return half4(fire(f)*press,press*.88);
                }
                if(_Mode<6.5)
                {
                    float axis=1-smoothstep(.158,.999,abs(i.p.x));
                    float hot=1-smoothstep(.142,.712,b);
                    float a=axis*gain*(1-smoothstep(.61,.998,b));
                    return half4(fire(.318+hot*.573+axis*.156)*a*(1.12+.109*_Phase.z),a*.895);
                }
                float cuff=smoothstep(.069,.32,u)*(1-smoothstep(.55,1,u));
                float lip=1-smoothstep(.18,.738+glow.g*.27,b);
                float heat=glow.g*.31+seam.g*.19+lip*.492;
                float alpha=gain*cuff*lip;
                return half4(fire(heat)*alpha*1.07,alpha*.81);
            }
            ENDHLSL
        }
    }
}
