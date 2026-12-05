Shader "Hidden/Spacewars/UnitOcclusion"
{
    Properties { _OutlineColor("Owner", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        // Keep owner RGB exact so the composite can distinguish overlapping teams.
        // The covered range of alpha also stores the surface shade.
        static const half FirstCoveredShade = .92h;
        float4 MaskVertex(float3 positionOS : POSITION) : SV_POSITION
        { return TransformObjectToHClip(positionOS); }
        ENDHLSL
        Pass
        {
            Name "Nearest unit"
            ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma vertex BodyVertex
            #pragma fragment OwnerMask
            float4 _OutlineColor;

            struct BodyVaryings
            {
                float4 positionCS : SV_POSITION;
                half3 normalWS : TEXCOORD0;
            };

            BodyVaryings BodyVertex(float3 positionOS : POSITION, float3 normalOS : NORMAL)
            {
                BodyVaryings output;
                output.positionCS = MaskVertex(positionOS);
                output.normalWS = TransformObjectToWorldNormal(normalOS);
                return output;
            }

            half4 OwnerMask(BodyVaryings input) : SV_Target
            {
                half shade = saturate(dot(normalize(input.normalWS), normalize(half3(-.4h, .8h, -.3h))));
                return half4(_OutlineColor.rgb, lerp(FirstCoveredShade, 1.h, shade));
            }
            ENDHLSL
        }
        Pass
        {
            Name "Visible unit samples"
            ZWrite Off ZTest LEqual ColorMask A
            HLSLPROGRAM
            #pragma vertex MaskVertex
            #pragma fragment Visible
            half4 Visible() : SV_Target { return half4(0,0,0,.25); }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZTest Always ZWrite Off ColorMask RGB Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Composite
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            half4 Composite(Varyings input) : SV_Target
            {
                int2 size = int2(_BlitTexture_TexelSize.zw);
                int2 p = clamp(int2(input.texcoord * size), 0, size - 1);
                half4 c = LOAD_TEXTURE2D_X(_BlitTexture, p);
                if (c.a < 0.9) discard;
                const int2 neighbors[4] = {int2(-1,0), int2(1,0), int2(0,-1), int2(0,1)};
                const int outlineWidth = 2;
                [unroll] for (int radius = 1; radius <= outlineWidth; radius++)
                {
                    [unroll] for (int i = 0; i < 4; i++)
                    {
                        half4 other = LOAD_TEXTURE2D_X(_BlitTexture, clamp(p + neighbors[i] * radius, 0, size - 1));
                        if (other.a < 0.1 || any(abs(other.rgb - c.rgb) > 0.01)) return half4(c.rgb, 1);
                    }
                }
                const half bodyOpacity = .35h;
                half shade = saturate((c.a - FirstCoveredShade) / (1.h - FirstCoveredShade));
                return half4(c.rgb * lerp(.55h, 1.h, shade), bodyOpacity);
            }
            ENDHLSL
        }
    }
}
