Shader "VfxForge/QuenchSpray"
{
    Properties
    {
        [PerRendererData] _Spray("Clock mist droplets spread",Vector)=(0,1,1,1)
        [PerRendererData] _Observer("Reference eye",Vector)=(0,2,-9,0)
    }
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "Queue"="Transparent+12" "RenderType"="Transparent"}
        Pass
        {
            Tags{"LightMode"="UniversalForwardOnly"}
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Spray,_Observer;
            CBUFFER_END

            struct V
            {
                float4 pos:SV_POSITION;
                float4 uv:TEXCOORD0;
                float4 light:TEXCOORD1;
                float3 state:TEXCOORD2;
            };
            V vert(float3 source:POSITION,float4 card:TEXCOORD0,
                   float4 launch:TEXCOORD1,float4 shape:TEXCOORD2)
            {
                V o=(V)0;
                o.pos=float4(0,0,0,1);
                float age=_Spray.x-launch.w;
                if(age<=0)return o;

                // Closed form of dv/dt = g - kv. Fine droplets lose momentum
                // faster than the heavy ones at the edge of each liquid sheet.
                float k=shape.x;
                float damp=exp(-k*age);
                float travel=(1-damp)/k;
                float3 v0=launch.xyz*float3(_Spray.w,1,_Spray.w);
                float3 p=source+v0*travel;
                p.y-=9.81*(age-travel)/k;
                if(p.y<=0)return o;
                float3 velocity=v0*damp;
                velocity.y-=9.81*travel;
                float veil=shape.y;
                bool fog=veil>.75;
                bool film=veil>.25 && !fog;
                float amount=shape.z*smoothstep(0,.035,age)*smoothstep(0,.072,p.y);
                amount*=veil>.25?_Spray.y:_Spray.z;
                if(film)amount*=1-smoothstep(.12,.56,age);
                if(fog)amount*=1-smoothstep(.24,.91,age);
                if(amount<.0001)return o;

                float3 eye=TransformWorldToObject(GetCameraPositionWS());
                float3 view=normalize(eye-p);
                float3 along=velocity-view*dot(velocity,view);
                float speed=length(along);
                along=speed>.0001?along/speed:float3(0,1,0);
                float3 side=normalize(cross(view,along));
                float halfWidth=card.z;
                if(fog)halfWidth*=.58+1.45*age;
                if(film)halfWidth*=1.25-.79*age;
                float halfHeight=halfWidth+shape.w*speed;
                if(!fog && !film)
                {
                    // Approximate shutter coverage without turning drops into
                    // continuous ribbons or losing the smallest ones to aliasing.
                    float coverage=min(1,halfWidth/.006);
                    amount*=coverage*sqrt(halfWidth/halfHeight);
                    halfWidth=max(halfWidth,.006);
                }
                float3 xyz=p+halfWidth*card.x*side+halfHeight*card.y*along;
                o.pos=TransformObjectToHClip(xyz);
                o.uv=float4(card.xy,card.w,veil);

                // Only the part of the crown near the blast receives orange light.
                float dt=_Spray.x-1.6;
                float heat=(1-smoothstep(.23,.82,dt))*smoothstep(0,.042,dt);
                float3 sourceRay=float3(.22*dt,.22+min(.92,dt*4),.12)-p;
                float direct=heat/(.38+.46*dot(sourceRay,sourceRay));
                float backscatter=saturate(dot(normalize(sourceRay),-view));
                float3 skylight=lerp(float3(.065,.128,.166),float3(.36,.52,.65),
                                     saturate(.24+.42*p.y+.44*card.w));
                float3 sunset=float3(.37,.19,.08)*saturate(.17+.34*p.x);
                float3 fire=float3(1,.305,.044)*direct*(1.36+1.45*backscatter);
                float3 light=skylight+sunset+fire;
                o.light=float4(1-exp(-light),amount);
                float front=saturate(dot(normalize(_Observer.xyz),normalize(p)));
                o.light.w*=1-.8*front*front;
                o.state=float3(age,direct,p.y);
                return o;
            }
            float hash(float2 p)
            {
                float3 v=frac(p.xyx*float3(.1031,.1030,.0973));
                v+=dot(v,v.yzx+33.33);
                return frac((v.x+v.y)*v.z);
            }
            float noise(float2 p)
            {
                float2 c=floor(p);
                float2 f=frac(p);
                f=f*f*(3-2*f);
                return lerp(lerp(hash(c),hash(c+float2(1,0)),f.x),
                            lerp(hash(c+float2(0,1)),hash(c+1),f.x),f.y);
            }
            half4 frag(V i):SV_Target
            {
                float2 uv=i.uv.xy;
                float radius=dot(uv,uv);
                float seed=i.uv.z;
                float veil=i.uv.w;
                float3 light=i.light.rgb;
                float alpha=i.light.w;
                if(veil>.25)
                {
                    // Fibrils thin along the direction of travel. Noise advects
                    // in the local liquid coordinates, not in screen space.
                    float2 q=uv*float2(2.8,1.7)+seed*159;
                    q.y+=i.state.x*1.5;
                    float n=noise(q)*.61+noise(q*2.87)*.27+noise(q*6.12)*.12;
                    float w=saturate(1-radius);
                    if(veil>.75)alpha*=w*w*(.35+1.2*n);
                    else alpha*=w*smoothstep(.29,.68,n)*1.25;
                    light*=.69+n*.59;
                }
                else
                {
                    float falloff=clamp(fwidth(radius),.15,1.5);
                    alpha*=1-smoothstep(.68-.5*falloff,.68+.5*falloff,radius);
                    float rim=pow(saturate(radius),2);
                    float2 q=uv-float2(.26,.4);
                    float spec=exp(-12*dot(q,q))+.49*rim;
                    float3 glint=lerp(float3(.65,.85,1),float3(1,.62,.2),saturate(i.state.y));
                    light=light*(.71+.44*seed)+glint*spec;
                }
                return half4(saturate(light),saturate(alpha));
            }
            ENDHLSL
        }
    }
}
