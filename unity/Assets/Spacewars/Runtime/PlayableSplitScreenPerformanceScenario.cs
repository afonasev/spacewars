#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Linq;
using System.Collections.Generic;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;
namespace Spacewars.Runtime
{
    public sealed partial class PlayableRuntime
    {
        // Opt-in QA genesis only. All scheduling, fog, controls and commands use the ordinary host.
        public static PlayableRuntime CreateSplitScreenPerformanceMatch(PlayableProfile profile,long generation,NativeLobbyConfiguration setup,bool startPaused=false,AiProfile aiProfile=null,int unitsPerSeat=50,bool allowAi=false)
        {
            if(!(profile.AuthoredMap is ThreeCrossingsMap)||setup.Participants.Count!=4||(!allowAi&&setup.Participants.Any(p=>!p.Human)))
                throw new ArgumentException("Split-screen benchmark requires four ordinary human seats on Crossings.");
            if(unitsPerSeat<1||unitsPerSeat>50)throw new ArgumentOutOfRangeException(nameof(unitsPerSeat));
            return CreatePopulatedPerformanceMatch(profile,generation,setup,startPaused,aiProfile,unitsPerSeat);
        }

        internal static PlayableRuntime CreateNetworkLoadMatch(PlayableProfile profile, long generation,
            NativeLobbyConfiguration setup, bool startPaused, AiProfile aiProfile)
        {
            if (!(profile.AuthoredMap is DeafMirrorMap) || setup.Participants.Count != 8)
                throw new ArgumentException("Network load fixture requires eight seats on Deaf Mirror.");
            var presentation = setup.Copy();
            setup = setup.Copy();
            setup.NetworkRoom = true; // This roster represents eight separate devices.
            // The local baseline draws one viewport; all eight authorities still accept the same scripted human orders.
            foreach (var seat in setup.Participants) seat.Human = true;
            var runtime = CreatePopulatedPerformanceMatch(profile,generation,setup,startPaused,aiProfile,50, moving: true);
            presentation.PrepareMatchNames();
            runtime.lobbyConfiguration = presentation;
            return runtime;
        }

        private static PlayableRuntime CreatePopulatedPerformanceMatch(PlayableProfile profile, long generation,
            NativeLobbyConfiguration setup, bool startPaused, AiProfile aiProfile, int unitsPerSeat, bool moving = false)
        {
            setup=setup.Copy();setup.PrepareMatchNames();var basis=NativeLobbyMatch.Create(profile,setup);
            var placed=new List<OfflineScenarioUnit>();
            double radius=PlayableUnitRules.Radius(profile,PlayableEntityKind.Tank),spacing=2*radius+.25;
            double Distance(NavPoint a,NavPoint b)=>Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Z-b.Z,2));
            var geometry = moving ? new NavGeometry(profile.ArenaHalfExtent, basis.Obstacles.ToArray(), 1) : null;
            foreach(var seat in Enumerable.Range(0,basis.Roster.Count)){
                var home=basis.Starts[basis.Assignments[seat]].ExplorerAnchor;
                double inward = home.X < 0 ? 1 : -1;
                if (moving) home = new NavPoint(home.X + inward * 35, home.Z);
                int count=0;
                for(int ring=1;ring<=60&&count<unitsPerSeat-1;ring++)for(int z=-ring;z<=ring&&count<unitsPerSeat-1;z++)for(int x=-ring;x<=ring&&count<unitsPerSeat-1;x++){
                    if(Math.Max(Math.Abs(x),Math.Abs(z))!=ring)continue;
                    var point=new NavPoint(home.X+x*spacing,home.Z+z*spacing);
                    if(!profile.AuthoredMap.SupportsFootprint(point,radius))continue;
                    if (moving)
                    {
                        var goal = new NavPoint(point.X + inward * 75, point.Z);
                        if (!geometry.IsFree(point, radius) || !geometry.SegmentFree(point, goal, radius) ||
                            !profile.AuthoredMap.TryLocate(point, radius, out var from) ||
                            !profile.AuthoredMap.TryTraverse(from, goal, radius, out _)) continue;
                    }
                    if(basis.Starts.Any(s=>Distance(point,s.ExplorerAnchor)<radius+profile.ExplorerCollisionRadius))continue;
                    if(placed.Any(u=>Distance(point,u.Position)<2*radius))continue;
                    if(basis.Sites.Any(s=>(moving
                        ? TerritoryRules.InFootprint(s.Position,TerritoryRules.Radius(profile,s.Kind),point,radius)
                        : Distance(point,s.Position)<TerritoryRules.Radius(profile,s.Kind)+radius)
                        ||s.Slots.Any(slot=>Distance(point,slot.Position)<Math.Max(profile.ScienceFootprintRadius,Math.Max(profile.FactoryFootprintRadius,profile.RefineryFootprintRadius))+radius)))continue;
                    placed.Add(new OfflineScenarioUnit(basis.Roster[seat].LogicalPlayer,PlayableEntityKind.Tank,point,0));count++;
                }
                if(count!=unitsPerSeat-1)throw new InvalidOperationException("Cannot place benchmark army for owner "+seat);
            }
            var costs=new double[basis.Starts.Count,basis.Starts.Count];
            for(int a=0;a<basis.Starts.Count;a++)for(int b=0;b<basis.Starts.Count;b++)costs[a,b]=basis.RouteCost(a,b);
            var configuration=new OfflineMatchConfiguration(profile,basis.SourceIdentity,basis.MapIdentity,basis.RouteProvenance,basis.Seed,basis.Roster.ToArray(),basis.Starts.ToArray(),basis.Sites.ToArray(),basis.Obstacles.ToArray(),costs,scenario:placed.ToArray(),terrain:profile.AuthoredMap.Id, domination:moving&&basis.Domination);
            // Begin the network stress sample with routes already installed. Units still run
            // ordinary crowd motion, collisions, visibility and trail publication on every tick.
            void StartMarch(PlayableDomain domain)
            {
                var navigation = domain.Navigation;
                var kernel = new CertifiedRouteKernel();
                var binding = new PlayableRouteBinding(domain.Geometry, profile, navigation.Admission, navigation.RoutePort);
                try
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    foreach (var actor in navigation.Crowd.Units)
                    {
                        double inward = actor.Position.X < 0 ? 1 : -1;
                        var goal = new NavPoint(actor.Position.X + inward * 75, actor.Position.Z);
                        if (!navigation.Move(actor.Id, goal))
                            throw new InvalidOperationException("Failed to admit initial route for " + actor.Id);
                        actor.Heading = inward > 0 ? 0 : Math.PI;
                    }
                    while (navigation.PendingCount > 0)
                    {
                        if (clock.Elapsed.TotalSeconds > 120)
                            throw new TimeoutException("Initial routes still pending: " + navigation.PendingCount);
                        kernel.Pump(binding, 128);
                        navigation.ApplyResults();
                    }
                    int installed = navigation.Crowd.Units.Count(actor => actor.Moving);
                    if (installed != 400) throw new InvalidOperationException("Installed initial routes: " + installed);
                }
                finally
                {
                    kernel.Clear();
                    // The provisional solver has finished its admissions. The match starts
                    // its own accrued-credit scheduler with the installed unit routes.
                    navigation.ReleaseCommittedHostRoot();
                }
            }
            var runtime=new PlayableRuntime(configuration,generation,startPaused,setup.Difficulty,null,false,aiProfile,null,
                moving ? (Action<PlayableDomain>)StartMarch : null);
            runtime.lobbyConfiguration=setup;return runtime;
        }
    }
}
#endif
