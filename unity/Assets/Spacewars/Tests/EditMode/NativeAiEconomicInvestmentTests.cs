using System;
using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;
namespace Spacewars.Tests.EditMode
{
    public sealed class NativeAiEconomicInvestmentTests
    {
        private static PlayableAiObservation View(int bank=150,double income=6,bool pending=false,bool full=false,long tick=900,bool factory=true,AiDifficulty difficulty=AiDifficulty.Fighter)
        {
            var p=PlayableProfile.Default;var site=TerritoryRules.Sites(p).First(x=>x.Kind==PlayableBuildingKind.Headquarters);
            var buildings=new[]{new PlayableBuildingSnapshot(1,PlayableOwner.Player,PlayableBuildingKind.Headquarters,site.Position,p.HeadquartersHealth,1,0,0,default,siteId:site.Id),
                new PlayableBuildingSnapshot(2,PlayableOwner.Player,PlayableBuildingKind.Factory,site.Slots[0].Position,p.FactoryHealth,1,0,0,default,siteId:site.Id,slotId:site.Slots[0].Id,parentId:1)}.ToList();
            if(pending)buildings.Add(new PlayableBuildingSnapshot(3,PlayableOwner.Player,PlayableBuildingKind.Refinery,site.Slots[1].Position,100,.5,0,0,default,siteId:site.Id,slotId:site.Slots[1].Id,parentId:1,phase:ConstructionPhase.Constructing));
            if(full)foreach(var slot in site.Slots.Skip(1))buildings.Add(new PlayableBuildingSnapshot(10+slot.Id,PlayableOwner.Player,PlayableBuildingKind.Refinery,slot.Position,p.RefineryHealth,1,0,0,default,siteId:site.Id,slotId:slot.Id,parentId:1));
            if(!factory)buildings.RemoveAll(b=>b.Kind==PlayableBuildingKind.Factory);
            return PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,71,7,tick,tick,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,bank,null,Array.Empty<PlayableEntitySnapshot>(),buildings.ToArray(),Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                sites:new[]{new TerritorySiteSnapshot(site,PlayableOwner.Player,PlayableOwner.Player,1,false,1,true)},population:new PlayablePopulationSnapshot(0,0,p.ArmyCapacity),incomePerSecond:income),difficulty);
        }
        [TestCase(true,ConstructionPhase.Pending,true)]
        [TestCase(false,ConstructionPhase.Pending,false)]
        [TestCase(true,ConstructionPhase.Constructing,false)]
        public void IndependentFactoryCanUseAClearPadWhileOwnIncomeFoundationWaits(bool friendly,ConstructionPhase phase,bool allowed)
        {
            var p=PlayableProfile.Default;
            var basis=View(2000,100);
            var home=basis.Sites.Single();
            var pad=home.Site.Slots[1];
            var refinery=new PlayableBuildingSnapshot(50,basis.Owner,PlayableBuildingKind.Refinery,pad.Position,0,0,0,0,default,
                siteId:home.Site.Id,slotId:pad.Id,parentId:home.CenterId,phase:phase,blockedReason:"occupied");
            var unit=new PlayableEntitySnapshot(75,friendly?basis.Owner:PlayableOwner.Enemy,PlayableEntityKind.Tank,
                pad.Position,p.TankHealth,false,0,0,0);
            var view=PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,basis.Generation,basis.Seed,900,900,
                RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,2000,null,new[]{unit},basis.Buildings.Append(refinery).ToArray(),
                Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                sites:basis.Sites.ToArray(),population:basis.Population,incomePerSecond:100),AiDifficulty.Veteran);
            var capacity=new AiProductionCapacity(100,10,1,900,0,0,600,null);
            var plan=AiEconomicInvestmentPlanner.Plan(view,p,AiProfile.Initial,capacity,true,false,preferTwoProducers:true);
            Assert.AreEqual(allowed,plan?.Candidate.Legal==true);
            if(allowed)
            {
                Assert.AreEqual(PlayableBuildingKind.Factory,plan.Candidate.Action.BuildingKind);
                Assert.AreNotEqual(pad.Id,plan.Candidate.Action.SlotId);
            }
        }

        [Test]
        public void GroundFactoryExpansionPricesACompleteReleaseCycle()
        {
            var p=PlayableProfile.Default;
            var kind=PlayableEntityKind.Explorer;
            double assembly=PlayableUnitRules.Duration(p,kind);
            double release=2*p.FactoryGateSeconds+FactoryReleaseRules.Duration(p,kind);
            int cost=PlayableUnitRules.Cost(p,kind);
            Assert.AreEqual(cost/(assembly+release),AiEconomicInvestmentPlanner.NewLineSpend(p,kind),1e-9);
            Assert.AreEqual(cost/(assembly/p.UpgradedProducerSpeedMultiplier+release),
                AiEconomicInvestmentPlanner.ProductionCycleSpend(p,kind,cost,assembly/p.UpgradedProducerSpeedMultiplier),1e-9);
            Assert.AreEqual(AiEconomicInvestmentPlanner.UnitSpend(p,PlayableEntityKind.Hawk),
                AiEconomicInvestmentPlanner.NewLineSpend(p,PlayableEntityKind.Hawk));
        }

        [TestCase(ConstructionPhase.Ready,true)]
        [TestCase(ConstructionPhase.Constructing,false)]
        public void FirstLabOnlyPreemptsExtraIncomeAfterBothFactoriesAreWorking(ConstructionPhase phase,bool developed)
        {
            var p=PlayableProfile.Default;var basis=View(full:true);var home=basis.Sites.Single();
            var initial=basis.Buildings.ToArray();
            Assert.False(AiEconomicInvestmentPlanner.HasRefineryAndTwoWorkingFactories(basis,home.Site.Id));
            var pad=home.Site.Slots.Last();
            var second=new PlayableBuildingSnapshot(99,basis.Owner,PlayableBuildingKind.Factory,pad.Position,p.FactoryHealth,
                phase==ConstructionPhase.Ready?1:.5,0,0,default,siteId:home.Site.Id,slotId:pad.Id,parentId:home.CenterId,phase:phase);
            var view=PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,71,7,900,900,RuntimeStatus.Running,false,
                PlayableMatchOutcome.Playing,600,null,basis.Entities.ToArray(),initial.Where(b=>b.SlotId!=pad.Id).Append(second).ToArray(),
                Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,sites:basis.Sites.ToArray(),population:basis.Population));
            Assert.AreEqual(developed,AiEconomicInvestmentPlanner.HasRefineryAndTwoWorkingFactories(view,home.Site.Id));
            Assert.False(AiEconomicInvestmentPlanner.HasRefineryAndTwoWorkingFactories(view,home.Site.Id+100),"Preserve the first income project at a new site.");
        }
        [Test] public void NearDepletionReducesSustainableProductionIncome()
        {
            var p=PlayableProfile.Default;var ai=AiProfile.Initial;var basis=View();
            var point=new NavPoint(4,-7);
            var site=new TerritorySite(11,PlayableBuildingKind.Mine,point,Array.Empty<TerritorySlot>());
            var mine=new PlayableBuildingSnapshot(30,basis.Owner,PlayableBuildingKind.Mine,point,(int)p.MineHealth,1,0,0,default,siteId:site.Id);
            var snapshot=new TerritorySiteSnapshot(site,basis.Owner,basis.Owner,1,false,mine.Id,true,mineReserve:1,mineReserveCapacity:1300);
            double full=p.MineIncomePerPeriod/p.IncomePeriodSeconds;
            var o=PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,71,7,900,900,RuntimeStatus.Running,false,
                PlayableMatchOutcome.Playing,2000,null,Array.Empty<PlayableEntitySnapshot>(),basis.Buildings.Append(mine).ToArray(),
                Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                sites:basis.Sites.Append(snapshot).ToArray(),incomePerSecond:5+full));
            double horizon=ai.Value("economy.incomeWindowSeconds");
            Assert.That(AiEconomicInvestmentPlanner.SustainableIncome(o,p,ai),Is.EqualTo(5+full*.2+.8/horizon).Within(1e-8));
        }

        [Test] public void FundedSurplusDevelopsTheLastUsefulHomeSlotAfterScienceAndProductionExist()
        {
            var p=PlayableProfile.Default;var basis=View(2000,100);var site=basis.Sites.Single();
            var extra=site.Site.Slots.Skip(1).Take(site.Site.Slots.Count-2).Select((slot,i)=>new PlayableBuildingSnapshot(50+i,PlayableOwner.Player,i==0?PlayableBuildingKind.ScientificCenter:PlayableBuildingKind.Refinery,slot.Position,250,1,0,0,default,siteId:site.Site.Id,slotId:slot.Id,parentId:1));
            var o=PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,71,7,900,900,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,2000,null,basis.Entities.ToArray(),basis.Buildings.Concat(extra).ToArray(),Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,sites:basis.Sites.ToArray(),population:basis.Population,incomePerSecond:100,activeProfile:p));
            Assert.True(AiEconomicInvestmentPlanner.HasIncomeSlot(o,AiProfile.Initial));var capacity=new AiProductionCapacity(100,10,.5,900,0,0,600,"line utilization below scaling threshold");
            var plan=AiEconomicInvestmentPlanner.Plan(o,p,AiProfile.Initial,capacity,true,false,availableCredits:2000);Assert.NotNull(plan);Assert.True(plan.Candidate.Legal);Assert.AreEqual(PlayableBuildingKind.Refinery,plan.Candidate.Action.BuildingKind);Assert.AreEqual(site.Site.Slots.Last().Id,plan.Candidate.Action.SlotId);
            var protectedCash=AiEconomicInvestmentPlanner.Plan(o,p,AiProfile.Initial,capacity,true,false,availableCredits:p.RefineryCreditCost);Assert.True(protectedCash==null||protectedCash.Candidate.Action.BuildingKind!=PlayableBuildingKind.Refinery,"Do not consume the recurring unit cycle to fill a slot");
        }
        [Test]
        public void SlotConversionUsesPostSaleRateAndKeepsFourReadyIncomeBuildings()
        {
            var p=PlayableProfile.Default;var ai=AiProfile.Initial;var initial=View(2000,18);
            var home=initial.Sites.Single();
            var life=new PlayableBuildingLifecycleSnapshot(false,0,false,false,0,0,null,null,0,0,false);
            var slots=home.Site.Slots.Skip(1).ToArray();
            var buildings=initial.Buildings.Concat(slots.Select((slot,i)=>new PlayableBuildingSnapshot(20+i,initial.Owner,
                i==0?PlayableBuildingKind.ScientificCenter:PlayableBuildingKind.Refinery,slot.Position,p.RefineryHealth,1,0,0,default,
                siteId:home.Site.Id,slotId:slot.Id,parentId:home.CenterId,lifecycle:life,refineryUpgraded:i==1)))
                .Concat(Enumerable.Range(0,2).Select(i=>new PlayableBuildingSnapshot(40+i,initial.Owner,
                    PlayableBuildingKind.Mine,new NavPoint(i,-40),(int)Math.Ceiling(p.MineHealth),1,0,0,default,siteId:20+i))).ToArray();
            PlayableAiObservation Observe(PlayableBuildingSnapshot[] list)=>PlayableAiObservation.From(new PlayableSnapshot(
                p.ProfileId,p.Revision,initial.Generation,initial.Seed,initial.Tick,initial.Tick,RuntimeStatus.Running,false,
                PlayableMatchOutcome.Playing,initial.Credits,null,Array.Empty<PlayableEntitySnapshot>(),list,Array.Empty<PlayableProjectileSnapshot>(),
                new PlayableRuntimeMetrics(0,0,0,0,0),null,sites:initial.Sites.ToArray(),population:initial.Population,incomePerSecond:18));
            var o=Observe(buildings);
            PlayableAiAction Sale(int id)=>new PlayableAiAction(1,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,
                PlayableCommandKind.SellBuilding,new[]{id},siteId:home.Site.Id,slotId:buildings.Single(b=>b.Id==id).SlotId,
                buildingKind:PlayableBuildingKind.Factory,parentId:home.CenterId);
            Assert.AreEqual(5,AiEconomicInvestmentPlanner.ReadyIncomeCount(o));
            Assert.True(AiInfrastructurePlanner.CanSellRefinery(o,p,ai,Sale(22),2000),"80 credits per period covers 80% of two Tank queues");
            Assert.False(AiInfrastructurePlanner.CanSellRefinery(o,p,ai,Sale(21),2000),"the upgraded Refinery costs twice as much recurring income to sell");
            Assert.False(AiInfrastructurePlanner.CanSellRefinery(Observe(buildings.Where(b=>b.Id!=23).ToArray()),p,ai,Sale(22),2000),"a free slot makes conversion unnecessary");
            Assert.IsNotNull(AiEconomicInvestmentPlanner.MixRejection(Observe(buildings.Where(b=>b.Id!=23&&b.Id!=40).ToArray()),
                p,ai,PlayableBuildingKind.Factory,home.Site.Id),"three ready income buildings cannot support the local mixed build");
        }

        [Test]
        public void FullBaseConversionFundsTwoQueuesFromGrowingCreditsAndChecksProductionRoom()
        {
            var p=PlayableProfile.Default;
            var ai=AiProfile.Initial;
            var initial=View();
            var home=initial.Sites.Single();
            var life=new PlayableBuildingLifecycleSnapshot(false,0,false,false,0,0,null,null,0,0,false);
            var order=new PlayableProductionOrderSnapshot(1,PlayableEntityKind.Tank,p.TankCreditCost,
                p.TankPopulationCost,p.TankProductionSeconds,1,true);
            var slot=home.Site.Slots[0];
            var factory=new PlayableBuildingSnapshot(2,initial.Owner,PlayableBuildingKind.Factory,slot.Position,p.FactoryHealth,1,1,0,default,
                siteId:home.Site.Id,slotId:slot.Id,parentId:home.CenterId,orders:new[]{order});
            var refineries=home.Site.Slots.Skip(1).Select((pad,i)=>new PlayableBuildingSnapshot(10+i,initial.Owner,
                PlayableBuildingKind.Refinery,pad.Position,p.RefineryHealth,1,0,0,default,siteId:home.Site.Id,
                slotId:pad.Id,parentId:home.CenterId,lifecycle:life,refineryUpgraded:i==0)).ToArray();
            var list=initial.Buildings.Where(b=>b.Kind==PlayableBuildingKind.Headquarters).Append(factory).Concat(refineries).ToArray();
            var sciencePad=home.Site.Slots.Last();
            var science=new PlayableBuildingSnapshot(100,initial.Owner,PlayableBuildingKind.ScientificCenter,sciencePad.Position,
                (int)p.ScienceHealth,1,0,0,default,siteId:home.Site.Id,slotId:sciencePad.Id,parentId:home.CenterId);
            long end=1+AiProfile.SecondsToTicks(ai.Value("economy.incomeWindowSeconds"),30);
            PlayableAiObservation Observe(long tick,int bank,int living=0,bool freeSlot=false,bool scienceCenter=false,PlayableResearchOrderSnapshot[] research=null)=>PlayableAiObservation.From(
                new PlayableSnapshot(p.ProfileId,p.Revision,initial.Generation,initial.Seed,tick,tick,RuntimeStatus.Running,false,
                    PlayableMatchOutcome.Playing,bank,null,Array.Empty<PlayableEntitySnapshot>(),
                    scienceCenter?list.Take(list.Length-1).Append(science).ToArray():freeSlot?list.Take(list.Length-1).ToArray():list,Array.Empty<PlayableProjectileSnapshot>(),
                    new PlayableRuntimeMetrics(0,0,0,0,0),null,sites:new[]{home},
                    population:new PlayablePopulationSnapshot(living,0,p.ArmyCapacity),incomePerSecond:8,ownerResearch:research),AiDifficulty.Veteran);
            var history=new AiProductionDemand();
            history.Observe(Observe(1,1000),ai);
            var observation=Observe(end,2000);
            history.Observe(observation,ai);
            var planner=new AiInfrastructurePlanner(observation.OwnerId);
            AiEconomyCandidate Sale(PlayableAiObservation view,long cash=2000,bool outpost=false)=>
                planner.Plan(view,p,ai,history.Assess(view,p,ai,cash),cash,outpostProspect:outpost)
                    .SingleOrDefault(c=>c.Legal&&c.Action.Kind==PlayableCommandKind.SellBuilding);
            var capacity=history.Assess(observation,p,ai,2000);
            Assert.False(capacity.CanScale,"Recurring income alone cannot support both queues.");
            var sale=Sale(observation);
            Assert.NotNull(sale,"The accumulated bank can fund the shortfall without a Mine.");
            Assert.AreEqual(refineries[1].Id,sale.Action.EntityIds.Single(),"Preserve the stronger, upgraded Refinery.");
            Assert.AreEqual(PlayableBuildingKind.Factory,sale.Action.BuildingKind);
            Assert.NotNull(Sale(Observe(end,2000,scienceCenter:true)),
                "A full base with an existing Science Center can still convert a Refinery.");
            var paidResearch=new PlayableResearchOrderSnapshot(1,PlayableResearchKind.ImprovedWeaponSystems,
                science.Id,200,0,ai.Value("economy.incomeWindowSeconds"),true,false);
            var activeScience=Observe(end,2000,scienceCenter:true,research:new[]{paidResearch});
            double lostRate=p.RefineryIncomePerPeriod/p.IncomePeriodSeconds;
            double remainingRate=activeScience.IncomePerSecond-lostRate;
            double twoTankLines=2*AiEconomicInvestmentPlanner.NewLineSpend(p,PlayableEntityKind.Tank);
            long required=capacity.StartupFund+(long)Math.Ceiling((twoTankLines-remainingRate)*ai.Value("economy.incomeWindowSeconds"));
            Assert.NotNull(Sale(activeScience,cash:required),"The active study was paid before this cash observation.");
            Assert.IsNull(Sale(activeScience,cash:required-1),"Both future production cycles still need funding.");
            Assert.IsNull(Sale(observation,cash:capacity.StartupFund),"The startup quote alone does not cover the deficit.");
            Assert.IsNull(Sale(observation,outpost:true),"Keep income while there is a viable Outpost.");
            Assert.IsNull(Sale(Observe(end,2000,freeSlot:true)),"Build on the free pad when possible.");
            Assert.IsNull(Sale(Observe(end,2000,living:p.ArmyCapacity)),"Another factory must have room to produce.");
            Assert.IsNull(Sale(Observe(end,1000)),"The bank must be growing.");
        }

        [Test] public void OpeningRecoveryPricesConstructionAndRunningBothLinesBeforeSpendingTheBank()
        {
            var profile=PlayableProfile.Default;var ai=AiProfile.Initial;
            var view=View(5000,10);
            Assert.False(AiEconomicInvestmentPlanner.CanFinanceMissingProducer(view,profile,ai,PlayableBuildingKind.Factory,5000));
            Assert.False(AiEconomicInvestmentPlanner.CanFinanceMissingProducer(view,profile,ai,PlayableBuildingKind.Hangar,profile.HangarCreditCost));
            Assert.True(AiEconomicInvestmentPlanner.CanFinanceMissingProducer(view,profile,ai,PlayableBuildingKind.Hangar,5000));
        }

        [TestCase(AiDifficulty.Expert)]
        [TestCase(AiDifficulty.Veteran)]
        public void FundedAirBaseCanMakeRoomForItsMissingGroundProducer(AiDifficulty difficulty)
        {
            var p=PlayableProfile.Default;
            var ai=AiProfile.Initial;
            var basis=View(full:true,difficulty:difficulty);
            var life=new PlayableBuildingLifecycleSnapshot(false,0,false,false,0,0,null,null,0,0,false);
            var buildings=basis.Buildings.Select(b=>new PlayableBuildingSnapshot(b.Id,b.Owner,
                b.Kind==PlayableBuildingKind.Factory?PlayableBuildingKind.Hangar:b.Kind,b.Position,b.Health,1,0,0,default,
                siteId:b.SiteId,slotId:b.SlotId,parentId:b.ParentId,lifecycle:life)).ToArray();
            var view=PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,basis.Generation,basis.Seed,900,900,
                RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,2000,null,basis.Entities.ToArray(),buildings,
                Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                sites:basis.Sites.ToArray(),population:basis.Population,incomePerSecond:20),difficulty);
            var planner=new AiInfrastructurePlanner(view.OwnerId);
            var capacity=new AiProductionDemand().Assess(view,p,ai,2000);
            bool Sale(bool requested,bool outpost,long funds)=>planner.Plan(view,p,ai,capacity,funds,
                outpostProspect:outpost,missingGroundLine:requested).Any(c=>c.Legal&&c.Action.Kind==PlayableCommandKind.SellBuilding);
            Assert.True(Sale(true,false,2000));
            Assert.False(Sale(false,false,2000));
            Assert.False(Sale(true,true,2000));
            Assert.False(Sale(true,false,p.FactoryCreditCost));
        }

        [TestCase(AiDifficulty.Expert)]
        [TestCase(AiDifficulty.Veteran)]
        public void FullBaseReassessesItsOnlyFactoryAfterSpeedUpgrade(AiDifficulty difficulty)
        {
            var p=PlayableProfile.Default;
            var ai=AiProfile.Initial;
            var basis=View(full:true,difficulty:difficulty);
            var home=basis.Sites.Single();
            var scienceSlot=home.Site.Slots.Last();
            var factory=basis.Buildings.Single(b=>b.Kind==PlayableBuildingKind.Factory);
            var normal=new PlayableProductionOrderSnapshot(1,PlayableEntityKind.Tank,p.TankCreditCost,p.TankPopulationCost,10,5,true);
            var speed=new PlayableProductionOrderSnapshot(2,PlayableEntityKind.Tank,p.ProducerUpgradeCost(factory.Kind),0,20,5,true,true);
            var lifecycle=new PlayableBuildingLifecycleSnapshot(false,0,false,false,0,0,null,null,0,0,false);
            var buildings=basis.Buildings.Where(b=>b.Kind==PlayableBuildingKind.Headquarters).Concat(
                basis.Buildings.Where(b=>b.Kind==PlayableBuildingKind.Refinery).Select(b=>new PlayableBuildingSnapshot(
                    b.Id,b.Owner,b.SlotId==scienceSlot.Id?PlayableBuildingKind.ScientificCenter:b.Kind,b.Position,b.Health,1,0,0,default,
                    siteId:b.SiteId,slotId:b.SlotId,parentId:b.ParentId,lifecycle:lifecycle))).ToArray();
            var history=new AiProductionDemand();
            var infrastructure=new AiInfrastructurePlanner(basis.OwnerId);
            AiEconomyCandidate Review(long tick,int bank,bool upgrading,bool upgraded)
            {
                var line=new PlayableBuildingSnapshot(factory.Id,factory.Owner,factory.Kind,factory.Position,factory.Health,1,1,0,default,
                    siteId:factory.SiteId,slotId:factory.SlotId,parentId:factory.ParentId,orders:new[]{upgrading?speed:normal},producerUpgraded:upgraded);
                var view=PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,basis.Generation,basis.Seed,tick,tick,
                    RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,bank,null,basis.Entities.ToArray(),buildings.Append(line).ToArray(),
                    Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,sites:new[]{home},
                    population:basis.Population,incomePerSecond:20),difficulty);
                history.Observe(view,ai);
                return infrastructure.Plan(view,p,ai,history.Assess(view,p,ai,bank),bank,outpostProspect:false)
                    .SingleOrDefault(c=>c.Legal&&c.Action.Kind==PlayableCommandKind.SellBuilding);
            }
            long window=AiProfile.SecondsToTicks(ai.Value("economy.incomeWindowSeconds"),30);
            Review(1,2000,false,false);
            Assert.IsNull(Review(window+1,2750,true,false));
            Assert.IsNull(Review(window+300,3000,false,true),"The new line speed has no production history yet.");
            var sale=Review(2*window+300,3200,false,true);
            Assert.NotNull(sale);
            Assert.AreEqual(PlayableBuildingKind.Factory,sale.Action.BuildingKind);
        }

        [TestCase(PlayableBuildingKind.Factory)]
        [TestCase(PlayableBuildingKind.Hangar)]
        public void ExpertUsesCurrentIncomeForAnotherProducerAtAMixedBase(PlayableBuildingKind kind)
        {
            var p=PlayableProfile.Default;
            var ai=AiProfile.Initial;
            var basis=View();
            var home=basis.Sites.Single();
            var scienceSlot=home.Site.Slots[1];
            var science=new PlayableBuildingSnapshot(3,basis.Owner,PlayableBuildingKind.ScientificCenter,scienceSlot.Position,
                250,1,0,0,default,siteId:home.Site.Id,slotId:scienceSlot.Id,parentId:home.CenterId);
            PlayableAiObservation Observe(double income,AiDifficulty difficulty)=>PlayableAiObservation.From(new PlayableSnapshot(
                p.ProfileId,p.Revision,basis.Generation,basis.Seed,basis.Tick,basis.Tick,RuntimeStatus.Running,false,
                PlayableMatchOutcome.Playing,2000,null,Array.Empty<PlayableEntitySnapshot>(),basis.Buildings.Append(science).ToArray(),
                Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                sites:basis.Sites.ToArray(),population:basis.Population,incomePerSecond:income),difficulty);

            Assert.IsNull(AiEconomicInvestmentPlanner.MixRejection(Observe(100,AiDifficulty.Expert),p,ai,kind,home.Site.Id));
            Assert.AreEqual("current income below projected production spend",
                AiEconomicInvestmentPlanner.MixRejection(Observe(.01,AiDifficulty.Expert),p,ai,kind,home.Site.Id));
            Assert.AreEqual("ready income required for two producers and science",
                AiEconomicInvestmentPlanner.MixRejection(Observe(100,AiDifficulty.Veteran),p,ai,kind,home.Site.Id));
        }

        private static AiProductionCapacity Capacity(string reason="income within sustained spend capacity")=>new AiProductionCapacity(6,10,.9,900,0,0,600,reason);
        [Test] public void IncomeInvestmentAccumulatesAfterInitialOpeningCommitmentWithoutRequiringAStandingArmy()
        {
            var p=PlayableProfile.Default;var plan=AiEconomicInvestmentPlanner.Plan(View(),p,AiProfile.Initial,Capacity(),true,false,initialOpeningCommitmentPending:false);
            Assert.NotNull(plan);Assert.AreEqual(PlayableBuildingKind.Refinery,plan.Candidate.Action.BuildingKind);Assert.AreEqual(p.RefineryCreditCost,plan.Credits);
            Assert.AreEqual("insufficient credits",plan.Candidate.Reason);Assert.False(plan.AllowsProduction(p.TankCreditCost,p.TankCreditCost));
            Assert.True(plan.AllowsProduction(p.RefineryCreditCost+p.TankCreditCost,p.TankCreditCost));Assert.True(plan.AllowsProduction(0,p.TankCreditCost,acceptedStartup:true));
        }
        [Test] public void InitialOpeningCommitmentBlocksAnOtherwiseQualifiedGrowthQuote()
        {
            var plan=AiEconomicInvestmentPlanner.Plan(View(),PlayableProfile.Default,AiProfile.Initial,Capacity(),true,false,initialOpeningCommitmentPending:true);
            Assert.IsNull(plan,"a growth quote must not preempt initial opening work after the home economy is ready");
        }
        [Test] public void MissingScoutQuoteCanFundOneReplacementWithoutFundingDiscretionaryInvestment()
        {
            var p=PlayableProfile.Default;int scout=PlayableUnitRules.Cost(p,PlayableEntityKind.Explorer);
            var plan=AiEconomicInvestmentPlanner.Plan(View(1000),p,AiProfile.Initial,Capacity(),true,false,additionalProductionProtection:scout,availableCredits:p.RefineryCreditCost+scout);
            Assert.NotNull(plan);Assert.AreEqual(p.RefineryCreditCost,plan.Credits);
            Assert.True(plan.AllowsProduction(p.RefineryCreditCost+scout,scout,maySpendProtectedProductionQuote:true),"the one saved Explorer quote funds its replacement");
            Assert.False(plan.AllowsProduction(p.RefineryCreditCost+scout,scout),"other production must leave the replacement Explorer quote intact");
            var blocked=AiEconomicInvestmentPlanner.Plan(View(1000),p,AiProfile.Initial,Capacity(),true,false,additionalProductionProtection:scout,availableCredits:p.RefineryCreditCost+scout-1);
            Assert.AreEqual(0,blocked.Credits);Assert.False(blocked.Candidate.Legal,"investment must not consume the only replacement quote");
            Assert.AreEqual("useful scout replacement takes priority over discretionary investment",blocked.Candidate.Reason);
            Assert.True(blocked.AllowsProduction(scout,scout,maySpendProtectedProductionQuote:true),"the replacement remains fundable without charging a second quote");
        }
        [Test] public void OverflowFundsFactoryButDoesNotBypassExistingUtilizationAdmission()
        {
            var p=PlayableProfile.Default;var plan=AiEconomicInvestmentPlanner.Plan(View(1000,16),p,AiProfile.Initial,Capacity("fill existing idle line"),true,false);
            Assert.AreEqual(PlayableBuildingKind.Factory,plan.Candidate.Action.BuildingKind);Assert.AreEqual(0,plan.Credits,"unqualified lines must receive ordinary production before saving");
            Assert.AreEqual("fill existing idle line",plan.Candidate.Reason);Assert.False(plan.Candidate.Legal);
            var ready=AiEconomicInvestmentPlanner.Plan(View(1000,16),p,AiProfile.Initial,Capacity(null),true,false);Assert.True(ready.Candidate.Legal);Assert.AreEqual(p.FactoryCreditCost+AiProfile.Initial.Value("economy.factoryLaunchCycles")*p.TankCreditCost,ready.Credits);
        }
        [Test] public void QualifiedDemandSurvivesDeliberatePauseWithZeroMoneyAndAnUnchangedExpiry()
        {
            var p=PlayableProfile.Default;var o=View(1000,16);var b=new AiBudgetLedger(o.OwnerId,o.Generation);b.ObserveBank(o.Credits);
            var ready=AiEconomicInvestmentPlanner.Plan(o,p,AiProfile.Initial,Capacity(null),true,false);
            AiEconomicInvestmentPlanner.RememberDemand(o,p,b,ready);var witness=AiEconomicInvestmentPlanner.Demand(b);
            Assert.NotNull(witness);Assert.Zero(b.Reserved);Assert.Zero(witness.Amount);AiEconomicInvestmentPlanner.ValidateDemand(b,p,o.Tick);
            b=AiBudgetLedger.Restore(b.Capture(),o.Tick);var paused=AiEconomicInvestmentPlanner.Plan(o,p,AiProfile.Initial,Capacity("fill existing idle line"),true,false,AiEconomicInvestmentPlanner.Demand(b));
            Assert.True(paused.Candidate.Legal,"a deliberate saving pause does not erase proven demand");Assert.AreEqual(ready.Credits,paused.Credits);
            AiEconomicInvestmentPlanner.RememberDemand(o,p,b,paused);Assert.AreEqual(witness.ExpiresTick,AiEconomicInvestmentPlanner.Demand(b).ExpiresTick);
            b.Expire(witness.ExpiresTick+1,e=>true);Assert.IsNull(AiEconomicInvestmentPlanner.Demand(b));
            var expired=View(1000,16,tick:witness.ExpiresTick+1);Assert.False(AiEconomicInvestmentPlanner.Plan(expired,p,AiProfile.Initial,Capacity("fill existing idle line"),true,false).Candidate.Legal);
        }
        [TestCase(8,PlayableBuildingKind.Refinery)][TestCase(10,PlayableBuildingKind.Refinery)]
        public void CheaperCurrentHeadDoesNotInventFactoryOverflow(double income,PlayableBuildingKind expected)
        {
            var capacity=new AiProductionCapacity(income,100d/15d,.9,900,0,0,600,null);
            var plan=AiEconomicInvestmentPlanner.Plan(View(1000,income),PlayableProfile.Default,AiProfile.Initial,capacity,true,false);
            Assert.AreEqual(expected,plan.Candidate.Action.BuildingKind);
        }
        [TestCase(false,false)][TestCase(true,true)] public void SurvivalAndHomeReadyKeepTheirExistingPriority(bool ready,bool emergency)
        {Assert.IsNull(AiEconomicInvestmentPlanner.Plan(View(),PlayableProfile.Default,AiProfile.Initial,Capacity(),ready,emergency));}
        [Test] public void IncomeEqualToCurrentCapacityFundsTheNextGrowthCycle()
        {
            var p=PlayableProfile.Default;var plan=AiEconomicInvestmentPlanner.Plan(View(income:10),p,AiProfile.Initial,Capacity(),true,false);
            Assert.NotNull(plan);Assert.AreEqual(PlayableBuildingKind.Refinery,plan.Candidate.Action.BuildingKind);
            Assert.AreEqual(p.RefineryCreditCost,plan.Credits);Assert.False(plan.AllowsProduction(p.TankCreditCost,p.TankCreditCost));
        }
        [Test] public void PaidIncomeConstructionFinishesBeforeAnotherInvestment()
        {Assert.IsNull(AiEconomicInvestmentPlanner.Plan(View(pending:true),PlayableProfile.Default,AiProfile.Initial,Capacity(),true,false));}
        [Test] public void IncomeLeavesTunableSlotsForUsefulProductionAndMissingScience()
        {
            var before=View(1000);var site=before.Sites.Single();var slots=site.Site.Slots;
            var buildings=before.Buildings.Concat(slots.Skip(1).Take(slots.Count-3).Select(slot=>
                new PlayableBuildingSnapshot(100+slot.Id,before.Owner,PlayableBuildingKind.Refinery,slot.Position,PlayableProfile.Default.RefineryHealth,1,0,0,default,siteId:site.Site.Id,slotId:slot.Id,parentId:1))).ToArray();
            var o=PlayableAiObservation.From(new PlayableSnapshot(before.ProfileId,before.ProfileRevision,before.Generation,before.Seed,before.Tick,before.Tick,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,1000,null,
                before.Entities.ToArray(),buildings,Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,sites:before.Sites.ToArray(),population:before.Population,incomePerSecond:6));
            Assert.False(AiEconomicInvestmentPlanner.HasIncomeSlot(o,AiProfile.Initial));
            Assert.IsNull(AiEconomicInvestmentPlanner.Plan(o,PlayableProfile.Default,AiProfile.Initial,Capacity(),true,false));
            var tuned=AiProfile.Initial.CopyData();foreach(var f in tuned.fields.Where(f=>f.path=="economy.reservedProductionSlots"||f.path=="economy.reservedScienceSlots"))f.value=0;
            Assert.True(AiEconomicInvestmentPlanner.HasIncomeSlot(o,new AiProfile(tuned)));Assert.NotNull(AiEconomicInvestmentPlanner.Plan(o,PlayableProfile.Default,new AiProfile(tuned),Capacity(),true,false));
        }
        [Test] public void OccupiedSlotsDoNotCreateAnUnfundableSavingGoal()
        {Assert.IsNull(AiEconomicInvestmentPlanner.Plan(View(full:true),PlayableProfile.Default,AiProfile.Initial,Capacity(),true,false));}
        [Test] public void QualifiedDemandWaitsForBlockedExitThenFundsIdleLineWithoutRenewingExpiry()
        {
            var p=PlayableProfile.Default;var o=View(400,16);var b=new AiBudgetLedger(o.OwnerId,o.Generation);b.ObserveBank(o.Credits);
            var initial=AiEconomicInvestmentPlanner.Plan(o,p,AiProfile.Initial,Capacity("factory startup fund unavailable"),true,false);
            AiEconomicInvestmentPlanner.RememberDemand(o,p,b,initial);var witness=AiEconomicInvestmentPlanner.Demand(b);
            var blocked=new AiProductionCapacity(13,0,.8,900,1,0,600,"producer exit blocked");
            var waiting=AiEconomicInvestmentPlanner.Plan(o,p,AiProfile.Initial,blocked,true,false,witness);
            Assert.NotNull(waiting);Assert.AreEqual(initial.Credits,waiting.Credits);Assert.False(waiting.Candidate.Legal);
            AiEconomicInvestmentPlanner.RememberDemand(o,p,b,waiting);Assert.AreEqual(witness.ExpiresTick,AiEconomicInvestmentPlanner.Demand(b).ExpiresTick);
            var funded=View(600,16,tick:945);b.ObserveBank(funded.Credits);
            var resumed=AiEconomicInvestmentPlanner.Plan(funded,p,AiProfile.Initial,Capacity("fill existing idle line"),true,false,AiEconomicInvestmentPlanner.Demand(b));
            Assert.True(resumed.Candidate.Legal);Assert.AreEqual(600,resumed.Credits);
            AiEconomicInvestmentPlanner.RememberDemand(funded,p,b,resumed);Assert.AreEqual(witness.ExpiresTick,AiEconomicInvestmentPlanner.Demand(b).ExpiresTick);
            AiEconomicInvestmentPlanner.ValidateDemand(b,p,funded.Tick);
        }
        [Test] public void BlockedExitCannotInventDemandAndLostIncomeDoesNotKeepFactoryQuote()
        {
            var p=PlayableProfile.Default;var o=View(400,16);var b=new AiBudgetLedger(o.OwnerId,o.Generation);b.ObserveBank(o.Credits);
            var blocked=new AiProductionCapacity(13,0,.8,900,1,0,600,"producer exit blocked");
            Assert.IsNull(AiEconomicInvestmentPlanner.Plan(o,p,AiProfile.Initial,blocked,true,false));
            AiEconomicInvestmentPlanner.RememberDemand(o,p,b,AiEconomicInvestmentPlanner.Plan(o,p,AiProfile.Initial,Capacity(null),true,false));
            var changed=View(400,6,tick:945);var plan=AiEconomicInvestmentPlanner.Plan(changed,p,AiProfile.Initial,Capacity(),true,false,AiEconomicInvestmentPlanner.Demand(b));
            Assert.AreEqual(PlayableBuildingKind.Refinery,plan.Candidate.Action.BuildingKind);
            AiEconomicInvestmentPlanner.RememberDemand(changed,p,b,plan);Assert.IsNull(AiEconomicInvestmentPlanner.Demand(b));
        }
        [Test] public void LostLastProducerCannotUseAnOldDemandWitness()
        {
            var p=PlayableProfile.Default;var o=View(400,16);var b=new AiBudgetLedger(o.OwnerId,o.Generation);b.ObserveBank(o.Credits);
            AiEconomicInvestmentPlanner.RememberDemand(o,p,b,AiEconomicInvestmentPlanner.Plan(o,p,AiProfile.Initial,Capacity(null),true,false));
            var lost=View(400,16,tick:945,factory:false);var history=new AiProductionDemand();history.Observe(lost,AiProfile.Initial);
            var capacity=history.Assess(lost,p,AiProfile.Initial,400);Assert.AreEqual("no existing live line",capacity.ScalingReason);
            var plan=AiEconomicInvestmentPlanner.Plan(lost,p,AiProfile.Initial,capacity,true,false,AiEconomicInvestmentPlanner.Demand(b));Assert.IsNull(plan);
            AiEconomicInvestmentPlanner.RememberDemand(lost,p,b,plan);Assert.IsNull(AiEconomicInvestmentPlanner.Demand(b));
        }
    }
}
