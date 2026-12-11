Shader "Spacewars/Experimental Printer Deposition"
{
    Properties {
        _BaseColor("Paint", Color) = (.2,.4,.5,1)
        _BaseMap("Surface", 2D) = "white" {}
        _Slices("Sections", 2D) = "white" {}
        _Cap("Section offset", Float) = -2
    }
    SubShader {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass {
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            sampler2D _BaseMap, _Slices;
            float4 _BaseColor, _BoxMin, _BoxSize, _Print, _Head;
            float4x4 _ToBed;
            float _Cap;
            struct Input { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct Output { float4 vertex : SV_POSITION; float3 bed : TEXCOORD0; float3 n : TEXCOORD1; float2 uv : TEXCOORD2; };
            Output vert(Input i) {
                Output o;
                float3 world = TransformObjectToWorld(i.vertex.xyz);
                o.vertex = TransformWorldToHClip(world);
                o.bed = mul(_ToBed,float4(world,1)).xyz;
                o.n = TransformObjectToWorldNormal(i.normal);
                o.uv = i.uv;
                return o;
            }
            half4 frag(Output i) : SV_Target {
                float3 q = (i.bed-_BoxMin.xyz)/_BoxSize.xyz;
                float row = min(_Print.w-1, floor(saturate(q.z)*_Print.w));
                float rowDelta = _Print.z-row;
                if (fmod(_Print.x,2)>.5) rowDelta = -rowDelta;
                bool deposited = rowDelta>.5 || (abs(rowDelta)<.5 && (q.x-_Head.x)*_Head.y<=0);
                float layer = _Print.x + (deposited ? 1 : 0);
                float top = layer/_Print.y;
                float3 color = _BaseColor.rgb*tex2D(_BaseMap,i.uv).rgb;
                if (_Cap > -1.5) {
                    float slice = _Print.x+_Cap;
                    clip(slice+.1);
                    clip(.25-abs(slice+1-layer));
                    float2 uv = float2(saturate(q.x),(slice+clamp(q.z,.001,.999))/_Print.y);
                    clip(tex2D(_Slices,uv).r-.5);
                    float hatch = smoothstep(.16,.27,abs(frac(q.z*56+q.x*.23)-.5));
                    color = lerp(float3(.12,.17,.19),float3(.28,.35,.37),hatch);
                } else {
                    clip(top-q.y);
                    float band = abs(frac(q.y*_Print.y)-.5);
                    color *= 1-.17*smoothstep(.35,.5,band);
                }
                Light sun = GetMainLight();
                float shade = saturate(dot(normalize(i.n),sun.direction));
                float atTop = saturate(1-abs(q.y-top)*_Print.y*2.7);
                float nozzle = exp(-10*length(i.bed.xz-_Head.zw));
                float wake = exp(-4*abs(q.x-_Head.x))*exp(-5*abs(q.z-(_Head.w-_BoxMin.z)/_BoxSize.z));
                float rim = _Cap < -1.5 ? .47*deposited : .12;
                float hot = atTop*(1.9*nozzle + wake*.7 + rim);
                return half4(color*(.55+.70*shade)+float3(1,.25,.026)*hot,1);
            }
            ENDHLSL
        }
    }
}
