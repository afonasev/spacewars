using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class RecastShortGroundGapTests
{
    // Ordinary Crimson Grove, seed 7, release 24, request 7061.
    private static readonly NavPoint Start = new NavPoint(-40.177195352374056, -125.81937896349388);
    private static readonly NavPoint Goal = new NavPoint(-44.94549321136146, -121.72438527770655);
    private const string Owner = "player-1";
    private const int Seat = 5;

    private static PlayableProfile Profile()
    {
        var map = new CrimsonGroveMap(JsonUtility.FromJson<CrimsonGroveProfileData>(
            Resources.Load<TextAsset>("CrimsonGroveProfile").text));
        var normal = PlayableBootstrap.LoadNormalProfile();
        var store = new NativeBalanceStore(normal, Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".json"), false);
        store.Select(NativeBalanceStore.DefaultId, 24);
        var profile = PlayableProfile.Create(store.Active.CopyData(), map);
        Assert.True(profile.UsesRecastGroundRoutes);
        Assert.AreEqual(24, profile.Revision);
        Assert.That(PlayableUnitRules.Radius(profile, PlayableEntityKind.Cerberus), Is.EqualTo(1.2726876971608834).Within(1e-12));
        return profile;
    }

    private static OfflineMatchConfiguration Configuration(PlayableProfile profile, bool neighborhood)
    {
        var map = (CrimsonGroveMap)profile.AuthoredMap;
        var roster = new[]{new OfflineParticipant(Owner, Seat, 1, OfflineControl.Human),
            new OfflineParticipant("foundry-2", 1, 2, OfflineControl.Scenario)};
        var basis = map.Configuration(profile, 7, roster);
        var site = basis.Sites.Single(s => s.Id == 5);
        var buildings = new List<OfflineScenarioBuilding>();
        void Place(PlayableBuildingKind kind, int slotId)
        {
            var slot = (TerritoryRules.DefenseSlot(slotId) ? site.DefenseSlots(profile) : site.Slots).Single(s => s.Id == slotId);
            buildings.Add(new OfflineScenarioBuilding(Seat, kind, site.Id, slotId, slot.Position, slot.Heading));
        }
        // Seat 5 automatically supplies the fourth obstacle, its headquarters.
        Place(PlayableBuildingKind.Refinery, 4);
        Place(PlayableBuildingKind.ScientificCenter, 5);
        Place(PlayableBuildingKind.SentryTurret, 1004);
        if (neighborhood)
        {
            Place(PlayableBuildingKind.Refinery, 1);
            Place(PlayableBuildingKind.Factory, 2);
            Place(PlayableBuildingKind.Refinery, 3);
            Place(PlayableBuildingKind.RepairTower, 1005);
            Place(PlayableBuildingKind.SentryTurret, 1001);
            var mine = basis.Sites.Single(s => s.Id == 13);
            buildings.Add(new OfflineScenarioBuilding(Seat, mine.Kind, mine.Id, 0, mine.Position));
        }
        var costs = new double[basis.Starts.Count, basis.Starts.Count];
        for (int i = 0; i < basis.Starts.Count; i++)
            for (int j = 0; j < basis.Starts.Count; j++) costs[i,j] = basis.RouteCost(i,j);
        return new OfflineMatchConfiguration(profile, basis.SourceIdentity, basis.MapIdentity, basis.RouteProvenance,
            7, roster, basis.Starts.ToArray(), basis.Sites.ToArray(), basis.Obstacles.ToArray(), costs,
            scenario:new[]{new OfflineScenarioUnit(Seat, PlayableEntityKind.Cerberus, Start, .23621086306471792)},
            terrain:map.Id, scenarioBuildings:buildings.ToArray());
    }

    [UnityTest] public IEnumerator FourBuildingsRestoreMovingOrderAndArrive() => Drive(false);
    [UnityTest] public IEnumerator TenBuildingsArriveOnOriginalMove() => Drive(true);

    private static IEnumerator Drive(bool neighborhood)
    {
        var profile = Profile();
        var config = Configuration(profile, neighborhood);
        PlayableRuntime runtime = null;
        UnityHostRouteService routes = null;
        PlayableEntitySnapshot Actor() => runtime.ParticipantView(Owner).Entities.Single(e => e.Kind == PlayableEntityKind.Cerberus);
        IEnumerator Wait(Func<bool> condition)
        {
            double until = Time.realtimeSinceStartupAsDouble + 45;
            while (!condition() && Time.realtimeSinceStartupAsDouble < until)
            {
                routes.Service(runtime, profile.NavigationRequestsPerFrame);
                Assert.IsNull(runtime.Latest?.Failure);
                yield return null;
            }
            Assert.True(condition(), "Threaded ground move did not reach its checkpoint");
        }
        void Stop()
        {
            runtime?.RequestStop();
            routes?.Dispose();
            runtime?.Dispose();
            if (runtime != null) Assert.True(System.Threading.SpinWait.SpinUntil(() => runtime.IsStopped, 5000));
            runtime = null;
            routes = null;
        }
        try
        {
            runtime = new PlayableRuntime(config, 1, startPaused:true);
            routes = new UnityHostRouteService();
            yield return Wait(() => runtime.IsPrepared && runtime.ParticipantView(Owner) != null);
            int id = Actor().Id;
            Assert.AreEqual(Start, Actor().Position);
            runtime.RequestPause(false);
            Assert.True(runtime.TrySubmit(new PlayableCommand(1, 1, Owner, PlayableCommandKind.Move, new[]{id}, Goal).AsHuman()).Accepted);
            yield return Wait(() => Actor().Moving && !Actor().Position.Equals(Start));
            Assert.AreEqual(Goal, Actor().CurrentOrder.Destination);
            Assert.AreEqual(1L, Actor().CurrentOrder.CommandSequence);
            if (!neighborhood)
            {
                runtime.RequestPause(true);
                yield return Wait(() => runtime.Latest.Paused);
                var position = Actor().Position;
                long tick = runtime.Latest.Tick;
                Assert.True(Actor().Moving);
                var capture = runtime.RequestCaptureBytes();
                yield return Wait(() => capture.IsCompleted);
                var bytes = capture.GetAwaiter().GetResult();
                Stop();
                runtime = PlayableRuntime.RestoreBytes(bytes, config);
                routes = new UnityHostRouteService();
                yield return Wait(() => runtime.IsPrepared && runtime.Latest.Paused && runtime.ParticipantView(Owner) != null);
                Assert.AreEqual(tick, runtime.Latest.Tick);
                Assert.AreEqual(id, Actor().Id);
                Assert.AreEqual(position, Actor().Position);
                Assert.AreEqual(1L, Actor().CurrentOrder.CommandSequence);
                Assert.AreEqual(Goal, Actor().CurrentOrder.Destination);
                Assert.True(Actor().Moving);
                runtime.RequestPause(false);
            }
            yield return Wait(() => Actor().NavigationOutcome == NavigationOutcome.Arrived);
            double dx = Actor().Position.X-Goal.X, dz = Actor().Position.Z-Goal.Z;
            Assert.LessOrEqual(Math.Sqrt(dx*dx + dz*dz), profile.Navigation.ArrivalTolerance);
            Assert.Less(runtime.Latest.Tick, 600);
        }
        finally { Stop(); }
    }

    [Test] public void PendingGapRestoresPhysicalQueueCreditsAndBothOrders()
    {
        var config = Configuration(Profile(), false);
        VerifyPendingRestore(config);
    }

    private static void VerifyPendingRestore(OfflineMatchConfiguration config)
    {
        var profile = config.Profile;
        var source = new PlayableAuthorityTick(config, 1, asynchronousRoutes:true);
        PlayableAuthorityTick restored = null;
        var host = new CertifiedRouteKernel();
        var resumedHost = new CertifiedRouteKernel();
        try
        {
            source.EnableAccruedCredits();
            var nav = source.Domain.Navigation;
            var preparation = nav.PrepareRecastStartup(profile, null);
            preparation.QueryStepWork = 1;
            int actor = source.Latest.Entities.Single(e => e.Kind == PlayableEntityKind.Cerberus).Id;
            var explorer = source.Latest.Entities.Single(e => e.Kind == PlayableEntityKind.Explorer);
            var peerGoal = new NavPoint(explorer.Position.X, explorer.Position.Z + 4);
            void Move(int id, int sequence, NavPoint goal) =>
                Assert.AreEqual(PlayableCommandStatus.Applied, source.Apply(new PlayableCommand(
                    1, sequence, Owner, PlayableCommandKind.Move, new[]{id}, goal).AsHuman()).Status);
            Move(actor, 1, Goal);
            Move(explorer.Id, 2, peerGoal);
            host.PauseAtPhysicalBoundary = () => host.RecastPreparationCommittedWork == 1;
            for (int i = 0; i < 40 && host.RecastPreparationCommittedWork == 0; i++)
            {
                source.TryAdvance();
                host.Pump(source.NavigationBinding, 4);
            }
            source.TryAdvance();
            source.TryAdvance();
            var first = nav.PendingRequestFor(actor);
            var second = nav.PendingRequestFor(explorer.Id);
            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.AreNotEqual(first.MemberIdentity.GroupId, second.MemberIdentity.GroupId);
            Assert.True(preparation.HasPendingAttachment(first));
            Assert.False(nav.HasActiveRecastQuery);
            CollectionAssert.AreEqual(new[]{first.Request, second.Request}, source.Requests.CopyItems().Select(q => q.Request));
            using (var state = nav.CaptureOwnedState())
            {
                var root = state.CaptureRoot;
                Assert.AreEqual(CertifiedRouteKernel.PumpStage.Solve, root.Frontier.Stage);
                Assert.AreEqual(1, root.Frontier.SolveConsumed);
                Assert.AreEqual(1, root.QuantumSerial);
            }

            var bytes = source.CaptureBytes();
            restored = PlayableAuthorityTick.RestoreBytes(bytes, config);
            CollectionAssert.AreEqual(bytes, restored.CaptureBytes());
            // The two credits accrued during the pause must fund two more
            // physical quanta without advancing the restored authority clock.
            for (int i = 0; i < 8; i++) resumedHost.Pump(restored.NavigationBinding, 4);
            using (var state = restored.Domain.Navigation.CaptureOwnedState())
                Assert.AreEqual(3, state.CaptureRoot.QuantumSerial);

            long actorRequest = 0, peerRequest = 0, actorArrival = 0, peerArrival = 0;
            var cold = restored.Domain.Navigation;
            for (int i = 0; i < 600 && (actorArrival == 0 || peerArrival == 0); i++)
            {
                resumedHost.Pump(restored.NavigationBinding, 4);
                restored.TryAdvance();
                Assert.True(cold.Crowd.TryGet(actor, out var mover));
                Assert.True(cold.Crowd.TryGet(explorer.Id, out var peer));
                if (mover.InstalledRequest > 0) actorRequest = mover.InstalledRequest;
                if (peer.InstalledRequest > 0) peerRequest = peer.InstalledRequest;
                if (actorArrival == 0 && mover.Outcome == NavigationOutcome.Arrived) actorArrival = restored.Tick;
                if (peerArrival == 0 && peer.Outcome == NavigationOutcome.Arrived) peerArrival = restored.Tick;
            }
            Assert.AreEqual(first.Request, actorRequest);
            Assert.AreEqual(second.Request, peerRequest);
            Assert.Greater(peerArrival, 0);
            Assert.Greater(actorArrival, peerArrival);
            Assert.Zero(cold.UnreachableResults);
        }
        finally
        {
            resumedHost.Clear();
            restored?.Domain.DestroyOwnedNavigation();
            host.Clear();
            source.Domain.DestroyOwnedNavigation();
        }
    }

    [Test] public void EnclosedFreeEndpointRetainsUnreachable()
    {
        var profile = Profile();
        var map = profile.AuthoredMap;
        double x = Goal.X, z = Goal.Z;
        const double inner = 2.4, outer = 3;
        var walls = new[]{
            new NavObstacle(x-outer,z-outer,x-inner,z+outer), new NavObstacle(x+inner,z-outer,x+outer,z+outer),
            new NavObstacle(x-inner,z-outer,x+inner,z-inner), new NavObstacle(x-inner,z+inner,x+inner,z+outer)};
        var geometry = new NavGeometry(map.HalfExtent, map.MovementBlockers.Concat(walls).ToArray(), 587);
        var session = new NavigationSession(1, geometry, profile.Navigation, null, map){UsesRecastGroundRoutes=true};
        var host = new CertifiedRouteKernel();
        try
        {
            var radius = PlayableUnitRules.Radius(profile, PlayableEntityKind.Cerberus);
            Assert.True(geometry.IsFree(Start, radius) && geometry.IsFree(Goal, radius));
            session.Crowd.Add(77, Start, radius, profile.CerberusSpeed, PlayableUnitRules.Turn(profile, PlayableEntityKind.Cerberus));
            var binding = new PlayableRouteBinding(geometry, profile, session.Admission, session.RoutePort);
            Assert.True(session.MoveGroup(new[]{77}, new[]{Goal}));
            for (int i=0; i<100 && session.UnreachableResults == 0; i++)
            {
                host.Pump(binding, 4);
                session.ApplyResults();
                session.Step(1d/30);
            }
            Assert.AreEqual(1, session.UnreachableResults);
            Assert.Zero(session.AppliedResults);
            Assert.True(session.Crowd.TryGet(77, out var actor));
            Assert.AreEqual(Start, actor.Position);
        }
        finally { host.Clear(); session.DestroyNavigationAuthority(); }
    }
}
