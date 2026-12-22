Shader "VfxForge/LeviathanStage"
{
    Properties
    {
        _BaseColor ("Body", Color) = (.18,.23,.37,1)
        _Trim ("Trim", Color) = (.72,.59,.38,1)
        [NoScaleOffset] _SaltFlow ("IlluGen • SaltFlow", 2D) = "gray" {}
        [NoScaleOffset] _SeaCaustic ("IlluGen • SeaCaustic", 2D) = "gray" {}
        _Smoothness ("Polish", Range(0,1)) = .73
        [HideInInspector] _Coral ("Coral", Float) = 0
        [HideInInspector] _Bays ("Bays", Float) = 8
        [HideInInspector] _Radius ("Radius", Float) = 23
        [HideInInspector] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ _ARCADE _HEAVENS _ARMOR
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "VfxForgeCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor, _Trim;
                float _Smoothness, _Coral, _Bays, _Radius, _Cull;
            CBUFFER_END
            TEXTURE2D(_SaltFlow); SAMPLER(sampler_SaltFlow);
            TEXTURE2D(_SeaCaustic); SAMPLER(sampler_SeaCaustic);

            struct Varyings
            {
                float4 pos:SV_POSITION;
                float3 ws:TEXCOORD0;
                half3 n:TEXCOORD1;
                float2 uv:TEXCOORD2;
                half3 tint:COLOR;
            };

            Varyings vert(float3 p:POSITION, half4 tint:COLOR, float3 normal:NORMAL, float2 uv:TEXCOORD0)
            {
                Varyings o;
                o.ws = TransformObjectToWorld(p);
                o.pos = TransformWorldToHClip(o.ws);
                o.n = TransformObjectToWorldNormal(normal);
                o.uv = uv;
                o.tint = tint.rgb;
                return o;
            }

            static const float3 Moon = float3(-.7322,.0593,.6784);
            static const float3 Horizon = float3(.017,.050,.094);
            float stripe(float d, float radius, float aa)
            {
                return 1-smoothstep(radius, radius+aa, abs(d));
            }

            // The IlluGen plates are not periodic. Fold a centre crop so consecutive tiles meet.
            float salt(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_SaltFlow, sampler_SaltFlow, .07 + .86 * abs(frac(uv)*2-1)).r;
            }
            float sea(float2 uv)
            {
                float2 q = .18 + .64 * abs(frac(uv)*2-1);
                return SAMPLE_TEXTURE2D_BIAS(_SeaCaustic, sampler_SeaCaustic, q, 2.8).r;
            }

            float shadowAt(float3 ws)
            {
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 sc = ComputeScreenPos(TransformWorldToHClip(ws));
                #else
                    float4 sc = TransformWorldToShadowCoord(ws);
                #endif
                return GetMainLight(sc).shadowAttenuation;
            }

            // A distant marine horizon and one low moon framed by the northwest lancet.
            half3 sky(float3 ray, float t)
            {
                float height = max(0,ray.y);
                float d = length(ray-Moon);
                float2 uv = float2(dot(ray.xz,float2(.679,.734)),ray.y);
                float cloud = salt(uv*float2(.34,2.3)+float2(.234+.001*t,.296));
                float haze = exp2(-height*10);
                float3 c = lerp(float3(.006,.014,.044), Horizon, haze);
                c += float3(.034,.086,.113) * exp2(-d*7) * (.5+cloud);
                float shaft = uv.x - ray.y * .41;
                float beams = exp2(-25*abs(shaft+.18)) + .43*exp2(-43*abs(shaft-.16)) +
                    .55*exp2(-80*abs(shaft+.28));
                c += beams * float3(.014,.042,.059) * saturate(1.2-height*1.5);
                float disc = 1-smoothstep(.043,.0447,d);
                float relief = sea(.636+uv*1.14);
                c += float3(.45,.61,.62) * (disc*(.50+.28*relief+.15*cloud)+.26*exp2(-d*37));
                c += float3(.021,.052,.063) * stripe(d-.047,.0006,.0013);
                return lerp(Horizon, c, smoothstep(-.003,.022,ray.y));
            }

            half3 stone(Varyings i, float3 v, float t)
            {
                float3 n = normalize(i.n);
                n *= dot(v,n)<0 ? -1 : 1;
                float3 p = i.ws;
                float2 uv = float2(p.x+.73*p.z,p.y+.41*p.z-.29*p.x);
                float mineral = salt(uv*.107);
                float strata = sea(uv*float2(.033,.134)+.019*mineral);
                float light = saturate(dot(n,normalize(float3(.4,.81,-.52)))*.65+.45);
                float rim = pow(1-saturate(dot(n,v)),3);
                float glow = exp2(-.79*max(0,p.y));
                float tide = salt(uv*float2(.036,.089)+float2(.004*t,-.013*t));
                float caustic = stripe(tide-.52+.12*(strata-.4),.017,.066);
                float3 c = i.tint * (.16+.36*light+.15*rim) * (.74+.21*mineral+.32*strata);
                c *= lerp(float3(.61,.81,1),float3(1,.96,.88),light);
                c += float3(.014,.079,.102) * glow * (.55+.95*caustic);
                // Keep the underside of a high vault distinct from the sky in a low-angle wide shot.
                float vault = smoothstep(3,9,p.y);
                c *= 1+.09*vault;
                c += float3(.006,.012,.020)*vault*(.5+.5*light);
                float fog = smoothstep(25,40,length(p.xz));
                return lerp(c,Horizon,.07+.49*fog);
            }

            // Hero_FullBody has two UV tiles. Scalloped plates, a pearl helmet and an inset visor follow the skin.
            half3 armor(Varyings i, float3 v)
            {
                float3 n = normalize(i.n);
                float3 r = reflect(-v,n);
                float rim = pow(1-saturate(dot(n,v)),3.7);
                float ndl = saturate(.49+.51*dot(n,GetMainLight().direction));
                float key = dot(r, normalize(float3(-.32,.86,.42)));
                float softbox = smoothstep(.41,.65,key) * (1-smoothstep(.78,.92,key));
                float secondary = pow(saturate(dot(r, normalize(float3(.67,.24,-.77)))),17);
                float spec = stripe(key-.735,.015,.054);
                float2 q = float2(abs(frac(i.uv.x)-.5),i.uv.y);
                float head = 1-step(1,i.uv.x);
                float cut = q.y-.585-q.x*(.23+.25*_Coral);
                float mask = head*stripe(cut,.088,.017)*(1-smoothstep(.20,.24,q.x));
                float piping = head*stripe(abs(cut)-.10,.006,.009)*(1-smoothstep(.20,.24,q.x));
                float eye = head*stripe(cut,.005,.010)*(1-smoothstep(.13,.19,q.x));
                float shell = (q.y-q.x*.46)*7.3+.24*cos(31*q.x);
                float ridge = abs(frac(shell+.5)-.5);
                float aa = max(fwidth(shell),.005);
                float detail = saturate(.16/aa)*(1-head);
                float bands = stripe(ridge,.104,aa)*detail;
                float crease = stripe(ridge,.036,aa)*detail;
                float inlay = stripe(ridge-.197,.013,aa)*detail;
                float lustre = salt(i.uv*.79+.2);
                float3 base = _BaseColor.rgb;
                float3 trim = _Trim.rgb;
                float3 pearl = lerp(float3(.72,.95,1),float3(1,.87,.74),saturate(lustre+key*.27));
                base *= lerp(pearl,float3(1,.92,1),_Coral);
                base = lerp(base,trim,.81*bands);
                float3 c = base*(.21+.49*ndl+.20*softbox+.18*secondary);
                c += lerp(base,float3(.85,.93,1),.24)*(.17*softbox+.29*spec+.12*secondary)*_Smoothness;
                c *= (1-.82*crease)*(1-.94*mask);
                c += trim*(.61*rim+.47*eye+.53*piping+.32*inlay);
                float wide = smoothstep(6,15,length(GetWorldSpaceViewDir(i.ws)));
                c += wide*(.20*base+.077*trim*(.34+rim));
                return c * lerp(.73,1,shadowAt(i.ws));
            }

            // Approximate the two-sided reflection of the main arcade by intersecting a water ray with
            // its cylindrical footprint. No second camera, screen copy, depth read or translucent floor.
            float3 mirrorHall(float2 p, float3 ray)
            {
                float a = max(dot(ray.xz,ray.xz),.0001);
                float b = dot(p,ray.xz);
                float d = (sqrt(max(0,b*b+a*(_Radius*_Radius-dot(p,p))))-b)/a;
                float2 hit = p+ray.xz*d;
                float h = max(0,ray.y*d);
                float u = atan2(hit.x,hit.y+.00001)*(_Bays/TWO_PI);
                float x = abs(frac(u+.5)-.5)*2;
                float curve = sqrt(saturate(1-x));
                float opening = 5.36+10.4*curve*(1.32-.32*curve);
                float pillar = smoothstep(.77,.85,x);
                float arch = stripe(h-opening,1.22,.83);
                float edge = stripe(h-opening+1.16,.19,.38);
                float relief = smoothstep(.7,.83,x)*stripe(h-2.6,1.12,.53);
                float3 col = lerp(Horizon,float3(.005,.012,.029),max(arch,pillar));
                col += float3(.125,.125,.093)*(.47*edge+.55*relief);
                col += float3(.035,.079,.08)*stripe(x-.79,.014,.056)*saturate(1-h*.16);
                return lerp(col,float3(.004,.014,.034),smoothstep(13,23,h));
            }

            half3 water(float3 p, float3 v, float t)
            {
                float2 x = p.xz;
                float r = length(x);
                float2 uv = x*float2(.029,.080) + float2(.15+.004*t,.46-.009*t);
                float f = salt(uv);
                float k = salt(uv.yx*1.39+float2(.31-.012*t,.29+.011*t));
                float caustic = sea(x*float2(.041,.107)+float2(.211,.223+.007*t)+.039*k);
                float2 wrinkle = float2(sin(dot(x,float2(2.2,9.2))+.98*t+3.1*f),sin(dot(x,float2(-3.7,13.9))-1.24*t+4.3*k));
                float2 slope = (float2(f,k)-.52)*float2(.14,.24)+.019*wrinkle;
                float3 n = normalize(float3(slope.x,1,slope.y));
                float3 ray = reflect(-v,n);
                float fresnel = pow(1-saturate(dot(n,v)),3);
                float3 reflected = mirrorHall(x,ray);
                float glint = pow(saturate(dot(ray,Moon)),260);
                reflected += float3(.19,.26,.28)*glint*(.14+.86*smoothstep(.29,.77,caustic));
                float3 c = _BaseColor.rgb*(.6+.41*f+.28*caustic);
                c += float3(.004,.023,.026)*stripe(.57-f+.23*k,.014,.065)*(.23+caustic);

                // A submerged scallop frieze. Keep the action lane and the space under the whale clear.
                float2 bed = x + .51*slope;
                float depth = length(bed);
                float angle = atan2(bed.x,bed.y+.0001);
                float aa = max(.002, .63*max(length(ddx(x)),length(ddy(x))));
                float arc = abs(sin(angle*_Bays));
                float fold = sqrt(saturate(1.03-arc*arc));
                float lip = depth-6.58-.99*fold;
                float filigree = stripe(lip,.032,aa)+.67*stripe(lip-.17,.016,aa)
                    + .62*stripe(depth-6.41,.017,aa)+.42*stripe(depth-7.93,.021,aa);
                filigree += .34*stripe(lip+.28*fold,.014,aa)*smoothstep(.15,.56,fold);
                c = lerp(c,_Trim.rgb,.31*saturate(filigree)*saturate(.052/aa)*(.67+.4*caustic));
                c = lerp(c,reflected,.24+.54*fresnel);
                c *= lerp(.37,1,shadowAt(p));
                return lerp(c,Horizon,smoothstep(28,39,r));
            }

            half4 frag(Varyings i):SV_Target
            {
                float3 v = normalize(GetWorldSpaceViewDir(i.ws));
                #if defined(_HEAVENS)
                    return half4(sky(-v,VfxTime()),1);
                #elif defined(_ARCADE)
                    return half4(stone(i,v,VfxTime()),1);
                #elif defined(_ARMOR)
                    return half4(armor(i,v),1);
                #else
                    return half4(water(i.ws,v,VfxTime()),1);
                #endif
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
