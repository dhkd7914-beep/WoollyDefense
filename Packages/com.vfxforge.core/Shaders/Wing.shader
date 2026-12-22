Shader "VfxForge/Wing"
{
    Properties
    {
        _Fibres("IlluGen BladeFibre",2D)="gray"{}
        [PerRendererData] _Bend("Arm wrist pitch lag",Vector)=(0,0,0,0)
        [PerRendererData] _WingLight("Time alpha travel impact",Vector)=(0,1,0,0)
        [PerRendererData] _Detail("Hand echo jewel",Vector)=(1,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+1" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            ZWrite Off
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Fibres); SAMPLER(sampler_Fibres);
            CBUFFER_START(UnityPerMaterial)
                float4 _Bend, _WingLight, _Detail;
            CBUFFER_END
            struct Input { float3 p:POSITION; float2 uv:TEXCOORD0; float4 attr:TEXCOORD1; };
            struct Varyings { float4 p:SV_POSITION; float2 uv:TEXCOORD0; float4 data:TEXCOORD1; };
            float2 rot(float2 pos,float angle)
            {
                float s,c; sincos(angle,s,c);
                return float2(c*pos.x-s*pos.y,s*pos.x+c*pos.y);
            }

            Varyings vert(Input i)
            {
                Varyings o;
                float3 v=i.p;
                float t=i.uv.y;
                float flex=0;
                if(i.attr.x<4.5)
                {
                    float2 pivot=float2(.985,.643);
                    float hand=smoothstep(.59,1.48,v.x);
                    float move=smoothstep(.12,1.04,i.attr.z);
                    // The primaries project into depth when the wrist turns.
                    float pitch=_Bend.z*(.77+.28*move)+.057*sin(_WingLight.x*7.33+2*t+i.attr.y);
                    float2 tip=rot(v.xy-pivot,_Bend.y*hand);
                    float depth=tip.x*hand;
                    v.z+=depth*sin(pitch);
                    tip.x-=depth*(1-cos(pitch));
                    v.xy=tip+pivot;
                    flex=(_Bend.w+.045*sin(6*_WingLight.x-2.3*t+3*i.attr.y))*t*t*move;
                    v.y+=flex;
                    v.z+=.12*t*t*(i.attr.y-.5);
                    v.xy=rot(v.xy,_Bend.x);
                }
                o.p=TransformObjectToHClip(v);
                o.uv=i.uv;
                o.data=float4(i.attr.xy,i.p.x,flex);
                return o;
            }

            half4 frag(Varyings i):SV_Target
            {
                float q=i.uv.x, t=i.uv.y, x=abs(q);
                float type=i.data.x, id=i.data.y, span=i.data.z;
                float a=_WingLight.y,time=_WingLight.x,impact=_WingLight.w;
                float3 golden=float3(1.36,.674,.138);
                float3 ice=float3(.352,1.38,1.03);
                float3 tip=float3(1.58,1.71,1.17);
                if(type>4.5)
                {
                    float facet=.5+.5*cos(2.09*id+time*4.9);
                    float3 gem=lerp(float3(.004,.029,.092),ice,.023+facet*.36);
                    gem=lerp(gem,ice*1.21,1-smoothstep(.02,.329,t));
                    float trim=smoothstep(.668,.707,t);
                    gem=lerp(gem,lerp(float3(.22,.063,.008),golden,.27+.66*facet),trim);
                    gem+=tip*(1-smoothstep(.008,.025,abs(t-.83)));
                    gem+=ice*impact*.8;
                    return half4(gem*a,a);
                }
                float w=max(.008,fwidth(x)), d=max(.003,fwidth(t));
                float ridge=1-smoothstep(.012,.024+w,abs(q));
                float border=smoothstep(.963-w,.997,x);
                float lightSide=smoothstep(-.12,.19,q);
                float grain=SAMPLE_TEXTURE2D(_Fibres,sampler_Fibres,float2(.045+t*.81-.084*x,.125+x*.697)).r;
                float v=t-.124*x-.046*x*x-.036*grain;
                float barb=.5+.5*cos(v*147+id*4);
                barb=lerp(barb,.5,smoothstep(.008,.04,d));
                float vein=.5+.5*cos(v*35+id*6.17+.669*sin(x*4));
                float spot=smoothstep(.36,.98,t+.033*grain);
                float sheen=_WingLight.z*exp2(-6.4*abs(.71*span+.32*t-frac(time*1.41+.27)*3.03));
                // Deep shadow on the covered vane. The forward vane catches the light.
                float3 navy=float3(.003,.016,.052), green=float3(.009,.376,.308);
                float3 c=lerp(navy,green,saturate(.087+.512*spot+.34*grain+.185*id));
                float shade=(.36+.48*lightSide+.136*grain+.15*barb+.15*vein)*(.55+.55*t);
                c*=shade;
                float cut=step(.5,type);
                if(type<1.5)
                {
                    float division=.591+.229*id;
                    float edgeLine=t+.078*q-.018*grain;
                    float mark=smoothstep(division-.037,division+.042,edgeLine);
                    float ink=(1-cut)*(.285+.65*id);
                    c*=1-.71*mark*ink;
                    c*=.59+.41*smoothstep(.29,.88,t);
                    // Cooler sky reflection on the upper vane, blue-black along the underside.
                    float skim=smoothstep(.49,.94,t)*smoothstep(.28,.97,lightSide)*(1-.7*id);
                    c+=float3(.033,.19,.37)*skim;
                    c+=ice*.052*smoothstep(.77,.99,v);
                    c+=golden*(1-smoothstep(.002,.009+d,abs(edgeLine-division)))*ink*(.39+.37*lightSide);
                    c+=ice*(.061+.147*spot)*smoothstep(.76,.99,t);
                    c+=ice*(.112*ridge+.211*border)*(.63+.51*spot);
                }
                else if(type<3.5)
                {
                    float cover=step(2.5,type);
                    c=lerp(c,navy,.52*cover);
                    c+=ice*(.081+.22*cover)*spot*(.34+.68*lightSide);
                    c*=.39+.62*smoothstep(.23,.84,t);
                    c+=lerp(golden*.42,ice*.34,cover)*border*.63;
                    float occlusion=1-smoothstep(.21,.78,t);
                    c*=1-.6*occlusion;
                    c+=float3(.023,.061,.159)*lightSide*(1-spot);
                    c+=ice*.14*ridge;
                }
                else
                {
                    c=lerp(float3(.037,.019,.012),golden,.087+.7*lightSide*(.46+.54*vein));
                    c+=golden*(ridge*.67+border*.64)+tip*.36*spot;
                }
                c+=ice*(sheen*.81+abs(i.data.w)*.42)*(.43+.58*t);
                c+=ice*(.075+.55*border+.36*ridge)*impact;
                c+=tip*(.12+.32*impact)*smoothstep(.945,.994,t);
                if(type<2.)
                {
                    float skim=abs(t-.866-.042*q-.051*id);
                    c+=golden*.27*(1-smoothstep(.001,.007+d,skim))*smoothstep(.28,.9,id);
                    c+=ice*(.05+.21*id)*smoothstep(.75,.97,t)*lightSide;
                }
                if(_Detail.y>.5)
                {
                    a*=saturate(border*.85+ridge*.63+spot*.46);
                    c=ice;
                }
                return half4(c*a,a);
            }
            ENDHLSL
        }
    }
}
