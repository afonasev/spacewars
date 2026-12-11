using Spacewars.Simulation;
namespace Spacewars.Presentation
{
    public enum GroundTrailSurfaceKind{Hard,Soil,Grass,Sand,Salt,Snow,Slag}
    public static class GroundTrailSurface
    {
        // Authored semantic materials, never inferred from a pixel's brightness.
        public static GroundTrailSurfaceKind At(IPlayableTerrain map,NavPoint p, MapSupport occupied = null)
        {
            if(map==null)return GroundTrailSurfaceKind.Hard;
            if(double.IsNaN(p.X)||double.IsInfinity(p.X)||double.IsNaN(p.Z)||double.IsInfinity(p.Z))return GroundTrailSurfaceKind.Hard;
            foreach(var solid in map.Solids)if(solid.Contains(p))return GroundTrailSurfaceKind.Hard;
            // Bridge decks can overlap the bank support: hard coverage wins at the seam.
            if(occupied==null) foreach(var deck in map.Supports)if(deck.IsBridge&&deck.Contains(p))return GroundTrailSurfaceKind.Hard;
            var support=occupied??map.SupportAt(p);if(support==null||support.IsBridge)return GroundTrailSurfaceKind.Hard;
            if(map is NereidaMap shelf){
                if(support.SurfaceId=="ice"){
                    for(int quadrant=0;quadrant<4;quadrant++)
                        foreach(var drift in shelf.SnowDrifts(quadrant))
                            if(drift.Contains(p))return GroundTrailSurfaceKind.Snow;
                }
                if(support.Id.StartsWith("home/")){
                    double x=System.Math.Abs(p.X)/shelf.Scale, z=System.Math.Abs(p.Z)/shelf.Scale;
                    double lane=System.Math.Min(System.Math.Max(System.Math.Abs(x-98),z-98),System.Math.Max(System.Math.Abs(z-98),x-98));
                    if(lane>8)return GroundTrailSurfaceKind.Snow;
                }
                return GroundTrailSurfaceKind.Hard;
            }
            if(map is MossHighlandMap moss){
                foreach(var river in moss.BorderRivers)if(river.Contains(p))return GroundTrailSurfaceKind.Hard;
                string material="moss-ground";
                foreach(var patch in moss.Materials)if(patch.Bounds.Contains(p))material=MossHighlandArtProfile.GroundMaterial(patch.Material);
                if(material=="moss-ground")return GroundTrailSurfaceKind.Grass;
                if(material=="damp-soil")return GroundTrailSurfaceKind.Soil;
                if(material=="scree"||material=="pebbles")return GroundTrailSurfaceKind.Sand;
                return GroundTrailSurfaceKind.Hard;}
            if(map is BasaltCrownMap basalt){string material="mountain.base-dark";foreach(var patch in basalt.Materials)if(patch.Bounds.Contains(p))material=patch.Material;
                return material=="mountain.transition-scree"||material=="archipelago-coastal.transition-basalt-sand"?GroundTrailSurfaceKind.Sand:GroundTrailSurfaceKind.Hard;}
            // Grove's terrain is potentially receptive. PlayableWorld resolves the
            // prepared surface mask and construction overlays for the actual scene.
            if(map is CrimsonGroveMap)return GroundTrailSurfaceKind.Soil;
            if(map is DeafMirrorMap mirror){
                foreach(var deck in mirror.Bridges)if(deck.Contains(p))return GroundTrailSurfaceKind.Hard;
                return PlayableWorld.MirrorDistrictAt(mirror,p).a>=.5f?GroundTrailSurfaceKind.Hard:GroundTrailSurfaceKind.Sand;
            }
            if(map is ThermalRiftMap rift){
                if(PlayableWorld.ThermalRoadAt(rift,p))return GroundTrailSurfaceKind.Hard;
                return PlayableWorld.OnThawedSoil(p)?GroundTrailSurfaceKind.Soil:GroundTrailSurfaceKind.Snow;
            }
            if(map is WhiteMeridianMap)return GroundTrailSurfaceKind.Salt;
            if(map is ThreeCrossingsMap)return support.Id.StartsWith("platform-")?GroundTrailSurfaceKind.Hard:GroundTrailSurfaceKind.Soil;
            if(map is CampaignOpeningMap||map is AiTestMap)return GroundTrailSurfaceKind.Sand;
            // Foundry open quarry ground is loose sand/slag; exact site pad
            // footprints are excluded by PlayableWorld with the active art profile.
            if(map is FoundryMap foundry){
                foreach(var lava in foundry.Lava)if(lava.Contains(p))return GroundTrailSurfaceKind.Hard;
                return GroundTrailSurfaceKind.Slag;
            }
            return GroundTrailSurfaceKind.Hard;
        }
    }
}
