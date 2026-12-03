using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class ThermalRiftMapTests
    {
        [TestCase(2,7)]
        [TestCase(4,2026)]
        public void LobbyPutsTeamsOnOpposingPlateaus(int count,int seed)
        {
            var map=new ThermalRiftMap();
            var profile=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            var lobby=new NativeLobbyConfiguration{ThermalRift=true,HasExplicitSeed=true,ExplicitSeed=seed};
            lobby.InitializeParticipants();
            if(count==2)lobby.Participants.RemoveRange(1,2);
            var match=NativeLobbyMatch.Create(profile,lobby);
            var teams=match.Roster.Select((p,i)=>(p.Team,X:match.Starts[match.Assignments[i]].Position.X))
                .GroupBy(s=>s.Team).ToArray();
            Assert.That(teams.Length,Is.EqualTo(2));
            Assert.That(teams.All(t=>t.Select(s=>System.Math.Sign(s.X)).Distinct().Count()==1));
            Assert.That(teams[0].First().X*teams[1].First().X,Is.Negative);
            Assert.That(match.Sites.Count(s=>s.Kind==PlayableBuildingKind.Headquarters),Is.EqualTo(count));
        }

        [Test]
        public void ObjectivesConnectTheDescentAndBothSouthernBranches()
        {
            var map=new ThermalRiftMap();
            var profile=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            var sites=map.Sites(profile);
            Assert.That(sites.Count(s=>s.Kind==PlayableBuildingKind.Mine),Is.EqualTo(5));
            Assert.That(sites.Count(s=>s.Kind==PlayableBuildingKind.Outpost),Is.EqualTo(2));
            Assert.That(sites.Count(s=>s.Kind==PlayableBuildingKind.RelayTower),Is.EqualTo(2));
            foreach(int side in new[]{-1,1})
            {
                var mines=sites.Where(s=>s.Kind==PlayableBuildingKind.Mine && s.Position.X*side>0).ToArray();
                var homeMine=mines.Single(s=>s.Position.Z>ThermalRiftMap.PlateauEdge);
                var flankMine=mines.Single(s=>s.Position.Z>0 && s.Position.Z<ThermalRiftMap.ValleyEdge);
                var outpost=sites.Single(s=>s.Kind==PlayableBuildingKind.Outpost && s.Position.X*side>0);
                Assert.That(map.SupportsFootprint(homeMine.Position,2),Is.True);
                Assert.That(map.SupportsSweep(new NavPoint(side*65,45),flankMine.Position,1),Is.True);
                Assert.That(outpost.Position.Z,Is.LessThan(-30));
                Assert.That(map.SupportsSweep(flankMine.Position,outpost.Position,1),Is.True);
                foreach(var slot in outpost.ConstructionSlots(profile))
                    Assert.That(map.SupportsFootprint(slot.Position,2),Is.True);
            }
            var relays=sites.Where(s=>s.Kind==PlayableBuildingKind.RelayTower).ToArray();
            Assert.That(relays.All(s=>s.Position.X==0 && map.SupportsFootprint(s.Position,2)));
            Assert.That(relays.Any(s=>s.Position.Z>0) && relays.Any(s=>s.Position.Z < -30));
            var deepMine=sites.Single(s=>s.Kind==PlayableBuildingKind.Mine && s.Position.X==0);
            Assert.That(deepMine.Position.Z,Is.LessThan(relays.Min(s=>s.Position.Z)));
            Assert.That(map.SupportsFootprint(deepMine.Position,2),Is.True);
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
            Assert.That(map.SupportsSweep(new NavPoint(-64,20),new NavPoint(64,20),1),Is.True);
        }
    }
}
