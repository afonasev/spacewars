Shader "Spacewars/NereidaDriftIce"
{
 SubShader {
  Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
  Pass {
   Tags { "LightMode"="UniversalForward" }
   Blend SrcAlpha OneMinusSrcAlpha
   ZWrite Off
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
   struct A { float4 pos:POSITION; float3 normal:NORMAL; float4 ice:TEXCOORD0; float2 sizeTone:TEXCOORD1; };
   struct V { float4 pos:SV_POSITION; float4 ice:TEXCOORD0; float2 sizeTone:TEXCOORD1; float3 n:TEXCOORD2; };
   V vert(A a) {
    V v;
    float3 p=TransformObjectToWorld(a.pos.xyz);
    float phase=a.ice.w, t=_Time.y;
    p.xz+=float2(.062*sin(t*.58+phase),.045*cos(t*.71+2*phase));
    if(a.ice.z>=0) p.y+=.028*sin(t*1.22+phase)+.026*a.ice.x*sin(t*.94+phase);
    v.pos=TransformWorldToHClip(p); v.ice=a.ice; v.sizeTone=a.sizeTone;
    v.n=TransformObjectToWorldNormal(a.normal); return v;
   }
   half4 frag(V v):SV_Target {
    float2 local=v.ice.xy;
    float radius=v.sizeTone.x, tone=v.sizeTone.y, phase=v.ice.w;
    Light sun=GetMainLight();
    if(v.ice.z<0) {
     float2 ellipse=local*float2(.88,1.12);
     float d=length(ellipse);
     float2 dir=ellipse/max(d,.001);
     float reach=.54+radius*2.08;
     float fade=smoothstep(radius*.54,radius*.98+.07,d)*(1-smoothstep(radius*.94,reach,d));
     float t=_Time.y;
     float wave=(d-radius*.52)/(.36+radius*.24)-t*(.53+.10*tone)+phase+.13*dir.x*dir.y;
     wave+=.12*sin(dot(local,float2(2.4,-1.7))+phase+t*.32);
     float lobes=.5+.5*dot(dir,float2(cos(phase+.19*t),sin(phase+.19*t)));
     float wind=.5+.5*sin(5.1*dir.y+2.7*dir.x+phase+t*.26);
     float arc=smoothstep(.33,.86,.54*lobes+.46*wind);
     float aa=min(.24,fwidth(wave)*.62);
     float crest=1-smoothstep(.036,.105+aa,abs(frac(wave)-.5));
     float trough=1-smoothstep(.06,.17+aa,abs(frac(wave-.18)-.5));
     float alpha=fade*arc*(crest*.145+trough*.075);
     float3 glint=float3(.22,.38,.43)*(.65+.35*sun.color);
     return half4(lerp(float3(.003,.018,.028),glint,crest),alpha);
    }
    float3 n=normalize(v.n);
    float lid=smoothstep(.22,.89,v.ice.z);
    float2 q=local/max(radius,.01);
    float band=sin(dot(q,float2(8.9,14.4))+phase+1.6*sin(q.x*4.2));
    float frost=smoothstep(-.55,.72,band)*(.15+.18*tone);
    float3 edge=lerp(float3(.045,.15,.19),float3(.115,.27,.32),tone);
    float3 top=lerp(float3(.104,.202,.247),float3(.32,.435,.46),tone);
    float3 ice=lerp(edge,top+float3(.065,.067,.059)*frost,lid);
    // A fractured lamination is visible across only some of the broader lids.
    float split=q.x*.36+q.y+tone*.40-.16+abs(q.x+.12)*.30;
    float seam=(1-smoothstep(.016,.040+fwidth(split),abs(split)))*smoothstep(.44,.67,radius);
    ice*=1-.20*seam*lid*smoothstep(.16,.76,tone);
    float3 light=max(.20,SampleSH(n))+sun.color*(.21+.68*saturate(dot(n,sun.direction)));
    return half4(ice*light,.91+.08*lid);
   }
   ENDHLSL
  }
 }
}
