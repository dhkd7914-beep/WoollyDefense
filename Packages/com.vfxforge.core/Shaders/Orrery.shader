Shader "VfxForge/Orrery"
{
    Properties
    {
        [PerRendererData] _Orrery("Seconds energy impact finish",Vector)=(0,1,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Orrery;
            CBUFFER_END
            struct Input {float3 p:POSITION;float3 n:NORMAL;float2 uv:TEXCOORD0;};
            struct Output {float4 p:SV_POSITION;float3 world:TEXCOORD0;float2 uv:TEXCOORD1;float3 n:TEXCOORD2;};
            Output vert(Input i)
            {
                Output o;
                o.world=TransformObjectToWorld(i.p);
                o.p=TransformWorldToHClip(o.world);
                o.n=TransformObjectToWorldNormal(i.n);
                o.uv=i.uv;
                return o;
            }
            half4 frag(Output i):SV_Target
            {
                if(abs(_Orrery.w-1)<.25)return half4(.74,.74,.74,1);
                float3 n=normalize(i.n);
                float3 v=GetWorldSpaceNormalizeViewDir(i.world);
                n*=dot(n,v)<0?-1:1;
                float3 key=normalize(float3(-.54,.91,-.67));
                float f=.19+.79*saturate(dot(n,key));
                float rim=pow(1-saturate(dot(n,v)),3);
                float m=i.uv.x;
                float3 base=m<.5?float3(.034,.061,.094):
                    m<1.5?float3(.76,.313,.071):
                    m<2.5?float3(1.41,.828,.29):
                    m<3.5?float3(.017,.164,.211):
                    m<4.5?float3(.056,.741,.735):
                    m<5.5?float3(.494,.601,.635):float3(.014,.021,.042);
                float2 uv=i.uv;
                float band=.5+.5*cos(7.35*uv.y+.67);
                float3 c=base*(f+.21*band+.019*cos(uv.y*163));
                float3 r=reflect(-v,n);
                float glint=pow(saturate(.5+.5*cos(7*r.y+2*r.x+1.82)),9);
                float edge=1-smoothstep(0,.047,min(uv.y,1-uv.y));
                c+=(.06+.37*base)*(glint*.81+edge*.37+rim*.51);
                if(abs(m-4)<.5)
                {
                    float pulse=.66+.17*cos(6.153*_Orrery.x)+1.03*_Orrery.z;
                    c+=float3(.039,.58,.486)*pulse*_Orrery.y;
                }
                if(m>.5 && m<2.5)c+=float3(.94,.54,.19)*_Orrery.z*_Orrery.y*(.32+.46*edge);
                if(_Orrery.w>1.5)c=dot(c,float3(.2126,.7152,.0722)).xxx;
                return half4(c,1);
            }
            ENDHLSL
        }
    }
}
