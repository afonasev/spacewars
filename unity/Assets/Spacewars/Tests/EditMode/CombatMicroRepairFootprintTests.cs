using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Tests.EditMode
{
    public sealed class CombatMicroRepairFootprintTests
    {
        const long Gen=906;
        static readonly PlayableProfile P=PlayableProfile.Default;
        static readonly AiProfile Ai=AiProfile.Initial;
        static readonly NavPoint BadGoal=new NavPoint(-20.000944116409144,10.12668499358524);
        static double Distance(NavPoint a,NavPoint b)=>Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Z-b.Z,2));
        static AiCombatMicroPlan Plan(PlayableAiObservation o)
        {var m=new AiCombatMicroPolicy();var r=new AiArmyRegistry(o.OwnerId,Gen,Ai,AiDifficulty.Veteran);m.Observe(o,P,Ai,AiDifficulty.Veteran,r);return m.Plan(o,P,Ai,AiDifficulty.Veteran,r);}
        sealed class World:IDisposable
        {
            internal readonly PlayableDomain D;
            internal readonly int Patient,Tower;
            internal World(bool air=false)
            {
                var starts=new[]{new OfflineStart("west",1,new NavPoint(-20,10),new NavPoint(-18,-12),pin:1),new OfflineStart("east",2,new NavPoint(24,21),new NavPoint(25,27),pin:2)};
                var site=new TerritorySite(1,PlayableBuildingKind.Headquarters,starts[0].Position,P);var pad=site.DefenseSlots(P).Single(x=>x.Id==1003);
                var config=new OfflineMatchConfiguration(P,"repair-footprint-control","flat-seed7","native-raw-target-control",7,
                    new[]{new OfflineParticipant("player-1",1,1,OfflineControl.Ai),new OfflineParticipant("enemy-1",2,2,OfflineControl.Human)},starts,
                    new[]{site,new TerritorySite(2,PlayableBuildingKind.Headquarters,starts[1].Position,Array.Empty<TerritorySlot>())},Array.Empty<NavObstacle>(),new double[,]{{0,100},{100,0}},
                    scenario:new[]{new OfflineScenarioUnit(1,PlayableEntityKind.Tank,new NavPoint(-17.010470583976183,10.171260311769055)),new OfflineScenarioUnit(1,PlayableEntityKind.Tank,new NavPoint(-15,25)),new OfflineScenarioUnit(1,PlayableEntityKind.Tank,new NavPoint(-11,25))},
                    scenarioBuildings:new[]{new OfflineScenarioBuilding(1,PlayableBuildingKind.RepairTower,1,pad.Id,pad.Position,pad.Heading)});
                D=new PlayableDomain(P,Gen,config);
                var view=View();Patient=air?(int)typeof(PlayableDomain).GetMethod("SpawnUnit",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(D,new object[]{new NavPoint(-17.010470583976183,10.171260311769055),PlayableOwner.Player,PlayableEntityKind.Hawk}):view.Entities.Where(u=>u.Owner==view.Owner&&u.Kind==PlayableEntityKind.Tank).OrderBy(u=>u.Id).First().Id;
                var patient=View().Entities.Single(u=>u.Id==Patient);
                typeof(PlayableDomain).GetMethod("Damage",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(D,new object[]{Patient,(int)Math.Round(patient.MaxHealth*.72)});
                Tower=view.Buildings.Single(b=>b.Owner==view.Owner&&b.Kind==PlayableBuildingKind.RepairTower).Id;
            }
            internal PlayableSnapshot View()=>D.PlayerSnapshot(0,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7,PlayableOwner.Player);
            internal PlayableAiAction Action(long id,NavPoint goal)=>new PlayableAiAction(id,"player-1",P.ProfileId,P.Revision,Gen,0,PlayableCommandKind.Move,new[]{Patient},goal,parentId:Tower,seed:7,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
            internal PlayableCommand Command(long sequence,PlayableAiAction action)=>new PlayableCommand(Gen,sequence,"player-1",action.Kind,action.CopyEntityIds(),action.Target,parentId:action.ParentId,origin:PlayableOrderOrigin.Ai,source:action.SourceIdentity,jobId:action.ActionId,actionId:action.ActionId);
            public void Dispose(){D.Navigation.ReleaseCommittedHostRoot();D.DestroyOwnedNavigation();}
        }
        [Test]
        public void NativeRawHeadquartersTargetIsRejectedWhileNewRepairCandidateAppliesAndMoves()
        {
            using var w=new World();var before=w.View();var patient=before.Entities.Single(u=>u.Id==w.Patient);var old=w.Action(80,BadGoal);
            Assert.False(w.D.Geometry.IsFree(BadGoal,0));Assert.IsNull(w.D.ArmyMoveRejection(old,true),"Allocated safety slot does not prove raw target legality");
            Assert.AreEqual(PlayableCommandStatus.InvalidTarget,w.D.Apply(w.Command(1,old),out var rejected));Assert.AreEqual("Invalid destination.",rejected);Assert.IsNull(w.View().Entities.Single(u=>u.Id==w.Patient).OrderStamp);
            var o=PlayableAiObservation.From(w.View());Assert.False(o.Buildings.Any(b=>b.Owner==PlayableOwner.Enemy),"Hidden foreign HQ is absent from actual owner observation");
            var repair=Plan(o);Assert.NotNull(repair);Assert.AreEqual(AiCombatMicroPhase.Repair,repair.Phase);Assert.AreEqual(w.Tower,repair.Action.ParentId);Assert.False(repair.Action.Target.Equals(BadGoal));
            Assert.True(w.D.Geometry.IsFree(repair.Action.Target,PlayableUnitRules.Radius(P,patient.Kind)));Assert.IsNull(w.D.ArmyMoveRejection(repair.Action,true));
            var accepted=w.Action(81,repair.Action.Target);Assert.AreEqual(PlayableCommandStatus.Applied,w.D.Apply(w.Command(2,accepted),out var message),message);
            var host=new CertifiedRouteKernel();bool moved=false;
            try{
                for(int tick=0;tick<90&&!moved;tick++){
                    for(int n=0;n<128&&w.D.Navigation.PendingCount>0;n++){host.Pump(new PlayableRouteBinding(w.D.Geometry,P,w.D.Navigation.Admission,w.D.Navigation.RoutePort),4);w.D.Navigation.ApplyResults();}
                    w.D.Step(1d/30);var actor=w.View().Entities.Single(u=>u.Id==w.Patient);
                    Assert.AreEqual(81,actor.OrderStamp.ActionId);Assert.AreEqual(2,actor.OrderStamp.Sequence);
                    moved=Distance(actor.Position,patient.Position)>1&&Distance(actor.Position,accepted.Target)<Distance(patient.Position,accepted.Target)-1;
                }
                Assert.True(moved,"Real native command installation and domain steps must move the patient toward the alternative raw goal");
                TestContext.WriteLine($"NATIVE_REPAIR bad={BadGoal.X:R},{BadGoal.Z:R} alternative={accepted.Target.X:R},{accepted.Target.Z:R} motion={moved} tick={w.D.Tick}");
            }finally{host.Clear();}
        }
        [Test]
        public void NativeHawkRepairKeepsOverflightOfGroundBuildingFootprints()
        {
            using var w=new World(true);var o=PlayableAiObservation.From(w.View());var plan=Plan(o);Assert.NotNull(plan);Assert.AreEqual(AiCombatMicroPhase.Repair,plan.Phase);Assert.Contains(w.Patient,plan.Action.CopyEntityIds());
            Assert.False(w.D.Geometry.IsFree(plan.Action.Target,0),"This real air repair candidate crosses the ground HQ footprint");
            Assert.AreEqual(PlayableCommandStatus.Applied,w.D.Apply(w.Command(1,w.Action(82,plan.Action.Target)),out var message),message);
            Assert.AreEqual(82,w.View().Entities.Single(u=>u.Id==w.Patient).OrderStamp.ActionId);
        }
        static PlayableAiOwnerLoop ApplyCertifiedAirRepair(World world,out AiCombatMicroPolicy micro,out AiCombatMicroPlan plan,out PlayableCommand repair)
        {
            var domain=world.D;
            const BindingFlags fields=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
            var loop=new PlayableAiOwnerLoop(P,PlayableAiOpeningComposition.Initialize(7,"player-1",
                forcedOpening:PlayableAiOpening.GreedySafe,aiProfile:Ai),Gen,null,Ai,AiDifficulty.Veteran);
            micro=(AiCombatMicroPolicy)typeof(PlayableAiOwnerLoop).GetField("combatMicro",fields).GetValue(loop);
            var armies=(AiArmyRegistry)typeof(PlayableAiOwnerLoop).GetField("armies",fields).GetValue(loop);
            var observed=PlayableAiObservation.From(world.View());
            micro.Observe(observed,P,Ai,AiDifficulty.Veteran,armies);
            plan=micro.Plan(observed,P,Ai,AiDifficulty.Veteran,armies);
            Assert.That(plan?.Phase,Is.EqualTo(AiCombatMicroPhase.Repair));
            micro.Commit(plan,Gen,observed.Tick);
            repair=world.Command(1,plan.Action);
            Assert.That(domain.Apply(repair,out var message),Is.EqualTo(PlayableCommandStatus.Applied),message);
            var receipt=new AiReceiptIdentity(Gen,loop.OwnerId,1,1);
            micro.Applied(plan.Action,repair.Sequence,domain.Tick,receipt);
            micro.Receipt(new PlayableAiTraceRecord(observed.Identity,plan.Action.ActionId,domain.Tick,repair.Sequence,
                domain.Tick,PlayableAiDeliveryStatus.Applied,PlayableCommandStatus.Applied,message,loop.OwnerId,
                plan.Action.SourceIdentity,receipt,AiCombatMicroPolicy.Policy,plan.Action.Kind));
            return loop;
        }

        [Test]
        public void LostAirReturnAnchorKeepsItsFollowWhileOtherOwnersMove()
        {
            using var world = new World(true);
            var domain = world.D;
            const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
            var spawn = typeof(PlayableDomain).GetMethod("SpawnUnit", fields);
            int Hawk(PlayableOwner side, NavPoint at) =>
                (int)spawn.Invoke(domain, new object[]{at, side, PlayableEntityKind.Hawk});
            int anchor = Hawk(PlayableOwner.Player, new NavPoint(2, 0));
            int ally = Hawk(PlayableOwner.Player, new NavPoint(5, 2));
            int other = Hawk(PlayableOwner.Enemy, new NavPoint(8, 8));
            var loop = new PlayableAiOwnerLoop(P, PlayableAiOpeningComposition.Initialize(7, "player-1",
                forcedOpening: PlayableAiOpening.GreedySafe, aiProfile: Ai), Gen, null, Ai, AiDifficulty.Veteran);
            var registry = (AiArmyRegistry)typeof(PlayableAiOwnerLoop).GetField("armies", fields).GetValue(loop);
            var micro = (AiCombatMicroPolicy)typeof(PlayableAiOwnerLoop).GetField("combatMicro", fields).GetValue(loop);
            var observation = PlayableAiObservation.From(world.View());
            Assert.True(registry.TryCreate(observation, AiArmyRole.Attack, AiArmyPlanner.Policy,
                new[]{world.Patient, anchor, ally}, out var army));
            var source = PlayableAiOpeningComposition.SourceIdentity;
            var action = new PlayableAiAction(1, loop.OwnerId, P.ProfileId, P.Revision, Gen, 0,
                PlayableCommandKind.Follow, new[]{world.Patient}, default, targetId: anchor, seed: 7, sourceIdentity: source);
            micro.Commit(new AiCombatMicroPlan{Action = action, Phase = AiCombatMicroPhase.Return, Army = army}, Gen, 0);
            var receipt = new AiReceiptIdentity(Gen, loop.OwnerId, 1, 1);
            var command = new PlayableCommand(Gen, 1, loop.OwnerId, PlayableCommandKind.Follow, new[]{world.Patient},
                targetId: anchor, origin: PlayableOrderOrigin.Ai, source: source, jobId: 1, actionId: 1);
            Assert.That(domain.Apply(command, out var message), Is.EqualTo(PlayableCommandStatus.Applied), message);
            micro.Applied(action, 1, 0, receipt);
            micro.Receipt(new PlayableAiTraceRecord(observation.Identity, 1, 0, 1, 0, PlayableAiDeliveryStatus.Applied,
                PlayableCommandStatus.Applied, message, loop.OwnerId, source, receipt, AiCombatMicroPolicy.Policy, action.Kind));
            Assert.True(registry.BeginRepairReturn(army, AiArmyPlanner.Policy, anchor));
            Assert.That(domain.Apply(new PlayableCommand(Gen, 2, "enemy-1", PlayableCommandKind.Move, new[]{other},
                new NavPoint(20, 8), origin: PlayableOrderOrigin.Human), out message), Is.EqualTo(PlayableCommandStatus.Applied), message);
            var before = domain.CombatExecutionActor(world.Patient);
            var peer = domain.CombatExecutionActor(other);
            domain.BindCombatMotionAuthority(() => new[]{loop});
            try
            {
                var authority = domain.CombatAirMotionAuthority;
                var advance = typeof(PlayableDomain).GetMethod("AdvanceHawks", fields);
                void Step() => advance.Invoke(domain, new object[]{1d / 30});
                // Three members and one reinforcement cost nine current reads per pass.
                authority.WorkGrantForTests = _ => 9;
                Step();
                Assert.Zero(authority.Publications);
                Assert.That(domain.CombatExecutionActor(other).Position, Is.EqualTo(peer.Position));
                authority.WorkGrantForTests = _ => 18;
                Step();
                Assert.That(authority.Publications, Is.EqualTo(1));
                var waiting = domain.CombatExecutionActor(world.Patient);
                Assert.That(waiting.Position, Is.EqualTo(before.Position));
                Assert.That(waiting.HullHeading, Is.EqualTo(before.HullHeading));
                Assert.That(waiting.Altitude, Is.EqualTo(before.Altitude));
                Assert.That(waiting.OrderStamp.Sequence, Is.EqualTo(1));
                Assert.That(waiting.CurrentOrder.TargetId, Is.EqualTo(anchor));
                Assert.That(domain.CombatExecutionActor(other).Position, Is.Not.EqualTo(peer.Position));
                registry.JoinReinforcements(army, AiArmyPlanner.Policy, new[]{anchor});
                authority.WorkGrantForTests = null;
                Step();
                Assert.That(authority.AffectedPublications, Is.EqualTo(1));
            }
            finally { domain.StopCombatMotionAuthority(); }
        }

        [Test]
        public void ArrivedAirRepairWaitsAtOccupiedTowerWhileOtherOwnerMoves()
        {
            using var world = new World(true);
            var domain = world.D;
            var loop = ApplyCertifiedAirRepair(world, out var micro, out var plan, out var repair);
            const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
            var units = (System.Collections.IDictionary)typeof(PlayableDomain).GetField("units", fields).GetValue(domain);
            var patient = units[world.Patient];
            var air = patient.GetType().GetField("Air", fields).GetValue(patient);
            var motor = (NavUnit)air.GetType().GetField("Actor", fields).GetValue(air);
            var flight = typeof(PlayableDomain).GetMethod("AdvanceHawks", fields);
            void Step() => flight.Invoke(domain, new object[]{1d / 30});
            motor.Position = motor.Goal;
            Step();
            var arrived = domain.CombatExecutionActor(world.Patient);
            Assert.That(arrived.NavigationOutcome, Is.EqualTo(NavigationOutcome.Arrived));
            Assert.IsNull(arrived.CurrentOrder);
            Assert.That(arrived.OrderStamp.Sequence, Is.EqualTo(repair.Sequence));
            var yaw = air.GetType().GetField("YawVelocity", fields);
            yaw.SetValue(air, 1d);

            var spawn = typeof(PlayableDomain).GetMethod("SpawnUnit", fields);
            var tower = domain.CombatExecutionBuildingPoint(world.Tower);
            double side = arrived.Position.Z < tower.Z ? 1 : -1;
            var waitingAtTower = new NavPoint(tower.X, tower.Z + side * P.RepairTowerRange * .8);
            int otherPatient = (int)spawn.Invoke(domain, new object[]{
                waitingAtTower, PlayableOwner.Player, PlayableEntityKind.Hawk});
            var health = units[otherPatient].GetType().GetField("Health", fields);
            double full = (double)health.GetValue(units[otherPatient]);
            health.SetValue(units[otherPatient], full - 1);
            int peer = (int)spawn.Invoke(domain, new object[]{new NavPoint(10,5), PlayableOwner.Enemy, PlayableEntityKind.Hawk});
            Assert.That(domain.Apply(new PlayableCommand(Gen, 2, "enemy-1", PlayableCommandKind.Move,
                new[]{peer}, new NavPoint(30,5), origin:PlayableOrderOrigin.Human), out var message),
                Is.EqualTo(PlayableCommandStatus.Applied), message);
            double spacing = 2 * P.HawkRadius + P.HawkSeparation;
            var near = new NavPoint(arrived.Position.X - spacing - .001, arrived.Position.Z);
            int crossing = (int)spawn.Invoke(domain, new object[]{near, PlayableOwner.Enemy, PlayableEntityKind.Hawk});
            var beyond = new NavPoint(arrived.Position.X + 8, arrived.Position.Z);
            Assert.That(domain.Apply(new PlayableCommand(Gen, 3, "enemy-1", PlayableCommandKind.Move,
                new[]{crossing}, beyond, origin:PlayableOrderOrigin.Human), out message),
                Is.EqualTo(PlayableCommandStatus.Applied), message);
            var origin = domain.CombatExecutionActor(peer).Position;
            domain.BindCombatMotionAuthority(()=>new[]{loop});
            try
            {
                var authority = domain.CombatAirMotionAuthority;
                int grant = 4096;
                Assert.True(authority.WaitsAtRepairTower(arrived.Owner, arrived.OrderStamp, motor.Goal, ref grant));
                int paid = 4096 - grant;
                // A refusal at either paid read leaves both receivers intact.
                foreach (int limit in new[]{paid - 1, 2 * paid - 1})
                {
                    authority.WorkGrantForTests = _=>limit;
                    Step();
                    Assert.Zero(authority.Publications);
                    Assert.That(domain.CombatExecutionActor(peer).Position, Is.EqualTo(origin));
                }
                authority.WorkGrantForTests = null;
                var storage = (AiCombatMicroExecutionStorage)typeof(AiCombatMicroExecutionOwner)
                    .GetField("storage", fields).GetValue(loop.ExecutionOwner);
                Assert.True(storage.TryReserve(storage.Capacity - storage.Retained -
                    AiCombatMicroExecutionStorage.RootBytes - AiCombatMicroExecutionStorage.HandleBytes, out var held));
                using (held) Step();
                Assert.Zero(authority.Publications);
                Assert.That(domain.CombatExecutionActor(peer).Position, Is.EqualTo(origin));
                Step();
                var waiting = domain.CombatExecutionActor(world.Patient);
                Assert.That(authority.Publications, Is.EqualTo(1));
                Assert.That(waiting.Position, Is.EqualTo(arrived.Position));
                Assert.That(waiting.HullHeading, Is.EqualTo(arrived.HullHeading));
                Assert.That(waiting.Altitude, Is.EqualTo(arrived.Altitude));
                Assert.That(waiting.OrderStamp.Sequence, Is.EqualTo(repair.Sequence));
                Assert.IsNull(waiting.CurrentOrder);
                Assert.True(micro.Reserves(world.Patient));
                Assert.That(domain.CombatExecutionActor(peer).Position, Is.Not.EqualTo(origin));

                for (int i = 0; i < 12; i++)
                {
                    Step();
                    Assert.That(Distance(domain.CombatExecutionActor(crossing).Position, arrived.Position),
                        Is.GreaterThanOrEqualTo(spacing));
                    Assert.That(domain.CombatExecutionActor(world.Patient).HullHeading, Is.EqualTo(arrived.HullHeading));
                }
                // Expiry is a different descriptor failure. Until an owner review
                // resolves it, the whole publication must still fail.
                var tick = typeof(PlayableDomain).GetProperty("Tick", fields);
                long originalTick = domain.Tick;
                long published = authority.Publications;
                var peerBeforeExpiry = domain.CombatExecutionActor(peer).Position;
                tick.SetValue(domain, originalTick + AiProfile.SecondsToTicks(
                    Ai.DifficultyValue(AiDifficulty.Veteran, "micro.maxPhaseSeconds"), 30) + 1);
                Step();
                Assert.That(authority.Publications, Is.EqualTo(published));
                Assert.That(domain.CombatExecutionActor(peer).Position, Is.EqualTo(peerBeforeExpiry));
                tick.SetValue(domain, originalTick);

                var buildings = (System.Collections.IDictionary)typeof(PlayableDomain).GetField("buildings", fields).GetValue(domain);
                var towerState = buildings[world.Tower];
                var healingField = towerState.GetType().GetField("Healing", fields);
                var healing = Activator.CreateInstance(healingField.FieldType, true);
                healing.GetType().GetField("Target", fields).SetValue(healing, otherPatient);
                healingField.SetValue(towerState, healing);
                long check = 4096;
                Assert.False(loop.ExecutionOwner.TryDescribeArrivedRepair(domain, world.Patient, ref check,
                    out var descriptor, out bool admitted, out string denial));
                Assert.IsNull(descriptor);
                Assert.True(admitted);
                Assert.That(denial, Is.EqualTo("tower-unavailable"));
                Step();
                Assert.That(authority.Publications, Is.EqualTo(published + 1));
                Assert.That(domain.CombatExecutionActor(world.Patient).HullHeading, Is.EqualTo(arrived.HullHeading));
                healingField.SetValue(towerState, null);
                health.SetValue(units[otherPatient], full);
                Step();
                Assert.That(domain.CombatExecutionActor(world.Patient).HullHeading, Is.Not.EqualTo(arrived.HullHeading));
                Assert.That(authority.AffectedPublications, Is.EqualTo(1));
            }
            finally { domain.StopCombatMotionAuthority(); }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ArrivedRepairKeepsResponseFireAndRechecksContactAfterRelease(bool contactStillVisible)
        {
            using var world = new World(true);
            var domain = world.D;
            var loop = ApplyCertifiedAirRepair(world, out var micro, out _, out var repair);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var units = (System.Collections.IDictionary)typeof(PlayableDomain).GetField("units", fields).GetValue(domain);
            object patient = units[world.Patient];
            object Call(string method, params object[] args) => typeof(PlayableDomain).GetMethod(method, fields).Invoke(domain,args);
            NavUnit Motor(int id)
            {
                object[] args = {id,null};
                Assert.True((bool)Call("TryActor",args));
                return (NavUnit)args[1];
            }

            var self = Motor(world.Patient);
            self.Position = self.Goal;
            Call("AdvanceHawks",1d/30);
            Assert.That(self.Outcome,Is.EqualTo(NavigationOutcome.Arrived));
            var origin = self.Position;
            var repairGoal = self.Goal;
            int opponent = (int)Call("SpawnUnit",new NavPoint(origin.X + P.HawkRange*.6,origin.Z),
                PlayableOwner.Enemy,PlayableEntityKind.Hawk);
            var enemy = Motor(opponent);
            self.Heading = 0;
            domain.BindCombatMotionAuthority(()=>new[]{loop});
            try
            {
                void Refresh()
                {
                    Call("RefreshVision");
                    Call("RebuildTargetSpatialIndex");
                }
                Refresh();
                Call("ObserveCombatHit",world.Patient,PlayableOwner.Player,origin,opponent,PlayableOwner.Enemy,new NavPoint(1,0));
                Call("PrepareDefaultCombat",patient,self);
                Assert.That(domain.CombatExecutionActor(world.Patient).TargetId,Is.EqualTo(opponent));
                for (int tick=0; tick<120; tick++) Call("AdvanceHawkCombat",patient,1d/30,0);
                Assert.That((int)patient.GetType().GetField("BurstSequence",fields).GetValue(patient),Is.GreaterThan(0));

                enemy.Position = new NavPoint(origin.X + P.HawkRange + .8,origin.Z);
                Refresh();
                Call("PrepareDefaultCombat",patient,self);
                Assert.That(self.Outcome,Is.EqualTo(NavigationOutcome.Arrived));
                Assert.That(self.Goal,Is.EqualTo(repairGoal));
                Assert.True(micro.Reserves(world.Patient));
                Assert.That(domain.CombatExecutionActor(world.Patient).OrderStamp.Sequence,Is.EqualTo(repair.Sequence));

                if (!contactStillVisible) enemy.Position = new NavPoint(45,-45);
                Refresh();
                var armies = (AiArmyRegistry)typeof(PlayableAiOwnerLoop).GetField("armies",fields).GetValue(loop);
                long expiry = AiProfile.SecondsToTicks(Ai.DifficultyValue(AiDifficulty.Veteran,"micro.maxPhaseSeconds"),30)+1;
                typeof(PlayableDomain).GetProperty("Tick",fields).SetValue(domain,expiry);
                micro.Observe(PlayableAiObservation.From(world.View()),P,Ai,AiDifficulty.Veteran,armies);
                Assert.False(micro.Reserves(world.Patient));
                Call("PrepareDefaultCombat",patient,self);
                Assert.That(self.Moving,Is.EqualTo(contactStillVisible));
                Assert.That(self.Goal.Equals(repairGoal),Is.EqualTo(!contactStillVisible));
            }
            finally { domain.StopCombatMotionAuthority(); }
        }

        [Test]
        public void DeniedAirRepairRecalculatesTheGroupAndKeepsThePatientOrder()
        {
            using var world=new World(true);
            var domain=world.D;
            var loop=ApplyCertifiedAirRepair(world,out var micro,out var plan,out var repair);
            const BindingFlags fields=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
            var all=(System.Collections.IDictionary)typeof(PlayableDomain).GetField("units",fields).GetValue(domain);
            var unit=all[world.Patient];var air=unit.GetType().GetField("Air",fields).GetValue(unit);
            var motor=(NavUnit)air.GetType().GetField("Actor",fields).GetValue(air);
            motor.Position=new NavPoint(5,0);motor.Heading=Math.Atan2(plan.Action.Target.Z,plan.Action.Target.X-5);
            air.GetType().GetField("Height",fields).SetValue(air,8d);
            var tracker=(AiKnowledgeTracker)typeof(PlayableAiOwnerLoop).GetField("knowledge",fields).GetValue(loop);
            var contact=new AiKnownContact(900,PlayableOwner.Enemy,true,(int)PlayableBuildingKind.SentryTurret,new NavPoint(1,1),100,0,1,true);
            typeof(AiKnowledgeTracker).GetField("state",fields).SetValue(tracker,new AiKnowledgeState(loop.OwnerId,Gen,0,new[]{contact},Array.Empty<AiVisitedArea>()));
            var spawn=typeof(PlayableDomain).GetMethod("SpawnUnit",fields);
            int peer=(int)spawn.Invoke(domain,new object[]{new NavPoint(10,5),PlayableOwner.Enemy,PlayableEntityKind.Hawk});
            Assert.That(domain.Apply(new PlayableCommand(Gen,2,"enemy-1",PlayableCommandKind.Move,new[]{peer},new NavPoint(30,5),
                origin:PlayableOrderOrigin.Human),out var message),Is.EqualTo(PlayableCommandStatus.Applied),message);
            var origin=domain.CombatExecutionActor(peer).Position;
            domain.BindCombatMotionAuthority(()=>new[]{loop});
            try{
                int grants=0;domain.CombatAirMotionAuthority.WorkGrantForTests=limit=>{grants++;return limit;};
                long watermark=domain.AirOperationWatermark;
                typeof(PlayableDomain).GetMethod("AdvanceHawks",fields).Invoke(domain,new object[]{1d/30});
                Assert.That(domain.AirOperationWatermark-watermark,Is.EqualTo(2));
                Assert.That(grants,Is.EqualTo(1));Assert.That(domain.CombatAirMotionAuthority.Publications,Is.EqualTo(1));
                var waiting=domain.CombatExecutionActor(world.Patient);
                Assert.That(waiting.Position,Is.EqualTo(new NavPoint(5,0)));Assert.That(waiting.Altitude,Is.EqualTo(8d));
                Assert.That(waiting.OrderStamp.Sequence,Is.EqualTo(repair.Sequence));Assert.True(micro.Reserves(world.Patient));
                Assert.That(Distance(origin,domain.CombatExecutionActor(peer).Position),Is.GreaterThan(0));
            }finally{domain.StopCombatMotionAuthority();}
        }

        [Test]
        public void LateAirRepairKeepsItsOrderWhileAnotherOwnerFliesAndResumesAfterReview()
        {
            using var world=new World(true);
            var domain=world.D;
            const BindingFlags fields=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
            var loop=ApplyCertifiedAirRepair(world,out var micro,out var plan,out var repair);
            var armies=(AiArmyRegistry)typeof(PlayableAiOwnerLoop).GetField("armies",fields).GetValue(loop);
            string message;
            int peer=(int)typeof(PlayableDomain).GetMethod("SpawnUnit",fields).Invoke(domain,new object[]{
                new NavPoint(10,5),PlayableOwner.Enemy,PlayableEntityKind.Hawk});
            Assert.That(domain.Apply(new PlayableCommand(Gen,2,"enemy-1",PlayableCommandKind.Move,new[]{peer},
                new NavPoint(30,5),origin:PlayableOrderOrigin.Human),out message),Is.EqualTo(PlayableCommandStatus.Applied),message);
            var tick=typeof(PlayableDomain).GetProperty("Tick",fields);
            var flight=typeof(PlayableDomain).GetMethod("AdvanceHawks",fields);
            long limit=AiProfile.SecondsToTicks(Ai.DifficultyValue(AiDifficulty.Veteran,"micro.maxPhaseSeconds"),30);
            domain.BindCombatMotionAuthority(()=>new[]{loop});
            try{
                var all=(System.Collections.IDictionary)typeof(PlayableDomain).GetField("units",fields).GetValue(domain);
                var unit=all[world.Patient];
                var airField=unit.GetType().GetField("Air",fields);
                object Body()=>airField.GetValue(unit);
                var height=Body().GetType().GetField("Height",fields);
                var previous=Body().GetType().GetField("PreviousHeight",fields);
                height.SetValue(Body(),0d);
                flight.Invoke(domain,new object[]{1d/30});
                Assert.That((double)height.GetValue(Body()),Is.GreaterThan((double)previous.GetValue(Body())));
                var initialPublications=domain.CombatAirMotionAuthority.Publications;
                tick.SetValue(domain,limit-1);
                var patient=domain.CombatExecutionActor(world.Patient);
                var origin=domain.CombatExecutionActor(peer).Position;
                flight.Invoke(domain,new object[]{1d/30});
                Assert.That(domain.CombatAirMotionAuthority.Publications-initialPublications,Is.EqualTo(1));
                Assert.That(Distance(domain.CombatExecutionActor(peer).Position,origin),Is.GreaterThan(0));
                var waiting=domain.CombatExecutionActor(world.Patient);
                Assert.That(waiting.Position,Is.EqualTo(patient.Position));
                Assert.That(waiting.Altitude,Is.EqualTo(patient.Altitude));
                Assert.That((double)previous.GetValue(Body()),Is.EqualTo(waiting.Altitude));
                Assert.That(waiting.OrderStamp.Sequence,Is.EqualTo(repair.Sequence));
                Assert.That(waiting.CurrentOrder.Destination,Is.EqualTo(plan.Action.Target));
                Assert.True(micro.Reserves(world.Patient));

                tick.SetValue(domain,limit+1);
                micro.Observe(PlayableAiObservation.From(world.View()),P,Ai,AiDifficulty.Veteran,armies);
                Assert.False(micro.Reserves(world.Patient));
                domain.BindCombatMotionAuthority(()=>new[]{loop});
                flight.Invoke(domain,new object[]{1d/30});
                var resumed=domain.CombatExecutionActor(world.Patient);
                Assert.That(resumed.OrderStamp.Sequence,Is.EqualTo(repair.Sequence));
                Assert.That(resumed.Altitude,Is.GreaterThan(waiting.Altitude));
            }finally{domain.StopCombatMotionAuthority();}
        }

        static PlayableAiObservation Observation(PlayableBuildingSnapshot blocker=null)
        {
            var vision=new PlayableVision(0,50,50,1,1);vision.Refresh(new[]{new VisionSource(new NavPoint(0,0),50)},Array.Empty<KnownBuilding>());
            var patient=new PlayableEntitySnapshot(1,PlayableOwner.Player,PlayableEntityKind.Tank,new NavPoint(13,0),28,false,0,0,0,maxHealth:100);
            var tower=new PlayableBuildingSnapshot(200,PlayableOwner.Player,PlayableBuildingKind.RepairTower,new NavPoint(0,0),100,1,0,0,default,phase:ConstructionPhase.Ready);
            return PlayableAiObservation.From(new PlayableSnapshot(P.ProfileId,P.Revision,Gen,7,0,0,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,1000,null,new[]{patient},blocker==null?new[]{tower}:new[]{tower,blocker},Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,vision:vision.Snapshot()));
        }
        [TestCase(PlayableOwner.Player,ConstructionPhase.Ready,100,true)]
        [TestCase(PlayableOwner.Enemy,ConstructionPhase.Ready,100,true)]
        [TestCase((PlayableOwner)2,ConstructionPhase.Constructing,100,true)]
        [TestCase(PlayableOwner.Player,ConstructionPhase.Constructing,100,true)]
        [TestCase(PlayableOwner.Player,ConstructionPhase.Pending,100,false)]
        [TestCase(PlayableOwner.Player,ConstructionPhase.Ready,0,false)]
        public void CurrentObservedNativeSolidPhasesExcludeRawGoalRegardlessOfOwner(PlayableOwner owner,ConstructionPhase phase,int health,bool solid)
        {
            var baseline=Plan(Observation());Assert.NotNull(baseline);var goal=baseline.Action.Target;
            var blocker=new PlayableBuildingSnapshot(201,owner,PlayableBuildingKind.Headquarters,goal,health,1,0,0,default,phase:phase);
            var plan=Plan(Observation(blocker));Assert.NotNull(plan);Assert.AreEqual(!solid,plan.Action.Target.Equals(goal));
            if(solid){double half=TerritoryRules.Radius(P,blocker.Kind);var native=new NavGeometry(P.ArenaHalfExtent,new[]{new NavObstacle(goal.X-half,goal.Z-half,goal.X+half,goal.Z+half)},1);Assert.False(native.IsFree(goal,P.TankCollisionRadius));Assert.True(native.IsFree(plan.Action.Target,P.TankCollisionRadius));}
        }
        [TestCase(-.000001)][TestCase(0d)][TestCase(.000001)]
        public void RawGoalClearanceAndTangencyAgreeWithNativeSquareGeometry(double delta)
        {
            var baseline=Plan(Observation());var goal=baseline.Action.Target;double half=P.HeadquartersFootprintRadius;
            var centre=new NavPoint(goal.X+half+P.TankCollisionRadius+delta,goal.Z);var blocker=new PlayableBuildingSnapshot(201,PlayableOwner.Player,PlayableBuildingKind.Headquarters,centre,400,1,0,0,default,phase:ConstructionPhase.Ready);
            var native=new NavGeometry(P.ArenaHalfExtent,new[]{new NavObstacle(centre.X-half,centre.Z-half,centre.X+half,centre.Z+half)},1);var plan=Plan(Observation(blocker));Assert.NotNull(plan);
            Assert.AreEqual(native.IsFree(goal,P.TankCollisionRadius),plan.Action.Target.Equals(goal),"Use the production geometry as the independent clearance oracle, including exact floating boundary semantics");
            Assert.True(native.IsFree(plan.Action.Target,P.TankCollisionRadius));
        }
    }
}
