using System;
using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    // Translates editable UI identity into the existing deterministic participant authority.
    internal static class NativeLobbyMatch
    {
        internal static OfflineMatchConfiguration Create(PlayableProfile profile, NativeLobbyConfiguration setup)
        {
            var authored=CreateAuthored(profile,setup);
            bool authoredPins=profile.AuthoredMap is ThreeCrossingsMap or ThermalRiftMap or DeafMirrorMap or NereidaMap;
            var assignment=authoredPins ? authored.Assignments.ToArray() :
                OfflineStartAssignment.ResolveLobby(authored.Starts,authored.Roster,authored.Seed);
            var starts=PlaceStartingScouts(authored,assignment);
            var costs=new double[starts.Length,starts.Length];
            for(int a=0;a<starts.Length;a++)for(int b=0;b<starts.Length;b++)costs[a,b]=authored.RouteCost(a,b);
            return new OfflineMatchConfiguration(profile,authored.SourceIdentity,authored.MapIdentity,authored.RouteProvenance,
                authored.Seed,authored.Roster.ToArray(),starts,authored.Sites.ToArray(),authored.Obstacles.ToArray(),costs,
                terrain:profile.AuthoredMap.Id,domination:setup.Domination);
        }

        private static OfflineStart[] PlaceStartingScouts(OfflineMatchConfiguration match,int[] assignment)
        {
            var profile=match.Profile;
            double radius=PlayableUnitRules.Radius(profile,PlayableEntityKind.Explorer);
            double clearance=profile.Navigation.ArrivalSlotSpacing;
            double padRadius=Math.Max(profile.OrdinaryPadRadius,Math.Max(profile.HangarFootprintRadius,
                Math.Max(profile.ScienceFootprintRadius,Math.Max(profile.FactoryFootprintRadius,profile.RefineryFootprintRadius))));
            NavObstacle Square(NavPoint center,double half)=>new NavObstacle(center.X-half,center.Z-half,center.X+half,center.Z+half);
            var buildings=match.Sites.Select(site=>Square(site.Position,TerritoryRules.Radius(profile,site.Kind)))
                .Concat(match.Sites.SelectMany(site=>site.Slots.Select(slot=>Square(slot.Position,padRadius))))
                .Concat(match.Sites.SelectMany(site=>site.TryDefenseSlots(profile,out var defenses)
                    ? defenses.Select(slot=>Square(slot.Position,profile.TurretFootprintRadius))
                    : Enumerable.Empty<NavObstacle>())).ToArray();
            var geometry=new NavGeometry(profile.ArenaHalfExtent,match.Obstacles.Concat(buildings).ToArray(),1);
            // Use the foundation's expanded square for parking, matching the evacuation test.
            var parking=new NavGeometry(profile.ArenaHalfExtent,buildings.Select(b=>
                new NavObstacle(b.MinX-radius,b.MinZ-radius,b.MaxX+radius,b.MaxZ+radius)).ToArray(),1);
            double exitStep=2*radius+clearance;
            bool HasExit(NavPoint from,NavLocation surface)
            {
                const int directions=8;
                for(int direction=0;direction<directions;direction++)
                {
                    double heading=TerritoryRules.BuildingHeading+direction*(2*Math.PI/directions);
                    var next=new NavPoint(from.X+Math.Cos(heading)*exitStep,from.Z+Math.Sin(heading)*exitStep);
                    if(geometry.SegmentFree(from,next,radius)&&profile.AuthoredMap.TryTraverse(surface,next,radius,out _))
                        return true;
                }
                return false;
            }
            var occupied=new System.Collections.Generic.List<NavPoint>();

            return match.Starts.Select((start,index)=>
            {
                int player=Array.IndexOf(assignment,index);
                if(player<0)return new OfflineStart(start.Id,start.SiteId,start.Position,start.ExplorerAnchor,start.Heading);
                double near=profile.HeadquartersFootprintRadius+radius+clearance;
                double far=profile.SlotRingRadius+padRadius+radius+clearance;
                double step=Math.Min(radius,clearance);
                // Sweep the front sector from the centerline outwards at each distance.
                // This search spacing is numerical. Gameplay dimensions come from the profile.
                const int frontSamples=13;
                for(double distance=near;distance<=far;distance+=step)
                for(int probe=0;probe<frontSamples;probe++)
                {
                    int offset=(probe+1)/2*(probe%2==0?1:-1);
                    double angle=TerritoryRules.BuildingHeading+offset*Math.PI/18;
                    var point=new NavPoint(start.Position.X+Math.Cos(angle)*distance,start.Position.Z+Math.Sin(angle)*distance);
                    if(start.Position.Z-point.Z<=profile.HeadquartersFootprintRadius+radius||
                        !parking.IsFree(point,0)||occupied.Any(other=>DistanceSquared(point,other)<=4*radius*radius)||
                        !geometry.IsFree(point,radius)||!profile.AuthoredMap.TryLocate(point,radius,out var surface)||
                        !HasExit(point,surface))continue;
                    occupied.Add(point);
                    return new OfflineStart(start.Id,start.SiteId,start.Position,point,start.Heading,match.Roster[player].LogicalPlayer);
                }
                throw new InvalidOperationException($"No clear starting Explorer position in front of headquarters {start.SiteId} on {match.MapIdentity}.");
            }).ToArray();
        }

        private static double DistanceSquared(NavPoint a,NavPoint b)
        {
            double x=a.X-b.X,z=a.Z-b.Z;
            return x*x+z*z;
        }

        private static OfflineMatchConfiguration CreateAuthored(PlayableProfile profile, NativeLobbyConfiguration setup)
        {
            int seed=setup.ResolveSeed();
            var roster=setup.Participants.Select((p,i)=>new OfflineParticipant(i==0?"player-1":"foundry-"+(i+1),i+1,p.Team,p.Human?OfflineControl.Human:OfflineControl.Ai,p.HealthBonusPercent)).ToArray();
            if(profile.AuthoredMap is ThreeCrossingsMap crossings)return crossings.Configuration(profile,seed,roster,setup.Domination);
            if(profile.AuthoredMap is ThermalRiftMap rift) return rift.Configuration(profile,seed,roster,setup.Domination);
            if(profile.AuthoredMap is NereidaMap nereida){
                var sectors=NereidaMap.AssignLobbyStarts(roster,unchecked((uint)seed));
                var startsForMatch=roster.Select(player=>{
                    int sector=sectors[player.LogicalPlayer];
                    return new OfflineStart("nereida-"+sector,sector+1,nereida.Point(sector,100,102),
                        nereida.Point(sector,88,102),Math.PI+sector*Math.PI/2,player.LogicalPlayer);
                }).ToArray();
                var activeHomes=startsForMatch.Select(start=>start.SiteId).ToHashSet();
                var mapSites=nereida.Sites(profile).Where(site=>site.Kind!=PlayableBuildingKind.Headquarters||activeHomes.Contains(site.Id)).ToArray();
                return new OfflineMatchConfiguration(profile,"native-nereida-lobby-v1",nereida.Id,"nereida-sectors-v1",
                    seed,roster,startsForMatch,mapSites,nereida.MovementBlockers.ToArray(),new double[roster.Length,roster.Length],
                    terrain:nereida.Id,domination:setup.Domination);
            }
            if(profile.AuthoredMap is DeafMirrorMap mirror){
                var homeIds=mirror.StartingSites(roster,seed);
                var sitesForMatch=mirror.Sites(profile).Where(s=>s.Kind!=PlayableBuildingKind.Headquarters||homeIds.Contains(s.Id)).ToArray();
                var seats=sitesForMatch.Where(s=>s.Kind==PlayableBuildingKind.Headquarters).Select(site=>{
                    int inward=site.Position.X<0?1:-1;
                    int player=Array.IndexOf(homeIds,site.Id);
                    return new OfflineStart("mirror-"+site.Id,site.Id,site.Position,
                        new NavPoint(site.Position.X+inward*16,site.Position.Z),inward==1?0:Math.PI,roster[player].LogicalPlayer);
                }).ToArray();
                return new OfflineMatchConfiguration(profile,"native-mirror-lobby-v4",mirror.Id,"observatory-homelands-v2",
                    seed,roster,seats,sitesForMatch,mirror.MovementBlockers.ToArray(),new double[seats.Length,seats.Length],terrain:mirror.Id,domination:setup.Domination);
            }
            if(profile.AuthoredMap is AntennaCityMap city)return city.Configuration(profile,seed,roster);
            if(profile.AuthoredMap is NullDockMap dock)return dock.Configuration(profile,seed,roster);
            if(profile.AuthoredMap is CrimsonGroveMap grove)return grove.Configuration(profile,seed,roster);
            if(profile.AuthoredMap is WhiteMeridianMap meridian)return meridian.Configuration(profile,seed,roster);
            if(profile.AuthoredMap is MossHighlandMap moss)return moss.Configuration(profile,seed,roster);
            if(profile.AuthoredMap is BasaltCrownMap basalt)return basalt.Configuration(profile,seed,roster);
            if(profile.AuthoredMap is AiTestMap testMap)return testMap.Configuration(profile,seed,roster);
            if(profile.AuthoredMap is FoundryMap foundry)
            {
                var authored=foundry.Configuration(profile,seed);
                var costs=new double[authored.Starts.Count,authored.Starts.Count];
                for(int a=0;a<authored.Starts.Count;a++)for(int b=0;b<authored.Starts.Count;b++)costs[a,b]=authored.RouteCost(a,b);
                return new OfflineMatchConfiguration(profile,authored.SourceIdentity,authored.MapIdentity,authored.RouteProvenance,seed,roster,authored.Starts.ToArray(),authored.Sites.ToArray(),authored.Obstacles.ToArray(),costs,terrain:profile.AuthoredMap.Id);
            }
            var sites=profile.AuthoredMap.Sites(profile).ToArray();
            var starts=sites.Where(s=>s.Kind==PlayableBuildingKind.Headquarters).Select((s,i)=>new OfflineStart("start-"+(i+1),s.Id,s.Position,new NavPoint(s.Position.X+(i==0?10:-10),s.Position.Z),i==0?0:Math.PI,i+1)).ToArray();
            // Starts are pinned by the authored map; cross-team placement does not use distance ranking.
            var routes=new double[starts.Length,starts.Length];
            return new OfflineMatchConfiguration(profile,"native-lobby-v1",profile.AuthoredMap.Id,"native-authored-starts-v1",seed,roster,starts,sites,profile.AuthoredMap.MovementBlockers.ToArray(),routes,terrain:profile.AuthoredMap.Id);
        }
    }
}
