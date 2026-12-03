using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;
using UnityEngine;
using UnityEngine.TestTools;

namespace Spacewars.Tests.PlayMode
{
    public sealed class AiEarlyGroundOpeningThreadedTests
    {
        private const long Generation=128;
        private const string Owner="early-ground-owner";
        private const int EnemyMine=3;

        [UnityTest, Timeout(115000)]
        public IEnumerator AggressiveFactoryForceMovesAndDestroysKnownEnemyIncome()
            =>OpeningPressure(PlayableAiOpening.BlindRush);

        [UnityTest, Timeout(115000)]
        public IEnumerator ExplorerAllInMovesAndEnablesCaptureOfKnownEnemyIncome()
            =>OpeningPressure(PlayableAiOpening.ExplorerAllIn);

        [UnityTest, Timeout(115000)]
        public IEnumerator AggressiveOpeningHitsOccupiedMineWithViableRelay()
            =>OpeningPressure(PlayableAiOpening.BlindRush,withRelay:true);

        [UnityTest, Timeout(115000)]
        public IEnumerator GreedyGroundOpeningPressureAdvancesWithItsFirstPaidArmy()
            =>OpeningPressure(PlayableAiOpening.GreedySafe);

        private static IEnumerator OpeningPressure(PlayableAiOpening expected,bool withRelay=false)
        {
            bool greedy=expected==PlayableAiOpening.GreedySafe;
            var data=PlayableProfile.Default.CopyData();
            data.arenaHalfExtent=64;
            data.groundRouteBackend=1;
            // Keep the rival objective available when the paid force assembles.
            if(withRelay)
            {
                data.relayCaptureSeconds=60;
                // Keep the mine alive through the starter's fire before the
                // first paid group acquires its competing objectives.
                data.mineHealth=420;
            }
            // The distant human HQ keeps the test match alive while its
            // separate mine is attacked. Recon can reach that HQ first.
            data.headquartersHealth=1000;
            // The greedy group's release-profile approach ends outside the
            // default gun range when the formation spreads. Keep its target
            // reachable by the paid tanks in this flat combat fixture.
            if(greedy)data.tankRange=15;
            var p=PlayableProfile.Create(data);
            var ai=NativeBalanceFields.InitialAiOpeningProfile();
            if(greedy)
            {
                var history=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"balance.json");
                var store=new NativeBalanceStore(PlayableProfile.ThreeCrossingsDefault,history,authoring:false,startOnRelease:true);
                Assert.True(store.HasActive,store.Problem);
                ai=store.ActiveAiProfile;
            }
            int seed=Enumerable.Range(0,10000).First(n=>
            {
                var opening=PlayableAiOpeningComposition.Initialize(n,Owner,aiProfile:ai);
                return opening.Opening==expected&&(!greedy||
                    AiRandom.Key(n,Owner,opening.ProfileIdentity,"greedy-opening-pressure",0)/4294967296d<ai.Value("openingsMidgame.greedyPressureShare"));
            });
            var genesisAi=ai;
            if(greedy)
            {
                // Apply the ground-only terms to the already-created owner.
                // A different genesis hash would reroll the pressure decision.
                var ground=genesisAi.CopyData();
                ground.revision++;
                ground.fields.Single(field=>field.path=="plans.hangarShare").value=0;
                ai=new AiProfile(ground);
            }
            var starts=new[]{
                new OfflineStart("west",1,new NavPoint(-30,-15),new NavPoint(-30,-24),pin:1),
                new OfflineStart("east",2,greedy?new NavPoint(12,3):new NavPoint(30,20),
                    // Keep the idle rival scout behind its HQ and away from
                    // the opening's separate starter scout.
                    greedy?new NavPoint(25,24):new NavPoint(30,29),pin:2)
            };
            var slots=new[]{
                new TerritorySlot(1,new NavPoint(-30,-7),0),
                new TerritorySlot(2,new NavPoint(-30,-30),0),
                new TerritorySlot(3,new NavPoint(-42,-7),0)
            };
            if(greedy)slots=slots.Concat(new[]{new TerritorySlot(4,new NavPoint(-19,-21),0),
                new TerritorySlot(5,new NavPoint(-37,-23),0)}).ToArray();
            var target=new NavPoint(-11,-15);
            var sites=new[]{
                new TerritorySite(1,PlayableBuildingKind.Headquarters,starts[0].Position,slots),
                new TerritorySite(2,PlayableBuildingKind.Headquarters,starts[1].Position,Array.Empty<TerritorySlot>()),
                new TerritorySite(EnemyMine,PlayableBuildingKind.Mine,target,Array.Empty<TerritorySlot>())
            };
            const int relaySite=4;
            if(withRelay)sites=sites.Concat(new[]{
                new TerritorySite(relaySite,PlayableBuildingKind.RelayTower,new NavPoint(-6,-3),Array.Empty<TerritorySlot>())
            }).ToArray();
            var competingCohorts=new ConcurrentQueue<int[]>();
            if(withRelay)
            {
                PlayableAiOwnerLoop.CurrentOwnerDecisionOwnerFilterForTests=Owner;
                PlayableAiOwnerLoop.CurrentOwnerDecisionReadbackForTests=(owner,tick,o,registry,pending)=>
                {
                    var mine=o.Buildings.FirstOrDefault(b=>b.SiteId==EnemyMine&&b.Phase==ConstructionPhase.Ready&&o.IsHostile(b.Owner));
                    var relay=o.PublicScoutObjectives.FirstOrDefault(g=>g.SiteId==relaySite&&g.Reachable);
                    if(mine==null||relay==null||!AiRelayObjectives.Needed(o,p,relaySite))return;
                    var candidates=o.Entities.Where(u=>u.Owner==o.Owner&&u.Health>0&&u.OrderStamp?.Origin!=PlayableOrderOrigin.Human&&
                        o.RouteProofs.Any(r=>r.UnitId==u.Id&&r.Kind==PlayableRouteTargetKind.VisibleEnemy&&r.TargetId==mine.Id)&&
                        o.RouteProofs.Any(r=>r.UnitId==u.Id&&r.Kind==PlayableRouteTargetKind.PublicObjective&&r.TargetId==relaySite)).ToArray();
                    if(candidates.Length>=2&&candidates.Any(u=>u.Kind==PlayableEntityKind.Tank)&&
                        AiRelayObjectives.Viable(o,p,ai,null,candidates,relaySite,relay.Approach))
                        competingCohorts.Enqueue(candidates.Select(u=>u.Id).ToArray());
                };
            }
            var scenarioBuildings=new[]{new OfflineScenarioBuilding(2,PlayableBuildingKind.Mine,EnemyMine,0,target)};
            // The same witness horizon must reach a fully paid four-tank greedy army.
            // Begin with two income buildings. The bot buys the third, its Factory and every fighter.
            if(greedy)scenarioBuildings=scenarioBuildings.Concat(slots.Take(2).Select(slot=>
                new OfflineScenarioBuilding(1,PlayableBuildingKind.Refinery,1,slot.Id,slot.Position,slot.Heading))).ToArray();
            var config=new OfflineMatchConfiguration(p,"early-ground-pressure-v1","flat-known-mine-v1","UnityHostRouteService",seed,
                new[]{new OfflineParticipant(Owner,1,1,OfflineControl.Ai),new OfflineParticipant("human-owner",2,2,OfflineControl.Human)},
                starts,sites,Array.Empty<NavObstacle>(),new double[,]{{0,75},{75,0}},spectators:new[]{PlayableRuntime.LocalSpectatorId},
                scenarioBuildings:scenarioBuildings);

            var output=Path.GetFullPath(Path.Combine(Application.dataPath,"../../.local/early-ground-pressure/witness-"+expected+"-"+Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(output);
            using var logs=new TestMatchLogSession(output,new TestMatchLoggingProfile(),new{Fixture=TestContext.CurrentContext.Test.Name,Seed=seed,AiHash=ai.Hash});
            PlayableRuntime.JournalFactory=c=>logs.CreateMatch(c);
            PlayableRuntime runtime=null;
            UnityHostRouteService routes=null;
            try
            {
                double deadline=Time.realtimeSinceStartupAsDouble+95;
                runtime=new PlayableRuntime(config,Generation,startPaused:true,aiDifficulty:AiDifficulty.Veteran,aiProfile:genesisAi);
                if(greedy)Assert.IsNull(runtime.RequestAiProfile(ai,Generation,genesisAi.Revision));
                routes=new UnityHostRouteService();
                if(expected==PlayableAiOpening.ExplorerAllIn)
                {
                    // Orbital choices are independent of the opening seed. Stage
                    // the ability and leave targeting, command and transfer to AI.
                    var preparingRuntime=runtime;
                    yield return AiOrbitalThreadedTests.RestoreWithAbility(preparingRuntime,routes,config,
                        OrbitalAbilities.ControlHack,deadline,restored=>runtime=restored);
                    Stop(ref preparingRuntime,ref routes);
                    routes=new UnityHostRouteService();
                }
                var initial=runtime.ParticipantView(Owner);
                int scout=initial.Entities.Single(u=>u.Owner==initial.Owner&&u.Kind==PlayableEntityKind.Explorer).Id;
                int targetId=greedy
                    ? runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId).Overview.Buildings.Single(
                        b=>b.SiteId==starts[1].SiteId&&b.Kind==PlayableBuildingKind.Headquarters).Id
                    : initial.Buildings.Single(b=>b.SiteId==EnemyMine&&b.Kind==PlayableBuildingKind.Mine).Id;
                runtime.SetSpectatorSpeed(PlayableRuntime.LocalSpectatorId,4);
                runtime.RequestPause(false);

                bool captureMine=expected==PlayableAiOpening.ExplorerAllIn;
                long factory=-1,command=-1,movement=-1,firstDamage=-1,damaged=-1,destroyed=-1,captured=-1,income=-1;
                double previousHealth=greedy?p.HeadquartersHealth:p.MineHealth;
                bool OrderedTowardEnemy(PlayableEntitySnapshot unit)
                {
                    var order=unit.CurrentOrder;
                    if(order==null)return false;
                    if(order.Kind==PlayableTacticalOrderKind.Attack)return order.TargetId==targetId;
                    // The same HQ can be ordered via its public approach before
                    // it comes into view, or targeted directly when visible.
                    return greedy&&order.Kind==PlayableTacticalOrderKind.AttackMove&&
                        AiOpponentSelector.Distance(order.Destination,starts[1].Position)<=p.TankRange;
                }
                long sequence=0,scoutOrder=-1;
                var members=new Dictionary<int,(PlayableEntityKind Kind,NavPoint Origin)>();
                while(runtime.Latest.Tick<3600&&runtime.Latest.Outcome==PlayableMatchOutcome.Playing&&
                    !runtime.IsStopped&&Time.realtimeSinceStartupAsDouble<deadline)
                {
                    routes.Service(runtime,p.NavigationRequestsPerFrame);
                    var view=runtime.ParticipantView(Owner);
                    Assert.IsNull(view.Failure);Assert.IsNull(routes.LastProjectionFailure);
                    if(factory<0&&view.Buildings.Any(b=>b.Owner==view.Owner&&b.Kind==PlayableBuildingKind.Factory&&b.Phase==ConstructionPhase.Ready))
                        factory=view.Tick;
                    foreach(var unit in view.Entities.Where(u=>u.Owner==view.Owner&&u.Id!=scout&&
                        u.OrderStamp?.Origin==PlayableOrderOrigin.Ai&&OrderedTowardEnemy(u)))
                    {
                        if(command<0){command=unit.OrderStamp.Tick;sequence=unit.OrderStamp.Sequence;}
                        if(unit.OrderStamp.Sequence!=sequence)continue;
                        if(!members.TryGetValue(unit.Id,out var start))members.Add(unit.Id,(unit.Kind,unit.Position));
                        else if(movement<0&&AiOpponentSelector.Distance(start.Origin,unit.Position)>PlayableUnitRules.Radius(p,unit.Kind))
                            movement=view.Tick;
                    }
                    var starter=view.Entities.FirstOrDefault(u=>u.Id==scout);
                    if(scoutOrder<0&&sequence>0&&starter?.OrderStamp?.Sequence==sequence)
                        scoutOrder=starter.OrderStamp.Tick;
                    var mine=view.Buildings.FirstOrDefault(b=>b.Id==targetId);
                    if(mine!=null)
                    {
                        double health=mine.ExactHealth??mine.Health;
                        if(health<previousHealth)
                        {
                            if(firstDamage<0)firstDamage=view.Tick;
                            if(!greedy&&damaged<0&&movement>=0&&view.Tick>movement)damaged=view.Tick;
                        }
                        previousHealth=health;
                    }
                    if(greedy&&movement>=0)
                    {
                        // Earlier fire from the starter or rally units is not evidence
                        // that this ordered group came into contact.
                        var defender=runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId).Players
                            .Single(perspective=>perspective.OwnerId=="human-owner");
                        var hit=defender.OwnCenterDamage.FirstOrDefault(d=>d.CenterId==targetId&&d.Tick>movement&&members.ContainsKey(d.AttackerId));
                        if(hit!=null){damaged=hit.Tick;break;}
                    }
                    if(damaged>=0&&view.Vision.IsVisible(target)&&mine==null){destroyed=view.Tick;break;}
                    if(captureMine&&damaged>=0&&mine?.Owner==view.Owner&&mine.Phase==ConstructionPhase.Ready)
                    {
                        if(captured<0)captured=view.Tick;
                        var settlement=view.IncomeEvents.FirstOrDefault(e=>e.Tick>=captured&&e.BuildingId==targetId&&e.Owner==view.Owner&&e.Amount>0);
                        if(settlement!=null){income=settlement.Tick;break;}
                    }
                    yield return null;
                }
                bool sawCompetingRoutes=members.Count>0&&competingCohorts.Any(cohort=>members.Keys.All(cohort.Contains));
                File.WriteAllText(Path.Combine(output,"readback.json"),Newtonsoft.Json.JsonConvert.SerializeObject(new{
                    opening=expected.ToString(),seed,ai.Id,ai.Revision,ai.Hash,genesisAiHash=genesisAi.Hash,withRelay,sawCompetingRoutes,scout,targetId,factory,command,movement,firstDamage,damaged,destroyed,captured,income,sequence,scoutOrder,
                    members=members.Select(m=>new{id=m.Key,kind=m.Value.Kind.ToString()}),last=runtime.Latest.Tick,outcome=runtime.Latest.Outcome.ToString()
                },Newtonsoft.Json.Formatting.Indented));
                TestContext.WriteLine("EARLY_GROUND_WITNESS "+output);
                if(withRelay)Assert.True(sawCompetingRoutes,"Both the occupied visible mine and the relay offered typed routes to the first ground group.");
                Assert.GreaterOrEqual(factory,0);
                Assert.Greater(command,factory,"Produced combat members receive one ordinary attack order.");
                Assert.That(members.Count,Is.InRange(expected==PlayableAiOpening.BlindRush?2:3,4));
                if(expected==PlayableAiOpening.BlindRush)Assert.True(members.Values.Any(m=>m.Kind==PlayableEntityKind.Tank));
                else if(captureMine)Assert.True(members.Values.All(m=>m.Kind==PlayableEntityKind.Explorer));
                Assert.Greater(movement,command,"The ordered opening force moves in the threaded host.");
                Assert.Greater(damaged,movement,"The opening force reaches firing range and damages the hostile target.");
                if(captureMine)
                {
                    Assert.Greater(captured,damaged,"The attack weakens the mine and ordinary control hack transfers it.");
                    Assert.GreaterOrEqual(income,captured,"The very same mine now pays its new owner.");
                }
                else if(!greedy)Assert.Greater(destroyed,damaged,"The visible enemy mine is destroyed.");
                Assert.Less(greedy?damaged:captureMine?income:destroyed,AiProfile.SecondsToTicks(ai.Value("opening.deadlineSeconds"),30));
                if(withRelay)Assert.AreEqual(command,scoutOrder,"The starter joins the same first assault as the paid ground force.");
                Assert.True(runtime.ParticipantView(Owner).Entities.Any(u=>u.Id==scout&&u.Health>0),"The starter survives the opening attack.");

                var capture=runtime.RequestCaptureBytes();
                while(!capture.IsCompleted&&Time.realtimeSinceStartupAsDouble<deadline)
                {routes.Service(runtime,p.NavigationRequestsPerFrame);yield return null;}
                Assert.True(capture.IsCompletedSuccessfully,capture.Exception?.ToString());
                long capturedTick;
                using(var envelope=PlayableWorldState.Decode(capture.Result))
                {
                    Assert.AreEqual(seed,envelope.Seed);
                    Assert.Greater(envelope.RuntimeTransport.Length,0);
                    capturedTick=envelope.Tick;
                }
                Stop(ref runtime,ref routes);
                byte[] roundtrip=null;
                runtime=PlayableRuntime.RestoreBytesForTests(capture.Result,config,ai,r=>roundtrip=r.CaptureBeforeStartForTests());
                routes=new UnityHostRouteService();
                CollectionAssert.AreEqual(capture.Result,roundtrip);
                while(runtime.Latest.Tick<capturedTick+30&&!runtime.IsStopped&&Time.realtimeSinceStartupAsDouble<deadline)
                {routes.Service(runtime,p.NavigationRequestsPerFrame);yield return null;}
                Assert.IsNull(runtime.Latest.Failure);
                Assert.GreaterOrEqual(runtime.Latest.Tick,capturedTick+30);
                TestContext.WriteLine($"Exact save tick {capturedTick}, continued to {runtime.Latest.Tick}.");
            }
            finally
            {
                PlayableRuntime.JournalFactory=null;
                if(withRelay)
                {
                    PlayableAiOwnerLoop.CurrentOwnerDecisionReadbackForTests=null;
                    PlayableAiOwnerLoop.CurrentOwnerDecisionOwnerFilterForTests=null;
                }
                Stop(ref runtime,ref routes);
            }
        }

        private static void Stop(ref PlayableRuntime runtime,ref UnityHostRouteService routes)
        {
            if(runtime==null)return;
            var stopped=runtime;
            runtime=null;
            stopped.RequestStop();
            routes?.Dispose();
            routes=null;
            stopped.Dispose();
            var authority=(PlayableAuthorityTick)typeof(PlayableRuntime)
                .GetField("authorityTick",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(stopped);
            Assert.True(System.Threading.SpinWait.SpinUntil(()=>stopped.IsStopped&&
                authority.Domain.ObservedPathWorkerStopped&&!authority.Domain.Navigation.HasCertifiedHost,5000));
            authority.Domain.Navigation.ReleaseCommittedHostRoot();
            authority.Domain.DestroyOwnedNavigation();
        }
    }
}
