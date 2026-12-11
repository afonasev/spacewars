using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Tests.PlayMode
{
    public sealed class ThermalRiftAttackMoveTests
    {
        [Test, Timeout(120000)]
        public void ScatteredSelectionAttacksAcrossTheRift() => Run(true);

        [Test, Timeout(120000)]
        public void ScatteredSelectionRegroupsOnItsHomePlateau() => Run(false);

        private static void Run(bool behindBase)
        {
            var map = new ThermalRiftMap();
            var defaults = PlayableProfile.Create(JsonUtility.FromJson<PlayableProfileData>(Resources.Load<TextAsset>("PlayableProfile").text), map);
            var store = new NativeBalanceStore(defaults, Path.Combine(Application.temporaryCachePath, "rift-route-qa", "balance.json"), authoring: false, startOnRelease: true);
            var profile = PlayableProfile.Create(store.Active.CopyData(), map);
            const int seed = 1;
            var lobby = new NativeLobbyConfiguration { ThermalRift = true, HasExplicitSeed = true, ExplicitSeed = seed };
            lobby.InitializeParticipants();
            // Keep the 2x2 starting positions and structures. Other commanders
            // stay idle so the same input exercises the same building geometry.
            foreach (var seat in lobby.Participants) seat.Human = true;
            var basis = NativeLobbyMatch.Create(profile, lobby);
            var home = basis.Starts[basis.Assignments[0]].Position;
            int side = Math.Sign(home.X);
            var positions = new[] { new NavPoint(home.X - side * 12, home.Z + 4), new NavPoint(home.X - side * 13, home.Z - 4),
                new NavPoint(side * 5, 14), new NavPoint(side * 7, 18) };
            var units = positions.Select(p => new OfflineScenarioUnit(1, PlayableEntityKind.Explorer, p, 0)).ToArray();
            var config = new OfflineMatchConfiguration(profile, basis.SourceIdentity, basis.MapIdentity, basis.RouteProvenance,
                seed, basis.Roster.ToArray(), basis.Starts.ToArray(), basis.Sites.ToArray(), basis.Obstacles.ToArray(), new double[4,4], scenario: units, terrain: map.Id);
            var goal = behindBase ? new NavPoint(-side * 79, 91) : new NavPoint(side * 65, 47);
            using var runtime = new PlayableRuntime(config, 1, startPaused: true);
            using var host = new UnityHostRouteService();
            var clock = Stopwatch.StartNew();
            void Service()
            {
                host.Service(runtime, profile.NavigationRequestsPerFrame);
                Assert.IsNull(runtime.Latest.Failure);
                Assert.IsNull(host.CertifiedPublication?.Failure);
                Thread.Sleep(1);
            }
            try
            {
                while ((!runtime.IsPrepared || host.CertifiedPublication?.RecastFoundationBuilds != 1) && clock.Elapsed.TotalSeconds < 35) Service();
                Assert.True(runtime.IsPrepared);
                var view = runtime.ParticipantView("player-1");
                var ids = positions.Select(p => view.Entities.Single(u => u.Position.Equals(p)).Id).ToArray();
                var first = new Dictionary<int,long>();
                var reached = new HashSet<int>();
                runtime.RequestPause(false);
                while ((runtime.Latest.Paused || runtime.Latest.Tick == 0) && clock.Elapsed.TotalSeconds < 40) Service();
                long start = runtime.Latest.Tick, queries = host.CertifiedPublication.RecastLongQueries;
                Assert.True(runtime.TrySubmit(new PlayableCommand(1, 1, "player-1", PlayableCommandKind.AttackMove, ids, goal).AsHuman()).Accepted);
                long last = -1;
                PlayableCommandReceipt receipt = null;
                var cpu = new List<double>();
                while (reached.Count < ids.Length && runtime.Latest.Tick - start < 1800 && clock.Elapsed.TotalSeconds < 110)
                {
                    Service();
                    var state = runtime.ParticipantView("player-1");
                    if (state.Tick == last) continue;
                    last = state.Tick;
                    receipt = runtime.DrainReceipts().SingleOrDefault(r => r.Sequence == 1) ?? receipt;
                    if (last-start <= 300) cpu.Add(state.Metrics.TickCpuMilliseconds);
                    foreach (var u in state.Entities)
                    {
                        int index = Array.IndexOf(ids, u.Id);
                        if (index < 0) continue;
                        if (!first.ContainsKey(u.Id) && !u.Position.Equals(positions[index])) first.Add(u.Id, last-start);
                        if (behindBase && (u.Position.X * side >= -35 || u.Position.Z <= ThermalRiftMap.PlateauEdge)) continue;
                        bool engagedAtBase = behindBase && u.TargetId > 0 &&
                            (state.Buildings.Any(b => b.Id == u.TargetId && b.Position.X * side < 0) ||
                             state.Entities.Any(e => e.Id == u.TargetId && e.Position.X * side < 0));
                        double dx = u.Position.X-goal.X, dz = u.Position.Z-goal.Z;
                        bool arrived = u.NavigationOutcome == NavigationOutcome.Arrived &&
                            dx*dx + dz*dz <= profile.Navigation.ArrivalSlotSpacing*profile.Navigation.ArrivalSlotSpacing;
                        if (engagedAtBase || arrived) reached.Add(u.Id);
                    }
                    if (receipt != null && state.Entities.Where(u=>ids.Contains(u.Id)).All(u=>u.NavigationOutcome==NavigationOutcome.Rejected)) break;
                }
                var actors = runtime.ParticipantView("player-1").Entities.Where(u=>ids.Contains(u.Id));
                TestContext.WriteLine($"profile={store.ActiveIdentity} receipt={receipt?.Status} tick={last} first={string.Join(",", first)} reached={string.Join(",", reached)} queries={host.CertifiedPublication.RecastLongQueries-queries} cpu-first-300-p95={cpu.OrderBy(x=>x).ElementAt((int)((cpu.Count-1)*.95)):F2}ms");
                foreach (var u in actors) TestContext.WriteLine($"id={u.Id} pos={u.Position.X:F2},{u.Position.Z:F2} outcome={u.NavigationOutcome} target={u.TargetId}");
                Assert.AreEqual(PlayableCommandStatus.Applied, receipt?.Status, receipt?.Message);
                CollectionAssert.AreEquivalent(ids, first.Keys, "Every recipient starts moving");
                CollectionAssert.AreEquivalent(ids, reached, "Every recipient arrives or engages an enemy at the opposing base");
            }
            finally
            {
                runtime.RequestStop();
                Assert.True(SpinWait.SpinUntil(() => runtime.IsStopped, 5000));
            }
        }
    }
}
