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
        public void RemoteWreckLifecycleKeepsRouteIndicesAndCurrentSaveColdContinuation(bool individualRoute)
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
                Assert.True((bool)Call("DestroyWreck",dead,PlayableEntityKind.Shkval));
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
        public void RemovedBuildingRouteRestoresAndStillChecksNewWreck(bool obstructsRoute)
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
                Assert.AreEqual(obstructsRoute, domain.Navigation.IsPending(mover));
                if (obstructsRoute)
                {
                    Assert.False(actor.Moving);
                    Assert.IsNull(domain.Navigation.InstalledExecutionFor(mover));
                }
                else
                {
                    Assert.True(actor.Moving);
                    Assert.AreEqual(request, actor.InstalledRequest);
                }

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
        [Test] public void TypedWreckBlocksItsOwnLayerWhileUpperUnitContinuesThroughSameProjection()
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
        [Test] public void DeferredGeometrySnapshotOwnsPolygonValuesAndReusesUnchangedStaticShape()
        {
            var polygon=new NavPolygon(new[]{new NavPoint(-2,-2),new NavPoint(2,-2),new NavPoint(2,2),new NavPoint(-2,2)});
            var source=new NavGeometry(16,new[]{new NavObstacle(polygon)},1);
            var nested=typeof(PlayableDomain).GetNestedType("WreckRouteQueries",BindingFlags.NonPublic);
            var snapshot=nested.GetMethod("SnapshotPrimitiveGeometry",BindingFlags.NonPublic|BindingFlags.Static);
            var first=(NavGeometry)snapshot.Invoke(null,new object[]{source,null});
            Assert.AreNotSame(polygon,first.Obstacles[0].Polygon);Assert.IsNull(first.Obstacles[0].Polygon.StorageRoot);
            var second=(NavGeometry)snapshot.Invoke(null,new object[]{new NavGeometry(16,source.Obstacles.ToArray(),2),first});
            Assert.AreSame(first.Obstacles[0].Polygon,second.Obstacles[0].Polygon);Assert.True(first.Obstacles[0].GeometryEquals(source.Obstacles[0]));
        }
        [Test] public void LongUnresolvedQueryYieldsToTheNextCurrentOrderAndSurvivesSave()
        {
            var data=PlayableProfile.Default.CopyData();data.wreckReconcileCellsPerTick=1;data.wreckResponseTicks=2;var p=PlayableProfile.Create(data);
            var home=new[]{new NavPoint(-20,-20),new NavPoint(20,-20)};
            var sites=home.Select((x,i)=>new TerritorySite(i+1,PlayableBuildingKind.Headquarters,x,p)).ToArray();
            var starts=home.Select((x,i)=>new OfflineStart("fair-start-"+i,i+1,x,new NavPoint(x.X,-10),pin:i+1)).ToArray();
            var config=new OfflineMatchConfiguration(p,"wreck-fair-fixture","wreck-fair","flat-explicit-walls",7,new[]{new OfflineParticipant("player-1",1,1,OfflineControl.Human),new OfflineParticipant("enemy-1",2,2,OfflineControl.Human)},starts,sites,new[]{new NavObstacle(-2,-p.ArenaHalfExtent,2,p.ArenaHalfExtent)},new double[,]{{0,40},{40,0}});
            var d=new PlayableDomain(p,81,config);var kernel=new CertifiedRouteKernel();PlayableDomain cold=null;
            object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
            try{
                int dead=(int)Call("SpawnUnit",new NavPoint(-14,-8),PlayableOwner.Player,PlayableEntityKind.Tank);Call("Damage",dead,int.MaxValue);
                int a=(int)Call("SpawnUnit",new NavPoint(-8,0),PlayableOwner.Player,PlayableEntityKind.Tank),b=(int)Call("SpawnUnit",new NavPoint(-12,8),PlayableOwner.Player,PlayableEntityKind.Tank);
                Assert.AreEqual(PlayableCommandStatus.Applied,d.Apply(new PlayableCommand(81,1,"player-1",PlayableCommandKind.Move,new[]{a},new NavPoint(8,0)),out _));
                Assert.AreEqual(PlayableCommandStatus.Applied,d.Apply(new PlayableCommand(81,2,"player-1",PlayableCommandKind.Move,new[]{b},new NavPoint(12,8)),out _));
                for(int i=0;i<20000&&d.Navigation.PendingCount>0;i++){kernel.Pump(new PlayableRouteBinding(d.Geometry,p,d.Navigation.Admission,d.Navigation.RoutePort),4);d.Navigation.ApplyResults();}
                Assert.Zero(d.Navigation.PendingCount);bool secondVisited=false;
                for(int i=0;i<8;i++){d.Step(1d/30);secondVisited|=(int)typeof(PlayableDomain).GetField("wreckScanCursor",F).GetValue(d)>=3;}
                Assert.True(secondVisited,"A bounded long query must yield the scan cursor to the second live order.");
                kernel.Clear();var bytes=d.CaptureWorldBytes(7,"wreck-fair");cold=PlayableDomain.RestoreConfiguredWorldBytes(bytes,p,7,"wreck-fair",config);CollectionAssert.AreEqual(bytes,cold.CaptureWorldBytes(7,"wreck-fair"));
                foreach(int id in new[]{a,b}){d.Navigation.Crowd.TryGet(id,out var actor);Assert.AreNotEqual(NavigationOutcome.Arrived,actor.Outcome);Assert.NotNull(d.TacticalQueueProjection(id,PlayableOwner.Player));}
            }finally{kernel.Clear();d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();cold?.Navigation.ReleaseCommittedHostRoot();cold?.DestroyOwnedNavigation();Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);}
        }
        [TestCase(true, false, false)]
        [TestCase(false, false, false)]
        [TestCase(true, true, false)]
        [TestCase(true, false, true)]
        public void WreckScanResumesTwoReadyAttackMovesUnderCompetingSearch(bool clear, bool holdSecond, bool restore)
        {
            var data = PlayableProfile.Default.CopyData();
            data.groundRouteBackend = 1;
            var profile = PlayableProfile.Create(data, new CrimsonGroveMap());
            var setup = new NativeLobbyConfiguration { CrimsonGrove = true, HumanPresent = false, HasExplicitSeed = true, ExplicitSeed = 7 };
            setup.InitializeParticipants();
            var config = NativeLobbyMatch.Create(profile, setup);
            var domain = new PlayableDomain(profile, 1, config);
            var kernel = new CertifiedRouteKernel();
            var origin = new[] { new NavPoint(15.146020268735851, 25.280605443487858), new NavPoint(11.593266926898465, 22.532503360270994) };
            var goals = new[] { new NavPoint(40.86294374588255, 46.86666055735599), new NavPoint(39.33968564723362, 45.919818561614115) };
            const long sequence = 2305843009213695128L;
            const int removalTick = 115;
            object Call(string method, params object[] args) => typeof(PlayableDomain).GetMethod(method, F).Invoke(domain, args);
            int Spawn(NavPoint position, PlayableEntityKind kind) => (int)Call("SpawnUnit", position, PlayableOwner.Player, kind);
            PlayableRouteBinding Binding() => new PlayableRouteBinding(domain.Geometry, profile, domain.Navigation.Admission, domain.Navigation.RoutePort);
            PlayableCommand AttackMove(int[] ids, NavPoint target, long seq, int site = 0) =>
                new PlayableCommand(1, seq, "player-1", PlayableCommandKind.AttackMove, ids, target, siteId:site,
                    origin:PlayableOrderOrigin.Ai, source:PlayableAiOpeningComposition.SourceIdentity, jobId:1456, actionId:1456);
            void Deliver()
            {
                for (int i = 0; domain.Navigation.PendingCount > 0 && i < 10000; i++)
                {
                    kernel.Pump(Binding(), profile.NavigationRequestsPerFrame);
                    domain.Navigation.ApplyResults();
                }
                Assert.Zero(domain.Navigation.PendingCount);
            }
            try
            {
                var ids = origin.Select(p => Spawn(p, PlayableEntityKind.Tank)).ToArray();
                var slots = ids.Select((id, i) => new RecordedGroundSlot(0, i, "player-1", 1, id, i + 1, 1, new NavLocation(goals[i], "grove/basin")));
                // Bind the sampled formation slots, then solve both routes on the real host.
                using (var assigned = new RecordedGroundReplay(domain, Array.Empty<RecordedGroundRoute>(), slots))
                {
                    domain.GroundReplay = assigned;
                    Assert.AreEqual(PlayableCommandStatus.Applied, domain.Apply(AttackMove(ids, new NavPoint(39.300994898348307, 48.380245968783591), sequence, 29), out _));
                    domain.GroundReplay = null;
                }
                Deliver();
                NavUnit Actor(int i) => domain.Navigation.Crowd.Units.Single(a => a.Id == ids[i]);
                var installed = ids.Select((_, i) => Actor(i).InstalledRequest).ToArray();
                for (int i = 0; i < 2; i++) { Assert.True(Actor(i).Moving); Assert.AreEqual(goals[i], Actor(i).Goal); }
                int wreck = Spawn(new NavPoint(40.358205287915119, 46.1062196388555), PlayableEntityKind.Explorer);
                Call("Damage", wreck, int.MaxValue);

                long[] resumed = { -1, -1 };
                while (domain.Tick <= removalTick + profile.WreckResponseTicks)
                {
                    Deliver();
                    if (domain.Tick == 68)
                    {
                        Assert.True(ids.All(id => (bool)Call("WaitingForWreck", id)));
                        // A distant terminal request leaves an unfulfilled tactical order for the wreck scan.
                        int rival = Spawn(new NavPoint(118.39670200981472, -53.77638302388348), PlayableEntityKind.Tank);
                        Assert.AreEqual(PlayableCommandStatus.Applied, domain.Apply(AttackMove(new[] { rival },
                            new NavPoint(-39.30099489834833, 39.3009948983483), sequence + 1), out _));
                        var request = domain.Navigation.PendingRequestFor(rival);
                        var failure = new RecordedGroundRoute(domain.Tick, 0, "player-1", rival, request.Request, request.Order,
                            NavSolveStatus.UnreachableInGraph, null, Array.Empty<NavPoint>(), null, false, NavigationOutcome.Unreachable);
                        while (kernel.RetirePhysicalDelivered(Binding())) {}
                        Assert.True(kernel.TryRegisterPhysicalOrdinary(Binding(), failure));
                        Assert.True(kernel.FlushPhysicalOrdinary(Binding()));
                        domain.Navigation.ApplyResults();
                        Assert.False(domain.TacticalQueueProjection(rival, PlayableOwner.Player).PendingAiRouteViable);
                    }
                    if (domain.Tick == 70)
                    {
                        int remote = Spawn(new NavPoint(-38.49, -40.58), PlayableEntityKind.Tank);
                        Call("Damage", remote, int.MaxValue);
                    }
                    if (holdSecond && domain.Tick == 110)
                        Assert.AreEqual(PlayableCommandStatus.Applied, domain.Apply(new PlayableCommand(1, sequence + 2,
                            "player-1", PlayableCommandKind.Hold, new[] { ids[1] }), out _));
                    if (domain.Tick == removalTick)
                    {
                        Assert.False(domain.Geometry.IsFree(goals[0], Actor(0).Radius));
                        if (restore)
                        {
                            kernel.Clear();
                            var bytes = domain.CaptureWorldBytes(7, config.SourceIdentity);
                            var cold = PlayableDomain.RestoreConfiguredWorldBytes(bytes, profile, 7, config.SourceIdentity, config);
                            domain.Navigation.ReleaseCommittedHostRoot();
                            domain.DestroyOwnedNavigation();
                            domain = cold;
                            kernel = new CertifiedRouteKernel();
                            CollectionAssert.AreEqual(bytes, domain.CaptureWorldBytes(7, config.SourceIdentity));
                        }
                        if (clear) Assert.True((bool)Call("DestroyWreck", wreck, PlayableEntityKind.Tank));
                    }
                    for (int i = 0; i < 2; i++)
                        if (resumed[i] < 0 && domain.Tick > removalTick && Actor(i).Moving) resumed[i] = domain.Tick;
                    domain.Step(1d / 30);
                }
                for (int i = 0; i < 2; i++)
                {
                    var actor = Actor(i);
                    if (clear && !(i == 1 && holdSecond))
                    {
                        Assert.That(resumed[i] - removalTick, Is.InRange(1L, (long)profile.WreckResponseTicks));
                        Assert.Greater(actor.InstalledRequest, installed[i]);
                        Assert.AreEqual(sequence, domain.TacticalQueueProjection(ids[i], PlayableOwner.Player).Active.CommandSequence);
                        Assert.AreEqual(goals[i], actor.Goal);
                        Assert.AreNotEqual(origin[i], actor.Position);
                    }
                    else
                    {
                        Assert.AreEqual(-1L, resumed[i]);
                        Assert.AreEqual(origin[i], actor.Position);
                        if (holdSecond) Assert.True(actor.Held);
                        else Assert.True((bool)Call("WaitingForWreck", ids[i]));
                    }
                }
            }
            finally
            {
                kernel.Clear();
                domain.Navigation.ReleaseCommittedHostRoot();
                domain.DestroyOwnedNavigation();
            }
        }
        [Test] public void NamedQuotasHaveMetadataAndRejectInvalidValues()
        {
            foreach(var field in PlayableProfileMetadata.WreckFields.Where(x=>x.Path.StartsWith("wrecks.navigation."))){Assert.IsNotEmpty(field.Description);var data=PlayableProfile.Default.CopyData();Assert.Throws<ArgumentOutOfRangeException>(()=>field.Write(data,field.Maximum+1));typeof(PlayableProfileData).GetField(field.FieldName).SetValue(data,(int)field.Maximum+1);Assert.Throws<ArgumentException>(()=>PlayableProfile.Create(data));}
            Assert.AreEqual(4,PlayableProfileMetadata.WreckFields.Count(x=>x.Path.StartsWith("wrecks.navigation.")));
        }
    }
}
