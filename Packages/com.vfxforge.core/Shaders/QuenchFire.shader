Shader "VfxForge/QuenchFire"
{
    Properties
    {
        _Mode("Entry or impact",Float)=0
        _FlameEddy("IlluGen flow",2D)="gray"{}
        [PerRendererData] _Grid("EmberGen",3D)=""{}
        [PerRendererData] _TimeFx("Time",Float)=0
    }
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "Queue"="Transparent+1" "RenderType"="Transparent"}
        Pass
        {
            Tags{"LightMode"="UniversalForwardOnly"}
            Cull Back ZWrite Off Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE3D(_Grid); SAMPLER(sampler_Grid);
            TEXTURE2D(_FlameEddy); SAMPLER(sampler_FlameEddy);
            CBUFFER_START(UnityPerMaterial)
                float _TimeFx,_Mode;
            CBUFFER_END
            struct V{float4 pos:SV_POSITION;float3 p:TEXCOORD0;};
            V vert(float3 p:POSITION)
            {
                V o;o.pos=TransformObjectToHClip(p);o.p=p;return o;
            }
            half4 frag(V i):SV_Target
            {
                float3 a=(i.p+float3(1,0,1))*.5;
                float3 eye=(TransformWorldToObject(GetCameraPositionWS())+float3(1,0,1))*.5;
                float3 dir=normalize(a-eye);
                float3 span=(step(0,dir)-a)/(dir+1e-7);
                float stop=min(span.x,min(span.y,span.z));
                float ds=min(.0062,stop/10);
                clip(ds-1e-6);
                float jitter=frac(52.982*frac(dot(i.pos.xy,float2(.06711056,.00583715))));
                float t=_TimeFx-1.6;
                bool flying=_Mode<.5;
                float quench=flying?1-smoothstep(-.012,.30,t):1-smoothstep(.23,.78,t);
                float3 light=0;
                float tr=1;
                [loop] for(int k=0;k<275;k++)
                {
                    float s=(k+jitter)*ds;
                    if(s>=stop||tr<.006)break;
                    float3 q=a+dir*s;
                    float3 uv=q;
                    float core=0;
                    if(flying)
                    {
                        float2 r=q.xz-.5;
                        // Compress very near the nose and open out into a rolling wake.
                        float spread=.63+.4*smoothstep(.02,.47,q.y);
                        uv.xz=r/spread+float2(.51,.59-.11*smoothstep(.0,.35,q.y));
                        uv.y=q.y*.78+.063;
                        if(q.y<.247)
                        {
                            float2 xy=float2(q.x*1.86+q.z*.62+t*.17,q.y*3.1+q.z*.71-t*1.8);
                            float eddy=SAMPLE_TEXTURE2D_LOD(_FlameEddy,sampler_FlameEddy,xy,1).r-.49;
                            float detail=SAMPLE_TEXTURE2D_LOD(_FlameEddy,sampler_FlameEddy,xy*2.1-t*.94,1).r-.49;
                            float3 w=float3(r.x+eddy*.062,(q.y-.066)*1.85,r.y+detail*.051);
                            core=exp(-dot(w,w)*246)*max(.01,1+eddy*2.67+detail*1.46);
                        }
                    }
                    else
                    {
                        // The expanding cavity pushes rising steam outward.
                        float h=smoothstep(.18,.75,t);
                        float2 r=q.xz-.5;
                        float finer=SAMPLE_TEXTURE2D_LOD(_FlameEddy,sampler_FlameEddy,q.xy*.86+q.z*.43-t*.17,1).r-.48;
                        finer+=.41*(SAMPLE_TEXTURE2D_LOD(_FlameEddy,sampler_FlameEddy,q.yz*1.44-q.x*.7-t*.26,1).r-.52);
                        uv.xz-=r*(.26*h*(1-smoothstep(.18,.41,length(r))));
                        uv.x-=finer*.124*h;
                        uv.y=q.y*(1+.19*h)+h*(finer*.142-r.x*.17);
                    }
                    if(any(uv<0)||any(uv>1))continue;
                    float4 g=SAMPLE_TEXTURE3D_LOD(_Grid,sampler_Grid,uv,0);
                    if(max(core,max(g.x,g.z))<.008)continue;
                    float e=SAMPLE_TEXTURE2D_LOD(_FlameEddy,sampler_FlameEddy,uv.xy*1.81+uv.z*.68-float2(.23,.87)*t,1).r-.49;
                    g=lerp(g,SAMPLE_TEXTURE3D_LOD(_Grid,sampler_Grid,uv+float3(e,-e*.9,e*.77)*.024,0),.57);
                    float fuel=g.x*g.x;
                    float heat=1.7*g.y*g.y;
                    float soot=1.09*g.z*g.z;
                    float burn=fuel*(.69+heat*.65)*max(.48,1+e*1.15);
                    float age=flying?1-smoothstep(.05,.73,q.y):1;
                    float lum=burn*quench*age;
                    float white=saturate(heat*.74+lum*.39);
                    float3 tint=float3(1,.025+.41*white*white,.003+.084*pow(white,4));
                    float energy=lum*(.35+heat*heat*3.65+1.04*fuel)*ds*(flying?115:72);
                    float vapor=soot*lerp(6.0,17,smoothstep(.21,.65,t))*(1-.52*smoothstep(.95,2.3,t));
                    if(!flying)
                    {
                        float channel=smoothstep(.035,.19,abs(q.x-.492+.036*t+e*.064));
                        vapor*=lerp(1,.058+.38*channel,smoothstep(.34,.98,t));
                        vapor*=1-smoothstep(.75,2.48,t);
                    }
                    float alpha=1-exp(-ds*(vapor+lum*4+core*25*quench));
                    float3 smoke=lerp(float3(.005,.008,.014),float3(.065,.104,.142),saturate(t*1.6));
                    smoke+=float3(.45,.43,.426)*g.w*smoothstep(.28,.83,t);
                    smoke+=float3(.48,.092,.012)*(heat+.2*g.w)*quench;
                    float3 fire=tint*energy+float3(1,.38,.095)*(core*ds*126*quench);
                    if(flying)fire*=smoothstep(0,.038,q.y);
                    light+=tr*(alpha*smoke+fire);
                    tr*=1-alpha;
                }
                float fade=flying?1-smoothstep(.1,.33,t):1-smoothstep(2.26,3.43,t);
                return half4((1-exp(-light*1.28))*fade,(1-tr)*fade);
            }
            ENDHLSL
        }
    }
}
