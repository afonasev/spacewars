Shader "Spacewars/ProtectiveMatrix"
{
    Properties { [HideInInspector] _Cull("Cull",Float)=1 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+10" "RenderType"="Transparent" }
        Pass
        {
            Cull [_Cull]
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ MATRIX_CONTACT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float3 _MatrixCenter;
            float _MatrixPhase, _MatrixContactAge;
            struct Varyings { float4 clipPos:SV_POSITION; float2 plane:TEXCOORD0; };
            Varyings Vert(float3 pos:POSITION,float2 uv:TEXCOORD0)
            {
                Varyings o;
                float3 world=TransformObjectToWorld(pos);
                o.clipPos=TransformWorldToHClip(world);
                #ifdef MATRIX_CONTACT
                    o.plane=uv*2-1;
                #else
                    // Expand only in screen space; the original hull depth masks the interior.
                    float2 delta=mul((float3x3)UNITY_MATRIX_V,world-_MatrixCenter).xy;
                    o.plane=delta;
                    float4 centerClip=TransformWorldToHClip(_MatrixCenter);
                    float2 pixels=(o.clipPos.xy/o.clipPos.w-centerClip.xy/centerClip.w)*_ScreenParams.xy;
                    float2 radial=pixels*rsqrt(max(dot(pixels,pixels),1e-8));
                    o.clipPos.xy+=radial*(2.8/_ScreenParams.xy)*o.clipPos.w;
                #endif
                return o;
            }

            float Facet(float2 p,float delay)
            {
                float age=_MatrixContactAge-delay;
                float strength=smoothstep(0,.035,age)*(1-smoothstep(.12,.38,age));
                float2 q=abs(p);
                float edge=max(q.y,dot(q,float2(.8660254,.5)))-.245;
                float aa=clamp(fwidth(edge),.012,.12);
                return strength*(1-smoothstep(.016,.038+aa,abs(edge)));
            }
            half4 Frag(Varyings i):SV_Target
            {
                #ifdef MATRIX_CONTACT
                    float edge=Facet(i.plane,0);
                    [unroll] for(int j=0;j<6;j++)
                    {
                        float angle=(j+.5)*1.04719755;
                        float2 center=.50*float2(cos(angle),sin(angle));
                        edge=max(edge,Facet(i.plane-center,.04));
                    }
                    return half4(.40,.92,1,edge*.94);
                #else
                    float2 radial=i.plane*rsqrt(max(dot(i.plane,i.plane),1e-8));
                    float sweep=dot(radial,float2(cos(_MatrixPhase),sin(_MatrixPhase)));
                    float glint=pow(saturate(sweep),9)+.36*pow(saturate(-sweep),14);
                    return half4(lerp(float3(.04,.44,.55),float3(.56,.96,1),glint),.24+.72*glint);
                #endif
            }
            ENDHLSL
        }
    }
}
