using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Tests.EditMode
{
    public sealed partial class NativeAiInitiativeTests
    {
        [Test]
        public void ControlHackTransfersArmyMemberBeforeStrictCapture()
        {
            var config = Config();
            var hot = new PlayableAuthorityTick(config, 71);
            PlayableAuthorityTick cold = null;
            using var routes = new UnityHostRouteService();
            try
            {
                Step(hot, routes);
                var owner = hot.Scheduler.Owners.Single();
                var observation = PlayableAiObservation.From(hot.ParticipantView(owner.OwnerId));
                var tanks = observation.Entities.Where(e => e.Owner == observation.Owner &&
                    e.Kind == PlayableEntityKind.Tank).Select(e => e.Id).OrderBy(id => id).ToArray();
                var registry = (AiArmyRegistry)Get(owner, "armies");
                Assert.True(registry.TryCreate(observation, AiArmyRole.Attack, "attack", tanks, out _));
                int target = tanks.Last();
                long army = registry.ArmyFor(target);
                var point = observation.Entities.Single(e => e.Id == target).Position;
                const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(PlayableDomain).GetMethod("SpawnUnit", hidden).Invoke(hot.Domain,
                    new object[] { new NavPoint(point.X, point.Z + 4), PlayableOwner.Enemy, PlayableEntityKind.Explorer });
                typeof(PlayableDomain).GetMethod("CreditOrbital", hidden).Invoke(hot.Domain,
                    new object[] { PlayableOwner.Enemy, PlayableOwner.Player, 250d });
                long sequence = 0;
                PlayableCommandStatus Issue(PlayableCommandKind kind, int id = 0) =>
                    hot.Apply(new PlayableCommand(hot.Generation, ++sequence, "east-owner", kind,
                        id == 0 ? null : new[] { id }, targetId: OrbitalAbilities.ControlHack)).Status;
                Assert.AreEqual(PlayableCommandStatus.Applied, Issue(PlayableCommandKind.ChooseOrbital));
                Assert.AreEqual(PlayableCommandStatus.InvalidTarget, Issue(PlayableCommandKind.UseOrbital, target));
                Assert.AreEqual(army, registry.ArmyFor(target));
                typeof(PlayableDomain).GetMethod("DamageFromProjectile", hidden).Invoke(hot.Domain,
                    new object[] { target, 80d, 0 });
                var before = hot.CaptureBytes();
                Assert.AreEqual(PlayableCommandStatus.Applied, Issue(PlayableCommandKind.UseOrbital, target));
                var saved = hot.CaptureBytes();
                cold = PlayableAuthorityTick.RestoreBytes(saved, config);
                ExactByteAssert.AreEqual(saved, cold.CaptureBytes());
                Assert.AreEqual(PlayableOwner.Enemy, cold.ParticipantView("east-owner").Entities.Single(e => e.Id == target).Owner);
                Assert.Zero(registry.ArmyFor(target));
                Assert.AreEqual(army, registry.ArmyFor(tanks.First()));
                using var corrupt = PlayableWorldState.Decode(saved);
                using var prior = PlayableWorldState.Decode(before);
                corrupt.AiAuthority = prior.AiAuthority;
                StringAssert.Contains("army world membership", Assert.Throws<ArgumentException>(
                    () => PlayableAuthorityTick.RestoreBytes(corrupt.Encode(), config)).Message);
                using var resumedRoutes = new UnityHostRouteService();
                long restoredTick = cold.Tick;
                for (int i = 0; i < 30; i++) Step(cold, resumedRoutes);
                Assert.AreEqual(restoredTick + 30, cold.Tick);
            }
            finally
            {
                foreach (var world in new[] { cold, hot }.Where(w => w != null))
                {
                    world.Stop();
                    world.Domain.Navigation.ReleaseCommittedHostRoot();
                    world.Domain.DestroyOwnedNavigation();
                    Assert.Zero(world.Domain.Navigation.PhysicalHostBudget.PhysicalBytes);
                }
            }
        }

        [Test] public void CasualtyCapturePreservesPendingDeliveryAndExactContinuation()
        {
            var config = Config();
            var worlds = new List<PlayableAuthorityTick>();
            PlayableAuthorityTick Keep(PlayableAuthorityTick world) { worlds.Add(world); return world; }
            var hot = Keep(new PlayableAuthorityTick(config, 71));
            byte[] OwnerBytes(PlayableAuthorityTick w) => WorldWire.Pack(w.Scheduler.Owners.Single().WriteState);
            byte[] FogBytes(PlayableAuthorityTick w)
            {
                var teams = (Dictionary<int,PlayableVision>)Get(w.Domain,"visions");
                return WorldWire.Pack(writer => {
                    foreach (var pair in teams.OrderBy(pair => pair.Key)) WorldWire.Write(writer,pair.Value.CaptureState());
                });
            }
            try
            {
                using var routes = new UnityHostRouteService();
                Step(hot,routes);
                var owner = hot.Scheduler.Owners.Single();
                var observation = PlayableAiObservation.From(hot.ParticipantView(owner.OwnerId));
                var tanks = observation.Entities.Where(e=>e.Owner==observation.Owner && e.Kind==PlayableEntityKind.Tank)
                    .Select(e=>e.Id).OrderBy(id=>id).ToArray();
                var registryBefore = (AiArmyRegistry)Get(owner,"armies");
                Assert.True(registryBefore.TryCreate(observation,AiArmyRole.Attack,"attack",tanks,out _));
                var move = new PlayableAiAction(1,owner.OwnerId,P.ProfileId,P.Revision,hot.Generation,
                    observation.SnapshotSequence,PlayableCommandKind.Attack,tanks.Take(2).ToArray(),
                    targetId:observation.Entities.First(e=>e.Owner!=observation.Owner).Id,seed:config.Seed,
                    sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
                var intent = new AiIntent("mixed-recipients",AiStrategicFallback.Policy,move,300,0,0,
                    move.EntityIds.Select(id=>"recipient:"+id),2){Feedback=_=>{}};
                EnqueueCasualtyIntent(hot,observation,intent);
                var pending = ((IEnumerable)Get(owner,"pendingItems")).Cast<object>().Single();
                var action = (PlayableAiAction)Get(pending,"Action");
                long due = (long)Get(pending,"DueTick");
                Assert.Greater(action.EntityIds.Count,1, "A real order must still have a surviving recipient.");
                int dead = action.EntityIds[0];
                Assert.Greater(((AiArmyRegistry)Get(owner,"armies")).ArmyFor(dead),0);
                var before = hot.CaptureBytes();
                var success = Keep(PlayableAuthorityTick.RestoreBytes(before, config));
                var refused = Keep(PlayableAuthorityTick.RestoreBytes(before, config));
                var kill = typeof(PlayableDomain).GetMethod("DamageFromProjectile",BindingFlags.Instance | BindingFlags.NonPublic);
                foreach (var world in worlds) kill.Invoke(world.Domain,new object[]{dead,100000d,0});
                var ownerBefore = OwnerBytes(hot);
                var fogBefore = FogBytes(hot);
                // Exercise the normal refusal while the air publisher owns the world.
                var phase = typeof(PlayableDomain).GetField("airPhase",BindingFlags.Instance | BindingFlags.NonPublic);
                phase.SetValue(refused.Domain,1);
                try { StringAssert.Contains("Air publication",Assert.Throws<InvalidOperationException>(()=>refused.CaptureBytes()).Message); }
                finally { phase.SetValue(refused.Domain,0); }
                ExactByteAssert.AreEqual(ownerBefore,OwnerBytes(refused));
                ExactByteAssert.AreEqual(fogBefore,FogBytes(refused));
                var saved = success.CaptureBytes();
                ExactByteAssert.AreEqual(ownerBefore,OwnerBytes(success));
                ExactByteAssert.AreEqual(fogBefore,FogBytes(success));
                var cold = Keep(PlayableAuthorityTick.RestoreBytes(saved,config));
                ExactByteAssert.AreEqual(saved,cold.CaptureBytes());
                // Restoring the pre-casualty owner over the new world must still fail.
                var corrupt = PlayableWorldState.Decode(saved);
                corrupt.AiAuthority = PlayableWorldState.Decode(before).AiAuthority;
                StringAssert.Contains("army world membership",Assert.Throws<ArgumentException>(
                    ()=>PlayableAuthorityTick.RestoreBytes(corrupt.Encode(),config)).Message);

                byte[] nextBoundary = null, expected = null;
                foreach (var world in new[]{hot,refused,cold})
                {
                    var registry = (AiArmyRegistry)Get(world.Scheduler.Owners.Single(),"armies");
                    Assert.Zero(registry.ArmyFor(dead));
                    Assert.Greater(registry.ArmyFor(action.EntityIds[1]),0);
                    using var continuationRoutes = new UnityHostRouteService();
                    Step(world,continuationRoutes);
                    if (nextBoundary == null) nextBoundary = world.CaptureBytes();
                    else ExactByteAssert.AreEqual(nextBoundary,world.CaptureBytes());
                    while (world.Tick <= due + 1) Step(world,continuationRoutes);
                    var receipt = world.CaptureDiagnosticCheckpoints().Single().Records.Single(r =>
                        r.ActionId == action.ActionId && r.Status != PlayableAiDeliveryStatus.Scheduled);
                    Assert.GreaterOrEqual(receipt.ApplicationTick,due);
                    var bytes = world.CaptureBytes();
                    if (expected == null) expected = bytes;
                    else ExactByteAssert.AreEqual(expected,bytes);
                }
            }
            finally
            {
                foreach (var world in worlds)
                {
                    world.Stop();
                    world.Domain.Navigation.ReleaseCommittedHostRoot();
                    world.Domain.DestroyOwnedNavigation();
                    Assert.Zero(world.Domain.Navigation.PhysicalHostBudget.PhysicalBytes);
                }
            }
        }

        private static void EnqueueCasualtyIntent(PlayableAuthorityTick world,PlayableAiObservation observation,AiIntent intent)
        {
            var owner = world.Scheduler.Owners.Single();
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            long decision = (long)Get(owner,"ordinal") + 1;
            var identity = new AiReceiptIdentity(world.Generation,owner.OwnerId,decision,1);
            typeof(PlayableAiOwnerLoop).GetField("ordinal",hidden).SetValue(owner,decision);
            Assert.True(owner.Budget.Accept(new AiBudgetEntry(intent.Id,intent.Policy,intent.Action,intent.Credits,
                intent.Priority,world.Tick,intent.ExpiresTick,"terminal receipt",intent.Claims,P.ProfileId+"@"+P.Revision,identity)));
            typeof(PlayableAiOwnerLoop).GetMethod("EnqueueIntent",hidden).Invoke(owner,
                new object[]{intent,identity,observation,0L,false});
        }

        [Test] public void LastGuardCasualtySettlesPendingMissionBeforeAnyCapture()
        {
            var config = Config();
            var hot = new PlayableAuthorityTick(config,71);
            PlayableAuthorityTick cold = null;
            try
            {
                var owner = hot.Scheduler.Owners.Single();
                var observation = PlayableAiObservation.From(hot.ParticipantView(owner.OwnerId));
                var guard = observation.Entities.First(u=>u.Owner==observation.Owner && u.Kind==PlayableEntityKind.Tank);
                var home = observation.Buildings.Single(b=>b.Owner==observation.Owner && b.Kind==PlayableBuildingKind.Headquarters);
                var action = new PlayableAiAction(1,owner.OwnerId,P.ProfileId,P.Revision,hot.Generation,
                    observation.SnapshotSequence,PlayableCommandKind.Move,new[]{guard.Id},home.Position,
                    parentId:home.Id,seed:config.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
                var planner = (AiArmyPlanner)Get(owner,"armyPlanner");
                planner.Commit(observation,action,(AiArmyRegistry)Get(owner,"armies"));
                var intent = new AiIntent("guard-home",AiArmyPlanner.Policy,action,300,0,0,new[]{"recipient:"+guard.Id})
                    {Feedback=planner.ObserveReceipt};
                EnqueueCasualtyIntent(hot,observation,intent);
                Assert.True(planner.Active);
                Assert.Greater(planner.PendingId,0);
                typeof(PlayableDomain).GetMethod("DamageFromProjectile",BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(hot.Domain,new object[]{guard.Id,100000d,0});
                Assert.False(planner.Active);
                Assert.Zero(planner.PendingId);
                Assert.False(owner.Budget.HasUnpaid(intent.Id));
                var receipt = owner.Checkpoint.Records.Single(r=>r.Status==PlayableAiDeliveryStatus.Cancelled);
                Assert.AreEqual(hot.Tick,receipt.ApplicationTick);

                // Genesis has not yet delivered the first bank observation to its owner.
                int liquidBefore = owner.Budget.Liquid;
                Assert.AreNotEqual(hot.Domain.AiLiquidCredits(owner.OwnerId),liquidBefore);
                var bytes = hot.CaptureBytes();
                Assert.AreEqual(liquidBefore,owner.Budget.Liquid);
                cold = PlayableAuthorityTick.RestoreBytes(bytes,config);
                Assert.AreEqual(hot.Domain.AiLiquidCredits(owner.OwnerId),cold.Scheduler.Owners.Single().Budget.Liquid);
                ExactByteAssert.AreEqual(bytes,cold.CaptureBytes());
            }
            finally
            {
                foreach (var world in new[]{cold,hot}.Where(w=>w!=null))
                {
                    world.Stop();
                    world.Domain.Navigation.ReleaseCommittedHostRoot();
                    world.Domain.DestroyOwnedNavigation();
                    Assert.Zero(world.Domain.Navigation.PhysicalHostBudget.PhysicalBytes);
                }
            }
        }
    }
}
