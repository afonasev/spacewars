#ifndef SPACEWARS_FRONTIER_MATERIAL_LIGHTING
#define SPACEWARS_FRONTIER_MATERIAL_LIGHTING

float _FrontierWetness;

// Keep in sync with BuildingFloodlights.MaxGroundBeams. Terrain receivers
// span several bases, so the Forward per-renderer list can omit a nearby beam.
int _BuildingGroundLightCount;
float4 _BuildingGroundLightPosition[192];
float4 _BuildingGroundLightDirection[192];
half4 _BuildingGroundLightCone[192];
half4 _BuildingGroundLightColor;

half3 FrontierLocalIrradiance(float3 positionWS, half3 normalWS)
{
    half3 irradiance = 0;
    UNITY_LOOP for (int index = 0; index < _BuildingGroundLightCount; ++index)
    {
        float4 source = _BuildingGroundLightPosition[index];
        float3 delta = source.xyz - positionWS;
        float distanceSqr = max(dot(delta, delta), HALF_MIN);
        UNITY_BRANCH if (distanceSqr * source.w >= 1.0) continue;
        half3 direction = half3(delta * rsqrt(distanceSqr));
        float distanceAttenuation = DistanceAttenuation(distanceSqr, half2(source.w, 0));
        float4 aim = _BuildingGroundLightDirection[index];
        half angleAttenuation = AngleAttenuation(aim.xyz, direction, _BuildingGroundLightCone[index].xy);
        half3 color = _BuildingGroundLightColor.rgb * aim.w;
        irradiance += color * (distanceAttenuation * angleAttenuation * saturate(dot(normalWS, direction)));
    }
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
