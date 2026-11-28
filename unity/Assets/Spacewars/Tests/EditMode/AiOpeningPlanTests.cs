using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

public sealed class AiOpeningPlanTests
{
    private static AiProfile Plans(double airShare)
    {
        var data=AiProfile.Initial.CopyData();
        data.fields.Single(f=>f.path=="plans.version").value=1;
        data.fields.Single(f=>f.path=="plans.hangarShare").value=airShare;
        return new AiProfile(data);
    }

    [TestCase(0)]
    [TestCase(1)]
    public void EveryOpeningCanUseEitherFirstProducer(int airShare)
    {
        var ai=Plans(airShare);
        var view=AiDoctrineTests.View();
        var pool=AiOpeningCatalog.Pool(ai);
        Assert.That(pool.Count,Is.EqualTo(5));
        CollectionAssert.Contains(pool.Select(p=>p.Opening),PlayableAiOpening.FastTech);
        CollectionAssert.DoesNotContain(pool.Select(p=>p.Opening),PlayableAiOpening.Air);
        foreach(var plan in pool)
        {
            var state=PlayableAiOpeningComposition.Initialize(view.Seed,view.OwnerId,aiProfile:ai,forcedOpening:plan.Opening);
            var executor=new AiOpeningExecutor(state,view.Generation);
            executor.Observe(view,null,null,ai);
            Assert.That(executor.Air,Is.EqualTo(airShare==1),plan.Id);
            Assert.That(executor.SecondHangar(ai),Is.False,plan.Id);
        }
    }

    [TestCase(PlayablePublicScoutObjectiveRole.PossibleEnemyStart,false)]
    [TestCase(PlayablePublicScoutObjectiveRole.Relay,true)]
    public void WithdrawalEndsAllInAfterMarchingOnAnEnemyStart(PlayablePublicScoutObjectiveRole role,bool stillAllIn)
    {
        var ai=Plans(0);
        const int objectiveId=12;
        var view=AiDoctrineTests.View(publicScoutObjectives:new[]{new PlayablePublicScoutObjective(objectiveId,default,role,true)});
        var plan=PlayableAiOpeningComposition.Initialize(view.Seed,view.OwnerId,aiProfile:ai,forcedOpening:PlayableAiOpening.ExplorerAllIn);
        var executor=new AiOpeningExecutor(plan,view.Generation);
        var mission=new AiArmyMissionState
        {
            ArmyId=1,TargetKind=PlayableRouteTargetKind.PublicObjective,TargetId=objectiveId,Phase=AiArmyPhase.Advancing
        };
        executor.ObserveAssault(view,ai,PlayableProfile.Default,mission);
        Assert.That(executor.AssaultSpending,Is.True);

        mission.Phase=AiArmyPhase.Retreating;
        executor.ObserveAssault(view,ai,PlayableProfile.Default,mission);
        Assert.That(executor.AssaultSpending,Is.EqualTo(stillAllIn));
    }

    [TestCase(4, true)]
    [TestCase(60, false)]
    public void BaseWaveKeepsMarchingUntilItCanFireAndRestoresItsTarget(int distance,bool inRange)
    {
        var p=PlayableProfile.Default;
        var ai=Plans(1);
        const int site=7, headquarters=81;
        var position=new NavPoint(distance,0);
        var approach=new NavPoint(distance-2,0);
        var units=Enumerable.Range(1,3).Select(id=>new PlayableEntitySnapshot(id,PlayableOwner.Player,
            PlayableEntityKind.Hawk,default,PlayableUnitRules.Health(p,PlayableEntityKind.Hawk),false,0,0,0)).ToArray();
        var home=new PlayableBuildingSnapshot(headquarters,PlayableOwner.Enemy,PlayableBuildingKind.Headquarters,
            position,p.HeadquartersHealth,1,0,0,default,siteId:site);
        var vision=new PlayableVision(0,100,100,1,1);
        vision.Refresh(new[]{new VisionSource(default,100)},System.Array.Empty<KnownBuilding>());
        PlayableAiObservation View(long tick)
        {
            var proofs=units.Select(u=>new PlayableRouteProof(u.Id,u.Owner,71,tick,1,u.Position,
                PlayableUnitRules.Radius(p,u.Kind),PlayableRouteTargetKind.VisibleEnemy,headquarters,position,position,new[]{position})).ToArray();
            return PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,71,7,tick,tick,
                RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,500,null,units,new[]{home},
                System.Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                vision:vision.Snapshot(),routeProofs:proofs,publicScoutObjectives:new[]{
                    new PlayablePublicScoutObjective(site,approach,PlayablePublicScoutObjectiveRole.PossibleEnemyStart,true)}));
        }
        var first=View(10);
        var registry=new AiArmyRegistry(first.OwnerId,71,ai,AiDifficulty.Expert);
        var planner=new AiArmyPlanner(first.OwnerId,71){FirstWaveToBase=true};
        planner.Rebind(p);
        var march=new PlayableAiAction(1,first.OwnerId,p.ProfileId,p.Revision,71,first.SnapshotSequence,
            PlayableCommandKind.AttackMove,units.Select(u=>u.Id).ToArray(),approach,siteId:site);
        planner.Commit(first,march,registry);
        planner.ObserveReceipt(new PlayableAiTraceRecord(first.Identity,1,10,1,10,PlayableAiDeliveryStatus.Applied,
            PlayableCommandStatus.Applied,"wave dispatched",ownerId:first.OwnerId,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity,
            receiptIdentity:new AiReceiptIdentity(71,first.OwnerId,1,1)));
        planner.Observe(View(11),registry,ai,records:System.Array.Empty<PlayableAiTraceRecord>(),replanQuietGuards:false);
        Assert.That(planner.Capture().TargetId,Is.EqualTo(inRange?headquarters:site));
        using var bytes=new System.IO.MemoryStream();
        using var writer=new System.IO.BinaryWriter(bytes);
        planner.WriteState(writer);
        bytes.Position=0;
        using var reader=new System.IO.BinaryReader(bytes);
        var restored=new AiArmyPlanner(first.OwnerId,71);
        restored.ReadState(reader,11,registry);
        Assert.That(restored.Capture().TargetId,Is.EqualTo(planner.Capture().TargetId));
    }

    [TestCase(4,0,1)]
    [TestCase(4,1,1)]
    [TestCase(8,1,1)]
    [TestCase(9,1,2)]
    [TestCase(8,2,2)]
    [TestCase(7,2,1)]
    [TestCase(17,2,3)]
    [TestCase(16,3,3)]
    public void AdditionalScoutLeavesCoverInArmy(int freeOrFighting,int alreadyAssigned,int expected)
    {
        Assert.That(AiScoutPlanner.ArmyScoutLimit(freeOrFighting,alreadyAssigned,8),Is.EqualTo(expected));
    }
}
