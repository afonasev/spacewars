using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

namespace Spacewars.Tests.PlayMode
{
    public sealed class TerrainHullClearanceTests
    {
        private static NativeBalanceStore ReleaseStore()
        {
            var path = Path.Combine(Application.dataPath, "../../.local/terrain-hull-clearance/qa-balance.json");
            return new NativeBalanceStore(PlayableProfile.Default, path, authoring: false, startOnRelease: true);
        }

        [Test]
        public void EveryLobbyMapKeepsHullClearanceAtExposedSolidEdges()
        {
            var release = ReleaseStore().Active;
            var maps = new[]
            {
                new NativeLobbyConfiguration(),
                new NativeLobbyConfiguration { NullDock = true },
                new NativeLobbyConfiguration { BasaltCrown = true },
                new NativeLobbyConfiguration { MossHighland = true },
                new NativeLobbyConfiguration { WhiteMeridian = true },
                new NativeLobbyConfiguration { Foundry = true },
                new NativeLobbyConfiguration { AntennaCity = true },
                new NativeLobbyConfiguration { DeafMirror = true },
                new NativeLobbyConfiguration { CrimsonGrove = true },
                new NativeLobbyConfiguration { AiTestMap = true }
            };
            foreach (var selection in maps)
            {
                var p = PlayableBootstrap.ComposeLobbyProfile(release, selection);
                var map = p.AuthoredMap;
                // Ordinary lobby startup checks the selected map, start slots and
                // reserved production envelopes against its movement obstacles.
                selection.HasExplicitSeed = true;
                selection.ExplicitSeed = 7;
                selection.InitializeParticipants();
                Assert.DoesNotThrow(() => NativeLobbyMatch.Create(p, selection), map.Id);
                var raw = new NavGeometry(map.HalfExtent, map.Solids.ToArray(), 1);
                var padded = new NavGeometry(map.HalfExtent, map.MovementBlockers.ToArray(), 1);
                double radius = p.ExplorerCollisionRadius;
                int exposed = 0;
                foreach (var solid in map.Solids.Where(s => s.Top > Math.Max(0, s.Bottom)))
                {
                    var vertices = solid.Footprint.Vertices;
                    for (int i = 0; i < vertices.Count; i++)
                    {
                        var a = vertices[i];
                        var b = vertices[(i + 1) % vertices.Count];
                        double x = b.X - a.X, z = b.Z - a.Z;
                        double offset = (radius + .125) / Math.Sqrt(x * x + z * z);
                        var near = new NavPoint((a.X + b.X) / 2 + z * offset, (a.Z + b.Z) / 2 - x * offset);
                        if (!raw.IsFree(near, radius) || map.SupportAt(near) == null) continue;
                        Assert.False(padded.IsFree(near, radius), map.Id + " edge " + near.X + "," + near.Z);
                        Assert.False(map.SupportsFootprint(near, radius), map.Id + " terrain provider");
                        var farther = new NavPoint(near.X + z / Math.Sqrt(x*x+z*z), near.Z - x / Math.Sqrt(x*x+z*z));
                        Assert.False(padded.SegmentFree(farther, near, radius), map.Id + " route sweep");
                        exposed++;
                    }
                }
                Assert.AreEqual(map is AiTestMap, exposed == 0, map.Id);
                TestContext.WriteLine($"{map.Id} exposed edges checked={exposed}");
            }
        }

        [Test]
        public void DeclaredUnderpassRetainsItsLowerRoute()
        {
            var map = new NereidaMap(new NereidaProfileData());
            var clearance = new NavClearanceProfile("ground", 1, "ground", 0, .6);
            var provider = map.LayeredNavigation;
            var candidates = map.Supports.Where(s => s.IsBridge)
                .SelectMany(s => Enumerable.Range(-29, 59).Select(offset => new NavPoint(offset, 42))
                    .Where(p => s.Contains(p))).Distinct();
            Assert.True(candidates.Any(p => provider.CanSweep(new NavLocation(new NavPoint(p.X, p.Z - 1), "ice"),
                new NavLocation(new NavPoint(p.X, p.Z + 1), "ice"), clearance)));
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator ExplorerMovesToAReachablePositionAndHitsTheHawk()
        {
            const int seed = 7;
            const long generation = 819;
            var store = ReleaseStore();
            var setup = new NativeLobbyConfiguration { HasExplicitSeed = true, ExplicitSeed = seed };
            setup.InitializeParticipants();
            setup.Participants[1].Human = true;
            setup.Participants[1].DeviceId = 1;
            var p = PlayableBootstrap.ComposeLobbyProfile(store.Active, setup);
            TestContext.WriteLine($"Profile {store.ActiveIdentity}; runtime {p.ProfileId}@{p.Revision}; map {p.AuthoredMap.Id}");
            var basis = NativeLobbyMatch.Create(p, setup);
            var origin = new NavPoint(-46.5, -6);
            var hawkPosition = new NavPoint(-37, -6);
            Assert.Greater(hawkPosition.X - origin.X, p.ExplorerRange);
            Assert.Less(hawkPosition.X - origin.X, p.ExplorerVision);
            var scenario = new[]
            {
                new OfflineScenarioUnit(1, PlayableEntityKind.Explorer, origin),
                new OfflineScenarioUnit(2, PlayableEntityKind.Hawk, hawkPosition, Math.PI)
            };
            var config = new OfflineMatchConfiguration(p, basis.SourceIdentity, basis.MapIdentity, basis.RouteProvenance,
                seed, basis.Roster.ToArray(), basis.Starts.ToArray(), basis.Sites.ToArray(), basis.Obstacles.ToArray(),
                new double[4,4], scenario: scenario, terrain: p.AuthoredMap.Id);
            using var runtime = new PlayableRuntime(config, generation, startPaused: true);
            using var routes = new UnityHostRouteService();
            var groundOwner = basis.Roster.Single(seat => seat.LogicalPlayer == 1).Id;
            var airOwner = basis.Roster.Single(seat => seat.LogicalPlayer == 2).Id;

            float deadline = Time.realtimeSinceStartup + 75;
            void Service()
            {
                routes.Service(runtime, p.NavigationRequestsPerFrame);
                Assert.IsNull(runtime.Latest.Failure);
                Assert.IsNull(routes.CertifiedPublication?.Failure);
            }

            while (!(runtime.IsPrepared && runtime.Latest.Paused) && Time.realtimeSinceStartup < deadline)
            {
                Service();
                yield return null;
            }
            Assert.True(runtime.IsPrepared && runtime.Latest.Paused);
            var ground = runtime.ParticipantView(groundOwner);
            var explorer = ground.Entities.Single(e => e.Owner == ground.Owner && e.Kind == PlayableEntityKind.Explorer && e.Position.Equals(origin));
            var air = runtime.ParticipantView(airOwner);
            var hawk = air.Entities.Single(e => e.Owner == air.Owner && e.Kind == PlayableEntityKind.Hawk);
            Assert.True(ground.Entities.Any(e => e.Id == hawk.Id), "Target must be seen before the attack command.");
            runtime.RequestPause(false);
            Assert.AreEqual(PlayableCommandStatus.Accepted,
                runtime.TrySubmit(new PlayableCommand(generation, 1, groundOwner, PlayableCommandKind.Attack, new[] { explorer.Id }, targetId: hawk.Id)).Status);

            long moveTick = -1, hitTick = -1;
            bool applied = false;
            double health = hawk.ExactHealth.Value;
            while (runtime.Latest.Tick < 900 && Time.realtimeSinceStartup < deadline && hitTick < 0)
            {
                Service();
                foreach (var receipt in runtime.DrainReceipts())
                {
                    if (receipt.Status == PlayableCommandStatus.Applied) applied = true;
                    else Assert.AreEqual(PlayableCommandStatus.Accepted, receipt.Status, receipt.Message);
                }
                var view = runtime.ParticipantView(groundOwner);
                var attacker = view.Entities.FirstOrDefault(e => e.Id == explorer.Id);
                if (attacker != null && !attacker.Position.Equals(origin) && moveTick < 0) moveTick = view.Tick;
                var target = runtime.ParticipantView(airOwner).Entities.SingleOrDefault(e => e.Id == hawk.Id);
                if (target != null && target.ExactHealth < health &&
                    view.Sounds.Any(s => s.Weapon == PlayableEntityKind.Explorer &&
                        s.Contact?.TargetId == hawk.Id && s.Contact.DamagedUnit))
                {
                    health = target.ExactHealth.Value;
                    hitTick = view.Tick;
                }
                yield return null;
            }
            TestContext.WriteLine($"EXPLORER_VS_HAWK seed={seed} moveTick={moveTick} hitTick={hitTick} hawkHp={health}");
            Assert.True(applied);
            Assert.GreaterOrEqual(moveTick, 0);
            Assert.Greater(hitTick, moveTick);
            Assert.Less(health, hawk.ExactHealth.Value);
            Assert.Greater(routes.CertifiedPublication.Pumps, 0);
            runtime.RequestStop();
        }
    }
}
