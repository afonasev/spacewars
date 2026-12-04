using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Spacewars.Tests.PlayMode
{
    public sealed class NereidaOrdinaryMatchTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const int Seed = 19092026;
        private PlayableBootstrap app;
        private PlayableRuntime runtime;
        private long sequence;
        private PlayableSnapshot View => runtime.ParticipantView("player-1");
        private T Get<T>(string field) => (T)typeof(PlayableBootstrap).GetField(field, Hidden).GetValue(app);
        private void Call(string method) => typeof(PlayableBootstrap).GetMethod(method, Hidden).Invoke(app, null);

        private IEnumerator Wait(Func<bool> ready, double seconds, string step, bool returning = false)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (!ready() && Time.realtimeSinceStartupAsDouble < deadline)
            {
                var active = Get<PlayableRuntime>("runtime");
                Assert.That(active?.Latest?.Failure, Is.Null.Or.Empty, step);
                if (!returning) Assert.False(active?.IsStopped == true, step);
                yield return null;
            }
            Assert.True(ready(), step + " | tick " + runtime?.Latest?.Tick + " | " + Get<Label>("lobbyStatus")?.text +
                " | " + (runtime == null ? "" : string.Join(", ", View.Entities.Where(e => e.Owner == View.Owner)
                    .Select(e => $"{e.Id} {e.Location?.SurfaceId} ({e.Position.X:R},{e.Position.Z:R}): {e.NavigationOutcome} (order {e.OrderStamp?.Sequence})"))));
        }

        private long Send(PlayableCommandKind kind, int[] ids, NavLocation? destination = null,
            int site = 0, int slot = 0, int parent = 0, PlayableBuildingKind building = PlayableBuildingKind.Headquarters)
        {
            var command = new PlayableCommand(runtime.Generation, ++sequence, "player-1", kind, ids,
                destination?.Position ?? default, siteId: site, slotId: slot, parentId: parent, buildingKind: building).AsHuman();
            if (destination.HasValue) command = command.WithResolvedLocation(destination.Value);
            Assert.That(runtime.TrySubmit(command).Accepted, Is.True, kind.ToString());
            return sequence;
        }

        private bool Arrived(int[] ids, long order, string surface)
            => View.Entities.Count(e => ids.Contains(e.Id) && e.OrderStamp?.Sequence == order &&
                e.NavigationOutcome == NavigationOutcome.Arrived && e.Location?.SurfaceId == surface) == ids.Length;

        private void Capture(string path, NereidaMap map, int quarter, bool below = false)
        {
            var camera = Get<Camera>("cameraView");
            var position = camera.transform.position;
            var rotation = camera.transform.rotation;
            var zoom = camera.orthographicSize;
            var aspect = camera.aspect;
            var priorTarget = camera.targetTexture;
            var priorActive = RenderTexture.active;
            var target = new RenderTexture(1440, 900, 24);
            var pixels = new Texture2D(1440, 900, TextureFormat.RGB24, false);
            try
            {
                target.Create();
                var center = map.Point(quarter,0,42);
                var eye = below ? map.Point(quarter,-14,92) : map.Point(quarter,-54,84);
                camera.transform.position = new Vector3((float)eye.X, below ? 9 : 45, (float)eye.Z);
                camera.transform.LookAt(new Vector3((float)center.X, 2, (float)center.Z));
                camera.orthographicSize = below ? 28 : 42;
                camera.aspect = 1440f/900;
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0,0,1440,900),0,0);
                pixels.Apply();
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = priorTarget;
                camera.aspect = aspect;
                camera.orthographicSize = zoom;
                camera.transform.SetPositionAndRotation(position,rotation);
                RenderTexture.active = priorActive;
                target.Release();
                Object.Destroy(target);
                Object.Destroy(pixels);
            }
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator TwoSquadsCrossTheSameBridgeOnDifferentSurfaces()
        {
            CollectionAssert.Contains(Environment.GetCommandLineArgs(), "-noaudio");
            CollectionAssert.Contains(Environment.GetCommandLineArgs(), "-muted");
            string output = Environment.GetEnvironmentVariable("SPACEWARS_NEREIDA_EVIDENCE");
            if (string.IsNullOrWhiteSpace(output))
                output = Path.GetFullPath(Path.Combine(Application.dataPath,"../../.local/qa/nereida-ordinary",Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(output);
            var oldCache = PreparedMapCache.DirectoryOverride;
            PreparedMapCache.DirectoryOverride = Path.Combine(output,"cache");
            bool ownsLogs=TestMatchLogSession.CurrentDirectory==null;
            if (ownsLogs) TestMatchLogSession.StartDefault(Path.Combine(output,"TestLogs"),compressEvents:true);
            bool addKeyboard = Keyboard.current == null, addMouse = Mouse.current == null;
            var keyboard = addKeyboard ? InputSystem.AddDevice<Keyboard>() : Keyboard.current;
            var mouse = addMouse ? InputSystem.AddDevice<Mouse>() : Mouse.current;
            var host = new GameObject("Nereida ordinary lobby");
            app = host.AddComponent<PlayableBootstrap>();
            try
            {
                yield return Wait(() => Get<VisualElement>("lobbyScreen") != null,180,"lobby initialization");
                Call("ShowLobby");
                Get<VisualElement>("lobbyScreen").Q<DropdownField>("lobby-map-choice").value = PlayableBootstrap.NereidaLobbyName;
                var setup = Get<NativeLobbyConfiguration>("lobbySetup");
                setup.HasExplicitSeed = true;
                setup.ExplicitSeed = Seed;
                foreach (var player in setup.Participants.Where(player => !player.Human))
                    player.Difficulty = Spacewars.Simulation.Ai.AiDifficulty.Recruit;
                Assert.That(setup.Participants.Select(player => player.Team), Is.EqualTo(new[] { 1,1,2,2 }));
                double started = Time.realtimeSinceStartupAsDouble;
                Call("LaunchLobbyMatch");
                yield return Wait(() => !Get<bool>("inLobby") && !Get<bool>("preparing"),180,"first playable frame");
                runtime = Get<PlayableRuntime>("runtime");
                Assert.That(runtime, Is.Not.Null);
                Assert.That(View.ProfileId, Is.EqualTo("unity-owner-research-queue-u6-v1"));
                Assert.That(View.ProfileRevision, Is.EqualTo(29));
                var profile = Get<PlayableProfile>("profile");
                var map = (NereidaMap)profile.AuthoredMap;
                Assert.True(profile.UsesRecastGroundRoutes);
                var hq = View.Buildings.Single(b => b.Owner == View.Owner && b.Kind == PlayableBuildingKind.Headquarters);
                int q = hq.SiteId - 1;
                var homeCamera = Get<Camera>("cameraView");
                Assert.That(homeCamera.WorldToViewportPoint(new Vector3((float)hq.Position.X,(float)map.HomeHeight,(float)hq.Position.Z)).z, Is.GreaterThan(0));
                var homeSectors = View.Participants.Select(owner => runtime.ParticipantView(owner.Id).Buildings
                    .Single(b => (int)b.Owner == owner.LogicalPlayer-1 && b.Kind == PlayableBuildingKind.Headquarters).SiteId-1);
                Assert.That(homeSectors, Is.EqualTo(NereidaMap.AssignStarts(NereidaMode.Teams, Seed)));
                var towers = View.PublicSites.Where(site => site.Kind == PlayableBuildingKind.RelayTower).OrderBy(site => site.Id).ToArray();
                Assert.That(towers.Select(site => site.Position), Is.EqualTo(Enumerable.Range(0,4).Select(i => map.Point(i,0,116))));
                Assert.True(towers.All(site => map.TryLocate(site.Position,0,out var location) && location.SurfaceId == "ice"));
                var groundRay = typeof(PlayableBootstrap).GetMethods(Hidden).Single(method =>
                    method.Name == "GroundFromRay" && method.GetParameters().Length == 3);
                var crossing = map.Point(q,0,42);
                string RaySurface(double height)
                {
                    var args = new object[] { new Ray(new Vector3((float)crossing.X,(float)height,(float)crossing.Z),Vector3.down),0d,null };
                    groundRay.Invoke(app,args);
                    return ((NavLocation?)args[2])?.SurfaceId;
                }
                Assert.That(RaySurface(map.MiddleHeight+3),Is.EqualTo("bridge/"+q));
                Assert.That(RaySurface((map.MiddleHeight-map.DeckThickness)/2),Is.EqualTo("ice"));
                using var log = new StreamWriter(Path.Combine(output,"witness.txt")) { AutoFlush = true };
                log.WriteLine($"Seed {Seed}, profile {profile.ProfileId}@{profile.Revision}, quarter {q}, first playable frame {Time.realtimeSinceStartupAsDouble-started:F3}s");

                sequence = runtime.HumanSequenceWatermark;
                Send(PlayableCommandKind.BuildAt,Array.Empty<int>(),site:hq.SiteId,slot:1,parent:hq.Id,building:PlayableBuildingKind.Factory);
                yield return Wait(() => View.Buildings.Any(b => b.Owner == View.Owner && b.Kind == PlayableBuildingKind.Factory &&
                    b.Phase == ConstructionPhase.Ready),120,"ordinary factory construction");
                var factory = View.Buildings.Single(b => b.Owner == View.Owner && b.Kind == PlayableBuildingKind.Factory);
                int[] Army() => View.Entities.Where(e => e.Owner == View.Owner && e.Health > 0).OrderBy(e => e.Id).Select(e => e.Id).ToArray();
                var bridge = new NavLocation(crossing,"bridge/"+q);
                foreach (var destination in new[]{new NavLocation(crossing,"ice"),bridge})
                {
                    Send(PlayableCommandKind.SetRally,new[]{factory.Id},destination);
                    yield return Wait(() => View.Buildings.Single(b=>b.Id==factory.Id).PrivateState.RallySurface==destination.SurfaceId,
                        40,"factory accepts rally on "+destination.SurfaceId);
                }
                for (int count = 2; count <= 4; count++)
                {
                    yield return Wait(() => View.Credits >= profile.CopyData().tankCreditCost,120,"credits for tank " + count);
                    Send(PlayableCommandKind.QueueTank,new[] { factory.Id });
                    yield return Wait(() => Army().Length >= count,120,"ordinary tank production " + count);
                    if (count==2)
                    {
                        int produced=Army().Last();
                        yield return Wait(() => View.Entities.Any(e=>e.Id==produced && e.Location?.SurfaceId==bridge.SurfaceId),
                            100,"produced tank follows flag to bridge deck");
                    }
                }
                int[] upper = Army().Take(2).ToArray();
                int[] lower = Army().Skip(2).Take(2).ToArray();
                NavLocation At(double x, double z, string surface) => new NavLocation(map.Point(q,x,z),surface);
                string deck = "bridge/" + q, terrace = "terrace/" + q, farTerrace = "terrace/" + ((q+1)%4);

                // Use individual approach orders to establish both squads on their
                // assigned floors before issuing the two simultaneous group orders.
                for (int i=0; i<upper.Length; i++)
                {
                    long order=Send(PlayableCommandKind.Move,new[] { upper[i] },At(40+i*3,41+i*3,terrace));
                    int id=upper[i];
                    yield return Wait(() => Arrived(new[] { id },order,terrace),100,"upper squad stages " + id);
                }
                for (int i=0; i<lower.Length; i++)
                {
                    long order=Send(PlayableCommandKind.Move,new[] { lower[i] },At(-2+i*4,72,"ice"));
                    int id=lower[i];
                    yield return Wait(() => Arrived(new[] { id },order,"ice"),100,"lower squad stages " + id);
                }

                var world = Get<PlayableWorld>("world");
                long over = Send(PlayableCommandKind.Move,upper,At(-44,42,farTerrace));
                long under = Send(PlayableCommandKind.Move,lower,At(0,19,"ice"));
                var upperCrossing = new System.Collections.Generic.HashSet<int>();
                var lowerCrossing = new System.Collections.Generic.HashSet<int>();
                var arrivals = new System.Collections.Generic.HashSet<int>();
                bool capturedUpper = false, capturedLower = false;
                // Rendering and PNG readback may stall the test thread for several seconds.
                // Keep one immutable crossing observation per ordered unit on the live host.
                var seen = new System.Collections.Concurrent.ConcurrentDictionary<int,PlayableEntitySnapshot>();
                using var stopObserving = new System.Threading.CancellationTokenSource();
                bool Crossing(PlayableEntitySnapshot actor, bool onDeck)
                {
                    if (!actor.Location.HasValue || actor.OrderStamp?.Sequence != (onDeck ? over : under)) return false;
                    var local = map.Point((4-q)%4,actor.Position.X/map.Scale,actor.Position.Z/map.Scale);
                    return Math.Abs(local.X)<12 && (onDeck ? actor.Location.Value.SurfaceId==deck :
                        actor.Location.Value.SurfaceId=="ice" && local.Z>=30*map.Scale && local.Z<=54*map.Scale);
                }
                var observe = System.Threading.Tasks.Task.Run(() => {
                    while (!stopObserving.Token.WaitHandle.WaitOne(15))
                    {
                        var frame = View;
                        foreach (var actor in frame.Entities)
                            if ((upper.Contains(actor.Id) && Crossing(actor,true)) ||
                                (lower.Contains(actor.Id) && Crossing(actor,false))) seen.TryAdd(actor.Id,actor);
                    }
                });
                try {
                    yield return Wait(() => {
                        bool upperAtBridge = false, lowerAtBridge = false;
                        foreach (var actor in View.Entities)
                        {
                            var completion = actor.Completion;
                            bool isUpper = upper.Contains(actor.Id);
                            bool isLower = lower.Contains(actor.Id);
                            if (completion != null && (isUpper || isLower) &&
                                completion.Order.Sequence == (isUpper ? over : under) &&
                                completion.AssignedLocation.SurfaceId == (isUpper ? farTerrace : "ice") &&
                                arrivals.Add(actor.Id))
                            {
                                Assert.That(completion.OriginalLocation,Is.EqualTo(isUpper ? At(-44,42,farTerrace) : At(0,19,"ice")));
                                var endpoint = completion.AssignedLocation;
                                log.WriteLine($"Tick {completion.CompletionTick} arrived {actor.Id} {endpoint.SurfaceId} {endpoint.Position.X:R},{endpoint.Position.Z:R}");
                            }
                            if (isUpper && Crossing(actor,true))
                            {
                                Assert.That(world.EntityPoint(actor).y,Is.EqualTo(map.MiddleHeight).Within(1e-4));
                                upperAtBridge = true;
                                if (upperCrossing.Add(actor.Id)) log.WriteLine($"Tick {View.Tick} upper {actor.Id} {actor.Location?.SurfaceId} {actor.Position.X:R},{actor.Position.Z:R} H={OrbitalRepairNanobots.Height(map,actor.Location.Value)}");
                            }
                            if (isLower && Crossing(actor,false))
                            {
                                Assert.That(world.EntityPoint(actor).y,Is.EqualTo(0).Within(1e-4));
                                lowerAtBridge = true;
                                if (lowerCrossing.Add(actor.Id)) log.WriteLine($"Tick {View.Tick} lower {actor.Id} {actor.Location?.SurfaceId} {actor.Position.X:R},{actor.Position.Z:R} H={OrbitalRepairNanobots.Height(map,actor.Location.Value)}");
                            }
                        }
                        if (!capturedUpper && upperAtBridge)
                        {
                            Capture(Path.Combine(output,"over-bridge.png"),map,q);
                            capturedUpper = true;
                        }
                        if (!capturedLower && lowerAtBridge)
                        {
                            Capture(Path.Combine(output,"under-bridge.png"),map,q,below:true);
                            capturedLower = true;
                        }
                        // The authority can reset another actor's transient navigation
                        // status on a later geometry change. Keep each exact completion.
                        return arrivals.Count == upper.Length+lower.Length;
                    },180,"all four units arrive on their assigned surfaces");
                } finally {
                    stopObserving.Cancel();
                    observe.GetAwaiter().GetResult();
                }
                foreach (var entry in seen)
                {
                    bool onDeck = upper.Contains(entry.Key);
                    Assert.That(world.EntityPoint(entry.Value).y,Is.EqualTo(onDeck ? map.MiddleHeight : 0).Within(1e-4));
                    (onDeck ? upperCrossing : lowerCrossing).Add(entry.Key);
                }
                CollectionAssert.AreEquivalent(upper,upperCrossing);
                CollectionAssert.AreEquivalent(lower,lowerCrossing);
                Assert.True(capturedUpper && capturedLower,"Both crossings were rendered during the match.");
                var relay = towers[q];
                // The fixture submitted earlier orders directly to the runtime.
                // Rejoin the runtime watermark before handing input back to the UI.
                typeof(PlayableBootstrap).GetField("sequence",Hidden).SetValue(app,runtime.HumanSequenceWatermark);
                var intent = new PlayableCommand(runtime.Generation,0,"player-1",PlayableCommandKind.Move,lower,relay.Position);
                typeof(PlayableBootstrap).GetMethod("QueueHumanIntent",Hidden).Invoke(app,new object[] { intent,null,relay.Id });
                string lastRelayState=null;
                yield return Wait(() => {
                    var frame=View;
                    var site=frame.Sites.FirstOrDefault(row=>row.Site.Id==relay.Id);
                    if(site!=null) {
                        string state=$"{site.Owner}/{site.Claimant}/{(int)(site.Progress*10)}/{site.Contested}";
                        if(state!=lastRelayState) {
                            log.WriteLine($"Tick {frame.Tick} relay {relay.Id} owner/claimant/tenths/contested {state}");
                            lastRelayState=state;
                        }
                    }
                    return frame.MapRelayControl.Any(row=>row.SiteId==relay.Id && row.Owner==frame.Owner);
                },90,"capture a standard lower-ice relay using the ordinary command queue");
                log.WriteLine($"Tick {View.Tick} relay {relay.Id} captured");
                var capture = runtime.RequestCaptureBytes();
                yield return Wait(() => capture.IsCompleted,60,"current-format world capture");
                Assert.That(capture.IsCompletedSuccessfully, Is.True);
                File.WriteAllBytes(Path.Combine(output,"crossings.world"),capture.Result);

                Call("ReturnToLobby");
                yield return Wait(() => Get<bool>("inLobby"),60,"return to lobby",returning:true);
                started = Time.realtimeSinceStartupAsDouble;
                Call("LaunchLobbyMatch");
                yield return Wait(() => !Get<bool>("inLobby") && !Get<bool>("preparing"),180,"cached playable frame");
                runtime = Get<PlayableRuntime>("runtime");
                Assert.True(Get<PlayableWorld>("world").PreparationCacheHit,"World geometry cache");
                Assert.True(Get<PlayableMapTerrain>("mapTerrain").PreparationCacheHit,"Tactical map cache");
                log.WriteLine($"Cached playable frame {Time.realtimeSinceStartupAsDouble-started:F3}s");
            }
            finally
            {
                (runtime ?? Get<PlayableRuntime>("runtime"))?.RequestStop();
                Object.Destroy(host);
                PreparedMapCache.DirectoryOverride = oldCache;
                if (addKeyboard) InputSystem.RemoveDevice(keyboard);
                if (addMouse) InputSystem.RemoveDevice(mouse);
                if (ownsLogs) TestMatchLogSession.Shutdown();
            }
        }
    }
}
