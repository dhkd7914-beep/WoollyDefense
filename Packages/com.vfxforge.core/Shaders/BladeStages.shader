Shader "VfxForge/BladeStages"
{
    Properties
    {
        _BaseColor ("Body", Color) = (.3,.4,.5,1)
        _Trim ("Inlay", Color) = (.76,.8,.94,1)
        [NoScaleOffset] _Grain ("IlluGen SaltFlow", 2D) = "gray" {}
        _Smoothness ("Polish", Range(0,1)) = .78
        _Cut ("Bamboo strike time", Float) = 2.665
        _ActionTime ("Outside preview, local time", Float) = 0
        [HideInInspector] _Night ("Grove", Float) = 0
        [HideInInspector] _Enemy ("Enemy", Float) = 0
        [HideInInspector] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "VfxForgeCommon.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor, _Trim;
            float _Night, _Enemy, _Smoothness, _Cut, _ActionTime, _Cull;
        CBUFFER_END
        TEXTURE2D(_Grain); SAMPLER(sampler_Grain);

        struct Input
        {
            float3 p:POSITION;
            float3 n:NORMAL;
            float4 motion:TEXCOORD0;
            half4 tint:COLOR;
        };
        float cutTime()
        {
            return (_VfxForgeClock.y > .5 ? _VfxForgeClock.x : _ActionTime)-_Cut;
        }
        float3 positionWS(Input i)
        {
            float3 p = i.p;
            #if defined(_BAMBOO)
                // The upper stalk slides down its actual cut plane. The short recoil settles on the stump.
                float dt = cutTime()-.095;
                float w = step(.5,i.motion.x);
                float weight = .5+.5*sin(5.41*i.motion.y+1);
                float settle = smoothstep(0,.39+.057*weight,dt)+.14*exp2(-130*(dt-.356)*(dt-.356));
                float shift = -i.motion.z*settle*w*(1.33+.29*weight);
                float tilt = shift*(.36+.83*weight)*(p.y-1.35-.165*i.motion.y);
                float part = smoothstep(0,.03,dt+.095)*(1-smoothstep(.18,.55,dt));
                p.x += shift+tilt;
                p.y += .165*shift + part*w*.057;
                p.z -= shift*.21 - tilt*.44;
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
            #pragma shader_feature_local _ _LAND _HORIZON _BAMBOO _PLATE _STEEL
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
            float3 skyLight()
            {
                return normalize(lerp(float3(-.81,.107,.57),float3(-.978,.086,.208),_Night));
            }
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
                float d = length(ray-skyLight());
                float2 cloud = float2(dot(ray.xz,float2(.4,.916)),ray.y);
                float vapor = grain(.21+cloud*float2(.24,1.82));
                float haze = grain(cloud*float2(.11,3.1)+.62+.041*vapor);
                float dusk = saturate(.68*vapor+.42*haze);
                float falloff = exp2(-max(ray.y,0)*6.6);
                float3 top = lerp(float3(.046,.024,.063),float3(.004,.013,.040),_Night);
                float3 low = lerp(float3(.289,.112,.092),float3(.039,.108,.152),_Night);
                float3 light = lerp(float3(.89,.354,.131),float3(.36,.64,.76),_Night);
                float3 c = lerp(top,low,falloff)*(.78+.38*dusk);
                c += light*exp2(-7*d)*(.107+.26*dusk);
                float disc = 1-smoothstep(.052,.054,d);
                float maria = grain(.32+2.1*cloud);
                c += light*(.69+.15*maria)*disc;
                c += light*.079*smoothstep(.57,.86,haze)*exp2(-d*3.4);
                return c;
            }

            half3 surface(Varyings i, float3 n, float3 v)
            {
                float3 p = i.ws;
                float2 q = float2(p.x+.74*p.z,p.y-.2*p.z);
                float wrinkle = grain(q*float2(.21,.026));
                float veins = grain(q*float2(.66,.093)+.05*wrinkle);
                float lum = saturate(.48+.52*dot(n,normalize(float3(.71,.65,-.29))));
                float edge = pow(1-saturate(dot(n,v)),3);
                float3 side = lerp(float3(1,.62,.46),float3(.49,.88,1),_Night);
                float3 c = i.tint*(.17+.59*lum+.15*edge)*(.74+.32*wrinkle+.16*veins);
                #if defined(_BAMBOO)
                    // Longitudinal fibres and the polished strip along the curved exterior.
                    float polish = pow(saturate(dot(reflect(-v,n),normalize(float3(-.47,.15,-.84)))),9);
                    float fibre = grain(float2(1.42*(p.x-.47*p.z),.026*p.y));
                    c *= .59+.43*lum+.36*fibre;
                    c += float3(.037,.15,.131)*(.33*lum+.58*edge+polish*(.44+.40*fibre));
                    float bevel = i.uv.w;
                    float d = cutTime();
                    float glint = smoothstep(-.025,.013,d)*(1-smoothstep(.33,.87,d));
                    float seam = p.y-1.35-.165*p.x;
                    c += float3(.28,.63,.61)*glint*band(seam,.012,.017);
                    return lerp(c,float3(.78,.82,.52)+float3(.63,1.04,1.1)*glint,bevel);
                #else
                    c += side*pow(saturate(dot(n,skyLight())*.5+.5),6)*.061;
                    c += float3(.031,.027,.038)*(.33+.37*lum+.26*edge);
                    c += (1-_Night)*float3(.128,.058,.039)*saturate(n.y)*(.52+.42*wrinkle);
                    float r = length(p.xz);
                    float fog = smoothstep(11,72,r);
                    float mist = exp2(-.42*max(0,p.y))*smoothstep(12,42,r);
                    float3 depth = lerp(float3(.237,.097,.097),float3(.028,.088,.13),_Night);
                    c = lerp(c,depth,.64*fog+.13*mist);
                    return c * lerp(.75,1,smoothstep(-.2,1,p.y));
                #endif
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
                    if (_Night>.5)
                        return base*(.27+.43*fresnel+.16*softbox) + gold*(.18+.46*strip+.41*edge+.2*glint);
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
                    float head = 1-step(1,i.uv.x);
                    float2 q = float2(abs(frac(i.uv.x)-.5),i.uv.y);
                    float slit = q.y-.592-.32*q.x;
                    float visor = head*band(slit,.084,.017)*(1-smoothstep(.21,.25,q.x));
                    float eye = head*band(slit,.008,.011)*(1-smoothstep(.115,.176,q.x));
                    float crest = head*band(q.x-.022-.35*max(0,slit-.09),.009,.011)*smoothstep(.07,.115,slit);
                    float ridge = (q.y-.51*q.x)*7.3+.165*abs(sin(20*q.x));
                    float plate = abs(frac(ridge+.5)-.5);
                    float aa = max(fwidth(ridge),.006);
                    float detail = saturate(.164/aa)*(1-head);
                    float gap = band(plate,.043,aa)*detail;
                    float brass = band(plate-.094,.014,.76*aa)*detail;
                    float brace = band(q.x-.183+.029*cos(11*q.y),.042,.014)*(1-head);
                    float shine = .20*softbox+.17*glint+.36*strip;
                    float3 metal = lerp(base,float3(.025,.037,.052),.78*brace);
                    // Pale reflected light separates the far silhouettes without saturating the lacquer.
                    float bright = smoothstep(.36,.81,fresnel);
                    float3 c = metal*(.26+.41*bright+.21*fresnel+shine);
                    c += lerp(base,float3(.86,.92,1),.36)*shine*_Smoothness;
                    c *= (1-.72*gap)*(1-.95*visor);
                    c += gold*(.56*edge+.21*brass+.40*crest+.82*eye);
                    float farShot = smoothstep(3,10,length(GetWorldSpaceViewDir(i.ws)));
                    c += (base*.19+gold*.039)*(farShot+.36*_Enemy);
                    c += .12*gold*pow(saturate(1-dot(n,v)),1.65);
                    return c * lerp(.83,1,shadeAt(i.ws));
                #endif
            }

            half3 paving(float3 p, float3 v)
            {
                float2 x = p.xz;
                float dist = length(x);
                float grime = grain(.18+x*.049);
                float fleck = grain(x*.53+.07*grime);
                float2 tile = x/lerp(float2(1.8,1.12),float2(1.02,1.66),_Night);
                tile += .026*grime+.006*fleck;
                tile.x += .5*floor(tile.y);
                float2 cell = abs(frac(tile)-.5);
                float dy = .5-max(cell.x,cell.y);
                float aa = max(.001,.62*max(length(ddx(x)),length(ddy(x))));
                float dip = .49*band(dy,.005,.56*aa);
                float bevel = .20*band(dy-.012,.002,.51*aa)*saturate(.032/aa);
                float bright = .78+.31*grime+.16*fleck+.084*VfxHash21(floor(tile));
                float3 c = _BaseColor.rgb * (bright+.18) * (1+bevel-dip);
                float2 tilt = float2(grime-.5,fleck-.5)*float2(.17,.085);
                float3 ray = reflect(-v,normalize(float3(tilt.x,1,tilt.y)));
                float2 ahead = ray.xz/max(.01,length(ray.xz));
                float gleam = pow(saturate(dot(ahead,normalize(skyLight().xz))),24);
                float sheen = pow(saturate(1-v.y),2);
                float shafts = grain(float2(.76*dot(ahead,float2(.53,.85)),.065*ray.y));
                float3 tint = lerp(float3(.224,.089,.058),float3(.067,.217,.281),_Night);
                c += tint*(.1+.67*gleam)*(.14+.86*sheen)*(.32+.6*grime)*(.42+.79*shafts);
                // Two narrow borders flank the action lane. The centre stays unmarked.
                float border = abs(x.x)-4.05;
                float inlay = band(border,.019,aa)+.45*band(border-.135,.011,aa);
                inlay += .46*band(border-.067,.067,aa)*band(frac(.82*x.y)-.5,.016,aa);
                c = lerp(c,_Trim.rgb,saturate(inlay)*.28*saturate(.027/aa));
                c *= lerp(.29,1,shadeAt(p));
                c *= 1-.29*smoothstep(6,21,dist);
                return lerp(c,tint*.39,smoothstep(16,37,dist));
            }

            half4 frag(Varyings i):SV_Target
            {
                float3 v = normalize(GetWorldSpaceViewDir(i.ws));
                float3 n = normalize(i.n);
                n = dot(n,v)<0 ? -n : n;
                #if defined(_HORIZON)
                    return half4(heaven(-v),1);
                #elif defined(_LAND) || defined(_BAMBOO)
                    return half4(surface(i,n,v),1);
                #elif defined(_PLATE) || defined(_STEEL)
                    return half4(alloy(i,n,v),1);
                #else
                    return half4(paving(i.ws,v),1);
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
            #pragma shader_feature_local _ _BAMBOO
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
            #pragma shader_feature_local _ _BAMBOO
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
