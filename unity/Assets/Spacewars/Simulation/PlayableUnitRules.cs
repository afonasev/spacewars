using System;
using System.Collections.Generic;
using System.Linq;

namespace Spacewars.Simulation
{
    public enum DamageTarget { Ground, Air, Building }

    public readonly struct DamageEstimate
    {
        internal DamageEstimate(double hit,double unitsPerCycle,double cycle,double range)
        {
            Hit=hit;
            Volley=hit*unitsPerCycle;
            Cycle=cycle;
            Range=range;
        }
        public double Hit {get;}
        public double Volley {get;}
        public double Cycle {get;}
        public double Range {get;}
        public double Dps=>Cycle>0?Volley/Cycle:0;
    }

    // Immutable kind dispatch shared by simulation and native presentation.
    public static class PlayableUnitRules
    {
        // Detached counterpart of the ordinary native Follow goal. The existing
        // Follow execution/arrival algorithm remains authoritative and unchanged.
        public static NavPoint FollowGoal(PlayableProfile p,NavPoint leader,double heading)=>new NavPoint(leader.X-Math.Cos(heading)*p.FollowDistance,leader.Z-Math.Sin(heading)*p.FollowDistance);
        // Shared enumeration from the ordinary combat authority: same math, order,
        // gameplay range ratio and slot spacing. Each caller retains its own legality checks.
        public static NavPoint[] AttackApproachCandidates(PlayableProfile profile,NavPoint from,NavPoint target,double range,double minimumRadius=0)
        {
            double radius=Math.Max(range*profile.AttackApproachRangeRatio,minimumRadius);
            int count=Math.Max(1,(int)Math.Ceiling(2*Math.PI*radius/profile.Navigation.ArrivalSlotSpacing));
            double facing=Math.Atan2(from.Z-target.Z,from.X-target.X);
            var result=new NavPoint[count];
            for(int i=0;i<count;i++)
            {
                double angle=facing+i*2*Math.PI/count;
                result[i]=new NavPoint(target.X+Math.Cos(angle)*radius,target.Z+Math.Sin(angle)*radius);
            }
            return result;
        }
        public static double ExplorerRocketDamagePerSecond(PlayableProfile p,bool air)=>
            Weapon(p,PlayableEntityKind.Explorer,air?DamageTarget.Air:DamageTarget.Ground,rocketLauncher:true).Dps;

        public static double DamagePerSecond(PlayableProfile p,PlayableEntityKind k,bool assault=false)=>
            Weapon(p,k,DamageTarget.Ground,assault).Dps;

        public static DamageTarget TargetFor(PlayableEntityKind kind)=>Aircraft(kind)?DamageTarget.Air:DamageTarget.Ground;

        // Physical compatibility. Tactical orders still apply their own targeting policy.
        public static bool CanDamage(PlayableEntityKind kind,DamageTarget target)=>
            kind!=PlayableEntityKind.Skat && (target!=DamageTarget.Air ||
                kind==PlayableEntityKind.Explorer || kind==PlayableEntityKind.Hawk);

        public static double WeaponMultiplier(PlayableProfile p,int level)=>1+(level switch
        {
            3=>p.WeaponSystemsLevel3BonusPercent,
            2=>p.WeaponSystemsLevel2BonusPercent,
            1=>p.WeaponSystemsLevel1BonusPercent,
            _=>0
        })/100;

        public static double WeaponHit(PlayableProfile p,double damage,int level)=>
            PlayableStatRounding.Damage(p,damage*WeaponMultiplier(p,level));

        public static DamageEstimate Weapon(PlayableProfile p,PlayableEntitySnapshot unit,DamageTarget target,
            bool splash=false)=>Weapon(p,unit.Kind,target,unit.Upgraded,unit.RocketLauncher,unit.WeaponSystemsLevel,splash);

        public static DamageEstimate Weapon(PlayableProfile p,PlayableEntityKind kind,DamageTarget target,
            bool upgraded=false,bool rocketLauncher=false,int weaponLevel=0,bool splash=false)
        {
            if(!CanDamage(kind,target))return default;
            double Hit(double damage)=>WeaponHit(p,damage,weaponLevel);
            switch(kind)
            {
                case PlayableEntityKind.Igla:
                    return new DamageEstimate(Hit(p.IglaDamage),1,p.IglaReload,p.IglaRange);
                case PlayableEntityKind.Cerberus:
                    // Flame damage is continuous. The simulation applies the multiplier per active second.
                    double flame=p.CerberusDamage*WeaponMultiplier(p,weaponLevel);
                    return new DamageEstimate(flame,2*p.CerberusFireTime,p.CerberusFireTime+p.CerberusCooldown,p.CerberusRange);
                case PlayableEntityKind.Hawk:
                    return new DamageEstimate(Hit(p.HawkDamage),2,HawkSalvoCycle(p,upgraded),p.HawkRange);
                case PlayableEntityKind.Tank:
                    return new DamageEstimate(Hit(p.TankWeaponDamage),1,p.TankWeaponReloadSeconds,p.TankRange);
                case PlayableEntityKind.Explorer when rocketLauncher:
                    bool air=target==DamageTarget.Air;
                    return new DamageEstimate(Hit(p.ExplorerRocketDamage),2,
                        air?p.ExplorerRocketAirInterval+p.ExplorerRocketAirReload:p.ExplorerRocketGroundInterval+p.ExplorerRocketGroundReload,
                        air?p.ExplorerRocketAirRange:p.ExplorerRocketGroundRange);
                case PlayableEntityKind.Explorer:
                    int burst=upgraded?p.ExplorerAssaultBurstSize:p.ExplorerBurstSize;
                    return new DamageEstimate(Hit(p.ExplorerDamage),burst,
                        (p.ExplorerBurstPauseMs+(burst-1)*p.ExplorerBurstShotIntervalMs)/1000d,p.ExplorerRange);
                case PlayableEntityKind.Shkval:
                    return new DamageEstimate(Hit(splash?p.ShkvalDamage:p.ShkvalDirectHitDamage),1,
                        ShkvalFireInterval(p,upgraded),Range(p,kind,upgraded));
                default:throw new ArgumentException("Unknown damage mechanic");
            }
        }

        public static DamageEstimate DefenseWeapon(PlayableProfile p,PlayableBuildingKind kind,DamageTarget target,int weaponLevel=0)
        {
            if(kind==PlayableBuildingKind.GaussTower && target!=DamageTarget.Air)
                return new DamageEstimate(WeaponHit(p,p.GaussDamage,weaponLevel),1,p.GaussReloadSeconds,p.GaussRange);
            if(kind==PlayableBuildingKind.SentryTurret)
                return new DamageEstimate(WeaponHit(p,p.TurretDamage,weaponLevel),p.TurretBurstSize,
                    (p.TurretBurstPauseMs+(p.TurretBurstSize-1)*p.TurretBurstShotIntervalMs)/1000d,p.TurretRange);
            return default;
        }

        // Single registration of the existing typed ordinary production adapters.
        // Strategy/admission/ledger paths decode this registry, never enumerate commands.
        private static readonly IReadOnlyDictionary<PlayableEntityKind,PlayableCommandKind> productionCommands=
            new Dictionary<PlayableEntityKind,PlayableCommandKind>{
                {PlayableEntityKind.Igla,PlayableCommandKind.QueueIgla},
                {PlayableEntityKind.Cerberus,PlayableCommandKind.QueueCerberus},
                {PlayableEntityKind.Skat,PlayableCommandKind.QueueSkat},
                {PlayableEntityKind.Hawk,PlayableCommandKind.QueueHawk},
                {PlayableEntityKind.Tank,PlayableCommandKind.QueueTank},
                {PlayableEntityKind.Explorer,PlayableCommandKind.QueueExplorer},
                {PlayableEntityKind.Shkval,PlayableCommandKind.QueueShkval}};
        public static PlayableCommandKind ProductionCommand(PlayableEntityKind kind)=>productionCommands.TryGetValue(kind,out var command)?command:throw new ArgumentException("Unknown production adapter.");
        public static PlayableEntityKind? ProductionKind(PlayableCommandKind command)
        {foreach(var row in productionCommands)if(row.Value==command)return row.Key;return null;}
        public static bool Supported(PlayableEntityKind k)=>productionCommands.ContainsKey(k);
        public static bool Aircraft(PlayableEntityKind kind) => kind == PlayableEntityKind.Hawk || kind == PlayableEntityKind.Skat;
        // C3.2 source is 3.02 m wide and 4.43 m long before the common actor scale.
        public const float IglaBeamVisibleSeconds = .24f;
        public const double IglaModelScale = .56;
        public const double CerberusPlumeWidthScale = .46;
        public static double CerberusModelScale(PlayableProfile p)=>1.18*p.TankModelRadius*p.TankModelScale/1.585;
        // Enclose the C3.2 hull and tracks in the shared circular ground footprint.
        // The swivelling weapon barrels do not contribute to movement clearance.
        public static double CerberusCollisionRadius(PlayableProfile p) => 2.63 * CerberusModelScale(p);
        public static double Radius(PlayableProfile p,PlayableEntityKind k)=>k==PlayableEntityKind.Igla?.65:k==PlayableEntityKind.Cerberus?CerberusCollisionRadius(p):Aircraft(k)?p.HawkRadius:k==PlayableEntityKind.Shkval?p.ShkvalCollisionRadius:k==PlayableEntityKind.Explorer?p.ExplorerCollisionRadius:p.TankCollisionRadius;
        public static double AirBuildingHeight(PlayableProfile profile,PlayableBuildingKind k)
        {
            if(k==PlayableBuildingKind.Hangar)return profile.HangarModelHeightMeters*profile.HangarModelScale;
            double visual=k==PlayableBuildingKind.Headquarters?profile.HeadquartersModelHeightMeters*profile.HeadquartersModelScale:k==PlayableBuildingKind.Factory?profile.FactoryModelHeightMeters*profile.FactoryModelScale:k==PlayableBuildingKind.Refinery?profile.RefineryModelHeightMeters*profile.RefineryModelScale:k==PlayableBuildingKind.Outpost?profile.OutpostModelHeightMeters*profile.OutpostModelScale:k==PlayableBuildingKind.Mine?profile.MineModelHeightMeters*profile.MineModelScale:profile.ScienceModelHeightMeters*profile.ScienceModelScale;
            return Math.Max(profile.ShkvalBuildingCollisionHeight,visual);
        }
        // Authored Hawk body bounds; center offset is geometry, not a balance setting.
        // Starting a fresh salvo always requires a full second since the last actual launch.
        public static double HawkSalvoPause(PlayableProfile p)=>Math.Max(1,p.HawkReloadSeconds);
        public static double HawkSalvoCycle(PlayableProfile p,bool upgraded)=>HawkSalvoPause(p)+(upgraded?p.HawkUpgradedSalvoDelay:p.HawkSalvoDelay);
        public static double HawkBodyHeight(PlayableProfile profile)=>1.8145018368959427*profile.HawkModelScale;
        // Skat coordinates are authored around the platform datum.
        public const double SkatModelScale = .54;
        public static double AircraftBodyHeight(PlayableProfile profile,PlayableEntityKind kind) =>
            kind == PlayableEntityKind.Skat ? .387 * SkatModelScale : HawkBodyHeight(profile);
        public static double Speed(PlayableProfile p,PlayableEntityKind k,bool chassis=false)=>k==PlayableEntityKind.Igla?p.IglaSpeed:k==PlayableEntityKind.Cerberus?p.CerberusSpeed:k==PlayableEntityKind.Skat?p.SkatSpeed:k==PlayableEntityKind.Hawk?p.HawkSpeed:k==PlayableEntityKind.Shkval?p.ShkvalSpeed:k==PlayableEntityKind.Explorer?p.ExplorerSpeed:chassis?p.TankChassisSpeed:p.TankSpeed;
        public static double Turn(PlayableProfile p,PlayableEntityKind k)=>k==PlayableEntityKind.Igla?p.IglaHullTurn:k==PlayableEntityKind.Cerberus?p.CerberusTurn*Math.PI/180:k==PlayableEntityKind.Skat?p.SkatYawSpeed:k==PlayableEntityKind.Hawk?p.HawkYawSpeed:k==PlayableEntityKind.Shkval?p.ShkvalTurnSpeed:k==PlayableEntityKind.Explorer?p.ExplorerTurnSpeed:p.TankTurnSpeed;
        public static double Range(PlayableProfile p,PlayableEntityKind k,bool guidance=false)=>k==PlayableEntityKind.Igla?p.IglaRange:k==PlayableEntityKind.Cerberus?p.CerberusRange:k==PlayableEntityKind.Skat?p.SkatRepairRange:k==PlayableEntityKind.Hawk?p.HawkRange:k==PlayableEntityKind.Shkval?(guidance?p.ShkvalGuidanceRange:p.ShkvalBaseRange):k==PlayableEntityKind.Explorer?p.ExplorerRange:p.TankRange;
        public static double ShkvalFireInterval(PlayableProfile p,bool guidance)=>p.ShkvalFireIntervalMs/1000d*(guidance?p.ShkvalGuidanceFireIntervalMultiplier:1);
        public static double ShkvalBlastRadius(PlayableProfile p,bool guidance)=>guidance?p.ShkvalBlastRadius:p.ShkvalBaseBlastRadius;
        public static double Vision(PlayableProfile p,PlayableEntityKind k)=>k==PlayableEntityKind.Igla?p.IglaVision:k==PlayableEntityKind.Cerberus?p.CerberusVision:k==PlayableEntityKind.Skat?p.SkatVision:k==PlayableEntityKind.Hawk?p.HawkVision:k==PlayableEntityKind.Shkval?p.ShkvalVision:k==PlayableEntityKind.Explorer?p.ExplorerVision:p.TankVisionRange;
        public static double MaximumHealth(PlayableProfile p,PlayableEntitySnapshot u)=>u.MaxHealth>0?u.MaxHealth:PlayableStatRounding.MaximumHealth(p,Health(p,u.Kind));
        // Combat strength compares remaining HP against a standard unit of the same kind.
        public static double CombatEndurance(PlayableProfile p,PlayableEntitySnapshot u) =>
            CombatEndurance(p,u.Kind,u.ExactHealth??u.Health);
        public static double CombatEndurance(PlayableProfile p,PlayableEntityKind kind,double remainingHealth) =>
            remainingHealth/PlayableStatRounding.MaximumHealth(p,Health(p,kind));
        public static double HealthRatio(PlayableProfile p,PlayableEntitySnapshot u)=>(u.ExactHealth??u.Health)/MaximumHealth(p,u);
        public static int Health(PlayableProfile p,PlayableEntityKind k)=>k==PlayableEntityKind.Igla?p.IglaHealth:k==PlayableEntityKind.Cerberus?p.CerberusHealth:k==PlayableEntityKind.Skat?p.SkatHealth:k==PlayableEntityKind.Hawk?(int)p.HawkHealth:k==PlayableEntityKind.Shkval?p.ShkvalHealth:k==PlayableEntityKind.Explorer?p.ExplorerHealth:p.TankHealth;
        public static int Cost(PlayableProfile p,PlayableEntityKind k)=>k==PlayableEntityKind.Igla?p.IglaCreditCost:k==PlayableEntityKind.Cerberus?p.CerberusCreditCost:k==PlayableEntityKind.Skat?p.SkatCreditCost:k==PlayableEntityKind.Hawk?(int)p.HawkCreditCost:k==PlayableEntityKind.Shkval?p.ShkvalCreditCost:k==PlayableEntityKind.Explorer?p.ExplorerCreditCost:p.TankCreditCost;
        public static int Population(PlayableProfile p,PlayableEntityKind k)=>k==PlayableEntityKind.Igla?p.IglaPopulation:k==PlayableEntityKind.Cerberus?p.CerberusPopulation:k==PlayableEntityKind.Skat?p.SkatPopulationCost:k==PlayableEntityKind.Hawk?(int)p.HawkPopulationCost:k==PlayableEntityKind.Shkval?p.ShkvalPopulationCost:k==PlayableEntityKind.Explorer?p.ExplorerPopulationCost:p.TankPopulationCost;
        public static double Duration(PlayableProfile p,PlayableEntityKind k)=>k==PlayableEntityKind.Igla?p.IglaDuration:k==PlayableEntityKind.Cerberus?p.CerberusDuration:k==PlayableEntityKind.Skat?p.SkatProductionSeconds:k==PlayableEntityKind.Hawk?p.HawkProductionSeconds:k==PlayableEntityKind.Shkval?p.ShkvalProductionDurationSec:k==PlayableEntityKind.Explorer?p.ExplorerProductionDurationSec:p.TankProductionSeconds;
    }
}
