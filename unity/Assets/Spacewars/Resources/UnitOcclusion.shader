Shader "Hidden/Spacewars/UnitOcclusion"
{
    Properties { _OutlineColor("Owner", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        float4 MaskVertex(float3 positionOS : POSITION) : SV_POSITION
        { return TransformObjectToHClip(positionOS); }
        ENDHLSL
        Pass
        {
            Name "Nearest unit"
            ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma vertex MaskVertex
            #pragma fragment OwnerMask
            float4 _OutlineColor;
            half4 OwnerMask() : SV_Target { return half4(_OutlineColor.rgb, 1); }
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
            Cull Off ZTest Always ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Edge
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            half4 Edge(Varyings input) : SV_Target
            {
                int2 size = int2(_BlitTexture_TexelSize.zw);
                int2 p = clamp(int2(input.texcoord * size), 0, size - 1);
                half4 c = LOAD_TEXTURE2D_X(_BlitTexture, p);
                if (c.a < 0.9) discard;
                const int2 neighbors[4] = {int2(-1,0), int2(1,0), int2(0,-1), int2(0,1)};
                for (int i = 0; i < 4; i++)
                {
                    half4 other = LOAD_TEXTURE2D_X(_BlitTexture, clamp(p + neighbors[i], 0, size-1));
                    if (other.a < 0.1 || any(abs(other.rgb-c.rgb) > 0.01)) return half4(c.rgb,1);
                }
                discard;
                return 0;
            }
            ENDHLSL
        }
    }
}
