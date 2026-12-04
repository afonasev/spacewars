using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
namespace Spacewars.Tests.EditMode
{
    public sealed class CrowdClearanceReuseTests
    {
        const double Dt=1d/30;
        static byte[] Bytes(NavigationSession s){using(var state=s.CaptureOwnedState())return WorldWire.Pack(w=>WorldWire.Write(w,state));}
        static void Destroy(NavigationSession s){if(s==null)return;s.DestroyNavigationAuthority();Assert.Zero(s.PhysicalHostBudget.PhysicalBytes);Assert.Zero(s.PhysicalHostBudget.HeldBytes);Assert.Zero(s.PhysicalHostBudget.ActiveScopes);}
        static NavGeometry Geometry(int scenario)=>new NavGeometry(144,scenario==2?new[]{new NavObstacle(81,-.4,81.2,.4)}:Array.Empty<NavObstacle>(),1);
        static NavigationSession Create(int count,int scenario)
        {
            var map=new AiTestMap();var g=Geometry(scenario);
            var s=new NavigationSession(1,g,PlayableProfile.Default.Navigation,terrain:map);
            for(int i=0;i<count;i++){
                double angle=(i/50)*Math.PI/4;int k=i%50;
                var p=new NavPoint(Math.Cos(angle)*80+(k%7)*2.2,Math.Sin(angle)*80+(k/7)*2.2);
                var u=s.Crowd.Add(i+1,p,.72,4,4.5,canYield:true);
                var goal=new NavPoint(p.X+20,p.Z+7);u.Heading=scenario%2==0?Math.PI:.2;
                if(scenario==1){goal=new NavPoint(p.X-1,p.Z);u.Heading=0;u.ReverseDistance=3;u.ReverseSpeedRatio=.5;u.ReverseConeRadians=.4;}
                Assert.True(s.Crowd.SetRoute(u.Id,goal,scenario==2?new[]{new NavPoint(p.X,p.Z+3),goal}:new[]{goal}));
                if(i%13==0)s.Crowd.Stop(u.Id,true);else if(i%17==0)s.Crowd.Stop(u.Id,false);
            }
            return s;
        }
        static void Switch(bool reuse){NavCrowdMotion.DisableSelectClearanceReuseForQa=!reuse;NavCrowdMotion.CountSelectClearanceForQa=true;NavCrowdMotion.SelectClearanceCallsForQa=NavCrowdMotion.SelectClearanceHitsForQa=0;}
        [TearDown] public void Reset(){NavCrowdMotion.DisableSelectClearanceReuseForQa=false;NavCrowdMotion.CountSelectClearanceForQa=false;}
        [Test] public void OwnerQualifiedShortReverseMovesOnFirstTickWithoutTurningTheHull()
        {
            var geometry=new NavGeometry(64,Array.Empty<NavObstacle>(),1);
            var crowd=new NavCrowd(geometry,PlayableProfile.Default.Navigation);
            try
            {
                var backed=crowd.Add(1,new NavPoint(0,0),.72,4,4.5);
                var ordinary=crowd.Add(2,new NavPoint(0,5),.72,4,4.5);
                foreach(var unit in new[]{backed,ordinary})
                {
                    unit.Heading=0;
                    unit.ReverseSpeedRatio=.45;
                    unit.ReverseConeRadians=.4;
                    var goal=new NavPoint(-1,unit.Position.Z);
                    Assert.True(crowd.SetRoute(unit.Id,goal,new[]{goal}));
                }
                crowd.OwnedShortReverseDistance=unit=>unit.Id==1?1.5:0;
                crowd.Step(Dt);
                Assert.Less(backed.Position.X,0);
                Assert.AreEqual(0,backed.Heading);
                Assert.AreEqual(0,ordinary.Position.X);
                Assert.AreNotEqual(0,ordinary.Heading);
                Assert.AreEqual(0,backed.ReverseDistance,"The owner input is transient.");
            }
            finally{crowd.ReleaseCrowdStorage();}
        }

        sealed class OpenMotorClearance : INavMotionClearance
        {
            public bool ClearMotion(int actor,NavPoint end)=>true;
        }

        [Test] public void ShortReverseCanUseAnIntermediateGuideOnItsSegment()
        {
            var p=PlayableProfile.Default.Navigation;
            var goal=new NavPoint(-1.4,0);
            var body=new NavMotionBody{Id=1,Position=default,Target=new NavPoint(-.7,0),Heading=0,
                Radius=.72,Speed=4,TurnSpeed=4.5,Active=true,ReverseSpeedRatio=.45,ReverseConeRadians=.4,
                OwnedShortReverseDistance=1.5};
            NavMotionProposal Move(NavMotionBody candidate)=>NavCrowdMotion.Select(new[]{candidate},0,Array.Empty<int>(),0,p,Dt,new OpenMotorClearance(),goal);
            Assert.Less(Move(body).Position.X,0);
            Assert.AreEqual(0,Move(body).Heading);
            body.Target=new NavPoint(-.7,.2);
            Assert.AreEqual(default(NavPoint),Move(body).Position);
            body.Target=new NavPoint(-.7,0);
            body.OwnedShortReverseDistance=1;
            Assert.AreEqual(default(NavPoint),Move(body).Position);
        }

        [Test] public void CapabilityIsClosedAndTestCallbacksDisableReuse()
        {
            var g=new NavGeometry(144,Array.Empty<NavObstacle>(),1);var p=PlayableProfile.Default.Navigation;
            Assert.True(new NavCrowd(g,p).StableSelectClearance);var a=new NavCrowd(g,p,new AiTestMap());Assert.True(a.StableSelectClearance);
            var crossings=new NavCrowd(g,p,new ThreeCrossingsMap(new ThreeCrossingsProfileData()));Assert.True(crossings.StableSelectClearance);
            var proving=new NavCrowd(g,p,new ProvingGroundMap());Assert.True(proving.StableSelectClearance);
            var dock=new NavCrowd(g,p,new NullDockMap());Assert.True(dock.StableSelectClearance);
            Assert.False(new NavCrowd(g,p,new StackedRampQualificationMap()).StableSelectClearance,"uncertified terrain remains an ordinary callback");
            var before=TerrainLocations.IndexedCutCandidateForTests;try{TerrainLocations.IndexedCutCandidateForTests=_=>{};Assert.False(a.StableSelectClearance);Assert.False(crossings.StableSelectClearance);Assert.False(proving.StableSelectClearance);Assert.False(dock.StableSelectClearance);}finally{TerrainLocations.IndexedCutCandidateForTests=before;}
        }
        [Test] public void PhysicalTerrainSelectPreservesTheUncachedCrowdState()
        {
            var map = new StackedRampQualificationMap();
            var geometry = new NavGeometry(map.HalfExtent, map.MovementBlockers.ToArray(), map.Revision);
            NavigationSession Column()
            {
                var session = new NavigationSession(1, geometry, PlayableProfile.Default.Navigation, terrain: map);
                for (int i = 0; i < 12; i++) {
                    var start = new NavPoint(-20 - 2 * (i / 3), 10 + 2 * (i % 3));
                    var unit = session.Crowd.Add(i + 1, start, .72, 4, 4.5, canYield: true);
                    var goal = new NavPoint(-12, 12);
                    Assert.True(session.Crowd.SetRoute(unit.Id, goal, new[] {goal}));
                }
                return session;
            }
            var reference = Column();
            var candidate = Column();
            try {
                Assert.True(candidate.Crowd.CanShareSelectQueries);
                for (int step = 0; step < 60; step++) {
                    Switch(false);
                    reference.Crowd.Step(Dt);
                    Switch(true);
                    candidate.Crowd.Step(Dt);
                    CollectionAssert.AreEqual(Bytes(reference), Bytes(candidate), "physical terrain step " + step);
                }
                Assert.Greater(candidate.Crowd.Units[0].Position.X, -20);
            } finally {
                Destroy(candidate);
                Destroy(reference);
            }
        }

        [Test] public void NullDockRampMovementMatchesTheUncachedPath()
        {
            var map = new NullDockMap();
            var geometry = new NavGeometry(map.HalfExtent, map.MovementBlockers.ToArray(), map.Revision);
            NavigationSession CreateRampColumn()
            {
                var session = new NavigationSession(1, geometry, PlayableProfile.Default.Navigation, terrain: map);
                for (int column = 0; column < 3; column++)
                for (int row = 0; row < 4; row++)
                {
                    var start = map.Point(27 + 3 * column, 61 + 3 * row);
                    var goal = map.Point(27 + 3 * column, 50);
                    int id = column * 4 + row + 1;
                    session.Crowd.Add(id, start, .72, 4, 4.5);
                    Assert.True(session.Crowd.SetRoute(id, goal, new[] { goal }));
                }
                return session;
            }
            var savedHook = TerrainLocations.IndexedCutCandidateForTests;
            NavigationSession original = null, optimized = null;
            try {
                original = CreateRampColumn();
                optimized = CreateRampColumn();
                for (int step = 0; step < 60; step++) {
                    TerrainLocations.IndexedCutCandidateForTests = _ => { };
                    original.Crowd.Step(Dt);
                    TerrainLocations.IndexedCutCandidateForTests = null;
                    optimized.Crowd.Step(Dt);
                    CollectionAssert.AreEqual(Bytes(original), Bytes(optimized), "Ramp step " + step);
                }
                Assert.True(optimized.Crowd.Units.Any(unit => unit.Location.SurfaceId == "R1"));
            } finally {
                TerrainLocations.IndexedCutCandidateForTests = savedHook;
                Destroy(optimized);
                Destroy(original);
            }
        }
        [Test] public void ProvingGroundQueriesMatchAuthoredPartitionAcrossEdgesAndCorners()
        {
            var map=new ProvingGroundMap();
            var partition=((INavArrivalPointTerrain)map).ArrivalLocations;
            var points=new[]{new NavPoint(0,0),new NavPoint(-63.5,63.5),new NavPoint(63.50000001,0),
                new NavPoint(64,-64),new NavPoint(-64,0),new NavPoint(-64.000001,0)};
            foreach(double radius in new[]{0,.5,1,64,-1,double.NaN})
            foreach(var point in points){
                Assert.AreEqual(partition.TryLocate(point,radius,out var expected),map.TryLocate(point,radius,out var actual));
                Assert.AreEqual(expected,actual);
                foreach(var surface in new[]{"open-ground","flat"}){
                    var from=new NavLocation(point,surface);
                    Assert.AreEqual(partition.Valid(from,radius),map.IsValidLocation(from,radius));
                    foreach(var to in points){
                        Assert.AreEqual(partition.Traverse(from,to,radius,out expected),map.TryTraverse(from,to,radius,out actual));
                        Assert.AreEqual(expected,actual);
                    }
                }
            }
        }
        [Test] public void SweptPeerQueryMatchesEveryLiveDiscOnLongAndShortSegments()
        {
            var session=new NavigationSession(1,new NavGeometry(64,Array.Empty<NavObstacle>(),1),PlayableProfile.Default.Navigation);
            try{
                var crowd=session.Crowd;
                for(int i=0;i<40;i++)crowd.Add(i+1,new NavPoint(i%8*6-21,i/8*6-12),.5+i%3*.25,4,4);
                var self=crowd.Units[0];
                var method = typeof(NavCrowd).GetMethod("UnitFree", BindingFlags.Instance | BindingFlags.NonPublic,
                    binder: null, types: new[] { typeof(NavUnit), typeof(NavPoint), typeof(NavPoint), typeof(double) },
                    modifiers: null);
                var query=(Func<NavUnit,NavPoint,NavPoint,double,bool>)method.CreateDelegate(typeof(Func<NavUnit,NavPoint,NavPoint,double,bool>),crowd);
                var random=new Random(7103);
                void Check(NavPoint a,NavPoint b){
                    double dx=b.X-a.X,dz=b.Z-a.Z,length=dx*dx+dz*dz;
                    bool expected=true;
                    foreach(var peer in crowd.Units){
                        if(peer==self)continue;
                        double t=length==0?0:Math.Max(0,Math.Min(1,((peer.Position.X-a.X)*dx+(peer.Position.Z-a.Z)*dz)/length));
                        double x=peer.Position.X-(a.X+t*dx),z=peer.Position.Z-(a.Z+t*dz),r=self.Radius+peer.Radius;
                        if(x*x+z*z<r*r-1e-9){expected=false;break;}
                    }
                    Assert.AreEqual(expected,query(self,a,b,0));
                }
                Check(new NavPoint(-40,-13.25),new NavPoint(40,-13.25));
                Check(new NavPoint(-15,-12),new NavPoint(-15,-12));
                for(int i=0;i<500;i++){
                    var start=new NavPoint(random.Next(-50,51),random.Next(-50,51));
                    double scale=i%2==0?.025:1;
                    var end=new NavPoint(start.X+random.Next(-40,41)*scale,start.Z+random.Next(-40,41)*scale);
                    Check(start,end);Check(end,start);
                }
            }finally{Destroy(session);}
        }
        [TestCase(0)][TestCase(1)][TestCase(2)] public void ActualProductionCurrentSaveHoldCancelReverseAndNextStepAreExact(int scenario)
        {
            NavigationSession a=null,b=null,cold=null;try{
                a=Create(24,scenario);b=Create(24,scenario);CollectionAssert.AreEqual(Bytes(a),Bytes(b));
                for(int step=0;step<4;step++){
                    if(step==2){a.Crowd.Stop(2,true);b.Crowd.Stop(2,true);a.Crowd.Stop(3,false);b.Crowd.Stop(3,false);}
                    Switch(false);a.Crowd.Step(Dt);long calls=NavCrowdMotion.SelectClearanceCallsForQa;
                    Switch(true);b.Crowd.Step(Dt);CollectionAssert.AreEqual(Bytes(a),Bytes(b),"exact movement/cursors/HOLD/stop/current-format bytes step="+step);
                    Assert.Greater(NavCrowdMotion.SelectClearanceHitsForQa,0,"actual production identical endpoint calls exist");Assert.Less(NavCrowdMotion.SelectClearanceCallsForQa,calls);
                }
                var map=new AiTestMap();cold=new NavigationSession(1,Geometry(scenario),PlayableProfile.Default.Navigation,terrain:map);
                using(var state=b.CaptureOwnedState())cold.RestoreState(state);CollectionAssert.AreEqual(Bytes(b),Bytes(cold));
                Switch(true);b.Crowd.Step(Dt);cold.Crowd.Step(Dt);CollectionAssert.AreEqual(Bytes(b),Bytes(cold),"current-format cold nextstep exact");
            }finally{Destroy(cold);Destroy(b);Destroy(a);}
        }
        static byte[] ProposalBytes(NavMotionProposal p)
        {
            using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream)){
                w.Write(BitConverter.DoubleToInt64Bits(p.Position.X));w.Write(BitConverter.DoubleToInt64Bits(p.Position.Z));w.Write(BitConverter.DoubleToInt64Bits(p.Velocity.X));w.Write(BitConverter.DoubleToInt64Bits(p.Velocity.Z));w.Write(BitConverter.DoubleToInt64Bits(p.Heading));
                w.Write(p.Blocked);w.Write(p.Overflow);w.Write(p.Refuse);w.Write(p.StaticNoWinner);w.Write(p.IndependentTurn);return stream.ToArray();
            }
        }
        [TestCase(0)][TestCase(1)][TestCase(2)] public void PureProductionProposalsAndSweepsAreBitExactBeforeJoint(int scenario)
        {
            NavigationSession s=null;try{
                s=Create(24,scenario);var before=Bytes(s);long physical=s.PhysicalHostBudget.PhysicalBytes;
                var units=s.Crowd.Units.ToArray();var bodies=units.Select(u=>new NavMotionBody{Id=u.Id,Position=u.Position,Target=u.route.Length>u.routeIndex?u.route[u.routeIndex]:u.Goal,Heading=u.Heading,Radius=u.Radius,Speed=u.Speed,TurnSpeed=u.TurnSpeed,ReverseDistance=u.ReverseDistance,ReverseSpeedRatio=u.ReverseSpeedRatio,ReverseConeRadians=u.ReverseConeRadians,Active=u.Moving&&!u.Held,Potential=!u.Held}).ToArray();
                var n=new int[bodies.Length*NavCrowdMotion.NeighborCapacity];var counts=new int[bodies.Length];var p=PlayableProfile.Default.Navigation;
                var labels=new int[bodies.Length];var speeds=new double[bodies.Length];
                NavCrowdMotion.Neighbors(bodies,n,counts,p,Dt,labels);NavCrowdMotion.ConstrainOverflowComponents(bodies,n,counts,labels,speeds,p,Dt);long hits=0;
                for(int row=0;row<bodies.Length;row++){
                    Switch(false);var a=NavCrowdMotion.Select(bodies,row,n,counts[row],p,Dt,s.Crowd,units[row].Goal);
                    Switch(true);var b=NavCrowdMotion.Select(bodies,row,n,counts[row],p,Dt,s.Crowd,units[row].Goal);hits+=NavCrowdMotion.SelectClearanceHitsForQa;
                    CollectionAssert.AreEqual(ProposalBytes(a),ProposalBytes(b),"production pre-Joint proposal bits/flags row="+row);
                    bool x=s.Crowd.Traverse(units[row].Location,a.Position,units[row].Radius,out var ax),y=s.Crowd.Traverse(units[row].Location,b.Position,units[row].Radius,out var bx);Assert.AreEqual(x,y);Assert.AreEqual(ax,bx);
                    Assert.AreEqual(Geometry(scenario).SegmentFree(units[row].Position,a.Position,units[row].Radius),Geometry(scenario).SegmentFree(units[row].Position,b.Position,units[row].Radius));
                }
                Assert.Greater(hits,0);CollectionAssert.AreEqual(before,Bytes(s),"queries/proposals have no persisted effect");Assert.AreEqual(physical,s.PhysicalHostBudget.PhysicalBytes);Assert.Zero(s.PhysicalHostBudget.HeldBytes);Assert.Zero(s.PhysicalHostBudget.ActiveScopes);
            }finally{Destroy(s);}
        }
        [Test,Timeout(180000)] public void Fixed400WholeMovementPredecessorCandidatePredecessor()
        {
            const int steps=8;var metrics=new List<string>();byte[] expected=null;string output=Environment.GetEnvironmentVariable("SPACEWARS_CLEARANCE_OUTPUT");if(output!=null)Directory.CreateDirectory(output);
            var cpu=(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),typeof(PerformanceProfile).GetMethod("CpuNow",BindingFlags.Static|BindingFlags.NonPublic));
            for(int arm=0;arm<3;arm++){
                NavigationSession s=null;try{
                    s=Create(400,0);Switch(arm==1);s.Crowd.Step(Dt);byte[] start=Bytes(s);NavCrowdMotion.SelectClearanceCallsForQa=NavCrowdMotion.SelectClearanceHitsForQa=0;
                    long allocated=GC.GetAllocatedBytesForCurrentThread(),c=cpu(),t=Stopwatch.GetTimestamp();
                    for(int step=0;step<steps;step++)s.Crowd.Step(Dt);
                    long ticks=Stopwatch.GetTimestamp()-t,usedCpu=cpu()-c,used=GC.GetAllocatedBytesForCurrentThread()-allocated;var end=Bytes(s);
                    if(expected==null)expected=end;else CollectionAssert.AreEqual(expected,end,"whole actual movement current save exact A/B/A");
                    using(var sha=SHA256.Create()){
                        string line=string.Format(CultureInfo.InvariantCulture,"arm={0},reuse={1},actors=400,steps={2},wallMs={3:R},cpuMs={4:R},allocated={5},calls={6},hits={7},startSHA={8},finalSHA={9}",arm,arm==1,steps,ticks*1000d/Stopwatch.Frequency,usedCpu/1000000d,used,NavCrowdMotion.SelectClearanceCallsForQa,NavCrowdMotion.SelectClearanceHitsForQa,BitConverter.ToString(sha.ComputeHash(start)).Replace("-",""),BitConverter.ToString(sha.ComputeHash(end)).Replace("-",""));metrics.Add(line);TestContext.WriteLine(line);
                    }
                    if(output!=null){File.WriteAllBytes(Path.Combine(output,"arm"+arm+".before"),start);File.WriteAllBytes(Path.Combine(output,"arm"+arm+".after"),end);}
                    if(arm==1)Assert.Greater(NavCrowdMotion.SelectClearanceHitsForQa,0);
                }finally{Destroy(s);}
            }
            if(output!=null)File.WriteAllLines(Path.Combine(output,"metrics.txt"),metrics);
        }
    }
}
