using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
namespace Spacewars.Tests.EditMode
{
    public sealed class RepairTowerTests
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
        readonly List<PlayableDomain> owned=new List<PlayableDomain>();
        object Call(PlayableDomain d,string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
        PlayableDomain New(PlayableProfile profile=null){var d=new PlayableDomain(profile??PlayableProfile.Default,813,false);owned.Add(d);Call(d,"AddCredits",PlayableOwner.Player,10000d);return d;}
        PlayableSnapshot View(PlayableDomain d)=>d.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
        PlayableBuildingSnapshot Tower(PlayableDomain d,int id)=>View(d).Buildings.Single(b=>b.Id==id);
        int Build(PlayableDomain d,int slot=1001){Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"BuildAt",1,slot,PlayableBuildingKind.RepairTower,1,PlayableOwner.Player,null));Call(d,"AdvanceFoundations");Call(d,"AdvanceBuildings",100d);return View(d).Buildings.Single(b=>b.SlotId==slot).Id;}
        int Unit(PlayableDomain d,NavPoint at,int damage,PlayableEntityKind kind=PlayableEntityKind.Tank,PlayableOwner owner=PlayableOwner.Player){int id=(int)Call(d,"SpawnUnit",at,owner,kind);if(kind!=PlayableEntityKind.Hawk)d.Navigation.Crowd.Stop(id,true);if(damage>0)Call(d,"Damage",id,damage);return id;}
        void Heal(PlayableDomain d,double seconds)=>Call(d,"AdvanceRepairTowers",seconds);
        double Hp(PlayableDomain d,int id)=>View(d).Entities.Single(u=>u.Id==id).ExactHealth.Value;
        [TearDown]public void Cleanup(){foreach(var d in owned){d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);}owned.Clear();}
        [Test]
        public void IndependentLabTermsSurviveCurrentWorldRestore()
        {
            var data=PlayableProfile.Default.CopyData();
            PlayableProfileMetadata.ProjectIndependentLabStats(data);
            data.turretRange=5;
            data.repairTowerRange=7;
            data.gaussCreditCost=475;
            data.hawkVision=19;
            data.shkvalBaseBlastRadius=1.05;
            data.orbitalMineEnemyClearanceMeters=5.4;
            var profile=PlayableProfile.Create(data);
            var domain=new PlayableDomain(profile,813,false);
            owned.Add(domain);
            Call(domain,"AddCredits",PlayableOwner.Player,10000d);
            int id=Build(domain);
            var at=Tower(domain,id).Position;
            int target=Unit(domain,new NavPoint(at.X+6,at.Z),20,PlayableEntityKind.Tank);
            double initial=Hp(domain,target);
            Heal(domain,.25);
            Assert.AreEqual(initial+1,Hp(domain,target),1e-9);
            var bytes=domain.CaptureWorldBytes(7,"independent-lab");
            var restored=PlayableDomain.RestoreWorldBytes(bytes,profile,7,"independent-lab");
            owned.Add(restored);
            CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"independent-lab"));
            Heal(domain,.25);
            Heal(restored,.25);
            Assert.AreEqual(Hp(domain,target),Hp(restored,target));
        }

        [Test]
        public void ReleasedTowerRepairsFiveHpInOneSecond()
        {
            var store=new NativeBalanceStore(PlayableProfile.Default,
                Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json"),authoring:false,startOnRelease:true);
            Assert.IsNull(store.ReleaseProblem,store.Problem);
            var domain=New(store.Active);
            store.Select(NativeBalanceStore.DefaultId,29);
            Assert.AreEqual(4,store.Active.RepairTowerHealthPerSecond);
            Assert.AreEqual(3,store.Active.SkatRepairRate);
            Assert.AreEqual(200,store.Active.SkatCreditCost);
            int tower=Build(domain);
            var position=Tower(domain,tower).Position;
            int target=Unit(domain,new NavPoint(position.X+3,position.Z),20);
            double initial=Hp(domain,target);
            Heal(domain,1);
            Assert.AreEqual(initial+5,Hp(domain,target),1e-9);
        }

        [TestCase(PlayableEntityKind.Tank)][TestCase(PlayableEntityKind.Hawk)]
        public void FixedRateContinuesUnderFireAndNeverOverheals(PlayableEntityKind kind)
        {
            var d=New();int tower=Build(d);var at=Tower(d,tower).Position;int target=Unit(d,new NavPoint(at.X+3,at.Z),20,kind);
            double initial=Hp(d,target);Heal(d,.25);Assert.AreEqual(initial+1,Hp(d,target),1e-9);
            Call(d,"Damage",tower,10);Call(d,"Damage",target,5);Heal(d,1);Assert.AreEqual(initial,Hp(d,target),1e-9,"+1-5+4 regardless of incoming fire");
            Heal(d,100);Assert.AreEqual(View(d).Entities.Single(u=>u.Id==target).MaxHealth,Hp(d,target));Assert.Zero(Tower(d,tower).Healing.TargetId);
        }
        [Test]public void ConcreteScalesCurrentAndFutureTowerHealthWhileWeaponResearchNeverChangesHealing()
        {
            var p=PlayableProfile.Default;var d=New();int tower=Build(d);
            Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"BuildAt",1,5,PlayableBuildingKind.Factory,1,PlayableOwner.Player,null));Call(d,"AdvanceFoundations");Call(d,"AdvanceBuildings",100d);
                Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"BuildAt",1,3,PlayableBuildingKind.ScientificCenter,1,PlayableOwner.Player,null));
            Call(d,"AdvanceFoundations");Call(d,"AdvanceBuildings",100d);
            int science=View(d).Buildings.Single(b=>b.Kind==PlayableBuildingKind.ScientificCenter).Id;
            void Research(PlayableResearchKind kind){Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"QueueResearch",science,PlayableOwner.Player,kind,null));Call(d,"AdvanceResearch",1000d);}
            Call(d,"Damage",tower,40);var before=Tower(d,tower);double ratio=1+p.ReinforcedConcreteBonusPercent/100;
            Research(PlayableResearchKind.ReinforcedConcrete);var reinforced=Tower(d,tower);
            Assert.AreEqual(before.MaxHealth*ratio,reinforced.MaxHealth,1e-9);
            Assert.AreEqual(Math.Ceiling(before.Health*ratio),reinforced.Health,"Concrete preserves the current health fraction.");
            int future=Build(d,1002);Assert.AreEqual(reinforced.MaxHealth,Tower(d,future).MaxHealth);Assert.AreEqual(reinforced.MaxHealth,Tower(d,future).Health);
            var at=reinforced.Position;int target=Unit(d,new NavPoint(at.X+3,at.Z),80);double initial=Hp(d,target);
            Heal(d,1);Assert.AreEqual(initial+4,Hp(d,target),1e-9);
            Research(PlayableResearchKind.ScientificCenterUpgrade);
            foreach(var kind in new[]{PlayableResearchKind.ImprovedWeaponSystems,PlayableResearchKind.AdvancedWeaponSystems})
            {
                Research(kind);double hp=Hp(d,target);Heal(d,1);Assert.AreEqual(hp+4,Hp(d,target),1e-9,"Weapon research cannot change the repair rate, including overlapping tower coverage.");
                Assert.IsNull(Tower(d,tower).Turret,"Repair tower never acquires a weapon.");Assert.AreEqual(reinforced.MaxHealth,Tower(d,tower).MaxHealth);
            }
        }
        [Test]public void InitialPriorityUsesPercentageAndExistingLockSurvivesWorseEntrant()
        {
            var d=New();int tower=Build(d);var at=Tower(d,tower).Position;
            // Health ratios are authoritative even when absolute missing HP ranks differently.
            int tank=Unit(d,new NavPoint(at.X+3,at.Z),60);int explorer=Unit(d,new NavPoint(at.X+3,at.Z+2),PlayableProfile.Default.ExplorerHealth-10,PlayableEntityKind.Explorer);
            Heal(d,.01);Assert.AreEqual(explorer,Tower(d,tower).Healing.TargetId);
            int worse=Unit(d,new NavPoint(at.X+3,at.Z-2),99);Heal(d,.01);Assert.AreEqual(explorer,Tower(d,tower).Healing.TargetId);
            Call(d,"Damage",explorer,10000);Heal(d,.01);Assert.AreEqual(worse,Tower(d,tower).Healing.TargetId);
        }
        [Test]public void FirstEntrantLocksThenExitSelectsLowestPercentage()
        {
            var d=New();int tower=Build(d);var at=Tower(d,tower).Position;Heal(d,.01);
            int first=Unit(d,new NavPoint(at.X+3,at.Z),10);Heal(d,.01);
            int worse=Unit(d,new NavPoint(at.X+3,at.Z+2),80);Heal(d,.01);Assert.AreEqual(first,Tower(d,tower).Healing.TargetId);
            d.Navigation.Crowd.Units.Single(u=>u.Id==first).Position=new NavPoint(at.X+40,at.Z);
            Heal(d,.01);Assert.AreEqual(worse,Tower(d,tower).Healing.TargetId);
        }
        [Test]public void ExistingHigherIdLockSurvivesAndBothTowerHealsStack()
        {
            var d=New();int low=Build(d),high=Build(d,1002);var a=Tower(d,low).Position;var b=Tower(d,high).Position;
            int target=Unit(d,new NavPoint((a.X+b.X)/2,(a.Z+b.Z)/2),50);
            var rows=(System.Collections.IDictionary)typeof(PlayableDomain).GetField("buildings",F).GetValue(d);
            rows[high].GetType().GetField("Healing").SetValue(rows[high],new RepairTowerState{Target=target,Initialized=true});
            double before=Hp(d,target);Heal(d,1);Assert.AreEqual(before+8,Hp(d,target),1e-9);Assert.AreEqual(target,Tower(d,high).Healing.TargetId);Assert.AreEqual(target,Tower(d,low).Healing.TargetId);
            Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"SellBuilding",high,PlayableOwner.Player,null));Heal(d,.25);Assert.AreEqual(target,Tower(d,low).Healing.TargetId);Assert.Zero(Tower(d,high).Healing.TargetId);
        }
        [Test]public void OwnBuildingUnderFireAndDefensePlotEconomicContract()
        {
            var d=New();Assert.AreEqual(PlayableCommandStatus.InvalidTarget,Call(d,"BuildAt",1,1,PlayableBuildingKind.RepairTower,1,PlayableOwner.Player,null));int tower=Build(d);var at=Tower(d,tower).Position;
            Unit(d,new NavPoint(at.X+3,at.Z),50,owner:PlayableOwner.Enemy);Call(d,"Damage",1,50);int before=Tower(d,1).Health;Heal(d,1);Assert.AreEqual(1,Tower(d,tower).Healing.TargetId);Assert.AreEqual(before+4,Tower(d,1).Health);
            var p=PlayableProfile.Default;Assert.AreEqual(TerritoryRules.Cost(p,PlayableBuildingKind.SentryTurret),TerritoryRules.Cost(p,PlayableBuildingKind.RepairTower));Assert.AreEqual(TerritoryRules.Duration(p,PlayableBuildingKind.SentryTurret),TerritoryRules.Duration(p,PlayableBuildingKind.RepairTower));
            Call(d,"Damage",1,10000);Assert.False(View(d).Buildings.Any(b=>b.Id==tower));
        }
        [Test]
        public void PaidRepairBillsOnlyTheRemainderAfterFreeBuildingRepair()
        {
            var d = New();
            int tower = Build(d);
            Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"BuildAt",1,1,
                PlayableBuildingKind.Factory,1,PlayableOwner.Player,null));
            Call(d,"AdvanceFoundations");
            Call(d,"AdvanceBuildings",100d);
            var factory = View(d).Buildings.Single(b => b.Kind == PlayableBuildingKind.Factory);
            Call(d,"Damage",factory.Id,25);
            // Isolate credit settlement from the existing damage lockout contract.
            var rows = (System.Collections.IDictionary)typeof(PlayableDomain).GetField("buildings",F).GetValue(d);
            var building = rows[factory.Id];
            building.GetType().GetField("LastDamageTime").SetValue(building,null);
            Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"StartRepair",factory.Id,PlayableOwner.Player,null));
            double credits = (double)Call(d,"Balance",PlayableOwner.Player);
            double maximum = factory.MaxHealth;
            double missing = maximum - Tower(d,factory.Id).Health;
            Heal(d,(missing-1)/PlayableProfile.Default.RepairTowerHealthPerSecond);
            Assert.AreEqual(factory.Id,Tower(d,tower).Healing.TargetId);
            Call(d,"AdvanceBuildingLifecycle",1d);
            Assert.AreEqual(maximum,Tower(d,factory.Id).Health);
            double rate = TerritoryRules.Cost(PlayableProfile.Default,factory.Kind)*PlayableProfile.Default.BuildingRepairCostRatio/maximum;
            Assert.AreEqual(rate,credits-(double)Call(d,"Balance",PlayableOwner.Player),1e-8);
            Assert.False(Tower(d,factory.Id).PrivateState.Lifecycle.Repairing);
        }

        [Test]public void CurrentSaveRetainsFractionalHealingTargetAndExactContinuation()
        {
            var d=New();int tower=Build(d);var at=Tower(d,tower).Position;Unit(d,new NavPoint(at.X+3,at.Z),50);d.Step(1d/30);
            var bytes=d.CaptureWorldBytes(7,"repair-current");var restored=PlayableDomain.RestoreWorldBytes(bytes,PlayableProfile.Default,7,"repair-current");owned.Add(restored);
            CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"repair-current"));
            for(int i=0;i<12;i++){d.Step(1d/30);restored.Step(1d/30);CollectionAssert.AreEqual(d.CaptureWorldBytes(7,"repair-current"),restored.CaptureWorldBytes(7,"repair-current"));}
        }
        [Test]public void RateHasValidatedLabMetadataAndCurrentWorldBinding()
        {
            var p=PlayableProfile.Default;Assert.AreEqual(4,p.RepairTowerHealthPerSecond);
            var field=PlayableProfileMetadata.Fields.Single(f=>f.Path=="repairTower.healthPerSecond");var data=p.CopyData();NativeBalanceFields.Write(field,data,5);
            CollectionAssert.AreNotEqual(WorldWire.Binding(p),WorldWire.Binding(PlayableProfile.Create(data)));
            Assert.Throws<ArgumentOutOfRangeException>(()=>NativeBalanceFields.Write(field,data,-1));data.repairTowerHealthPerSecond=-1;Assert.Throws<ArgumentException>(()=>PlayableProfile.Create(data));
        }
        [Test]public void ProvingPreparationAllowsRepairTowerAndKeepsPadBinding()
        {
            var p=PlayableProfile.Create(PlayableProfile.Default.CopyData(),new ProvingGroundMap());var setup=new ProvingGroundSetup(p);var site=p.AuthoredMap.Sites(p).First(s=>s.Id==1);var pad=site.DefenseSlots(p)[0];
            Assert.IsNull(setup.PlaceBuilding(0,PlayableBuildingKind.RepairTower,pad.Position));Assert.AreEqual(pad.Id,setup.Buildings.Single().SlotId);Assert.DoesNotThrow(()=>setup.Configuration());
        }
    }
}
