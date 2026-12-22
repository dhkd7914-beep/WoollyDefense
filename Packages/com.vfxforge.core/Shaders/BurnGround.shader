Shader "VfxForge/BurnGround"
{
    Properties
    {
        _SlateGrain("IlluGen breakup",2D)="gray"{}
        _Color("Ground",2D)="gray"{}
        _NormalGL("Surface",2D)="bump"{}
        _AmbientOcclusion("Ambient",2D)="white"{}
        _Roughness("Roughness",2D)="white"{}
        [PerRendererData] _Grid("Vapor",3D)=""{}
        [PerRendererData] _Phase("Clock heat smoke fade",Vector)=(0,1,1,1)
        [PerRendererData] _Energy("Fuel",Float)=0
    }
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry+5"}
        Pass
        {
            Tags{"LightMode"="UniversalForwardOnly"}
            Cull Off ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_SlateGrain); SAMPLER(sampler_SlateGrain);
            TEXTURE2D(_Color); SAMPLER(sampler_Color);
            TEXTURE2D(_NormalGL); SAMPLER(sampler_NormalGL);
            TEXTURE2D(_AmbientOcclusion); SAMPLER(sampler_AmbientOcclusion);
            TEXTURE2D(_Roughness); SAMPLER(sampler_Roughness);
            TEXTURE3D(_Grid); SAMPLER(sampler_Grid);
            CBUFFER_START(UnityPerMaterial)
                float4 _Phase;
                float _Energy;
            CBUFFER_END
            struct V {float4 p:SV_POSITION;float3 os:TEXCOORD0;};
            V vert(float3 pos:POSITION){V o;o.p=TransformObjectToHClip(pos);o.os=pos;return o;}
            half4 frag(V i):SV_Target
            {
                float3 q=i.os;
                float2 uv=q.xz*.24;
                float grain=SAMPLE_TEXTURE2D(_SlateGrain,sampler_SlateGrain,uv*.56).r;
                float3 rock=SAMPLE_TEXTURE2D(_Color,sampler_Color,uv+.037*grain).rgb;
                float occ=SAMPLE_TEXTURE2D(_AmbientOcclusion,sampler_AmbientOcclusion,uv+.037*grain).r;
                float rough=SAMPLE_TEXTURE2D(_Roughness,sampler_Roughness,uv+.037*grain).r;
                float3 n=SAMPLE_TEXTURE2D(_NormalGL,sampler_NormalGL,uv+.037*grain).rgb*2-1;
                n=normalize(float3(n.x*.34,1,n.y*.34));
                float3 toEye=normalize(TransformWorldToObject(GetCameraPositionWS())-q);
                float3 L=float3(0,.63+_Phase.x*.48,0)-q;
                float radial=dot(L,L);
                float key=saturate(dot(n,normalize(L)));
                float3 R=reflect(-toEye,n);
                float spec=pow(saturate(dot(R,normalize(L))),13+18*rough);
                float fres=pow(1-saturate(dot(toEye,n)),4);
                float3 sky=float3(.014,.019,.026);
                float3 base=rock*occ*(.038+grain*.062)*float3(.63,.78,1);
                float3 direct=float3(1,.235,.044)*_Energy*_Phase.y;
                float3 c=base+direct*(rock*key*1.83*occ+spec*(.23+.84*grain))/(.75+radial*.63);
                if(R.y>0 && _Energy>.005 && q.z<1.6 && abs(q.x)<5)
                {
                    float reflected=0;
                    [loop] for(int k=0;k<25;k++)
                    {
                        float3 pos=(q+R*(max(0,-q.z-2.7)+k*.21))/float3(5,6.686,5)+float3(.5,0,.5);
                        if(any(pos<0)||any(pos>1))continue;
                        float2 g=SAMPLE_TEXTURE3D_LOD(_Grid,sampler_Grid,pos,0).rg;
                        reflected+=g.x*g.x*g.y*g.y;
                    }
                    c+=float3(1,.25,.058)*saturate(reflected*1.24)*(.21+.71*fres)*saturate(grain*1.8-rough*.36);
                }
                c=lerp(c,sky,smoothstep(3,17,length(q.xz)));
                return half4(c,1);
            }
            ENDHLSL
        }
    }
}
