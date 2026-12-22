Shader "VfxForge/Pinion"
{
    Properties
    {
        _Foil("IlluGen hammered foil", 2D)="white"{}
        _Fibres("IlluGen fibres", 2D)="gray"{}
        _Wave("IlluGen edge pattern", 2D)="gray"{}
        [HDR] _Shadow("Low tone",Color)=(.015,.002,.01,1)
        [HDR] _Body("Mid tone",Color)=(.67,.03,.016,1)
        [HDR] _Metal("Metal",Color)=(.82,.37,.044,1)
        [HDR] _Glint("Edge",Color)=(1.5,1.1,.42,1)
        [PerRendererData] _ArrayCell("Index reciprocalCount side progress",Vector)=(0,1,1,0)
        [PerRendererData] _Pinion("Time alpha pulse style",Vector)=(0,1,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+1" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            Blend One OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Foil); SAMPLER(sampler_Foil);
            TEXTURE2D(_Fibres); SAMPLER(sampler_Fibres);
            TEXTURE2D(_Wave); SAMPLER(sampler_Wave);
            CBUFFER_START(UnityPerMaterial)
                float4 _Pinion, _ArrayCell;
                half4 _Shadow, _Body, _Metal, _Glint;
            CBUFFER_END
            struct Input { float3 p:POSITION; float2 uv:TEXCOORD0; };
            struct Varyings { float4 p:SV_POSITION; float2 uv:TEXCOORD0; };
            Varyings vert(Input i)
            {
                Varyings o;
                o.p=TransformObjectToHClip(i.p);
                o.uv=i.uv;
                return o;
            }
            half4 frag(Varyings i):SV_Target
            {
                float t=_Pinion.x, a=_Pinion.y, flash=_Pinion.z, kind=_Pinion.w;
                float2 uv=i.uv;
                float x=abs(uv.x*2-1), u=uv.y;
                float2 streak=float2(frac(.29+u*.61-t*.296-.16*x),.13+x*.72);
                float grain=SAMPLE_TEXTURE2D(_Fibres,sampler_Fibres,streak).r;
                float foil=SAMPLE_TEXTURE2D(_Foil,sampler_Foil,float2(uv.x,.1+.8*u)).r;
                float vein=SAMPLE_TEXTURE2D(_Wave,sampler_Wave,float2(.1+.76*u,.05+.9*x)).g;
                float ridge=1-smoothstep(.027,.091,x);
                float side=smoothstep(.682,.945,x);
                float f=frac(11*u-2.14*x-.13*grain);
                float notch=smoothstep(.87,.98,f)*smoothstep(.17,.86,x)*smoothstep(.1,.56,u);
                float gleam=pow(saturate(1-abs(u-frac(t*1.67))*.98),13);
                // Array rows can share a continuous pattern over all their cells.
                // The original pinion styles retain their independent per-feather UVs.
                if(kind>=4.5)
                {
                    float along=(_ArrayCell.x+lerp(1-uv.x,uv.x,step(0,_ArrayCell.z)))*_ArrayCell.y;
                    float fold=lerp(1,.52,x)+.092*(uv.x-.5);
                    float flick=pow(saturate(1-abs(.64*along+.36*u-frac(.72*t))*2.4),8);
                    float3 paper=lerp(_Shadow.rgb,_Body.rgb,saturate(.38+.39*grain+.24*vein));
                    float3 metal=lerp(_Metal.rgb,_Glint.rgb,saturate(.14+.65*foil+.36*flick));
                    float3 c=paper*fold;
                    float rim=1-smoothstep(.012,.036,1-x);
                    float edge=min(u,1-u);
                    float shine=1-smoothstep(.005,.018,edge);
                    if (kind<5.5)
                    {
                        // Inlaid arcs use a single coordinate across the row. Keep the
                        // crease visible underneath and the outer gilded lines unbroken.
                        float w=.44+.21*sin(11*along+2.1)+.062*cos(27*along-5*t);
                        float2 q=float2((along-.565)*3.86,u-.522);
                        float d=length(q);
                        c*=.33+.66*smoothstep(.026,.12,edge);
                        c=lerp(c,c*.27,smoothstep(w-.012,w+.01,u)*.68);
                        float inlay=(1-smoothstep(.002,.012,abs(d-.305)))
                            +(1-smoothstep(.005,.016,abs(u-w)))
                            +(1-smoothstep(.007,.018,abs(edge-.057)))+.5*rim;
                        // Crescent and layered foil, in front of the traversing ink band.
                        float crescent=(1-smoothstep(.252,.26,d))*smoothstep(.23,.24,length(q+float2(-.095,.007)));
                        c=lerp(c,metal*fold,saturate(inlay+crescent));
                        c+=_Body.rgb*.27*flick+.25*metal*ridge;
                    }
                    else if (kind<6.5)
                    {
                        c=lerp(_Shadow.rgb,metal,.11+.74*ridge+.35*rim);
                        c=lerp(c,metal,1-smoothstep(.019,.035,abs(u-.152)));
                    }
                    else if(kind<7.5)
                    {
                        c=metal*(.55+.82*(1-x))+_Glint.rgb*(.21+ridge+flash*.47);
                        a*=.28+.72*(1-x*x);
                    }
                    else
                    {
                        float sash=.23+.72*pow(saturate(1-x),2);
                        float barb=.5+.5*cos(6.283*(12*u-3*x));
                        c=paper*(sash+.28*barb);
                        c=lerp(c,metal*fold,saturate(.7*ridge+rim+smoothstep(.70,.97,u+.09*vein)));
                        c+=_Glint.rgb*(.28*flick+.19*ridge);
                        a*=1-.68*notch;
                    }
                    c=lerp(c,metal,shine);
                    c+=_Glint.rgb*(.1*rim+(.23+ridge*.48+rim*.5)*flash);
                    return half4(c*a,a);
                }
                float3 ivory=float3(1.18,.854,.39);
                float3 gold=float3(.88,.29,.032);
                float3 blue=float3(.016,.082,.208);
                float3 color=lerp(blue,gold,saturate(.035+.29*vein+.52*foil+.32*grain));
                if(kind<.5)
                {
                    float vane=.41*vein+.42*grain+.17*foil;
                    float tips=smoothstep(.46,.956,u+.19*(vane-.5)-kind*.26);
                    float bars=.5+.5*cos((u*9.4-1.85*x)*6.283);
                    float3 peacock=lerp(blue,float3(.029,.249,.283),vane)*(.5+.64*vane);
                    color=lerp(peacock,gold*(.36+.63*vane),tips);
                    color+=gold*(.102*bars+.052*gleam)*x;
                    color+=ivory*(.75*side+.52*ridge+.105*gleam);
                    a*=1-.984*notch;
                }
                else if(kind<1.5)
                {
                    color=gold*(.32+.51*grain)+ivory*(.43*side+.42*ridge+.15*vein);
                    a*=.89;
                }
                else if(kind<2.5) color=ivory*(.85+.33*vein);
                else if(kind<3.5)
                {
                    color=lerp(gold,ivory,.79*side+.18*vein);
                    a*=smoothstep(.009,.23,u)*(1-smoothstep(.78,1,u))*(.35+.64*grain);
                }
                else color=gold*.29+ivory*(.136+.23*side+.24*ridge);
                color+=flash*ivory*(.11+.334*ridge);
                return half4(color*a,a*.934);
            }
            ENDHLSL
        }
    }
}
