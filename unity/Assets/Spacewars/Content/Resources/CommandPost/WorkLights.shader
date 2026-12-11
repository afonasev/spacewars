Shader "Hidden/Spacewars/MenuWorkLights"
{
    Properties { _MainTex ("Source", 2D) = "white" {} }
    SubShader
    {
        // The illustration provides two receivers: sloping front armour and the ground.
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment lightField
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Lens[2], _Aim[2];
            float4 _Cone; // inverse range squared, outer cosine, inverse cone width, intensity
            float lightAt(float3 surface, float3 normal, int side)
            {
                float3 toLight = _Lens[side].xyz - surface;
                float squared = max(dot(toLight, toLight), .025);
                float3 direction = toLight * rsqrt(squared);
                float fade = saturate(1 - pow(squared * _Cone.x, 2));
                float cone = saturate((dot(-direction, _Aim[side].xyz) - _Cone.y) * _Cone.z);
                return _Cone.w * fade * fade * cone * cone * saturate(dot(normal, direction)) / squared;
            }
            half4 lightField(v2f_img input) : SV_Target
            {
                float2 pixel = float2(885,380) + float2(input.uv.x, 1-input.uv.y) * float2(700,360);
                float x = (pixel.x - 1277.5) / 84;
                float v = saturate((pixel.y - 442) / 176);
                float facade = tex2D(_MainTex, input.uv).r;
                float3 wall = float3(x, 2.094 * (1-v), .69*v);
                float3 ground = float3(x, 0, .69 + (pixel.y-618)/32);
                float wallLight = lightAt(wall, float3(0,.35,.937),0) + lightAt(wall,float3(0,.35,.937),1);
                float floorLight = lightAt(ground,float3(0,1,0),0) + lightAt(ground,float3(0,1,0),1);
                float exposure = lerp(.10 * floorLight * smoothstep(0,.6,ground.z), .055 * wallLight * v, facade);
                float edge = saturate(min(min(input.uv.x, 1-input.uv.x)*36, min(input.uv.y,1-input.uv.y)*20));
                half coverage = edge * (1 - exp(-exposure));
                return half4(half3(1,.89,.73) * coverage, coverage);
            }
            ENDHLSL
        }
        // Render the HQ's own mesh, including its material UVs, through the menu illustration's camera.
        Pass
        {
            Cull Off ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma vertex headVertex
            #pragma fragment headFragment
            #include "UnityCG.cginc"
            sampler2D _Finish, _Leds;
            float4x4 _MenuProjection;
            struct Varyings { float4 position:SV_POSITION; float2 uv:TEXCOORD0; float3 normal:TEXCOORD1; };
            Varyings headVertex(appdata_base input)
            {
                Varyings o;
                float3 p = mul(unity_ObjectToWorld, input.vertex).xyz;
                float2 pixel = float2(1277.5 + 84*p.x, 618 - 84*p.y + 32*p.z);
                o.position = mul(_MenuProjection, float4(pixel.x-885,380-pixel.y,-12+p.z+.32*p.y,1));
                o.uv=input.texcoord.xy;
                o.normal=UnityObjectToWorldNormal(input.normal);
                return o;
            }
            half4 headFragment(Varyings i) : SV_Target
            {
                half3 finish = tex2D(_Finish,i.uv).rgb;
                half3 leds = tex2D(_Leds,i.uv).rgb;
                half sun = saturate(dot(normalize(i.normal),normalize(float3(-.6,.7,.35))));
                // Cool roof shadows and a warm, low sunset on the painted metal.
                half3 housing = finish * (half3(.24,.31,.43) + half3(.52,.39,.31) * sun);
                half3 lens = saturate(leds) * half3(.42,.33,.23);
                return half4(min(housing + lens, half3(.52,.43,.33)), 1);
            }
            ENDHLSL
        }
        // Filter coverage and colour together before handing straight alpha to UI Toolkit.
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment resolveLayer
            #include "UnityCG.cginc"
            sampler2D _CoverageLayer;
            float4 _FilterOffset;
            half4 resolveLayer(v2f_img input) : SV_Target
            {
                float2 offset = _FilterOffset.xy;
                half4 value = (tex2D(_CoverageLayer, input.uv + offset) +
                               tex2D(_CoverageLayer, input.uv - offset) +
                               tex2D(_CoverageLayer, input.uv + float2(offset.x,-offset.y)) +
                               tex2D(_CoverageLayer, input.uv + float2(-offset.x,offset.y))) * .25;
                return half4(value.rgb / max(value.a, .0001), value.a);
            }
            ENDHLSL
        }
    }
}
