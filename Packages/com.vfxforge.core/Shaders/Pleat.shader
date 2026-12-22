Shader "VfxForge/Pleat"
{
    Properties
    {
        _Style ("Surface", Float) = 0
        _Washi ("Washi", 2D) = "white" {}
        _Kasumi ("Kasumi", 2D) = "white" {}
        _Foil ("Foil", 2D) = "white" {}
        [HideInInspector] _BaseColor ("Paper", Color) = (1,1,1,1)
        [HideInInspector] _Cull ("Cull", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_Washi); SAMPLER(sampler_Washi);
            TEXTURE2D(_Foil); SAMPLER(sampler_Foil);
            TEXTURE2D(_Kasumi); SAMPLER(sampler_Kasumi);
            CBUFFER_START(UnityPerMaterial)
                float _Style, _Cull;
                half4 _BaseColor;
            CBUFFER_END
            struct Varyings
            {
                float4 pos:SV_POSITION;
                float3 ws:TEXCOORD0;
                float3 n:TEXCOORD1;
                float2 uv:TEXCOORD2;
            };

            Varyings Vert(float3 p:POSITION, float3 normal:NORMAL, float2 uv:TEXCOORD0)
            {
                Varyings o;
                // Stroke parts use the bent outer rib. Draw the ends to a point.
                if ((_Style==4 || _Style==5 || _Style==3) && abs(p.z)<.019 && abs(p.x)<.064 && abs(p.y-uv.y)<.0001)
                    p.xz *= pow(saturate(1-abs(uv.y*2-1)), .66);
                o.ws = TransformObjectToWorld(p);
                o.pos = TransformWorldToHClip(o.ws);
                o.n = TransformObjectToWorldNormal(normal);
                o.uv = uv;
                return o;
            }
            float band(float x, float r)
            {
                float a = max(fwidth(x)*.65, .00001);
                return 1 - smoothstep(r-a,r+a,abs(x));
            }
            float peaks(float x)
            {
                return .53*sin(x*3.1) + .24*sin(x*7.9) + .11*sin(x*16.3) + .035*sin(x*63) + .01*sin(x*113);
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                float3 n = normalize(i.n);
                float3 v = normalize(GetWorldSpaceViewDir(i.ws));
                float ndv = saturate(abs(dot(n,v)));
                float3 black = float3(.012,.008,.014);
                float3 red = float3(.78,.016,.014);
                float2 grainUV = _Style>=6 ? (_Style==6 ? i.ws.xz*.206 : i.ws.zy*.12) : uv*float2(3,1);
                float3 paper = SAMPLE_TEXTURE2D(_Washi,sampler_Washi,grainUV).rgb;
                float3 gilt = SAMPLE_TEXTURE2D(_Foil,sampler_Foil,grainUV).rgb;
                float3 gold = .056*float3(1,.43,.02) + float3(.82,.613,.35)*gilt;
                if (_Style < 2)
                {
                    float2 q = uv;
                    if (_Style > .5) q.x = 1-q.x;
                    float3 dye = SAMPLE_TEXTURE2D(_Kasumi,sampler_Kasumi,q).rgb;
                    float x = q.x, y = q.y;
                    float u = x * 28;
                    float f = frac(u);
                    float facing = step(.5,frac(u*.5));
                    float bend = lerp(f,1-f,facing);
                    float3 paint = _Style>.5 ? lerp(paper*float3(.84,.776,.702), gold, saturate(dye.g*2.8)) :
                        lerp(dye*float3(.57,.34,.22) + float3(.211,.002,.003), gold, saturate(.65*dye.g));
                    // Two mountains straddle a single sun painted over the entire open leaf.
                    float2 sun = float2((x-.636)*4.72, y-.569);
                    float dist = length(sun);
                    float3 disk = _Style>.5 ? red : gold;
                    paint = lerp(paint,disk,band(dist,.292));
                    paint = lerp(paint,disk,band(dist-.322,.005));
                    float high = .23 + .36*saturate(1-abs(x-.327)*4.92) + .146*peaks(4*x);
                    float low = .1 + .225*saturate(1-abs(x-.803)*6) + .107*peaks(7*x+3);
                    float3 ink = _Style>.5 ? float3(.055,.067,.106) : float3(.101,.007,.016);
                    paint = lerp(paint,ink*(1.85-y),step(y,high)*.84);
                    paint = lerp(paint,gold,band(y-high,.005));
                    paint = lerp(paint,black + .052*dye,step(y,low));
                    paint = lerp(paint,gold,band(y-low,.006));
                    // Short parallel bands of gold leaf crossing the disc.
                    float drift = y + .36*(x-.6)*(x-.6);
                    float cloud = band(drift-.487,.013)*band(x-.731,.095) +
                                  band(drift-.465,.006)*band(x-.79,.096) +
                                  band(drift-.71,.006)*band(x-.484,.122);
                    paint = lerp(paint,_Style>.5 ? gold : paper,saturate(cloud));
                    float edge = min(1-y,y);
                    paint = lerp(paint,black,step(edge,.034));
                    paint = lerp(paint,gold,saturate(band(edge-.034,.013)+band(edge-.064,.004)+band(edge-.006,.003)));
                    paint *= (.58 + .24*bend + .24*facing) * (.76+.31*ndv);
                    paint += gold * (.16*band(bend-1,.009) + .053*pow(ndv,13));
                    return half4(paint,1);
                }
                if (_Style < 6)
                {
                    float gloss = pow(saturate(dot(reflect(-v,n),normalize(float3(.6,.72,.33)))),10);
                    float3 lacquer = black + gloss*float3(.42,.16,.049);
                    float collars = band(uv.y-.083,.018)+band(uv.y-.125,.004)+band(uv.y-.50,.018)
                                  + band(uv.y-.935,.011)+band(uv.y-.963,.006)+band(uv.y-.996,.009);
                    float3 c = lerp(lacquer,gold,saturate(collars));
                    if (_Style==3) c = gold * (1 + .72*gloss);
                    if (_Style==4) c = lerp(red*1.74,float3(2.54,1.1,.23),band(uv.x-.707,.245));
                    if (_Style==5) c = black;
                    return half4(c,1);
                }
                if (_Style==6)
                {
                    float2 p = i.ws.xz - float2(0,.62);
                    float r = length(p);
                    float a = atan2(p.y,p.x);
                    float3 c = paper*float3(.528,.54,.56)*lerp(1.04,.48,smoothstep(1,13,r));
                    float border = band(r-4.43,.022)+band(r-4.54,.009)+band(r-5.357,.033);
                    float scallop = cos(14*a);
                    float crest = band(r-4.924-.248*scallop,.016)+band(r-5.023-.246*scallop,.009);
                    c = lerp(c,.64*gold,.88*saturate(border+.84*crest));
                    c *= 1 - .10*band(frac(.49*p.x)-.5,.0024);
                    #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                        float4 sc = ComputeScreenPos(TransformWorldToHClip(i.ws));
                    #else
                        float4 sc = TransformWorldToShadowCoord(i.ws);
                    #endif
                    c *= lerp(.49,1,GetMainLight(sc).shadowAttenuation);
                    return half4(c,1);
                }
                if (_Style==7)
                {
                    float x = atan2(i.ws.z,-i.ws.x) * 5.093;
                    float y = i.ws.y;
                    float3 c = paper*float3(.872,.79,.585) + .186*gold;
                    float farH = 2.64 + 1.18*peaks(x*.58);
                    float nearH = 1.26 + .796*peaks(x+.3);
                    c = lerp(c,red*.69,band(length(float2((x+1.97)*3.12,y-4.36)),2.07));
                    c = lerp(c,float3(.395,.316,.225)*paper,step(y,farH)*.7);
                    c = lerp(c,float3(.16,.163,.149)*paper,step(y,nearH)*.76);
                    c = lerp(c,gold,.58*band(y-nearH,.024));
                    c *= .88 + .09*frac(x*1.5);
                    c = lerp(c,black,saturate(band(frac(x*.75)-.5,.006)*.56 + step(y,.164)));
                    return half4(c,1);
                }
                bool hero = _Style<8.5;
                float3 cloth = hero ? float3(.047,.018,.026) : float3(.03,.063,.108);
                float3 trim = hero ? float3(1.0,.103,.044) : float3(.35,.675,.82);
                float exposure = dot(n,normalize(float3(.33,.84,-.43)));
                float3 body = cloth*(.34 + .51*step(0,exposure) + .87*smoothstep(.4,.64,exposure));
                body += trim*(.72*pow(1-ndv,3.6) + .11*step(.76,exposure));
                body += .115*pow(max(0,dot(n,normalize(v+float3(.33,.84,-.43)))),22);
                return half4(body,1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
