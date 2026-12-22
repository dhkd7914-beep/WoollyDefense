Shader "VfxForge/Escapement"
{
    Properties
    {
        _BaseColor("Alloy",Color)=(0.8,0.54,0.16,1)
        _Trim("Reflection",Color)=(1,0.75,0.27,1)
        _Guilloche("IlluGen engine turning", 2D)="gray"{}
        _Etching("IlluGen lathe",2D)="white"{}
        _Radius("Plate radius",Float)=99
        _Mode("0 Metal, 1 dial, 2 floor, 3 enamel, 4 vault",Float)=0
        _Emission("Radiance",Float)=0
        _Surge("Beat",Float)=0
    }
    SubShader
    {
        Tags {"RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry"}
        Pass
        {
            Tags {"LightMode"="UniversalForwardOnly"}
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor, _Trim;
                float _Mode, _Emission, _Surge, _Radius;
            CBUFFER_END
            TEXTURE2D(_Guilloche); SAMPLER(sampler_Guilloche);
            TEXTURE2D(_Etching); SAMPLER(sampler_Etching);
            struct V { float4 clip:SV_POSITION; float3 ws:TEXCOORD0; float3 n:TEXCOORD1; float3 local:TEXCOORD2; };
            V vert(float3 p:POSITION, float3 n:NORMAL)
            {
                V o;
                o.ws=TransformObjectToWorld(p);
                o.clip=TransformWorldToHClip(o.ws);
                o.n=TransformObjectToWorldNormal(n);
                o.local=p / max(0.000001,_Radius);
                return o;
            }
            float band(float x,float w) { return 1-smoothstep(w,w+max(.0001,fwidth(x)),abs(x)); }
            float numeral(float2 p, float hour)
            {
                float roman = hour < .5 ? 12 : hour;
                float xIndex = roman>=9;
                float vIndex = roman>=4 && roman<9;
                float strokes = roman >= 10 ? roman-10 : roman>=5 ? abs(roman-5) : roman;
                if(roman==4 || roman==9) strokes=1;
                float symbol = max(xIndex,vIndex);
                float flip = (roman==4 || roman==9) ? -1 : 1;
                float x = p.x*flip;
                float center = -(strokes*.27);
                float extent = abs(p.y);
                float d = 9;
                if(symbol>.5)
                {
                    float split = vIndex>.5 ? .31*(1+p.y) : .52*extent;
                    d = abs(abs(x-center)-split);
                }
                float first = symbol>.5 ? center+.94 : -.27*(strokes-1);
                if(strokes>.5) d=min(d,abs(x-first-.54*clamp(round((x-first)/.54),0,strokes-1)));
                float ink=band(d, .084 + .051*step(.84,extent));
                return ink*(1-smoothstep(.96,1.03,extent));
            }
            half4 frag(V i):SV_Target
            {
                float3 n=normalize(i.n);
                float3 v=GetWorldSpaceNormalizeViewDir(i.ws);
                float3 refl=reflect(-v,n);
                float rim=pow(1-saturate(abs(dot(v,n))),3);
                float2 p=i.local.xz;
                float g=length(p);
                float2 uv=p*.495+.5;
                float3 dial=SAMPLE_TEXTURE2D(_Guilloche,sampler_Guilloche,uv).rgb;
                float3 grain=SAMPLE_TEXTURE2D(_Etching,sampler_Etching,uv).rgb;
                float3 ink=_BaseColor.rgb, trim=_Trim.rgb;
                if(_Mode>3.5)
                {
                    float h=saturate(i.ws.y*.068);
                    float light=pow(saturate(abs(dot(n,normalize(float3(-.3,.76,-.45))))),2);
                    return half4(ink*(.34+h+light*.51)+trim*(_Emission+rim*.09+grain.r*.067),1);
                }
                if(_Mode>1.5 && _Mode<2.5)
                {
                    float2 q=i.ws.xz-float2(0,1.22);
                    float r=length(q);
                    float a=atan2(q.x,q.y+.000001);
                    float s=band(r-2.38,.009)+band(r-2.52,.023)+band(r-4.94,.016)+band(r-5.08,.005);
                    s+=band(frac(a*7.639+.5)-.5,.018)*band(r-4.61,.24);
                    float tile=band(frac(a*1.90986+.5)-.5,.002)+band(frac(r*.5+.5)-.5,.005);
                    float3 stain=SAMPLE_TEXTURE2D(_Guilloche,sampler_Guilloche,q*.089+.5).rgb;
                    #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                        float4 shadowCoords=ComputeScreenPos(TransformWorldToHClip(i.ws));
                    #else
                        float4 shadowCoords=TransformWorldToShadowCoord(i.ws);
                    #endif
                    float att=lerp(.39,1,GetMainLight(shadowCoords).shadowAttenuation);
                    return half4((ink*(.86+stain.g*.51-tile*.25)+s*trim*.55)*att*(1-smoothstep(6,17,r)*.74),1);
                }
                float sky=.13+.56*saturate(dot(n,normalize(float3(-.46,.84,-.51))));
                float sweep=dot(refl,normalize(float3(-.43,.78,.39)));
                float ridge=pow(saturate(1-abs(sweep-.44)),17);
                float light=pow(saturate(1-abs(sweep+.68)),28);
                float machining=.5+.5*sin(g*154.7);
                float satin=saturate(.5+.5*refl.y);
                float3 metal=ink*(sky+.35*grain.r+ridge*1.23+.12*machining)+trim*(light*.89+ridge*.61+rim*.31+_Emission*(.42+satin));
                if(_Mode>.5 && _Mode<1.5)
                {
                    float a=atan2(p.x,p.y+1e-6);
                    float hour=a*1.9098593;
                    float cell=frac(hour+.5)-.5;
                    float minute=frac(hour*5+.5)-.5;
                    float etched=band(g-.974,.006)+band(g-.731,.004)+band(g-.712,.003)+band(g-.592,.015);
                    float ticks=band(minute,.069)*band(g-.906,.022);
                    float gold=numeral(float2(cell*8,(g-.814)*17.85),fmod(round(hour)+12,12));
                    float3 face=ink*(.45+.51*grain.r)+dial*(.092+.19*band(g-.651,.056));
                    face*=1-.83*band(g-.815,.082);
                    metal=face+trim*(etched*.62+ticks*.92+gold*(1.25+_Surge));
                }
                else if(_Mode>2.5) metal=ink*(.54+dial.r*.38+grain.g*.41)+trim*(_Emission*(.31+satin)+ridge*.61+rim*.47);
                // Dark sidewalls and broad reflected ribbons distinguish differently oriented faces.
                float3 flat = normalize(cross(ddy(i.ws),ddx(i.ws)));
                float plane = abs(dot(flat,normalize(TransformObjectToWorldDir(float3(0,1,0)))));
                float side = (1-smoothstep(.15,.86,plane))*(1-saturate(_Emission*1.4));
                float ribbon = pow(saturate(1-abs(dot(refl,float3(.41,.61,.69))-.38)),9);
                metal = lerp(metal,.19*ink + ribbon*trim*.75 + metal*.30,side);
                return half4(metal+trim*(_Surge*.51),1);
            }
            ENDHLSL
        }
    }
}
