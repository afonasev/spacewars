Shader "Spacewars/TerritoryFog"
{
    Properties
    {
        _BaseColor("Base color",Color)=(1,1,1,1)
        _FogColor("Fog tint",Color)=(0,0,0,1)
        _FogMask("Team fog",2D)="black" {}
        _SurfaceRole("Surface role",Float)=0
        _YardObject("Crossing object: off curb tractor",Float)=0
        _YardFinish("Steel strength focus paint strength focus",Vector)=(.65,32,.22,24)
        _YardWear("Edge width chip scale oxidation glass reflection",Vector)=(.025,.45,.12,.8)
        _FleetWear("Fleet paint aging scratches chips",Vector)=(.34,.42,.7,0)
        _YardCurbValue("Curb value",Float)=.48
        _CrossingsYard("Mixed yard enabled gravel reach steel width contrast",Vector)=(0,3,1.5,.18)
        _PlatformSteel("Platform enabled lane panels contrast tread",Vector)=(0,2,.4,.55)
        _PlatformBounds("Platform deck XZ bounds",Vector)=(0,0,1,1)
        _IndustrialFinish("Steel strength exponent concrete strength exponent",Vector)=(0,24,0,12)
        _FoundryPadBounds("Foundry pad center extent hex",Vector)=(0,0,1,0)
        _FoundryPadCenter("Foundry central foundation",Float)=0
        _FoundryPadFinish("Foundry sand width scale foundation radius feather",Vector)=(2.25,3,3.5,.25)
        _FoundryPadPours("Foundry pour joint width contrast bay variation",Vector)=(.07,0,0,0)
        _FoundryPadAge("Foundry edge age width strength",Vector)=(2.5,0,0,0)
        _FoundrySandTint("Foundry edge sand",Color)=(.55,.473,.363,1)
        _FoundryCenterValue("Foundry central concrete value",Float)=.28
        _FoundryHeightLevels("Foundry rear and upper support heights",Vector)=(0,0,0,0)
        _FoundryLowTint("Foundry low warm slag",Color)=(.36,.297,.245,1)
        _FoundryRearTint("Foundry rear neutral ground",Color)=(.45,.42,.396,1)
        _FoundryUpperTint("Foundry upper cool slag",Color)=(.504,.54,.56,1)
        _FoundryHeightStrength("Foundry height palette strength",Float)=0
        _FoundryVariation("Foundry texture variation",Vector)=(.8,13,0,0)
        _FoundryReadability("Foundry face contrast road detail entry length wear",Vector)=(0,1,3,0)
        _FoundryRouteMask("Foundry climb and outpost accents",2D)="black" {}
        _FoundryClimbTint("Foundry climb aggregate",Color)=(.46,.46,.46,1)
        _FoundryConnectionTint("Foundry connection slag",Color)=(.4,.4,.4,1)
        _FoundryRouteFinish("Foundry climb wear spacing contrast",Vector)=(4,.16,0,0)
        _FoundryBasaltWarmth("Foundry retained mineral warmth",Float)=1
        _FoundryGrain("Foundry deposit grain contrasts",Vector)=(13,.3,.18,.12)
        _FoundryLavaFinish("Lava depth glow crust scale flow",Vector)=(3.5,1.2,1.5,.18)
        _FoundryLavaRim("Molten level rim level enabled",Vector)=(0,0,0,0)
        _FoundryLavaTint("Molten tint",Color)=(1,.25,.035,1)
        _FoundryLavaHeat("Molten center and cooled rim",2D)="black" {}
        _RoadMask("Dirt road mask",2D)="black" {}
        _GroundTint("Ground tint",Color)=(.45,.46,.39,1)
        _RoadTint("Road tint",Color)=(.6,.52,.4,1)
        _CrossingsRelayRoad("Relay road widening: bank X, radius, shoulder, lane width",Vector)=(0,0,1,0)
        _CrossingsRelayRuts("Relay wheel spacing and rut width",Vector)=(0,0,0,0)
        _CrossingsRoadFinish("Crossings road center shade, shoulder tone, rut strength",Vector)=(0,.78,1,0)
        _CrossingsMinePad("Crossings mine yard value and contact shade",Vector)=(.3,.32,.3,0)
        _SurfaceNoise("Surface noise",Vector)=(11,.38,.24,.16)
        _Concrete("Concrete",Vector)=(.69,4,.045,.22)
        _Metal("Metal",Vector)=(.41,2,2.5,.32)
        _SurfaceExtras("Surface extras",Vector)=(.09,1,.28,48)
        _EarthTex("Earth albedo",2D)="gray" {}
        _RockTex("Rock albedo",2D)="gray" {}
        _ConcreteTex("Concrete albedo",2D)="gray" {}
        _SteelTex("Steel albedo",2D)="gray" {}
        _TextureVariants("Variant region scale transition concrete contrast",Vector)=(18,.08,2,0)
        _EarthTexB("Earth sibling B",2D)="gray" {}
        _EarthTexC("Earth sibling C",2D)="gray" {}
        _EarthVariantGain("Earth calibrated gain and mean",Vector)=(1,1,1,.2)
        _RockTexB("Rock sibling B",2D)="gray" {}
        _RockTexC("Rock sibling C",2D)="gray" {}
        _RockVariantGain("Rock calibrated gain and mean",Vector)=(1,1,1,.2)
        _CrossingsRockProjection("Crossings rock enabled axis transition",Vector)=(0,.08,0,0)
        _CrossingsGroundDetail("Crossings ground enabled open foot grain retention",Vector)=(0,.35,.65,.3)
        _CrossingsRockFoot("Crossings contact width strength dust reach strength",Vector)=(.65,.2,2.2,.2)
        _CrossingsFootPatch("Crossings foot patch scale",Float)=5
        _ConcreteTexB("Concrete sibling B",2D)="gray" {}
        _ConcreteTexC("Concrete sibling C",2D)="gray" {}
        _ConcreteVariantGain("Concrete calibrated gain and mean",Vector)=(1,1,1,.2)
        _SteelTexB("Steel sibling B",2D)="gray" {}
        _SteelTexC("Steel sibling C",2D)="gray" {}
        _SteelVariantGain("Steel calibrated gain and mean",Vector)=(1,1,1,.2)
        _RockMask("Rock footprint distance",2D)="white" {}
        _Geology("Geology scale coverage strata contrast",Vector)=(52,.52,.85,.32)
        _BasaltTint("Basalt",Color)=(.23,.25,.27,1)
        _RustTint("Oxidised rock",Color)=(.57,.295,.16,1)
        _NaturalBlend("Natural width variation patch ground height",Vector)=(2.4,.45,2.5,0)
        _ShoreMask("Shore distance",2D)="white" {}
        _ArtTiles("Art tile meters",Vector)=(7,6,5,4)
        _ArtReliefLimit("Maximum micro-relief slope",Float)=.35
        _ArtDetail("Texture relief moss wet width",Vector)=(0,0,0,1)
        _CrossingsHydro("Crossings hydro enabled tail foam speed",Vector)=(0,0,0,0)
        _CrossingsHydroExtent("Crossings hydro span spill reach",Vector)=(0,0,0,0)
        _WaterDeep("Deep water",Color)=(.09,.34,.32,1)
        _WaterShallow("Shallow water",Color)=(.34,.63,.6,1)
        [HideInInspector] _MatchAnimationTime("Match animation time",Float)=-1
        _WaterMotion("Ripple scale speed strength reflection",Vector)=(2.5,.35,.25,.35)
        _ShoreSettings("Shore width foam distance range",Vector)=(2.8,.35,8,0)
        _WeatheringMask("Dust contact wear",2D)="black" {}
        _Weathering("Reach strength direction wear",Vector)=(3.25,.72,.61,.18)
        _ContactShade("Contact shade",Float)=.24
        _ConstructionMask("Platform frames and mine yards",2D)="black" {}
        _CrossingsInfrastructure("Frame value sand opacity",Vector)=(.07,.38,0,0)
        _CrossingsPalette("Crossings enabled direction width",Vector)=(0,1,0,64)
        _CrossingsRegion("Crossings region irregularity scale",Vector)=(18,28,0,0)
        _CrossingsDustB("Crossings warm mineral dust",Color)=(.55,.49,.42,1)
        _CrossingsConstruction("Crossings steel width age wear sand removal",Vector)=(.24,.24,.32,.9)
        _Dressing("Dressing kind",Float)=0
        _FogBounds("Map half bounds",Vector)=(32,32,0,0)
        _FoundryQuarry("Quarry detail normal roads routes",Vector)=(1,1,1,1)
        _FoundrySteel("Home steel blend plate size seam width contrast",Vector)=(0,7,.04,.35)
        _FoundrySteelTint("Home steel albedo",Color)=(.46,.47,.48,1)
        _FoundrySteelFinish("Steel variation wear sheen exponent",Vector)=(.08,.2,.22,24)
        _FoundrySteelDetail("Steel fastener radius inset micro relief",Vector)=(.055,.2,.04,0)
        _FoundryCrustCoverage("Additional cooled crust",Float)=0
        _FoundrySteelWear("Steel texture scale joint edge",Vector)=(12,.12,0,0)
        _FoundryGroundTint("Original quarry base tint",Color)=(.49,.43,.36,1)
        _FoundryYardShape("Mine yard half extents and chamfer",Vector)=(1,1,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ SPACEWARS_ENHANCED_SURFACES
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ SPACEWARS_QA_TERRAIN_CACHE_READ SPACEWARS_QA_TERRAIN_CACHE_KEY SPACEWARS_QA_TERRAIN_CACHE_COVERAGE
            #pragma multi_compile_local_fragment _ SPACEWARS_QA_STOCK_YARD
            #pragma target 4.5 SPACEWARS_QA_TERRAIN_CACHE_READ SPACEWARS_QA_TERRAIN_CACHE_KEY SPACEWARS_QA_TERRAIN_CACHE_COVERAGE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "FrontierMaterialLighting.hlsl"
            #include "HighlandWeather.hlsl"
            #include "MapDetailProjection.hlsl"
            #if defined(SPACEWARS_QA_TERRAIN_CACHE_READ) && defined(SPACEWARS_QA_STOCK_YARD)
            #undef SPACEWARS_QA_TERRAIN_CACHE_READ
            #endif
            TEXTURE2D(_FogMask); SAMPLER(sampler_FogMask);
            TEXTURE2D(_FoundryRouteMask); SAMPLER(sampler_FoundryRouteMask);
            TEXTURE2D(_FoundryLavaHeat); SAMPLER(sampler_FoundryLavaHeat);
            TEXTURE2D(_RoadMask); SAMPLER(sampler_RoadMask);
            TEXTURE2D(_ConstructionMask); SAMPLER(sampler_ConstructionMask);
            TEXTURE2D(_EarthTex); SAMPLER(sampler_EarthTex);
            TEXTURE2D(_RockTex); SAMPLER(sampler_RockTex);
            TEXTURE2D(_ConcreteTex); SAMPLER(sampler_ConcreteTex);
            TEXTURE2D(_SteelTex); SAMPLER(sampler_SteelTex);
            TEXTURE2D(_RockMask); SAMPLER(sampler_RockMask);
            TEXTURE2D(_ShoreMask); SAMPLER(sampler_ShoreMask);
            TEXTURE2D(_WeatheringMask); SAMPLER(sampler_WeatheringMask);
            TEXTURE2D(_EarthTexB);
            TEXTURE2D(_EarthTexC);
            TEXTURE2D(_RockTexB);
            TEXTURE2D(_RockTexC);
            TEXTURE2D(_ConcreteTexB);
            TEXTURE2D(_ConcreteTexC);
            TEXTURE2D(_SteelTexB);
            TEXTURE2D(_SteelTexC);
            CBUFFER_START(UnityPerMaterial)
                float4 _TextureVariants;
                float4 _EarthVariantGain;
                float4 _RockVariantGain;
                float4 _CrossingsRockProjection;
                float4 _CrossingsGroundDetail, _CrossingsRockFoot;
                float _CrossingsFootPatch;
                float4 _ConcreteVariantGain;
                float4 _SteelVariantGain;
                half4 _BaseColor;
                half4 _FogColor;
                float4 _FogBounds;
                float _SurfaceRole;
                float4 _PlatformSteel, _PlatformBounds, _CrossingsYard;
                float _ArtReliefLimit;
                float4 _FoundryGrain;
                float4 _FoundryLavaFinish,_FoundryLavaRim;
                half4 _FoundryLavaTint;
                float4 _FoundryVariation;
                float4 _FoundryHeightLevels;
                half4 _FoundryLowTint,_FoundryRearTint,_FoundryUpperTint;
                float _FoundryHeightStrength;
                float4 _FoundryReadability;
                float _FoundryBasaltWarmth;
                float4 _FoundryRouteFinish;
                half4 _FoundryClimbTint,_FoundryConnectionTint;
                float4 _FoundryPadBounds, _FoundryPadFinish, _FoundryPadPours, _FoundryPadAge;
                half4 _FoundrySandTint;
                float _FoundryPadCenter, _FoundryCenterValue;
                half4 _GroundTint, _RoadTint;
                float4 _CrossingsRoadFinish, _CrossingsMinePad, _CrossingsRelayRoad, _CrossingsRelayRuts;
                float4 _SurfaceNoise, _Concrete, _Metal, _SurfaceExtras;
                float4 _ArtTiles, _ArtDetail, _WaterMotion, _ShoreSettings, _NaturalBlend;
                float _MatchAnimationTime;
                float4 _CrossingsHydro, _CrossingsHydroExtent;
                half4 _WaterDeep, _WaterShallow, _BasaltTint, _RustTint;
                float4 _Geology, _Weathering;
                float4 _CrossingsPalette, _CrossingsRegion, _CrossingsConstruction, _CrossingsInfrastructure;
                half4 _CrossingsDustB;
                float _ContactShade, _Dressing;
                float4 _IndustrialFinish;
                // Append new controls: preserve offsets used by existing factory materials.
                float4 _FoundryQuarry, _FoundrySteel, _FoundrySteelFinish, _FoundrySteelDetail;
                half4 _FoundrySteelTint;
                float _FoundryCrustCoverage;
                float4 _FoundrySteelWear, _FoundryYardShape;
                half4 _FoundryGroundTint;
                float _YardObject,_YardCurbValue;
                float4 _YardFinish,_YardWear,_FleetWear;
            CBUFFER_END
            struct Attributes {float4 positionOS:POSITION;float3 normalOS:NORMAL;half4 color:COLOR;float4 faceUV:TEXCOORD0;};
            struct Varyings {float4 positionCS:SV_POSITION;float3 positionWS:TEXCOORD0;half3 normalWS:TEXCOORD1;half4 color:COLOR;float4 faceUV:TEXCOORD2;float3 positionOS:TEXCOORD3;};
            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionWS=TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS=TransformWorldToHClip(output.positionWS);
                output.normalWS=TransformObjectToWorldNormal(input.normalOS);
                output.color=input.color;output.faceUV=input.faceUV;output.positionOS=input.positionOS.xyz;
                return output;
            }
            // Hash, cubic interpolation and half-cell offsets are fixed sampling invariants.
            float hash(float2 p) { return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453); }
            float noise(float2 p)
            {
                float2 cell=floor(p), f=frac(p); f=f*f*(3-2*f);
                return lerp(lerp(hash(cell),hash(cell+float2(1,0)),f.x),lerp(hash(cell+float2(0,1)),hash(cell+1),f.x),f.y);
            }
            float joints(float2 p,float2 size,float width)
            {
                float2 d=abs(frac(p/size+.5)-.5)*size;
                float edge=min(d.x,d.y),aa=max(fwidth(edge),.0001);
                return 1-smoothstep(width-aa,width+aa,edge);
            }
            // One fixed detail projection remains continuous across hard mesh edges.
            // Siblings share a sampler/import contract. Region selection is continuous;
            // no square-cell ID, UV rotation or discontinuous derivative is introduced.
            float3 variantWeights(float2 world)
            {
                float2 p=world/_TextureVariants.x;
                p+=float2(noise(p*.73+19),noise(p*.81+43))-.5;
                float3 scores=float3(noise(p+float2(7,31)),noise(p+float2(53,11)),noise(p+float2(29,71)));
                float largest=max(scores.x,max(scores.y,scores.z));
                float3 weights=smoothstep(largest-_TextureVariants.y,largest,scores);
                return weights/max(dot(weights,1),.0001);
            }
            #define VARIANT_SAMPLE(role,smp,coord,world) (SAMPLE_TEXTURE2D(_##role##Tex,smp,coord).rgb*_##role##VariantGain.x*variantWeights(world).x + SAMPLE_TEXTURE2D(_##role##TexB,smp,coord).rgb*_##role##VariantGain.y*variantWeights(world).y + SAMPLE_TEXTURE2D(_##role##TexC,smp,coord).rgb*_##role##VariantGain.z*variantWeights(world).z)
            #define VARIANT_SAMPLE_GRAD(role,smp,coord,world,gx,gy) (SAMPLE_TEXTURE2D_GRAD(_##role##Tex,smp,coord,gx,gy).rgb*_##role##VariantGain.x*variantWeights(world).x + SAMPLE_TEXTURE2D_GRAD(_##role##TexB,smp,coord,gx,gy).rgb*_##role##VariantGain.y*variantWeights(world).y + SAMPLE_TEXTURE2D_GRAD(_##role##TexC,smp,coord,gx,gy).rgb*_##role##VariantGain.z*variantWeights(world).z)
            #define NATURAL_SAMPLE(role,smp,p,tile) VARIANT_SAMPLE(role,smp,(p).xz/(tile),(p).xz)
            // Oblique XZ basis retains two-dimensional detail on axis-aligned terrain.
            float3 naturalPosition(float3 p) { return float3(dot(p,float3(0.64863783,-0.57400305,0.49978942)),dot(p,float3(0.68211449,0.72972141,-0.04718577)),dot(p,float3(-0.33762227,0.37152008,0.86486070))); }
            // Detail projection has equal coverage on the three principal face axes.
            // The historical noise basis is retained for palette/geology stability;
            // its near-zero Z coverage must not stretch photographed cliff detail.
            float3 detailPosition(float3 p)
            {
                return float3(dot(p,float3(.70710678,0,-.70710678)),dot(p,float3(.57735027,.57735027,.57735027)),dot(p,float3(.40824829,-.81649658,.40824829)));
            }
            // A fixed oblique detail plane collapses when tangent to a cliff.
            // Use the best-covered world plane, retaining a single crisp image
            // except near axis ties. Variant regions stay independent of that choice.
            half3 slopeRockSample(float3 p,float3 normal,float tile,float blendWidth)
            {
                float3 coverage=abs(normal);
                float largest=max(coverage.x,max(coverage.y,coverage.z));
                float3 weights=smoothstep(largest-blendWidth,largest,coverage);
                weights/=max(dot(weights,1),.0001);
                float2 region=detailPosition(p).xz;
                half3 rock=0;
                if(weights.x>0)rock+=VARIANT_SAMPLE(Rock,sampler_RockTex,p.zy/tile,region)*weights.x;
                if(weights.y>0)rock+=VARIANT_SAMPLE(Rock,sampler_RockTex,p.xz/tile,region)*weights.y;
                if(weights.z>0)rock+=VARIANT_SAMPLE(Rock,sampler_RockTex,p.xy/tile,region)*weights.z;
                return rock;
            }
            float naturalNoise(float3 p,float scale)
            {
                p=naturalPosition(p);
                return noise(p.xz/scale)*.5+noise(p.zy/scale)*.25+noise(p.xy/scale)*.25;
            }
            float3 reliefNormal(float3 normal,float3 gradient)
            {
                // Screen derivatives can spike at quad/noise boundaries. Micro relief
                // must stay finite and bounded; it never changes the underlying surface.
                float3 slope=clamp(gradient*_ArtDetail.y*.1,-_ArtReliefLimit,_ArtReliefLimit);
                if(any(slope!=slope))return normal;
                slope*=min(1,_ArtReliefLimit/max(length(slope),.0001));
                return normalize(normal-slope);
            }
            // Ground and buried foundation edges share this exact material path.
            // This keeps color, deposit scale and crisp sibling detail continuous.
            float3 quarryGround(float3 p,float broad,float grain,float detail,float2 masks,float2 uv,float3 baseTint)
            {
                float3 surface=baseTint*(1+broad*_FoundryGrain.z+grain*_FoundryGrain.w);
                float rust=smoothstep(.35,.75,noise(p.xz/_FoundryGrain.x+13));
                float deposit=smoothstep(.25,.75,naturalNoise(p+float3(23,0,41),_FoundryGrain.x*.55));
                // Only ground roles use actual support Y; roads/pads/rocks/lava stay independent.
                float3 heightTint=p.y<=_FoundryHeightLevels.x
                    ?lerp(_FoundryLowTint.rgb,_FoundryRearTint.rgb,saturate(p.y/max(_FoundryHeightLevels.x,.0001)))
                    :lerp(_FoundryRearTint.rgb,_FoundryUpperTint.rgb,saturate((p.y-_FoundryHeightLevels.x)/max(_FoundryHeightLevels.y-_FoundryHeightLevels.x,.0001)));
                float heightStrength=_FoundryHeightLevels.y>0?_FoundryHeightStrength:0;
                surface=lerp(surface,heightTint*(1+broad*_FoundryGrain.z+grain*_FoundryGrain.w),heightStrength);
                // Hue comes from the height palette; retain deposit/grain modulation without warming the cool flanks.
                float3 mineral=lerp(float3(.82,.86,.93),float3(1.22,1.03,.82),rust);
                float3 ash=surface*lerp(mineral,dot(mineral,float3(.299,.587,.114)).xxx,heightStrength);
                ash=lerp(ash,ash*float3(.72,.76,.79),deposit*_FoundryVariation.x*.45);
                float3 slag=_RoadTint.rgb*(1+(broad*_FoundryGrain.z+grain*_FoundryGrain.w)*_FoundryReadability.y);
                float calibratedDetail=lerp(_EarthVariantGain.w,detail,_FoundryQuarry.x);
                float ashFinish=lerp(1,.35+calibratedDetail*2.2,_ArtDetail.x);
                float roadFinish=lerp(1,.35+calibratedDetail*2.2,_ArtDetail.x*_FoundryReadability.y);
                surface=lerp(ash*ashFinish,slag*roadFinish,masks.r*_FoundryQuarry.z);
                float2 routes=SAMPLE_TEXTURE2D(_FoundryRouteMask,sampler_FoundryRouteMask,uv).rg;
                // Broad flush aggregate wear follows the authored X-axis climb.
                // Uneven band edges and retained grain prevent a painted ladder.
                float wearPhase=p.x/max(.1,_FoundryRouteFinish.x)+(noise(p.xz/_FoundryGrain.y)-.5)*.18;
                float wearBand=smoothstep(.15,.75,sin(wearPhase*6.2831853)*.5+.5);
                float3 climb=_FoundryClimbTint.rgb*roadFinish*(1-wearBand*_FoundryRouteFinish.y);
                surface=lerp(surface,_FoundryConnectionTint.rgb*roadFinish,routes.g*_FoundryQuarry.w);
                surface=lerp(surface,climb,routes.r*_FoundryQuarry.w);
                surface=lerp(surface,_BasaltTint.rgb*float3(.91,.85,.78)*ashFinish,masks.g*.6);
                return surface;
            }
            #if defined(SPACEWARS_QA_TERRAIN_CACHE_READ) || defined(SPACEWARS_QA_TERRAIN_CACHE_KEY) || defined(SPACEWARS_QA_TERRAIN_CACHE_COVERAGE)
            bool TerrainCacheable()
            {
                return _CrossingsPalette.x>.5&&_YardObject<=.5&&_Dressing<.5&&
                    ((_SurfaceRole>.5&&_SurfaceRole<1.5)||(_SurfaceRole>3.5&&_SurfaceRole<4.5));
            }
            #endif

            #if defined(SPACEWARS_QA_TERRAIN_CACHE_READ) || defined(SPACEWARS_QA_TERRAIN_CACHE_COVERAGE)
            int _TerrainCacheMode;
            Texture2D<float4> _TerrainCacheSurface;
            Texture2D<float4> _TerrainCacheNormal;
            Texture2D<float4> _TerrainCachePosition;

            bool TerrainCacheHit(Varyings input, int2 pixel)
            {
                if(_TerrainCacheMode!=4||!TerrainCacheable())return false;
                float4 key=_TerrainCachePosition.Load(int3(pixel,0));
                float valid=all(key==float4(input.positionWS,_SurfaceRole))?1:0;
                return valid+QuadReadAcrossX(valid,pixel)+QuadReadAcrossY(valid,pixel)+
                    QuadReadAcrossDiagonal(valid,pixel)==4;
            }
            #endif

            #if defined(SPACEWARS_QA_TERRAIN_CACHE_COVERAGE)
            half4 frag(Varyings input):SV_Target
            {
                if(_TerrainCacheMode==7)return half4(_SurfaceRole,_Dressing,_YardObject,1);
                if(!TerrainCacheable())return 0;
                return TerrainCacheHit(input,int2(input.positionCS.xy))?half4(0,1,0,1):half4(1,0,0,1);
            }
            #elif defined(SPACEWARS_QA_TERRAIN_CACHE_KEY)
            float4 frag(Varyings input, uint coverage:SV_Coverage):SV_Target
            {
                return coverage==15u&&TerrainCacheable()?float4(input.positionWS,_SurfaceRole):0;
            }
            #else
            #if defined(SPACEWARS_QA_TERRAIN_CACHE_READ)
            float4 frag(Varyings input):SV_Target
            #else
            half4 frag(Varyings input):SV_Target
            #endif
            {
                float2 uv=input.positionWS.xz/(2*_FogBounds.xy)+.5;
                half fog=SAMPLE_TEXTURE2D(_FogMask,sampler_FogMask,uv).r;
                float3 normal=normalize(input.normalWS);
                float foundationReflection=0;
                float matchTime=_MatchAnimationTime>=0?_MatchAnimationTime:_Time.y;
                #if defined(SPACEWARS_QA_TERRAIN_CACHE_READ)
                half3 surface;
                float highlight=0;
                half3 emission=0;
                float3 eye=GetWorldSpaceNormalizeViewDir(input.positionWS);
                bool yardObject=_YardObject>.5;
                float yardSheen=0,yardFocus=1;
                int2 pixel=int2(input.positionCS.xy);
                UNITY_BRANCH
                if(TerrainCacheHit(input,pixel))
                {
                    surface=_TerrainCacheSurface.Load(int3(pixel,0)).rgb;
                    normal=_TerrainCacheNormal.Load(int3(pixel,0)).rgb;
                }
                else
                {
                #endif
                // Map-wide world coordinates: no mesh IDs, tiled palette cells or UV seams.
                float regionWarp=(noise(input.positionWS.xz/_CrossingsRegion.y+float2(17,43))-.5)*2*_CrossingsRegion.x;
                float frontier=smoothstep(-_CrossingsPalette.w*.5,_CrossingsPalette.w*.5,
                    dot(input.positionWS.xz,_CrossingsPalette.yz)+regionWarp);
                float4 infrastructure=SAMPLE_TEXTURE2D(_ConstructionMask,sampler_ConstructionMask,uv);
                half3 roadTint=lerp(_RoadTint.rgb,_CrossingsDustB.rgb,frontier*_CrossingsPalette.x);
                #if defined(SPACEWARS_QA_TERRAIN_CACHE_READ)
                surface=_BaseColor.rgb;
                #else
                half3 surface=_BaseColor.rgb;
                #endif
                if(_SurfaceRole < -1.5)
                {
                    float3 p=input.positionWS;
                    bool canyonRock=_SurfaceRole < -2.5;
                    float3 albedo;
                    float mean;
                    if(canyonRock){
                        float2 tile=MapDetailPlane(p,normal)/_ArtTiles.y;
                        albedo=VARIANT_SAMPLE(Rock,sampler_RockTex,tile,p.xz);
                        mean=_RockVariantGain.w;
                    }else{
                        albedo=VARIANT_SAMPLE(Earth,sampler_EarthTex,p.xz/_ArtTiles.x,p.xz);
                        mean=_EarthVariantGain.w;
                    }
                    float grain=dot(albedo,float3(.2126,.7152,.0722))/mean-1;
                    surface*=1+grain/(1+abs(grain));
                }
                // Open AI test field: exactly one albedo, without procedural dressing.
                else if(_SurfaceRole<-.5)surface*=SAMPLE_TEXTURE2D(_EarthTex,sampler_EarthTex,input.positionWS.xz/8).rgb;
                #if !defined(SPACEWARS_QA_TERRAIN_CACHE_READ)
                float highlight=0;
                half3 emission=0;
                float3 eye=GetWorldSpaceNormalizeViewDir(input.positionWS);
                #endif
                float shore=SAMPLE_TEXTURE2D(_ShoreMask,sampler_ShoreMask,uv).r*_ShoreSettings.z;
                // Fixed role IDs match ThreeCrossingsWorld; thresholds and projection axes are not art parameters.
                if(_SurfaceRole>.5&&_SurfaceRole<5.5)
                {
                    // Dominant-plane projection gives vertical cliff faces grain as well.
                    float2 plane=abs(normal.y)>.5?input.positionWS.xz:abs(normal.x)>abs(normal.z)?input.positionWS.zy:input.positionWS.xy;
                    float broad=noise(plane/_SurfaceNoise.x)-.5;
                    float grain=noise(plane/_SurfaceNoise.z)-.5;
                    bool natural=_SurfaceRole<1.5||(_SurfaceRole>3.5&&_SurfaceRole<4.5);
                    bool quietGround=_CrossingsPalette.x>.5&&_CrossingsGroundDetail.x>.5&&_SurfaceRole<1.5&&_Dressing<.5;
                    float groundReliefScale=1;
                    float relayBlend=0, relayRuts=0;
                    if(natural)
                    {
                        float3 p=input.positionWS;
                        broad=naturalNoise(p,_SurfaceNoise.x)-.5;
                        grain=naturalNoise(p,_SurfaceNoise.z)-.5;
                        float variation=(naturalNoise(p,_NaturalBlend.z)-.5)*2;
                        float width=_NaturalBlend.x*(1+variation*_NaturalBlend.y);
                        float height=p.y-_NaturalBlend.w;
                        float road=SAMPLE_TEXTURE2D(_RoadMask,sampler_RoadMask,uv).r;
                        if (_CrossingsRelayRoad.y > 0 && _SurfaceRole < 1.5 && _Dressing < .5)
                        {
                            float2 local = float2(abs(p.x) - _CrossingsRelayRoad.x, p.z);
                            float radius = _CrossingsRelayRoad.y;
                            float dist = length(local);
                            float shoulder = _CrossingsRelayRoad.z;
                            float edgeNoise = (noise(p.xz * .9) - .5) * shoulder;
                            relayBlend = 1 - smoothstep(1.4 * radius, 2.3 * radius, dist);

                            // The two bank approaches feed the turning circle from opposite ends.
                            float laneX = .47 * radius * smoothstep(.48 * radius, 1.4 * radius, abs(local.y));
                            float across = abs(local.x - laneX);
                            float circleDepth = radius - dist;
                            float laneDepth = .5 * _CrossingsRelayRoad.w + shoulder - across;
                            float coverage = smoothstep(-1.35 * shoulder, 1.35 * shoulder, max(circleDepth, laneDepth) + edgeNoise);
                            road = lerp(road, coverage, relayBlend);

                            float wheelOffset = .5 * _CrossingsRelayRuts.x;
                            float rutWidth = 1.45 * _CrossingsRelayRuts.y;
                            float wobble = edgeNoise * .22;
                            float circularRuts = abs(abs(dist - .70 * radius + wobble) - wheelOffset);
                            float laneRuts = abs(across - wheelOffset + wobble);
                            float approach = smoothstep(.40 * radius, .82 * radius, abs(local.y));
                            relayRuts = max(1 - smoothstep(0, rutWidth, circularRuts),
                                approach * (1 - smoothstep(0, rutWidth, laneRuts)));
                        }
                        // Break up feathered dirt edges without introducing a hard threshold.
                        float roadEdgeNoise=(naturalNoise(p+float3(29,0,47),6.5)-.5)*2;
                        float crossingsRoadEdgeNoise=_CrossingsPalette.x>.5?roadEdgeNoise*_CrossingsRoadFinish.w:0;
                        road=smoothstep(0,1,saturate(road+variation*_NaturalBlend.y*road*(1-road)*2+crossingsRoadEdgeNoise*road*(1-road)*2));
                        road*=1-smoothstep(0,width,abs(height));
                        // Roads cover the loading apron, including its later dust/contact finish.
                        // Only the local render sample changes; placement masks remain authoritative.
                        if(_CrossingsPalette.x>.5&&_SurfaceRole<1.5&&_Dressing<.5)infrastructure.g*=1-road;
                        half3 soil=lerp(_GroundTint.rgb*(1+broad*_SurfaceNoise.y*2),_RoadTint.rgb*(1+broad*_SurfaceNoise.y),road);
                        float3 texturePosition=detailPosition(p);
                        half3 earth=VARIANT_SAMPLE(Earth,sampler_EarthTex,p.xz/_ArtTiles.x,texturePosition.xz);
                        // One continuous geological field, shared by soil and cliffs. No corner masks.
                        float exposure=naturalNoise(p,_Geology.x)*.65+naturalNoise(p+float3(19,0,7),_Geology.x*.37)*.35;
                        float oxidation=smoothstep(.40,.60,exposure+(_Geology.y-.5)*.7);
                        oxidation=lerp(oxidation,saturate(frontier+(exposure-.5)*.18),_CrossingsPalette.x);
                        half3 geology=lerp(_BasaltTint.rgb,_RustTint.rgb,oxidation);
                        soil=lerp(geology*1.2,_RoadTint.rgb,road)*(1+broad*_SurfaceNoise.y);
                        if(_CrossingsPalette.x>.5)
                        {
                            half3 mineral=lerp(_GroundTint.rgb,_CrossingsDustB.rgb,frontier);
                            soil=lerp(lerp(geology*1.12,mineral,.55),roadTint,road)*(1+broad*_SurfaceNoise.y);
                        }
                        if(_CrossingsPalette.x>.5)
                        {
                            float shoulder=smoothstep(.03,.55,road)*(1-smoothstep(.55,.97,road));
                            float core=smoothstep(.55,.95,road);
                            half3 roadShoulder=lerp(soil,_GroundTint.rgb,_CrossingsRoadFinish.y);
                            soil=lerp(soil,roadShoulder,shoulder);
                            soil*=1-core*_CrossingsRoadFinish.x;
                        }
                        earth=dot(earth,half3(.2126,.7152,.0722)).xxx;
                        float groundDetail=_ArtDetail.x;
                        float fineGrain=_SurfaceNoise.w;
                        if(quietGround)
                        {
                            float footDistance=SAMPLE_TEXTURE2D(_RockMask,sampler_RockMask,uv).r*_ShoreSettings.z;
                            float footDetail=1-smoothstep(0,_CrossingsRockFoot.z,footDistance);
                            groundReliefScale=lerp(_CrossingsGroundDetail.y,_CrossingsGroundDetail.z,footDetail);
                            groundDetail*=groundReliefScale;
                            fineGrain*=_CrossingsGroundDetail.w;
                        }
                        soil*=(1+grain*fineGrain)*lerp(1,clamp(earth/.18,.35,2),groundDetail*lerp(1,_CrossingsGroundDetail.y,road));
                        if (relayBlend > 0)
                        {
                            // Compacted warm earth retains fine gravel between the worn wheel beds.
                            float grit = dot(earth, half3(.2126,.7152,.0722));
                            float textureTone = clamp(grit / .18, .55, 1.6);
                            half3 packed = roadTint * half3(.82,.74,.67) * lerp(.83,1.03,saturate(textureTone - .4));
                            float brokenWear = lerp(.48,1,noise(p.xz * 2.4));
                            soil = lerp(soil, packed * (1 - .42 * brokenWear * relayRuts), road * relayBlend);
                        }
                        half3 rock=NATURAL_SAMPLE(Rock,sampler_RockTex,texturePosition,_ArtTiles.y);
                        if(_CrossingsPalette.x>.5&&_CrossingsRockProjection.x>.5&&_SurfaceRole>3.5)
                            rock=slopeRockSample(p,normal,_ArtTiles.y,_CrossingsRockProjection.y);
                        float rockDetail=dot(rock,half3(.2126,.7152,.0722));
                        rock=geology*lerp(1,clamp(rockDetail/.18,.45,1.65),_ArtDetail.x)*_SurfaceExtras.y;
                        float strata=sin((p.y+naturalNoise(p,5)*1.4+p.x*.055+p.z*.025)/_Geology.z*6.283);
                        float seam=pow(saturate(strata),8);
                        rock*=1-seam*_Geology.w;
                        rock*=.85+.3*naturalNoise(p,1.8);
                        float distance=SAMPLE_TEXTURE2D(_RockMask,sampler_RockMask,uv).r*_ShoreSettings.z;
                        float foot=.5*(1-smoothstep(0,width,distance));
                        if(_SurfaceRole>3.5)foot=.5+.5*smoothstep(0,width,max(0,height));
                        float bank=.5*(1-smoothstep(0,width,shore))+.5*smoothstep(0,width,max(0,-height));
                        float stone=_Dressing>.5?1:saturate(max(foot,bank));
                        float moss=smoothstep(.3,.7,naturalNoise(p,_ArtTiles.y))*_ArtDetail.z;
                        rock=lerp(rock,soil*.8,moss);
                        surface=lerp(soil,rock,stone);
                        if(quietGround)
                        {
                            // Reuse authoritative geological-foot distances and existing
                            // scree contact masks. No new scatter or gameplay geometry.
                            float freeGround=(1-road)*(1-infrastructure.g)*smoothstep(.5,.9,normal.y);
                            float fragments=SAMPLE_TEXTURE2D(_WeatheringMask,sampler_WeatheringMask,uv).g;
                            float band=1-smoothstep(0,_CrossingsRockFoot.z,distance);
                            float patch=smoothstep(.35,.65,naturalNoise(p,_CrossingsFootPatch));
                            float dust=band*lerp(patch,1,fragments)*_CrossingsRockFoot.w*freeGround;
                            half3 mineralDust=lerp(_GroundTint.rgb,roadTint,.6)*(1+broad*_SurfaceNoise.y);
                            surface=lerp(surface,mineralDust,dust);
                            float contact=max(1-smoothstep(0,_CrossingsRockFoot.x,distance),fragments*band);
                            surface*=1-contact*_CrossingsRockFoot.y*freeGround;
                        }
                        surface*=1-(1-smoothstep(0,_ArtDetail.w,shore))*.28;
                        if(_CrossingsPalette.x>.5&&_SurfaceRole<1.5&&_Dressing<.5)
                        {
                            half3 slab=VARIANT_SAMPLE(Concrete,sampler_ConcreteTex,plane/_ArtTiles.z,input.positionWS.xz);
                            float finish=dot(slab,half3(.2126,.7152,.0722));
                            half3 yard=_CrossingsMinePad.xxx*lerp(1,clamp(finish/.35,.7,1.3),_ArtDetail.x);
                            yard*=1-joints(plane,_Concrete.yy,_Concrete.z)*_Concrete.w;
                            yard*=1-infrastructure.b*_CrossingsMinePad.y;
                            // Inset service lines sit on the yard, never form arbitrary ground decals.
                            yard*=1-infrastructure.a*_CrossingsConstruction.z;
                            surface=lerp(surface,yard,infrastructure.g);
                        }

                    }
                    else if(_SurfaceRole<2.5)
                    {
                        float joint=joints(plane,_Concrete.yy,_Concrete.z);
                        surface=_Concrete.xxx*(1+broad*_SurfaceNoise.w+grain*_SurfaceNoise.w)*(1-joint*_Concrete.w);
                        half3 concrete=VARIANT_SAMPLE(Concrete,sampler_ConcreteTex,plane/_ArtTiles.z,input.positionWS.xz);
                        if(_CrossingsPalette.x>.5)concrete=dot(concrete,half3(.2126,.7152,.0722)).xxx;
                        if(_CrossingsPalette.x>.5)
                        {
                            // Calibrated sibling mean preserves pores/cracks around the base value.
                            // A fixed divisor and clipped range washed out the authored fine albedo.
                            float mean=max(_ConcreteVariantGain.w,.02);
                            half3 finish=clamp(1+(concrete-mean)*_CrossingsInfrastructure.z/mean,.35,2);
                            surface*=lerp(1,finish,_ArtDetail.x);
                        }
                        else surface*=lerp(1,clamp(concrete/.35,.5,1.5),_ArtDetail.x);
                        // Flush service plates and paired rails are surface markings, never obstacles.
                        float2 bay=abs(frac(plane/12+.5)-.5)*12;
                        float edging=(1-smoothstep(.08,.16,abs(bay.x-4.8)))*step(1.2,bay.y);
                        float plate=step(bay.x,1.3)*step(bay.y,2.5);
                        if(_CrossingsPalette.x<.5)surface=lerp(surface,surface*.62,plate*.5);
                        float markingWear=_CrossingsPalette.x>.5?smoothstep(.30,.76,noise(plane/.55))*.6:1;
                        surface=lerp(surface,half3(.28,.20,.075),edging*.65*markingWear);
                        if(_CrossingsPalette.x>.5)
                        {
                            // Flush steel ties follow existing concrete joints; no extra mesh/collision.
                            float reinforcement=joints(plane,_Concrete.yy,_CrossingsConstruction.x);
                            half3 steel=VARIANT_SAMPLE(Steel,sampler_SteelTex,plane/_ArtTiles.w,input.positionWS.xz);
                            float steelDetail=dot(steel,half3(.2126,.7152,.0722));
                            half3 metal=_Metal.xxx*clamp(steelDetail/.18,.65,1.45);
                            float age=noise(plane/_Concrete.y+float2(31,19));
                            metal=lerp(metal,metal*half3(1.14,.88,.69),age*_CrossingsConstruction.y);
                            surface=lerp(surface,metal,reinforcement*.45);
                            surface*=1-_CrossingsConstruction.y*smoothstep(.32,.78,age);
                            half3 frame=_CrossingsInfrastructure.xxx*(.92+.08*steelDetail);
                            surface=lerp(surface,frame,infrastructure.r*.9);

                        }
                        if(_CrossingsYard.x>.5)
                        {
                            float2 center=(_PlatformBounds.xy+_PlatformBounds.zw)*.5;
                            float2 local=abs(input.positionWS.xz-center);
                            float2 extent=(_PlatformBounds.zw-_PlatformBounds.xy)*.5;
                            float edge=min(extent.x-local.x,extent.y-local.y);
                            float gravel=1-smoothstep(.15,_CrossingsYard.y,edge+naturalNoise(input.positionWS,3)*.65);
                            float lane=1-smoothstep(_CrossingsYard.z*.5,_CrossingsYard.z*.5+.06,min(local.x,local.y));
                            float earth=dot(VARIANT_SAMPLE(Earth,sampler_EarthTex,input.positionWS.xz/_ArtTiles.x,detailPosition(input.positionWS).xz),half3(.2126,.7152,.0722));
                            half3 dust=_GroundTint.rgb*lerp(.9,1.12,saturate(earth*2));
                            surface=lerp(surface,dust,gravel*.88);
                            surface=lerp(surface,surface*(1-_CrossingsYard.w),lane*(1-gravel*.6));
                            // Long flush expansion strips, without a raised metal tray.
                            surface*=1-joints(plane,float2(6,8),_Concrete.z)*_Concrete.w*.5;
                        }
                    }
                    else if(_SurfaceRole<3.5)
                    {
                        float seam=joints(plane,_Metal.yz,_Concrete.z);
                        float brush=noise(plane/float2(_SurfaceNoise.z,_Metal.y))-.5;
                        surface=_Metal.xxx*(1+brush*_SurfaceExtras.x)*(1-seam*_Metal.w);
                        half3 steel=VARIANT_SAMPLE(Steel,sampler_SteelTex,plane/_ArtTiles.w,input.positionWS.xz);
                        if(_PlatformSteel.x>.5)
                        {
                            // Fabricated zones occupy whole sheets. Their boundaries use the
                            // same integer panel coordinates as joints(), never a noise mask.
                            float2 sheet=floor(input.positionWS.xz/_Metal.yz);
                            float2 first=floor(_PlatformBounds.xy/_Metal.yz);
                            float2 last=ceil(_PlatformBounds.zw/_Metal.yz)-1;
                            float2 middle=floor((first+last)*.5);
                            float lanePanels=max(1,round(_PlatformSteel.y));
                            float2 lane=step(middle-floor(lanePanels*.5),sheet)*(1-step(middle+ceil(lanePanels*.5),sheet));
                            float treadZone=max(lane.x,lane.y);
                            float2 edgeDistance=min(sheet-first,last-sheet);
                            float border=(1-step(1,min(edgeDistance.x,edgeDistance.y)))*(1-treadZone);
                            float3 weights=float3(1-treadZone-border,treadZone,border);
                            float2 uvSteel=plane/_ArtTiles.w;
                            half3 clean=SAMPLE_TEXTURE2D(_SteelTex,sampler_SteelTex,uvSteel).rgb*_SteelVariantGain.x;
                            half3 tread=SAMPLE_TEXTURE2D(_SteelTexB,sampler_SteelTex,uvSteel).rgb*_SteelVariantGain.y;
                            half3 worn=SAMPLE_TEXTURE2D(_SteelTexC,sampler_SteelTex,uvSteel).rgb*_SteelVariantGain.z;
                            float contrast=_PlatformSteel.z;
                            clean*=1+contrast*.65;
                            tread*=half3(.91,.98,1.05)*(1-contrast*.35);
                            worn*=lerp(half3(1,1,1),half3(1.18,.92,.72),contrast)*(1-contrast*.7);
                            steel=clean*weights.x+tread*weights.y+worn*weights.z;
                            // Alternating diagonal raised ribs, analytically antialiased at distance.
                            float2 cell=floor(plane/.42),local=frac(plane/.42)-.5;
                            float parity=fmod(abs(cell.x+cell.y),2);
                            float diagonal=abs(local.x+(parity<1?local.y:-local.y));
                            float aa=max(fwidth(diagonal),.015);
                            float rib=(1-smoothstep(.055-aa,.055+aa,diagonal))*(1-smoothstep(.27,.39,max(abs(local.x),abs(local.y))));
                            steel*=1+weights.y*_PlatformSteel.w*(rib*2-.2);
                        }
                        surface*=lerp(1,clamp(steel/.2,.35,1.8),_ArtDetail.x);
                        // Fine tread ridges and paired fasteners repeat inside the existing panel layout.
                        float2 panel=frac(plane/_Metal.yz+.5);
                        float2 boltDistance=abs(panel-.5);
                        float bolt=1-smoothstep(.01,.023,length(boltDistance-float2(.40,.40)));
                        surface=lerp(surface,surface*1.7,bolt);
                        Light main=GetMainLight();
                        highlight=pow(saturate(dot(reflect(-main.direction,normal),eye)),_SurfaceExtras.w)*_SurfaceExtras.z*(1-seam);
                    }
                    else
                    {
                        // Strict opt-in from the Crossings map adapter. Other map water is unchanged.
                        if(_CrossingsHydro.x>.5)
                        {
                            Light main=GetMainLight();
                            float waterClock=_CrossingsHydroExtent.z>.5?_CrossingsHydroExtent.w:matchTime;
                            float2 w=input.positionWS.xz;
                            float t=waterClock*_CrossingsHydro.w*(_WaterMotion.y/.35);
                            float2 flow=w*(2.975/_WaterMotion.x)+float2(noise(w*.21)*.6,t*.8);
                            float current=noise(flow*.45),fine=noise(flow*5.3+float2(t*.11,0));
                            float depth=saturate(shore/(_ShoreSettings.x*1.6));
                            surface=lerp(_WaterShallow.rgb*.72,_WaterDeep.rgb*.90,depth);
                            // Fine broken caustics with advected domain warp, separate from broad depth.
                            float warp=noise(flow*1.7)*1.4;
                            float ridge=abs(noise(flow*4.7+warp)-.51);
                            float ripple=(1-smoothstep(.015,.05,ridge))*smoothstep(.42,.68,fine);
                            surface+=half3(.016,.052,.044)*ripple*(1-depth*.55);
                            surface*=.90+.20*current;
                            float center=noise(flow*2.1);
                            float sx=(noise((flow+float2(.06,0))*2.1)-center)/.06;
                            float sz=(noise((flow+float2(0,.06))*2.1)-center)/.06;
                            normal=normalize(float3(-sx*_WaterMotion.z*.8,1,-sz*_WaterMotion.z*.8));
                            float fres=pow(1-saturate(dot(normal,eye)),4);
                            surface=lerp(surface,half3(.20,.31,.33),_WaterMotion.w*(.36+fres));
                            float downstream=_CrossingsHydro.y-w.y;
                            float tail=exp(-abs(downstream-_CrossingsHydroExtent.y)*.7)*step(0,downstream);
                            tail*=1-smoothstep(_CrossingsHydroExtent.x-1,_CrossingsHydroExtent.x+1,abs(w.x));
                            float turbulence=noise(flow*8.9)*.65+noise(flow*19.1)*.35;
                            float churn=smoothstep(.50,.72,turbulence)*tail*(.45+.55*noise(flow*2.1));
                            float coast=(1-smoothstep(.05,.65,shore))*smoothstep(.54,.76,fine);
                            surface=lerp(surface,half3(.40,.63,.59),saturate(churn*_CrossingsHydro.z+coast*.4*_ShoreSettings.y));
                            float falling=_Dressing>1.5?1:0;
                            float2 fallingFlow=float2(w.x*9+noise(float2(input.positionWS.y*.9,t*.3))*.8,input.positionWS.y*.9+t*4);
                            float streak=smoothstep(.59,.83,noise(fallingFlow));
                            float fallFine=noise(float2(w.x*26,input.positionWS.y*7+t*6));
                            half3 cascade=_WaterDeep.rgb*1.1+_WaterShallow.rgb*(.18+streak*.6)+fallFine*.025;
                            // Travel is encoded in the privately generated cascade vertex alpha.
                            float foot=smoothstep(.68,.98,input.color.a);
                            cascade=lerp(cascade,surface,foot*.92);
                            surface=lerp(surface,cascade,falling);
                            // Analytic continuous flow normal prevents triangle-sized specular facets on the curved sheet.
                            float drop=max(.1,(-.65-input.positionWS.y)/max(.01,input.color.a));
                            float3 cascadeNormal=normalize(float3(0,_CrossingsHydroExtent.y,-drop*1.6*pow(max(.001,input.color.a),.375)));
                            normal=normalize(lerp(normal,cascadeNormal,falling));
                            highlight=pow(saturate(dot(normal,normalize(main.direction+eye))),64)*_WaterMotion.w*1.28;
                        }
                        else
                        {
                        float2 p=input.positionWS.xz/_WaterMotion.x;
                        float time=matchTime*_WaterMotion.y;
                        float warp=noise(p*.37+time*.03)*5;
                        float a=dot(p,float2(.8,.6))*6.283-time+warp;
                        float b=dot(p,float2(-.6,.8))*9.17+time*.73+noise(p*.61-time*.025)*4;
                        float c=dot(p,float2(.93,-.37))*17.3-time*1.27;
                        float2 slope=float2(.8,.6)*cos(a)+float2(-.6,.8)*cos(b)*.45+float2(.93,-.37)*cos(c)*.18;
                        normal=normalize(float3(-slope.x*_WaterMotion.z,1,-slope.y*_WaterMotion.z));
                        float shallow=1-smoothstep(0,_ShoreSettings.x,shore);
                        surface=lerp(_WaterDeep.rgb,_WaterShallow.rgb,shallow);
                        surface*=1+.025*(sin(a)+sin(b)*.4);
                        float foam=(1-smoothstep(.05,_ShoreSettings.x*.27,shore))*smoothstep(.40,.72,noise(p*2+time*.1));
                        surface=lerp(surface,_WaterShallow.rgb+half3(.25,.25,.23),foam*_ShoreSettings.y);
                        float fresnel=pow(1-saturate(dot(normal,eye)),4);
                        float cloud=noise(input.positionWS.xz/18+float2(time*.015,0));
                        surface=lerp(surface,half3(.35,.48,.52)*( .8+cloud*.4),_WaterMotion.w*(.22+fresnel*.78));
                        Light main=GetMainLight();
                        highlight=pow(saturate(dot(normal,normalize(main.direction+eye))),96)*_WaterMotion.w;
                        }

                    }
                    if(_Dressing>.5)surface*=input.color.rgb;
                    if(_Dressing>2.5)surface*=2; // Wreck vertex paints define authored material separation.
                    if(_SurfaceRole<4.5)
                    {
                        float4 weather=SAMPLE_TEXTURE2D(_WeatheringMask,sampler_WeatheringMask,uv);
                        weather.b *= 1-relayBlend;
                        float2 wind=float2(cos(_Weathering.z),sin(_Weathering.z));
                        float2 dustUV=float2(dot(input.positionWS.xz,wind),dot(input.positionWS.xz,float2(-wind.y,wind.x)));
                        float grit=noise(dustUV/float2(2.7,.45));
                        float dust=saturate(weather.r*(.6+.7*grit))*_Weathering.y*smoothstep(.3,.85,normal.y);
                        if(_CrossingsPalette.x>.5){dust=min(dust,_CrossingsInfrastructure.y);dust*=1-weather.b*_CrossingsConstruction.w;dust*=1-infrastructure.r*.65;}
                        if(_Dressing>.5)dust*=.35;
                        if((_SurfaceRole>1.5&&_SurfaceRole<3.5)||(_SurfaceRole<1.5&&infrastructure.g>.01&&_CrossingsPalette.x>.5))
                        {
                            half3 sand=roadTint*(.82+.22*grit);
                            // Keep construction seams readable through the deposit.
                            surface=lerp(surface,sand,dust);highlight*=1-dust;
                        }
                        surface*=1-weather.g*_ContactShade*smoothstep(.2,.85,normal.y);
                        surface*=1-weather.b*_Weathering.w*smoothstep(.3,.85,normal.y);
                        if(_CrossingsPalette.x>.5&&_Dressing<.5)
                        {
                            // Broad tire polishing remains legible at normal zoom; tread is restrained.
                            float traffic=weather.b*_CrossingsConstruction.z*smoothstep(.3,.85,normal.y);
                            if(natural)traffic*=_CrossingsRoadFinish.z;
                            surface*=1-traffic*(.4+.35*weather.a);
                            if(_SurfaceRole>1.5&&_SurfaceRole<3.5)
                                surface=lerp(surface,surface*half3(1.06,1.04,1.01),traffic*.5);
                        }

                        // World-space micro relief, no displacement or collision changes.
                        float rough=natural?naturalNoise(input.positionWS,_SurfaceNoise.z):noise(plane/_SurfaceNoise.z);
                        float3 dx=ddx(input.positionWS),dy=ddy(input.positionWS);
                        float3 r1=cross(dy,normal),r2=cross(normal,dx);
                        float determinant=dot(dx,r1);
                        float3 gradient=(r1*ddx(rough)+r2*ddy(rough))*sign(determinant)/max(abs(determinant),.00001);
                        normal=reliefNormal(normal,gradient*groundReliefScale);
                    }
                }
                // Fixed content role contract: 6 ash, 7 gravel, 8 concrete, 9 slag, 10 basalt, 11 lava.
                if(_SurfaceRole>5.5)
                {
                    float3 p=input.positionWS;
                    if(_SurfaceRole>=7.5&&_SurfaceRole<8.5)p.y-=.006; // Shared foundation mesh lift.
                    float3 reliefDx=ddx(p),reliefDy=ddy(p);
                    float broad=noise(p.xz/_FoundryGrain.x)-.5;
                    float grain=noise((p.xz+p.y)/_FoundryGrain.y)-.5;
                    float3 projected=detailPosition(p);
                    // Horizontal surfaces keep equal texel density along both map axes.
                    // The rotated coordinates still choose the same material variant.
                    float3 earth=VARIANT_SAMPLE(Earth,sampler_EarthTex,p.xz/_ArtTiles.x,projected.xz);
                    float3 rockTexture;
                    if(_SurfaceRole>=9.5&&_SurfaceRole<10.5)
                        rockTexture=slopeRockSample(p,normal,_ArtTiles.y,_TextureVariants.y);
                    else
                        rockTexture=VARIANT_SAMPLE(Rock,sampler_RockTex,p.xz/_ArtTiles.y,projected.xz);
                    float2 plane=abs(normal.y)>.5?p.xz:abs(normal.x)>abs(normal.z)?p.zy:p.xy;
                    surface=_BaseColor.rgb*(1+broad*_FoundryGrain.z+grain*_FoundryGrain.w);
                    float detail=dot(earth,float3(.299,.587,.114));
                    if(_SurfaceRole<7.5)
                    {
                        // Suppress ruler-straight lighting edges of shallow authored
                        // support triangles without altering terrain, ramps or rock normals.
                        if(normal.y>.75)normal=normalize(lerp(normal,float3(0,1,0),_FoundryVariation.z));
                        float2 masks=SAMPLE_TEXTURE2D(_RoadMask,sampler_RoadMask,uv).rg;
                        surface=quarryGround(p,broad,grain,detail,masks,uv,_BaseColor.rgb);
                        detail*=lerp(1,_FoundryReadability.y,masks.r);
                    }
                    else if(_SurfaceRole<8.5)
                    {
                        // Concrete finish uses luminance rather than the inherited warm
                        // tile color, and no regular tiled joint grid. Sibling regions
                        // keep broad wear irregular while retaining fine fractures.
                        float3 concrete=NATURAL_SAMPLE(Concrete,sampler_ConcreteTex,projected,_ArtTiles.z);
                        float wear=dot(concrete,float3(.299,.587,.114));
                        surface=_BaseColor.rgb*lerp(1,clamp(.82+wear*.45+(wear-_ConcreteVariantGain.w)*_TextureVariants.z,.35,2),_ArtDetail.x);
                        float2 padPoint=p.xz-_FoundryPadBounds.xy;
                        float2 local=abs(padPoint);
                        // Exact inward distance for the fixed six-sided circumscribed
                        // polygon (diagonal slope 1/2), or the unchanged square sites.
                        float edge=_FoundryPadBounds.z-max(local.x,local.y);
                        if(_FoundryPadBounds.w>.5&&_FoundryPadBounds.w<1.5)
                            edge=min(_FoundryPadBounds.z-local.y,(_FoundryPadBounds.z-local.x-local.y*.5)/sqrt(1.25));
                        if(_FoundryPadBounds.w>1.5)
                            edge=min(min(_FoundryYardShape.x-local.x,_FoundryYardShape.y-local.y),
                                (_FoundryYardShape.x+_FoundryYardShape.y-_FoundryYardShape.z-local.x-local.y)/sqrt(2));
                        float drift=noise(p.xz/_FoundryPadFinish.y+float2(17,43));
                        float sand=1-smoothstep(0,_FoundryPadFinish.x*(.3+1.4*drift),max(0,edge));
                        float approach=SAMPLE_TEXTURE2D(_RoadMask,sampler_RoadMask,uv).b;
                        sand*=1-approach;
                        // Four large pours with staggered T joints, not a repeated tile grid.
                        // Fixed thirds define this topology; artist-controlled widths/contrast
                        // do not affect the authored outline, slots or road clearance.
                        float split=_FoundryPadBounds.z/3;
                        float row=padPoint.y+split;
                        float column=padPoint.x-(row>0?split:-split);
                        float jointDistance=min(abs(row),abs(column));
                        float aa=max(fwidth(jointDistance),.001);
                        float joint=1-smoothstep(_FoundryPadPours.x*.5-aa,_FoundryPadPours.x*.5+aa,jointDistance);
                        float bay=(row>0?(column>0?.25:-.5):(column>0?.5:-.25));
                        surface*=1+bay*_FoundryPadPours.z*_FoundryPadCenter;
                        surface*=1-joint*_FoundryPadPours.y*_FoundryPadCenter;
                        float age=1-smoothstep(0,_FoundryPadAge.x*(.5+drift),max(0,edge));
                        age*=lerp(.35,1,drift)*(1-approach);
                        surface*=1-age*_FoundryPadAge.y;
                        float entry=approach*(1-smoothstep(0,_FoundryReadability.z,max(0,edge)));
                        surface*=1-entry*_FoundryReadability.w;
                        float sandGrain=noise(p.xz/_FoundryGrain.y)-.5;
                        float3 sandColor=_FoundrySandTint.rgb*(1+grain*_FoundryGrain.w+broad*_FoundryGrain.z);
                        surface=lerp(surface,sandColor,sand);
                        // Clipped foundation corners read as a separate industrial slab,
                        // rather than a round painted shadow beneath the building.
                        float centerDistance=max(max(local.x,local.y),(local.x+local.y)/sqrt(2));
                        float center=1-smoothstep(_FoundryPadFinish.z-_FoundryPadFinish.w,_FoundryPadFinish.z+_FoundryPadFinish.w,centerDistance);
                        float centerDetail=dot(rockTexture,float3(.299,.587,.114));
                        float3 foundation=_FoundryCenterValue.xxx*(.5+centerDetail*1.8)*(1+broad*_FoundryGrain.z+grain*_FoundryGrain.w);
                        surface=lerp(surface,foundation,center*_FoundryPadCenter);
                        detail=lerp(wear,sandGrain+.5,sand);
                        detail=lerp(detail,centerDetail,center*_FoundryPadCenter);
                        if(_FoundryPadBounds.w>.5&&_FoundrySteel.x>0)
                        {
                            // Large staggered structural plates, clipped by the unchanged
                            // foundation mesh. No extra meshes, materials, seams or colliders.
                            float size=max(_FoundrySteel.y,.1);
                            float rowId=floor(padPoint.y/size);
                            float2 platePoint=float2(padPoint.x+fmod(abs(rowId),2)*size*.5,padPoint.y);
                            float2 cell=floor(platePoint/size),within=frac(platePoint/size)*size;
                            float2 toEdge=min(within,size-within);
                            float seamDistance=min(toEdge.x,toEdge.y);
                            float seamAA=max(fwidth(seamDistance),.001);
                            float seam=1-smoothstep(_FoundrySteel.z*.5-seamAA,_FoundrySteel.z*.5+seamAA,seamDistance);
                            float plateValue=hash(cell+_FoundryPadBounds.xy)-.5;
                            float3 steel=VARIANT_SAMPLE(Steel,sampler_SteelTex,p.xz/_FoundrySteelWear.x,p.xz);
                            float steelGrain=dot(steel,float3(.299,.587,.114));
                            float patina=lerp(steelGrain/max(_SteelVariantGain.w,.001),wear/max(_ConcreteVariantGain.w,.001),_FoundrySteelWear.z);
                            float polish=noise(p.xz/size);
                            float3 plate=_FoundrySteelTint.rgb*(1+plateValue*_FoundrySteelFinish.x);
                            plate*=max(.1,1+(patina-1)*_FoundrySteelFinish.y+(polish-.5)*_FoundrySteelFinish.x);
                            float rim=(1-smoothstep(_FoundrySteel.z,_FoundrySteel.z+seamAA,seamDistance))*(1-seam);
                            plate*=1-seam*_FoundrySteel.w+rim*_FoundrySteelWear.y;
                            float boltDistance=length(toEdge-_FoundrySteelDetail.y);
                            float boltAA=max(fwidth(boltDistance),.001);
                            float bolt=1-smoothstep(_FoundrySteelDetail.x-boltAA,_FoundrySteelDetail.x+boltAA,boltDistance);
                            // Fasteners use the same subdued contrast as welded joints.
                            float head=1-smoothstep(_FoundrySteelDetail.x*.5-boltAA,_FoundrySteelDetail.x*.5+boltAA,boltDistance);
                            plate*=1-bolt*_FoundrySteel.w+head*_FoundrySteel.w;
                            plate*=1-age*_FoundryPadAge.y*.5;
                            // Entire boundary meets the actual surrounding sand; only
                            // the inward reach varies. No foreign yellow tint or rim.
                            float reach=_FoundryPadFinish.x*(.25+.75*drift);
                            float scattered=grain*_FoundryPadFinish.x*.3*saturate(max(0,edge)/reach);
                            float steelSand=1-smoothstep(reach*.5,reach,max(0,edge)+scattered);
                            float2 groundMasks=SAMPLE_TEXTURE2D(_RoadMask,sampler_RoadMask,uv).rg;
                            float3 edgeGround=quarryGround(p,broad,grain,dot(earth,float3(.299,.587,.114)),groundMasks,uv,_FoundryGroundTint.rgb);
                            plate=lerp(plate,edgeGround,steelSand);
                            surface=lerp(surface,plate,_FoundrySteel.x);
                            float plateRelief=lerp(steelGrain*_FoundrySteelDetail.z,dot(earth,float3(.299,.587,.114))*_FoundryQuarry.y,steelSand);
                            detail=lerp(detail,plateRelief,_FoundrySteel.x);
                            foundationReflection=_FoundrySteel.x*(1-steelSand)*(1-seam)*(1-bolt*.5);
                        }
                    }
                    else if(_SurfaceRole<10.5)
                    {
                        float mineral=smoothstep(.42,.78,naturalNoise(p,_FoundryGrain.x));
                        float3 basalt=_BasaltTint.rgb;
                        surface=lerp(basalt,basalt*float3(1.34,.90,.64),mineral*_FoundryBasaltWarmth);
                        float layer=p.y/_Geology.z+(noise(p.xz/_FoundryGrain.x)-.5)*2.2+noise(p.xz/(_FoundryGrain.x*.3))*.35;
                        float strata=.5+.5*sin(layer*6.283185);
                        surface*=1-_Geology.w*smoothstep(.65,.95,strata)*(1-saturate(normal.y)*.65);
                        surface*=lerp(1-_FoundryReadability.x,1+_FoundryReadability.x*.35,smoothstep(.15,.8,normal.y));
                        detail=dot(rockTexture,float3(.299,.587,.114));
                        surface*=lerp(1,.3+lerp(detail.xxx,rockTexture,_FoundryBasaltWarmth)*2.0,_ArtDetail.x);
                        float warmth=SAMPLE_TEXTURE2D(_FoundryLavaHeat,sampler_FoundryLavaHeat,uv).g*_FoundryLavaRim.z*(1-smoothstep(_FoundryLavaRim.x,max(_FoundryLavaRim.y,_FoundryLavaRim.x+.001),p.y));
                        emission=_FoundryLavaTint.rgb*warmth*_FoundryLavaFinish.y*.12;

                    }
                    else if(_SurfaceRole<11.5)
                    {
                        float heat=SAMPLE_TEXTURE2D(_FoundryLavaHeat,sampler_FoundryLavaHeat,uv).r;
                        float2 flow=p.xz+float2(0,matchTime*_FoundryLavaFinish.w);
                        float2 q=flow/_FoundryLavaFinish.z;
                        // Break the crust along the basalt grain; keep the hot/cold boundary
                        // one screen pixel wide as the camera changes distance.
                        float cinder=dot(rockTexture,float3(.299,.587,.114))/_RockVariantGain.w;
                        float crustField=noise(q+noise(q*.37)*2)*.7+noise(q*2.7)*.3;
                        crustField+=clamp(cinder-1,-1,1)*.08;
                        float aa=max(fwidth(crustField),.001);
                        float crust=smoothstep(.575-aa,.575+aa,crustField);
                        float molten=heat*(1-saturate(crust+_FoundryCrustCoverage)*lerp(.92,.98,saturate(_FoundryCrustCoverage)));
                        surface=_BasaltTint.rgb*(.4+noise(q*3)*.2)*lerp(1,clamp(cinder,.45,1.8),crust*_ArtDetail.x)*(1-molten);
                        emission=_FoundryLavaTint.rgb*molten*_FoundryLavaFinish.y*(.65+heat*.65);

                    }
                    else
                    {
                        float3 steel;
                        // Orthographic pixel tangents depend on the camera and surface
                        // plane, not the rasterizer's primitive/helper-quad partition.
                        // Use the same footprint for texture LOD and the relief basis.
                        float3 viewForward=UNITY_MATRIX_I_V._m02_m12_m22;
                        float normalForward=dot(normal,viewForward);
                        // Other viewport/render scales keep their established derivative path.
                        if(unity_OrthoParams.w>0&&all(_ScreenParams.xy==_ScaledScreenParams.xy)&&abs(normalForward)>.00001)
                        {
                            float2 pixelWorld=2*unity_OrthoParams.xy/_ScreenParams.xy;
                            float3 right=UNITY_MATRIX_I_V._m00_m10_m20*pixelWorld.x;
                            float3 up=UNITY_MATRIX_I_V._m01_m11_m21*pixelWorld.y;
                            float3 stableDx=right-viewForward*(dot(right,normal)/normalForward);
                            float3 stableDy=up-viewForward*(dot(up,normal)/normalForward);
                            // Keep each backend's derivative orientation; only replace
                            // its numerically variable magnitude/direction in the plane.
                            reliefDx=stableDx*sign(dot(reliefDx,stableDx));
                            reliefDy=stableDy*sign(dot(reliefDy,stableDy));
                            float2 gx=(abs(normal.y)>.5?reliefDx.xz:abs(normal.x)>abs(normal.z)?reliefDx.zy:reliefDx.xy)/_ArtTiles.w;
                            float2 gy=(abs(normal.y)>.5?reliefDy.xz:abs(normal.x)>abs(normal.z)?reliefDy.zy:reliefDy.xy)/_ArtTiles.w;
                            steel=VARIANT_SAMPLE_GRAD(Steel,sampler_SteelTex,plane/_ArtTiles.w,input.positionWS.xz,gx,gy);
                        }
                        else steel=VARIANT_SAMPLE(Steel,sampler_SteelTex,plane/_ArtTiles.w,input.positionWS.xz);
                        surface*=lerp(1,.65+steel*.65,_ArtDetail.x*.5);
                        detail=dot(steel,float3(.299,.587,.114));
                    }
                    if(_SurfaceRole<10.5||_SurfaceRole>11.5)
                    {
                        float3 dx=reliefDx,dy=reliefDy,r1=cross(dy,normal),r2=cross(normal,dx);
                        float determinant=dot(dx,r1);
                        float3 gradient=(r1*ddx(detail)+r2*ddy(detail))*sign(determinant)/max(abs(determinant),.00001);
                        normal=reliefNormal(normal,gradient*(_SurfaceRole<7.5?_FoundryQuarry.y:1));
                    }
                    highlight=0;
                }
                #if !defined(SPACEWARS_QA_TERRAIN_CACHE_READ)
                bool yardObject=_YardObject>.5;
                float yardSheen=0,yardFocus=1;
                #endif
                if(yardObject)
                {
                    // The tractor and curb use smooth manufactured surfaces, never terrain relief,
                    // world-sized deck joints or the generic steel floor texture.
                    normal=normalize(input.normalWS);
                    float materialId=_YardObject<1.5?1:round(input.color.a*3);
                    float3 p=input.positionOS;
                    float age=noise(p.xz/_YardWear.y+float2(31,19));
                    float brushed=(noise(p.xz/float2(_SurfaceNoise.z,_Metal.y))-.5)*_SurfaceExtras.x;
                    float edgeDistance=min(min(input.faceUV.x,input.faceUV.y),min(input.faceUV.z-input.faceUV.x,input.faceUV.w-input.faceUV.y));
                    float aa=max(fwidth(edgeDistance),.0001);
                    float edge=(1-smoothstep(_YardWear.x-aa,_YardWear.x+aa,edgeDistance))*smoothstep(.3,.65,age);
                    float3 paint=SRGBToLinear(input.color.rgb);
                    float3 steelTint=SRGBToLinear(float3(.48,.53,.54));
                    if(_YardObject<1.5)steelTint=SRGBToLinear(_YardCurbValue*float3(.8,.9,1));
                    float2 metalPlane=abs(normal.y)>.5?p.xz:abs(normal.x)>abs(normal.z)?p.zy:p.xy;
                    float3 metalDetail=VARIANT_SAMPLE(Steel,sampler_SteelTex,metalPlane/_ArtTiles.w,p.xz);
                    float grain=clamp(dot(metalDetail,float3(.2126,.7152,.0722))/.18,.7,1.3);
                    float3 wornSteel=steelTint*(1+brushed)*lerp(1,grain,_ArtDetail.x);
                    paint*=1+(age-.5)*_SurfaceExtras.x;
                    if(_YardObject<1.5)
                    {
                        // Fabrication joints run across the existing wall, not across the floor.
                        float along=abs(normal.x)>abs(normal.z)?p.z:p.x;
                        float panel=frac(along/_Metal.y)*_Metal.y;
                        float joint=1-smoothstep(_Concrete.z*.5,_Concrete.z,min(panel,_Metal.y-panel));
                        wornSteel*=1-joint*_Metal.w;
                    }
                    wornSteel=lerp(wornSteel,wornSteel*float3(1.4,.65,.32),smoothstep(.6,.85,age)*_YardWear.z);
                    surface=materialId<.5?lerp(paint,wornSteel,edge):wornSteel;
                    yardSheen=materialId<.5?lerp(_YardFinish.z,_YardFinish.x,edge):_YardFinish.x;
                    yardFocus=materialId<.5?_YardFinish.w:_YardFinish.y;
                    if(materialId>1.5&&materialId<2.5){surface=paint;yardSheen=0;}
                    if(materialId>2.5)
                    {
                        float fresnel=pow(1-saturate(dot(normal,eye)),5);
                        surface=paint*.35+float3(.12,.20,.25)*fresnel;
                        yardSheen=_YardWear.w;yardFocus=_YardFinish.y*2;
                    }
                    if(_YardObject>2.5 && materialId<2.5)
                    {
                        // Panel-local wear: chips on edges, rub marks along work direction,
                        // dark oil in low joints. Smooth manufactured normals remain intact.
                        float2 panel=input.faceUV.xy;
                        float stain=noise(panel/_YardWear.y+float2(7,31));
                        float fleck=noise(panel/(_YardWear.y*.12)+float2(19,43));
                        float scrape=noise(panel/float2(_YardWear.y*2,_YardWear.y*.025));
                        float chip=smoothstep(.64,.79,fleck)*saturate(edge*2+smoothstep(.66,.85,stain)*_FleetWear.z);
                        float scratches=smoothstep(.76,.89,scrape)*smoothstep(.3,.7,stain);
                        float wear=saturate(edge+chip+scratches*_FleetWear.y);
                        float3 dirtySteel=wornSteel*lerp(.55,1.05,stain);
                        if(materialId<.5)
                        {
                            float3 agedPaint=paint*lerp(1-_FleetWear.x,1+_FleetWear.x*.35,stain);
                            surface=lerp(agedPaint,dirtySteel,wear);
                            yardSheen=lerp(_YardFinish.z*.55,_YardFinish.x,wear);
                        }
                        else if(materialId<1.5)
                        {
                            surface=dirtySteel+scratches*steelTint*.3;
                            yardSheen=_YardFinish.x*lerp(.45,1,stain);
                        }
                        float dust=(1-smoothstep(.10,.7,p.y))*_YardWear.z;
                        surface=lerp(surface,SRGBToLinear(float3(.29,.25,.18)),dust);
                    }
                    highlight=0;
                }
                #if defined(SPACEWARS_QA_TERRAIN_CACHE_READ)
                }
                #endif

                Light light=GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                light.color *= HighlandSunlight(input.positionWS);
                // Role IDs are the existing fixed material contract, not new geometry.
                bool steel=_SurfaceRole>2.5&&_SurfaceRole<3.5;
                bool concrete=(_SurfaceRole>1.5&&_SurfaceRole<2.5)||(_SurfaceRole>7.5&&_SurfaceRole<8.5);
                float sheen=steel?_IndustrialFinish.x:concrete?_IndustrialFinish.z:0;
                float exponent=steel?_IndustrialFinish.y:_IndustrialFinish.w;
                if(yardObject){sheen=yardSheen;exponent=yardFocus;}
                if(foundationReflection>0){sheen=_FoundrySteelFinish.z*foundationReflection;exponent=_FoundrySteelFinish.w;}
                float facing=saturate(dot(normal,light.direction));
                float specular=pow(saturate(dot(normal,normalize(light.direction+eye))),max(exponent,1))*sheen*facing;
                // Keep water's established reflection and lava emission; only direct light is shadowed.
                if(steel&&sheen>0)highlight=specular;else highlight+=specular;
                AmbientOcclusionFactor contactAO=GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(input.positionCS));
                half3 lit=surface*(FrontierLocalIrradiance(input.positionWS,normal)+SampleSH(normal)*contactAO.indirectAmbientOcclusion+light.color*facing*light.shadowAttenuation)+highlight*light.color*light.shadowAttenuation+emission;
#if defined(SPACEWARS_ENHANCED_SURFACES)
                lit=FrontierSurface(lit-emission,normal,input.positionWS,light,steel?.78:(concrete?.22:(_SurfaceRole==5?.84:.12)),1)+emission;
#endif
                // Neutral optical coefficients, not gameplay or designer-tunable values.
                half grey=dot(lit,half3(.2126,.7152,.0722));
                lit=lerp(lit,grey.xxx,fog);
                #if defined(SPACEWARS_QA_TERRAIN_CACHE_READ)
                half4 color=half4(lerp(lit,_FogColor.rgb,fog),1);
                // Material capture and the full fallback execute the same program.
                // Key and coverage still have independent signatures and variants.
                if(_TerrainCacheMode==1)return float4(surface,1);
                if(_TerrainCacheMode==2)return float4(normal,1);
                return color;
                #else
                return half4(lerp(lit,_FogColor.rgb,fog),1);
                #endif
            }
            #endif
            ENDHLSL
        }
        // Depth reconstruction uses the same undeformed positions as the forward pass.
        // No extra geometry or texture normal detail is introduced.
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma vertex depthVert
            #pragma fragment depthFrag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct DepthAttributes {float4 positionOS:POSITION;UNITY_VERTEX_INPUT_INSTANCE_ID};
            float4 depthVert(DepthAttributes input):SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return TransformObjectToHClip(input.positionOS.xyz);
            }
            half depthFrag(float4 positionCS:SV_POSITION):SV_Target {return positionCS.z;}
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex shadowVert
            #pragma fragment shadowFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            struct ShadowAttributes {float4 positionOS:POSITION;float3 normalOS:NORMAL;};
            float4 shadowVert(ShadowAttributes input):SV_POSITION
            {
                float3 positionWS=TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS=TransformObjectToWorldNormal(input.normalOS);
                float4 positionCS=TransformWorldToHClip(ApplyShadowBias(positionWS,normalWS,_LightDirection));
                return ApplyShadowClamping(positionCS);
            }
            half4 shadowFrag():SV_Target {return 0;}
            ENDHLSL
        }
    }
}
