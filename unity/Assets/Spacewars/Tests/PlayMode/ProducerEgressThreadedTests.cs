using System;
using System.Collections;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
namespace Spacewars.Tests.PlayMode
{
    public sealed class ProducerEgressThreadedTests
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
        [Test, Timeout(120000)]
        public void FullyBuiltMossBaseReleasesCerberusAndTankCrossesCrushableWreck()
        {
            const long generation = 85;
            const int seed = 7;
            var baseline = PlayableProfile.Create(PlayableProfile.Default.CopyData(), new MossHighlandMap());
            var store = new Spacewars.Presentation.NativeBalanceStore(baseline,
                System.IO.Path.GetFullPath(System.IO.Path.Combine(UnityEngine.Application.dataPath,
                    "../../.local/dense-base-factory-egress/balance.json")), false, startOnRelease: true);
            var p = store.Active;
            TestContext.WriteLine($"DENSE_BASE_PROFILE {store.SelectedId}@{store.SelectedVersion} map={p.AuthoredMap.Id}");
            var domain = new PlayableDomain(p, generation, false);
            CertifiedRouteWorker worker = null;
            object Call(string name, params object[] args) => typeof(PlayableDomain).GetMethod(name, F).Invoke(domain, args);
            PlayableSnapshot View() => domain.Snapshot(1, RuntimeStatus.Running, false,
                new PlayableRuntimeMetrics(0, 0, 0, 0, 0), null, seed);
            try
            {
                var home = TerritoryRules.Sites(p).Single(site => site.Id == 1);
                var top = home.Slots.OrderByDescending(slot => slot.Position.Z).First();
                var sciencePad = home.Slots.Last(slot => slot.Id != top.Id);
                NavPoint At(double x, double z) => new NavPoint(home.Position.X + x, home.Position.Z + z);
                BuildingSetup();
                var science = View().Buildings.Single(b => b.SiteId == 1 && b.SlotId == sciencePad.Id);
                var authority = new PlayableAuthorityTick(domain,
                    new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()), seed);
                worker = new CertifiedRouteWorker(authority.NavigationBinding, p.NavigationRequestsPerFrame);
                long sequence = 0;
                PlayableCommandStatus Send(PlayableCommandKind kind, int entity, NavPoint target = default,
                    PlayableResearchKind research = default) => authority.Apply(new PlayableCommand(generation,
                        ++sequence, "player-1", kind, new[] { entity }, target, researchKind: research)).Status;

                Assert.AreEqual(PlayableCommandStatus.Applied, Send(PlayableCommandKind.QueueResearch, science.Id,
                    research: PlayableResearchKind.ScientificCenterUpgrade));
                Call("AdvanceResearch", 100d);
                Assert.AreEqual(PlayableCommandStatus.Applied, Call("BuildAt", 1, top.Id,
                    PlayableBuildingKind.ExperimentalWorkshop, 1, PlayableOwner.Player, null));
                Call("AdvanceFoundations");
                Call("AdvanceBuildings", 100d);
                var factory = View().Buildings.Single(b => b.SiteId == 1 && b.SlotId == top.Id);
                Assert.AreEqual(PlayableCommandStatus.Applied, Send(PlayableCommandKind.QueueCerberus, factory.Id));
                var inward = FactoryReleaseRules.Exit(p, factory.Position, TerritoryRules.BuildingHeading, PlayableEntityKind.Cerberus);
                double cerberusRadius = PlayableUnitRules.Radius(p, PlayableEntityKind.Cerberus);
                Assert.False(domain.Geometry.IsFree(inward, cerberusRadius),
                    "The release hull must actually be obstructed in the old south-facing exit.");

                // A wreck lies across the tank's route through the free strip.
                // Ground units can crush it without routing around it.
                var start = At(5.8, 3.3);
                var wreckPoint = At(4.07, 3.3);
                // Keep the crossing in the free strip between the workshop envelope and HQ.
                var goal = At(0, 3.2);
                int wreck = (int)Call("SpawnUnit", wreckPoint, PlayableOwner.Player, PlayableEntityKind.Tank);
                Call("Damage", wreck, 100000);
                int tank = (int)Call("SpawnUnit", start, PlayableOwner.Player, PlayableEntityKind.Tank);
                var clock = Stopwatch.StartNew();
                // Publish ordinary visibility before issuing the order. The
                // route worker must see the wreck through this owner's vision.
                while (domain.Tick == 0 && clock.Elapsed.TotalSeconds < 90)
                {
                    authority.TryAdvance();
                    Thread.Sleep(1);
                }
                Assert.Greater(domain.Tick, 0);
                bool installed = false;
                domain.Navigation.RouteActivated += request => installed |= request.Entity == tank;
                Assert.True(View().Wrecks.Single(w=>w.Id==wreck).Blocks(domain.Tick),"The wreck must exist before issuing the order.");
                Assert.True(domain.Geometry.SegmentFree(start, goal, p.TankCollisionRadius),
                    "The wreck must not enter the hard navigation geometry.");
                Assert.True(domain.Geometry.IsFree(goal, p.TankCollisionRadius),
                    "The new workshop footprint must leave a reachable target on the far side of the wreck.");
                var receipt = authority.Apply(new PlayableCommand(generation, ++sequence, "player-1",
                    PlayableCommandKind.Move, new[] { tank }, goal));
                Assert.AreEqual(PlayableCommandStatus.Applied, receipt.Status, receipt.Message);
                Call("AdvanceProduction", 100d);
                NavPoint previous = start;
                bool moved = false, arrived = false, released = false, crushed = false;
                while (domain.Tick < 900 && clock.Elapsed.TotalSeconds < 90)
                {
                    if (!authority.TryAdvance()) { Thread.Sleep(1); continue; }
                    Assert.IsNull(worker.Publication.Failure);
                    var view = authority.Latest;
                    var actor = view.Entities.Single(e => e.Id == tank);
                    Assert.True(domain.Geometry.SegmentFree(previous, actor.Position, p.TankCollisionRadius),
                        "The route must use collision-checked movement.");
                    crushed |= view.Wrecks.Any(w=>w.Id==wreck&&w.DestroyedTick>=0&&w.ImpactKind==PlayableEntityKind.Tank);
                    previous = actor.Position;
                    moved |= Distance(actor.Position, start) > p.TankCollisionRadius;
                    arrived = actor.NavigationOutcome == NavigationOutcome.Arrived &&
                        Distance(actor.Position, goal) <= p.TankCollisionRadius;
                    var cerberus = view.Entities.SingleOrDefault(e => e.Owner == PlayableOwner.Player &&
                        e.Kind == PlayableEntityKind.Cerberus);
                    if (cerberus != null && !released)
                    {
                        var producer = view.Buildings.Single(b => b.Id == factory.Id);
                        Assert.AreEqual(0, producer.LaunchPhase);
                        Assert.AreEqual(top.Heading, producer.Heading);
                        Assert.GreaterOrEqual(Distance(producer.Position,cerberus.Position)+1e-9,
                            TerritoryRules.Radius(p,producer.Kind)+cerberusRadius);
                        Assert.AreNotEqual(inward,cerberus.Position,"The workshop cannot release into the obstructed point.");
                        Assert.True(domain.Geometry.IsFree(cerberus.Position, cerberusRadius));
                        Assert.IsEmpty(producer.PrivateState.Orders);
                        released = true;
                    }
                    if (released && arrived && crushed) break;
                    Thread.Sleep(1);
                }
                TestContext.WriteLine($"DENSE_BASE tick={domain.Tick} released={released} moved={moved} " +
                    $"arrived={arrived} installed={installed} position={previous.X:R},{previous.Z:R} pumps={worker.Publication.Pumps}");
                Assert.True(released && installed && moved && arrived && crushed,
                    $"Expected Cerberus release and tank crossing; released={released}, installed={installed}, moved={moved}, arrived={arrived}, crushed={crushed}");
                Assert.Greater(worker.Publication.Pumps, 0);
                Assert.True(domain.Navigation.HasCertifiedHost);

                void BuildingSetup()
                {
                    Call("AddCredits", PlayableOwner.Player, 100000d);
                    foreach (var slot in home.Slots.Where(slot=>slot.Id!=top.Id).Concat(home.DefenseSlots(p)).OrderBy(slot=>slot.Id==sciencePad.Id))
                    {
                        var kind = TerritoryRules.DefenseSlot(slot.Id) ? PlayableBuildingKind.SentryTurret :
                            slot.Id == sciencePad.Id ? PlayableBuildingKind.ScientificCenter : PlayableBuildingKind.Factory;
                        Assert.AreEqual(PlayableCommandStatus.Applied,
                            Call("BuildAt", 1, slot.Id, kind, 1, PlayableOwner.Player, null));
                        Call("AdvanceFoundations");
                        Call("AdvanceBuildings", 100d);
                    }
                    Assert.AreEqual(home.Slots.Count + home.DefenseSlots(p).Count,
                        View().Buildings.Count(b => b.SiteId == 1 && b.Phase == ConstructionPhase.Ready));
                }
            }
            finally
            {
                worker?.Dispose();
                if (worker != null) Assert.True(SpinWait.SpinUntil(() => worker.IsStopped, 5000));
                domain.Navigation.ReleaseCommittedHostRoot();
                domain.DestroyOwnedNavigation();
                Assert.Zero(domain.Navigation.PhysicalHostBudget.PhysicalBytes);
                Assert.Zero(domain.Navigation.PhysicalHostBudget.HeldBytes);
            }
        }

        [Test,Timeout(120000)] public void RepeatedFactoryReleaseAccumulatesOnBothSidesWithFootprintGaps()
            => CheckRepeatedRelease(fillArmy:false);

        [Test,Timeout(120000)] public void UncommandedFactoryReleasesContinueUntilArmyCapacity()
            => CheckRepeatedRelease(fillArmy:true);

        private void CheckRepeatedRelease(bool fillArmy)
        {
            var data=PlayableProfile.Default.CopyData();data.tankProductionSeconds=1;
            var p=PlayableProfile.Create(data);var d=new PlayableDomain(p,82,false);CertifiedRouteWorker worker=null;
            object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
            PlayableSnapshot View()=>d.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
            try
            {
                Call("AddCredits",PlayableOwner.Player,10000d);
                Assert.AreEqual(PlayableCommandStatus.Applied,Call("BuildAt",1,1,PlayableBuildingKind.Factory,1,PlayableOwner.Player,null));
                Call("AdvanceFoundations");Call("AdvanceBuildings",100d);
                var factory=View().Buildings.Single(b=>b.Kind==PlayableBuildingKind.Factory);
                var exit=FactoryReleaseRules.Exit(p,factory.Position,factory.Heading,PlayableEntityKind.Tank);
                // The native diagnostic world has no pre-existing player army.
                // Create the control actor well outside the factory apron before
                // capturing the exclusion set used by production assertions.
                int controlId=(int)Call("SpawnUnit",new NavPoint(p.PlayerHeadquartersX,p.HeadquartersZ-2*p.DefaultRallyDistance),PlayableOwner.Player,PlayableEntityKind.Tank);
                var initial=View();
                var original=initial.Entities.Select(e=>e.Id).ToArray();
                int tankSlots=PlayableUnitRules.Population(p,PlayableEntityKind.Tank);
                int releaseCount=fillArmy?(p.ArmyCapacity-initial.Population.Living)/tankSlots:12;
                if(fillArmy)Assert.Greater(releaseCount,12);
                var authority=new PlayableAuthorityTick(d,new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()),7);
                worker=new CertifiedRouteWorker(new PlayableRouteBinding(d.Geometry,p,d.Navigation.Admission,d.Navigation.RoutePort),p.NavigationRequestsPerFrame);
                long sequence=0;int ordered=0;bool moved=false;var clock=Stopwatch.StartNew();
                // This no-rally production scenario otherwise has no route work.
                // Exercise the real threaded solver with a separate control actor,
                // keeping it outside the measured produced-unit set.
                var control=View().Entities.Single(e=>e.Id==controlId);
                var controlTarget=new[]{new NavPoint(control.Position.X+2,control.Position.Z),new NavPoint(control.Position.X-2,control.Position.Z),new NavPoint(control.Position.X,control.Position.Z+2),new NavPoint(control.Position.X,control.Position.Z-2)}
                    .First(target=>d.Geometry.SegmentFree(control.Position,target,p.TankCollisionRadius));
                Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(82,++sequence,"player-1",PlayableCommandKind.Move,new[]{control.Id},controlTarget)).Status);
                while(d.Tick<5400&&clock.Elapsed.TotalSeconds<110)
                {
                    if(ordered<releaseCount&&View().Buildings.Single(b=>b.Id==factory.Id).PrivateState.Orders.Count==0)
                    {
                        Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(82,++sequence,"player-1",PlayableCommandKind.QueueTank,new[]{factory.Id})).Status);ordered++;
                    }
                    authority.TryAdvance();Assert.IsNull(worker.Publication.Failure);
                    var produced=View().Entities.Where(e=>!original.Contains(e.Id)).ToArray();
                    moved|=produced.Any(e=>!e.Position.Equals(exit));
                    foreach(var e in produced)Assert.True(d.Geometry.IsFree(e.Position,p.TankCollisionRadius));
                    for(int i=0;i<produced.Length;i++)for(int j=i+1;j<produced.Length;j++)
                        Assert.GreaterOrEqual(Distance(produced[i].Position,produced[j].Position),2*p.TankCollisionRadius-1e-8,"Physical overlap during release");
                    if(produced.Length==releaseCount)break;Thread.Sleep(1);
                }
                if(fillArmy)
                {
                    // After all units have been released, give the idle apron
                    // time to settle. No extra production or unit orders follow.
                    long settledTick=d.Tick+300;
                    while(d.Tick<settledTick&&clock.Elapsed.TotalSeconds<110)
                    {
                        authority.TryAdvance();Assert.IsNull(worker.Publication.Failure);Thread.Sleep(1);
                    }
                    Assert.GreaterOrEqual(d.Tick,settledTick);
                }
                var final=View().Entities.Where(e=>!original.Contains(e.Id)).ToArray();
                TestContext.WriteLine($"tick={d.Tick} seconds={clock.Elapsed.TotalSeconds:R} count={final.Length}");
                foreach(var e in final)TestContext.WriteLine($"parking {e.Id} {e.Position.X:R} {e.Position.Z:R}");
                Assert.AreEqual(releaseCount,final.Length,"Ordinary repeat release must keep progressing");Assert.True(moved);
                double Side(NavPoint point)=>(point.Z-exit.Z)*Math.Cos(factory.Heading)-(point.X-exit.X)*Math.Sin(factory.Heading);
                Assert.GreaterOrEqual(final.Count(e=>Side(e.Position)>p.TankCollisionRadius),3);
                Assert.GreaterOrEqual(final.Count(e=>Side(e.Position)<-p.TankCollisionRadius),3);
                for(int i=0;i<final.Length;i++)for(int j=i+1;j<final.Length;j++)
                    Assert.GreaterOrEqual(Distance(final[i].Position,final[j].Position),2*p.TankCollisionRadius+p.FactoryAssemblyGap-1e-8,"Accumulation must keep the configured footprint gap");
                if(fillArmy)
                {
                    Assert.Less(p.ArmyCapacity-View().Population.Living,tankSlots);
                    Assert.IsTrue(final.All(e=>e.CurrentOrder==null),"No army orders are required to assemble the released tanks");
                }
                Assert.True(d.Navigation.HasCertifiedHost);Assert.Greater(worker.Publication.Pumps,0);
            }
            finally
            {
                worker?.Dispose();if(worker!=null)Assert.True(SpinWait.SpinUntil(()=>worker.IsStopped,5000));
                d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();
                Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);Assert.Zero(d.Navigation.PhysicalHostBudget.HeldBytes);
            }
        }
        [TestCase(PlayableEntityKind.Tank,false)] [TestCase(PlayableEntityKind.Hawk,false)]
        [TestCase(PlayableEntityKind.Tank,true)] [TestCase(PlayableEntityKind.Hawk,true)] [Timeout(120000)]
        public void ProducedRallyAttacksEnemyThenResumesToDestination(PlayableEntityKind kind,bool rebuild)
        {
            var data=PlayableProfile.Default.CopyData();data.tankProductionSeconds=1;data.hawkProductionSeconds=1;
            var p=PlayableProfile.Create(data);var d=new PlayableDomain(p,83,false);CertifiedRouteWorker worker=null;
            object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
            PlayableSnapshot View()=>d.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
            try
            {
                bool air=kind==PlayableEntityKind.Hawk;var buildingKind=air?PlayableBuildingKind.Hangar:PlayableBuildingKind.Factory;
                Call("AddCredits",PlayableOwner.Player,10000d);
                Assert.AreEqual(PlayableCommandStatus.Applied,Call("BuildAt",1,1,buildingKind,1,PlayableOwner.Player,null));
                Call("AdvanceFoundations");Call("AdvanceBuildings",100d);
                var producer=View().Buildings.Single(b=>b.Kind==buildingKind);
                var start=air?producer.Position:FactoryReleaseRules.Exit(p,producer.Position,producer.Heading,kind);
                var goal=new NavPoint(start.X+24,start.Z);
                var original=View().Entities.Select(e=>e.Id).ToArray();
                var authority=new PlayableAuthorityTick(d,new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()),7);
                worker=new CertifiedRouteWorker(authority.NavigationBinding,p.NavigationRequestsPerFrame);
                var status=authority.Apply(new PlayableCommand(83,1,"player-1",PlayableCommandKind.SetRally,new[]{producer.Id},goal)).Status;
                Assert.That(status,Is.EqualTo(PlayableCommandStatus.Accepted).Or.EqualTo(PlayableCommandStatus.Applied));
                if(rebuild)
                {
                    var admission=Stopwatch.StartNew();
                    while(!View().Buildings.Single(b=>b.Id==producer.Id).PrivateState.HasRally&&admission.Elapsed.TotalSeconds<15){authority.TryAdvance();Thread.Sleep(1);}
                    Assert.True(View().Buildings.Single(b=>b.Id==producer.Id).PrivateState.HasRally);
                    Assert.AreEqual(PlayableCommandStatus.Applied,Call("SellBuilding",producer.Id,PlayableOwner.Player,null));Call("AdvanceBuildingLifecycle",100d);
                    Assert.AreEqual(PlayableCommandStatus.Applied,Call("BuildAt",1,1,buildingKind,1,PlayableOwner.Player,null));Call("AdvanceFoundations");Call("AdvanceBuildings",100d);
                    producer=View().Buildings.Single(b=>b.Kind==buildingKind);
                    Assert.True(producer.PrivateState.HasRally);Assert.AreEqual(goal,producer.Rally,"Rebuilt producer must inherit pad rally without another rally command");
                }
                Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(83,2,"player-1",air?PlayableCommandKind.QueueHawk:PlayableCommandKind.QueueTank,new[]{producer.Id})).Status);
                int shooter=0,enemy=0;bool ordered=false,fired=false,killed=false,resumed=false,arrived=false;NavPoint death=default;
                var clock=Stopwatch.StartNew();
                while(d.Tick<2400&&clock.Elapsed.TotalSeconds<110)
                {
                    if(!authority.TryAdvance()){Thread.Sleep(1);continue;}
                    Assert.IsNull(worker.Publication.Failure);var view=View();
                    var actor=view.Entities.FirstOrDefault(e=>e.Owner==PlayableOwner.Player&&e.Kind==kind&&!original.Contains(e.Id));
                    if(actor==null){Thread.Sleep(1);continue;}shooter=actor.Id;
                    var liveUnits=(IDictionary)typeof(PlayableDomain).GetField("units",F).GetValue(d);
                    var liveOrder=(PlayableTacticalOrderSnapshot)liveUnits[actor.Id].GetType().GetField("CurrentOrder").GetValue(liveUnits[actor.Id]);
                    ordered|=liveOrder?.Kind==PlayableTacticalOrderKind.AttackMove;
                    // Introduce a real hostile only after release and first movement: idle fire at the exit cannot satisfy this witness.
                    if(enemy==0&&Distance(actor.Position,start)>3&&!actor.Departing)
                    {
                        enemy=(int)Call("SpawnUnit",new NavPoint(actor.Position.X+6,actor.Position.Z+3),PlayableOwner.Enemy,PlayableEntityKind.Tank);
                        var units=(IDictionary)typeof(PlayableDomain).GetField("units",F).GetValue(d);
                        units[enemy].GetType().GetField("Health").SetValue(units[enemy],1d);
                        units[enemy].GetType().GetField("Reload").SetValue(units[enemy],1000d);
                        Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(83,3,"enemy-1",PlayableCommandKind.Hold,new[]{enemy})).Status);
                    }
                    fired|=view.Projectiles.Any(x=>x.OwnerId==shooter&&x.TargetId==enemy);
                    if(enemy!=0&&!killed&&!view.Entities.Any(e=>e.Id==enemy)){killed=true;death=actor.Position;}
                    if(killed){resumed|=Distance(actor.Position,death)>1;arrived=Distance(actor.Position,goal)<1;if(arrived)break;}
                    Thread.Sleep(1);
                }
                TestContext.WriteLine($"RALLY_COMBAT kind={kind} rebuild={rebuild} seed=7 tick={d.Tick} ordered={ordered} fired={fired} killed={killed} resumed={resumed} arrived={arrived} pumps={worker.Publication.Pumps}");
                Assert.True(ordered,"Production must issue AttackMove without a manual unit command");
                Assert.True(fired&&killed,"Produced unit must kill encountered enemy with actual projectiles");
                Assert.True(resumed&&arrived,"After the kill, continue to original rally without another order");
                if(!air)Assert.Greater(worker.Publication.Pumps,0,"Ground route must be served by threaded host; air uses its independent actor");
            }
            finally
            {
                worker?.Dispose();if(worker!=null)Assert.True(SpinWait.SpinUntil(()=>worker.IsStopped,5000));
                d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();
                Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);Assert.Zero(d.Navigation.PhysicalHostBudget.HeldBytes);
            }
        }
        [Test,Timeout(120000)] public void MeridianFactoryRallySurvivesRefusedFirstMovementAdmission()
        {
            var baseline=PlayableProfile.Create(PlayableProfile.Default.CopyData(),new WhiteMeridianMap());
            var store=new Spacewars.Presentation.NativeBalanceStore(baseline,
                System.IO.Path.Combine(UnityEngine.Application.dataPath,"../../.local/factory-rally-test/"+Guid.NewGuid()+".json"),false,startOnRelease:true);
            var p=store.Active;Assert.NotNull(p,store.Problem);
            TestContext.WriteLine($"RALLY_PROFILE {store.SelectedId}@{store.SelectedVersion} map={p.AuthoredMap.Id}");
            var d=new PlayableDomain(p,84,false);CertifiedRouteWorker worker=null;
            object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
            PlayableSnapshot View()=>d.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
            try
            {
                Call("AddCredits",PlayableOwner.Player,10000d);
                Assert.AreEqual(PlayableCommandStatus.Applied,Call("BuildAt",1,1,PlayableBuildingKind.Factory,1,PlayableOwner.Player,null));
                Call("AdvanceFoundations");Call("AdvanceBuildings",100d);
                var factory=View().Buildings.Single(b=>b.Kind==PlayableBuildingKind.Factory);
                var exit=FactoryReleaseRules.Exit(p,factory.Position,factory.Heading,PlayableEntityKind.Tank);
                var goal=new[]{new NavPoint(exit.X+12,exit.Z),new NavPoint(exit.X-12,exit.Z),new NavPoint(exit.X,exit.Z-12)}
                    .First(target=>d.Geometry.SegmentFree(exit,target,p.TankCollisionRadius)&&p.AuthoredMap.SupportsSweep(exit,target,p.TankCollisionRadius));
                var original=View().Entities.Select(e=>e.Id).ToArray();
                var authority=new PlayableAuthorityTick(d,new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()),7);
                worker=new CertifiedRouteWorker(authority.NavigationBinding,p.NavigationRequestsPerFrame);
                Assert.AreEqual(PlayableCommandStatus.Accepted,authority.Apply(new PlayableCommand(84,1,"player-1",PlayableCommandKind.SetRally,new[]{factory.Id},goal)).Status);
                var clock=Stopwatch.StartNew();
                while(!View().Buildings.Single(b=>b.Id==factory.Id).PrivateState.HasRally&&clock.Elapsed.TotalSeconds<15){authority.TryAdvance();Thread.Sleep(1);}
                Assert.True(View().Buildings.Single(b=>b.Id==factory.Id).PrivateState.HasRally);
                bool refused=false;
                d.Navigation.AfterMovementObservationForQa=()=>{
                    if(refused)return;refused=true;d.Navigation.PhysicalHostBudget.AllocationAdmission=_=>false;
                };
                for(int i=0;i<2;i++)Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(84,2+i,"player-1",PlayableCommandKind.QueueTank,new[]{factory.Id})).Status);
                bool moved=false,inspectedRelease=false;int produced=0;
                while(d.Tick<2400&&clock.Elapsed.TotalSeconds<110)
                {
                    try{authority.TryAdvance();}finally{d.Navigation.PhysicalHostBudget.AllocationAdmission=null;}
                    Assert.IsNull(worker.Publication.Failure);
                    var actors=View().Entities.Where(e=>!original.Contains(e.Id)).ToArray();produced=actors.Length;
                    if(actors.Length>0)
                    {
                        var units=(IDictionary)typeof(PlayableDomain).GetField("units",F).GetValue(d);
                        var first=units[actors[0].Id];
                        var order=(PlayableTacticalOrderSnapshot)first.GetType().GetField("CurrentOrder").GetValue(first);
                        if(!inspectedRelease){
                            Assert.AreEqual(PlayableTacticalOrderKind.AttackMove,order?.Kind,"A temporary route-admission refusal must retain the produced unit's rally order");
                            Assert.AreEqual(goal,order.Destination,"The player-visible order must retain the original rally flag");
                            inspectedRelease=true;
                        }
                        moved|=Distance(actors[0].Position,exit)>3;
                    }
                    if(produced==2&&actors.All(e=>e.NavigationOutcome==NavigationOutcome.Arrived))break;
                    Thread.Sleep(1);
                }
                TestContext.WriteLine($"MERIDIAN_RALLY tick={d.Tick} produced={produced} pumps={worker.Publication.Pumps} refusal={d.Navigation.LastCommandAdmissionRefusal} goal={goal.X},{goal.Z}");
                foreach(var e in View().Entities.Where(e=>!original.Contains(e.Id)))
                {
                    d.Navigation.Crowd.TryGet(e.Id,out var actor);
                    TestContext.WriteLine($"RALLY_ACTOR {e.Id} pos={e.Position.X},{e.Position.Z} outcome={e.NavigationOutcome} held={e.Held} moving={e.Moving} pending={d.Navigation.IsPending(e.Id)} goal={actor.Goal.X},{actor.Goal.Z} route={actor.Route.Count}");
                }
                Assert.True(refused,"Witness must exercise an actual refused movement admission");
                Assert.True(moved,"The first tank must leave the exit without a manual order");
                Assert.AreEqual(2,produced,"The queued second tank must also leave the factory");
                foreach(var e in View().Entities.Where(e=>!original.Contains(e.Id)))
                {
                    d.Navigation.Crowd.TryGet(e.Id,out var actor);
                    Assert.AreEqual(NavigationOutcome.Arrived,e.NavigationOutcome,"Both tanks must arrive at their allocated rally slots");
                    Assert.LessOrEqual(Distance(e.Position,actor.Goal),p.Navigation.ArrivalTolerance);
                }
                Assert.Greater(worker.Publication.Pumps,0);
            }
            finally
            {
                d.Navigation.AfterMovementObservationForQa=null;d.Navigation.PhysicalHostBudget.AllocationAdmission=null;
                worker?.Dispose();if(worker!=null)Assert.True(SpinWait.SpinUntil(()=>worker.IsStopped,5000));
                d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();
                Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);Assert.Zero(d.Navigation.PhysicalHostBudget.HeldBytes);
            }
        }
        static double Distance(NavPoint a,NavPoint b)=>Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Z-b.Z,2));
        [Test,Timeout(120000)] public void FactoryAndHangarReleasePastHeldBlockersThroughOrdinaryThreadedHost()
        {
            var p=PlayableProfile.Default;var d=new PlayableDomain(p,81,false);CertifiedRouteWorker worker=null;
            object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
            PlayableSnapshot View()=>d.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
            try
            {
                Call("AddCredits",PlayableOwner.Player,10000d);
                Assert.AreEqual(PlayableCommandStatus.Applied,Call("BuildAt",1,1,PlayableBuildingKind.Factory,1,PlayableOwner.Player,null));
                Assert.AreEqual(PlayableCommandStatus.Applied,Call("BuildAt",1,2,PlayableBuildingKind.Hangar,1,PlayableOwner.Player,null));
                Call("AdvanceFoundations");Call("AdvanceBuildings",100d);
                var factory=View().Buildings.Single(b=>b.Kind==PlayableBuildingKind.Factory);var hangar=View().Buildings.Single(b=>b.Kind==PlayableBuildingKind.Hangar);
                var exit=FactoryReleaseRules.Exit(p,factory.Position,factory.Heading,PlayableEntityKind.Tank);
                int ground=(int)Call("SpawnUnit",exit,PlayableOwner.Player,PlayableEntityKind.Tank);
                d.Navigation.Crowd.Stop(ground,true);
                int air=(int)Call("SpawnUnit",hangar.Position,PlayableOwner.Player,PlayableEntityKind.Hawk);
                Assert.AreEqual(PlayableCommandStatus.Applied,d.Apply(new PlayableCommand(81,1,"player-1",PlayableCommandKind.Hold,new[]{air}),out _));
                var authority=new PlayableAuthorityTick(d,new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()),7);
                worker=new CertifiedRouteWorker(new PlayableRouteBinding(d.Geometry,p,d.Navigation.Admission,d.Navigation.RoutePort),p.NavigationRequestsPerFrame);
                Assert.AreEqual(PlayableCommandStatus.Accepted,authority.Apply(new PlayableCommand(81,2,"player-1",PlayableCommandKind.SetRally,new[]{factory.Id},new NavPoint(exit.X+8,exit.Z))).Status);
                var originalIds=View().Entities.Select(e=>e.Id).ToArray();
                Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(81,3,"player-1",PlayableCommandKind.QueueTank,new[]{factory.Id})).Status);
                Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(81,4,"player-1",PlayableCommandKind.QueueHawk,new[]{hangar.Id})).Status);
                var clock=Stopwatch.StartNew();bool groundMoved=false,airMoved=false,released=false,producedMoved=false;
                while(d.Tick<1800&&clock.Elapsed.TotalSeconds<110)
                {
                    authority.TryAdvance();Assert.IsNull(worker.Publication.Failure);
                    var view=authority.Latest;if(view==null){Thread.Sleep(1);continue;}
                    groundMoved|=view.Entities.Any(e=>e.Id==ground&&!e.Position.Equals(exit));
                    airMoved|=view.Entities.Any(e=>e.Id==air&&!e.Position.Equals(hangar.Position));
                    released=view.Buildings.Single(b=>b.Id==factory.Id).PrivateState.Orders.Count==0&&view.Buildings.Single(b=>b.Id==hangar.Id).PrivateState.Orders.Count==0;
                    producedMoved|=view.Entities.Any(e=>e.Kind==PlayableEntityKind.Tank&&!originalIds.Contains(e.Id)&&!e.Position.Equals(exit));
                    if(released&&producedMoved)break;Thread.Sleep(1);
                }
                TestContext.WriteLine($"tick={d.Tick} seconds={clock.Elapsed.TotalSeconds:R} groundMoved={groundMoved} airMoved={airMoved} released={released}");
                Assert.True(groundMoved&&airMoved&&released,"Ordinary threaded production must physically clear both exits and release");
                Assert.True(producedMoved,"Released ground unit must move toward commanded rally through threaded routing");
                Assert.True(d.Navigation.HasCertifiedHost);Assert.Greater(worker.Publication.Pumps,0);
            }
            finally
            {
                worker?.Dispose();if(worker!=null)Assert.True(SpinWait.SpinUntil(()=>worker.IsStopped,5000));
                d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();
                Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);Assert.Zero(d.Navigation.PhysicalHostBudget.HeldBytes);
            }
        }
    }
}
