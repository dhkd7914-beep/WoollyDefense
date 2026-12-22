Shader "VfxForge/Issen"
{
    Properties
    {
        _Ink ("Ink", 2D) = "white" {}
        _Gold ("Gold", 2D) = "white" {}
        _Fold ("Wave", 2D) = "white" {}
        _Part ("Section", Float) = 0
        _ZTest ("Depth test", Float) = 4
        [PerRendererData] _IssenPhase ("Time opacity head tail", Vector) = (0,1,1,0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Edge"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off ZWrite Off ZTest [_ZTest]
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            TEXTURE2D(_Ink); SAMPLER(sampler_Ink);
            TEXTURE2D(_Gold); SAMPLER(sampler_Gold);
            TEXTURE2D(_Fold); SAMPLER(sampler_Fold);
            CBUFFER_START(UnityPerMaterial)
                float _Part;
                float4 _IssenPhase;
            CBUFFER_END
            struct Output
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 ends : TEXCOORD1;
            };
            float2 Project(float z)
            {
                float4 p = ComputeScreenPos(TransformObjectToHClip(float3(0,0,z)));
                return p.xy / max(.001,p.w);
            }
            Output Vert(float3 pos:POSITION, float2 uv:TEXCOORD0)
            {
                Output o;
                o.vertex=TransformObjectToHClip(pos);
                o.uv=uv;
                o.ends=0;
                if (_Part==5)
                {
                    o.vertex=float4(uv*2-1,.5,1);
                    o.ends=float4(Project(-2.35),Project(2.35));
                }
                return o;
            }
            half4 SplitView(Output i)
            {
                float t=_IssenPhase.x;
                float2 uv=GetNormalizedScreenSpaceUV(i.vertex);
                float2 a=i.ends.xy, b=i.ends.zw;
                float2 along=normalize(b-a+float2(.00001,0));
                float2 normal=float2(-along.y,along.x);
                float y=dot(uv-a,normal);
                float x=dot(uv-.5,along)+.5;
                float side=sign(y);
                float dist=abs(y);
                float stop=1-smoothstep(.065,.215,t);
                // Measure beyond the last breastplate in projected world units.
                // Keep the swordsman beyond the open seam in every camera.
                float past=4.7*dot(uv-b,along)/max(.001,length(b-a));
                float reach=1-smoothstep(.49,1.53,past);
                float throwAmount=(.41+.59*smoothstep(0,.091,t))*(1-smoothstep(.105,.249,t))*reach;
                float2 offset=(along*.051+normal*.0091)*side*throwAmount;
                float2 sampleAt=clamp(uv-offset,.0001,.9999);
                float3 rgb=max(0,SampleSceneColor(sampleAt));
                float depth=LinearEyeDepth(SampleSceneDepth(sampleAt),_ZBufferParams);
                float nearPlane=1-smoothstep(10.4,13.35,depth);
                float luminance=dot(rgb,float3(.299,.587,.114));
                float paper=SAMPLE_TEXTURE2D(_Ink,sampler_Ink,sampleAt*float2(1.777,1)).g;
                float foil=SAMPLE_TEXTURE2D(_Gold,sampler_Gold,float2(uv.x*1.7,uv.y*.73)).r;
                float3 ink=float3(.0006,.0001,.0004);
                // In the impact frame the body track inks all four silhouettes.
                // Preserve their plate edges while the sky shifts between halves.
                float silhouette=1-smoothstep(.00004,.0012,luminance);
                float3 sunset=lerp(float3(.192,.002,.0009),float3(1.04,.577,.241),
                    smoothstep(.009,.135,luminance))*(.84+.16*paper);
                sunset*=1-.267*nearPlane;
                float3 scene=lerp(rgb,lerp(sunset,ink,silhouette),stop);
                float core=max(.00082,1.5/_ScreenParams.y);
                float opening=throwAmount*(.016+.0016*foil);
                float split=(1-smoothstep(opening,opening+.00083,dist))*reach;
                scene=lerp(scene,ink,split);
                float blade=1-smoothstep(core,2*core,abs(dist-opening));
                float seam=exp(-138*dist)*(.33+.37*foil);
                float sweep=1-smoothstep(.01,.26,abs(x-(1.04-t*8)));
                scene+=float3(2.32,1.06,.36)*blade*throwAmount;
                scene+=float3(1.67,.106,.012)*seam*throwAmount;
                scene+=float3(3.4,2.74,1.54)*sweep*exp(-289*dist)*reach;
                float opacity=1-smoothstep(.229,.299,t);
                return half4(scene*opacity,opacity);
            }
            half4 Frag(Output i):SV_Target
            {
                if (_Part==5) return SplitView(i);
                float t=_IssenPhase.x;
                float2 uv=i.uv;
                float u=uv.x;
                float v=uv.y*2-1;
                float head=_IssenPhase.z, tail=_IssenPhase.w;
                float h=saturate(1-abs(u*2-1));
                float river=SAMPLE_TEXTURE2D(_Fold,sampler_Fold,float2(1.26*u-t*.67,uv.y)).g;
                float ink=SAMPLE_TEXTURE2D(_Ink,sampler_Ink,float2(.694*u,uv.y)).g;
                float foil=SAMPLE_TEXTURE2D(_Gold,sampler_Gold,float2(2*u-t*.38,.12+.77*uv.y)).r;
                float taper=pow(h,.447);
                float window=smoothstep(tail-.01,tail+.01,u)*(1-smoothstep(head-.007,head+.007,u));
                float k=abs(v);
                float width=.035;
                float power=1;
                if (_Part==0)
                {
                    window=1-smoothstep(head-.07,head,abs(u*2-1));
                    width=.036+.055*river;
                }
                if (_Part==1)
                {
                    float approach=exp(-26*abs(u-head));
                    width=.051+.176*approach+.018*river;
                    power=.87+1.7*approach;
                    k=abs(v+.038*sin(4*u)*river);
                }
                if (_Part==2)
                {
                    window=1-smoothstep(head-.06,head,abs(u*2-1));
                    width=.087+.076*(1-smoothstep(.02,.083,t));
                    power=.87;
                }
                if (_Part==3)
                {
                    width=.153+.051*river;
                    k=abs(v+.09*sin(u*3.14159)*ink);
                }
                if (_Part==4)
                {
                    float trace=abs(v-1.1*(river-.5)*h);
                    float flank=(1-smoothstep(.17,.7,trace))*(foil*.49+.39*ink);
                    float a=window*_IssenPhase.y*taper;
                    float3 color=lerp(float3(.012,.002,.004),float3(1.38,.225,.031),flank);
                    return half4(color*a,a);
                }
                float w=max(fwidth(v)*.75,width*taper);
                float core=1-smoothstep(w*.49,w*1.28,k);
                float halo=exp(-k*5.3)*(.57+.47*foil);
                float profile=core+halo*.74;
                float opacity=saturate(window*taper*_IssenPhase.y);
                float3 gold=float3(1.81,.34,.019)*halo;
                float3 edge=float3(3.7,2.81,1.57)*core;
                if (_Part==2) gold=float3(1.4,.033,.009)*halo;
                return half4((gold+edge)*power*opacity,saturate(profile*opacity));
            }
            ENDHLSL
        }
    }
}
