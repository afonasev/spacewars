Shader "Spacewars/NereidaSnow"
{
    Properties { _FogMask("Visibility",2D)="black" {} _Density("Snow density",2D)="gray" {} }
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
            float _Extent, _MatchSeconds, _Kind, _Strength, _RainDetail, _SnowMode;
            float4 _Center;
            struct A { float3 p:POSITION; float2 data:TEXCOORD0; float4 variation:TEXCOORD1; };
            struct V { float4 position:SV_POSITION; float2 ground:TEXCOORD0; float2 uv:TEXCOORD1; float alpha:TEXCOORD2; };
            V vert(A i)
            {
                V o;
                float3 p=i.p;
                o.uv=i.data;
                o.alpha=_Strength;
                if (_Kind<.5)
                {
                    float seed=i.data.y;
                    float storm=step(.5,_SnowMode);
                    float blizzard=step(1.5,_SnowMode);
                    float fall=frac(p.y-_MatchSeconds*(.024+.018*seed)*(1+.85*storm));
                    float gust=.5+.5*sin(_MatchSeconds*.84 + .7*sin(_MatchSeconds*.37));
                    float span=max(48,_Center.z*max(1.6,_Center.w)*2.5);
                    float wave=seed*31+_MatchSeconds*(.55+seed*.5);
                    float2 wind=float2(1,.27);
                    // Integrate the gust speed so airborne flakes never reverse as a gust subsides.
                    float travel=blizzard*(5.2*_MatchSeconds-2.4*cos(_MatchSeconds*.84));
                    p.xz=_Center.xy+(frac(p.xz+(travel*wind-_Center.xy)/span+.5)-.5)*span
                        +float2(sin(wave),cos(wave*.8))*(.48+.38*storm);
                    p.y=fall*34;
                    float2 corner=float2(i.data.x==0||i.data.x==3?-1:1,i.data.x<2?-1:1);
                    float size=clamp(_Center.z*.004,.075,.29)*lerp(.60,1.3,seed);
                    float3 right=UNITY_MATRIX_V[0].xyz, up=UNITY_MATRIX_V[1].xyz;
                    size*=lerp(1,1.35+.85*seed,storm);
                    float2 offset=corner;
                    if (blizzard>.5)
                    {
                        float3 velocity=float3(wind.x*(4+3*gust),-2.5,wind.y*(4+3*gust));
                        float2 axis=float2(dot(right,velocity),dot(up,velocity));
                        axis/=max(.001,length(axis));
                        offset=axis*corner.y*(1.9+gust)+float2(-axis.y,axis.x)*corner.x*.58;
                        o.alpha*=lerp(.30,1,smoothstep(.15,.80,gust));
                    }
                    p+=size*(right*offset.x+up*offset.y);
                    o.uv=corner;
                    o.alpha*=lerp(1,_RainDetail,i.variation.w)*smoothstep(0,.1,fall)*smoothstep(0,.1,1-fall);
                }
                o.position=TransformWorldToHClip(p);
                o.ground=p.xz;
                return o;
            }
            half4 frag(V i):SV_Target
            {
                float2 fog=i.ground/(2*_Extent)+.5;
                clip(min(min(fog.x,fog.y),min(1-fog.x,1-fog.y)));
                clip(.02-SAMPLE_TEXTURE2D(_FogMask,sampler_FogMask,fog).r);
                if (_Kind<.5)
                    return half4(.93,.95,1,i.alpha*(1-smoothstep(.15,1,length(i.uv))));
                float layer=i.uv.y;
                float2 flow=float2(i.ground.x,i.ground.y-i.ground.x*.22)-float2(_MatchSeconds*2.7,0);
                float2 uv=flow*float2(.026,.12)+layer*.07;
                float field=SAMPLE_TEXTURE2D(_Density,sampler_Density,uv).r;
                float strand=SAMPLE_TEXTURE2D(_Density,sampler_Density,uv*float2(1.8,2.4)-float2(_MatchSeconds*.012,0)).r;
                half density=smoothstep(.32,.75,field*.67+strand*.33);
                return half4(.85,.94,1,.34*i.alpha*density*(1-layer*.68));
            }
            ENDHLSL
        }
    }
}
