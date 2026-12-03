#ifndef SPACEWARS_HIGHLAND_WEATHER_INCLUDED
#define SPACEWARS_HIGHLAND_WEATHER_INCLUDED
// Match seconds, weather enabled, residual wetness, and current rainfall.
float4 _HighlandWeather;
// Edge inset, inverse noise cell size in metres, peak sunlight attenuation.
float4 _CloudShape;
float HighlandCloudHash(float2 cell)
{
    float3 h = frac(cell.xyx * float3(.1031,.1030,.0973));
    h += dot(h,h.yzx+33.33);
    return frac((h.x+h.y)*h.z);
}
float HighlandCloudNoise(float2 p)
{
    float2 cell=floor(p), k=frac(p);
    k=k*k*(3-2*k);
    return lerp(lerp(HighlandCloudHash(cell),HighlandCloudHash(cell+float2(1,0)),k.x),
                lerp(HighlandCloudHash(cell+float2(0,1)),HighlandCloudHash(cell+1),k.x),k.y);
}
float HighlandSunlight(float3 world)
{
    if (_HighlandWeather.y == 0) return 1;
    float2 p=(world.xz-world.y*float2(.35,.15)-_HighlandWeather.x*float2(1.35,.49))*_CloudShape.y;
    float density=.74*HighlandCloudNoise(p)+.26*HighlandCloudNoise(p*2.15+11.7);
    return 1-_CloudShape.z*_HighlandWeather.y*smoothstep(.31+_CloudShape.x,.67-_CloudShape.x,density)*(1-.55*_HighlandWeather.w);
}
void HighlandWetStone(inout float3 lit, float3 world, float3 normal, float3 sunDirection)
{
    float wet=_HighlandWeather.z*saturate(normal.y);
    if (wet <= 0) return;
    float3 halfVector=normalize(GetWorldSpaceNormalizeViewDir(world)+sunDirection);
    float sheen=pow(saturate(dot(normal,halfVector)),18);
    lit=lit*(1-.28*wet)+float3(.025,.034,.045)*wet*(.4+sheen);
}
#endif
