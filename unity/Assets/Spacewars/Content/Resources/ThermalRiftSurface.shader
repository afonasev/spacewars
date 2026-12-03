Shader "Spacewars/ThermalRiftSurface"
{
    Properties
    {
        _Stone("Rock",2D)="gray"{} _StoneB("Rock B",2D)="gray"{} _StoneC("Rock C",2D)="gray"{}
        _FogMask("Team fog",2D)="black"{} _FogBounds("Map half extent",Vector)=(100,100,0,0)
        _FogColor("Fog",Color)=(0,0,0,1)
    }
    SubShader
    {
        Tags {"RenderType"="Opaque" "RenderPipeline"="UniversalPipeline"}
        Pass
        {
            Tags {"LightMode"="UniversalForward"}
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_Stone); SAMPLER(sampler_Stone); TEXTURE2D(_StoneB); TEXTURE2D(_StoneC);
            TEXTURE2D(_FogMask); SAMPLER(sampler_FogMask);
            CBUFFER_START(UnityPerMaterial)
            float4 _FogColor, _FogBounds;
            CBUFFER_END
            struct V {float4 pos:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; half4 color:COLOR; float role:TEXCOORD2;};
            V vert(float4 p:POSITION,float3 n:NORMAL,half4 color:COLOR,float2 role:TEXCOORD1)
            {
                V o; o.world=TransformObjectToWorld(p.xyz); o.pos=TransformWorldToHClip(o.world);
                o.normal=TransformObjectToWorldNormal(n); o.color=color; o.role=role.x; return o;
            }
            half4 frag(V i):SV_Target
            {
                float3 n=normalize(i.normal), ax=abs(n);
                float2 uv=ax.y>=max(ax.x,ax.z)?i.world.xz:ax.x>ax.z?i.world.zy:i.world.xy;
                float blend=SAMPLE_TEXTURE2D(_Stone,sampler_Stone,i.world.xz*.011).r;
                float2 detail=uv*.19;
                float a=SAMPLE_TEXTURE2D(_Stone,sampler_Stone,detail).r;
                float b=SAMPLE_TEXTURE2D(_StoneB,sampler_Stone,detail).r;
                float c=SAMPLE_TEXTURE2D(_StoneC,sampler_Stone,detail).r;
                float grain=lerp(lerp(a,b,smoothstep(.10,.125,blend)),c,smoothstep(.17,.195,blend));
                if(i.role>4.5)
                {
                    float rise=saturate((i.world.y-2.2)/5.5);
                    float cloud=SAMPLE_TEXTURE2D(_StoneB,sampler_Stone,float2(i.world.x*.24,i.world.y*.25-_Time.y*.29)).r;
                    float coverage=saturate((.27+cloud*1.4)*(1-rise)*smoothstep(0,.12,rise));
                    float screenNoise=frac(52.9829189*frac(dot(floor(i.pos.xy),float2(.06711056,.00583715))));
                    clip(coverage-screenNoise);
                }
                float3 color=SRGBToLinear(i.color.rgb);
                if(i.role<.5 && n.y<.55)
                {
                    float band=sin(i.world.y*2.7+uv.x*.15+grain*5);
                    float ice=smoothstep(.15,.43,blend+grain*.36)*smoothstep(-16,4,i.world.y);
                    color=lerp(float3(.095,.12,.15),float3(.24,.57,.67),ice)*(.82+.16*band+grain);
                }
                else if(i.role<.5)
                {
                    float drift=sin(uv.y*1.45+uv.x*.21+blend*18);
                    // Interpolate the height tint continuously through the ramp and dust the windswept stone.
                    if(ax.y>.94 && i.world.y>=0 && i.world.y<=9.01)
                        color=lerp(float3(.45,.55,.68),float3(.78,.83,.88),smoothstep(0,9,i.world.y));
                    float wind=SAMPLE_TEXTURE2D(_StoneC,sampler_Stone,uv*float2(.037,.017)+float2(.31,.2)).r;
                    float scour=smoothstep(.15,.32,wind+grain*.16)*(.40+.30*smoothstep(18,35,abs(i.world.x)));
                    color=lerp(color,color*float3(.51,.58,.67),scour);
                    color*=.93+.18*grain+.055*drift;
                    // Thawed iron-rich ground around the turbine foundations.
                    float pool=1-smoothstep(.62,1.06,length((i.world.xz-float2(-34,-80))/float2(18,12))+grain*.28);
                    color=lerp(color,float3(.36,.19,.075)*(1+grain),pool*.88);
                }
                else color*=.9+.32*grain;
                Light sun=GetMainLight(TransformWorldToShadowCoord(i.world));
                float3 lit=color*(float3(.57,.64,.76)+.65*saturate(dot(n,sun.direction))*sun.color*sun.shadowAttenuation);
                if(i.role>2.5&&i.role<3.5)lit+=color*.6;
                if(i.role>3.5)lit=color*(.79+blend*.38+grain*.1);
                float fog=SAMPLE_TEXTURE2D(_FogMask,sampler_FogMask,i.world.xz/(2*_FogBounds.xy)+.5).r;
                return half4(lerp(lit,_FogColor.rgb,fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
}
