using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Presentation;
namespace Spacewars.Tests.EditMode
{
    public sealed class GaussTowerTests
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
        readonly List<PlayableDomain> owned=new List<PlayableDomain>();
        object Call(PlayableDomain d,string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
        PlayableDomain New(PlayableProfile profile=null){var d=new PlayableDomain(profile??PlayableProfile.Default,813,false);owned.Add(d);Call(d,"AddCredits",PlayableOwner.Player,10000d);Build(d,PlayableBuildingKind.Factory,5);return d;}
        PlayableSnapshot View(PlayableDomain d)=>d.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
        object Raw(PlayableDomain d,int id)=>((IDictionary)typeof(PlayableDomain).GetField("buildings",F).GetValue(d))[id];
        SentryTurretState Weapon(PlayableDomain d,int id)=>(SentryTurretState)Raw(d,id).GetType().GetField("Weapon").GetValue(Raw(d,id));
        int Build(PlayableDomain d,PlayableBuildingKind kind,int slot){Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"BuildAt",1,slot,kind,1,PlayableOwner.Player,null));Call(d,"AdvanceFoundations");Call(d,"AdvanceBuildings",100d);return View(d).Buildings.Single(b=>b.SlotId==slot).Id;}
        int Tower(PlayableDomain d){Build(d,PlayableBuildingKind.ScientificCenter,3);return Build(d,PlayableBuildingKind.GaussTower,1001);}
        int Enemy(PlayableDomain d,NavPoint at,PlayableEntityKind kind=PlayableEntityKind.Tank){int id=(int)Call(d,"SpawnUnit",at,PlayableOwner.Enemy,kind);if(kind!=PlayableEntityKind.Hawk)d.Navigation.Crowd.Stop(id,true);return id;}
        double Hp(PlayableDomain d,int id)=>View(d).Entities.Single(e=>e.Id==id).ExactHealth.Value;
        void Tick(PlayableDomain d,double dt){Call(d,"RefreshVision");Call(d,"AdvanceTurrets",dt);}
        [TearDown]public void Cleanup(){foreach(var d in owned){d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);}owned.Clear();}
        [Test]public void ScienceMustBeOwnedAndReadyAndExistingTowerSurvivesLoss()
        {
            var d=New();Assert.AreEqual(PlayableCommandStatus.Rejected,Call(d,"BuildAt",1,1001,PlayableBuildingKind.GaussTower,1,PlayableOwner.Player,null));
            Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"BuildAt",1,3,PlayableBuildingKind.ScientificCenter,1,PlayableOwner.Player,null));
            Assert.AreEqual(PlayableCommandStatus.Rejected,Call(d,"BuildAt",1,1001,PlayableBuildingKind.GaussTower,1,PlayableOwner.Player,null));
            Call(d,"AdvanceFoundations");Call(d,"AdvanceBuildings",100d);int tower=Build(d,PlayableBuildingKind.GaussTower,1001);
            int science=View(d).Buildings.Single(b=>b.Kind==PlayableBuildingKind.ScientificCenter).Id;Call(d,"Damage",science,100000);
            Assert.True(View(d).Buildings.Any(b=>b.Id==tower));Assert.AreEqual(PlayableCommandStatus.Rejected,Call(d,"BuildAt",1,1002,PlayableBuildingKind.GaussTower,1,PlayableOwner.Player,null));
            var at=View(d).Buildings.Single(b=>b.Id==tower).Position;int enemy=Enemy(d,new NavPoint(at.X,at.Z+8));Tick(d,1);Assert.Greater(Weapon(d,tower).ShotSequence,0);Assert.Less(Hp(d,enemy),PlayableProfile.Default.TankHealth);
        }
        [Test]public void EconomicsHealthRangeAndValidatedMetadataMatchAgreement()
        {
            var p=PlayableProfile.Default;Assert.AreEqual(2*TerritoryRules.Cost(p,PlayableBuildingKind.SentryTurret),TerritoryRules.Cost(p,PlayableBuildingKind.GaussTower));
            Assert.AreEqual(1.5*TerritoryRules.Health(p,PlayableBuildingKind.SentryTurret),TerritoryRules.Health(p,PlayableBuildingKind.GaussTower));
            Assert.Greater(p.GaussRange,p.ExplorerRange*p.TurretRangeMultiplier);Assert.Less(p.GaussRange,p.ShkvalBaseRange);Assert.AreEqual(4,p.GaussReloadSeconds);Assert.AreEqual(.7,p.GaussPierceRetention);
            var field=PlayableProfileMetadata.Fields.Single(f=>f.Path=="gauss.pierceRetention");var data=p.CopyData();NativeBalanceFields.Write(field,data,.6);CollectionAssert.AreNotEqual(WorldWire.Binding(p),WorldWire.Binding(PlayableProfile.Create(data)));Assert.Throws<ArgumentOutOfRangeException>(()=>NativeBalanceFields.Write(field,data,1.1));
        }
        [Test]public void OrderedPiercingAttenuatesAndDoesNotHitOffLineOrAir()
        {
            var d=New();int tower=Tower(d);var at=View(d).Buildings.Single(b=>b.Id==tower).Position;
            int a=Enemy(d,new NavPoint(at.X,at.Z+8));int b=Enemy(d,new NavPoint(at.X,at.Z+9.6));int c=Enemy(d,new NavPoint(at.X,at.Z+11.2));int off=Enemy(d,new NavPoint(at.X+3,at.Z+9));int air=Enemy(d,new NavPoint(at.X,at.Z+7),PlayableEntityKind.Hawk);
            double airHp=Hp(d,air);Tick(d,1);double damage=PlayableProfile.Default.TankHealth*.5;
            Assert.AreEqual(PlayableProfile.Default.TankHealth-damage,Hp(d,a),1e-8);Assert.AreEqual(PlayableProfile.Default.TankHealth-damage*.7,Hp(d,b),1e-8);Assert.AreEqual(PlayableProfile.Default.TankHealth-damage*.49,Hp(d,c),1e-8);Assert.AreEqual(PlayableProfile.Default.TankHealth,Hp(d,off));Assert.AreEqual(airHp,Hp(d,air));
            var shot=View(d).Sounds.Single(e=>e.Kind==PlayableSoundKind.Shot&&e.UnitId==tower);
            Assert.True(shot.Building);
        }
        [Test]public void FriendlyGroundBodyDoesNotStopTheBeamOrTakeDamage()
        {
            var d=New();int tower=Tower(d);var at=View(d).Buildings.Single(b=>b.Id==tower).Position;
            int enemy=Enemy(d,new NavPoint(at.X,at.Z+8));
            int ally=(int)Call(d,"SpawnUnit",new NavPoint(at.X,at.Z+5),PlayableOwner.Player,PlayableEntityKind.Tank);d.Navigation.Crowd.Stop(ally,true);
            Tick(d,1);Assert.AreEqual(1,Weapon(d,tower).ShotSequence);Assert.AreEqual(PlayableProfile.Default.TankHealth,Hp(d,ally));Assert.AreEqual(PlayableProfile.Default.TankHealth-PlayableProfile.Default.GaussDamage,Hp(d,enemy),1e-8);
            var shot=(GaussShotState)Raw(d,tower).GetType().GetField("Gauss").GetValue(Raw(d,tower));Assert.Greater(shot.End.Z,at.Z+8);CollectionAssert.AreEqual(new[]{enemy},shot.Targets);
        }
        private static PlayableProfile StartingProfile()=>new NativeBalanceStore(PlayableProfile.Default,
            Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json"),authoring:false,startOnRelease:true).Active;
        [Test]public void StartingProfileGaussPiercesLightAndHeavyAtItsRangeBoundary()
        {
            var d=New(StartingProfile());int tower=Tower(d);
            var at=View(d).Buildings.Single(b=>b.Id==tower).Position;
            int light=Enemy(d,new NavPoint(at.X,at.Z+9),PlayableEntityKind.Explorer);
            int heavy=Enemy(d,new NavPoint(at.X,at.Z+11));
            const double outsideDistance = 11.1, lateralOffset = 3;
            double longitudinalOffset = Math.Sqrt(outsideDistance * outsideDistance - lateralOffset * lateralOffset);
            int outside=Enemy(d,new NavPoint(at.X+lateralOffset,at.Z+longitudinalOffset));
            double lightHp=Hp(d,light);
            Assert.AreEqual(PlayableCommandStatus.InvalidTarget,d.Apply(new PlayableCommand(813,1,"player-1",PlayableCommandKind.Attack,new[]{tower},targetId:outside),out _));
            Assert.AreEqual(PlayableCommandStatus.Applied,d.Apply(new PlayableCommand(813,2,"player-1",PlayableCommandKind.Attack,new[]{tower},targetId:heavy),out _));
            Tick(d,1);
            var shot = View(d).Buildings.Single(b => b.Id == tower).Turret;
            Assert.That(shot.ShotSequence, Is.EqualTo(1));
            Assert.That(Hp(d,light),Is.EqualTo(lightHp-35).Within(1e-9));
            Assert.That(Hp(d,heavy),Is.EqualTo(110-36.8).Within(1e-9));
            Assert.That(Hp(d,outside),Is.EqualTo(110));
        }
        [TestCase(PlayableEntityKind.Igla,PlayableBuildingKind.SentryTurret,11d,10.5d,19d)]
        [TestCase(PlayableEntityKind.Shkval,PlayableBuildingKind.GaussTower,13d,11d,50d)]
        public void StartingProfileOrdinaryAttackStopsOutsideDefensiveRange(PlayableEntityKind attacker,
            PlayableBuildingKind defense,double range,double defenseRange,double expectedDamage)
        {
            var setup=new ProvingGroundSetup(StartingProfile());
            var site=setup.Profile.AuthoredMap.Sites(setup.Profile)[1];
            var plot=site.DefenseSlots(setup.Profile)[0];
            Assert.Null(setup.PlaceBuilding(1,defense,plot.Position));
            var d=new PlayableDomain(setup.Profile,813,setup.Configuration());owned.Add(d);
            var tower=View(d).Buildings.Single(b=>b.Kind==defense);
            var start=new NavPoint(tower.Position.X,tower.Position.Z+range+1);
            int shooter=(int)Call(d,"SpawnUnit",start,PlayableOwner.Player,attacker);
            Call(d,"SpawnUnit",new NavPoint(tower.Position.X-12,tower.Position.Z),PlayableOwner.Player,PlayableEntityKind.Tank);
            // The tank spots the tower from beyond the tower’s firing range.
            Assert.That(d.Apply(new PlayableCommand(813,1,"player-1",PlayableCommandKind.Attack,new[]{shooter},
                targetId:tower.Id),out var message),Is.EqualTo(PlayableCommandStatus.Applied),message);
            PlayableBuildingSnapshot Target()=>View(d).Buildings.Single(b=>b.Id==tower.Id);
            for(int tick=0;tick<240&&Target().Health==tower.Health;tick++)
            {
                // The synchronous authority fixture supplies the same detached route answers
                // that the running Player takes from its background navigation host.
                while(d.Navigation.Requests.TryDequeue(out var request))
                    Assert.True(d.Navigation.Answers.TryEnqueue(new NavigationAnswer(request,
                        new SharedFlowRouter(request.Geometry,request.Profile).FindPath(request.Start,request.Goal))));
                d.Step(1d/30);
            }
            var unit=View(d).Entities.Single(u=>u.Id==shooter);
            double distance=Math.Sqrt(Math.Pow(unit.Position.X-tower.Position.X,2)+Math.Pow(unit.Position.Z-tower.Position.Z,2));
            Assert.That(distance,Is.GreaterThan(defenseRange).And.LessThanOrEqualTo(range));
            Assert.That(Target().Health,Is.EqualTo(tower.Health-expectedDamage));
            Assert.That(Target().Turret.ShotSequence,Is.Zero);
            Assert.That(unit.Position,Is.Not.EqualTo(start));
        }

        [TestCase(11d,true)]
        [TestCase(11.1d,false)]
        public void StartingProfileIglaOpeningRangeMatchesItsBeam(double distance,bool hitsWithoutMoving)
        {
            var d=New(StartingProfile());
            var shooter=new NavPoint(-18,10);
            int gun=(int)Call(d,"SpawnUnit",shooter,PlayableOwner.Player,PlayableEntityKind.Igla);
            int target=Enemy(d,new NavPoint(shooter.X+distance,shooter.Z));
            Assert.That(d.Apply(new PlayableCommand(813,1,"player-1",PlayableCommandKind.Attack,new[]{gun},
                targetId:target),out _),Is.EqualTo(PlayableCommandStatus.Applied));
            for(int tick=0;tick<90&&Hp(d,target)==110;tick++)
            {
                Call(d,"RefreshVision");Call(d,"AdvanceCombat",1d/30);
            }
            Assert.That(Hp(d,target),Is.EqualTo(hitsWithoutMoving?81.5:110));
            Assert.That(View(d).Entities.Single(u=>u.Id==gun).Position,Is.EqualTo(shooter));
        }

        [TestCase(false,6d,false,0d)]
        [TestCase(true,6d,false,20d)]
        [TestCase(true,6d,true,13.3d)]
        [TestCase(true,11.1d,false,0d)]
        public void StartingProfileIglaPiercingRespectsMixedArmourAndTwoTargetLimit(bool researched,
            double secondDistance,bool heavyFirst,double secondDamage)
        {
            var setup=new ProvingGroundSetup(StartingProfile());
            if(researched)setup.SetResearch(0,PlayableResearchKind.IglaPiercing,true);
            var d=new PlayableDomain(setup.Profile,813,setup.Configuration());owned.Add(d);
            var origin=new NavPoint(-18,10);
            int gun=(int)Call(d,"SpawnUnit",origin,PlayableOwner.Player,PlayableEntityKind.Igla);
            int first=Enemy(d,new NavPoint(origin.X+3,origin.Z),
                heavyFirst?PlayableEntityKind.Tank:PlayableEntityKind.Explorer);
            int second=Enemy(d,new NavPoint(origin.X+secondDistance,origin.Z),
                heavyFirst?PlayableEntityKind.Explorer:PlayableEntityKind.Tank);
            int third=secondDistance<9?Enemy(d,new NavPoint(origin.X+9,origin.Z)):0;
            double firstHp=Hp(d,first),secondHp=Hp(d,second);
            Assert.That(d.Apply(new PlayableCommand(813,1,"player-1",PlayableCommandKind.Attack,new[]{gun},
                targetId:first),out var message),Is.EqualTo(PlayableCommandStatus.Applied),message);
            for(int tick=0;tick<90&&Hp(d,first)==firstHp;tick++)d.Step(1d/30);
            var needle=View(d).Entities.Single(e=>e.Id==gun);
            Assert.That(needle.Piercing,Is.EqualTo(researched));
            Assert.That(needle.Upgraded,Is.False);
            Assert.That(Hp(d,first),Is.EqualTo(firstHp-(heavyFirst?28.5:19)).Within(1e-9));
            Assert.That(Hp(d,second),Is.EqualTo(secondHp-secondDamage).Within(1e-9));
            if(third!=0)Assert.That(Hp(d,third),Is.EqualTo(110));
            Assert.That(needle.IglaBeam.HasValue,Is.True);
            Assert.That(needle.IglaBeam.Value.X-origin.X,Is.LessThanOrEqualTo(11));
            var estimate=PlayableUnitRules.Weapon(setup.Profile,needle,DamageTarget.Ground,
                armour:heavyFirst?TargetArmour.Heavy:TargetArmour.Light,
                piercedArmour:secondDistance<=11?(heavyFirst?TargetArmour.Light:TargetArmour.Heavy):(TargetArmour?)null);
            Assert.That(estimate.SecondaryHit,Is.EqualTo(secondDamage));
        }

        [Test]
        public void StartingProfileShkvalSeparatesDirectAndGroundSplash()
        {
            var setup=new ProvingGroundSetup(StartingProfile());
            var d=new PlayableDomain(setup.Profile,813,setup.Configuration());owned.Add(d);
            int gun=(int)Call(d,"SpawnUnit",new NavPoint(-18,10),PlayableOwner.Player,PlayableEntityKind.Shkval);
            int direct=Enemy(d,new NavPoint(-7,10));
            int light=Enemy(d,new NavPoint(-7,11.4),PlayableEntityKind.Explorer);
            int aircraft=Enemy(d,new NavPoint(-7,10),PlayableEntityKind.Hawk);
            double lightBefore=Hp(d,light),airBefore=Hp(d,aircraft);
            Assert.That(d.Apply(new PlayableCommand(813,1,"player-1",PlayableCommandKind.Attack,new[]{gun},
                targetId:direct),out var message),Is.EqualTo(PlayableCommandStatus.Applied),message);
            for(int tick=0;tick<180&&Hp(d,direct)==110;tick++)d.Step(1d/30);
            Assert.That(Hp(d,direct),Is.EqualTo(70));
            Assert.That(Hp(d,light),Is.EqualTo(lightBefore-24));
            Assert.That(Hp(d,aircraft),Is.EqualTo(airBefore));
        }

        [Test]
        public void StartingProfileSkatCosts150AndRepairsFourHpPerSecondAtSixMetres()
        {
            var setup=new ProvingGroundSetup(StartingProfile());
            var d=new PlayableDomain(setup.Profile,813,setup.Configuration());owned.Add(d);
            int drone=(int)Call(d,"SpawnUnit",new NavPoint(-18,10),PlayableOwner.Player,PlayableEntityKind.Skat);
            int tank=(int)Call(d,"SpawnUnit",new NavPoint(-12,10),PlayableOwner.Player,PlayableEntityKind.Tank);
            Call(d,"Damage",tank,20);
            Call(d,"RefreshVision");
            Assert.That(d.Apply(new PlayableCommand(813,1,"player-1",PlayableCommandKind.RepairTarget,new[]{drone},
                targetId:tank),out var message),Is.EqualTo(PlayableCommandStatus.Applied),message);
            Call(d,"AdvanceRepairDrones",1d);
            Assert.That(Hp(d,tank),Is.EqualTo(94).Within(1e-9));
            Assert.That(PlayableUnitRules.Cost(setup.Profile,PlayableEntityKind.Skat),Is.EqualTo(150));
            Assert.That(View(d).Population.Living,Is.EqualTo(setup.Profile.TankPopulationCost+3));
        }

        [Test]public void StartingProfileGaussKillsFullVeprWithThirdShot()
        {
            var d=New(StartingProfile());int tower=Tower(d);
            var at=View(d).Buildings.Single(b=>b.Id==tower).Position;
            int enemy=Enemy(d,new NavPoint(at.X,at.Z+10));
            Tick(d,1);
            Assert.That(Hp(d,enemy),Is.EqualTo(57.5));
            Tick(d,3);
            Assert.That(Hp(d,enemy),Is.EqualTo(5));
            Tick(d,3);
            Assert.False(View(d).Entities.Any(e=>e.Id==enemy));
        }
        [Test]public void TwoHitsKillTankAndTargetChangeCannotResetFourSecondCooldown()
        {
            var d=New();int tower=Tower(d);var at=View(d).Buildings.Single(b=>b.Id==tower).Position;int enemy=Enemy(d,new NavPoint(at.X,at.Z+8));Tick(d,1);
            Assert.AreEqual(PlayableProfile.Default.TankHealth*.5,Hp(d,enemy),1e-8);int shots=Weapon(d,tower).ShotSequence;
            int other=Enemy(d,new NavPoint(at.X+3,at.Z+7));Assert.AreEqual(PlayableCommandStatus.Applied,d.Apply(new PlayableCommand(813,1,"player-1",PlayableCommandKind.Attack,new[]{tower},targetId:other),out _));
            Tick(d,3.9);Assert.AreEqual(shots,Weapon(d,tower).ShotSequence);
            Assert.AreEqual(PlayableCommandStatus.Applied,d.Apply(new PlayableCommand(813,2,"player-1",PlayableCommandKind.Attack,new[]{tower},targetId:enemy),out _));Tick(d,.1);
            Assert.AreEqual(shots+1,Weapon(d,tower).ShotSequence);Assert.False(View(d).Entities.Any(e=>e.Id==enemy));
        }
        [Test]public void RetainsFirstTargetRejectsAirAndMovementAndChoosesNearestAfterLoss()
        {
            var d=New();int tower=Tower(d);var at=View(d).Buildings.Single(b=>b.Id==tower).Position;int first=Enemy(d,new NavPoint(at.X,at.Z+8));Tick(d,1);
            int nearer=Enemy(d,new NavPoint(at.X+3,at.Z+4));int air=Enemy(d,new NavPoint(at.X,at.Z+5),PlayableEntityKind.Hawk);Tick(d,.1);Assert.AreEqual(first,Weapon(d,tower).Target);
            Assert.AreEqual(PlayableCommandStatus.InvalidTarget,d.Apply(new PlayableCommand(813,1,"player-1",PlayableCommandKind.Attack,new[]{tower},targetId:air),out _));
            Assert.AreEqual(PlayableCommandStatus.Rejected,d.Apply(new PlayableCommand(813,2,"player-1",PlayableCommandKind.Move,new[]{tower},new NavPoint(at.X+4,at.Z)),out _));
            Call(d,"Damage",first,100000);Tick(d,.1);Assert.AreEqual(nearer,Weapon(d,tower).Target);
        }
        [Test]public void SaveDuringImpulseAndReloadContinuesExactly()
        {
            var d=New();int tower=Tower(d);var at=View(d).Buildings.Single(b=>b.Id==tower).Position;Enemy(d,new NavPoint(at.X,at.Z+8));Tick(d,1);
            var bytes=d.CaptureWorldBytes(7,"gauss-current");var restored=PlayableDomain.RestoreWorldBytes(bytes,PlayableProfile.Default,7,"gauss-current");owned.Add(restored);CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"gauss-current"));
            for(int i=0;i<12;i++){d.Step(1d/30);restored.Step(1d/30);CollectionAssert.AreEqual(d.CaptureWorldBytes(7,"gauss-current"),restored.CaptureWorldBytes(7,"gauss-current"));}
        }
        [Test]public void DefensePlotAndGamepadBuildUnlockUseSameRules()
        {
            var d=New();Assert.False(OfflinePadWorldActions.Build(View(d),PlayableProfile.Default,1,1001,false).Single(a=>a.Sector.Id.EndsWith("GaussTower")).Sector.Enabled);
            Tower(d);Assert.AreEqual(PlayableCommandStatus.InvalidTarget,Call(d,"BuildAt",1,1,PlayableBuildingKind.GaussTower,1,PlayableOwner.Player,null));
            var setup=new ProvingGroundSetup(PlayableProfile.Default);var site=setup.Profile.AuthoredMap.Sites(setup.Profile).First(s=>s.Id==1);Assert.IsNull(setup.PlaceBuilding(0,PlayableBuildingKind.GaussTower,site.DefenseSlots(setup.Profile)[0].Position));
        }
    }
}
