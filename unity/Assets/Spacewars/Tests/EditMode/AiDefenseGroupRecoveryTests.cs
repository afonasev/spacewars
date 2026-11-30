using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Tests.EditMode
{
    public sealed class AiDefenseGroupRecoveryTests
    {
        private static readonly PlayableProfile Profile=PlayableProfile.Default;
        private static readonly NavPoint Home=new NavPoint(-25,0);
        private static readonly NavPoint Rally=new NavPoint(-22,0);
        private static readonly NavPoint Enemy=new NavPoint(-15,0);
        private static readonly int[] Group={1,2,3};
        private const int HomeId=60;
        private const int EnemyId=101;

        private static PlayableAiObservation Observe(long tick,bool threat,bool gathered=false,
            bool firstMemberOnly=false,bool movingInFormation=false)
        {
            var vision=new PlayableVision(0,64,64,1,1);
            vision.Refresh(new[]{new VisionSource(Home,40)},Array.Empty<KnownBuilding>());
            var members=Group.Select(id=>new PlayableEntitySnapshot(id,PlayableOwner.Player,PlayableEntityKind.Tank,
                gathered?new NavPoint(Rally.X,id-2):new NavPoint(-42,id-2),100,movingInFormation,0,0,0,
                currentOrder:movingInFormation?new PlayableTacticalOrderSnapshot(id,PlayableOwner.Player,71,2,63,
                    PlayableTacticalOrderKind.Move,new NavPoint(Rally.X,Rally.Z+id),0):null,
                orderStamp:threat?null:new PlayableOrderStamp(id,PlayableOwner.Player,71,movingInFormation?2:1,
                    movingInFormation?2:1,movingInFormation?63:61,PlayableOrderOrigin.Ai,
                    movingInFormation?PlayableCommandKind.Move:PlayableCommandKind.Attack,
                    PlayableAiOpeningComposition.SourceIdentity,movingInFormation?2:1,movingInFormation?2:1))).ToArray();
            var entities=threat?members.Append(new PlayableEntitySnapshot(EnemyId,PlayableOwner.Enemy,PlayableEntityKind.Tank,
                Enemy,100,false,0,0,0)).ToArray():members;
            var home=new PlayableBuildingSnapshot(HomeId,PlayableOwner.Player,PlayableBuildingKind.Headquarters,Home,
                Profile.HeadquartersHealth,1,0,0,default);
            var proofs=members.Where(u=>!firstMemberOnly||u.Id==Group[0]).Select(u=>new PlayableRouteProof(
                u.Id,u.Owner,71,tick,1,u.Position,Profile.TankCollisionRadius,
                threat?PlayableRouteTargetKind.VisibleEnemy:PlayableRouteTargetKind.FriendlyAnchor,
                threat?EnemyId:HomeId,threat?Enemy:Home,threat?Enemy:Rally,new[]{threat?Enemy:Rally})).ToArray();
            return PlayableAiObservation.From(new PlayableSnapshot(Profile.ProfileId,Profile.Revision,71,7,tick,tick,
                RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,1000,null,entities,new[]{home},
                Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                vision:vision.Snapshot(),routeProofs:proofs));
        }

        private static AiDefensePlanner Intercept(AiArmyRegistry registry,bool interruptedMission)
        {
            var before=Observe(60,true);
            if(interruptedMission)
            {
                Assert.True(registry.TryCreate(before,AiArmyRole.MobileDefense,AiArmyPlanner.Policy,Group,out var id));
                Assert.True(registry.UpdateMission(id,AiArmyPlanner.Policy,AiArmyPhase.Advancing,60,
                    ((int)PlayableRouteTargetKind.FriendlyAnchor)+":"+HomeId,rally:Rally));
            }
            var planner=new AiDefensePlanner(before.OwnerId,before.Generation);
            var attack=new PlayableAiAction(1,before.OwnerId,before.ProfileId,before.ProfileRevision,before.Generation,
                before.SnapshotSequence,PlayableCommandKind.Attack,Group,Enemy,targetId:EnemyId,seed:before.Seed,
                sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
            planner.Commit(before,attack,registry,Profile);
            Receipt(planner,registry,attack,61);
            return planner;
        }

        private static void Receipt(AiDefensePlanner planner,AiArmyRegistry registry,PlayableAiAction action,long tick,
            PlayableAiDeliveryStatus status=PlayableAiDeliveryStatus.Applied)
        {
            var receipt=new PlayableAiTraceRecord("fixture",action.ActionId,tick,action.ActionId,tick,status,
                status==PlayableAiDeliveryStatus.Applied?PlayableCommandStatus.Applied:PlayableCommandStatus.StaleGeneration,
                "fixture",ownerId:action.PlayerId,sourceIdentity:action.SourceIdentity,
                receiptIdentity:new AiReceiptIdentity(action.Generation,action.PlayerId,action.ActionId,1));
            if (AiDefensePlanner.RecoveryOrder(action)) planner.ApplyRecoveryReceipt(action,receipt,registry);
            planner.ObserveReceipt(receipt);
        }

        [Test]
        public void LostTargetRestoresTheWholeGroupsInterruptedMarch()
        {
            var registry=new AiArmyRegistry("player-1",71,AiProfile.Initial,AiDifficulty.Fighter);
            var planner=Intercept(registry,true);
            var id=planner.ArmyId;
            var noTarget=Observe(62,false);
            planner.Observe(noTarget,registry,Profile);
            Assert.That(planner.ArmyId,Is.EqualTo(id));
            Assert.That(planner.ProposeAssembly(Observe(62,false,firstMemberOnly:true),Profile,registry,null),Is.Null,
                "One certified route cannot split the interception group");
            var resume=planner.ProposeAssembly(noTarget,Profile,registry,null);
            Assert.That(resume.Kind,Is.EqualTo(PlayableCommandKind.AttackMove));
            Assert.That(resume.Target,Is.EqualTo(Rally));
            CollectionAssert.AreEqual(Group,resume.EntityIds);
        }

        [Test]
        public void LostTargetRalliesTheWholeGroupBeforeGivingItANewOrder()
        {
            var registry=new AiArmyRegistry("player-1",71,AiProfile.Initial,AiDifficulty.Fighter);
            var planner=Intercept(registry,false);
            var noTarget=Observe(62,false);
            planner.Observe(noTarget,registry,Profile);
            var rally=planner.ProposeAssembly(noTarget,Profile,registry,null);
            Assert.That(rally.Kind,Is.EqualTo(PlayableCommandKind.Move));
            CollectionAssert.AreEqual(Group,rally.EntityIds);
            planner.CommitAssembly(noTarget,rally,registry,Profile,null);
            Receipt(planner,registry,rally,63);

            using var state=new MemoryStream();
            using var writer=new BinaryWriter(state);
            planner.WriteState(writer);
            writer.Flush();
            state.Position=0;
            using var reader=new BinaryReader(state);
            var restored=new AiDefensePlanner(noTarget.OwnerId,noTarget.Generation);
            restored.ReadState(reader,63,registry);

            var beforeArrival=restored.ProposeAssembly(Observe(64,false,movingInFormation:true),Profile,registry,null);
            Assert.That(beforeArrival,Is.Null,"Individual formation slots must not restart the common march");
            var gathered=Observe(180,false,gathered:true);
            var next=restored.ProposeAssembly(gathered,Profile,registry,null);
            Assert.That(next.Kind,Is.EqualTo(PlayableCommandKind.AttackMove));
            CollectionAssert.AreEqual(Group,next.EntityIds);
            Assert.That(restored.ArmyId,Is.EqualTo(planner.ArmyId));
            restored.CommitAssembly(gathered,next,registry,Profile,null);
            Receipt(restored,registry,next,181,PlayableAiDeliveryStatus.Stale);

            var retry=restored.ProposeAssembly(Observe(182,false,gathered:true),Profile,registry,null);
            Assert.That(retry.Kind,Is.EqualTo(PlayableCommandKind.AttackMove),
                "An expired next order must preserve the completed regroup leg");
            CollectionAssert.AreEqual(Group,retry.EntityIds);
        }
    }
}
