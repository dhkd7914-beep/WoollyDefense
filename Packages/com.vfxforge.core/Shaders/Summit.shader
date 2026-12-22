Shader "VfxForge/Summit"
{
    Properties
    {
        [NoScaleOffset] _Veil("Veil",2D)="gray"{}
        [NoScaleOffset] _Lode("Lode",2D)="black"{}
        _Region("Region",Float)=0
        _Zone("Surface",Float)=0
    }
    SubShader
    {
        Tags {"RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry"}
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "VfxForgeCommon.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float _Region,_Zone;
        CBUFFER_END
        TEXTURE2D(_Veil); SAMPLER(sampler_Veil);
        TEXTURE2D(_Lode); SAMPLER(sampler_Lode);
        float4 _DuelGlow, _DuelPoint;
        struct Inp { float3 vertex:POSITION; float3 normal:NORMAL; float4 tex:TEXCOORD0; };
        struct It { float4 pos:SV_POSITION; float3 p:TEXCOORD0; float3 n:TEXCOORD1; float3 uv:TEXCOORD2; };
        It vert(Inp i)
        {
            It o; o.p=TransformObjectToWorld(i.vertex);
            o.pos=TransformWorldToHClip(o.p);
            o.n=TransformObjectToWorldNormal(i.normal);
            o.uv=i.tex.xyz;
            return o;
        }
        half4 depth(It i):SV_Target{return 0;}
        ENDHLSL
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            float3 choose(float3 a,float3 b,float3 c){return _Region<.5?a:(_Region<1.5?b:c);}
            float vNoise(float2 p){return SAMPLE_TEXTURE2D(_Veil,sampler_Veil,frac(p)).r;}
            float engrave(float d,float w){return 1-smoothstep(w,w+max(fwidth(d),.0004),abs(d));}
            float3 sky(float3 ray,float3 sun,float3 mist,float3 hot)
            {
                float t=VfxTime();
                float h=ray.y;
                float sunDist=length(ray-sun);
                float2 plane=ray.xz/(.29+max(h,0));
                float2 a=plane*float2(.118,.067)+t*float2(.004,.001);
                float n1=vNoise(a+vNoise(a*.53)*.011);
                float n2=vNoise(a*float2(1.34,2.6)+float2(.03,-.004*t));
                float cloud=smoothstep(.27,.83,n1*.65+n2*.35);
                float glow=exp2(-5*sunDist);
                float3 upper=choose(float3(.006,.01,.043),float3(.095,.009,.026),float3(.01,.055,.12));
                float3 col=lerp(mist,upper,saturate(pow(saturate(h*1.61),.64)));
                col*=1-.41*cloud;
                col+=mist*cloud*smoothstep(.07,.42,h)*.18;
                col+=hot*(glow*.34+glow*cloud*.46);
                float aSun=_Region<.5?.128:(_Region<1.5?.103:.066);
                float disc=1-smoothstep(aSun,aSun+.0018,sunDist);
                float veil=smoothstep(.42,.68,cloud)*.45;
                col=lerp(col,hot*(1.43-veil),disc);
                if (_Region<.5)
                {
                    col=lerp(col,upper*.35,1-smoothstep(.103,.106,sunDist));
                    col+=hot*(.27*engrave(sunDist-.151,.0016)+.082*engrave(sunDist-.258,.0012));
                }
                return col;
            }
            half4 frag(It i):SV_Target
            {
                float3 v=normalize(GetWorldSpaceViewDir(i.p));
                float3 n=normalize(i.n);n=dot(n,v)<0?-n:n;
                float3 sun=normalize(choose(float3(-1,.253,-.14),float3(-1,.119,.158),float3(-1,.21,-.42)));
                float3 mist=choose(float3(.205,.241,.51),float3(.81,.159,.089),float3(.269,.552,.53));
                float3 hot=choose(float3(.87,.76,1.16),float3(1.45,.74,.33),float3(1.17,1.09,.68));
                float3 ink=choose(float3(.012,.013,.046),float3(.032,.011,.024),float3(.006,.035,.04));
                if (_Zone>.5 && _Zone<1.5) return half4(sky(-v,sun,mist,hot),1);
                if (_Zone>1.5)
                {
                    float kind=i.uv.x;
                    float r=length(i.p.xz);
                    float lit=saturate(dot(n,sun));
                    float haze=saturate((r-12)*.0105);
                    float fog=exp2(-max(0,i.p.y)*.51);
                    float3 stone=ink*(.44+lit*.67)+hot*(.017*lit*lit);
                    if(kind>9) return half4(lerp(ink,mist,.085+.154*(kind-10)+.128*fog),1);
                    if(kind>1.5 && kind<2.5) stone=float3(.175,.019,.008)*(.45+.51*lit);
                    if(kind>2.5 && kind<3.5) stone=hot*(.039+.108*lit);
                    if(kind>3.5 && kind<4.5) stone=hot*.82;
                    if(kind>4.5)
                    {
                        float edge=pow(saturate(dot(-v,sun)),7);
                        float crown=saturate(i.p.y*.144);
                        stone=ink*(.42+.35*lit)+.018*mist*lit;
                        if (_Region>1.5) stone+=mist*(.011+.046*crown*lit)+hot*edge*(.046*lit+.07)*crown;
                    }
                    float amount=saturate(haze*.47+fog*(.021+.14*haze));
                    if (_Region>1.5) amount=saturate(.022+haze*.73+(.128+.064*haze)*exp2(-max(i.p.y,.01)*.84));
                    return half4(lerp(stone,mist,amount),1);
                }
                float2 p=i.p.xz;
                float r=length(p);
                float2 lode=SAMPLE_TEXTURE2D(_Lode,sampler_Lode,frac(p*.119)).rg;
                float rock=vNoise(p*float2(.058,.117));
                float grain=vNoise(p*.31);
                float2 cell=p*float2(.73,.69);
                if(_Region>1.5)cell+=float2(.5*frac(floor(cell.y)*.5),0);
                float2 edge=abs(frac(cell+.5)-.5);
                float join=saturate(1-min(edge.x/max(.008,fwidth(p.x)),edge.y/max(.008,fwidth(p.y))));
                float shine=saturate(dot(reflect(-v,float3(0,1,0)),sun));
                float layer=saturate(.51*rock+.36*grain+.75*lode.x);
                float3 ground=ink*(1.03+.95*layer)+.033*mist;
                ground+=mist*pow(1-saturate(v.y),2.9)*(.014+.12*layer);
                ground+=hot*(pow(shine,19)*.11+pow(shine,150)*.23)*(.023+.83*layer);
                ground*=1-.42*join;
                float3 inlay=float3(.67,.41,.16);
                if(_Region<.5)
                {
                    float radial=abs(frac((r-.83)/2)-.5);
                    float thin=engrave(radial-.49,.003)+engrave(radial-.452,.002);
                    float2 polar=p/max(.001,r);
                    float arc=atan2(polar.x,polar.y);
                    float dash=step(.82,frac(arc*18.46))*engrave(radial-.42,.018);
                    ground+=inlay*(thin*.173+.17*dash)*smoothstep(.91,2,r);
                    ground+=float3(.057,.091,.29)*smoothstep(.32,.83,lode.x);
                }
                else if(_Region<1.5)
                {
                    ground+=inlay*engrave(abs(p.x)-4.37,.014)*.264;
                    ground+=float3(.131,.002,.003)*smoothstep(.21,.73,lode.x);
                }
                else
                {
                    ground+=float3(.032,.056,.039)*layer;
                    float shadow=vNoise(p*.039+.003*VfxTime());
                    ground*=.66+.58*smoothstep(.15,.64,shadow);
                    float ruta=engrave(abs(p.y)-3.7,.015)+engrave(r-6.213,.017);
                    ground+=float3(.123,.088,.032)*ruta;
                }
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 q=ComputeScreenPos(TransformWorldToHClip(i.p));
                #else
                    float4 q=TransformWorldToShadowCoord(i.p);
                #endif
                ground*=lerp(.084,1,GetMainLight(q).shadowAttenuation);
                float3 delta=_DuelPoint.xyz-i.p;
                float atten=saturate(1-dot(delta,delta)/max(.00001,_DuelPoint.w*_DuelPoint.w));
                float gleam=pow(saturate(dot(reflect(-v,float3(0,1,0)),normalize(delta+.00001))),8);
                ground+=_DuelGlow.rgb*_DuelGlow.w*atten*atten*(.051+.311*gleam)*(.36+layer);
                ground=lerp(ground,ink,smoothstep(10,19,r));
                return half4(ground,1);
            }
            ENDHLSL
        }
        Pass
        {
            Tags{ "LightMode"="DepthOnly" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment depth
            ENDHLSL
        }
    }
}
