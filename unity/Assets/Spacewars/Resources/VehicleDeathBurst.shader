Shader "Spacewars/VehicleDeathBurst"
{
    Properties
    {
        _Phase ("Phase", Float) = 0
        _Seed ("Variation", Float) = 1
        _Strength ("Intensity tier", Float) = 1
        _Radius ("Hull radius", Float) = 1
        _Ground ("Ground dust", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+1" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _Phase, _Seed, _Strength, _Radius, _Ground;
            CBUFFER_END
            struct Vertex { float3 corner : POSITION; float2 particle : TEXCOORD0; };
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float id : TEXCOORD1; };
            float Hash(float n) { return frac(sin(n * 13.13 + _Seed * .19) * 43758.5); }

            float Noise(float2 p)
            {
                float2 cell = floor(p), f = frac(p);
                f = f*f*(3-2*f);
                float index = dot(cell,float2(17,59));
                return lerp(lerp(Hash(index),Hash(index+17),f.x),
                            lerp(Hash(index+59),Hash(index+76),f.x),f.y);
            }

            Varyings Vert(Vertex input)
            {
                Varyings output;
                float t = saturate(_Phase), id = input.particle.x;
                float3 right = UNITY_MATRIX_I_V._m00_m10_m20, up = UNITY_MATRIX_I_V._m01_m11_m21;
                float3 center = TransformObjectToWorld(float3(0,0,0));
                float spin = Hash(1) * 2 * PI;
                float3 side = float3(cos(spin), 0, sin(spin));
                float2 corner = input.corner.xy;
                float2 size;
                if (id < 3)
                {
                    float lift = (.10 + t * .24) * id;
                    float spread = (id - .6) * (.10 + t * .29);
                    center += (side * spread + float3(0,lift,0)) * _Radius;
                    float expansion = .18 + .82 * smoothstep(0,.35,t);
                    float envelope = expansion * (1 - smoothstep(.44,.84,t));
                    size = float2(.48,.57) * (.76 + .22 * _Strength) * envelope * (1 - id * .12);
                    if (_Strength > .5 && _Strength < 1.5)
                    {
                        center += side * t * _Radius * .67;
                        float2 axis = float2(dot(side,right),dot(side,up)+.18);
                        axis *= rsqrt(max(.001,dot(axis,axis)));
                        corner = axis*corner.x*1.38 + float2(-axis.y,axis.x)*corner.y*.66;
                    }
                    if (_Strength < .5) size *= id < .5 ? .32 : 0;
                    if (_Strength < 1.5 && id > 1.5) size = 0;
                }
                else if (id < 10)
                {
                    float a = spin + Hash(id + 7) * 2 * PI;
                    float3 velocity = float3(cos(a), .32 + Hash(id + 21) * .66, sin(a));
                    float travel = (.12 + t * (1.45 - .45*t)) * (.55 + .50 * Hash(id + 4));
                    center += (velocity * travel - float3(0,t*t*.37,0)) * _Radius;
                    float2 axis = float2(dot(velocity,right), dot(velocity,up));
                    axis *= rsqrt(max(.0001,dot(axis,axis)));
                    float2 perpendicular = float2(-axis.y,axis.x);
                    corner = axis * corner.x * (.075 + .09*t) + perpendicular * corner.y * .022;
                    size = (1 - .55*t) * (.85 + .15 * _Strength);
                    if (_Strength < .5 && id > 7) size = 0;
                }
                else
                {
                    center += (side*.2 - float3(0,.50,0)) * _Radius;
                    size = float2(.72,.20) * smoothstep(.23,.77,t) * _Ground * step(1.5,_Strength);
                }
                float3 world = center + _Radius * (right * corner.x * size.x + up * corner.y * size.y);
                output.position = TransformWorldToHClip(world);
                output.uv = input.corner.xy;
                output.id = id;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.uv;
                float t = _Phase, id = input.id;
                float r = length(p);
                if (id < 3)
                {
                    float angle = atan2(p.y,p.x);
                    float2 field = p*2.7 + float2(id*5.2+t*1.8, -t*2.5);
                    float roll = Noise(field) * .68 + Noise(field*2.3) * .32;
                    float edge = .69 + (roll-.4)*.50 + .075*sin(3*angle + _Seed + t*7);
                    float body = 1 - smoothstep(edge-.20,edge+.07,r);
                    float heat = saturate(.86-r*.78+(roll-.45)*1.45-.34*t);
                    float3 ember = lerp(float3(.21,.036,.014),float3(.98,.19,.021),smoothstep(.10,.62,heat));
                    float3 color = lerp(ember,float3(1,.87,.49),smoothstep(.47,.94,heat));
                    return half4(color,body * (1-smoothstep(.47,.83,t)) * .96);
                }
                if (id < 10)
                    return half4(1,.46 + .25*(1-t),.07, (1-smoothstep(.35,1,r))*(1-smoothstep(.40,1,t)));
                return half4(.40,.32,.24,(1-smoothstep(.20,1,r))*.23*(1-smoothstep(.60,1,t)));
            }
            ENDHLSL
        }
    }
}
