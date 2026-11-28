Shader "Spacewars/FoundryAsh"
{
    Properties { _FogMask("Visibility", 2D) = "black" {} }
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
            float _Extent, _MatchSeconds, _Kind, _Strength, _WindStrength, _RainDetail, _FlakeRadius;
            float4 _Center;
            struct A { float3 anchor:POSITION; float2 data:TEXCOORD0; float4 variation:TEXCOORD1; };
            struct V { float4 position:SV_POSITION; float2 uv:TEXCOORD0; float2 fog:TEXCOORD1; float2 shadeAlpha:TEXCOORD2; };
            V vert(A input)
            {
                V o;
                float seed = input.data.y;
                float3 p = input.anchor;
                float phase = seed * 6.283 + _MatchSeconds * (.56 + seed * .72);
                float2 corner = float2(input.data.x == 0 || input.data.x == 3 ? -1 : 1, input.data.x < 2 ? -1 : 1);
                float opacity = _Strength;
                if (_Kind < .5)
                {
                    // World-anchored repeating field covering each spectator or seat camera.
                    float span = max(44, _Center.z * max(1.55, _Center.w) * 2.45);
                    float fall = frac(p.y - _MatchSeconds * (.038 + seed * .039));
                    float2 drift = float2((1-fall) * (3 + 6 * _WindStrength) + sin(phase) * .63, cos(phase * .72) * .5);
                    p.xz = _Center.xy + (frac(p.xz + (drift - _Center.xy) / span + .5) - .5) * span;
                    p.y = fall * 30;
                    opacity *= smoothstep(0,.10,fall) * smoothstep(0,.10,1-fall) * lerp(1,_RainDetail,input.variation.w);
                }
                else
                {
                    float rise = frac(seed + _MatchSeconds * (.13 + input.variation.x * .09));
                    p.x += rise * (4 + 11 * input.variation.y);
                    p.z += rise * 2.6 + .45 * sin(phase);
                    p.y += .25 + sin(rise * 3.14159) * (1.5 + 3 * input.variation.z);
                    opacity *= sin(3.14159 * rise);
                }
                float radius = clamp(_Center.z * _FlakeRadius,.065,.37) * (.55 + 1.15 * seed);
                float2 flake = corner * float2(.27 + .73 * abs(cos(phase)), .66 + .37 * frac(seed * 39.6));
                float sn, cs; sincos(phase * .78, sn, cs);
                flake = float2(cs * flake.x - sn * flake.y, sn * flake.x + cs * flake.y);
                o.fog = (p.xz + _Extent) / (2 * _Extent);
                p += radius * (UNITY_MATRIX_V[0].xyz * flake.x + UNITY_MATRIX_V[1].xyz * flake.y);
                o.position = TransformWorldToHClip(p);
                o.uv = corner;
                float grain = frac(seed * 17.93);
                float tone = grain < .56 ? lerp(.012,.075,grain / .56) : lerp(.19,.52,(grain - .56) / .44);
                o.shadeAlpha = float2(tone * (.83 + .17 * cos(phase)), opacity);
                return o;
            }
            half4 frag(V i):SV_Target
            {
                clip(min(min(i.fog.x,i.fog.y),min(1-i.fog.x,1-i.fog.y)));
                clip(.02 - SAMPLE_TEXTURE2D(_FogMask,sampler_FogMask,i.fog).r);
                // Flat torn faces, opposed light and dark flakes, no streak or sparkle.
                float foldedEdge = abs(i.uv.x + .32 * i.uv.y) + .46 * abs(i.uv.y - .15);
                float tornCorner = .61 * i.uv.x - .85 * i.uv.y + .27;
                float edge = 1 - max(foldedEdge, tornCorner);
                half coverage = saturate(edge / max(fwidth(edge), .04) + .5);
                half3 tint = i.shadeAlpha.x * half3(1,.94,.85);
                return half4(tint, .86 * coverage * i.shadeAlpha.y);
            }
            ENDHLSL
        }
    }
}
