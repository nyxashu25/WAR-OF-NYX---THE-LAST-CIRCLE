// WAR OF NYX - additional realtime lights (lamps, muzzle flashes, the boathouse inspection lamp) for the cel-shaded
// character shaders: one soft two-tone band per light, tinted toward the shade colour on the dark side.
// Include after Lighting.hlsl; the pass declares  #pragma multi_compile _ _ADDITIONAL_LIGHTS  (Forward renderer).
// Low tier has no per-object additional lights, so the loop costs nothing there unless a scene asks for one.
#ifndef NYX_LIGHTS_INCLUDED
#define NYX_LIGHTS_INCLUDED

half3 NyxAdditionalLightsToon(float3 positionWS, float4 positionCS, half3 normal, half3 albedo, half3 shadeTint, half softness)
{
    half3 sum = half3(0, 0, 0);
#if defined(_ADDITIONAL_LIGHTS)
    InputData inputData = (InputData)0;
    inputData.positionWS = positionWS;
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(positionCS.xy);
    uint lightCount = GetAdditionalLightsCount();
    LIGHT_LOOP_BEGIN(lightCount)
        Light light = GetAdditionalLight(lightIndex, positionWS, half4(1, 1, 1, 1));
        half band = smoothstep(-softness, softness, dot(normal, light.direction));
        sum += albedo * lerp(shadeTint * 0.2, half3(1, 1, 1), band) * light.color * (light.distanceAttenuation * light.shadowAttenuation);
    LIGHT_LOOP_END
#endif
    return sum;
}

#endif
