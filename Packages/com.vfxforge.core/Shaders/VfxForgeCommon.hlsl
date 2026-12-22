#ifndef VFXFORGE_COMMON_INCLUDED
#define VFXFORGE_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#if defined(_SOFT)
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
#endif

// 게임이 이펙트를 후처리 뒤에 그릴 때 켠다(톤 매핑을 못 받아 HDR 빛이 1에서 잘리지 않게).
float _VfxForgeAfterPost;
float _VfxForgeAfterPostExposure;

// 찍기 시계(x 초, y 1이면 켜짐). 미리보기·장면 찍기는 장면 시각을 넣어 찍을 때마다 같은 그림을 낸다. 게임에서는 꺼져 있어 _Time을 쓴다.
float4 _VfxForgeClock;
float VfxTime() { return _VfxForgeClock.y > 0.5 ? _VfxForgeClock.x : _Time.y; }

half3 VfxToneAfterPost(half3 c)
{
    half3 x = c * max(_VfxForgeAfterPostExposure, 0.0001);
    half3 t = saturate(x * (2.51 * x + 0.03) / (x * (2.43 * x + 0.59) + 0.14));
    return lerp(c, t, _VfxForgeAfterPost);
}

// 땅에 잘리지 않게 정점을 카메라 쪽으로 push(m) 당긴다.
float3 VfxCamPush(float3 positionWS, float push)
{
    if (push <= 0.0) return positionWS;
    float3 toCam = GetCameraPositionWS() - positionWS;
    float len = length(toCam);
    float3 dir = len > 1e-4 ? toCam / len : float3(0, 1, 0);
    return positionWS + dir * min(push, len * 0.9);
}

// 침식: e=0이면 다 보이고 e=1이면 다 사라진다.
half VfxErode(half noise, half e, half soft)
{
    soft = max(soft, 0.001);
    half threshold = lerp(-soft, 1.0, saturate(e));
    return saturate((noise - threshold) / soft);
}

// 값 노이즈(0~1). 텍스처 없이 결을 일렁이게 할 때.
float VfxHash21(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
float VfxValueNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 s = f * f * (3.0 - 2.0 * f);
    float a = VfxHash21(i), b = VfxHash21(i + float2(1, 0)), c = VfxHash21(i + float2(0, 1)), d = VfxHash21(i + float2(1, 1));
    return lerp(lerp(a, b, s.x), lerp(c, d, s.x), s.y);
}

half4 VfxBlendOut(half3 col, half alpha)
{
#if defined(_BLEND_PREMUL)
    return half4(col * alpha, alpha);
#elif defined(_BLEND_MULTIPLY)
    return half4(lerp(half3(1, 1, 1), col, alpha), 1);
#else
    return half4(col, alpha);
#endif
}

#if defined(_SOFT)
half VfxSoftFade(float4 screenPos, float deviceDepth, float fadeDistance)
{
    float2 suv = screenPos.xy / screenPos.w;
    float sceneZ = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
    float thisZ = LinearEyeDepth(deviceDepth, _ZBufferParams);
    return saturate((sceneZ - thisZ) / max(fadeDistance, 0.001));
}
#endif

#endif
