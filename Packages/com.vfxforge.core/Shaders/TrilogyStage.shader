Shader "VfxForge/TrilogyStage"
{
    Properties
    {
        [Toggle(_SCENERY)] _Scenery ("Vertex painted scenery", Float) = 0
        [Toggle(_ALLOY)] _Alloy ("Metal shell", Float) = 0
        _BaseColor ("Stone", Color) = (0.25,0.25,0.25,1)
        _Trim ("Inlay", Color) = (0.7,0.5,0.3,1)
        _Haze ("Haze", Color) = (0.2,0.3,0.4,1)
        _Theme ("Theme", Float) = 0
        _Smoothness ("Smoothness", Range(0,1)) = 0.58
        [HideInInspector] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ _SCENERY _ALLOY
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor, _Trim, _Haze;
                float _Theme, _Scenery, _Alloy, _Smoothness, _Cull;
            CBUFFER_END
            struct Varyings
            {
                float4 pos:SV_POSITION;
                float3 ws:TEXCOORD0;
                half4 tint:COLOR;
                #ifdef _ALLOY
                    float3 normal:TEXCOORD1;
                    float2 uv:TEXCOORD2;
                #endif
            };

            Varyings vert(float3 p:POSITION, half4 tint:COLOR, float3 normal:NORMAL, float2 uv:TEXCOORD0)
            {
                Varyings o;
                o.ws = TransformObjectToWorld(p);
                o.pos = TransformWorldToHClip(o.ws);
                o.tint = tint;
                #ifdef _ALLOY
                    o.normal = TransformObjectToWorldNormal(normal);
                    o.uv = uv;
                #endif
                return o;
            }

            float grain(float2 p)
            {
                float3 n = frac(p.xyx * float3(.1031,.11369,.13787));
                n += dot(n, n.yzx + 19.19);
                return frac((n.x+n.y)*n.z);
            }

            float stone(float2 p)
            {
                float2 i = floor(p), w = frac(p);
                w = w*w*(3-2*w);
                return lerp(lerp(grain(i),grain(i+float2(1,0)),w.x),
                            lerp(grain(i+float2(0,1)),grain(i+1),w.x),w.y);
            }

            float band(float distanceToLine, float radius, float aa)
            {
                return 1-smoothstep(radius, radius+aa, abs(distanceToLine));
            }

            half4 frag(Varyings i):SV_Target
            {
            #ifdef _SCENERY
                return half4(i.tint.rgb,1);
            #elif defined(_ALLOY)
                float3 n = normalize(i.normal);
                float3 v = normalize(GetWorldSpaceViewDir(i.ws));
                float3 refDir = reflect(-v,n);
                float ndv = saturate(dot(n,v));
                float rim = pow(1-ndv,5.2);
                float ndl = saturate(dot(n,GetMainLight().direction)*.5+.5);
                // Broad studio ribbons across tinted metal, with narrow highlights on the bevels.
                float reflection = dot(refDir,normalize(float3(-.38,.88,.31)));
                float key = smoothstep(.26,.72,reflection) * (1-smoothstep(.83,.97,reflection));
                float edge = band(reflection-.78,.018,.05);
                float softbox = pow(saturate(dot(refDir,normalize(float3(.72,.23,-.81)))),13);
                float3 base = _BaseColor.rgb;
                float3 trim = _Trim.rgb;
                // Hero_FullBody uses separate head/body UV tiles. Panel lines stay fixed while skinned.
                float head = 1-step(1,i.uv.x);
                float2 q = float2(abs(frac(i.uv.x)-.5),i.uv.y);
                float visorY = q.y-.585-.28*q.x;
                float visor = head * band(visorY,.077,.022) * (1-smoothstep(.22,.25,q.x));
                float slit = head * band(visorY,.007,.011) * (1-smoothstep(.12,.19,q.x));
                float2 plate = float2(q.x*7, (q.y-.4*q.x)*8);
                float2 seamDist = .5-abs(frac(plate)-.5);
                float groove = min(seamDist.x,seamDist.y);
                float aaPlate = max(.003,max(fwidth(plate.x),fwidth(plate.y)));
                float detail = saturate(.12/aaPlate) * (1-head);
                float seam = band(groove,.014,aaPlate)*detail;
                float gild = band(seamDist.y-.057,.008,aaPlate)*detail;
                float3 metal = base*(.30+.55*ndl+.46*key+.24*softbox);
                metal *= (1-.73*seam) * (1-.83*visor);
                metal += lerp(base,trim,.48) * (.13*key+.23*softbox+.26*edge);
                metal += trim*(.71*rim+.38*slit+.21*gild);
                return half4(metal,1);
            #else
                float2 p = i.ws.xz;
                float r = length(p);
                float aa = max(.001, .76*max(length(ddx(p)),length(ddy(p))));
                float a = atan2(p.y,p.x+1e-6);
                float2 tile = p / 1.28;
                tile.x += .5 * frac(floor(tile.y)*.5)*2;
                float2 d = abs(frac(tile)-.5);
                float seam = .5-max(d.x,d.y);
                float shade = .93+.12*grain(floor(tile));
                float swirls = stone(p*1.7);
                shade += .17*(swirls-.5)+.1*(stone(p*11+swirls)-.5);
                shade += (.09*band(seam-.019,.0035,aa)-.41*band(seam,.005,aa)) * saturate(.019/aa);
                shade *= lerp(1.14,.57,smoothstep(1,12,r));
                half3 color = _BaseColor.rgb*shade;
                // The central lanes are left clear. Broad and thin rings enclose the engraving.
                float k = _Theme < .5 ? 6 : (_Theme < 1.5 ? 4 : 8);
                float wave = cos(a*k);
                float motif = _Theme < .5 ? abs(wave) : (_Theme < 1.5 ? wave*wave : abs(sin(a*k*.5)));
                float inlay = band(r-4.62,.012,aa) + .52*band(r-4.74,.021,aa)
                           + band(r-6.66,.021,aa) + .43*band(r-7.02,.012,aa);
                inlay += .57 * band(r-5.06-1.24*motif,.012,aa);
                inlay += .48 * band(r-5.12-1.24*motif,.009,aa);
                inlay += step(.92,cos(a*k*8)) * band(r-6.84,.092,aa);
                inlay += .21*band(r-2.57,.008,aa)*smoothstep(.23,.48,abs(wave));
                color = lerp(color,_Trim.rgb,.52*saturate(inlay)*saturate(.034/aa));
                float3 viewDir = normalize(GetWorldSpaceViewDir(i.ws));
                half gloss = pow(saturate(dot(reflect(-viewDir,float3(0,1,0)),normalize(float3(-.5,.74,.53)))),10);
                color += _Trim.rgb * gloss * (.048 + .05*swirls);
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 sc = ComputeScreenPos(TransformWorldToHClip(i.ws));
                #else
                    float4 sc = TransformWorldToShadowCoord(i.ws);
                #endif
                color *= lerp(.42,1,GetMainLight(sc).shadowAttenuation);
                return half4(lerp(color,_Haze.rgb,.65*smoothstep(10,27,r)),1);
            #endif
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
