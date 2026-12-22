Shader "VfxForge/DuelStage"
{
    Properties
    {
        _BaseColor ("Body", Color) = (.3,.4,.5,1)
        _Trim ("Inlay", Color) = (.76,.8,.94,1)
        [NoScaleOffset] _Grain ("IlluGen grain", 2D) = "gray" {}
        _Smoothness ("Polish", Range(0,1)) = .78
        [HideInInspector] _Heavy ("Ember", Float) = 0
        [HideInInspector] _Cull ("Cull", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "VfxForgeCommon.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor, _Trim;
            float _Heavy, _Smoothness, _Cull;
        CBUFFER_END
        // Scene-local strike light, assigned and cleared by the sequencer for each camera sample.
        float4 _DuelPoint, _DuelGlow;
        TEXTURE2D(_Grain); SAMPLER(sampler_Grain);

        struct Input
        {
            float3 p:POSITION;
            float3 n:NORMAL;
            float4 motion:TEXCOORD0;
            half4 tint:COLOR;
        };

        float3 positionWS(Input i)
        {
            float3 p = i.p;
            #if defined(_LAND)
                float t = i.motion.z;
                float wind = 3.83*t + 2.47*i.motion.y + i.motion.w - VfxTime()*2.03;
                p.xz += step(1.5,i.motion.x)*t*float2(.075*sin(wind),.115*sin(wind*1.34));
            #endif
            return TransformObjectToWorld(p);
        }
        float4 depthVert(Input i):SV_POSITION { return TransformWorldToHClip(positionWS(i)); }
        half4 depthFrag():SV_Target { return 0; }
        ENDHLSL

        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ _LAND _HORIZON _PLATE _STEEL
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            struct Varyings
            {
                float4 pos:SV_POSITION;
                float3 ws:TEXCOORD0;
                float4 uv:TEXCOORD1;
                half3 n:TEXCOORD2;
                half3 tint:COLOR;
            };
            Varyings vert(Input i)
            {
                Varyings o;
                o.ws = positionWS(i);
                o.pos = TransformWorldToHClip(o.ws);
                o.uv = i.motion;
                o.n = TransformObjectToWorldNormal(i.n);
                o.tint = i.tint.rgb;
                return o;
            }

            float grain(float2 p)
            {
                return SAMPLE_TEXTURE2D(_Grain, sampler_Grain, .04+.92*abs(frac(p)*2-1)).r;
            }
            float band(float d,float wd,float aa)
            {
                return 1-smoothstep(wd,wd+aa,abs(d));
            }

            float3 skyLight() { return normalize(float3(-.99,.091,.139)); }
            float shadeAt(float3 p)
            {
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 c = ComputeScreenPos(TransformWorldToHClip(p));
                #else
                    float4 c = TransformWorldToShadowCoord(p);
                #endif
                return GetMainLight(c).shadowAttenuation;
            }

            half3 heaven(float3 ray)
            {
                float d=length(ray-skyLight());
                float2 uv=float2(.637*ray.z+.441*ray.x,ray.y);
                float cloud=grain(.125+uv*float2(.49,2.1));
                float wisps=grain(.372+uv*float2(.75,4.95)+cloud*.078);
                float veil=smoothstep(.36,.8,.69*cloud+.41*wisps);
                float g=exp2(-max(0,ray.y)*7.7);
                float3 c=lerp(float3(.019,.066,.163),float3(.225,.113,.141),g);
                c+=float3(.213,.071,.033)*exp2(-2.01*d)*g;
                c=lerp(c,float3(.092,.093,.17),veil*.57);
                c+=float3(.42,.165,.061)*exp2(-5.39*d)*(.49+.47*cloud);
                c+=float3(.64,.401,.196)*(1-smoothstep(.041,.044,d))*(1-.54*veil);
                return c;
            }

            half3 surface(Varyings i,float3 n,float3 v)
            {
                float3 p=i.ws;
                float2 uv=float2(.57*p.x+.91*p.z,p.y+.067*p.x);
                float rough=grain(uv*float2(.174,.28));
                float light=saturate(dot(n,normalize(float3(.448,.76,.47)))*.5+.5);
                float3 c=i.tint*(.24+.56*light)*(.67+.65*rough);
                if(i.uv.x>1.5)
                {
                    float2 q=i.uv.yz;
                    float hem=band(abs(q.x-.5)-.446,.018,.012)+band(q.y-.076,.005,.005);
                    float emblem=band(abs(q.x-.5)+abs(q.y-.324)*3.4-.279,.025,.014);
                    emblem+=band(q.x-.5,.04,.009)*band(q.y-.324,.041,.011);
                    c=lerp(c,float3(.45,.246,.093),saturate(hem+emblem)*.54);
                }
                else if(i.uv.x>.5) c=i.tint*.71;
                float r=length(p.xz);
                float fog=smoothstep(16,108,r);
                float mist=exp2(-.41*max(0,p.y))*smoothstep(14,50,r);
                float horizon=pow(saturate(dot(normalize(p),skyLight())),7);
                c+=float3(.013,.014,.026)+float3(.065,.041,.037)*saturate(n.y)*light;
                c+=float3(.11,.055,.028)*pow(saturate(dot(n,skyLight())),3);
                float3 haze=lerp(float3(.104,.132,.209),float3(.261,.119,.128),horizon);
                c=lerp(c,haze,saturate(.066+.86*fog+.215*mist));
                return c*(.76+.24*smoothstep(.024,1.929,p.y));
            }

            half3 alloy(Varyings i, float3 n, float3 v)
            {
                float3 reflected = reflect(-v,n);
                float edge = pow(1-saturate(dot(n,v)),4);
                float key = dot(reflected, normalize(float3(-.43,.88,.19)));
                float softbox = smoothstep(.18,.62,key)*(1-smoothstep(.70,.91,key));
                float strip = band(key-.655,.017,.043);
                float glint = pow(saturate(dot(reflected,normalize(float3(.85,.23,-.66)))),18);
                float fresnel = saturate(.52+.48*dot(n,GetMainLight().direction));
                float3 base = _BaseColor.rgb;
                float3 gold = _Trim.rgb;
                #if defined(_STEEL)

                    if (_Heavy<.5)
                    {
                        // DoubleL sword uses the local Y axis. The guard terminates at y=.155.
                        float3 p=TransformWorldToObject(i.ws);
                        float y=p.y;
                        float w=abs(p.z);
                        float aa=max(.001,fwidth(w));
                        float3 silver=gold*(.28+.27*fresnel+.28*strip+.27*edge+.22*glint);
                        float3 black=float3(.013,.039,.049);
                        if(y<.107)
                            return black+.145*gold*band(frac(y*28+p.z*10)-.5,.055,.08);
                        if(y<.161 || w>.041)
                            return lerp(.25*base,silver,.45+.24*edge+.2*softbox);
                        float pattern=grain(.07+float2(w*4.9,y*.24));
                        float edgeLine=smoothstep(.014-aa,.016+aa,w+.012*(pattern-.51));
                        float3 steel=lerp(base*(.42+.28*fresnel)+.111*gold,silver,edgeLine);
                        return steel+.28*gold*band(w-.027,.004,aa);
                    }
                    // Frank GreatSword: hilt to z=.083, cross guard to .194, two bevels at |y|=.060 and .121.
                    float3 local = TransformWorldToObject(i.ws);
                    float z = local.z;
                    float w = abs(local.y);
                    float aa = max(fwidth(w),.001);
                    float along = max(fwidth(z),.001);
                    float facets = .34+.27*fresnel+.15*softbox+.27*strip;
                    float3 copper = float3(.65,.28,.064)*facets;
                    if (z<.083)
                    {
                        float wrap = band(frac(z*25+local.y*9)-.5,.06,along*20);
                        float endcap = 1-smoothstep(-.471,-.46,z);
                        return lerp(float3(.033,.014,.013)+.037*wrap,copper,endcap);
                    }
                    if (z<.194 || z>1.55)
                    {
                        float rim = band(z-.137,.009,along)+band(z-1.595,.009,along);
                        return copper*(.51+.43*edge)+gold*(.26*rim+.14*strip+.094);
                    }
                    float temper = grain(local.yz*float2(1.6,.15));
                    float bevel = smoothstep(.057-aa,.060+aa,w);
                    float channel = band(w,.017,aa);
                    float seam = band(w-.052,.0035,aa)+band(w-.021,.002,aa);
                    float highlight = band(w-.110,.008,aa);
                    float mark = band(abs(z-.346)+w*1.64-.104,.006,max(aa,along));
                    float3 billet = float3(.106,.117,.142)*(.57+.51*temper+.72*softbox+.43*edge);
                    float3 polished = float3(.62,.58,.51)*(.34+.39*fresnel+.30*strip+.33*glint);
                    float3 metal = lerp(billet,polished,bevel);
                    return metal*(1-.67*channel)+gold*(.37*seam+.61*highlight+.45*mark+.14*strip);

                #else
                    float type=i.uv.x;
                    float2 q=i.uv.yz;
                    float cloth=type<8?1:0;
                    float grit=grain(lerp(q*float2(1.4,3.62),i.uv.xy*1.91,cloth));
                    float3 silk=base*(.43+.55*fresnel)*(.73+.41*grit);
                    float3 black=lerp(float3(.021,.049,.082),float3(.046,.021,.027),_Heavy);
                    float3 spec=lerp(float3(.93,.98,1),float3(1,.69,.39),_Heavy);
                    float3 iron=black*(.59+fresnel+.31*grit)+spec*(.043*softbox+.064*glint+.039*strip);
                    float3 c=iron;
                    float groove=band(frac(q.x*16)-.5,.033,.044);
                    float detail=saturate(.067/max(.006,fwidth(q.x)));
                    if (type<8)
                    {
                        // Indigo or dark oxblood foundation; hands, face and joints stay subdued.
                        c=iron*.73+silk*.16;
                    }
                    else if(type<10.5)
                    {
                        c=silk*(1-.176*groove*detail)+spec*(.063*softbox+.117*glint+.096*strip);
                    }
                    else if(type<11.5)
                    {
                        c=gold*(.22+.279*fresnel+.133*grit+.176*softbox+.272*glint+.24*strip);
                    }
                    else if(type>14.5) c=base*.46+gold*(.19+.36*glint+.17*fresnel);
                    else if(type>13.5) c=gold*1.42;
                    else if(type>12.5) c=silk*(.771+.11*groove*detail);
                    float farShot=smoothstep(3,12,length(GetWorldSpaceViewDir(i.ws)));
                    c+=gold*(.078+.084*farShot)*pow(1-saturate(dot(n,v)),1.8);
                    c+=base*(.054+.086*farShot)*lerp(1.19,.67,_Heavy);
                    c+=float3(.31,.47,.66)*pow(saturate(dot(reflected,normalize(float3(-.57,.61,.55)))),11)*.23;
                    return c*lerp(.77,1,shadeAt(i.ws));
                #endif
            }

            half3 paving(float3 p, float3 v)
            {
                float2 x=p.xz;
                float dist=length(x);
                float grime=grain(.18+x*.049);
                float fleck=grain(x*.53+.07*grime);
                float2 tile=x/float2(1.57,1.03);
                tile+=.016*grime+.007*fleck;
                tile.x+=.5*floor(tile.y);
                float2 cell=abs(frac(tile)-.5);
                float d=.5-max(cell.x,cell.y);
                float aa=max(.001,.63*max(length(ddx(x)),length(ddy(x))));
                float dip=.55*band(d,.005,.46*aa);
                float bevel=.29*band(d-.012,.002,.44*aa)*saturate(.03/aa);
                float bright=.55+.19*grime+.21*fleck+.198*VfxHash21(floor(tile));
                float3 c=_BaseColor.rgb*bright;
                // Shallow pooling, distorted sky and dark reflections at the real parapet radius.
                float pooling=grain(float2(.197*x.x+.083*x.y,.071*x.x-.113*x.y)+.33);
                float wet=.39+.45*smoothstep(.19,.69,.45*grime+.26*fleck+.29*pooling);
                float w=grain(x*float2(.95,.27));
                float3 normal=normalize(float3(.106*(grime-.5),1,.066*(w-.5)));
                float3 ray=reflect(-v,normal);
                float2 ahead=normalize(ray.xz+.0001);
                float b=dot(ahead,x);
                float t=max(0,sqrt(max(0,19*19-dot(x,x)+b*b))-b);
                float arc=atan2(x.y+ahead.y*t,x.x+ahead.x*t);
                float wall=1.02+1.08*smoothstep(.54,.95,cos(18*arc))+.42*sin(32*arc);
                float clearance=ray.y*t/max(.011,length(ray.xz));
                float open=smoothstep(wall-.58,wall+1.22,clearance);
                float glint=pow(saturate(dot(ahead,normalize(skyLight().xz))),37);
                float3 bounce=lerp(float3(.018,.028,.042),float3(.078,.11,.183),open);
                bounce+=float3(.54,.208,.089)*glint*exp2(-ray.y*3.71)*open*(.48+.63*fleck);
                float lamp=pow(saturate(cos(24*arc)),16)*(1-smoothstep(.05,1.13,abs(clearance-1)));
                bounce+=float3(.52,.146,.036)*lamp*(.23+.77*w);
                c+=bounce*wet*(.17+.74*pow(1-saturate(v.y),2));
                c*=1+bevel-dip;
                float border=abs(x.x)-3.98;
                float inlay=band(border,.021,aa)+.61*band(border-.176,.012,aa);
                inlay+=.56*band(border-.083,.049,aa)*band(frac(.98*x.y)-.5,.016,aa);
                c=lerp(c,_Trim.rgb,saturate(inlay)*.24*saturate(.027/aa));
                c*=lerp(.34,1,shadeAt(p));
                c*=1-.36*smoothstep(8,18,dist);
                return c;
            }

            half3 strikeLight(float3 p, float3 n, float3 v)
            {
                float3 delta=_DuelPoint.xyz-p;
                float d2=dot(delta,delta);
                float r2=_DuelPoint.w*_DuelPoint.w;
                if(_DuelPoint.w<=0 || _DuelGlow.w<=0 || d2>=r2) return 0;
                float fade=saturate(1-d2/max(.0001,r2));
                float3 L=delta*rsqrt(max(d2,.00001));
                float diffuse=saturate(dot(n,L));
                float sheen=saturate(dot(reflect(-v,n),L));
                float rim=pow(1-saturate(dot(n,v)),2.5);
                float3 light=_DuelGlow.rgb*_DuelGlow.w*fade*fade;
                #if defined(_PLATE) || defined(_STEEL)
                    float highlight=.23*pow(sheen,9)+.32*pow(sheen,41);
                    return light*(.029+.164*diffuse+.19*rim*(.26+.74*diffuse)+highlight);
                #else
                    // A broad, broken reflection stretches towards the viewer over the wet paving.
                    float film=.61+.37*SAMPLE_TEXTURE2D_LOD(_Grain,sampler_Grain,
                        .04+.92*abs(frac(p.xz*float2(.31,.83))*2-1),2).r;
                    float streak=pow(sheen,6)*.176+pow(sheen,31)*.36;
                    return light*(.028+.118*diffuse+streak*(.71+.29*rim))*film;
                #endif
            }

            half4 frag(Varyings i):SV_Target
            {
                float3 v = normalize(GetWorldSpaceViewDir(i.ws));
                float3 n = normalize(i.n);
                n = dot(n,v)<0 ? -n : n;
                #if defined(_HORIZON)
                    return half4(heaven(-v),1);
                #elif defined(_LAND)
                    return half4(surface(i,n,v),1);
                #elif defined(_PLATE) || defined(_STEEL)
                    return half4(alloy(i,n,v)+strikeLight(i.ws,n,v),1);
                #else
                    return half4(paving(i.ws,v)+strikeLight(i.ws,n,v),1);
                #endif
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex depthVert
            #pragma fragment depthFrag
            #pragma shader_feature_local _ _LAND
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex shadowVert
            #pragma fragment depthFrag
            #pragma shader_feature_local _ _LAND
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float3 _LightDirection;
            float3 _LightPosition;
            float4 shadowVert(Input i):SV_POSITION
            {
                float3 p = positionWS(i);
                float3 n = TransformObjectToWorldNormal(i.n);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 towardLight = normalize(_LightPosition-p);
                #else
                    float3 towardLight = _LightDirection;
                #endif
                return TransformWorldToHClip(ApplyShadowBias(p,n,towardLight));
            }
            ENDHLSL
        }
    }
}
