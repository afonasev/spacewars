Shader "Spacewars/BattleMarks"
{
 Properties
 {
  _MarkAtlas("Surface damage",2D)="black"{}
  _FogMask("Current vision",2D)="black"{}
  _FreshSeconds("Fresh mark duration (s)",Float)=30
  _OldSeconds("End of fading (s)",Float)=300
  _OldContrast("Old mark contrast",Range(0,1))=.4
 }
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-21" "RenderType"="Transparent" }
  Pass
  {
   Blend SrcAlpha OneMinusSrcAlpha
   ZWrite Off Cull Off Offset -1,-1
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   TEXTURE2D(_MarkAtlas); SAMPLER(sampler_MarkAtlas);
   TEXTURE2D(_FogMask); SAMPLER(sampler_FogMask);
   float _Extent, _MatchTime, _FreshSeconds, _OldSeconds, _OldContrast;
   struct Attributes { float4 position:POSITION; float4 uv:TEXCOORD0; };
   struct Varyings { float4 position:SV_POSITION; float4 uv:TEXCOORD0; float2 world:TEXCOORD1; };
   Varyings vert(Attributes a)
   {
    Varyings o; float3 w=TransformObjectToWorld(a.position.xyz);
    o.position=TransformWorldToHClip(w); o.world=w.xz; o.uv=a.uv; return o;
   }
   half4 frag(Varyings i):SV_Target
   {
    clip(.02-SAMPLE_TEXTURE2D(_FogMask,sampler_FogMask,(i.world+_Extent)/(2*_Extent)).r);
    half4 stamp=SAMPLE_TEXTURE2D(_MarkAtlas,sampler_MarkAtlas,i.uv.xy);
    float age=lerp(1,_OldContrast,smoothstep(_FreshSeconds,_OldSeconds,_MatchTime-i.uv.w));
    stamp.a*=age;
    clip(stamp.a-.008);
    // Warm exposed earth on soft surfaces, neutral mineral chips on hard ground.
    stamp.rgb*=lerp(half3(1,.86,.72),half3(.94,.97,1),i.uv.z);
    return stamp;
   }
   ENDHLSL
  }
 }
}
