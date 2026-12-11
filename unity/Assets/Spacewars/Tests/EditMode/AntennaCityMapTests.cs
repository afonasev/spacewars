using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
namespace Spacewars.Tests.EditMode
{
    public sealed class AntennaCityMapTests
    {
        static readonly MethodInfo Create=typeof(PlayableRuntime).Assembly.GetType("Spacewars.Runtime.NativeLobbyMatch").GetMethod("Create",BindingFlags.Static|BindingFlags.NonPublic);
        static OfflineMatchConfiguration Config(PlayableProfile p,NativeLobbyConfiguration setup)=>(OfflineMatchConfiguration)Create.Invoke(null,new object[]{p,setup});
        static NativeLobbyConfiguration Setup(int count,int teamSize,int seed){var setup=new NativeLobbyConfiguration{AntennaCity=true,HasExplicitSeed=true,ExplicitSeed=seed};setup.InitializeParticipants();setup.Participants.RemoveRange(count,6-count);for(int i=0;i<count;i++)setup.Participants[i].Team=i/teamSize+1;return setup;}
        [Test] public void StreetBasesSitesAndConstructionExitsMatchV02()
        {
            var map=new AntennaCityMap();var p=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);var sites=map.Sites(p);
            Assert.AreEqual(27,sites.Length);Assert.AreEqual(6,sites.Count(s=>s.Kind==PlayableBuildingKind.Headquarters));Assert.AreEqual(6,sites.Count(s=>s.Kind==PlayableBuildingKind.Outpost));Assert.AreEqual(12,sites.Count(s=>s.Kind==PlayableBuildingKind.Mine));Assert.AreEqual(3,sites.Count(s=>s.Kind==PlayableBuildingKind.RelayTower));
            Assert.AreEqual(48,sites.Sum(s=>s.Slots.Count));Assert.GreaterOrEqual(map.Blocks.Count,60,"Dense authored city blocks");Assert.AreEqual(6,map.Supports.Count(s=>s.Id.Contains("ramp")));Assert.True(PartitionNavigationProvider.SupportsTerrain(map));
            double ordinary=Math.Max(p.HangarFootprintRadius,Math.Max(p.FactoryFootprintRadius,Math.Max(p.ScienceFootprintRadius,p.RefineryFootprintRadius)));
            foreach(var site in sites){Assert.True(map.SupportsFootprint(site.Position,site.Kind==PlayableBuildingKind.Mine?p.MineFootprintRadius:p.HeadquartersFootprintRadius),"site "+site.Id);Assert.AreEqual(site.Id>=25?4:0,map.SurfaceHeight(site.Position),1e-8);
                foreach(var slot in site.Slots){Assert.True(map.SupportsFootprint(slot.Position,ordinary+p.TankCollisionRadius),"slot "+site.Id+"/"+slot.Id);Assert.True(map.SupportsFootprint(new NavPoint(slot.Position.X,slot.Position.Z-p.FactoryExitDistance),p.TankCollisionRadius),"exit "+site.Id+"/"+slot.Id);}
                foreach(var slot in site.DefenseSlots(p))Assert.True(map.SupportsFootprint(slot.Position,p.TurretFootprintRadius*Math.Sqrt(2)+p.TankCollisionRadius),"defense "+site.Id+"/"+slot.Id);
            }
        }
        [Test] public void AllYardsUseTheirStreetFrameAndKeepExistingSiteAnchors()
        {
            var map=new AntennaCityMap();var p=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);var sites=map.Sites(p);
            Assert.AreEqual(24,map.Yards.Count);
            for(int sector=0;sector<6;sector++)for(int kind=0;kind<4;kind++){
                int id=sector+1+kind*6;var site=sites.Single(s=>s.Id==id);var yard=map.Yards[sector*4+kind];var v=yard.Footprint.Vertices;
                var expected=map.PointAt(-120+60*sector+(kind==3?30:0),kind==0?120:kind==1?82:kind==2?142:124);
                Assert.AreEqual(expected.X,site.Position.X,1e-8);Assert.AreEqual(expected.Z,site.Position.Z,1e-8);
                Assert.AreEqual(site.Position.X,v.Average(a=>a.X),1e-8);Assert.AreEqual(site.Position.Z,v.Average(a=>a.Z),1e-8);
                double angle=map.SiteHeading(id);var a=v[0];var b=v[1];Assert.AreEqual(0,(b.X-a.X)*Math.Sin(angle)-(b.Z-a.Z)*Math.Cos(angle),1e-7,"yard axis "+id);
                double padAngle = kind == 0 ? new[] {13.5, 22.5, 36, -22.5, -13.5, 0}[sector] * Math.PI / 180 : 0;
                var expectedPads = new TerritorySite(id,site.Kind,site.Position,p,padAngle);
                CollectionAssert.AreEqual(expectedPads.Slots.Select(slot=>slot.Position.X),site.Slots.Select(slot=>slot.Position.X));
                CollectionAssert.AreEqual(expectedPads.Slots.Select(slot=>slot.Position.Z),site.Slots.Select(slot=>slot.Position.Z));
            }
        }
        [TestCase(1d,4d)][TestCase(1.25d,5d)]
        public void EveryRampConnectsBothWaysAndCliffsNeverShortcut(double scale,double height)
        {
            var map=new AntennaCityMap(new AntennaCityProfileData{scale=scale,plazaHeight=height});double r=PlayableProfile.Default.TankCollisionRadius;
            for(int i=0;i<3;i++){
                foreach(int side in new[]{-1,1}){var lo=map.RampFoot(i,side,3);var hi=map.RampTop(i,side,3);Assert.AreEqual(0,map.SurfaceHeight(lo),1e-8);Assert.AreEqual(height,map.SurfaceHeight(hi),1e-8);Assert.True(map.SupportsSweep(lo,hi,r),"up "+i+"/"+side);Assert.True(map.SupportsSweep(hi,lo,r),"down "+i+"/"+side);}
                Assert.False(map.SupportsSweep(map.Local(-90+120*i,52,0,18),map.Local(-90+120*i,52,0,10),r),"plaza side cliff "+i);
            }
            Assert.False(map.SupportsFootprint(map.PointAt(0,171),r));Assert.False(map.SupportsFootprint(new NavPoint(0,0),r));
        }
        [Test] public void InnerCrossPassagesRetainTheirProfileClearance()
        {
            var map=new AntennaCityMap();double radius=map.DistrictPassageWidth/2-1;
            for(int i=0;i<6;i++){
                double angle=-90+60*i;
                // Check the two inter-block openings, outside the unchanged elevated plaza footprint.
                foreach(int side in new[]{-1,1})Assert.True(map.SupportsSweep(map.Local(angle,71.5,side*25,0),map.Local(angle,71.5,side*34,0),radius),"inner cross passage "+i+"/"+side);
            }
        }
        [TestCase(10d,1d)]
        [TestCase(12d,1d)]
        [TestCase(14d,1.25d)]
        public void AllThreeCentralHallsHaveOpenFlanks(double streetWidth,double scale)
        {
            var map=new AntennaCityMap(new AntennaCityProfileData{sideStreetWidth=streetWidth,scale=scale});
            foreach(var (angle,index) in new[]{(-30,map.StationQuarter),(90,map.WorkshopQuarter),(210,map.MunicipalHallQuarter)}){
                var solid=map.Quarters[index].Single();
                foreach(int radius in new[]{42,52,60,67})
                    Assert.True(solid.Contains(map.PointAt(angle,radius)),"continuous frontage toward the forum at "+radius);
                Assert.True(map.SupportsFootprint(map.PointAt(angle,37),1.5*scale),"open ground in front of the gallery");
                foreach(int side in new[]{-1,1})
                    Assert.True(map.SupportsSweep(map.Local(angle,44,side*20,0),map.Local(angle,52,side*20,0),1.5*scale));
                var rim=solid.Footprint.Vertices;
                foreach(var road in map.Streets)
                    for(int i=0;i<rim.Count;i++)
                        Assert.Greater(road.Footprint.SegmentDistanceSquared(rim[i],rim[(i+1)%rim.Count]),0d);
            }
        }
        [TestCase(10d,1d)]
        [TestCase(12d,1d)]
        [TestCase(14d,1.25d)]
        public void MunicipalWorksOccupyOneSolidBetweenMarkedApproaches(double streetWidth,double scale)
        {
            var map=new AntennaCityMap(new AntennaCityProfileData{sideStreetWidth=streetWidth,scale=scale});
            var hall=map.Quarters[map.MunicipalHallQuarter].Single();
            Assert.Contains(hall,map.Blocks.ToList());
            foreach(int radial in new[]{43,52,62,68})
                Assert.False(map.SupportsFootprint(map.PointAt(210,radial),0),"former gap inside the hall at "+radial);
            foreach(var road in map.Streets){
                var vertices=hall.Footprint.Vertices;
                for(int i=0;i<vertices.Count;i++)
                    Assert.Greater(road.Footprint.SegmentDistanceSquared(vertices[i],vertices[(i+1)%vertices.Count]),0d,"hall crosses marked street");
            }
        }

        [Test] public void AllSixGroundCenterApproachesAvoidPlazasAndRemainBroad()
        {
            var map=new AntennaCityMap();double radius=map.SideStreetWidth/2-1;
            for(int start=0;start<6;start++){
                var path=map.CenterApproach(start);
                for(int i=1;i<path.Length;i++){
                    Assert.True(map.SupportsSweep(path[i-1],path[i],radius),"broad approach "+start+"/"+i);
                    for(int step=0;step<=20;step++){double t=step/20d;var p=new NavPoint(path[i-1].X+(path[i].X-path[i-1].X)*t,path[i-1].Z+(path[i].Z-path[i-1].Z)*t);Assert.AreEqual("city/street",map.SupportAt(p)?.Id,"independent ground approach "+start+"/"+i);Assert.Zero(map.SurfaceHeight(p));}
                }
                Assert.True(map.SupportsSweep(path.Last(),map.CenterApproach((start+1)%6).Last(),radius),"central ground loop");
            }
            double Area(NavObstacle b){var v=b.Footprint.Vertices;double area=0;for(int i=0;i<v.Count;i++)area+=v[i].X*v[(i+1)%v.Count].Z-v[(i+1)%v.Count].X*v[i].Z;return Math.Abs(area)/2;}
            Assert.Greater(map.Blocks.Sum(Area)/Area(map.Supports.Last().Bounds),.30,"Urban mass must replace the sparse open field");
        }
        [Test] public void TwoVersusTwoUsesAllThreeOppositeAdjacentPairRotations()
        {
            var map=new AntennaCityMap();var p=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);var seen=new HashSet<string>();
            for(int seed=0;seed<64;seed++){
                var setup=Setup(4,2,seed);Assert.IsNull(setup.Validate(p,true,true));var c=Config(p,setup);var ids=c.Assignments.Select(i=>c.Starts[i].SiteId-1).ToArray();
                int[] a=ids.Take(2).OrderBy(x=>x).ToArray(),b=ids.Skip(2).OrderBy(x=>x).ToArray();int delta=(a[1]-a[0]+6)%6;Assert.True(delta==1||delta==5,"Adjacent allies");CollectionAssert.AreEquivalent(a.Select(x=>(x+3)%6),b,"Opposite enemy pair");
                seen.Add(string.Join(",",ids.OrderBy(x=>x)));CollectionAssert.AreEqual(c.Assignments,Config(p,setup).Assignments,"seed repeat");
            }
            Assert.AreEqual(3,seen.Count,"All three rotations, not one fixed side");
        }
        [TestCase(6,1)][TestCase(6,2)][TestCase(6,3)][TestCase(4,2)]
        public void OrdinaryLobbyRosterAndCurrentSaveRetainMapAndStarts(int count,int teamSize)
        {
            var map=new AntennaCityMap();var p=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);var setup=Setup(count,teamSize,19);Assert.IsNull(setup.Validate(p,true,true));Assert.True(setup.Copy().AntennaCity);
            var c=Config(p,setup);var original=new OfflineParticipantAuthority(c,1);OfflineParticipantAuthority restored=null;
            try{var bytes=original.CaptureBytes();restored=OfflineParticipantAuthority.Restore(bytes,c);CollectionAssert.AreEqual(bytes,restored.CaptureBytes());
                for(int i=0;i<count;i++){var v=original.View(c.Roster[i].Id);var home=v.Buildings.Single(b=>b.Owner==v.Owner&&b.Kind==PlayableBuildingKind.Headquarters);Assert.AreEqual(c.Starts[c.Assignments[i]].SiteId,home.SiteId);Assert.True(map.SupportsFootprint(c.Starts[c.Assignments[i]].ExplorerAnchor,p.ExplorerCollisionRadius));}
                var wrong=new AntennaCityMap(new AntennaCityProfileData{plazaHeight=3});var wrongConfig=Config(PlayableProfile.Create(p.CopyData(),wrong),setup);Assert.Throws<ArgumentException>(()=>OfflineParticipantAuthority.Restore(bytes,wrongConfig));
            }finally{original.Domain.DestroyOwnedNavigation();restored?.Domain.DestroyOwnedNavigation();}
        }
    }
}
