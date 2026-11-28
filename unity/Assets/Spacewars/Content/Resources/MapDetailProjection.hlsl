#ifndef SPACEWARS_MAP_DETAIL_PROJECTION_INCLUDED
#define SPACEWARS_MAP_DETAIL_PROJECTION_INCLUDED

// Sample one well-covered world plane. Horizontal surfaces retain the
// authored tile size; steep faces keep both dimensions of the texture.
float2 MapDetailPlane(float3 positionWS, float3 normalWS)
{
    float3 axis = abs(normalWS);
    if (axis.y >= max(axis.x, axis.z)) return positionWS.xz;
    return axis.x > axis.z ? positionWS.zy : positionWS.xy;
}

#endif
