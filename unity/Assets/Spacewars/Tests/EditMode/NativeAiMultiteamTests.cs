using System;
using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Presentation;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;
namespace Spacewars.Tests.EditMode
{
    public sealed class NativeAiMultiteamTests
    {
        private static AiOpponentAssessment Target(int id,double score=1,double eta=10)=>new AiOpponentAssessment{Team=7,TargetId=id,Score=score,ArrivalSeconds=eta};
        private static AiTeamPublication Publication(string owner,int team=3,long tick=10)=>new AiTeamPublication{Owner=owner,Team=team,Tick=tick,Mission=new AiArmyMissionState(),Targets=new[]{Target(90)},RequestedSites=new[]{21,22}};
        [Test] public void BoardStableOrderingKeepsClaimsAndSharedObjectivePrivateToTeam()
        {
            var a=Publication("a");var b=Publication("b");var enemy=Publication("enemy",7);
            a.ExpansionSite=21;a.ExpansionExpires=100;
            var x=AiTeamCoordinator.Resolve(new[]{a,b,enemy},AiProfile.Initial);
            var y=AiTeamCoordinator.Resolve(new[]{enemy,b,a},AiProfile.Initial);
            foreach(var id in x.Keys){CollectionAssert.AreEquivalent(x[id].DeniedSites,y[id].DeniedSites);Assert.AreEqual(x[id].TargetId,y[id].TargetId);}
            Assert.True(x["b"].DeniedSites.Contains(21));Assert.False(x["a"].DeniedSites.Contains(21));Assert.IsEmpty(x["enemy"].DeniedSites);
            Assert.AreEqual(90,x["a"].TargetId);Assert.AreEqual(90,x["b"].TargetId);Assert.Zero(x["enemy"].TargetId);
            var removed=AiTeamCoordinator.Resolve(new[]{b,enemy},AiProfile.Initial);Assert.IsEmpty(removed["b"].DeniedSites,"eliminated owner releases claims");
        }
        [Test] public void ArrivalWaitIsBoundedByDurableMissionClockAndSupportKeepsReserveReason()
        {
            var a=Publication("a",tick:100);var b=Publication("b",tick:100);a.HomeThreatened=true;a.ThreatTargets=new[]{90};
            a.Mission=new AiArmyMissionState{ArmyId=1,TargetKind=PlayableRouteTargetKind.VisibleEnemy,TargetId=90,StartedTick=90,ProgressTick=100};
            a.Targets=new[]{Target(90,eta:100)};b.Targets=new[]{Target(90,eta:1)};
            var assignment=AiTeamCoordinator.Resolve(new[]{a,b},AiProfile.Initial)["b"];
            Assert.True(assignment.Helping);Assert.AreEqual(90+450,assignment.WaitUntilTick);
            a.Tick=b.Tick=541;a.Mission.ProgressTick=541;
            assignment=AiTeamCoordinator.Resolve(new[]{a,b},AiProfile.Initial)["b"];Assert.Zero(assignment.WaitUntilTick);StringAssert.Contains("fallback",assignment.Reason);
        }
        [Test] public void HelpSelectsTheObservedAttackerAndDoesNotCallUnrelatedPressureHelp()
        {
            var a=Publication("a");var b=Publication("b");a.HomeThreatened=true;a.ThreatTargets=new[]{91};
            a.Targets=b.Targets=new[]{Target(90,score:1),Target(91,score:0)};
            var board=AiTeamCoordinator.Resolve(new[]{a,b},AiProfile.Initial);Assert.AreEqual(91,board["b"].TargetId);Assert.True(board["b"].Helping);
            b.Targets=new[]{Target(90,score:1)};board=AiTeamCoordinator.Resolve(new[]{a,b},AiProfile.Initial);Assert.AreEqual(90,board["b"].TargetId);Assert.False(board["b"].Helping);
            a.Targets=new[]{Target(91)};board=AiTeamCoordinator.Resolve(new[]{a,b},AiProfile.Initial);Assert.Zero(board["b"].TargetId);StringAssert.Contains("unreachable",board["b"].Reason);
        }
        [TestCase(true)]
        [TestCase(false)]
        public void VictoryBoardUsesOneRollAndCoordinatesACommonCenterOrIndependentDirections(bool commonCenter)
        {
            var a=Publication("a",tick:100);
            var b=Publication("b",tick:100);
            var outsider=Publication("outsider",team:7,tick:100);
            AiVictoryEpisode Episode(int target,double eta,double force)=>new AiVictoryEpisode{
                Team=7,Target=target,Kind=PlayableRouteTargetKind.VisibleEnemy,Since=20,Roll=123,Attempt=95,Ready=100,
                Bids=new[]{new AiVictoryBid{Team=7,Target=target,Kind=PlayableRouteTargetKind.VisibleEnemy,Tick=100,
                    Force=force,AntiAir=26,Eta=eta,Contacts=new[]{(91,50d,true)}}}};
            double force=commonCenter?80:125;
            a.MinimumVictoryForce=b.MinimumVictoryForce=100;
            a.Victory=Episode(90,7,force);
            b.Victory=Episode(commonCenter?90:92,2,force);
            if(!commonCenter)
                foreach(var p in new[]{a,b})p.Victory.Bids[0].AntiAir=50;

            var board=AiTeamCoordinator.Resolve(new[]{b,outsider,a},AiProfile.Initial);
            Assert.AreEqual(90,board["a"].Victory.Target);
            Assert.AreEqual(commonCenter?90:92,board["b"].Victory.Target);
            Assert.AreEqual(310,board["a"].Victory.Arrival);
            Assert.AreEqual(310,board["b"].Victory.Arrival);
            Assert.AreEqual(123,board["a"].VictoryDraws[7].Roll);
            Assert.AreEqual(123,board["b"].VictoryDraws[7].Roll);
            Assert.IsNull(board["outsider"].Victory);
            Assert.AreEqual(commonCenter?1:0,board["a"].Victory.Partners.Length);

            if(commonCenter)
            {
                b.Victory.Bids[0].AntiAir=0;
                Assert.IsNull(AiTeamCoordinator.Resolve(new[]{a,b},AiProfile.Initial)["a"].Victory);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LocalAssaultCountsDefendersThatCanReachTheHeadquarters(bool packaged)
        {
            var p = PlayableProfile.Default;
            var ai = AiProfile.Initial;
            if (packaged)
            {
                var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid()+".json");
                var store = new NativeBalanceStore(p,path,authoring:false,startOnRelease:true);
                Assert.True(store.HasActive,store.ReleaseProblem);
                p=store.Active;
                ai=store.ActiveAiProfile;
                TestContext.WriteLine($"Local assault profile {p.ProfileId}@{p.Revision} AI {ai.Id}@{ai.Revision}");
            }
            var center = new NavPoint(10, 0);
            var own = Enumerable.Range(1, 6).Select(id => new PlayableEntitySnapshot(id,
                PlayableOwner.Player, PlayableEntityKind.Tank, new NavPoint(id<=3 ? -10 : 30, id * .1),
                p.TankHealth, false, 0, 0, 0)).ToArray();
            var defenders = Enumerable.Range(20, 6).Select(id => new PlayableEntitySnapshot(id,
                id < 23 ? PlayableOwner.Enemy : PlayableOwner.Third, PlayableEntityKind.Tank,
                id < 23 ? center : new NavPoint(95, 0), p.TankHealth, false, 0, 0, 0));
            var hq = new PlayableBuildingSnapshot(50, PlayableOwner.Enemy, PlayableBuildingKind.Headquarters,
                center, p.HeadquartersHealth, 1, 0, 0, default);
            var routes = own.Select(u => new PlayableRouteProof(u.Id, u.Owner, 71, 300, 1,
                u.Position, p.TankCollisionRadius, PlayableRouteTargetKind.VisibleEnemy, hq.Id,
                center, center, new[] { center })).ToArray();
            var participants = new[] { new OfflineParticipant("ai-0",1,1,OfflineControl.Ai),
                new OfflineParticipant("enemy",2,2,OfflineControl.Ai), new OfflineParticipant("ally-of-enemy",3,2,OfflineControl.Ai) };
            var vision = new PlayableVision(1, 200, 200, 1, 1);
            vision.Refresh(new[] { new VisionSource(center, 100) }, Array.Empty<KnownBuilding>());
            var snapshot = new PlayableSnapshot(p.ProfileId,p.Revision,71,7,300,300,
                RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,1000,null,own.Concat(defenders).ToArray(),
                new[] { hq },Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                routeProofs:routes,vision:vision.Snapshot(),ownerId:"ai-0",team:1,participants:participants);
            var o = PlayableAiObservation.From(snapshot);
            var memory = new AiKnowledgeState(o.OwnerId,71,300,Array.Empty<AiKnownContact>(),Array.Empty<AiVisitedArea>());
            var bid = AiVictoryBid.Assess(o,p,ai,memory,own,-1,null).Single();
            CollectionAssert.AreEqual(new[] {20,21,22}, bid.Contacts.Select(c=>c.Id));
            Assert.AreEqual(1, bid.LocalAdvantage(ai, 0));
            var episode = new AiVictoryEpisode { Team=2, Since=0, Roll=uint.MaxValue, Attempt=800 };
            Assert.AreSame(bid, episode.Review(o,p,ai,AiPersonality.Defensive,new[] {bid},null,true,true));
            Assert.AreEqual(o.Tick, episode.Departure);
            var alternate = new AiVictoryBid { Team=2, Target=51, Kind=bid.Kind, KnownHeadquarters=true,
                Force=bid.Force, Contacts=Array.Empty<(int,double,bool)>() };
            bid.Force -= AiVictoryBid.TankForce(p,ai);
            Assert.AreSame(bid, episode.Review(o,p,ai,AiPersonality.Defensive,new[] {alternate,bid},null,true,true));
            var hesitant = new AiVictoryEpisode { Team=2, Since=0, Roll=uint.MaxValue, Attempt=800 };
            Assert.IsNull(hesitant.Review(o,p,ai,AiPersonality.Defensive,new[] {bid},null,false,true));
            Assert.False(hesitant.WaitingToDepart(null,o.Tick));
            foreach (var difficulty in new[] { AiDifficulty.Recruit, AiDifficulty.Veteran, AiDifficulty.Expert })
            {
                var cautious = new AiVictoryEpisode { Team=2, Since=0, Roll=(long)(uint.MaxValue*.8), Attempt=800 };
                var choice = cautious.Review(PlayableAiObservation.From(snapshot,difficulty),p,ai,AiPersonality.Defensive,
                    new[] {bid},null,false,true);
                Assert.AreEqual(difficulty != AiDifficulty.Recruit, choice != null);
            }
        }

        [TestCase(false, PlayableRouteTargetKind.VisibleEnemy)]
        [TestCase(true, PlayableRouteTargetKind.PublicObjective)]
        public void DepartedArmyReassessesTheSameTeamAfterDefenseOrCenterLoss(bool eligible,
            PlayableRouteTargetKind resumedKind)
        {
            var episode = new AiVictoryEpisode
            {
                Team = 2, Target = 90, Kind = PlayableRouteTargetKind.VisibleEnemy,
                Since = 20, Roll = 123, Attempt = 95, Ready = 200, Departure = 200
            };
            var profile = PlayableProfile.Default;
            var ai = AiProfile.Initial;
            var next = new AiVictoryBid
            {
                Team = 2, Target = 92, Kind = resumedKind, Tick = 350,
                Force = 1000, Contacts = Array.Empty<(int, double, bool)>()
            };
            var pauseBids = eligible ? Array.Empty<AiVictoryBid>() : new[] { next };
            Assert.IsNull(episode.Review(Combat(tick: 300), profile, ai, AiPersonality.Aggressive,
                pauseBids, null, false, eligible));
            Assert.IsEmpty(episode.Bids);
            Assert.IsFalse(episode.WaitingToDepart(null, 300));

            using var stream = new System.IO.MemoryStream();
            using var writer = new System.IO.BinaryWriter(stream);
            episode.Write(writer);
            writer.Flush();
            stream.Position = 0;
            using var reader = new System.IO.BinaryReader(stream);
            var restored = new AiVictoryEpisode();
            restored.Read(reader, 300);
            Assert.IsTrue(restored.Pursuing);
            Assert.AreEqual(123, restored.Roll);
            Assert.AreEqual(200, restored.Ready);

            next.Fortifications = 1000;
            Assert.IsNull(restored.Review(Combat(tick: 350), profile, ai, AiPersonality.Aggressive,
                new[] { next }, null, false, true));
            next.Fortifications = 0;
            Assert.AreSame(next, restored.Review(Combat(tick: 351), profile, ai, AiPersonality.Aggressive,
                new[] { next }, null, false, true));
            Assert.AreEqual(92, restored.Target);
            Assert.AreEqual(resumedKind, restored.Kind);
            Assert.AreEqual(351, restored.Departure);
            Assert.AreEqual(123, restored.Roll);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HawkAssaultChecksTheScoutsGroundApproach(bool exposed)
        {
            var p=PlayableProfile.Default;
            var ai=AiProfile.Initial;
            var destination=new NavPoint(30,0);
            var units=Enumerable.Range(1,3).Select(id=>new PlayableEntitySnapshot(id,PlayableOwner.Player,
                PlayableEntityKind.Hawk,new NavPoint(0,id),(int)p.HawkHealth,false,0,0,0)).ToList();
            var scout=new PlayableEntitySnapshot(4,PlayableOwner.Player,PlayableEntityKind.Explorer,
                default,p.ExplorerHealth,false,0,0,0);
            units.Add(scout);
            if(exposed)units.Add(new PlayableEntitySnapshot(5,PlayableOwner.Enemy,PlayableEntityKind.Tank,
                new NavPoint(15,0),p.TankHealth,false,0,0,0));
            var vision=new PlayableVision(1,100,100,1,1);
            vision.Refresh(new[]{new VisionSource(new NavPoint(15,0),30)},Array.Empty<KnownBuilding>());
            var route=new PlayableRouteProof(scout.Id,scout.Owner,71,100,1,scout.Position,
                PlayableUnitRules.Radius(p,scout.Kind),PlayableRouteTargetKind.PublicObjective,99,
                destination,destination,new[]{destination});
            var o=PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,71,7,100,100,
                RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,1000,null,units.ToArray(),
                Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),
                new PlayableRuntimeMetrics(0,0,0,0,0),null,vision:vision.Snapshot(),routeProofs:new[]{route},
                publicScoutObjectives:new[]{new PlayablePublicScoutObjective(99,destination,
                    PlayablePublicScoutObjectiveRole.PossibleEnemyStart,true)}));
            Assert.AreEqual(1,o.RouteProofs.Count,"The scout has an owner-visible ground approach.");
            var registry=new AiArmyRegistry(o.OwnerId,71,ai,AiDifficulty.Fighter);
            Assert.True(registry.TryCreate(o,AiArmyRole.Scout,AiScoutPlanner.Policy,new[]{scout.Id},out var survey));
            var planner=new AiArmyPlanner(o.OwnerId,71);
            planner.Rebind(p);
            var bid=new AiVictoryBid{Kind=PlayableRouteTargetKind.PublicObjective,Target=99,Destination=destination,
                Recipients=new[]{1,2,3}};
            var action=planner.ProposeVictory(o,ai,registry,bid);
            Assert.NotNull(action);
            CollectionAssert.IsSubsetOf(bid.Recipients,action.EntityIds);
            Assert.AreEqual(!exposed,action.EntityIds.Contains(scout.Id));
            Assert.AreEqual(survey,registry.ArmyFor(scout.Id),"An unselected proposal preserves the scout assignment.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void VictorySearchRequiresObservedCenterAndKeepsApproachWhileTargetBecomesVisible(bool remembered)
        {
            var p = PlayableProfile.Default;
            var ai = AiProfile.Initial;
            const int siteId = 2, centerId = 90;
            var center = new NavPoint(26, 0);
            var approach = new NavPoint(20, 0);
            var site = new TerritorySite(siteId, PlayableBuildingKind.Headquarters, center, Array.Empty<TerritorySlot>());
            var objective = new PlayablePublicScoutObjective(siteId, approach, PlayablePublicScoutObjectiveRole.PossibleEnemyStart, true);
            var area = new AiIntelEnvelope(siteId, new[] { new VisionSource(center, 4) });
            var roster = new[] { new OfflineParticipant("ai-0", 1, 1, OfflineControl.Ai),
                new OfflineParticipant("other", 2, 2, OfflineControl.Ai) };

            PlayableAiObservation Observe(long tick, bool revealed = false, bool empty = false, bool moving = false)
            {
                var units = Enumerable.Range(1, 8).Select(id =>
                    new PlayableEntitySnapshot(id, PlayableOwner.Player, id<=6?PlayableEntityKind.Tank:PlayableEntityKind.Explorer, new NavPoint(0, id),
                        id<=6?p.TankHealth:p.ExplorerHealth, moving, 0, 0, 0, moving?
                            new PlayableTacticalOrderSnapshot(id, PlayableOwner.Player, 71, 100, 100,
                                PlayableTacticalOrderKind.AttackMove, approach, 0):null)).ToArray();
                var vision = new PlayableVision(1, 100, 100, 1, 1);
                vision.Refresh(new[] { new VisionSource(default, 15),
                    new VisionSource(revealed ? center : default, revealed ? 5 : 1) }, Array.Empty<KnownBuilding>());
                var routes = revealed ? Array.Empty<PlayableRouteProof>() : units.Select(u =>
                    new PlayableRouteProof(u.Id, u.Owner, 71, tick, 1, u.Position, PlayableUnitRules.Radius(p,u.Kind),
                        PlayableRouteTargetKind.PublicObjective, siteId, approach, approach, new[] { approach })).ToArray();
                var buildings = revealed&&!empty ? new[] { new PlayableBuildingSnapshot(centerId, PlayableOwner.Enemy,
                    PlayableBuildingKind.Headquarters, center, p.HeadquartersHealth, 1, 0, 0, default, siteId:siteId) }
                    : Array.Empty<PlayableBuildingSnapshot>();
                var sites = revealed ? new[] { new TerritorySiteSnapshot(site, null,
                    empty?(PlayableOwner?)null:PlayableOwner.Enemy, 1, false, empty?0:centerId, !empty) }
                    : Array.Empty<TerritorySiteSnapshot>();
                return PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId, p.Revision, 71, 7,
                    tick, tick, RuntimeStatus.Running, false, PlayableMatchOutcome.Playing, 1000, null,
                    units, buildings, Array.Empty<PlayableProjectileSnapshot>(), new PlayableRuntimeMetrics(0,0,0,0,0),
                    null, sites:sites, vision:vision.Snapshot(), publicScoutObjectives:new[] { objective }, routeProofs:routes,
                    ownerId:"ai-0", team:1, participants:roster, activeProfile:p, intelEnvelopes:new[] { area }));
            }
            var o = Observe(120);
            var memory = new AiKnowledgeState(o.OwnerId, o.Generation, o.Tick, remembered?
                new[] { new AiKnownContact(centerId, PlayableOwner.Enemy, true, (int)PlayableBuildingKind.Headquarters,
                    center, p.HeadquartersHealth, 90, 0.9, false) }:Array.Empty<AiKnownContact>(), Array.Empty<AiVisitedArea>());
            var planner = new AiArmyPlanner(o.OwnerId, o.Generation) { Knowledge = memory };
            var flank = new AiArmyPlanner(o.OwnerId, o.Generation, AiArmyPlanner.FlankPolicy);
            var registry = new AiArmyRegistry(o.OwnerId, o.Generation, ai, AiDifficulty.Fighter);
            Assert.True(registry.TryCreate(o,AiArmyRole.Scout,AiScoutPlanner.Policy,new[]{7},out var survey));
            Assert.True(registry.UpdateMission(survey,AiScoutPlanner.Policy,AiArmyPhase.Staging,o.Tick,AiRelayObjectives.Claim(9)));
            Assert.True(registry.TryCreate(o,AiArmyRole.Scout,AiScoutPlanner.Policy,new[]{8},out var secondSurvey));
            var bids = planner.VictoryBids(o, p, ai, registry, -1, flank);
            var episode = new AiVictoryEpisode();
            Assert.IsNull(episode.Review(o, p, ai, AiPersonality.Aggressive, bids, null, false, true));
            if(!remembered)
            {
                Assert.IsEmpty(bids);
                Assert.AreEqual(-1, episode.Team);
                return;
            }
            Assert.AreEqual(2, episode.Team);
            var latest = Observe(1000);
            var ready = planner.VictoryBids(latest, p, ai, registry, 2, flank);
            var bid = episode.Review(latest, p, ai, AiPersonality.Aggressive, ready, null, false, true);
            Assert.NotNull(bid);
            Assert.True(bid.RememberedCenter);
            Assert.AreEqual(120, episode.Since);
            var action = planner.ProposeVictory(latest, ai, registry, bid);
            Assert.NotNull(action);
            Assert.AreEqual(PlayableCommandKind.AttackMove, action.Kind);
            Assert.AreEqual(0, action.TargetId);
            Assert.AreEqual(siteId, action.SiteId);
            CollectionAssert.IsSubsetOf(new[]{7,8},action.EntityIds);
            Assert.AreEqual(survey,registry.ArmyFor(7));
            Assert.AreEqual(secondSurvey,registry.ArmyFor(8));
            planner.CommitVictory(latest, action, registry, bid, episode);
            Assert.AreEqual(planner.Capture().ArmyId,registry.ArmyFor(7));
            Assert.AreEqual(planner.Capture().ArmyId,registry.ArmyFor(8));
            planner.ObserveReceipt(new PlayableAiTraceRecord(latest.Identity, action.ActionId, 1000, 1, 1000,
                PlayableAiDeliveryStatus.Applied, PlayableCommandStatus.Applied, "Installed", latest.OwnerId,
                action.SourceIdentity, new AiReceiptIdentity(71, latest.OwnerId, 1, 1), AiArmyPlanner.Policy,
                PlayableCommandKind.AttackMove));

            var revealed = Observe(1010, revealed:true, moving:true);
            Assert.IsNull(planner.ProposeVictoryRecall(revealed, ai, registry, Array.Empty<AiVictoryBid>()));
            var adverse = new AiVictoryBid { Team=2, Target=centerId, Kind=PlayableRouteTargetKind.VisibleEnemy,
                Force=1, Contacts=Array.Empty<(int Id, double Force, bool Air)>() };
            Assert.AreEqual(PlayableCommandKind.Stop, planner.ProposeVictoryRecall(revealed, ai, registry, new[] { adverse }).Kind);
            var empty = Observe(1011, revealed:true, empty:true, moving:true);
            Assert.AreEqual(PlayableCommandKind.Stop, planner.ProposeVictoryRecall(empty, ai, registry, Array.Empty<AiVictoryBid>()).Kind);
        }

        [TestCase("1,2")][TestCase("1,2,3")][TestCase("1,2,3,4")][TestCase("1,1,2,2")]
        [TestCase("1,1,2,2,3,3")][TestCase("1,2,2,3,3,3")][TestCase("1,2,3,4,5,6,7,8")]
        public void AuthoredModeMatrixUsesRealHostAndOwnerLocalCommands(string teams)
        {
            var map=new AiTestMap();var p=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            var roster=teams.Split(',').Select((team,i)=>new OfflineParticipant("ai-"+i,i+1,int.Parse(team),OfflineControl.Ai)).ToArray();
            var c=map.Configuration(p,7108,roster);var a=new PlayableAuthorityTick(c,71);
            using(var routes=new UnityHostRouteService())
            {
                for(int tick=0;tick<120;tick++)Step(a,routes);
                Assert.AreEqual(roster.Length,a.CaptureDiagnosticCheckpoints().Length);
                foreach(var owner in roster)
                {
                    var view=a.ParticipantView(owner.Id);Assert.IsNull(view.Failure);Assert.AreEqual(0,view.Metrics.Errors);
                    Assert.AreEqual(owner.Team,view.Team);Assert.Greater(view.Buildings.Count(b=>b.Owner==view.Owner),0);
                    var checkpoint=a.CaptureDiagnosticCheckpoints().Single(x=>x.OwnerId==owner.Id);
                    Assert.Greater(checkpoint.DecisionTick,0);Assert.True(checkpoint.Records.Any(x=>x.Status==PlayableAiDeliveryStatus.Applied),"every AI executes ordinary owner-local commands");
                }
                var bytes=a.CaptureBytes();var restored=PlayableAuthorityTick.RestoreBytes(bytes,c);CollectionAssert.AreEqual(bytes,restored.CaptureBytes());
                var before=a.Tick;Assert.True(a.TryAdvance(true));Assert.AreEqual(before,a.Tick);Assert.True(restored.TryAdvance(true));
                Step(a,routes);using(var other=new UnityHostRouteService()){Step(restored,other);}
                CollectionAssert.AreEqual(a.CaptureBytes(),restored.CaptureBytes(),"phase board reconstructed from durable owner state");
                TestContext.WriteLine("M5 mode="+teams+" ticks="+a.Tick+" owners="+roster.Length);
            }
        }
        private static PlayableAiObservation Combat(bool human=false,int count=5,bool battle=false,long tick=10)
        {
            var p=PlayableProfile.Default;var near=new NavPoint(6,0);var far=new NavPoint(35,0);
            var own=Enumerable.Range(1,count).Select(i=>new PlayableEntitySnapshot(i,PlayableOwner.Player,PlayableEntityKind.Tank,new NavPoint(0,i*.1),p.TankHealth,false,0,0,0)).ToArray();
            var units=own.Concat(new[]{new PlayableEntitySnapshot(201,PlayableOwner.Enemy,PlayableEntityKind.Tank,near,p.TankHealth,false,battle?101:0,0,0),new PlayableEntitySnapshot(101,PlayableOwner.Third,PlayableEntityKind.Tank,far,p.TankHealth,false,0,0,0)}).ToArray();
            var vision=new PlayableVision(1,100,100,1,1);vision.Refresh(new[]{new VisionSource(new NavPoint(0,0),100)},Array.Empty<KnownBuilding>());
            var buildings=new[]{new PlayableBuildingSnapshot(50,PlayableOwner.Player,PlayableBuildingKind.Headquarters,new NavPoint(-2,0),p.HeadquartersHealth,1,0,0,default),new PlayableBuildingSnapshot(51,PlayableOwner.Player,PlayableBuildingKind.Factory,new NavPoint(-3,0),100,1,0,0,default),new PlayableBuildingSnapshot(52,PlayableOwner.Player,PlayableBuildingKind.Refinery,new NavPoint(-4,0),100,1,0,0,default)};
            var proofs=own.SelectMany(u=>new[]{new PlayableRouteProof(u.Id,u.Owner,71,tick,1,u.Position,p.TankCollisionRadius,PlayableRouteTargetKind.VisibleEnemy,201,near,near,new[]{u.Position,near}),new PlayableRouteProof(u.Id,u.Owner,71,tick,1,u.Position,p.TankCollisionRadius,PlayableRouteTargetKind.VisibleEnemy,101,far,far,new[]{u.Position,far})}).ToArray();
            var participants=new[]{new OfflineParticipant("ai-0",1,1,OfflineControl.Ai),new OfflineParticipant("other",2,2,human?OfflineControl.Human:OfflineControl.Ai),new OfflineParticipant("third",3,3,OfflineControl.Ai)};
            return PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,71,7,tick,tick,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,1000,null,units,buildings,Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,vision:vision.Snapshot(),routeProofs:proofs,ownerId:"ai-0",team:1,participants:participants));
        }
        [Test] public void OpponentsRemainSeparateControlKindIsIgnoredAndObservedWarCreatesOpportunity()
        {
            var p=PlayableProfile.Default;var ai=AiProfile.Initial;var a=AiOpponentSelector.Assess(Combat(),p,ai);var b=AiOpponentSelector.Assess(Combat(human:true),p,ai);
            Assert.AreEqual(2,a.Select(x=>x.Team).Distinct().Count());Assert.AreEqual(201,a[0].TargetId,"observed proximity outranks low target ID");
            CollectionAssert.AreEqual(a.Select(x=>x.Score),b.Select(x=>x.Score));
            var war=AiOpponentSelector.Assess(Combat(battle:true),p,ai);Assert.AreEqual(1,war.Single(x=>x.Team==2).Opportunity);Assert.AreEqual(0,war.Single(x=>x.Team==3).Opportunity);
            var active=AiOpponentSelector.Assess(Combat(),p,ai,101);Assert.AreEqual(1,active.Single(x=>x.Team==2).NewFrontCost);Assert.Zero(active.Single(x=>x.Team==3).NewFrontCost);
        }
        [Test] public void ActualMissionChoosesOpponentAndAlliedHelpPreservesOwnerBodiesAndCap()
        {
            var o=Combat();var ai=AiProfile.Initial;var p=PlayableProfile.Default;
            var opening=PlayableAiOpeningComposition.Initialize(7,"ai-0",forcedOpening:PlayableAiOpening.Safe,aiProfile:ai);
            var planner=new AiArmyPlanner("ai-0",71);var registry=new AiArmyRegistry("ai-0",71,ai,AiDifficulty.Fighter);
            var action=planner.Propose(o,opening,p,ai,registry);Assert.NotNull(action);Assert.AreEqual(201,action.TargetId);
            planner.TeamAssignment=new AiTeamAssignment{TargetId=201,Helping=true};
            action=planner.Propose(o,opening,p,ai,registry);Assert.NotNull(action);Assert.AreEqual(4,action.EntityIds.Count);planner.Commit(o,action,registry);
            Assert.AreEqual(1,registry.Capture().Armies.Count(a=>a.Major));Assert.AreEqual(1,o.Entities.Count(u=>u.Owner==o.Owner&&registry.ArmyFor(u.Id)==0));
            var small=new AiArmyPlanner("ai-0",71){TeamAssignment=new AiTeamAssignment{TargetId=201,Helping=true}};
            Assert.IsNull(small.Propose(Combat(count:3),opening,p,ai,new AiArmyRegistry("ai-0",71,ai,AiDifficulty.Fighter)),"help must not consume home reserve or fragment a major army");
        }
        [Test] public void ActualThreeTeamCombatPublishesAlliedObjectivesAndEliminatesOwnersBeforeTeamVictory()
        {
            var map=new AiTestMap();var p=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            var roster=new[]{new OfflineParticipant("ai-0",1,1,OfflineControl.Ai),new OfflineParticipant("ai-1",2,1,OfflineControl.Ai),new OfflineParticipant("human-2",3,2,OfflineControl.Human),new OfflineParticipant("human-3",4,3,OfflineControl.Human)};
            int seed=Enumerable.Range(1,10000).First(n=>Enumerable.Range(0,2).All(i=>PlayableAiOpeningComposition.Initialize(n,"ai-"+i,aiProfile:AiProfile.Initial).Opening==PlayableAiOpening.BlindRush));
            var basis=map.Configuration(p,seed,roster);var costs=new double[8,8];for(int i=0;i<8;i++)for(int j=0;j<8;j++)costs[i,j]=basis.RouteCost(i,j);
            // The selected rush can field a mixed first wave. Supply combat
            // Explorers as well as the separate scout within this short fixture.
            var units=Enumerable.Range(0,2).SelectMany(owner=>Enumerable.Range(0,5).Select(i=>
                    new OfflineScenarioUnit(owner+1,i<3?PlayableEntityKind.Tank:PlayableEntityKind.Explorer,new NavPoint(-4-i*2,owner==0?-2:2))))
                .Concat(new[]{new OfflineScenarioUnit(3,PlayableEntityKind.Tank,new NavPoint(7,0)),new OfflineScenarioUnit(4,PlayableEntityKind.Tank,new NavPoint(7,8))}).ToArray();
            var buildings=Enumerable.Range(0,2).SelectMany(i=>new[]{PlayableBuildingKind.Factory,PlayableBuildingKind.Refinery}.Select((kind,slot)=>new OfflineScenarioBuilding(i+1,kind,i+1,slot+1,basis.Sites[i].Slots[slot].Position,basis.Sites[i].Slots[slot].Heading))).ToArray();
            var c=new OfflineMatchConfiguration(p,basis.SourceIdentity,basis.MapIdentity,basis.RouteProvenance,seed,roster,basis.Starts.ToArray(),basis.Sites.ToArray(),basis.Obstacles.ToArray(),costs,scenario:units,terrain:map.Id,scenarioBuildings:buildings);
            var a=new PlayableAuthorityTick(c,71);
            using(var host=new UnityHostRouteService())
            {
                // Checkpoint while the actual allied mission/commands are live, then
                // replay the unchanged 150-tick scenario through the same host path.
                for(int tick=0;tick<75;tick++)Step(a,host);
                var mid=a.CaptureBytes();var fork=PlayableAuthorityTick.RestoreBytes(mid,c);CollectionAssert.AreEqual(mid,fork.CaptureBytes());
                using(var restoredHost=new UnityHostRouteService())
                {
                    for(int tick=75;tick<150;tick++){Step(a,host);Step(fork,restoredHost);CollectionAssert.AreEqual(a.CaptureBytes(),fork.CaptureBytes(),"live team board/owner state replay at tick "+a.Tick);}
                }
                fork.Stop();
                foreach(var owner in roster.Take(2))
                {
                    var check=a.CaptureDiagnosticCheckpoints().Single(x=>x.OwnerId==owner.Id);
                    Assert.True(check.Records.Any(x=>x.Policy==AiArmyPlanner.Policy&&x.Status==PlayableAiDeliveryStatus.Applied),owner.Id+" must attack through the real authority/route path");
                    TestContext.WriteLine(owner.Id+" "+string.Join(" | ",check.Records.Where(x=>x.Policy==AiArmyPlanner.Policy&&x.Status==PlayableAiDeliveryStatus.Scheduled).Select(x=>x.Message)));
                }
                // Diagnostic terminal trigger tests authority elimination, not natural AI strength.
                var domain=typeof(PlayableAuthorityTick).GetField("domain",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(a);
                var damage=domain.GetType().GetMethod("Damage",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                void Eliminate(string id){var v=a.ParticipantView(id);foreach(var center in v.Buildings.Where(b=>b.Owner==v.Owner&&(b.Kind==PlayableBuildingKind.Headquarters||b.Kind==PlayableBuildingKind.Outpost)))damage.Invoke(domain,new object[]{center.Id,10000});Step(a,host);}
                Eliminate("ai-0");Assert.IsNull(a.WinnerTeam);var stopped=a.CaptureDiagnosticCheckpoints().Single(x=>x.OwnerId=="ai-0");Assert.Zero(stopped.PendingActionId);
                Eliminate("human-2");Assert.IsNull(a.WinnerTeam,"third team remains alive");Eliminate("human-3");Assert.AreEqual(1,a.WinnerTeam);
                var bytes=a.CaptureBytes();var restored=PlayableAuthorityTick.RestoreBytes(bytes,c);Assert.AreEqual(1,restored.WinnerTeam);CollectionAssert.AreEqual(bytes,restored.CaptureBytes());a.Stop();restored.Stop();
            }
        }
        private static void Step(PlayableAuthorityTick a,UnityHostRouteService routes)
        {for(int retries=0;!a.TryAdvance();retries++){Assert.Less(retries,4096);routes.Service(a,64);}}
    }
}
