Shader "VfxForge/BladeLight"
{
    Properties
    {
        _BaseMap ("Forged grain", 2D) = "gray" {}
        _Hamon ("Hamon", 2D) = "gray" {}
        [HDR] _Ink ("Light",Color) = (.06,.62,1,1)
        _Clock ("Scene, windup, release, offset", Vector) = (0,0,0,0)
        _Forge ("Ember",Float) = 0
        _Power ("Power",Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+14" "RenderType"="Transparent" }
        Pass
        {
            Blend One One
            ColorMask RGB
            Cull Off ZWrite Off ZTest LEqual
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_Hamon); SAMPLER(sampler_Hamon);
            CBUFFER_START(UnityPerMaterial)
            float4 _Ink, _Clock;
            float _Forge, _Power;
            CBUFFER_END
            struct IN { float3 pos:POSITION; float3 axis:NORMAL; float4 uv:TEXCOORD0; };
            struct OUT { float4 vertex:SV_POSITION; float4 uv:TEXCOORD0; };
            OUT vert(IN v)
            {
                OUT o;
                float3 p=TransformObjectToWorld(v.pos);
                if(v.uv.w>.5)
                {
                    float3 look=normalize(_WorldSpaceCameraPos-p);
                    float3 right=cross(look,TransformObjectToWorldDir(v.axis));
                    p+=right*rsqrt(max(dot(right,right),1e-5))*v.uv.z*(2*v.uv.y-1);
                    // Place the glow just on the steel, not behind its opaque surface.
                    p+=look*(.029+.03*_Forge);
                }
                o.vertex=TransformWorldToHClip(p);o.uv=v.uv;return o;
            }
            float stripe(float d,float halfWidth)
            {
                float aa=max(.0008,fwidth(d)*.6);
                return 1-smoothstep(max(halfWidth-aa,0),halfWidth+aa,abs(d));
            }
            float4 frag(OUT i):SV_Target
            {
                float3 hue=_Ink.rgb;
                float3 shade=lerp(float3(.083,.075,.55),float3(.78,.025,.002),_Forge);
                float3 hot=lerp(float3(.62,.98,1.08),float3(1.31,.72,.19),_Forge);
                float x=i.uv.x,y=i.uv.y;
                float t=_Clock.x;
                float impact=1-smoothstep(.015,.21,abs(_Clock.w));
                float3 color;
                if (i.uv.w>.5)
                {
                    float fill=smoothstep(0,.82,_Clock.y);
                    float power=smoothstep(0,.21,_Clock.y)*(1-smoothstep(0,1,_Clock.z));
                    float lit=smoothstep(.012,.18,x)*(1-smoothstep(fill-.076,fill+.038,x));
                    float taper=1-smoothstep(.906,1,x);
                    float r=(2*y-1)/(.63+.37*taper);
                    float f=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,float2(r*.36+.5,x*.58-t*.87)).r;
                    float ridge=stripe(r,.076+.042*_Forge);
                    float core=exp2(-7.6*abs(r))*(.53+.67*f);
                    float front=exp2(-64*abs(x-fill+.064));
                    float shroud=pow(saturate(1-abs(r)),2.3);
                    color=hue*(core*1.52+shroud*(.19+f*.36))+hot*(ridge*.73+front*shroud*1.16);
                    color*=lit*power*(.54+impact*.76+.33*fill)*(.3+.7*taper);
                }
                else
                {
                    // U is local age, V runs across the stroke from grip to tip.
                    float2 uv=float2(y*.73-x*.096,x*.61-t*.26);
                    float grain=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,uv).r;
                    float3 fold=SAMPLE_TEXTURE2D(_Hamon,sampler_Hamon,uv*float2(.9,.49)).rgb;
                    float pressure=saturate(1-x);
                    float y0=.2+x*.38+(.34+grain*.4)*x*x;
                    float cut=smoothstep(y0-.18,y0+.17,y+.087*grain);
                    float edge=1-smoothstep(.943,1,y);
                    float seam=stripe(y-.915-.031*grain,.013+.007*pressure);
                    float echo=stripe(y-.742-.078*x-.022*grain,.009);
                    float hotEdge=exp2(-14*abs(y-.92));
                    float smoke=(.068+.74*grain+.35*fold.b)*cut*edge;
                    color=shade*smoke*(1-y)*1.12+hue*(smoke*.78+hotEdge*.85);
                    color+=hot*(seam*1.44+echo*.51)*cut;
                    color*=pressure*sqrt(pressure)*i.uv.z*(1.59+.37*impact);
                }
                return float4(color*_Power,1);
            }
            ENDHLSL
        }
    }
}
