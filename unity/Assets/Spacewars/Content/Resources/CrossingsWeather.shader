Shader "Spacewars/CrossingsWeather"
{
    Properties { _FogMask("Visibility", 2D) = "black" {} _Density("Drifting density", 2D) = "gray" {} }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+5" "RenderType"="Transparent" }
        Pass
        {
            ZWrite Off Cull Off Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_FogMask); SAMPLER(sampler_FogMask);
            TEXTURE2D(_Density); SAMPLER(sampler_Density);
            float _Extent, _MatchSeconds, _Kind, _Strength, _RainDetail, _CityRain, _Salt, _BasaltAsh, _GroundField;
            float4 _Center;
            struct A { float3 position:POSITION; float2 data:TEXCOORD0; float4 volume:TEXCOORD1; };
            struct V { float4 position:SV_POSITION; float2 uv:TEXCOORD0; float2 ground:TEXCOORD1; half fade:TEXCOORD2; float2 heightSeed:TEXCOORD3; };

            V vert(A i)
            {
                V o;
                float3 p=i.position;
                float seed=i.data.y;
                float2 corner=float2(i.data.x==0 || i.data.x==3 ? -1 : 1, i.data.x<2 ? -1 : 1);
                o.uv=corner;
                o.heightSeed=0;
                o.fade=_Strength;
                if (_BasaltAsh > .5 || (_GroundField > .5 && _Kind > .5 && (_Kind < 1.5 || _Salt > .5)))
                {
                    o.position=TransformWorldToHClip(p);
                    o.ground=p.xz;
                    o.heightSeed=i.data;
                    return o;
                }
                if (_Kind<.5)
                {
                    float span=max(36,_Center.z*max(1.45,_Center.w)*2.25);
                    float fall=frac(p.y-_MatchSeconds*(.83+.20*seed));
                    float2 tile=frac(p.xz-_Center.xy/span+.5)-.5;
                    p.xz=_Center.xy+tile*span;
                    float shower=smoothstep(.46,.78,_Strength);
                    float drift=lerp(1.6,lerp(.42,7.5,shower),_CityRain);
                    p.x+=drift*(1-fall);
                    p.y=fall*13;
                    float length=(.33+.2*seed)*lerp(1,lerp(.60,1.45,shower),_CityRain);
                    float lean=lerp(.07,length*drift/13,_CityRain);
                    p+=float3(max(.023,_Center.z*.0012)*corner.x-corner.y*lean,corner.y*length,0);
                    o.fade*=lerp(1,_RainDetail,i.volume.w)*saturate(fall*12)*saturate((1-fall)*12);
                }
                else if (_Kind<1.5)
                {
                    float t=frac(seed+_MatchSeconds*(.090+.035*seed));
                    float travel=(t-.5)*13;
                    float along=corner.x*(5+3.4*seed);
                    if (_Salt > .5)
                    {
                        travel=(t-.5)*i.volume.x*.26;
                        along=corner.x*i.volume.x*(.12+.075*seed);
                        corner.y*=.52;
                    }
                    p.x+=travel+along;
                    p.z+=.24*(travel+along)+corner.y*(1.4+seed);
                    p.y+=.33*(1-corner.x*corner.x*.6)+.13*corner.y;
                    o.fade*=sin(3.14159*t);
                }
                else
                {
                    float3 radii=i.volume.xyz;
                    float depth=i.volume.w;
                    float3 direction=normalize(UNITY_MATRIX_V[2].xyz/radii);
                    float3 across=normalize(cross(direction,float3(1,0,0)));
                    float3 up=cross(across,direction);
                    float3 local=(across*corner.x+up*corner.y)*sqrt(1-depth*depth)+direction*depth;
                    float wave=_MatchSeconds*.16+seed*21;
                    p+=radii*local+float3(1.15*sin(wave),.27*sin(wave*.7),.72*cos(wave));
                    o.heightSeed=float2(local.y,seed);
                    o.fade*=1-depth*depth;
                    o.fade*=lerp(.64,1,saturate(dot(_MainLightColor.rgb,float3(.21,.72,.07))));
                }
                o.position=TransformWorldToHClip(p);
                o.ground=p.xz;
                return o;
            }
            half4 frag(V i):SV_Target
            {
                float2 fog=(i.ground+_Extent)/(2*_Extent);
                clip(min(min(fog.x,fog.y),min(1-fog.x,1-fog.y)));
                clip(.02-SAMPLE_TEXTURE2D(_FogMask,sampler_FogMask,fog).r);
                if (_BasaltAsh > .5 || (_GroundField > .5 && _Kind > .5 && (_Kind < 1.5 || _Salt > .5)))
                {
                    float layer=i.heightSeed.y;
                    bool mist=_Kind>1.5;
                    float2 wind=float2(i.ground.x,i.ground.y-i.ground.x*.20);
                    if (_GroundField > .5 && _Salt < .5)
                    {
                        // Different scales drift together across open ground. The slow bend
                        // breaks up long parallel stripes without placing local emitters.
                        float2 drift=wind-float2(_MatchSeconds*1.65,0);
                        half gust=SAMPLE_TEXTURE2D(_Density,sampler_Density,drift*.032).r;
                        drift.y+=3.8*(gust-.5);
                        half sand=SAMPLE_TEXTURE2D(_Density,sampler_Density,drift*float2(.075,.19)).r;
                        half opacity=.14*smoothstep(.40,.74,gust)*smoothstep(.26,.76,sand);
                        half3 dust=half3(.50,.43,.35)*lerp(.42,1,saturate(_MainLightColor.rgb));
                        return half4(dust,opacity*i.fade*i.heightSeed.x);
                    }
                    float2 flow=wind-float2(_MatchSeconds*(mist?.48:2.4),0);
                    float2 uv=flow*(mist?float2(.028,.057):float2(.023,.12));
                    uv+=float2(layer*.083,layer*.054);
                    half broad=SAMPLE_TEXTURE2D(_Density,sampler_Density,uv).r;
                    half detail=SAMPLE_TEXTURE2D(_Density,sampler_Density,uv*2.35+float2(-_MatchSeconds*.014,.37)).r;
                    half density=smoothstep(.22,.80,.72*broad+.28*detail);
                    if (_GroundField > .5)
                    {
                        half3 tint=mist?half3(.52,.65,.71):lerp(half3(.85,.64,.38),half3(.98,.94,.85),_Salt);
                        return half4(tint,.38*i.fade*i.heightSeed.x*density*(1-.65*layer));
                    }
                    half weight=mist?lerp(.13,1,i.heightSeed.x):.68+.26*i.heightSeed.x;
                    half alpha=(mist?.085:.13)*i.fade*weight*density*(1-.65*layer);
                    return half4(mist?half3(.66,.73,.77):half3(.31,.28,.255),alpha);
                }
                if (_Kind<.5)
                {
                    half taper=saturate(1-abs(i.uv.x))*(1-.72*abs(i.uv.y));
                    return half4(.68,.78,.84,.62*i.fade*taper);
                }
                float2 ground=i.ground;
                if (_Kind<1.5)
                {
                    float2 flow=float2(ground.x,ground.y-ground.x*.24);
                    float2 uv=flow*float2(.095,.29)-float2(_MatchSeconds*.25,0);
                    half billow=SAMPLE_TEXTURE2D(_Density,sampler_Density,uv).r;
                    half strands=SAMPLE_TEXTURE2D(_Density,sampler_Density,uv*float2(1.6,2.7)+float2(-_MatchSeconds*.12,.38)).r;
                    half edge=saturate(1-dot(i.uv,i.uv));
                    half dust=smoothstep(.29,.73,billow*.72+strands*.28);
                    half3 tint=lerp(half3(.85,.64,.38),half3(.98,.94,.85),_Salt);
                    return half4(tint, .54*i.fade*edge*dust);
                }
                half radial=saturate(1-dot(i.uv,i.uv));
                float h=i.heightSeed.x;
                float seed=i.heightSeed.y;
                float2 drift=float2(_MatchSeconds*.024,-_MatchSeconds*.011);
                float2 coarse=ground*float2(.078,.098)+float2(h*.26,seed*.48)-drift;
                half bank=SAMPLE_TEXTURE2D(_Density,sampler_Density,coarse).r;
                half curl=SAMPLE_TEXTURE2D(_Density,sampler_Density,ground*.17+float2(h*.51,h*.24)+drift*.41).r;
                half density=smoothstep(.24,.72,bank*.74+curl*.26);
                half3 tint=lerp(half3(.39,.49,.55),half3(.73,.81,.83),saturate(h*.54+.57));
                // On bright salt, a cool underside gives the shallow bank a visible edge.
                if (_Salt > .5)
                {
                    tint=lerp(half3(.20,.32,.40),half3(.84,.91,.94),smoothstep(-.20,.70,h));
                    return half4(tint,i.fade*radial*(.055+.36*density));
                }
                return half4(tint,i.fade*radial*(.023+.235*density));
            }
            ENDHLSL
        }
    }
}
