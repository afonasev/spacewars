using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
namespace Spacewars.Tests.EditMode
{
    public sealed class LocalWreckNavigationContractTests
    {
        const BindingFlags F=BindingFlags.NonPublic|BindingFlags.Instance;
        [TestCase(false)][TestCase(true)] public void ReachabilityResumesWithinAggregateCreditsAndMatchesOriginalGraph(bool closed)
        {
            var geometry=new NavGeometry(12,new[]{new NavObstacle(-1,-12,1,closed?12:7)},1);
            var p=PlayableProfile.Default.Navigation.ForUnit(.72,4,3);var router=new SharedFlowRouter(geometry,p);
            var from=new NavPoint(-7,0);var to=new NavPoint(7,0);bool expected=new SharedFlowRouter(geometry,p).HasPath(from,to),actual=false,done=false;
            int slices=0;while(!done&&slices++<20000){int credits=1;long before=router.ExpandedCells;done=router.TryHasPath(from,to,ref credits,out actual);Assert.That(credits,Is.InRange(0,1));Assert.LessOrEqual(router.ExpandedCells-before,1);}
            Assert.True(done);Assert.AreEqual(expected,actual);Assert.Greater(slices,1);
        }
        [Test] public void ZeroCreditsNeverReportsUnreachableOrAdvances()
        {var r=new SharedFlowRouter(new NavGeometry(10,Array.Empty<NavObstacle>(),1),NavigationProfile.Default);int credits=0;Assert.False(r.TryHasPath(default,new NavPoint(4,0),ref credits,out _));Assert.Zero(r.ExpandedCells);}
        [Test] public void WreckDeltaRejectsStaticChangesButAllowsCircleReplacementAndRemoval()
        {
            var box=new NavObstacle(-2,-2,-1,-1);var circle=new NavObstacle(new NavPoint(4,4),1);
            var before=new NavGeometry(16,new[]{box,circle},1);
            Assert.True(InstalledGeometryCertificateV2.WreckDelta(before,new NavGeometry(16,new[]{box},2)));
            Assert.True(InstalledGeometryCertificateV2.WreckDelta(before,new NavGeometry(16,new[]{box,new NavObstacle(new NavPoint(6,6),1)},2)));
            Assert.False(InstalledGeometryCertificateV2.WreckDelta(before,new NavGeometry(16,new[]{circle},2)));
        }
        [Test] public void WreckDeltaPreservesSetSemanticsForReorderDuplicatesAndStaticReplacement()
        {
            var a=new NavObstacle(-8,-8,-6,-6);var b=new NavObstacle(6,6,8,8);
            var c=new NavObstacle(new NavPoint(0,0),1);var moved=new NavObstacle(new NavPoint(2,2),1);
            var before=new NavGeometry(16,new[]{a,b,c},1);
            Assert.True(InstalledGeometryCertificateV2.WreckDelta(before,new NavGeometry(16,new[]{b,a,moved},2)),"Static order is not physical change");
            Assert.True(InstalledGeometryCertificateV2.WreckDelta(before,new NavGeometry(16,new[]{a,b,a,c,c},2)),"Exact duplicate shapes keep existing set semantics");
            Assert.True(InstalledGeometryCertificateV2.WreckDelta(before,new NavGeometry(16,new[]{a,b},2)),"Long unchanged prefix with a circular removal");
            Assert.False(InstalledGeometryCertificateV2.WreckDelta(before,new NavGeometry(16,new[]{a,new NavObstacle(7,6,9,8),c},2)),"A changed suffix box is still a static change");
            Assert.False(InstalledGeometryCertificateV2.WreckDelta(before,new NavGeometry(16,new[]{a,c},2)),"A removed suffix box is still a static change");
        }
        [TestCase(false), TestCase(true)]
        public void RemoteDecorativeWreckKeepsRouteIndicesAndCurrentSaveColdContinuation(bool individualRoute)
        {
            var p=PlayableProfile.Default;var d=new PlayableDomain(p,81,false);var kernel=new CertifiedRouteKernel();PlayableDomain cold=null;
            object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
            try{
                int dead=(int)Call("SpawnUnit",default(NavPoint),PlayableOwner.Player,PlayableEntityKind.Tank);
                int mover=(int)Call("SpawnUnit",new NavPoint(-18,-14),PlayableOwner.Player,PlayableEntityKind.Tank);
                if(individualRoute)Assert.True(d.Navigation.Move(mover,new NavPoint(-8,-14)));
                else Assert.AreEqual(PlayableCommandStatus.Applied,d.Apply(new PlayableCommand(81,1,"player-1",PlayableCommandKind.Move,new[]{mover},new NavPoint(-8,-14)),out _));
                for(int i=0;i<20000&&d.Navigation.PendingCount>0;i++){kernel.Pump(new PlayableRouteBinding(d.Geometry,p,d.Navigation.Admission,d.Navigation.RoutePort),4);d.Navigation.ApplyResults();}
                Assert.Zero(d.Navigation.PendingCount);for(int i=0;i<15;i++)d.Step(1d/30);
                d.Navigation.Crowd.TryGet(mover,out var actor);Assert.True(actor.Moving);var route=actor.Route;int index=actor.routeIndex;long request=actor.InstalledRequest;var position=actor.Position;
                Call("Damage",dead,int.MaxValue);Assert.True(actor.Moving);Assert.AreEqual(index,actor.routeIndex);Assert.AreEqual(request,actor.InstalledRequest);Assert.AreSame(route,actor.Route);Assert.AreEqual(position,actor.Position);
                Assert.NotNull(d.Navigation.InstalledExecutionFor(mover));
                Assert.False(d.Navigation.IsPending(mover));
                for(int i=0;i<40;i++)d.Step(1d/30);
                Assert.True(actor.Moving);
                Assert.AreNotEqual(position,actor.Position);
                position=actor.Position;
                index=actor.routeIndex;
                Assert.True(d.Geometry.IsFree(default,0),"The wreck must clear immediately.");
                Assert.True(actor.Moving);
                Assert.False(d.Navigation.IsPending(mover));
                Assert.AreEqual(request,actor.InstalledRequest);
                Assert.AreEqual(index,actor.routeIndex);
                Assert.AreSame(route,actor.Route);
                Assert.AreEqual(position,actor.Position);
                Assert.NotNull(d.Navigation.InstalledExecutionFor(mover));
                kernel.Clear();var bytes=d.CaptureWorldBytes(7,"local-wreck-contract");cold=PlayableDomain.RestoreWorldBytes(bytes,p,7,"local-wreck-contract");
                CollectionAssert.AreEqual(bytes,cold.CaptureWorldBytes(7,"local-wreck-contract"));
                d.Step(1d/30);cold.Step(1d/30);CollectionAssert.AreEqual(d.CaptureWorldBytes(7,"local-wreck-contract"),cold.CaptureWorldBytes(7,"local-wreck-contract"));
            }finally{kernel.Clear();d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();cold?.Navigation.ReleaseCommittedHostRoot();cold?.DestroyOwnedNavigation();Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);}
        }
        [TestCase(false), TestCase(true)]
        public void RemovedBuildingRouteRestoresAndIgnoresNewDecorativeWreck(bool obstructsRoute)
        {
            const int seed = 7;
            const string binding = "building-removal-contract";
            var profile = PlayableProfile.Default;
            var domain = new PlayableDomain(profile, 81, false);
            var kernel = new CertifiedRouteKernel();
            PlayableDomain restored = null;
            object Call(string name, params object[] args) =>
                typeof(PlayableDomain).GetMethod(name, F).Invoke(domain, args);
            try
            {
                Call("AddCredits", PlayableOwner.Enemy, 10000d);
                Assert.AreEqual(PlayableCommandStatus.Applied,
                    Call("BuildAt", 2, 1, PlayableBuildingKind.Refinery, 2, PlayableOwner.Enemy, null));
                Call("AdvanceFoundations");
                Call("AdvanceBuildings", profile.RefineryBuildSeconds + 1d);
                var view = domain.Snapshot(1, RuntimeStatus.Running, false,
                    new PlayableRuntimeMetrics(0, 0, 0, 0, 0), null, seed);
                int building = view.Buildings.Single(b => b.Kind == PlayableBuildingKind.Refinery).Id;
                int mover = (int)Call("SpawnUnit", new NavPoint(-18, -14), PlayableOwner.Player, PlayableEntityKind.Tank);
                var obstacle = obstructsRoute ? new NavPoint(-12, -14) : default;
                int victim = (int)Call("SpawnUnit", obstacle, PlayableOwner.Player, PlayableEntityKind.Tank);
                Assert.AreEqual(PlayableCommandStatus.Applied, domain.Apply(new PlayableCommand(81, 1, "player-1",
                    PlayableCommandKind.Move, new[] { mover }, new NavPoint(-8, -14)), out _));
                for (int i = 0; i < 20000 && domain.Navigation.PendingCount > 0; i++)
                {
                    kernel.Pump(new PlayableRouteBinding(domain.Geometry, profile, domain.Navigation.Admission,
                        domain.Navigation.RoutePort), 4);
                    domain.Navigation.ApplyResults();
                }
                Assert.False(domain.Navigation.IsPending(mover));
                for (int i = 0; i < 15; i++) domain.Step(1d / 30);
                Assert.True(domain.Navigation.Crowd.TryGet(mover, out var actor));
                Assert.True(actor.Moving);
                long request = actor.InstalledRequest;
                Call("Damage", building, int.MaxValue);
                Assert.True(actor.Moving);
                Assert.AreEqual(request, actor.InstalledRequest);

                kernel.Clear();
                byte[] afterRemoval = domain.CaptureWorldBytes(seed, binding);
                restored = PlayableDomain.RestoreWorldBytes(afterRemoval, profile, seed, binding);
                Assert.NotNull(restored.Navigation.InstalledExecutionFor(mover));
                CollectionAssert.AreEqual(afterRemoval, restored.CaptureWorldBytes(seed, binding));
                restored.Navigation.ReleaseCommittedHostRoot();
                restored.DestroyOwnedNavigation();
                restored = null;

                kernel.Attach(domain.Navigation.RoutePort);
                Call("Damage", victim, int.MaxValue);
                Assert.False(domain.Navigation.IsPending(mover));
                Assert.True(actor.Moving);
                Assert.AreEqual(request, actor.InstalledRequest);

                kernel.Clear();
                byte[] saved = domain.CaptureWorldBytes(seed, binding);
                restored = PlayableDomain.RestoreWorldBytes(saved, profile, seed, binding);
                CollectionAssert.AreEqual(saved, restored.CaptureWorldBytes(seed, binding));
                domain.Step(1d / 30);
                restored.Step(1d / 30);
                CollectionAssert.AreEqual(domain.CaptureWorldBytes(seed, binding),
                    restored.CaptureWorldBytes(seed, binding));
            }
            finally
            {
                kernel.Clear();
                domain.Navigation.ReleaseCommittedHostRoot();
                domain.DestroyOwnedNavigation();
                restored?.Navigation.ReleaseCommittedHostRoot();
                restored?.DestroyOwnedNavigation();
                Assert.Zero(domain.Navigation.PhysicalHostBudget.PhysicalBytes);
            }
        }

        [Test] public void CarryHistoryAllowsMixedAdditionsButRejectsStaticRemovalReplacementAndWrongRevision()
        {
            var originalBox=new NavObstacle(-8,-8,-6,-6);var foundation=new NavObstacle(6,6,8,8);
            var oldWreck=new NavObstacle(new NavPoint(0,0),1);var newWreck=new NavObstacle(new NavPoint(2,2),1);
            var original=new NavGeometry(16,new[]{originalBox,oldWreck},1);
            Assert.True(InstalledGeometryCertificateV2.CarryHistoryDelta(original,new NavGeometry(16,new[]{originalBox,foundation,newWreck},3)));
            Assert.False(InstalledGeometryCertificateV2.CarryHistoryDelta(original,new NavGeometry(16,new[]{foundation,newWreck},3)));
            Assert.False(InstalledGeometryCertificateV2.CarryHistoryDelta(original,new NavGeometry(16,new[]{new NavObstacle(-9,-8,-6,-6),foundation,newWreck},3)));
            Assert.False(InstalledGeometryCertificateV2.CarryHistoryDelta(original,new NavGeometry(16,new[]{originalBox,foundation,newWreck},1)));
            Assert.False(InstalledGeometryCertificateV2.CarryHistoryDelta(original,new NavGeometry(20,new[]{originalBox,foundation,newWreck},3)));
        }
        [TestCase(false)][TestCase(true)] public void RemoteFoundationAndWreckKeepInstalledRouteAcrossBothChanges(bool wreckFirst)
        {
            var p=PlayableProfile.Default;var d=new PlayableDomain(p,81,false);var kernel=new CertifiedRouteKernel();PlayableDomain cold=null;
            object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
            try{
                int dead=(int)Call("SpawnUnit",default(NavPoint),PlayableOwner.Player,PlayableEntityKind.Tank);
                int mover=(int)Call("SpawnUnit",new NavPoint(-18,-14),PlayableOwner.Player,PlayableEntityKind.Tank);
                Assert.AreEqual(PlayableCommandStatus.Applied,d.Apply(new PlayableCommand(81,1,"player-1",PlayableCommandKind.Move,new[]{mover},new NavPoint(-8,-14)),out _));
                for(int i=0;i<20000&&d.Navigation.PendingCount>0;i++){kernel.Pump(new PlayableRouteBinding(d.Geometry,p,d.Navigation.Admission,d.Navigation.RoutePort),4);d.Navigation.ApplyResults();}
                Assert.Zero(d.Navigation.PendingCount);for(int i=0;i<15;i++)d.Step(1d/30);
                d.Navigation.Crowd.TryGet(mover,out var actor);Assert.True(actor.Moving);var route=actor.Route;int index=actor.routeIndex;long request=actor.InstalledRequest;var position=actor.Position;
                void Foundation(){Call("AddCredits",PlayableOwner.Enemy,10000d);Assert.AreEqual(PlayableCommandStatus.Applied,Call("BuildAt",2,1,PlayableBuildingKind.Refinery,2,PlayableOwner.Enemy,null));Call("AdvanceFoundations");}
                if(wreckFirst)Call("Damage",dead,int.MaxValue);else Foundation();
                Assert.True(actor.Moving,"First unrelated geometry change retains route.");
                if(wreckFirst)Foundation();else Call("Damage",dead,int.MaxValue);
                Assert.True(actor.Moving,"Second unrelated geometry change must compose with the previous carried route proof.");Assert.AreEqual(index,actor.routeIndex);Assert.AreEqual(request,actor.InstalledRequest);Assert.AreSame(route,actor.Route);Assert.AreEqual(position,actor.Position);
                Assert.NotNull(d.Navigation.InstalledExecutionFor(mover));
                var proof=((NavigationInstalledExecutionOwner)actor.StorageOwner.InstalledExecution).Certificate;
                var blocking=wreckFirst?new NavObstacle(position.X-.1,position.Z-.1,position.X+.1,position.Z+.1):new NavObstacle(position,1);
                var blocked=new NavGeometry(d.Geometry.HalfExtent,d.Geometry.Obstacles.Concat(new[]{blocking}).ToArray(),d.Geometry.Revision+1);
                Assert.False(wreckFirst?InstalledGeometryCertificateV2.Safe(proof.Group,proof.Before,blocked,proof.Members):InstalledGeometryCertificateV2.SafeWreck(proof.Group,proof.Before,blocked,proof.Members),"Mixed history must still reject an added obstacle intersecting the route.");
                kernel.Clear();var bytes=d.CaptureWorldBytes(7,"local-wreck-contract");cold=PlayableDomain.RestoreWorldBytes(bytes,p,7,"local-wreck-contract");
                CollectionAssert.AreEqual(bytes,cold.CaptureWorldBytes(7,"local-wreck-contract"));
                d.Step(1d/30);cold.Step(1d/30);CollectionAssert.AreEqual(d.CaptureWorldBytes(7,"local-wreck-contract"),cold.CaptureWorldBytes(7,"local-wreck-contract"));
                Assert.AreNotEqual(position,actor.Position,"Existing motion resumes without a route-worker repump.");
            }finally{kernel.Clear();d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();cold?.Navigation.ReleaseCommittedHostRoot();cold?.DestroyOwnedNavigation();Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);}
        }
        [Test] public void TypedCircleBlocksItsOwnLayerWhileUpperUnitContinuesThroughSameProjection()
        {
            var map=new StackedRampQualificationMap();var p=NavigationProfile.Default.ForUnit(.42,4,3);
            var g=new NavGeometry(64,new[]{new NavObstacle(new NavPoint(0,4),.72,0)},2);
            Assert.False(g.SegmentFree(new NavPoint(-6,4),new NavPoint(6,4),.42,0));
            Assert.True(g.SegmentFree(new NavPoint(-6,4),new NavPoint(6,4),.42,1));
            var crowd=new NavCrowd(g,p,map);
            var actor=crowd.Add(1,new NavPoint(-6,4),.42,4,3,new NavLocation(new NavPoint(-6,4),"upper"));
            Assert.True(crowd.SetRoute(1,new NavPoint(6,4),new[]{new NavPoint(6,4)},new NavLocation(new NavPoint(6,4),"upper")));
            for(int i=0;i<160;i++)crowd.Step(1d/30);
            Assert.Greater(actor.Position.X,4);Assert.AreEqual("upper",actor.Location.SurfaceId);
            var provider=map.ForGeometry(g,null);
            Assert.True(provider.IsValid(new NavLocation(new NavPoint(0,4),"upper"),new NavClearanceProfile("ground",1,"ground",0,.42)));
            Assert.False(provider.IsValid(new NavLocation(new NavPoint(0,4),"lower"),new NavClearanceProfile("ground",1,"ground",0,.42)));
        }
        [Test] public void NamedQuotasHaveMetadataAndRejectInvalidValues()
        {
            foreach(var field in PlayableProfileMetadata.WreckFields.Where(x=>x.Path.StartsWith("wrecks.navigation."))){Assert.IsNotEmpty(field.Description);var data=PlayableProfile.Default.CopyData();Assert.Throws<ArgumentOutOfRangeException>(()=>field.Write(data,field.Maximum+1));typeof(PlayableProfileData).GetField(field.FieldName).SetValue(data,(int)field.Maximum+1);Assert.Throws<ArgumentException>(()=>PlayableProfile.Create(data));}
            Assert.AreEqual(4,PlayableProfileMetadata.WreckFields.Count(x=>x.Path.StartsWith("wrecks.navigation.")));
        }
    }
}
