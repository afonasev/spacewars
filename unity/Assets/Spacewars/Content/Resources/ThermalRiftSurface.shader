Shader "Spacewars/ThermalRiftSurface"
{
    Properties
    {
        _Stone("Rock",2D)="gray"{} _StoneB("Rock B",2D)="gray"{} _StoneC("Rock C",2D)="gray"{}
        _Earth("Thawed soil",2D)="gray"{} _EarthB("Thawed soil B",2D)="gray"{} _EarthC("Thawed soil C",2D)="gray"{}
        _ThawedSoil("Geothermal soil centre and radii",Vector)=(43.5,-82,11,12)
        _PolarRoadWidths("Cleared and shoulder half-widths",Vector)=(2.3,3.2,0,0)
        _RoadMask("Polar road coverage",2D)="black"{}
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
            #include "FrontierMaterialLighting.hlsl"
            #include "PolarYard.hlsl"
            TEXTURE2D(_RoadMask); SAMPLER(sampler_RoadMask);
            TEXTURE2D(_Stone); SAMPLER(sampler_Stone); TEXTURE2D(_StoneB); TEXTURE2D(_StoneC);
            TEXTURE2D(_Earth); TEXTURE2D(_EarthB); TEXTURE2D(_EarthC);
            TEXTURE2D(_FogMask); SAMPLER(sampler_FogMask);
            CBUFFER_START(UnityPerMaterial)
            float4 _FogColor, _FogBounds, _ThawedSoil, _PolarRoadWidths;
            CBUFFER_END
            struct V {float4 pos:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; half4 color:COLOR; float role:TEXCOORD2; float4 yard:TEXCOORD3;};
            V vert(float4 p:POSITION,float3 n:NORMAL,half4 color:COLOR,float2 role:TEXCOORD1)
            {
                V o; o.world=TransformObjectToWorld(p.xyz); o.pos=TransformWorldToHClip(o.world);
                o.yard=float4(p.xz,length(TransformObjectToWorldDir(float3(1,0,0),false)),length(TransformObjectToWorldDir(float3(0,0,1),false)));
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
                float3 color=SRGBToLinear(i.color.rgb);
                if(i.role < -7.5)
                {
                    color=PolarYardSurface(i.yard.xy,i.yard.zw,grain*6,-i.role);
                }
                else if(i.role < -4.5)
                {
                    float along=-abs(i.world.x)+i.world.z*.68;
                    float2 face=float2(along,i.world.y);
                    float chip=SAMPLE_TEXTURE2D(_StoneC,sampler_Stone,face*float2(.37,.54)).r;
                    float fault=along*.19+i.world.y*.24+sin(along*.41)*.08+chip*.35;
                    float joint=1-smoothstep(.012,.036,abs(frac(fault)-.5));
                    float strike=i.world.y*.78+along*.075+sin(along*.67)*.14+grain*.58;
                    float bedding=1-smoothstep(.025,.11,abs(frac(strike)-.5));
                    float shards=frac(fault)*.18+smoothstep(.10,.31,chip)*.23;
                    color*=.66+shards+grain*.65-joint*.29-bedding*.18;
                    color+=float3(.025,.032,.038)*bedding*smoothstep(.23,.48,chip+grain*.19);
                    // The last beds pinch out before the relay pocket.
                    float margin=abs(i.world.x)-8;
                    clip(margin-(.3+.38*sin(i.world.y*1.6)+chip*2.5));
                }
                else if(i.role < -2.5)
                {
                    float weather=SAMPLE_TEXTURE2D(_StoneB,sampler_Stone,i.world.xz*.029).r;
                    float dust=smoothstep(.13,.33,weather+.12*grain);
                    color=lerp(float3(.26,.30,.33),float3(.45,.51,.55),dust)*(.95+.20*grain);
                }
                else if(i.role < -1.5)
                {
                    float bedding=i.world.y*2.9+dot(i.world.xz,float2(.14,-.10))+grain*.75;
                    float seam=1-smoothstep(.03,.16,abs(frac(bedding)-.5));
                    color=color*(.86+.62*grain)+float3(.025,.077,.081)*seam*smoothstep(.07,.20,blend+grain*.32);
                }
                else if(i.role<.5 && n.y<.55)
                {
                    float band=sin(i.world.y*2.7+uv.x*.15+grain*5);
                    float ice=smoothstep(.15,.43,blend+grain*.36)*smoothstep(-16,4,i.world.y);
                    color=lerp(float3(.095,.12,.15),float3(.24,.57,.67),ice)*(.82+.16*band+grain);
                }
                else if(i.role<.5)
                {
                    float drift=sin(uv.y*1.45+uv.x*.21+blend*18);
                    // Interpolate the height tint continuously through the ramp and dust the windswept stone.
                    float3 terrace=float3(.45,.55,.68);
                    color=i.world.y<0
                        ? lerp(float3(.29,.41,.53),terrace,smoothstep(-4,0,i.world.y))
                        : lerp(terrace,float3(.82,.87,.92),smoothstep(0,8,i.world.y));
                    float wind=SAMPLE_TEXTURE2D(_StoneC,sampler_Stone,uv*float2(.037,.017)+float2(.31,.2)).r;
                    float scour=smoothstep(.15,.32,wind+grain*.16)*(.40+.30*smoothstep(18,35,abs(i.world.x)));
                    color=lerp(color,color*float3(.51,.58,.67),scour);
                    color*=.93+.18*grain+.055*drift;
                    if(i.role<-.5)color*=float3(.88,.93,.97);
                    float ventMelt=length((i.world.xz-float2(-24.2,12.7))/float2(2.5,1.13));
                    color=lerp(color,color*float3(.43,.48,.48),1-smoothstep(.44,1.08,ventMelt+grain*.16));
                    // Damp exposed ground around the turbine foundations.
                    float radius=length((float2(abs(i.world.x),i.world.z)-_ThawedSoil.xy)/_ThawedSoil.zw);
                    float pool=1-smoothstep(.62,1.06,radius+(grain-.5)*abs(radius-.84)*.28);
                    if(pool>0){
                        float3 earth=lerp(lerp(SAMPLE_TEXTURE2D(_Earth,sampler_Stone,detail).rgb,
                             SAMPLE_TEXTURE2D(_EarthB,sampler_Stone,detail).rgb,smoothstep(.10,.125,blend)),
                             SAMPLE_TEXTURE2D(_EarthC,sampler_Stone,detail).rgb,smoothstep(.17,.195,blend));
                        color=lerp(color,float3(.14,.155,.16)*(.74+1.9*dot(earth,float3(.21,.72,.07))),pool);
                    }
                    if(i.role>-.5 && n.y>.55)
                    {
                        float4 road=SAMPLE_TEXTURE2D(_RoadMask,sampler_RoadMask,(.5+i.world.xz/(2*_FogBounds.xy)));
                        // R falls from one at the centre to zero at the outer shoulder.
                        // Leave the rolled snow shoulder receptive to fresh tracks.
                        float distanceFromAxis=(1-road.r)*_PolarRoadWidths.y;
                        float slabCover=1-smoothstep(-.06,.06,distanceFromAxis-_PolarRoadWidths.x);
                        float shoulder=smoothstep(.01,.20,road.r);
                        color=lerp(color,color*.85+float3(.025,.034,.045),shoulder);
                        float2 phase=road.gb*2-1;
                        float across=(2*road.a-1)*_PolarRoadWidths.y;
                        float seamWave=across>0 ? phase.x : -phase.x;
                        float endJoint=smoothstep(.976,.999,seamWave);
                        float centreJoint=1-smoothstep(.025,.08,abs(across));
                        float grit=saturate(grain*4);
                        float wheels=1-smoothstep(.16,.42,abs(abs(across)-.91));
                        float3 slab=lerp(float3(.105,.142,.170),float3(.185,.222,.241),grit);
                        slab*=1-.16*wheels-.35*max(endJoint,centreJoint);
                        float edgeFrost=smoothstep(1.34,2.22,distanceFromAxis)*(.20+.48*grit);
                        slab=lerp(slab,float3(.46,.56,.63),edgeFrost);
                        float stripe=(1-smoothstep(.035,.105,abs(distanceFromAxis-1.95)))*smoothstep(.15,.55,phase.y);
                        slab=lerp(slab,float3(.48,.44,.32),stripe*.66);
                        color=lerp(color,slab,slabCover);
                    }
                }
                else color*=.9+.32*grain;
                float frost=0;
                if(i.role>4.5)
                {
                    float weather=SAMPLE_TEXTURE2D(_StoneC,sampler_Stone,i.world.xz*.19).r;
                    float fine=SAMPLE_TEXTURE2D(_StoneB,sampler_Stone,uv*2.7).r;
                    frost=smoothstep(.72,1.04,n.y+(weather-.22)*.61+(fine-.22)*.27);
                    color=lerp(color,float3(.65,.72,.77),frost*(.36+.56*smoothstep(.10,.39,weather+fine*.33)));
                }
                Light sun=GetMainLight(TransformWorldToShadowCoord(i.world));
                float3 lit=color*(float3(.57,.64,.76)+.65*saturate(dot(n,sun.direction))*sun.color*sun.shadowAttenuation);
                if(i.role>2.5&&i.role<3.5)lit+=color*.6;
                if(i.role>3.5 && i.role<4.5)lit=color*(.79+blend*.38+grain*.1);
                if(i.role<4.5)lit+=color*FrontierLocalIrradiance(i.world,n);
                if(i.role>4.5)
                {
                    float3 halfDir=normalize(sun.direction+GetWorldSpaceNormalizeViewDir(i.world));
                    lit+=(1-frost)*.18*pow(saturate(dot(n,halfDir)),20)*sun.color*sun.shadowAttenuation;
                }
                // Condensate runs down the south-facing rock directly below the drain.
                if((i.role==0 || i.role==-5) && n.z<-.75 && abs(i.world.x+23.65)<1.9 && abs(i.world.z-13)<1.25)
                {
                    float drop=-3.48-i.world.y;
                    float t=saturate(drop/5.5);
                    float dx=i.world.x+23.65+.22*t-.12*sin(drop*1.35);
                    float width=lerp(.62,.10,t);
                    float stone=SAMPLE_TEXTURE2D(_StoneB,sampler_Stone,i.world.xy*float2(.7,.38)).r;
                    float edge=abs(dx)+(stone-.21)*.64+(grain-.22)*.21;
                    float wet=(1-smoothstep(width*.64,width+.18,edge))*smoothstep(-.12,.28,drop)*(1-smoothstep(4.6,5.7,drop));
                    float glint=(1-smoothstep(.045,.15,abs(dx-width*.41)))*smoothstep(.20,.32,stone);
                    lit=lerp(lit,lit*.42+float3(.006,.011,.014)+.028*glint,wet);
                }
                float fog=SAMPLE_TEXTURE2D(_FogMask,sampler_FogMask,i.world.xz/(2*_FogBounds.xy)+.5).r;
                return half4(lerp(lit,_FogColor.rgb,fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
}
