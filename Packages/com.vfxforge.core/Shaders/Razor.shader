Shader "VfxForge/Razor"
{
    Properties
    {
        _Style ("Edge treatment", Float) = 0
        _Hamon ("Hamon", 2D) = "white" {}
        _Silk ("Fibre", 2D) = "white" {}
        _Temper ("Striae", 2D) = "white" {}
        [PerRendererData] _Sweep ("Time opacity contact spread", Vector) = (0,1,0,1)
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
        Pass
        {
            Name "Hamon"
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
            TEXTURE2D(_Temper); SAMPLER(sampler_Temper);
            CBUFFER_START(UnityPerMaterial)
                float _Style;
                float4 _Sweep;
            CBUFFER_END
            struct Varyings
            {
                float4 position:SV_POSITION;
                float2 uv:TEXCOORD0;
                float3 world:TEXCOORD1;
            };
            Varyings Vert(float3 position:POSITION, float2 uv:TEXCOORD0)
            {
                Varyings o;
                // Thin the bevel toward the swept cutting edge, preserving its
                // front arc and both tips from the original bent OBJ.
                float taper = saturate(1-abs(2*uv.x-1));
                float roll = taper*(1-taper);
                if (_Style == 0) position.z += .115 * (1-uv.y) * taper + .064*roll;
                if (_Style == 1) position.z += .064*roll;
                if (_Style == 2) position.z += .182 * (1-uv.y) * taper + .057*(1-taper) + .022*roll;
                if (_Style == 3) position.z += .044*(1-taper);
                o.world = TransformObjectToWorld(position);
                o.position = TransformWorldToHClip(o.world);
                o.uv = uv;
                return o;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                float t = _Sweep.x;
                float u = input.uv.x;
                float v = input.uv.y;
                float flash = _Sweep.z;
                float center = saturate(1 - abs(2*u-1));
                float tips = smoothstep(.006,.15,center);
                float reveal = 1-smoothstep(_Sweep.w-.05,_Sweep.w+.052,u);
                float2 grainUV = float2(.33*v,t*.427 + 1.39*u);
                float3 fine = SAMPLE_TEXTURE2D(_Silk,sampler_Silk,grainUV).rgb;
                float3 heat = SAMPLE_TEXTURE2D(_Temper,sampler_Temper,grainUV*float2(.57,.71)+float2(.1,-.819*t)).rgb;
                float3 wave = SAMPLE_TEXTURE2D(_Hamon,sampler_Hamon,float2(.587*u - .64*t,v*.92+.04)).rgb;
                float3 pearl = float3(.775,1.62,1.73);
                float3 jade = float3(.012,.719,.666);
                float3 iris = float3(.236,.158,.666);
                float3 hue;
                float a;
                if (_Style == 0)
                {
                    // Bright leading bevel and a translucent back edge. The wavy
                    // temper line follows the blade cross section, not the screen.
                    float w = smoothstep(.18,.95,v);
                    float lead = pow(v,8.5);
                    float temper = saturate(.18 + .71*wave.g + .37*heat.g);
                    hue = lerp(iris*.49,jade,w) * (.34+.64*temper);
                    hue += (.12+.64*w)*wave*float3(.35,.68,.71) + .14*fine;
                    hue += lead*pearl*(.92+flash);
                    a = (.12+.68*w)*(.85+.15*temper);
                }
                else if (_Style == 1)
                {
                    float shine = pow(saturate(1-abs(u-frac(.64+1.41*t))*3.6),4);
                    hue = (pearl + .31*wave) * (.91+.62*shine+flash*1.21);
                    a = .85;
                }
                else if (_Style == 2 || _Style == 6)
                {
                    float fibre = smoothstep(.05,.96,.49*fine.g+.63*heat.g+.29*wave.g);
                    float spread = smoothstep(.05,.87,v);
                    float band = .08 + .92*fibre;
                    hue = lerp(iris,jade,spread) + .31*wave + fine*.18;
                    a = (.29 + .55*spread)*band*pow(center,.62);
                    if (_Style == 6)
                    {
                        hue = jade*.47;
                        a = pow(saturate(4*v*(1-v)),2.5)*center*center*.79;
                    }
                }
                else if (_Style == 3)
                {
                    hue = lerp(iris*2.14,pearl,heat.g);
                    a = (.39+.35*wave.g)*smoothstep(0,.56,center);
                }
                else if (_Style == 4)
                {
                    hue = lerp(iris*1.9,pearl*1.83,center) + .58*fine;
                    hue += float3(2.66,3.65,4.7)*flash;
                    a = .89;
                }
                else
                {
                    hue = lerp(iris*.94,jade*1.5,center) + .2*wave + flash*pearl*.86;
                    a = (.19+.34*center)*(.54+.61*fine.g);
                }
                float opacity = saturate(a*tips*reveal*_Sweep.y);
                return half4(hue*opacity, opacity);
            }
            ENDHLSL
        }
    }
}
