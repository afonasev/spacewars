Shader "Spacewars/NereidaSurface"
{
 Properties {
  _BaseColor("Tint",Color)=(1,1,1,1)
  _DetailTex("Albedo",2D)="gray" {} _DetailTexB("Sibling B",2D)="gray" {} _DetailTexC("Sibling C",2D)="gray" {}
  _DetailVariantGain("Calibrated gain and mean",Vector)=(1,1,1,.2)
  _DetailSettings("Tile region transition contrast",Vector)=(7,24,.06,.45)
  _SnowSettings("Snow scale coverage strata spacing contrast",Vector)=(27,.35,.8,.25)
  _SnowFinish("Linear snow value and drift feather",Vector)=(.32,2,0,0)
  _DriftCount("Authored drift boundary count",Float)=0
  _NormalSlope("Finite normal slope",Float)=.15
  _CoastDistance("Distance to shore",2D)="white" {}
  _LandingCount("Deck ends touching this surface",Float)=0
  _PierLayout("Pier axis, inner and outer bays, layout scale",Vector)=(26.6,32.2,52.4,1)
  _RampSpan("Deck center XZ and half extents",Vector)=(0,0,1,1)
  _CoastProjection("Shore scale, distance range, depth",Vector)=(0,12,4,0)
  _Role("Ice, snow, rock, steel, water, drift, ramp",Float)=0
 }
 SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
 Pass {
  Tags {"LightMode"="UniversalForward"}
  HLSLPROGRAM
  #pragma vertex vert
  #pragma fragment frag
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ SPACEWARS_ENHANCED_SURFACES
  #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
  #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "FrontierMaterialLighting.hlsl"
 #include "MapDetailProjection.hlsl"
  TEXTURE2D(_DetailTex);TEXTURE2D(_DetailTexB);TEXTURE2D(_DetailTexC);SAMPLER(sampler_DetailTex);
  TEXTURE2D(_CoastDistance); SAMPLER(sampler_CoastDistance);
  CBUFFER_START(UnityPerMaterial)
  float4 _CoastProjection,_RampSpan,_PierLayout;
  float4 _DeckLandings[8]; float _LandingCount;
  float4 _BaseColor,_DetailVariantGain,_DetailSettings,_SnowSettings,_SnowFinish;
  float4 _DriftPoints[16];float _DriftCount;
  float _NormalSlope,_Role;
  CBUFFER_END
  struct A {float4 positionOS:POSITION;float3 normalOS:NORMAL;float4 shore:TEXCOORD0;};
  struct V {float4 positionCS:SV_POSITION;float3 p:TEXCOORD0;float3 n:TEXCOORD1;float4 shore:TEXCOORD2;};
  V vert(A a) {V v;v.shore=a.shore;v.p=TransformObjectToWorld(a.positionOS.xyz);v.positionCS=TransformWorldToHClip(v.p);v.n=TransformObjectToWorldNormal(a.normalOS);return v;}
  // Same continuous sibling-region policy and crisp oblique basis as the approved kit.
  float hash(float2 p){return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453);}
  float noise(float2 p){float2 c=floor(p),f=frac(p);f=f*f*(3-2*f);return lerp(lerp(hash(c),hash(c+float2(1,0)),f.x),lerp(hash(c+float2(0,1)),hash(c+1),f.x),f.y);}
  float3 weights(float2 w){float2 p=w/_DetailSettings.y;p+=float2(noise(p*.73+19),noise(p*.81+43))-.5;
   float3 s=float3(noise(p+float2(7,31)),noise(p+float2(53,11)),noise(p+float2(29,71)));float top=max(s.x,max(s.y,s.z));float3 a=smoothstep(top-_DetailSettings.z,top,s);return a/max(dot(a,1),.0001);}
  float coastDistance(float2 position) {
   return SAMPLE_TEXTURE2D(_CoastDistance,sampler_CoastDistance,position*_CoastProjection.x+.5).r*_CoastProjection.y;
  }

  float boundaryDistance(float2 position) {
     float distance=10000;
     for(int i=0;i<(int)_DriftCount;i++) {float2 a=_DriftPoints[i].xy,b=_DriftPoints[(i+1)%(int)_DriftCount].xy;float2 ab=b-a;
      float t=saturate(dot(position-a,ab)/max(dot(ab,ab),.0001));distance=min(distance,length(position-a-ab*t));}
     return distance;
  }

  // All four bridges share the dimensions of the authored pier layout.
  float distanceToPier(float2 p) {
   float2 xz=abs(p);
   float2 bank=float2(min(xz.x,xz.y),max(xz.x,xz.y));
   float bay=min(abs(bank.y-_PierLayout.y),abs(bank.y-_PierLayout.z));
   return length(float2(bank.x-_PierLayout.x,bay*.77))/_PierLayout.w;
  }

  half4 openWater(float3 p, float shore) {
   float2 xz=p.xz;
   float t=_Time.y;
   float2 current=float2(dot(xz,float2(.89,.46)),dot(xz,float2(-.46,.89)));
   // The colour field stays anchored to the basin. Wide, slowly displaced
   // reflection bands carry the motion. There is no crossing grid of pin lights.
   float basin=noise(xz*.036+21);
   float shoal=exp2(-shore*(.28+.19*basin));
   float depth=smoothstep(.22,.80,.69*basin+.31*noise(current*float2(.055,.105)+37));
   float plume=noise(xz*.14+float2(2.4*basin,depth))*.68+noise(current*float2(.21,.32)+27)*.32;
   float3 body=lerp(float3(.005,.017,.038),float3(.016,.052,.072),.70*depth+.30*plume);
   float3 inlet=lerp(float3(.014,.049,.069),float3(.031,.105,.113),smoothstep(.20,.80,plume));
   body=lerp(body,inlet,shoal*(.57+.28*basin));
   float bend=noise(current*.087+float2(12,t*.019));
   float2 uv=current*float2(.057,.42)+float2(.67*bend,1.48*bend)-float2(t*.012,t*.071);
   float wave=noise(uv);
   float lee=smoothstep(.18,.86,noise(current*.072+48));
   float shoulder=smoothstep(.49,.81,wave)*(.26+.52*lee);
   float2 fineUV=current*float2(.14,.92)+float2(bend,2.1*wave)-float2(0,t*.12);
   float fine=noise(fineUV);
   float filtered=1-smoothstep(.16,.50,max(fwidth(fineUV.x),fwidth(fineUV.y)));
   float distort=noise(current*.22+31);
   float2 filmUV=current*float2(.24,1.16)+float2(.53*wave,1.76*distort+.48*bend)-float2(.026,.084)*t;
   float film=noise(filmUV);
   float crest=exp2(-17*abs(film-(.43+.16*basin)));
   float streak=(smoothstep(.60,.86,fine)*.32+crest*(.27+.34*lee))*(.32+.68*wave)*filtered;
   float3 n=normalize(float3((wave-.5)*.11,1,(fine-.5)*.044));
   Light sun=GetMainLight();
   float3 sky=max(SampleSH(reflect(-GetWorldSpaceNormalizeViewDir(p),n)),float3(.095,.15,.20));
   float3 light=.58+.37*sun.color+FrontierLocalIrradiance(p,n);
   float3 water=body*light+sky*(.031+.082*shoulder)+float3(.024,.038,.045)*streak;
   float2 toEye=GetWorldSpaceNormalizeViewDir(p).xz;
   float foot=distanceToPier(xz);
   float warp=.22*(wave-.5)+.09*(film-.5);
   float reflected=1-smoothstep(.68,1.45,distanceToPier(xz-toEye*(1.85+warp))+.13*(fine-.5));
   float contact=1-smoothstep(.70,1.46,foot+warp);
   water*=1-.22*reflected-.30*contact;
   float iceLight=1-smoothstep(.10,.48,abs(foot-1.10+warp));
   return half4(water+float3(.011,.022,.025)*iceLight*(.3+.7*fine),1);
  }

  half4 waterPier(V v,float3 n) {
   float above=v.shore.y, angle=v.shore.x, height=v.shore.w;
   float3 p=v.p;
   float2 steelUV=MapDetailPlane(p,n)*.32;
   float grain=SAMPLE_TEXTURE2D(_DetailTex,sampler_DetailTex,steelUV).g;
   float grainTone=clamp(grain/max(_DetailVariantGain.w,.02),.38,1.64);
   float2 vertical=float2(angle*8,above);
   float runoff=noise(float2(dot(p.xz,float2(2.34,1.62)),above*.27));
   float bodyTone=.84+.16*grainTone+.09*(runoff-.5);
   float3 color=float3(.065,.092,.106)*bodyTone;
   // Recessed casting joints on the shaft; a bolted shoe bears on the deck.
   float seam=abs(frac((above-1.7)/2.6+.5)-.5)*2.6;
   color*=1-.32*(1-smoothstep(.029,.059+fwidth(above),seam));
   float cap=smoothstep(height-1.35,height-.66,above);
   color=lerp(color,float3(.079,.102,.113)*grainTone,cap);
   float2 bolt=float2((frac(vertical.x+.5)-.5)*.65,above-(height-.34));
   color*=1-.45*(1-smoothstep(.043,.068+fwidth(above),length(bolt)))*cap;
   // A narrow wet line, dark blue ice core and opaque hoarfrost above it.
   float grit=noise(p.xz*4.1+above*2.7);
   float band=noise(float2(above*5.2+runoff*1.5,dot(p.xz,float2(.79,.43))));
   float crust=saturate(v.shore.z+.33*(runoff-.5)+.18*(grit-.5));
   float splash=(1-smoothstep(.62,1.78,above-.41*runoff))*.24;
   color*=1-splash;
   float refrozen=smoothstep(.16,.88,above+.26*(runoff-.5));
   float3 glaze=lerp(float3(.035,.117,.15),float3(.24,.36,.39),refrozen);
   float fracture=abs(frac(above*4.2+.63*runoff+.16*grit)-.5);
   float stratum=(1-smoothstep(.045,.12+fwidth(above)*4.2,fracture))*smoothstep(.12,.64,crust);
   glaze*=.80+.26*band+.16*grit-.18*stratum;
   float wetLine=1-smoothstep(.05,.20,abs(above-.11-.085*runoff));
   glaze=lerp(glaze,float3(.027,.076,.098),wetLine*.56);
   float rim=smoothstep(.50,.73,crust)*(1-smoothstep(.99,1.42,above-.34*runoff));
   color=lerp(color,glaze,smoothstep(.10,.72,crust));
   color+=float3(.067,.080,.079)*rim*smoothstep(.45,.76,.55*band+.45*grit);
   Light sun=GetMainLight();
   float3 light=SampleSH(n)+sun.color*(.24+.74*saturate(dot(n,sun.direction)))+FrontierLocalIrradiance(p,n);
   return half4(FrontierSurface(color*light,n,p,sun,lerp(.23,.53,crust),0),1);
  }

  #include "PolarYard.hlsl"

  // Plate sizes and tread pitch are measured on the steel, including the slope.
  float3 deckSurface(float3 world, float3 normal, float grain, bool ramp, out float frost) {
   bool alongX = ramp ? abs(normal.x)>abs(normal.z) : _RampSpan.z>_RampSpan.w;
   float2 delta = world.xz-_RampSpan.xy;
   float2 halfSpan = alongX ? _RampSpan.zw : _RampSpan.wz;
   float2 p = alongX ? delta : delta.yx; // travel, cross-deck
   p.x /= normal.y;
   halfSpan.x /= normal.y;
   float fromShoulder = halfSpan.y-abs(p.y);
   float2 size = 2*halfSpan/max(1,round(2*halfSpan/(ramp ? float2(3.6,3.2) : float2(5.4,4.0))));
   float2 tile = (p+halfSpan)/size;
   float2 cell = frac(tile);
   float2 toJoint = min(cell,1-cell)*size;
   float seam = min(toJoint.x,toJoint.y);
   float aa = max(.01,max(fwidth(p.x),fwidth(p.y)));
   float joint = 1-smoothstep(.031,.052+aa,seam);
   float bevel = 1-smoothstep(.016,.033+aa,abs(seam-.085));
   float variation = .84+.24*hash(floor(tile))+.50*clamp(grain-1,-.7,.8);
   float3 steel = (ramp ? float3(.043,.070,.089) : float3(.048,.080,.105))*variation;

   if(ramp) {
    // Each plate has its own traction bars. Leave its bevel and fasteners exposed.
    float pitch = cell.x*round(size.x/.48) + .36*abs(2*cell.y-1);
    float ridge = 1-smoothstep(.095,.12+aa/.48,abs(frac(pitch)-.5));
    float tread = smoothstep(.16,.29,seam)*smoothstep(.76,1.08,fromShoulder);
    steel *= 1+tread*(.34*ridge-.10);
   }
   steel *= 1-.60*joint;
   steel += float3(.032,.042,.049)*bevel;
   float bolt = length(toJoint-float2(.20,.20));
   steel *= 1-.50*(1-smoothstep(.050,.076+aa,bolt));

   float stripeAt = ramp ? .58 : halfSpan.y*.15;
   float stripe = 1-smoothstep(.095,.15+aa,abs(fromShoulder-stripeAt));
   float wear = .51+.33*noise(world.xz*.78);
   steel = lerp(steel,float3(.31,.235,.13),stripe*wear*(1-joint));

   // Irregular frost tongues reach in from the two shoulders; landings stay open.
   float2 wind = float2(dot(world.xz,float2(.81,.59)),dot(world.xz,float2(-.59,.81)));
   float deposit = noise(wind*float2(.21,1.24));
   float crystals = noise(wind*float2(.79,4.7));
   float grit = SAMPLE_TEXTURE2D(_DetailTexB,sampler_DetailTex,wind*float2(.21,.56)).g;
   float speckle = saturate(.5+(grit-_DetailVariantGain.w)*5);
   float reach = (ramp ? 1.72 : 2.12)*(.28+.90*deposit);
   float edge = 1-smoothstep(.06,reach,fromShoulder+.34*(.5-crystals));
   float rime = .56*crystals+.44*speckle;
   frost = edge*smoothstep(.23,.77,rime+.18*edge-.10)*(1-.65*joint);
   return lerp(steel,float3(.24,.33,.38)*(.84+.25*saturate(grain)),frost);
  }

  // Signed metres from the joint: negative on the deck, positive on shore.
  // The same toe plate and wind crust straddle the two meshes. The substrate
  // shows through the outer frost, including the authored veins on lower ice.
  void landingFinish(float2 world, float grain, inout float3 color, inout float snow) {
   float aa = max(.022,max(fwidth(world.x),fwidth(world.y)));
   for (int i=0; i<(int)_LandingCount; ++i) {
    float4 landing = _DeckLandings[i];
    float halfWidth = length(landing.zw);
    float2 outward = landing.zw/halfWidth;
    float2 offset = world-landing.xy;
    float x = dot(offset,outward);
    float y = dot(offset,float2(-outward.y,outward.x));
    float shoulder = halfWidth-abs(y);
    if (x < -3.2 || x > 6.8 || shoulder < -2.6) continue;

    float2 wind = float2(dot(world,float2(.81,.59)),dot(world,float2(-.59,.81)));
    float drift = noise(wind*float2(.26,.65));
    float grit = noise(wind*float2(.91,3.8));
    float chips = noise(world*3.1+23);
    float crystal = saturate(.39*grit+.31*drift+.30*chips+.14*clamp(grain-1,-1,1));
    // Lapped steel leaves taper at the exposed tip and finish at different
    // lengths. Each heel has a pair of recessed pins holding it to the deck.
    float pitch = 2*halfWidth/max(1,round(2*halfWidth/2.8));
    float lane = (y+halfWidth)/pitch;
    float side = abs(frac(lane)-.5)*pitch;
    float module = hash(landing.xy+floor(lane)*float2(7,11));
    float tip = 1.22+.94*module-.70*smoothstep(.22,.50,side/pitch);
    float edge = min(min(shoulder-.14,pitch*.5-side-.023),min(x+.70,tip-x));
    float leaf = smoothstep(-aa,aa,edge);
    float3 metal = float3(.075,.111,.139)*(.84+.20*module+.14*clamp(grain-1,-1,1));
    metal *= .60+.40*smoothstep(.025,.11+aa,edge);
    float lip = 1-smoothstep(.018,.04+aa,abs(edge-.10));
    metal += float3(.025,.034,.039)*lip;
    float pin = length(float2(x+.38,side-(pitch*.5-.26)));
    metal *= 1-.55*(1-smoothstep(.045,.072+aa,pin));
    color = lerp(color,metal,leaf);
    snow *= 1-leaf;

    // Ice fills the recess at the tip. Wind pushes longer tongues over the
    // unused shoulders, leaving the central traffic line mostly exposed.
    float flank = 1-smoothstep(.25,3.5,shoulder);
    float ridge = tip+.65*drift+.38*(grit-.5);
    float reach = .65+1.15*drift+flank*1.6;
    float cover = smoothstep(ridge-reach-1.10,ridge-.12,x)
               *(1-smoothstep(ridge+.12,ridge+reach+1.35,x));
    float fringe = 1-smoothstep(-.30,1.9,-shoulder+.65*(.5-drift));
    float deposit = cover*fringe*smoothstep(.27,.73,crystal+.10*flank)*(.40+.53*flank);
    float3 frozen = lerp(float3(.102,.183,.217),float3(.28,.36,.38),crystal);
    // Brittle crust catches the light in small broken patches next to the steel.
    float splinters = smoothstep(.54,.78,chips)*smoothstep(.42,.64,grit)
                    *(1-smoothstep(.12,1.15,abs(x-tip+.46*(drift-.5))));
    frozen += float3(.09,.105,.11)*splinters;
    color = lerp(color,frozen,deposit);
    snow = lerp(snow,.83,deposit);
   }
  }

  half4 frag(V v):SV_Target {
   float3 n=normalize(v.n);
   if(_Role>10.5) return waterPier(v,n);
   // Flush artwork samples the exact underlying plane, including macro/variant phase.
   float shore=coastDistance(v.p.xz);
   if(_Role>3.5 && _Role<4.5) return openWater(v.p,shore);
   bool driftRole=_Role>4.5 && _Role<5.5;
   bool fracture=_Role<.5 && _DriftCount>0;
   if(driftRole || fracture)v.p.y=0;
   float2 uv=MapDetailPlane(v.p,n)/_DetailSettings.x;
   if(_Role<.5 || driftRole) {
    uv=uv*.67+float2(noise(v.p.xz*.057),noise(v.p.xz*.063+24))*.21;
   }
   float3 w=weights(v.p.xz);
   float3 tex=SAMPLE_TEXTURE2D(_DetailTex,sampler_DetailTex,uv).rgb*_DetailVariantGain.x*w.x
    +SAMPLE_TEXTURE2D(_DetailTexB,sampler_DetailTex,uv).rgb*_DetailVariantGain.y*w.y
    +SAMPLE_TEXTURE2D(_DetailTexC,sampler_DetailTex,uv).rgb*_DetailVariantGain.z*w.z;
   float grain=dot(tex,float3(.2126,.7152,.0722))/max(_DetailVariantGain.w,.001);
   float3 color=_BaseColor.rgb*lerp(1,clamp(grain,.35,1.8),_DetailSettings.w);
   float field=noise(v.p.xz/_SnowSettings.x+float2(9,35))*.7+noise(v.p.xz/(_SnowSettings.x*.37)+31)*.3;
   float side=1-smoothstep(.15,.75,abs(n.y));
   // Snow/ice/geological color fields are independent of high-frequency albedo.
   float snow=0;
   if(_Role<2.5||driftRole) {
    snow=smoothstep(1-_SnowSettings.y-.09,1-_SnowSettings.y+.09,field)*(1-side);
    if(_Role>.5&&_Role<1.5)snow=.24+.58*snow;
    if(driftRole) {
     float drift=smoothstep(0,_SnowFinish.y,boundaryDistance(v.p.xz));snow=max(snow,drift*(.35+.40*field));
    }
    float wind = noise(float2(v.p.x*.23+v.p.z*.36,v.p.z*.071));
    snow *= .34+.66*wind;
    bool ice = _Role<.5 || driftRole;
    if(ice) {
     float rim = exp2(-shore*(1.8+.9*wind))*(.12+.88*wind);
     float depth = saturate(-v.p.y/max(_CoastProjection.z,.01));
     float bands = sin(v.p.y*5.2 + 1.8*noise(v.p.xz*.23) + field*4);
     color=lerp(_BaseColor.rgb*.76,color,smoothstep(.22,.74,field)*.51+.45);
     if(fracture) {
      float d=boundaryDistance(v.p.xz);
      float vein=smoothstep(.10,.39,d)*(1-smoothstep(.38,.51,d));
      color+=float3(.025,.056,.071)*vein*(.25+.75*wind);
     }
     color *= lerp(.62,1.18,field) * (1-side*depth*.45);
     color += side*float3(.017,.048,.067)*(1+bands*.30);
     color += (1-side)*float3(.085,.13,.14)*rim*(.5+wind);
     snow = max(snow, rim*(.20+.48*wind)*(1-side));
    }
    color=lerp(color,_SnowFinish.x*float3(.89,.97,1.03)*(1.1+.3*(grain-1)/(1+abs(grain-1))),snow);
    float layer=noise(float2(v.p.y/_SnowSettings.z+noise(v.p.xz/6)*2,dot(v.p.xz,float2(.31,.67))/11));
    color*=1-side*_SnowSettings.w*layer;
    if(_Role<1.5)color=lerp(color,color*float3(.45,.82,.94),side*.6);
   }
   if (_Role<.5 && v.shore.z>.5) {
    if (v.shore.z<1.5) {
     // Light penetrates the freshly cleaved surface under the opaque crust.
     float grit = noise(v.p.xz*1.76+v.p.y*.83);
     float broken = saturate(.4+.37*(grain-1)+.30*grit);
     float level = v.shore.w;
     float exposed = smoothstep(.015,.72,v.shore.x)*smoothstep(-1.25,.25,level);
     float rind = smoothstep(.63,.98,level+.13*(grit-.5));
     float3 fresh = lerp(float3(.029,.082,.107),float3(.115,.236,.272),broken);
     fresh += rind*float3(.036,.054,.056);
     color = lerp(color,fresh,exposed*(.64+.24*broken));
     snow *= 1-.66*exposed;
    } else {
     float across = v.shore.x;
     float width = v.shore.y;
     float t = abs(v.shore.w);
     float aa = max(.012,fwidth(across)*.65);
     float splinter = noise(v.p.xz*2.7);
     across += width*(splinter-.5)*.51;
     float cut = 1-smoothstep(width*.35,width*.82+aa,abs(across));
     float lip = 1-smoothstep(width*.22,width*.52+aa,abs(across+width*1.03));
     float branch = abs(across-sign(v.shore.w)*(t-.36)*2.6);
     float fork = (1-smoothstep(.018,.048+aa,branch))*smoothstep(.33,.41,t)*(1-smoothstep(.60,.80,t));
     float flow = smoothstep(.007,.057,width);
     color = lerp(color,float3(.016,.054,.084),max(cut,.70*fork)*flow*.89);
     color = lerp(color,float3(.15,.29,.34),lip*flow*(.35+.40*splinter));
     snow *= 1-cut*flow;
    }
   }
   if(_Role>2.5&&_Role<3.5){float2 panel=abs(frac(uv*float2(3,5))-.5);float seam=1-smoothstep(.018,.035,min(panel.x,panel.y));color*=1-seam*.35;}
   if(_Role>5.5 && _Role<7.5 && n.y>.7)
    color=deckSurface(v.p,n,grain,_Role<6.5,snow);
   if(_Role>.5 && _Role<2.5 && n.y>.8) {
    float2 sector=abs(v.p.xz)*_CoastProjection.w;
    bool station=_Role<1.5;
    float center=station ? 98 : 42;
    float2 offset=abs(sector-center);
    float lane=station ? min(max(offset.x,sector.y-center),max(offset.y,sector.x-center)) : min(offset.x,offset.y);
    float road=1-smoothstep(7.7,8.35,lane);
    float edging=(1-smoothstep(.12,.30,abs(lane-7.5)))*road;
    float asphalt=.043+.024*saturate(grain);
    color=lerp(color,float3(.80,.95,1.05)*asphalt,road*(.88-.4*snow));
    color+=edging*float3(.093,.089,.073);
   }
   if(_Role>7.5) {
    float2 halfSize=float2(length(TransformObjectToWorldDir(float3(1,0,0),false)),length(TransformObjectToWorldDir(float3(0,0,1),false)));
    color=PolarYardSurface(TransformWorldToObject(v.p).xz,halfSize,grain,_Role);
   }
   if (_LandingCount>0 && n.y>.7) landingFinish(v.p.xz,grain,color,snow);
   float3 gradient=ddx(grain)*ddx(v.p)+ddy(grain)*ddy(v.p);
   if(!any(gradient!=gradient)){float3 slope=clamp(gradient,-_NormalSlope,_NormalSlope);slope*=min(1,_NormalSlope/max(length(slope),.0001));n=normalize(n-slope);}
   Light sun=GetMainLight();float diffuse=saturate(dot(n,sun.direction));
   float3 light=FrontierLocalIrradiance(v.p,n)+SampleSH(n)+sun.color*(.2+.8*diffuse);
   float polish=_Role>7.5?.22:_Role<1.5||driftRole?.78:(_Role<2.5?.22:.85);
   return half4(FrontierSurface(color*light,n,v.p,sun,lerp(polish,.06,snow),0),1);
  }
  ENDHLSL
 }
 UsePass "Universal Render Pipeline/Lit/ShadowCaster"
 }
}
