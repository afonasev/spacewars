using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using System.Globalization;
using Spacewars.Simulation;
namespace Spacewars.Tests.EditMode
{
    public sealed class PlayableBallisticsTests
    {
        [Serializable]private class Case{public double arc,duration,midY,progress,x,y;public bool wall;public int[] hits;}
        private static BallisticBody Body(int id,double x,double z,PlayableOwner owner=PlayableOwner.Enemy,bool building=false,double radius=1,double height=2)=>new BallisticBody(id,owner,new NavPoint(x,z),default,radius,height,100,building);

        [TestCase(false)][TestCase(true)]
        public void ContactFilterPassesFriendlyBodyAndKeepsHostileIntercept(bool building)
        {
            var friend=Body(2,3,0,PlayableOwner.Player,building,height:8);
            var enemy=Body(3,8,0,PlayableOwner.Enemy,building,height:8);
            var flight=new BallisticFlight(new BallisticPoint(0,1,0),new BallisticPoint(10,1,0),0,10);
            var hit=PlayableBallistics.FirstContact(flight,.09,Array.Empty<NavObstacle>(),1.74,new[]{friend,enemy},1,canContact:owner=>owner!=PlayableOwner.Player).Value;
            Assert.AreEqual(enemy.Id,hit.BodyId);Assert.Greater(hit.Point.X,6);
        }
        [TestCase(0d)][TestCase(.09)][TestCase(2d)]
        public void TerrainBroadPhasePreservesEverySampleOnAuthoredMossAndBoundaryCases(double radius)
        {
            var map=new MossHighlandMap();var random=new Random(1564176781);
            var solids=map.Solids.Concat(new[]{new NavObstacle(-1,-3,1,3),new NavObstacle(new NavPoint(5,5),2),
                new NavObstacle(new NavPolygon(new[]{new NavPoint(-7,-5),new NavPoint(-3,-4),new NavPoint(-5,0)}),1,4)}).ToArray();
            bool Full(BallisticPoint a,BallisticPoint b){
                double distance=Math.Sqrt(Math.Pow(b.X-a.X,2)+Math.Pow(b.Z-a.Z,2)+Math.Pow(b.Y-a.Y,2));int steps=Math.Max(1,(int)Math.Ceiling(distance/.025));
                for(int i=0;i<=steps;i++){double t=(double)i/steps;var point=new BallisticPoint(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t,a.Z+(b.Z-a.Z)*t);
                    if(point.Y-radius<map.SurfaceHeight(point.Ground)-1e-5)return false;
                    foreach(var solid in solids)if(point.Y+radius>=solid.Bottom&&point.Y-radius<=(double.IsNaN(solid.Top)?3:solid.Top)&&
                        point.X+radius>=solid.MinX&&point.X-radius<=solid.MaxX&&point.Z+radius>=solid.MinZ&&point.Z-radius<=solid.MaxZ&&solid.DistanceSquared(point.Ground)<=radius*radius)return false;
                }return true;
            }
            void Compare(BallisticPoint a, BallisticPoint b, string label)
            {
                bool expected = Full(a, b);
                Assert.AreEqual(expected, PlayableBallistics.TerrainLineClear(a,b,radius,solids,3,map.SurfaceHeight), label);
                Assert.AreEqual(expected, PlayableBallistics.SupportLineClear(a,b,radius,solids,3,map), label);
            }
            for(int i=0;i<120;i++){
                var a=new BallisticPoint(random.NextDouble()*120-60,random.NextDouble()*6,random.NextDouble()*120-60);
                var b=i%10==0?a:new BallisticPoint(random.NextDouble()*120-60,random.NextDouble()*6,random.NextDouble()*120-60);
                Compare(a,b,"ray "+i);
            }
            foreach(double edge in new[]{-1-radius,-1-radius-1e-10,1+radius,1+radius+1e-10}){
                var a=new BallisticPoint(edge,2,-3);var b=new BallisticPoint(edge,2,3);
                Compare(a,b,"tangent "+edge);
            }
        }

        [Test]public void BuildingsInterceptAndShieldWhileUnitsDoNot()
        {
            var wall=Body(3,5,0,building:true,radius:.5,height:6);var target=Body(4,6,0);var friend=Body(5,4,1,PlayableOwner.Player);
            var bodies=new[]{wall,target,friend};var f=new BallisticFlight(new BallisticPoint(0,1.15,0),new BallisticPoint(10,0,0),4,12);var hit=PlayableBallistics.FirstContact(f,.09,Array.Empty<NavObstacle>(),1.74,bodies,1).Value;
            Assert.AreEqual(3,hit.BuildingId);Assert.Less(hit.Progress,.5);
            var impact=new BallisticPoint(4,0,0);Assert.False(PlayableBallistics.BlastHits(impact,4,target,Array.Empty<NavObstacle>(),1.74,bodies));Assert.True(PlayableBallistics.BlastHits(impact,4,friend,Array.Empty<NavObstacle>(),1.74,bodies));
            var units=new[]{Body(3,5,0),target,friend};Assert.True(PlayableBallistics.BlastHits(impact,4,target,Array.Empty<NavObstacle>(),1.74,units));
        }
        [Test]public void RuntimeRechecksNewBuildingAndFootprintEdge()
        {
            var f=new BallisticFlight(new BallisticPoint(0,1.15,0),new BallisticPoint(10,0,0),4,12);Assert.Null(PlayableBallistics.FirstContact(f,.09,Array.Empty<NavObstacle>(),1.74,Array.Empty<BallisticBody>(),1,0,.3));
            var blocker=Body(9,5,0,building:true,height:8);Assert.NotNull(PlayableBallistics.FirstContact(f,.09,Array.Empty<NavObstacle>(),1.74,new[]{blocker},1,.3,.6));
            var edge=Body(3,2.4,0);Assert.True(PlayableBallistics.BlastHits(new BallisticPoint(0,0,0),1.4,edge,Array.Empty<NavObstacle>(),1.74,new[]{edge}));
        }
    }
}
