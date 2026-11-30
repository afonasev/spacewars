using System;
using System.IO;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Tests.EditMode
{
    public sealed class AiWeaponDamageTests
    {
        private static PlayableEntitySnapshot Unit(PlayableEntityKind kind,bool upgraded=false,bool rockets=false,
            int level=0,int id=1)=>new PlayableEntitySnapshot(id,PlayableOwner.Player,kind,default,
                PlayableUnitRules.Health(PlayableProfile.Default,kind),false,0,0,0,upgraded:upgraded,
                rocketLauncher:rockets,weaponSystemsLevel:level);

        [Test]
        public void ReleaseProfileHeadquartersEstimateUsesDirectDamage()
        {
            var store=new NativeBalanceStore(PlayableProfile.Default,
                Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json"),authoring:false,startOnRelease:true);
            var p=store.Active;
            Assert.AreEqual(NativeBalanceStore.DefaultId,store.SelectedId);
            Assert.AreEqual(store.SelectedVersion,p.Revision);
            var shkval=Unit(PlayableEntityKind.Shkval);
            var target=new PlayableBuildingSnapshot(61,PlayableOwner.Enemy,PlayableBuildingKind.Headquarters,
                default,601,1,0,0,default,exactHealth:600.4);
            double seconds=AiHeadquartersRace.TimeToDestroy(p,target,new[]{shkval},_=>0);
            Assert.That(p.Revision,Is.GreaterThanOrEqualTo(27));
            double damage=50;
            Assert.That(PlayableUnitRules.Weapon(p,shkval,DamageTarget.Building).Hit,Is.EqualTo(damage));
            Assert.That(seconds,Is.EqualTo(600.4*p.ShkvalFireIntervalMs/1000/damage).Within(1e-9));
        }

        [Test]
        public void StartingProfileDistinguishesArmourFromTargetMobilityAndWeaponMode()
        {
            var store=new NativeBalanceStore(PlayableProfile.Default,
                Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json"),authoring:false,startOnRelease:true);
            Assert.That(store.ReleaseProblem,Is.Null);
            var p=store.Active;
            Assert.That(PlayableUnitRules.Weapon(p,Unit(PlayableEntityKind.Explorer),DamageTarget.Air,armour:TargetArmour.Light).Hit,Is.EqualTo(2.5));
            Assert.That(PlayableUnitRules.Weapon(p,Unit(PlayableEntityKind.Explorer,rockets:true),DamageTarget.Air,armour:TargetArmour.Light).Hit,Is.EqualTo(6));
            Assert.That(PlayableUnitRules.Weapon(p,Unit(PlayableEntityKind.Igla),DamageTarget.Ground,armour:TargetArmour.Heavy).Hit,Is.EqualTo(28.5));
            Assert.That(PlayableUnitRules.Weapon(p,Unit(PlayableEntityKind.Igla),DamageTarget.Building).Hit,Is.EqualTo(19));
            var shkval=Unit(PlayableEntityKind.Shkval);
            Assert.That(PlayableUnitRules.Weapon(p,shkval,DamageTarget.Ground,armour:TargetArmour.Light,splash:true).Hit,Is.EqualTo(24));
            Assert.That(PlayableUnitRules.Weapon(p,shkval,DamageTarget.Building,splash:true).Hit,Is.EqualTo(16));
            Assert.That(PlayableUnitRules.Weapon(p,shkval,DamageTarget.Air,armour:TargetArmour.Light,splash:true).Hit,Is.Zero);
            var hawk=new PlayableEntitySnapshot(2,PlayableOwner.Player,PlayableEntityKind.Hawk,default,100,false,0,0,0,warheads:true);
            Assert.That(PlayableUnitRules.Weapon(p,hawk,DamageTarget.Air,armour:TargetArmour.Heavy).Hit,Is.EqualTo(12.5));
            Assert.That(PlayableUnitRules.Weapon(p,hawk,DamageTarget.Building).Hit,Is.EqualTo(10));
            store.Select(NativeBalanceStore.DefaultId,26);
            Assert.That(store.Active.TypedCombat,Is.False);
            Assert.That(store.Active.TankChassisHealthBonusPercent,Is.EqualTo(20));
        }

        [TestCase(13,91)]
        [TestCase(35,7)]
        public void HeadquartersRaceUsesIglaAndResearchAndExcludesUnarmedAircraft(int direct,int splash)
        {
            var data=PlayableProfile.Default.CopyData();
            data.shkvalDirectHitDamage=direct;
            data.shkvalDamage=splash;
            data.shkvalFireIntervalMs=4000;
            data.shkvalGuidanceFireIntervalMultiplier=.5;
            data.iglaDamage=9;
            data.iglaReload=2;
            data.weaponSystemsLevel1BonusPercent=10;
            data.weaponSystemsLevel2BonusPercent=20;
            data.weaponSystemsLevel3BonusPercent=25;
            data.damageRoundingStep=.1;
            var p=PlayableProfile.Create(data);
            var target=new PlayableBuildingSnapshot(61,PlayableOwner.Enemy,PlayableBuildingKind.Headquarters,
                default,600,1,0,0,default);
            var force=new[]{Unit(PlayableEntityKind.Shkval,true,level:3),Unit(PlayableEntityKind.Igla,id:2),
                Unit(PlayableEntityKind.Skat,id:3)};
            double shkval=Math.Round(direct*1.25,1,MidpointRounding.AwayFromZero)/2;
            double seconds=AiHeadquartersRace.TimeToDestroy(p,target,force,u=>u.Id==2?4:0);
            Assert.That(seconds,Is.EqualTo(4+(600-4*shkval)/(shkval+4.5)).Within(1e-9));
            Assert.That(PlayableUnitRules.Weapon(p,force[0],DamageTarget.Ground,splash:true).Hit,
                Is.EqualTo(Math.Round(splash*1.25,1,MidpointRounding.AwayFromZero)).Within(1e-9));
            Assert.That(AiHeadquartersRace.TimeToDestroy(p,target,new[]{force[2]},_=>0),Is.EqualTo(double.PositiveInfinity));
            Assert.That(PlayableUnitRules.Weapon(p,force[1],DamageTarget.Air).Dps,Is.Zero);
        }

        [Test]
        public void HeadquartersAssessmentCountsIglaOnBothSidesOfTheRace()
        {
            var p=PlayableProfile.Default;
            var ownSite=new NavPoint(-20,0);
            var enemySite=new NavPoint(20,0);
            var striker=new PlayableEntitySnapshot(1,PlayableOwner.Player,PlayableEntityKind.Igla,
                enemySite,90,false,61,0,0,new PlayableTacticalOrderSnapshot(1,PlayableOwner.Player,71,1,1,
                    PlayableTacticalOrderKind.Attack,enemySite,61));
            var raider=new PlayableEntitySnapshot(2,PlayableOwner.Enemy,PlayableEntityKind.Igla,ownSite,90,false,60,0,0);
            var headquarters=new[]
            {
                new PlayableBuildingSnapshot(60,PlayableOwner.Player,PlayableBuildingKind.Headquarters,ownSite,120,1,0,0,default),
                new PlayableBuildingSnapshot(61,PlayableOwner.Enemy,PlayableBuildingKind.Headquarters,enemySite,40,1,0,0,default)
            };
            var vision=new PlayableVision(0,64,64,1,1);
            vision.Refresh(new[]{new VisionSource(default,60)},Array.Empty<KnownBuilding>());
            var observation=PlayableAiObservation.From(new PlayableSnapshot(p.ProfileId,p.Revision,71,7,10,10,
                RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,100,null,new[]{striker,raider},headquarters,
                Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                vision:vision.Snapshot(),activeProfile:p),AiDifficulty.Expert);
            var ai=AiProfile.Initial;
            var knowledge=new AiKnowledgeTracker(observation.OwnerId,observation.Generation);
            knowledge.Observe(observation,ai);
            var race=AiHeadquartersRace.Assess(observation,p,ai,AiDifficulty.Expert,knowledge.Capture(),new[]{raider});
            Assert.That(race,Is.Not.Null);
            Assert.That(race.Continue,Is.True);
            Assert.That(race.Strike,Is.EquivalentTo(new[]{1}));
            Assert.That(race.Raiders,Is.EqualTo(new[]{2}));
        }

        [Test]
        public void ExplorerWeaponUsesReplacementAndTargetSpecificCycleAndRange()
        {
            var data=PlayableProfile.Default.CopyData();
            data.explorerDamage=3;
            data.explorerAssaultBurstSize=7;
            data.explorerBurstPauseMs=1000;
            data.explorerBurstShotIntervalMs=200;
            data.explorerRocketDamage=13;
            data.explorerRocketGroundInterval=.5;
            data.explorerRocketGroundReload=2;
            data.explorerRocketAirInterval=.2;
            data.explorerRocketAirReload=.8;
            data.explorerRocketGroundRange=11;
            data.explorerRocketAirRange=17;
            data.weaponSystemsLevel2BonusPercent=50;
            var p=PlayableProfile.Create(data);
            var guns=PlayableUnitRules.Weapon(p,Unit(PlayableEntityKind.Explorer,true,level:2),DamageTarget.Ground);
            Assert.That(guns.Dps,Is.EqualTo(7*4.5/2.2).Within(1e-9));
            var launcher=Unit(PlayableEntityKind.Explorer,true,true,2);
            var building=PlayableUnitRules.Weapon(p,launcher,DamageTarget.Building);
            var air=PlayableUnitRules.Weapon(p,launcher,DamageTarget.Air);
            Assert.That(building.Dps,Is.EqualTo(39/2.5).Within(1e-9));
            Assert.That(air.Dps,Is.EqualTo(39).Within(1e-9));
            Assert.That(building.Range,Is.EqualTo(11));
            Assert.That(air.Range,Is.EqualTo(17));
            var units=new[]{launcher};
            var ai=AiProfile.Initial;
            double expected=39/2.5*ai.Value("utility.forceHorizonSeconds");
            Assert.That(AiDefensePlanner.Force(units,p,ai),Is.EqualTo(expected).Within(1e-9));
            Assert.That(AiDefensePlanner.ForceAgainst(units,p,ai,DamageTarget.Air),
                Is.EqualTo(39*ai.Value("utility.forceHorizonSeconds")).Within(1e-9));
            Assert.That(AiDefensePlanner.ForceAgainst(new[]{Unit(PlayableEntityKind.Tank)},p,ai,DamageTarget.Air),Is.Zero);
        }

        [Test]
        public void StaticDefenseUsesItsOwnProfileAndWeaponResearch()
        {
            var data=PlayableProfile.Default.CopyData();
            data.tankWeaponDamage=99;
            data.explorerDamage=99;
            data.gaussDamage=37;
            data.gaussReloadSeconds=4;
            data.turretDamage=9;
            data.turretBurstSize=3;
            data.turretBurstShotIntervalMs=500;
            data.turretBurstPauseMs=1000;
            data.weaponSystemsLevel3BonusPercent=50;
            var p=PlayableProfile.Create(data);
            Assert.That(PlayableUnitRules.DefenseWeapon(p,PlayableBuildingKind.GaussTower,DamageTarget.Ground,3).Dps,
                Is.EqualTo(55.5/4).Within(1e-9));
            Assert.That(PlayableUnitRules.DefenseWeapon(p,PlayableBuildingKind.GaussTower,DamageTarget.Air,3).Dps,Is.Zero);
            Assert.That(PlayableUnitRules.DefenseWeapon(p,PlayableBuildingKind.SentryTurret,DamageTarget.Air,3).Dps,
                Is.EqualTo(3*13.5/2).Within(1e-9));
        }
    }
}
