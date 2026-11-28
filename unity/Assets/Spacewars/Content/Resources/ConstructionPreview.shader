Shader "Spacewars/ConstructionPreview" {
 Properties { _Tint("Player colour", Color)=(0.25,0.8,1,0.43)
 _FogMask("Team fog",2D)="black" {}
 _FogBounds("Map half bounds",Vector)=(32,32,0,0)
 _FogColor("Fog tint",Color)=(0,0,0,1)
 _Tone("Surface tone",Float)=1
 _Coverage("Screen coverage",Float)=.76
 }
 SubShader { Tags { "Queue"="Transparent" "RenderType"="Transparent" }
 Pass {
   Blend SrcAlpha OneMinusSrcAlpha
   ZWrite On
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma multi_compile_local _ _GROUND_FOOTPRINT
   #include "UnityCG.cginc"
   sampler2D _FogMask; float4 _FogBounds,_FogColor;
   float4 _Tint; float _Tone, _Coverage;
   struct Output {float4 position:SV_POSITION; float3 normal:TEXCOORD0;float2 fogUV:TEXCOORD1;};
   Output vert(appdata_base v) {Output o;o.position=UnityObjectToClipPos(v.vertex);o.normal=UnityObjectToWorldNormal(v.normal);o.fogUV=mul(unity_ObjectToWorld,v.vertex).xz/(2*_FogBounds.xy)+.5;return o;}
   half4 frag(Output i):SV_Target {
      // Shared screen coverage keeps layered machinery translucent even at grazing angles.
      uint2 pixel=uint2(i.position.xy)&3;
      const float threshold[16]={0,8,2,10,12,4,14,6,3,11,1,9,15,7,13,5};
      clip(_Coverage-(threshold[pixel.y*4+pixel.x]+.5)/16);
      half light=saturate(dot(normalize(i.normal),normalize(float3(-.35,.85,-.42))));
      half3 lit=_Tint.rgb*_Tone*(.37+.84*light)+.035;
      #ifdef _GROUND_FOOTPRINT
      half fog=tex2D(_FogMask,i.fogUV).r;
      half grey=dot(lit,half3(.2126,.7152,.0722));
      lit=lerp(lerp(lit,grey.xxx,fog),_FogColor.rgb,fog);
      #endif
      return half4(lit,_Tint.a);
   }
   ENDHLSL
 } } }
