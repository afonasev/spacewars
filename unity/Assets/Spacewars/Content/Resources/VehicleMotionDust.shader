Shader "Spacewars/VehicleMotionDust"
{
    Properties { _FogMask("Visibility", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_FogMask); SAMPLER(sampler_FogMask);
            float _Extent;
            struct Attributes { float4 position:POSITION; half4 color:COLOR; float2 uv:TEXCOORD0; };
            struct Varyings { float4 position:SV_POSITION; half4 color:COLOR; float2 uv:TEXCOORD0; float2 fogUV:TEXCOORD1; };
            Varyings vert(Attributes input)
            {
                Varyings o;
                float3 w = TransformObjectToWorld(input.position.xyz);
                o.position = TransformWorldToHClip(w);
                o.fogUV = (w.xz + _Extent) / (2 * _Extent);
                o.color = input.color;
                o.uv = input.uv * 2 - 1;
                return o;
            }
            half4 frag(Varyings i):SV_Target
            {
                clip(.02 - SAMPLE_TEXTURE2D(_FogMask, sampler_FogMask, i.fogUV).r);
                float2 p = i.uv;
                // A shared ground-space variation continues across overlapping wisps.
                // Keep the outside of every quad transparent even on a diagonal turn.
                float2 ground = (i.fogUV * 2 - 1) * _Extent;
                float ripple = sin(dot(ground, float2(2.7, 3.1))) * cos(dot(ground, float2(-4.3, 1.9)));
                p.y += .14 * ripple * (1 - p.y*p.y);
                half falloff = saturate(1 - dot(p,p));
                half density = falloff * falloff * (.81 + .19 * ripple);
                return half4(i.color.rgb, i.color.a * density);
            }
            ENDHLSL
        }
    }
}
