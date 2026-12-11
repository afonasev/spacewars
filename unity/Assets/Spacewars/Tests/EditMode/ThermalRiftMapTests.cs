using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class ThermalRiftMapTests
    {
        [Test]
        public void LowSlateGroupsLeaveOpenSnowBetweenOutcropsAndAtTheDescents()
        {
            var map=new ThermalRiftMap();
            foreach(var group in map.SlateOutcrops)
            {
                Assert.That(group.Count,Is.InRange(2,3));
                foreach(var plate in group)
                {
                    Assert.That(plate.Top-plate.Bottom,Is.InRange(.25,3.2));
                    Assert.That(map.Solids,Does.Contain(plate));
                    Assert.That(map.MovementBlockers,Does.Contain(plate));
                }
            }
            foreach(var gap in new[]{new NavPoint(-97,69),new NavPoint(96,-59),new NavPoint(-9,-97),new NavPoint(-59,98)})
                Assert.That(map.SupportsFootprint(gap,.7),Is.True);
            foreach(int side in new[]{-1,1})
            {
                double toe=ThermalRiftMap.RampFootZ-.1;
                Assert.That(map.SupportsFootprint(new NavPoint(side*88,toe),.6),Is.True);
                // The rounded bluff still owns this corner. Just below it the ridge leaves room to drive.
                Assert.That(map.SupportsFootprint(new NavPoint(side*91.5,toe),.6),Is.False);
                Assert.That(map.SupportsSweep(new NavPoint(side*91.5,20),new NavPoint(side*91.5,22),.6),Is.True);
            }
        }

        [Test]
        public void SlateCapsOverlapAndLeaveVisibleSteps()
        {
            foreach(var group in new ThermalRiftMap().SlateOutcrops)
            {
                var exposed=new int[group.Count];
                int stacked=0;
                for(int x=(int)System.Math.Floor(group.Min(p=>p.Footprint.MinX));x<=group.Max(p=>p.Footprint.MaxX);x++)
                for(int z=(int)System.Math.Floor(group.Min(p=>p.Footprint.MinZ));z<=group.Max(p=>p.Footprint.MaxZ);z++)
                {
                    var sample=new NavPoint(x+.5,z+.5);
                    int top=-1,layers=0;
                    for(int i=0;i<group.Count;i++)
                    {
                        if(!group[i].Footprint.Contains(sample))continue;
                        layers++;
                        if(top<0||group[i].Top>group[top].Top)top=i;
                    }
                    if(layers>1)stacked++;
                    if(top>=0)exposed[top]++;
                }
                Assert.That(stacked,Is.GreaterThanOrEqualTo(4),"Each outcrop has plates lying over one another.");
                Assert.That(exposed.Min(),Is.GreaterThanOrEqualTo(4),"Each plate has an exposed horizontal shelf.");
            }
        }

        [TestCase(1,1,7)]
        [TestCase(1,1,1)]
        [TestCase(1,2,1)]
        [TestCase(2,1,2026)]
        [TestCase(2,2,2026)]
        public void LobbyPutsTeamsOnOpposingPlateaus(int firstTeamSize,int secondTeamSize,int seed)
        {
            var map=new ThermalRiftMap();
            var profile=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            var lobby=new NativeLobbyConfiguration{ThermalRift=true,HasExplicitSeed=true,ExplicitSeed=seed};
            lobby.InitializeParticipants();
            if(secondTeamSize==1)lobby.Participants.RemoveAt(3);
            if(firstTeamSize==1)lobby.Participants.RemoveAt(1);
            var match=NativeLobbyMatch.Create(profile,lobby);
            var teams=match.Roster.Select((p,i)=>(p.Team,Position:match.Starts[match.Assignments[i]].Position))
                .GroupBy(s=>s.Team).ToArray();
            Assert.That(teams.Length,Is.EqualTo(2));
            Assert.That(teams.All(t=>t.Select(s=>System.Math.Sign(s.Position.X)).Distinct().Count()==1));
            Assert.That(teams[0].First().Position.X*teams[1].First().Position.X,Is.Negative);
            Assert.That(match.Sites.Count(s=>s.Kind==PlayableBuildingKind.Headquarters),Is.EqualTo(firstTeamSize+secondTeamSize));
            var layout=map.WithRearYards(ThermalRiftMap.RearYardsForTeams(match.Roster.Select(p=>p.Team),seed));
            var paved=layout.PavedSites(profile).ToArray();
            Assert.That(paved.Where(s=>s.Kind==PlayableBuildingKind.Headquarters).Select(s=>s.Position),
                Is.EquivalentTo(teams.SelectMany(team=>team.Select(player=>player.Position))));
            Assert.That(paved.Where(s=>s.Kind!=PlayableBuildingKind.Headquarters).Select(s=>s.Id),
                Is.EquivalentTo(match.Sites.Where(s=>s.Kind!=PlayableBuildingKind.Headquarters).Select(s=>s.Id)));
            foreach(var team in teams)
            {
                var expectedRows=team.Count()==1 ? new[]{62d} : new[]{62d,83d};
                Assert.That(team.Select(s=>s.Position.Z),Is.EquivalentTo(expectedRows));
            }
        }

        [Test]
        public void ObjectivesConnectTheDescentAndBothSouthernBranches()
        {
            var map=new ThermalRiftMap();
            var profile=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            var sites=map.Sites(profile);
            Assert.That(sites.Count(s=>s.Kind==PlayableBuildingKind.Mine),Is.EqualTo(5));
            Assert.That(sites.Count(s=>s.Kind==PlayableBuildingKind.Outpost),Is.EqualTo(4));
            Assert.That(sites.Count(s=>s.Kind==PlayableBuildingKind.RelayTower),Is.EqualTo(2));
            foreach(int side in new[]{-1,1})
            {
                var mines=sites.Where(s=>s.Kind==PlayableBuildingKind.Mine && s.Position.X*side>0).ToArray();
                var homeMine=mines.Single(s=>s.Position.Z>ThermalRiftMap.PlateauEdge);
                var flankMine=mines.Single(s=>s.Position.Z>0 && s.Position.Z<ThermalRiftMap.ValleyEdge);
                var outpost=sites.Single(s=>s.Kind==PlayableBuildingKind.Outpost && s.Position.X*side>0 && s.Position.Z<0);
                Assert.That(map.SupportsFootprint(homeMine.Position,2),Is.True);
                Assert.That(flankMine.Position,Is.EqualTo(new NavPoint(side*75,5)));
                double mineClearance=profile.MineCaptureRadius+profile.TankCollisionRadius;
                Assert.That(map.SupportsFootprint(flankMine.Position,mineClearance),Is.True);
                // A column coming off the slope can turn into the pass without capturing the mine.
                var fork=new NavPoint(side*61,18);
                Assert.That(map.SupportsSweep(new NavPoint(side*65,23),fork,profile.TankCollisionRadius),Is.True);
                Assert.That(Math.Abs(fork.Z-flankMine.Position.Z)-2.3,Is.GreaterThan(mineClearance));
                Assert.That(map.SupportsSweep(new NavPoint(side*65,45),flankMine.Position,1),Is.True);
                Assert.That(outpost.Position.X,Is.EqualTo(side*54));
                Assert.That(outpost.Position.Z,Is.EqualTo(-47));
                Assert.That(map.SupportsFootprint(outpost.Position,profile.OutpostFootprintRadius),Is.True);
                Assert.That(map.SupportsSweep(flankMine.Position,outpost.Position,1),Is.True);
                foreach(var slot in outpost.ConstructionSlots(profile))
                    Assert.That(map.SupportsFootprint(slot.Position,2),Is.True);
            }
            var relays=sites.Where(s=>s.Kind==PlayableBuildingKind.RelayTower).ToArray();
            Assert.That(relays.All(s=>s.Position.X==0 && map.SupportsFootprint(s.Position,2)));
            Assert.That(relays.Any(s=>s.Position.Z>0) && relays.Any(s=>s.Position.Z < -30));
            var deepMine=sites.Single(s=>s.Kind==PlayableBuildingKind.Mine && s.Position.X==0);
            var lowerRelay=relays.OrderBy(s=>s.Position.Z).First();
            Assert.That(deepMine.Position.Z,Is.EqualTo(-49));
            Assert.That(lowerRelay.Position.Z,Is.EqualTo(-76));
            Assert.That(relays.Max(s=>s.Position.Z)-lowerRelay.Position.Z,Is.EqualTo(93));
            Assert.That(map.SupportsSweep(deepMine.Position,lowerRelay.Position,1),Is.False);
            foreach(int side in new[]{-1,1})
            {
                var northDoor=new NavPoint(side*30,-54);
                var southDoor=new NavPoint(side*30,-71);
                Assert.That(map.SupportsSweep(deepMine.Position,northDoor,1),Is.True);
                Assert.That(map.SupportsSweep(northDoor,southDoor,1),Is.True);
                Assert.That(map.SupportsSweep(southDoor,lowerRelay.Position,1),Is.True);
            }
            Assert.That(map.SupportsFootprint(deepMine.Position,2),Is.True);
        }

        [Test]
        public void RelayPocketHasTwoNarrowThroatsAndGentleApproaches()
        {
            var map=new ThermalRiftMap();
            var pass=map.Supports.Single(s=>s.Id=="pass");
            Assert.That(pass.Bounds.MaxZ-pass.Bounds.MinZ,Is.EqualTo(16));
            Assert.That(pass.Bounds.MaxX-pass.Bounds.MinX,Is.EqualTo(16));
            Assert.That(map.SupportAt(new NavPoint(0,30)),Is.Null);
            Assert.That(map.SupportAt(new NavPoint(0,4)),Is.Null);
            Assert.That(map.SurfaceHeight(new NavPoint(0,17)),Is.EqualTo(-1.5));
            foreach(int side in new[]{-1,1})
            {
                double previous=-1.5;
                for(int x=16;x<=33;x++)
                {
                    double height=map.SurfaceHeight(new NavPoint(side*x,17));
                    Assert.That(height-previous,Is.InRange(-1e-8,.14));
                    previous=height;
                }
                Assert.That(previous,Is.EqualTo(0).Within(1e-8));
                Assert.That(map.SurfaceHeight(new NavPoint(side*24.5,17)),Is.EqualTo(-.75).Within(1e-8));
            }
            foreach(int side in new[]{-1,1})
                foreach(var (x,half) in new[]{(0d,8d),(20,4),(25,4),(33,6)})
                    foreach(int edge in new[]{-1,1})
                    {
                        double probe=side*(x==33 ? 32.99 : x);
                        Assert.That(map.SupportsFootprint(new NavPoint(probe,17+edge*(half-.1)),.03),Is.True);
                        Assert.That(map.SupportAt(new NavPoint(probe,17+edge*(half+.1))),Is.Null);
                    }
            foreach(double z in new[]{14.1,17,19.9})
                Assert.That(map.SupportsSweep(new NavPoint(-33,z),new NavPoint(33,z),1),Is.True);
            Assert.That(map.SupportsSweep(new NavPoint(-50,22),new NavPoint(50,22),1),Is.False);
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void NorthernYardKeepsTheStockRingAndCoversItsExitWhenBuilt(int side)
        {
            var map=new ThermalRiftMap();
            var defaults=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            var store=new Spacewars.Presentation.NativeBalanceStore(defaults,
                System.IO.Path.Combine(System.IO.Path.GetTempPath(),"thermal-yard-"+Guid.NewGuid()+".json"),
                authoring:false,startOnRelease:true);
            var p=PlayableProfile.Create(store.Active.CopyData(),map);
            TestContext.WriteLine("Map "+map.Id+" rev "+map.Revision+", profile "+store.ActiveIdentity);
            var outposts=map.Sites(p).Where(s=>s.Kind==PlayableBuildingKind.Outpost && s.Position.X*side>0).ToArray();
            var yard=outposts.Single(s=>s.Position.Z>0);
            var stock=outposts.Single(s=>s.Position.Z<0);
            var slots=yard.ConstructionSlots(p).ToArray();
            Assert.That(slots.Length,Is.EqualTo(6));
            double angle=yard.Slots[0].Heading;
            foreach(var original in stock.ConstructionSlots(p))
            {
                var slot=slots.Single(s=>s.Id==original.Id);
                double x=original.Position.X-stock.Position.X,z=original.Position.Z-stock.Position.Z;
                Assert.That(slot.Position.X-yard.Position.X,Is.EqualTo(Math.Cos(angle)*x-Math.Sin(angle)*z).Within(.00001));
                Assert.That(slot.Position.Z-yard.Position.Z,Is.EqualTo(Math.Sin(angle)*x+Math.Cos(angle)*z).Within(.00001));
            }

            NavObstacle Square(NavPoint pos,double r)=>new NavObstacle(pos.X-r,pos.Z-r,pos.X+r,pos.Z+r);
            double ordinary=Math.Max(p.HangarFootprintRadius,Math.Max(p.FactoryFootprintRadius,
                Math.Max(p.ScienceFootprintRadius,p.RefineryFootprintRadius)));
            var buildings=new List<NavObstacle>{Square(yard.Position,p.OutpostFootprintRadius)};
            buildings.AddRange(yard.Slots.Select(s=>Square(s.Position,ordinary)));
            var target=new NavPoint(side*34,16);
            var sight=new NavGeometry(map.HalfExtent,map.Solids.Concat(buildings).ToArray(),map.Revision);
            var turrets=yard.DefenseSlots(p);
            int guns=turrets.Count(s=>Math.Pow(s.Position.X-target.X,2)+Math.Pow(s.Position.Z-target.Z,2)<=p.TurretRange*p.TurretRange
                && sight.SegmentFree(s.Position,target,0));
            Assert.That(guns,Is.EqualTo(2),"Two ordinary turrets cover the same point at the exit");
            buildings.AddRange(turrets.Select(s=>Square(s.Position,p.TurretFootprintRadius)));
            foreach(var building in buildings)
                foreach(double x in new[]{building.MinX,building.MaxX})
                    foreach(double z in new[]{building.MinZ,building.MaxZ})
                        Assert.That(map.SupportAt(new NavPoint(x,z))?.HeightAt(new NavPoint(x,z)),Is.EqualTo(0));

            var ground=new NavGeometry(map.HalfExtent,map.MovementBlockers.Concat(buildings).ToArray(),map.Revision);
            bool Drive(NavPoint a,NavPoint b)=>ground.SegmentFree(a,b,p.TankCollisionRadius)
                && map.SupportsSweep(a,b,p.TankCollisionRadius);
            var staging=new NavPoint(side*57,3);
            Assert.That(ground.IsFree(staging,4),Is.True,"Open gathering space behind the yard");
            var approach=new NavPoint(side*53,21.5);
            Assert.That(Drive(staging,approach) && Drive(approach,new NavPoint(side*34,21.5))
                && Drive(new NavPoint(side*34,21.5),new NavPoint(side*23,17)),Is.True,"Clear lane past the yard");
            // Reach each factory exit from the gathering area with all six slots occupied.
            var seen=new HashSet<(int x,int z)>{((int)staging.X,(int)staging.Z)};
            var queue=new Queue<(int x,int z)>(seen);
            var neighbours=new[]{(1,0),(-1,0),(0,1),(0,-1)};
            while(queue.Count>0)
            {
                var (x,z)=queue.Dequeue();
                foreach(var (dx,dz) in neighbours)
                {
                    var next=(x+dx,z+dz);
                    if(next.Item1*side<30 || next.Item1*side>60 || next.Item2< -7 || next.Item2>22 ||
                        seen.Contains(next) || !Drive(new NavPoint(x,z),new NavPoint(next.Item1,next.Item2)))continue;
                    seen.Add(next);
                    queue.Enqueue(next);
                }
            }
            foreach(var slot in yard.Slots)
            {
                var exit=new NavPoint(slot.Position.X,slot.Position.Z-p.FactoryExitDistance);
                Assert.That(seen.Any(cell=>Math.Abs(cell.x-exit.X)<=1 && Math.Abs(cell.z-exit.Z)<=1
                    && Drive(exit,new NavPoint(cell.x,cell.z))),Is.True,"Factory exit "+slot.Id);
            }
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void BaseDescentStartsBeyondTheBuildPadsAndRollsOntoTheTerrace(int side)
        {
            var map=new ThermalRiftMap();
            var profile=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            foreach(var home in map.Sites(profile).Where(s=>s.Kind==PlayableBuildingKind.Headquarters && s.Position.X*side>0))
            {
                foreach(var slot in home.ConstructionSlots(profile))
                {
                    Assert.That(slot.Position.Z-ThermalRiftMap.PlateauEdge,Is.GreaterThan(6));
                    Assert.That(map.SurfaceHeight(slot.Position),Is.EqualTo(8));
                }
            }
            Assert.That(62-ThermalRiftMap.PlateauEdge,Is.EqualTo(18+2d/3).Within(1e-8));
            double crest=ThermalRiftMap.PlateauEdge, foot=ThermalRiftMap.RampFootZ;
            foreach(double x in new[]{51d,65d,79d})
            {
                Assert.That(map.SupportsSweep(new NavPoint(side*x,55),new NavPoint(side*x,20),1),Is.True);
                foreach(var (offset,y) in new[]{(0d,0d),(1,.2),(10,4),(19,7.8),(20,8)})
                    Assert.That(map.SurfaceHeight(new NavPoint(side*x,foot+offset)),Is.EqualTo(y).Within(1e-8));
            }
            // Survey the straight opening at the crest and the curved shoulder tangencies at the foot.
            foreach(var (z,inner,outer) in new[]{(crest-.01,49d,81d),(foot+.001,39.4,93d)})
            {
                foreach(var x in new[]{inner+.05,outer-.05})
                    Assert.That(map.SupportAt(new NavPoint(side*x,z))?.Id,Is.EqualTo("descent"));
                foreach(var x in new[]{inner-.05,outer+.05})
                    Assert.That(map.SupportAt(new NavPoint(side*x,z))?.Id,Is.EqualTo("shoulder"));
            }
            foreach(var shoulder in map.Supports.Where(s=>s.SurfaceId.StartsWith(side<0?"west-":"east-") && s.Id=="shoulder"))
            {
                var outline=shoulder.Bounds.Footprint.Vertices;
                for(int i=0;i<outline.Count;i++)
                {
                    var a=outline[(i+outline.Count-1)%outline.Count];var b=outline[i];var c=outline[(i+1)%outline.Count];
                    double ab=System.Math.Atan2(b.Z-a.Z,b.X-a.X), bc=System.Math.Atan2(c.Z-b.Z,c.X-b.X);
                    Assert.That(System.Math.Cos(bc-ab),Is.GreaterThan(.7),"abrupt rock shoulder corner");
                }
            }
            Assert.That(Spacewars.Presentation.GroundTrailSurface.At(map,new NavPoint(side*65,crest+2.5)),
                Is.EqualTo(Spacewars.Presentation.GroundTrailSurfaceKind.Hard));
            Assert.That(Spacewars.Presentation.GroundTrailSurface.At(map,new NavPoint(side*65,foot+10)),
                Is.EqualTo(Spacewars.Presentation.GroundTrailSurfaceKind.Hard));
            foreach(var x in new[]{55d,75d})
                Assert.That(Spacewars.Presentation.GroundTrailSurface.At(map,new NavPoint(side*x,foot+10)),
                    Is.EqualTo(Spacewars.Presentation.GroundTrailSurfaceKind.Snow));
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void SouthernEntranceHasThirteenMetresBetweenBuildingFootprints(int side)
        {
            var map=new ThermalRiftMap();
            var corner=new NavPoint(side*37,-75);
            var hall=map.Solids.Single(s=>s.Contains(new NavPoint(side*24,-67)));
            var foundation=map.Solids.Single(s=>s.Contains(new NavPoint(side*41,-82)));
            double gapSquared=foundation.Footprint.Vertices.Min(p=>hall.Footprint.DistanceSquared(p));
            Assert.That(gapSquared,Is.EqualTo(13*13).Within(1e-8));
            Assert.That(hall.Footprint.DistanceSquared(corner),Is.EqualTo(gapSquared).Within(1e-8));
            var throat=new NavPoint(side*31,-72.5);
            Assert.That(map.SupportsFootprint(throat,6.45),Is.True);
            Assert.That(map.SupportsFootprint(throat,6.55),Is.False);
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void ScoutGetsOneContinuousRouteFromBaseToOppositeBank(int side)
        {
            var map=new ThermalRiftMap();
            var profile=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            var geometry=new NavGeometry(map.HalfExtent,map.MovementBlockers.ToArray(),map.Revision);
            var session=new NavigationSession(1,geometry,profile.Navigation,null,map){UsesRecastGroundRoutes=true};
            try
            {
                session.ConfigureMarch(4,profile.Revision);
                session.Crowd.Add(1,new NavPoint(side*53,62),profile.ExplorerCollisionRadius,profile.ExplorerSpeed,
                    profile.Navigation.TankTurnSpeed,canYield:true);
                Assert.That(session.MoveGroup(new[]{1},new[]{new NavPoint(-side*40,13)}),Is.True);
                var binding=new PlayableRouteBinding(geometry,profile,session.Admission,session.RoutePort);
                using(var host=new Spacewars.Presentation.UnityHostRouteService())
                    for(int i=0;i<512 && session.AppliedResults==0;i++){host.Service(binding,8);session.ApplyResults();}
                Assert.That(session.AppliedResults,Is.EqualTo(1));
                Assert.That(session.TechnicalFailureFor(1),Is.Null);
                Assert.That(session.Crowd.Units.Single().Moving,Is.True);
            }
            finally { session.ReleaseCommittedHostRoot(); }
        }

        [Test]
        public void GroundSupportsJoinViaSouthernTerraceAndLeaveBothVoidsOpen()
        {
            var map=new ThermalRiftMap();
            double valleyNorth=map.Supports.Where(s=>s.Id=="station").Max(s=>s.Bounds.MaxZ);
            double valleySouth=map.Supports.Where(s=>s.Id=="station").Min(s=>s.Bounds.MinZ);
            Assert.That((valleyNorth-valleySouth)/(2*map.HalfExtent),Is.EqualTo(2d/3).Within(1e-10));
            Assert.That(map.SupportAt(new NavPoint(0,75)),Is.Null);
            Assert.That(map.SupportAt(new NavPoint(0,-10)),Is.Null);
            Assert.That(map.SupportsSweep(new NavPoint(-65,75),new NavPoint(65,75),1),Is.False);
            foreach(int side in new[]{-1,1})
            {
                var high=new NavPoint(side*64,57);
                var low=new NavPoint(side*64,20);
                Assert.That(map.SurfaceHeight(high),Is.EqualTo(ThermalRiftMap.Summit));
                Assert.That(map.SurfaceHeight(low),Is.Zero);
                Assert.That(map.SupportsSweep(high,low,1),Is.True);
            }
            // The broad terrace remains available to a ground formation bypassing the northern yards.
            Assert.That(map.SupportsSweep(new NavPoint(-52,-41),new NavPoint(52,-41),5),Is.True);
            Assert.That(map.SupportsSweep(new NavPoint(-64,17),new NavPoint(64,17),1),Is.True);
        }
    }
}
