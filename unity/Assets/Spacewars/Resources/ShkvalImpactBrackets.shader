Shader "Spacewars/ShkvalImpactBrackets"
{
    Properties
    {
        _BaseColor("Shooter color and marker opacity", Color) = (1,1,1,1)
        _ContactProgress("Progress to predicted contact", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float _ContactProgress;
            CBUFFER_END

            struct Varyings { float4 positionCS : SV_POSITION; float2 ground : TEXCOORD0; };
            Varyings Vert(float3 positionOS : POSITION)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(positionOS);
                o.ground = positionOS.xz;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                // Fold the ground plane into four identical inward-facing brackets.
                float2 p = abs(i.ground);
                float forward = max(p.x, p.y);
                float side = min(p.x, p.y);
                float pixel = max(length(fwidth(i.ground)) * 0.7, 0.0001);
                float stroke = max(0.018, pixel * 0.85);
                float arc = max(abs(length(p) - (1.0 - 2.5 * stroke)) - stroke, side - 0.26);

                float closure = smoothstep(0.4, 1.0, _ContactProgress);
                float base = lerp(1.0 - 3.2 * stroke, 0.16, closure);
                float depth = max(0.115, stroke * 2.2);
                float fromTip = forward - (base - depth);
                float tooth = max(forward - base, (side - fromTip * 0.65) * 0.84);
                float distance = min(arc, tooth);
                float ink = 1.0 - smoothstep(-0.5 * pixel, 0.5 * pixel, distance);
                float outline = 1.0 - smoothstep(-0.5 * pixel, 0.5 * pixel, distance - max(0.013, pixel));
                // Concentrate the profile's translucent disk ink into narrow strokes.
                float opacity = 1.0 - pow(1.0 - saturate(_BaseColor.a), 7.0);
                float3 accent = lerp(_BaseColor.rgb, 1.0, tooth < arc ? 0.28 : 0.10);
                return half4(lerp(float3(0.012,0.017,0.020), accent, ink), outline * opacity);
            }
            ENDHLSL
        }
    }
}
