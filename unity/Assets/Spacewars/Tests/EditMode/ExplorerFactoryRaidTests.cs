using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Tests.EditMode
{
    public sealed class ExplorerFactoryRaidTests
    {
        [TestCase(PlayableBuildingKind.Factory,false)]
        [TestCase(PlayableBuildingKind.Factory,true)]
        [TestCase(PlayableBuildingKind.Refinery,false)]
        public void ScoutAheadOfMarchingTankRespondsToFactoryCover(PlayableBuildingKind kind,bool covered)
        {
            var p=PlayableProfile.Default;
            var ai=AiProfile.Initial;
            var owner=PlayableOwner.Player;
            var firing=new PlayableQueuedOrderSnapshot(1,1,1,1,PlayableCommandKind.Attack,null,10,aiActionId:1,commandSlotId:AiExplorerRaid.RaidSlot);
            var scout=new PlayableEntitySnapshot(1,owner,PlayableEntityKind.Explorer,default,100,true,0,0,0,
                new PlayableTacticalOrderSnapshot(1,owner,71,1,29,covered?PlayableTacticalOrderKind.Attack:PlayableTacticalOrderKind.AttackMove,new NavPoint(20,0),covered?10:0),
                queue:covered?new PlayableUnitQueueSnapshot(firing,null,Array.Empty<PlayableQueuedOrderSnapshot>(),default):null);
            var tank=new PlayableEntitySnapshot(2,owner,PlayableEntityKind.Tank,new NavPoint(-17,0),100,true,0,0,0,
                new PlayableTacticalOrderSnapshot(2,owner,71,1,29,PlayableTacticalOrderKind.AttackMove,new NavPoint(20,0),0));
            var factory=new PlayableBuildingSnapshot(10,PlayableOwner.Enemy,kind,new NavPoint(6,0),100,1,0,0,default);
            var home=new PlayableBuildingSnapshot(11,owner,PlayableBuildingKind.Headquarters,new NavPoint(-23,0),100,1,0,0,default);
            var goal=new NavPoint(-19,0);
            var route=new PlayableRouteProof(1,owner,71,30,1,scout.Position,p.ExplorerCollisionRadius,
                PlayableRouteTargetKind.FriendlyAnchor,home.Id,home.Position,goal,new[]{goal});
            var vision=new PlayableVision(0,32,32,1,1);
            vision.Refresh(new[]{new VisionSource(scout.Position,p.ExplorerVision)},Array.Empty<KnownBuilding>());
            var enemy=new PlayableEntitySnapshot(3,PlayableOwner.Enemy,PlayableEntityKind.Tank,new NavPoint(8,1),100,true,0,0,0);
            var view=PlayableAiObservation.From(new PlayableSnapshot("p",1,71,7,30,30,RuntimeStatus.Running,false,
                PlayableMatchOutcome.Playing,0,new NavGeometry(32,Array.Empty<NavObstacle>(),1),covered?new[]{scout,tank,enemy}:new[]{scout,tank},
                new[]{factory,home},Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                vision:vision.Snapshot(),routeProofs:new[]{route}));
            var registry=new AiArmyRegistry(view.OwnerId,71,ai,view.Difficulty);
            Assert.True(registry.TryCreate(view,AiArmyRole.Attack,AiArmyPlanner.Policy,new[]{1,2},out var army,requiredMinimum:1));
            Assert.True(registry.UpdateMission(army,AiArmyPlanner.Policy,AiArmyPhase.Advancing,30,"assault"));
            var knowledge=new AiKnowledgeState(view.OwnerId,71,30,Array.Empty<AiKnownContact>(),Array.Empty<AiVisitedArea>());
            var action=AiExplorerRaid.Plan(view,p,ai,knowledge,registry);
            Assert.NotNull(action);
            Assert.AreEqual(covered?PlayableCommandKind.Move:PlayableCommandKind.Attack,action.Kind);
            Assert.AreEqual(covered?AiExplorerRaid.EscapeSlot:AiExplorerRaid.RaidSlot,action.SlotId);
            Assert.AreEqual(covered?home.Id:factory.Id,covered?action.ParentId:action.TargetId);
            CollectionAssert.AreEqual(new[]{scout.Id},action.EntityIds);
            Assert.AreEqual(army,registry.ArmyFor(scout.Id));
            Assert.AreEqual(army,registry.ArmyFor(tank.Id));
        }

        [Test,Timeout(90000)]
        public void LoneScoutDamagesRefineryThenEscapesIncomingTank()
        {
            var balance=new NativeBalanceStore(PlayableProfile.ThreeCrossingsDefault,
                Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"balance.json"),authoring:false,startOnRelease:true);
            Assert.True(balance.HasActive,balance.Problem);
            var p=PlayableProfile.Create(balance.Active.CopyData());
            var ai=balance.ActiveAiProfile;
            var starts=new[]{new OfflineStart("west",1,new NavPoint(-24,0),default,pin:1),
                new OfflineStart("east",2,new NavPoint(24,12),new NavPoint(24,20),pin:2)};
            var plant=new NavPoint(7,0);
            var config=new OfflineMatchConfiguration(p,"scout-raid","factory-at-front","UnityHostRouteService",1808611500,
                new[]{new OfflineParticipant("player-1",1,1,OfflineControl.Ai),new OfflineParticipant("enemy-1",2,2,OfflineControl.Human)},
                starts,new[]{new TerritorySite(1,PlayableBuildingKind.Headquarters,starts[0].Position,Array.Empty<TerritorySlot>()),
                    new TerritorySite(2,PlayableBuildingKind.Headquarters,starts[1].Position,new[]{new TerritorySlot(1,plant,0)})},
                Array.Empty<NavObstacle>(),new double[,]{{0,100},{100,0}},
                scenario:new[]{new OfflineScenarioUnit(2,PlayableEntityKind.Tank,new NavPoint(24,-6))},
                scenarioBuildings:new[]{new OfflineScenarioBuilding(2,PlayableBuildingKind.Refinery,2,1,plant)});
            using var host=new UnityHostRouteService();
            using var game=new PlayableRuntime(config,1,startPaused:true,aiDifficulty:AiDifficulty.Expert,aiProfile:ai);
            var clock=Stopwatch.StartNew();
            while(!game.IsPrepared&&clock.Elapsed.TotalSeconds<35){host.Service(game,p.NavigationRequestsPerFrame);Thread.Sleep(1);}
            Assert.True(game.IsPrepared,game.Latest.Failure);
            var start=game.ParticipantView("player-1");
            var scout=start.Entities.Single(u=>u.Owner==start.Owner&&u.Kind==PlayableEntityKind.Explorer);
            int tank=game.ParticipantView("enemy-1").Entities.Single(u=>u.Kind==PlayableEntityKind.Tank).Id;
            var factory=start.Buildings.Single(b=>b.Kind==PlayableBuildingKind.Refinery);
            var home=start.Buildings.Single(b=>b.Owner==start.Owner&&b.Kind==PlayableBuildingKind.Headquarters);
            long fire=-1,cover=-1,sighted=-1,escape=-1;var hpAtOrder=0;
            var history=new System.Text.StringBuilder();
            long nextSample=0;
            game.RequestPause(false);
            while(clock.Elapsed.TotalSeconds<80&&game.Latest.Tick<1100)
            {
                host.Service(game,p.NavigationRequestsPerFrame);
                var view=game.ParticipantView("player-1");
                Assert.IsNull(view.Failure);
                var unit=view.Entities.SingleOrDefault(u=>u.Id==scout.Id);
                Assert.NotNull(unit,"Scout lost");
                var building=view.Buildings.SingleOrDefault(b=>b.Id==factory.Id);
                if(view.Tick>=nextSample)
                {
                    nextSample=view.Tick+30;
                    var coverUnit=game.ParticipantView("enemy-1").Entities.FirstOrDefault(e=>e.Id==tank);
                    history.AppendLine($"t={view.Tick} scout={unit.Position.X:F1},{unit.Position.Z:F1} hp={unit.Health} order={unit.CurrentOrder?.Kind}:{unit.Queue?.Active?.CommandSlotId} target={unit.TargetId} pending={unit.Queue?.Pending?.Kind} tank={coverUnit?.Position.X:F1},{coverUnit?.Position.Z:F1} tank order={coverUnit?.CurrentOrder?.Kind}/{coverUnit?.NavigationOutcome} visible={view.Entities.Any(e=>e.Id==tank)} refinery={building?.Health}");
                }
                if(fire<0&&unit.Queue?.Active?.CommandSlotId==AiExplorerRaid.RaidSlot&&
                    unit.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack&&unit.CurrentOrder.TargetId==factory.Id)
                {fire=view.Tick;hpAtOrder=building.Health;}
                if(cover<0&&fire>=0&&building!=null&&building.Health<hpAtOrder)
                {
                    cover=view.Tick;
                    Assert.AreEqual(PlayableCommandStatus.Accepted,game.TrySubmit(new PlayableCommand(1,1,"enemy-1",
                        PlayableCommandKind.Move,new[]{tank},new NavPoint(2,-5))).Status);
                }
                if(cover>=0&&sighted<0&&view.Entities.Any(e=>e.Id==tank))sighted=view.Tick;
                if(sighted>=0&&escape<0&&unit.CurrentOrder?.Kind==PlayableTacticalOrderKind.Move&&
                    unit.OrderStamp?.Origin==PlayableOrderOrigin.Ai&&
                    unit.CurrentOrder.Destination.X<scout.Position.X-3)escape=view.Tick;
                if(escape>=0&&AiOpponentSelector.Distance(unit.Position,home.Position)<5&&unit.CurrentOrder==null)
                {
                    Assert.AreEqual(scout.Health,unit.Health,"Scout must reach home before taking damage in this encounter.");
                    TestContext.WriteLine($"{p.ProfileId}@{p.Revision} AI {ai.Id}@{ai.Revision}; attack {fire}, refinery damage and cover sent {cover}, visible tank {sighted}, retreat {escape}, home {view.Tick}, HP {unit.Health}/{scout.Health}.");
                    return;
                }
                Thread.Sleep(1);
            }
            Assert.Fail($"tick {game.Latest.Tick}, attack {fire}, cover sent {cover}, retreat {escape}\n{history}");
        }
    }
}
