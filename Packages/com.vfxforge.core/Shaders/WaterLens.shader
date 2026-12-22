Shader "VfxForge/WaterLens"
{
    Properties
    {
        _BasinSlope("IlluGen capillary slopes",2D)="gray"{}
        _Bed("Submerged gravel",2D)="gray"{}
        _Mode("Free surface | apron | distant studio",Float)=0
        [PerRendererData] _Seconds("Time",Float)=0
    }
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "Queue"="Geometry+4" "RenderType"="Opaque"}
        Pass
        {
            Tags{"LightMode"="UniversalForwardOnly"}
            ZWrite On Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BasinSlope); SAMPLER(sampler_BasinSlope);
            TEXTURE2D(_Bed); SAMPLER(sampler_Bed);
            CBUFFER_START(UnityPerMaterial)
                float _Mode,_Seconds;
            CBUFFER_END
            struct V {float4 pos:SV_POSITION;float3 p:TEXCOORD0;float3 n:TEXCOORD1;};
            V vert(float3 p:POSITION,float3 n:NORMAL)
            {
                if(_Mode<.5)
                {
                    float border=smoothstep(1.72,2.56,length(p.xz));
                    p.y*=1-border;
                    n=normalize(lerp(n,float3(0,1,0),border));
                }
                V o;o.pos=TransformObjectToHClip(p);o.p=p;o.n=n;return o;
            }
            float3 studio(float3 r,float soft)
            {
                // Softboxes and black flags in direction space. Only specular rays
                // resolve the strip lights. A defocused backdrop is visible to the lens.
                float3 c=lerp(float3(.008,.014,.021),float3(.117,.16,.21),smoothstep(.04,.8,r.y));
                c+=float3(.14,.18,.22)*exp(-6.4*abs(r.y+.038))*smoothstep(.15,.92,r.z);
                float2 xy=r.xy/max(.16,r.z);
                float rim=exp(-pow(abs((xy.x+.25)/(.39+soft)),2)-pow(abs((xy.y-.32)/(.057+soft)),2));
                float flag=exp(-pow(abs((xy.x-.06)/(.19+soft)),4)-pow(abs((xy.y-.09)/(.41+soft)),4));
                c*=1-.91*flag;
                c+=float3(.57,.80,1.0)*rim/(.63+soft*6);
                float lab=exp(-pow(abs((xy.x-.385)/(.085+soft)),2)-pow(abs((xy.y-.176)/(.20+soft)),2));
                c+=float3(1,.91,.79)*lab/(.16+soft*5);
                c+=float3(1,.885,.69)*43*pow(saturate(dot(r,normalize(float3(.18,.32,1)))),340);
                c+=float3(1,.89,.79)*10*pow(saturate(dot(r,normalize(float3(-.75,.33,.58)))),52);
                c+=float3(.75,.90,1.0)*15*pow(saturate(dot(r,normalize(float3(.46,.73,-.55)))),62);
                c+=float3(.68,.8,1.0)*2.9*pow(saturate(dot(r,normalize(float3(-.75,.55,-.46)))),18);
                c+=float3(.9,.96,1)*7*pow(saturate(r.y),16);
                return c;
            }
            float3 film(float3 c)
            {
                return saturate((c*(2.51*c+.03))/(c*(2.43*c+.59)+.14));
            }
            float value(float2 a)
            {
                return SAMPLE_TEXTURE2D_LOD(_BasinSlope,sampler_BasinSlope,a,1.5).r;
            }
            half4 frag(V i):SV_Target
            {
                float3 p=i.p;
                float3 eye=TransformWorldToObject(GetCameraPositionWS())-p;
                float3 v=normalize(eye);
                float2 st=GetNormalizedScreenSpaceUV(i.pos)-.5;
                float vignette=saturate(1-.88*dot(st,st));
                float3 back=studio(-v,.12)*.24+float3(.016,.038,.055);
                if(_Mode>1.5)return half4(film(back*vignette),1);
                if(_Mode>.5)clip(max(abs(p.x),abs(p.z))-2.57);
                float3 n=normalize(i.n);
                float r=length(p.xz);
                float clock=_Seconds;
                float2 uv=p.xz*.145+float2(.012,-.019)*clock;
                float2 grad=float2(value(uv+float2(.004,0))-value(uv-float2(.004,0)),
                                   value(uv+float2(0,.004))-value(uv-float2(0,.004)));
                float wake=r-2.41*max(0,clock-.23);
                float ripple=sin(16*wake)*exp(-1.65*abs(wake))*smoothstep(1.45,2.47,r)*.078;
                ripple+=sin(24*wake+.3)*exp(-1.44*abs(wake+.66))*smoothstep(1.6,2.56,r)*.022;
                grad=grad*.048+ripple*p.xz/max(r,.01);
                n=normalize(n+float3(grad.x,0,grad.y));
                if(dot(n,v)<0)n=-n;
                float ndv=saturate(dot(n,v));
                float3 reflected=reflect(-v,n);
                float3 bent=refract(-v,n,1/1.333);
                float transmittedCos=saturate(-dot(n,bent));
                float rs=(ndv-1.333*transmittedCos)/max(.001,ndv+1.333*transmittedCos);
                float rp=(1.333*ndv-transmittedCos)/max(.001,1.333*ndv+transmittedCos);
                float F=.5*(rs*rs+rp*rp);
                float elevation=smoothstep(.012,.37,p.y);
                float3 reflectedLight=studio(reflected,.011);
                float depth=max(.07,1.51+p.y)/max(.18,-bent.y);
                float3 attenuation=exp(-depth*float3(.6,.26,.19));
                float3 incoming=float3(.009,.040,.048);
                float2 bedUV=(p.xz+bent.xz*depth)*.159;
                float3 pebbles=SAMPLE_TEXTURE2D_LOD(_Bed,sampler_Bed,bedUV,1.45+min(2,depth*.22)).rgb;
                float3 caustic=studio(float3(bent.x,-bent.y,bent.z),.05)*.042;
                float lens=1+.78*exp(-31*abs(value(bedUV*2+clock*.032)-.57));
                float3 floorLight=(pebbles*.89*lens+caustic+.029)*attenuation+incoming*(1-attenuation);
                // Rear-interface approximation for raised films and drops.
                float3 exitRay=normalize(bent*1.58+v*.58);
                // Drops and the lower lip see the lit bed again below the horizon.
                float2 secondUV=(p.xz+exitRay.xz*(1.3+.5*p.y))*.159;
                float3 underside=SAMPLE_TEXTURE2D_LOD(_Bed,sampler_Bed,secondUV,2.0).rgb;
                float3 poolRay=underside*float3(.26,.45,.51)+float3(.016,.041,.053);
                float3 through=lerp(poolRay,studio(exitRay,.08)*float3(.54,.64,.72)+incoming,
                                    smoothstep(-.56,.22,exitRay.y));
                through+=studio(reflect(bent,float3(0,1,0)),.08)*.04;
                float path=elevation*(.86-.12*ndv);
                float3 water=lerp(floorLight,through,path);
                float3 color=lerp(water,reflectedLight,F);
                color=lerp(color,back,smoothstep(6,18,r));
                return half4(film(color*vignette),1);
            }
            ENDHLSL
        }
    }
}
