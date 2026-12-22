Shader "VfxForge/Combustion"
{
    Properties
    {
        _FlameEddy("IlluGen turbulent flow",2D)="gray"{}
        [PerRendererData] _Grid("Fuel temperature density light",3D)=""{}
        [PerRendererData] _Phase("Clock heat smoke fade",Vector)=(0,1,1,1)
        [PerRendererData] _Ignition("Ignition front",Float)=1
    }
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "Queue"="Transparent+1" "RenderType"="Transparent"}
        Pass
        {
            Tags{"LightMode"="UniversalForwardOnly"}
            Cull Back ZWrite Off Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE3D(_Grid); SAMPLER(sampler_Grid);
            TEXTURE2D(_FlameEddy); SAMPLER(sampler_FlameEddy);
            CBUFFER_START(UnityPerMaterial)
                float4 _Phase;
                float _Ignition;
            CBUFFER_END
            struct V{float4 p:SV_POSITION;float3 local:TEXCOORD0;};
            V vert(float3 p:POSITION)
            {
                V o;o.p=TransformObjectToHClip(p);o.local=p;return o;
            }
            float3 heatColor(float h)
            {
                // The source field is normalized. Model the changing mix of radiance
                // from the dark red edge to the white-hot, optically thick centre.
                float k=saturate(h);
                return float3(1,.011+.37*k*k,.001+.049*k*k*k*k);
            }
            half4 frag(V i):SV_Target
            {
                float3 start=(i.local+float3(1,0,1))*.5;
                float3 ro=(TransformWorldToObject(GetCameraPositionWS())+float3(1,0,1))*.5;
                float3 rd=normalize(start-ro);
                float3 reach=(step(0,rd)-start)/(rd+1e-7);
                float end=min(reach.x,min(reach.y,reach.z));
                float dt=min(.0063,end/14);
                clip(dt-.000001);
                float jitter=frac(52.982*frac(dot(i.p.xy,float2(.06711056,.00583715))));
                float3 radiance=0;
                float transmission=1;
                float t=_Phase.x;
                [loop] for(int k=0;k<264;k++)
                {
                    float at=(k+jitter)*dt;
                    if(at>=end||transmission<.008)break;
                    float3 q=start+rd*at;
                    float4 g=SAMPLE_TEXTURE3D_LOD(_Grid,sampler_Grid,q,0);
                    if(max(g.x,g.z)<.007)continue;
                    float ed=SAMPLE_TEXTURE2D_LOD(_FlameEddy,sampler_FlameEddy,q.xy*1.42+q.z*.45-float2(.09,.57)*t,1).r-.49;
                    float swirl=ed*.016;
                    q+=float3(swirl,-swirl,.66*swirl);
                    float4 a=SAMPLE_TEXTURE3D_LOD(_Grid,sampler_Grid,q,0);
                    g=lerp(g,a,.68);
                    float flame=.86*g.x*g.x;
                    float heat=1.7*g.y*g.y;
                    float soot=1.09*g.z*g.z*_Phase.z;
                    float burn=flame*(.69+heat*.65)*max(.48,1+ed*.79);
                    if(_Ignition<1)
                        burn*=1-smoothstep(.0,.14,q.y+abs(q.x-.5)*.53+ed*.23-.65*_Ignition);
                    float shade=g.w;
                    float3 scatter=float3(.003,.004,.007)+float3(.076,.087,.10)*shade;
                    scatter+=float3(.38,.056,.004)*heat;
                    float alpha=1-exp(-dt*(soot*lerp(9.3,24,smoothstep(.82,1.66,t))+burn*4));
                    float emission=burn*(.29+heat*heat*3.8+1.29*flame)*dt*71*_Phase.y;
                    radiance+=transmission*(alpha*scatter+heatColor(heat*.84+burn*.43)*emission);
                    transmission*=1-alpha;
                }
                float3 outputRGB=1-exp(-radiance*1.08);
                return half4(outputRGB*_Phase.w,(1-transmission)*_Phase.w);
            }
            ENDHLSL
        }
    }
}
