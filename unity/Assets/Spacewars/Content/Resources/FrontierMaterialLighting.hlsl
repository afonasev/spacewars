#ifndef SPACEWARS_FRONTIER_MATERIAL_LIGHTING
#define SPACEWARS_FRONTIER_MATERIAL_LIGHTING

float _FrontierWetness;

// Use the same URP cone, range and light list as the Lit armor above these receivers.
half3 FrontierLocalIrradiance(float3 positionWS, half3 normalWS)
{
    half3 irradiance = 0;
#if defined(_ADDITIONAL_LIGHTS)
    uint count = GetAdditionalLightsCount();
    for (uint index = 0; index < count; ++index)
    {
        // Only spotlights wash the ground. Point lamps keep their existing material response.
        int lightIndex = GetPerObjectLightIndex(index);
#if USE_STRUCTURED_BUFFER_FOR_LIGHT_DATA
        float4 position = _AdditionalLightsBuffer[lightIndex].position;
        half4 attenuation = _AdditionalLightsBuffer[lightIndex].attenuation;
#else
        float4 position = _AdditionalLightsPosition[lightIndex];
        half4 attenuation = _AdditionalLightsAttenuation[lightIndex];
#endif
        // Large ground meshes span the map. Most fragments lie outside each lamp's range.
        float3 delta = position.xyz - positionWS;
        float distanceSqr = dot(delta, delta);
        UNITY_BRANCH if (attenuation.z <= 0 || distanceSqr * attenuation.x >= 1.0) continue;
        Light localLight = GetAdditionalPerObjectLight(lightIndex, positionWS);
        irradiance += localLight.color * localLight.distanceAttenuation * saturate(dot(normalWS, localLight.direction));
    }
#endif
    return irradiance;
}

// The broad lobe belongs to the substrate. A rain film narrows it on exposed,
// upward-facing surfaces. Both reflection terms use the scene's current light.
half3 FrontierSurface(half3 diffuse, float3 normal, float3 positionWS, Light sun,
                     float polish, float rainExposure)
{
#if defined(SPACEWARS_ENHANCED_SURFACES)
    float3 view = GetWorldSpaceNormalizeViewDir(positionWS);
    float wet = saturate(_FrontierWetness * rainExposure) * smoothstep(.2, .92, normal.y);
    float gloss = lerp(polish, .90, wet);
    float facing = saturate(dot(normal, view));
    float3 reflected = reflect(-view, normal);
    float3 halfVector = SafeNormalize(sun.direction + view);
    float exponent = exp2(2.5 + 5.3 * gloss);
    float fresnel = .035 + .965 * Pow4(1 - facing);
    float highlight = pow(saturate(dot(normal, halfVector)), exponent);
    float direct = saturate(dot(normal, sun.direction)) * sun.shadowAttenuation;
    half3 environment = max(0, SampleSH(reflected)) * lerp(.28, 1.25, smoothstep(-.35, .78, reflected.y));
    diffuse *= (1 - .22 * wet) * lerp(.90, 1.04, saturate(dot(normal, sun.direction)));
    return diffuse + environment * (.035 + gloss * (.18 + 1.6 * fresnel))
                   + sun.color * direct * highlight * (.035 + .72 * gloss * gloss);
#else
    return diffuse;
#endif
}
#endif
