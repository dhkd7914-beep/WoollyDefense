Shader "VfxForge/Jade"
{
    Properties
    {
        _Style ("Treatment", Float) = 0
        _Copper ("Copper", Range(0,1)) = 0
        _Hamon ("Hamon", 2D) = "white" {}
        _Silk ("Filaments", 2D) = "white" {}
        _Fold ("Edge", 2D) = "white" {}
        [PerRendererData] _JadeState ("Time opacity flash depth", Vector) = (0,1,0,0)
        [PerRendererData] _JadeWindow ("Low and high", Vector) = (-.1,1.1,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
        Pass
        {
            Name "Fillet"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            ZWrite Off
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Hamon); SAMPLER(sampler_Hamon);
            TEXTURE2D(_Silk); SAMPLER(sampler_Silk);
            TEXTURE2D(_Fold); SAMPLER(sampler_Fold);
            CBUFFER_START(UnityPerMaterial)
                float _Style, _Copper;
                float4 _JadeState, _JadeWindow;
            CBUFFER_END
            struct Varyings
            {
                float4 position:SV_POSITION;
                float2 uv:TEXCOORD0;
            };
            Varyings Vert(float3 pos:POSITION, float2 uv:TEXCOORD0)
            {
                Varyings o;
                float h = saturate(1-abs(2*uv.x-1));
                float roll = h*(1-h);
                if (_Style == 0 || _Style == 3) pos.z += .108 * (1-uv.y) * h + .058*roll;
                if (_Style == 1) pos.z += .058*roll;
                if (_Style == 2) pos.z += .179*(1-uv.y)*h + .056*(1-h) + .024*roll;
                // The sweep marker lies inside the chest volume. Bring only
                // the contact fillet to the armour surface along its view ray.
                // Keep normal depth testing for the rest of the scene.
                float3 world = TransformObjectToWorld(pos);
                if (_JadeState.w > 0)
                    world += GetWorldSpaceNormalizeViewDir(world) * _JadeState.w;
                o.position = TransformWorldToHClip(world);
                o.uv = uv;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float t = _JadeState.x;
                float u = i.uv.x, v = i.uv.y;
                float pulse = _JadeState.z;
                float mid = saturate(1 - abs(2*u-1));
                float draw = smoothstep(_JadeWindow.x-.042,_JadeWindow.x+.042,u) *
                    (1-smoothstep(_JadeWindow.y-.042,_JadeWindow.y+.042,u));
                float3 fibre = SAMPLE_TEXTURE2D(_Silk,sampler_Silk,float2(.322*v,t*.811+u*1.19)).rgb;
                float3 ripple = SAMPLE_TEXTURE2D(_Hamon,sampler_Hamon,float2(.411*u-.84*t,v*.89+.05)).rgb;
                float3 dyed = SAMPLE_TEXTURE2D(_Fold,sampler_Fold,float2(.794*u-1.33*t,v*.91+.04)).rgb;
                float3 pearl = float3(.684,1.49,1.52);
                float3 jade = float3(.014,.778,.59);
                float3 gold = float3(2.4,1.45,.45);
                float3 ink = float3(.23,.119,.52);
                float heat = saturate(.23+.45*dyed.g+.41*ripple.g+.17*fibre.g);
                float3 hue;
                float a;
                if (_Style == 0 || _Style == 3)
                {
                    float k = smoothstep(.097,.919,v);
                    float lead = pow(v,8);
                    float3 cold = lerp(ink*.61,jade,k) * (.47+.55*heat);
                    cold += dyed*(.221+.44*k) + ripple*.167 + .087*fibre;
                    cold += lead * pearl * (1.08+pulse);
                    float3 hot = lerp(float3(.58,.027,.004),float3(1.55,.368,.031),k)*(.34+.89*heat);
                    hot += lead * gold * (.938+pulse);
                    hue = lerp(cold,hot,_Copper);
                    a = (.217+.66*k)*(.84+.16*heat);
                }
                else if (_Style == 1)
                {
                    float stripe = pow(saturate(1-abs(u-frac(.514+2.6*t))*3.1),3);
                    hue = (pearl+.372*dyed)*(1.06+.596*stripe+1.31*pulse);
                    a = .84;
                }
                else if (_Style == 2)
                {
                    float k = smoothstep(.015,.89,v);
                    hue = lerp(ink,jade,k) + ripple*.318 + .17*fibre;
                    a = (.327+.55*k)*heat*pow(mid,.48);
                }
                else if (_Style == 4)
                {
                    float3 silver = lerp(ink*1.62,pearl*1.42,mid) + .391*dyed;
                    float3 alloy = lerp(float3(.65,.11,.013),gold,mid);
                    hue = lerp(silver,alloy,saturate(1.76*_Copper));
                    hue += lerp(float3(1.65,2.68,3.82),float3(3.4,3.22,2.25),saturate(1.76*_Copper))*pulse;
                    a = .892;
                }
                else if (_Style == 5)
                {
                    hue = lerp(ink,jade*1.14,mid) + .312*dyed + pulse*pearl*.592;
                    a = (.18+.33*mid)*(.5+.46*fibre.g);
                }
                else
                {
                    float2 p = i.uv*2-1;
                    float vertical = abs(p.y)/max(.001,length(p));
                    float narrow = 1-smoothstep(.41,.98,vertical);
                    float turn = smoothstep(.46,.77,vertical);
                    float k = lerp(narrow,turn,saturate(_Copper*1.81));
                    hue = lerp(pearl,gold,saturate(_Copper*1.81))*(.71+.96*pulse);
                    a = (.226+.482*k)*(.931+.064*heat);
                    return half4(hue*a*_JadeState.y,a*_JadeState.y);
                }
                float opacity = saturate(a * smoothstep(.002,.158,mid) * draw * _JadeState.y);
                return half4(hue*opacity,opacity);
            }
            ENDHLSL
        }
    }
}
