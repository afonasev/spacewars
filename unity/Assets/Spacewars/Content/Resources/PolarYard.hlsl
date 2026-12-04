#ifndef SPACEWARS_POLAR_YARD_INCLUDED
#define SPACEWARS_POLAR_YARD_INCLUDED
float PolarPanelHash(float2 p){return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453);}
float PolarPanelNoise(float2 p){
    float2 cell=floor(p),f=frac(p);
    f=f*f*(3-2*f);
    return lerp(lerp(PolarPanelHash(cell),PolarPanelHash(cell+float2(1,0)),f.x),
        lerp(PolarPanelHash(cell+float2(0,1)),PolarPanelHash(cell+1),f.x),f.y);
}
  // Precast slabs, inset perimeter drains and short painted loading marks.
  float3 PolarYardSurface(float2 uv, float2 halfSize, float grain, float role) {
   bool mine = role > 9.5;
   bool hq = role < 8.5;
   float cut = hq ? .32 : mine ? .24 : .15;
   float2 p = uv * halfSize;
   float2 side = halfSize - abs(p);
   float diagonal = (2-cut-abs(uv.x)-abs(uv.y)) / length(1/halfSize);
   float edge = min(diagonal,min(side.x,side.y));
   float aa = max(fwidth(edge),.015);
   float rim = smoothstep(.16-aa,.16+aa,edge);
   float gutter = 1-smoothstep(.04,.04+aa,abs(edge-.38));
   // Fabricated modules have long service seams. Fine wind streaks collect on
   // the sheltered seam shoulders and the upwind edge of the pad.
   float2 tileSize = mine ? float2(2.5,1.8) : float2(3.8,2.8);
   float2 tile = p/tileSize;
   float2 panel = floor(tile);
   float2 cell = frac(tile);
   float2 seamDistance = min(cell,1-cell)*tileSize;
   float seam = min(seamDistance.x,seamDistance.y);
   float seamAA = max(fwidth(p.x),fwidth(p.y));
   float joint = 1-smoothstep(.018,.035+seamAA,seam);
   float plateTone = .92+.12*PolarPanelHash(panel)+clamp(grain-1,-.65,.8)*.26;
   float3 steel = mine ? float3(.057,.092,.113) : hq ? float3(.083,.121,.149) : float3(.070,.103,.124);
   float3 slab = steel*plateTone*(1-.46*joint);
   float2 wind = float2(dot(p,float2(.81,.59)),dot(p,float2(-.59,.81)));
   float streak = PolarPanelNoise(wind*float2(.26,3.8)+14);
   float shoulder = 1-smoothstep(.03,.24,seam);
   float drift = (1-smoothstep(.25,1.45,edge))*smoothstep(-.4,.8,uv.y-.35*uv.x);
   float frost = smoothstep(.44,.82,streak)*(.08+.27*drift+.18*shoulder)*(1-joint);
   slab = lerp(slab,float3(.25,.32,.36),frost);
   // One small fastener at each corner anchors the panel at close zoom.
   float bolt = length(seamDistance-.16);
   slab *= 1-.34*(1-smoothstep(.035,.055+seamAA,bolt));
   float stripe = 1-smoothstep(.08,.08+aa,abs(edge-.67));
   float turn = min(abs(uv.x),abs(uv.y));
   float2 markingAxis = side.x < side.y ? float2(0,1) : float2(1,0);
   float along = dot(p,markingAxis);
   float dash = smoothstep(.08,.18,frac(along/(mine ? 1.15 : 3.4)));
   float mark = stripe * dash * (mine ? 1 : smoothstep(.40,.66,turn));
   float3 paint = mine ? float3(.34,.245,.125) : float3(.33,.405,.43);
   return lerp(lerp(float3(.033,.055,.070),slab,rim)*(1-.48*gutter),paint,mark*.78);
  }

#endif
