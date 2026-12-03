using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Tests.EditMode
{
    public class AiStrategicFallbackTests
    {
        static PlayableAiAction Decision(AiDifficulty difficulty, int health=100, bool hq=false, bool deadline=false,bool ownRelay=false,bool closing=false,bool pursuing=false,
            PlayableUnitQueueSnapshot queue=null,bool visibleThreat=true,HashSet<int> reserved=null,PlayableAiTraceRecord[] records=null,bool contested=false)
        {
            var p=PlayableProfile.Default;
            var from=new NavPoint(0,0);
            var refuge=new NavPoint(-35,0);
            PlayableEntitySnapshot Tank(int id,PlayableOwner owner,NavPoint point,int hp=100,PlayableUnitQueueSnapshot orders=null)=>
                new PlayableEntitySnapshot(id,owner,PlayableEntityKind.Tank,point,hp,pursuing&&owner==PlayableOwner.Enemy,0,0,0,
                    currentOrder:orders?.Active==null?null:new PlayableTacticalOrderSnapshot(id,owner,1,1,1,PlayableTacticalOrderKind.AttackMove,refuge,0),
                    navigationOutcome:orders?.Active==null?NavigationOutcome.Idle:NavigationOutcome.Waiting,queue:orders,maxHealth:100);
            var actor=Tank(1,PlayableOwner.Player,from,health,queue);
            double hostileEdge=contested?p.RelayCaptureRadius*1.8:
                closing?p.TankRange+p.TankCollisionRadius*2+1:ownRelay?p.RelayCaptureRadius+1:3;
            int hostileCount=!visibleThreat?0:contested?2:5;
            var units=new[]{actor,Tank(2,PlayableOwner.Third,refuge)}
                .Concat(Enumerable.Range(0,hostileCount).Select(i=>Tank(i+3,PlayableOwner.Enemy,new NavPoint(hostileEdge+i*.2,0)))).ToArray();
            var center=contested?new NavPoint(p.RelayCaptureRadius*.9,0):from;
            var relay=new TerritorySite(60,PlayableBuildingKind.RelayTower,center,Array.Empty<TerritorySlot>());
            var safe=new TerritorySite(61,PlayableBuildingKind.RelayTower,refuge,Array.Empty<TerritorySlot>());
            var vision=new PlayableVision(0,64,64,1,1);
            vision.Refresh(new[]{new VisionSource(from,60)},Array.Empty<KnownBuilding>());
            var route=new PlayableRouteProof(1,actor.Owner,1,30,1,from,p.TankCollisionRadius,PlayableRouteTargetKind.PublicObjective,
                safe.Id,refuge,refuge,new[]{refuge});
            var structures=hq?new[]{new PlayableBuildingSnapshot(30,actor.Owner,PlayableBuildingKind.Headquarters,
                new NavPoint(0,-5),100,1,0,0,from)}:Array.Empty<PlayableBuildingSnapshot>();
            var roster=new[]{new OfflineParticipant("player-1",1,1,OfflineControl.Ai),new OfflineParticipant("enemy-1",2,2,OfflineControl.Ai),
                new OfflineParticipant("ally",3,1,OfflineControl.Ai)};
            var view=PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,1,7,30,30,RuntimeStatus.Running,false,
                PlayableMatchOutcome.Playing,0,null,units,structures,Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                sites:contested?new[]{new TerritorySiteSnapshot(relay,null,null,0,true,0,false)}:null,
                vision:vision.Snapshot(),publicScoutObjectives:new[]{new PlayablePublicScoutObjective(safe.Id,refuge,PlayablePublicScoutObjectiveRole.Relay,true)},
                routeProofs:new[]{route},ownerId:"player-1",team:1,participants:roster,activeProfile:p,publicSites:new[]{relay,safe},
                mapRelayControl:new[]{new KnownRelay(relay.Id,ownRelay?PlayableOwner.Player:PlayableOwner.Enemy),new KnownRelay(safe.Id,PlayableOwner.Third)},
                domination:new PlayableDominationSnapshot(2,2,1,deadline?5:299)),difficulty);
            return AiStrategicFallback.Plan(view,p,AiProfile.Initial,null,reserved??new HashSet<int>(),records??Array.Empty<PlayableAiTraceRecord>());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WreckWaitWithOnlyAnActiveOrderUsesVisibleThreat(bool visibleThreat)
        {
            var active=new PlayableQueuedOrderSnapshot(1,1,1,1,PlayableCommandKind.AttackMove,new NavLocation(new NavPoint(-35,0),"ground"),0);
            var queue=new PlayableUnitQueueSnapshot(active,null,Array.Empty<PlayableQueuedOrderSnapshot>(),null,pendingAiRouteViable:true);
            var reserved=new HashSet<int>();
            var action=Decision(AiDifficulty.Veteran,queue:queue,visibleThreat:visibleThreat,reserved:reserved);
            Assert.AreEqual(visibleThreat,reserved.Contains(1));
            if(visibleThreat)
            {
                Assert.AreEqual(PlayableCommandKind.Move,action?.Kind);
                Assert.AreEqual(61,action.SiteId);
            }
            else Assert.IsNull(action);
        }

        [Test]
        public void AppliedPendingFallbackRemainsReservedAfterLosingSight()
        {
            var pending=new PlayableQueuedOrderSnapshot(2,2,2,1,PlayableCommandKind.Move,new NavLocation(new NavPoint(-35,0),"ground"),0,61,7);
            var queue=new PlayableUnitQueueSnapshot(null,pending,Array.Empty<PlayableQueuedOrderSnapshot>(),null,pendingAiRouteViable:true);
            var applied=new PlayableAiTraceRecord(null,7,1,2,1,PlayableAiDeliveryStatus.Applied,null,"",policy:AiStrategicFallback.Policy,kind:PlayableCommandKind.Move);
            var reserved=new HashSet<int>();
            Assert.IsNull(Decision(AiDifficulty.Veteran,queue:queue,visibleThreat:false,reserved:reserved,records:new[]{applied}));
            CollectionAssert.AreEquivalent(new[]{1},reserved);
        }

        [TestCase(AiDifficulty.Veteran)]
        [TestCase(AiDifficulty.Expert)]
        public void RegroupsAtAlliedRelayWhileItCanSurvive(AiDifficulty difficulty)
        {
            var action=Decision(difficulty);
            Assert.AreEqual(PlayableCommandKind.Move,action?.Kind);
            Assert.AreEqual(61,action.SiteId);
        }

        [TestCase(AiDifficulty.Veteran)]
        [TestCase(AiDifficulty.Expert)]
        public void FiresWhenEscapeIsLethalOrWouldLose(AiDifficulty difficulty)
        {
            Assert.AreEqual(PlayableCommandKind.Attack,Decision(difficulty,health:1)?.Kind);
            Assert.AreEqual(PlayableCommandKind.Attack,Decision(difficulty,health:12,closing:true)?.Kind);
            Assert.AreEqual(PlayableCommandKind.Attack,Decision(difficulty,health:55,pursuing:true)?.Kind);
            Assert.AreEqual(PlayableCommandKind.Attack,Decision(difficulty,hq:true)?.Kind);
            Assert.AreEqual(PlayableCommandKind.Attack,Decision(difficulty,deadline:true)?.Kind);
            Assert.AreEqual(PlayableCommandKind.Attack,Decision(difficulty,deadline:true,ownRelay:true)?.Kind);
        }

        [TestCase(AiDifficulty.Recruit,false)]
        [TestCase(AiDifficulty.Fighter,false)]
        [TestCase(AiDifficulty.Veteran,true)]
        [TestCase(AiDifficulty.Expert,true)]
        [TestCase(AiDifficulty.Cheater,false)]
        public void OnlyVeteranAndExpertPreserveASafeLosingContest(AiDifficulty difficulty,bool holdsEdge)
        {
            var reserved=new HashSet<int>();
            var action=Decision(difficulty,reserved:reserved,contested:true);
            Assert.True(reserved.Contains(1));
            if(holdsEdge)Assert.IsNull(action);
            else
            {
                Assert.AreEqual(PlayableCommandKind.Move,action?.Kind);
                Assert.AreEqual(61,action.SiteId);
            }
        }

        [Test]
        public void HealthyRecruitStaysInTheFight()=>Assert.IsNull(Decision(AiDifficulty.Recruit));
    }
}
