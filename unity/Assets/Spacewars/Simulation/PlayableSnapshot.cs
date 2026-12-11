using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Spacewars.Simulation
{
    public enum PlayableOwner { Player, Enemy, Third, Fourth, Fifth, Sixth, Seventh, Eighth }
    public enum PlayableEntityKind { Tank, Explorer, Shkval, Hawk, Skat, Cerberus, Igla, Leviathan, Breacher }
    public enum PlayableBuildingKind { Headquarters, Factory, Refinery, Outpost, Mine, ScientificCenter, Hangar, SentryTurret, RepairTower, GaussTower, RelayTower, ExperimentalWorkshop }
    public readonly struct PlayableDominationSnapshot
    {
        public const double WarningSeconds=90;
        public int LeadingTeam {get;}
        public int ScoringTeam {get;}
        public double Score {get;}
        public double SecondsToVictory {get;}
        public bool Rising => LeadingTeam!=0&&LeadingTeam==ScoringTeam;
        public bool WarningActive => Rising&&SecondsToVictory<=WarningSeconds+1e-9;
        public PlayableDominationSnapshot(int leadingTeam,int scoringTeam,double score,double secondsToVictory)
        {LeadingTeam=leadingTeam;ScoringTeam=scoringTeam;Score=score;SecondsToVictory=secondsToVictory;}
    }

    public enum PlayableMatchOutcome { Playing, PlayerWon, PlayerLost, TeamWon, ManuallyFinished }
    public enum PlayableTacticalOrderKind { Move, AttackMove, Attack, Follow, Repair }
    public enum PlayableRouteTargetKind { VisibleEnemy, PublicObjective, FriendlyAnchor, TerritorialPosition, EnemyApproach }
    // Computed by authority from the current owner projection; no hidden target or path is published.
    public sealed class PlayableArtillerySupportSnapshot
    {
        public PlayableArtillerySupportSnapshot(int unitId,long generation,long tick,bool supported,bool threatened,bool usefulShot,bool positionAllowsShot,NavPoint? position)
        {UnitId=unitId;Generation=generation;Tick=tick;Supported=supported;Threatened=threatened;UsefulShot=usefulShot;PositionAllowsShot=positionAllowsShot;Position=position;}
        public int UnitId{get;} public long Generation{get;} public long Tick{get;}
        public bool Supported{get;} public bool Threatened{get;} public bool UsefulShot{get;} public bool PositionAllowsShot{get;} public NavPoint? Position{get;}
    }
    // A route is a current navigation result for one semantic leg, never a command or a cached mission path.
    public sealed class PlayableRouteRequest
    {
        public PlayableRouteRequest(int unitId,PlayableRouteTargetKind kind,int targetId,long generation,long tick,NavPoint origin,double radius,NavPoint target)
        {UnitId=unitId;Kind=kind;TargetId=targetId;Generation=generation;Tick=tick;Origin=origin;Radius=radius;Target=target;}
        public int UnitId{get;} public PlayableRouteTargetKind Kind{get;} public int TargetId{get;} public long Generation{get;} public long Tick{get;}
        public NavPoint Origin{get;} public double Radius{get;} public NavPoint Target{get;}
    }
    public sealed class PlayableRouteProof
    {
        private readonly NavPoint[] path;
        public PlayableRouteProof(int unitId,PlayableOwner owner,long generation,long tick,int geometryRevision,NavPoint origin,double radius,PlayableRouteTargetKind kind,int targetId,NavPoint target,NavPoint goal,NavPoint[] path)
        {UnitId=unitId;Owner=owner;Generation=generation;Tick=tick;GeometryRevision=geometryRevision;Origin=origin;Radius=radius;Kind=kind;TargetId=targetId;Target=target;Goal=goal;this.path=(NavPoint[])(path??Array.Empty<NavPoint>()).Clone();}
        public int UnitId{get;} public PlayableOwner Owner{get;} public long Generation{get;} public long Tick{get;} public int GeometryRevision{get;}
        public NavPoint Origin{get;} public double Radius{get;} public PlayableRouteTargetKind Kind{get;} public int TargetId{get;} public NavPoint Target{get;} public NavPoint Goal{get;}
        public IReadOnlyList<NavPoint> Path=>Array.AsReadOnly(path);
        // The public constructor closes the caller's mutable array. This sealed DTO
        // never mutates its private path, and NavPoint contains only readonly values.
        // A copy remains a distinct DTO while sharing that already closed storage.
        private PlayableRouteProof(PlayableRouteProof source)
        {UnitId=source.UnitId;Owner=source.Owner;Generation=source.Generation;Tick=source.Tick;GeometryRevision=source.GeometryRevision;Origin=source.Origin;Radius=source.Radius;Kind=source.Kind;TargetId=source.TargetId;Target=source.Target;Goal=source.Goal;path=source.path;}
#if UNITY_INCLUDE_TESTS
        [ThreadStatic] internal static bool ClonePathOnCopyForTests;
#endif
        public PlayableRouteProof Copy()
        {
#if UNITY_INCLUDE_TESTS
            if(ClonePathOnCopyForTests)return new PlayableRouteProof(UnitId,Owner,Generation,Tick,GeometryRevision,Origin,Radius,Kind,TargetId,Target,Goal,path);
#endif
            return new PlayableRouteProof(this);
        }
    }
    [Serializable]
    public sealed class PlayableTacticalOrderSnapshot
    {
        public PlayableTacticalOrderSnapshot(int unitId,PlayableOwner owner,long generation,long commandSequence,long issuedTick,PlayableTacticalOrderKind kind,NavPoint destination,int targetId,NavLocation? destinationLocation=null)
        {DestinationLocation=destinationLocation;UnitId=unitId;Owner=owner;Generation=generation;CommandSequence=commandSequence;IssuedTick=issuedTick;Kind=kind;Destination=destination;TargetId=targetId;}
        public int UnitId{get;} public PlayableOwner Owner{get;} public long Generation{get;} public long CommandSequence{get;} public long IssuedTick{get;}
        public NavLocation? DestinationLocation{get;} public PlayableTacticalOrderKind Kind{get;} public NavPoint Destination{get;} public int TargetId{get;}
        public PlayableTacticalOrderSnapshot Copy()=>new PlayableTacticalOrderSnapshot(UnitId,Owner,Generation,CommandSequence,IssuedTick,Kind,Destination,TargetId,DestinationLocation);
    }
    [Serializable]
    public sealed class PlayableCenterDamageSnapshot
    {
        public PlayableCenterDamageSnapshot(int centerId,PlayableOwner owner,int attackerId,long generation,long tick,int damage)
        {CenterId=centerId;Owner=owner;AttackerId=attackerId;Generation=generation;Tick=tick;Damage=damage;}
        public int CenterId{get;} public PlayableOwner Owner{get;} public int AttackerId{get;} public long Generation{get;} public long Tick{get;} public int Damage{get;}
        public PlayableCenterDamageSnapshot Copy()=>new PlayableCenterDamageSnapshot(CenterId,Owner,AttackerId,Generation,Tick,Damage);
    }
    // Authority checkpoint for these facts only; this is not a complete match save.
    [Serializable]
    public sealed class PlayableTacticalObservationState
    {
        private readonly PlayableTacticalOrderSnapshot[] orders;
        private readonly PlayableCenterDamageSnapshot[] damage;
        public PlayableTacticalObservationState(long generation,long tick,PlayableTacticalOrderSnapshot[] orders,PlayableCenterDamageSnapshot[] damage)
        {Generation=generation;Tick=tick;this.orders=Array.ConvertAll(orders??Array.Empty<PlayableTacticalOrderSnapshot>(),x=>x.Copy());this.damage=Array.ConvertAll(damage??Array.Empty<PlayableCenterDamageSnapshot>(),x=>x.Copy());}
        public long Generation{get;} public long Tick{get;}
        public IReadOnlyList<PlayableTacticalOrderSnapshot> Orders=>Array.AsReadOnly(orders);
        public IReadOnlyList<PlayableCenterDamageSnapshot> Damage=>Array.AsReadOnly(damage);
        public PlayableTacticalObservationState Copy()=>new PlayableTacticalObservationState(Generation,Tick,orders,damage);
        public string Serialize()
        {
            var culture=CultureInfo.InvariantCulture;
            var rows=new List<string>{"tactical-observation-v1|"+Generation.ToString(culture)+"|"+Tick.ToString(culture)};
            rows.AddRange(orders.OrderBy(o=>o.UnitId).Select(o=>string.Join("|",new[]{"O",o.UnitId.ToString(culture),((int)o.Owner).ToString(culture),o.Generation.ToString(culture),o.CommandSequence.ToString(culture),o.IssuedTick.ToString(culture),((int)o.Kind).ToString(culture),o.Destination.X.ToString("R",culture),o.Destination.Z.ToString("R",culture),o.TargetId.ToString(culture)})));
            rows.AddRange(damage.OrderBy(d=>d.CenterId).ThenBy(d=>d.AttackerId).Select(d=>string.Join("|",new[]{"D",d.CenterId.ToString(culture),((int)d.Owner).ToString(culture),d.AttackerId.ToString(culture),d.Generation.ToString(culture),d.Tick.ToString(culture),d.Damage.ToString(culture)})));
            return string.Join("\n",rows);
        }
        public static PlayableTacticalObservationState Deserialize(string value)
        {
            if(String.IsNullOrEmpty(value))throw new FormatException("Missing tactical checkpoint.");
            var rows=value.Split('\n');var header=rows[0].Split('|');
            if(header.Length!=3||header[0]!="tactical-observation-v1")throw new FormatException("Unsupported tactical checkpoint.");
            var culture=CultureInfo.InvariantCulture;long generation=long.Parse(header[1],culture),tick=long.Parse(header[2],culture);
            var parsedOrders=new List<PlayableTacticalOrderSnapshot>();var parsedDamage=new List<PlayableCenterDamageSnapshot>();
            foreach(var row in rows.Skip(1))
            {
                var parts=row.Split('|');
                if(parts.Length==10&&parts[0]=="O")
                {
                    var owner=(PlayableOwner)int.Parse(parts[2],culture);var kind=(PlayableTacticalOrderKind)int.Parse(parts[6],culture);
                    if(!Enum.IsDefined(typeof(PlayableOwner),owner)||!Enum.IsDefined(typeof(PlayableTacticalOrderKind),kind))throw new FormatException("Invalid tactical order enum.");
                    parsedOrders.Add(new PlayableTacticalOrderSnapshot(int.Parse(parts[1],culture),owner,long.Parse(parts[3],culture),long.Parse(parts[4],culture),long.Parse(parts[5],culture),kind,new NavPoint(double.Parse(parts[7],culture),double.Parse(parts[8],culture)),int.Parse(parts[9],culture)));
                }
                else if(parts.Length==7&&parts[0]=="D")
                {
                    var owner=(PlayableOwner)int.Parse(parts[2],culture);if(!Enum.IsDefined(typeof(PlayableOwner),owner))throw new FormatException("Invalid damage owner.");
                    parsedDamage.Add(new PlayableCenterDamageSnapshot(int.Parse(parts[1],culture),owner,int.Parse(parts[3],culture),long.Parse(parts[4],culture),long.Parse(parts[5],culture),int.Parse(parts[6],culture)));
                }
                else throw new FormatException("Malformed tactical checkpoint row.");
            }
            return new PlayableTacticalObservationState(generation,tick,parsedOrders.ToArray(),parsedDamage.ToArray());
        }
    }
    // Immutable copy: presentation cannot mutate authority or retain a mutable timer array.
    public sealed class ShkvalCellsSnapshot
    {
        private readonly double a,b,c,d;
        public ShkvalCellsSnapshot(double[] cells){if(cells==null||cells.Length!=4)throw new System.ArgumentException("Four Shkval cells required");a=cells[0];b=cells[1];c=cells[2];d=cells[3];}
        public double Remaining(int cell)=>cell==0?a:cell==1?b:cell==2?c:cell==3?d:throw new System.ArgumentOutOfRangeException(nameof(cell));
    }
    public readonly struct CerberusWeaponPose
    {
        public readonly double LeftYaw,RightYaw,LeftLength,RightLength,LeftHeat,RightHeat;
        public CerberusWeaponPose(double ly,double ry,double ll,double rl,double lh,double rh)
        {LeftYaw=ly;RightYaw=ry;LeftLength=ll;RightLength=rl;LeftHeat=lh;RightHeat=rh;}
    }
    public sealed class PlayableEntitySnapshot { public PlayableEntitySnapshot(int id,PlayableOwner owner,PlayableEntityKind kind,NavPoint position,int health,bool moving,int targetId,double hullHeading,double turretHeading,PlayableTacticalOrderSnapshot currentOrder=null,bool upgraded=false,bool held=false,NavigationOutcome navigationOutcome=NavigationOutcome.Idle,PlayableOrderStamp orderStamp=null,PlayableSpatialCompletion completion=null,NavLocation? location=null,PlayableUnitQueueSnapshot queue=null,double maxHealth=0,double? exactHealth=null,int weaponSystemsLevel=0,int defensiveSystemsLevel=0,double altitude=0,double pitch=0,double roll=0,bool departing=false,double weaponPitch=0,int weaponSequence=0,double weaponReload=0,ShkvalCellsSnapshot shkvalCells=null,double materializationProgress=1,double stasisRemaining=0,bool rocketLauncher=false,CerberusWeaponPose? flames=null,BallisticPoint? iglaBeam=null,LeviathanSweep? sweep=null,bool warheads=false,bool chassis=false,bool piercing=false,bool charging=false){Charging=charging;Piercing=piercing;Warheads=warheads;Chassis=chassis;Sweep=sweep;IglaBeam=iglaBeam;Flames=flames;RocketLauncher=rocketLauncher;StasisRemaining=stasisRemaining;MaterializationProgress=materializationProgress;ShkvalCells=shkvalCells;WeaponSequence=weaponSequence;WeaponReload=weaponReload;WeaponPitch=weaponPitch;Altitude=altitude;Pitch=pitch;Roll=roll;Departing=departing;WeaponSystemsLevel=weaponSystemsLevel;DefensiveSystemsLevel=defensiveSystemsLevel;MaxHealth=maxHealth;ExactHealth=exactHealth;Queue=queue;Location=location;Completion=completion;OrderStamp=orderStamp;NavigationOutcome=navigationOutcome;Held=held;Upgraded=upgraded;Id=id;Owner=owner;Kind=kind;Position=position;Health=health;Moving=moving;TargetId=targetId;HullHeading=hullHeading;TurretHeading=turretHeading;CurrentOrder=currentOrder?.Copy();} public LeviathanSweep? Sweep{get;} public BallisticPoint? IglaBeam{get;} public CerberusWeaponPose? Flames{get;} public double StasisRemaining{get;} public double MaterializationProgress{get;} public ShkvalCellsSnapshot ShkvalCells{get;} public bool Charging{get;} public int WeaponSequence{get;} public double WeaponReload{get;} public double WeaponPitch{get;} public double Altitude{get;} public double Pitch{get;} public double Roll{get;} public bool Departing{get;} public PlayableUnitQueueSnapshot Queue{get;} public NavLocation? Location{get;} public PlayableSpatialCompletion Completion{get;} public PlayableOrderStamp OrderStamp{get;} public int Id{get;} public PlayableOwner Owner{get;} public PlayableEntityKind Kind{get;} public NavPoint Position{get;} public int Health{get;} public int WeaponSystemsLevel{get;} public int DefensiveSystemsLevel{get;} public double MaxHealth{get;} public double? ExactHealth{get;} public bool Moving{get;} public int TargetId{get;} public double HullHeading{get;} public double TurretHeading{get;} public PlayableTacticalOrderSnapshot CurrentOrder{get;} public bool Upgraded{get;} public bool RocketLauncher{get;} public bool Piercing{get;} public bool Warheads{get;} public bool Chassis{get;} public bool Held{get;} public NavigationOutcome NavigationOutcome{get;} }
    public sealed class PlayableProductionOrderSnapshot
    {
        public PlayableProductionOrderSnapshot(long id,PlayableEntityKind kind,int paidCost,int populationCost,double duration,double remaining,bool active,bool isUpgrade=false,string blockedReason=null)
        {IsUpgrade=isUpgrade;BlockedReason=blockedReason;Id=id;Kind=kind;PaidCost=paidCost;PopulationCost=populationCost;Duration=duration;Remaining=remaining;Active=active;}
        public long Id{get;} public PlayableEntityKind Kind{get;} public int PaidCost{get;} public int PopulationCost{get;}
        public bool IsUpgrade{get;} public string BlockedReason{get;}
        public double Duration{get;} public double Remaining{get;} public bool Active{get;}
        public double Progress=>Active?1-Remaining/Duration:0;
    }
    public sealed class PlayablePopulationSnapshot
    {
        public PlayablePopulationSnapshot(int living,int reserved,int capacity){Living=living;Reserved=reserved;Capacity=capacity;}
        public int Living{get;} public int Reserved{get;} public int Capacity{get;}
    }
    public enum PlayablePublicScoutObjectiveRole { PossibleEnemyStart, ExpansionIncome, ExpansionOutpost, Relay }
    // Immutable authored geography for an AI policy; it intentionally carries no live ownership or vision fact.
    public sealed class PlayablePublicScoutObjective
    {
        public PlayablePublicScoutObjective(int siteId,NavPoint approach,PlayablePublicScoutObjectiveRole role,bool reachable)
        {SiteId=siteId;Approach=approach;Role=role;Reachable=reachable;}
        public int SiteId{get;} public NavPoint Approach{get;} public PlayablePublicScoutObjectiveRole Role{get;} public bool Reachable{get;}
    }
    public sealed class PlayableBuildingLifecycleSnapshot
    {
        public PlayableBuildingLifecycleSnapshot(bool selling,double saleProgress,bool repairing,bool waiting,double paidSeconds,double repairDuration,string saleBlocked,string repairBlocked,int cascadeCount,int refund,bool lastCenter,double repairAllocation=0,int repairTermsRevision=0)
        { Selling=selling;SaleProgress=saleProgress;Repairing=repairing;WaitingForCredits=waiting;PaidSeconds=paidSeconds;RepairDuration=repairDuration;SaleBlockedReason=saleBlocked;RepairBlockedReason=repairBlocked;CascadeCount=cascadeCount;Refund=refund;LastCenter=lastCenter; RepairAllocation=repairAllocation;RepairTermsRevision=repairTermsRevision; }
        public bool Selling{get;} public double SaleProgress{get;} public bool Repairing{get;} public bool WaitingForCredits{get;}
        public double PaidSeconds{get;} public double RepairDuration{get;} public string SaleBlockedReason{get;} public string RepairBlockedReason{get;}
        public double RepairAllocation{get;} public int RepairTermsRevision{get;}
        public int CascadeCount{get;} public int Refund{get;} public bool LastCenter{get;}
    }
    public sealed class PlayableBuildingPrivateState
    {
        public PlayableRefineryUpgradeSnapshot Upgrade{get;}
        public PlayableBuildingLifecycleSnapshot Lifecycle{get;}
        public PlayableBuildingPrivateState(int queue,double progress,NavPoint rally,PlayableProductionOrderSnapshot[] orders=null,bool repeat=false,PlayableBuildingLifecycleSnapshot lifecycle=null,PlayableRefineryUpgradeSnapshot upgrade=null,PlayableEntityKind repeatKind=PlayableEntityKind.Tank,PlayableResearchOrderSnapshot[] research=null,bool hasRally=false,NavPoint? pendingRally=null,string rallySurface=null,string pendingRallySurface=null){RallySurface=rallySurface;PendingRallySurface=pendingRallySurface;HasRally=hasRally;PendingRally=pendingRally;Research=Array.AsReadOnly((PlayableResearchOrderSnapshot[])(research??Array.Empty<PlayableResearchOrderSnapshot>()).Clone());RepeatKind=repeatKind;Upgrade=upgrade;Lifecycle=lifecycle;Orders=Array.AsReadOnly((PlayableProductionOrderSnapshot[])(orders??Array.Empty<PlayableProductionOrderSnapshot>()).Clone());Repeat=repeat;QueueCount=queue;ProductionProgress=progress;Rally=rally;}
        public IReadOnlyList<PlayableResearchOrderSnapshot> Research{get;}
        public IReadOnlyList<PlayableProductionOrderSnapshot> Orders{get;} public bool Repeat{get;} public PlayableEntityKind RepeatKind{get;}
        public int QueueCount{get;} public double ProductionProgress{get;} public NavPoint Rally{get;} public bool HasRally{get;} public NavPoint? PendingRally{get;} public string RallySurface{get;} public string PendingRallySurface{get;}
    }
    public sealed class PlayableBuildingSnapshot { public PlayableBuildingSnapshot(int id,PlayableOwner owner,PlayableBuildingKind kind,NavPoint position,int health,double progress,int queueCount,double productionProgress,NavPoint rally,int siteId=0,int slotId=0,int parentId=0,ConstructionPhase phase=ConstructionPhase.Ready,string blockedReason=null,double heading=0,bool includePrivateState=true,PlayableProductionOrderSnapshot[] orders=null,bool repeat=false,PlayableBuildingLifecycleSnapshot lifecycle=null,PlayableRefineryUpgradeSnapshot upgrade=null,bool refineryUpgraded=false,PlayableEntityKind repeatKind=PlayableEntityKind.Tank,PlayableResearchOrderSnapshot[] research=null,bool hasRally=false,NavPoint? pendingRally=null,double? exactHealth=null,int launchPhase=0,double launchTime=0,PlayableEntityKind? launchKind=null,bool launchUpgraded=false,double maxHealth=0,PlayableTurretSnapshot turret=null,PlayableRepairTowerSnapshot healing=null,bool scientificCenterUpgraded=false,bool producerUpgraded=false,double systemFailureRemaining=0,double boostRemaining=0,bool boostRepairing=false,double? boostWorkRemaining=null,bool boostWearDamage=false,bool boostSelling=false,int concreteLevel=0,int weaponSystemsLevel=0,string rallySurface=null,string pendingRallySurface=null){ConcreteLevel=concreteLevel;WeaponSystemsLevel=weaponSystemsLevel;BoostSelling=boostSelling;BoostWearDamage=boostWearDamage;BoostRemaining=boostRemaining;BoostRepairing=boostRepairing;BoostWorkRemaining=boostWorkRemaining;SystemFailureRemaining=systemFailureRemaining;ProducerUpgraded=producerUpgraded;ScientificCenterUpgraded=scientificCenterUpgraded;Healing=healing;Turret=turret;MaxHealth=maxHealth;LaunchKind=launchKind;LaunchUpgraded=launchUpgraded;LaunchPhase=launchPhase;LaunchTime=launchTime;ExactHealth=exactHealth;RefineryUpgraded=refineryUpgraded;PrivateState=includePrivateState?new PlayableBuildingPrivateState(queueCount,productionProgress,rally,orders,repeat,lifecycle,upgrade,repeatKind,research,hasRally,pendingRally,rallySurface,pendingRallySurface):null;SiteId=siteId;SlotId=slotId;ParentId=parentId;Phase=phase;BlockedReason=blockedReason;Heading=heading;Id=id;Owner=owner;Kind=kind;Position=position;Health=health;Progress=progress;QueueCount=PrivateState?.QueueCount??0;ProductionProgress=PrivateState?.ProductionProgress??0;Rally=PrivateState?.Rally??default(NavPoint);} public int Id{get;} public PlayableOwner Owner{get;} public PlayableBuildingKind Kind{get;} public NavPoint Position{get;} public int Health{get;} public PlayableRepairTowerSnapshot Healing{get;} public PlayableTurretSnapshot Turret{get;} public double MaxHealth{get;} public double? ExactHealth{get;} public double Progress{get;} public PlayableEntityKind? LaunchKind{get;} public bool LaunchUpgraded{get;} public int LaunchPhase{get;} public double LaunchTime{get;} public double BoostRemaining{get;} public int ConcreteLevel{get;} public int WeaponSystemsLevel{get;} public bool BoostSelling{get;} public bool BoostWearDamage{get;} public bool BoostRepairing{get;} public double? BoostWorkRemaining{get;} public double SystemFailureRemaining{get;} public bool SystemsDisabled=>SystemFailureRemaining>0; public bool ScientificCenterUpgraded{get;} public bool ProducerUpgraded{get;} public bool ModelUpgraded=>RefineryUpgraded||ScientificCenterUpgraded||ProducerUpgraded; public bool RefineryUpgraded{get;} public PlayableBuildingPrivateState PrivateState{get;} public int QueueCount{get;} public double ProductionProgress{get;} public NavPoint Rally{get;} public int SiteId{get;} public int SlotId{get;} public int ParentId{get;} public ConstructionPhase Phase{get;} public string BlockedReason{get;} public double Heading{get;} }
    // Visual launch binding; ballistic flight and contacts remain authoritative and unchanged.
    public sealed class ShkvalLaunchSnapshot
    {
        public ShkvalLaunchSnapshot(int barrel,BallisticPoint ground,double hull,double turret,bool upgraded,BallisticPoint tangent,double duration,double startHeight,double pitch=ShkvalLaunchGeometry.NeutralPitch,BallisticPoint? start=null)
        {Barrel=barrel;Ground=ground;Hull=hull;Turret=turret;Upgraded=upgraded;Tangent=tangent;Duration=duration;StartHeight=startHeight;Pitch=pitch;Start=start??new BallisticPoint(ground.X,startHeight,ground.Z);}
        public BallisticPoint Start{get;} public double Pitch{get;} public double StartHeight{get;} public int Barrel{get;} public BallisticPoint Ground{get;} public double Hull{get;} public double Turret{get;} public bool Upgraded{get;} public BallisticPoint Tangent{get;} public double Duration{get;}
    }
    public sealed class PlayableProjectileSnapshot
    {
        public PlayableProjectileSnapshot(int id,int ownerId,int targetId,NavPoint position,PlayableEntityKind kind=PlayableEntityKind.Tank,double heading=0,double height=1,double pitch=0,PlayableOwner faction=PlayableOwner.Player,double age=0,bool visible=true,PlayableImpactMarker marker=null,ShkvalLaunchSnapshot launch=null,long? directLaunchTick=null,int directBarrel=0,bool rocket=false)
        {Rocket=rocket;DirectLaunchTick=directLaunchTick;DirectBarrel=directBarrel;Launch=launch;Id=id;OwnerId=ownerId;TargetId=targetId;Position=position;Kind=kind;Heading=heading;Height=height;Pitch=pitch;Faction=faction;Age=age;Visible=visible;Marker=marker;}
        // Transient presentation metadata. Restored shots resume from their in-flight pose.
        public bool Rocket{get;}
        public long? DirectLaunchTick{get;}
        public int DirectBarrel{get;}
        public ShkvalLaunchSnapshot Launch{get;}
        public int Id{get;}public int OwnerId{get;}public int TargetId{get;}public NavPoint Position{get;}public PlayableEntityKind Kind{get;}public double Heading{get;}public double Height{get;}public double Pitch{get;}public PlayableOwner Faction{get;}public double Age{get;}public bool Visible{get;}public PlayableImpactMarker Marker{get;}
    }
    public sealed class PlayableImpactMarker
    {
        public PlayableImpactMarker(NavPoint position,double radius,double opacity,double contactProgress=0)
        {Position=position;Radius=radius;Opacity=opacity;ContactProgress=contactProgress;}
        public double ContactProgress{get;}
        public NavPoint Position{get;}public double Radius{get;}public double Opacity{get;}
    }
    public sealed class PlayableImpactSnapshot
    {
        public PlayableImpactSnapshot(int id,PlayableOwner owner,BallisticPoint point,double radius,long tick,int visibleMask){Id=id;Owner=owner;Point=point;Radius=radius;Tick=tick;VisibleMask=visibleMask;}
        public int Id{get;}public PlayableOwner Owner{get;}public BallisticPoint Point{get;}public double Radius{get;}public long Tick{get;}public int VisibleMask{get;}
    }
    public sealed class PlayableRuntimeMetrics { public PlayableRuntimeMetrics(double tickCpuMilliseconds,double tickIntervalMilliseconds,double commandLatencyMilliseconds,int commandBacklog,int errors,int navigationPending=0,int missedDeadlines=0,double maximumTickCpu=0){NavigationPending=navigationPending;MissedDeadlines=missedDeadlines;MaximumTickCpu=maximumTickCpu;TickCpuMilliseconds=tickCpuMilliseconds;TickIntervalMilliseconds=tickIntervalMilliseconds;CommandLatencyMilliseconds=commandLatencyMilliseconds;CommandBacklog=commandBacklog;Errors=errors;} public int NavigationPending{get;} public int MissedDeadlines{get;} public double MaximumTickCpu{get;} public double TickCpuMilliseconds{get;} public double TickIntervalMilliseconds{get;} public double CommandLatencyMilliseconds{get;} public int CommandBacklog{get;} public int Errors{get;} }
    public sealed class PlayableSnapshot
    {
#if UNITY_INCLUDE_TESTS
        [ThreadStatic] internal static long EnvelopeCopiesForTests;
#endif
        private PlayableSnapshot CopyEnvelope()
        {
#if UNITY_INCLUDE_TESTS
            EnvelopeCopiesForTests++;
#endif
            return (PlayableSnapshot)MemberwiseClone();
        }
        private static class EmptyCollection<T>
        { internal static readonly System.Collections.ObjectModel.ReadOnlyCollection<T> Value=Array.AsReadOnly(Array.Empty<T>()); }
        private static System.Collections.ObjectModel.ReadOnlyCollection<T> Close<T>(T[] values)
            =>values==null||values.Length==0?EmptyCollection<T>.Value:Array.AsReadOnly((T[])values.Clone());
        private static System.Collections.ObjectModel.ReadOnlyCollection<T> CloseRequired<T>(T[] values)
            =>values.Length==0?EmptyCollection<T>.Value:Array.AsReadOnly((T[])values.Clone());
        // One synchronous publication supplies these already detached values. Keep
        // the fluent API's array ownership rules, without six envelope copies.
        internal PlayableSnapshot WithPresentation(OrbitalMineSnapshot[] mines,OrbitalMineBlastSnapshot[] blasts,
            OrbitalEscalationSnapshot orbital,OrbitalScanSnapshot[] scans,OrbitalScanLine[] lines,
            OrbitalScanTriangle[] triangles,PlayableTeamSignal[] signals,PlayableMatchEvent[] events)
        {
            return WithPresentation(mines,blasts,orbital,scans,OrbitalDrawView.Ready(lines,triangles??Array.Empty<OrbitalScanTriangle>()),signals,events);
        }

        internal PlayableSnapshot WithPresentation(OrbitalMineSnapshot[] mines,OrbitalMineBlastSnapshot[] blasts,
            OrbitalEscalationSnapshot orbital,OrbitalScanSnapshot[] scans,OrbitalDrawView scanView,
            PlayableTeamSignal[] signals,PlayableMatchEvent[] events)
        {
            var copy=CopyEnvelope();
            copy.Mines=Array.AsReadOnly(mines);copy.MineBlasts=Array.AsReadOnly(blasts);
            copy.Orbital=orbital;copy.OrbitalScans=Array.AsReadOnly(scans);
            copy.scanView=scanView;
            copy.TeamSignals=Close(signals);copy.MatchEvents=Close(events);return copy;
        }
        public IReadOnlyList<OrbitalMineSnapshot> Mines{get;private set;}=Array.Empty<OrbitalMineSnapshot>();
        public IReadOnlyList<OrbitalMineBlastSnapshot> MineBlasts{get;private set;}=Array.Empty<OrbitalMineBlastSnapshot>();
        public PlayableSnapshot WithMines(OrbitalMineSnapshot[] mines,OrbitalMineBlastSnapshot[] blasts){var copy=CopyEnvelope();copy.Mines=Array.AsReadOnly(mines);copy.MineBlasts=Array.AsReadOnly(blasts);return copy;}
        private OrbitalDrawView scanView=OrbitalDrawView.Empty;
        public IReadOnlyList<OrbitalScanLine> ScanLines=>scanView.Read().ReadOnlyLines;
        public IReadOnlyList<OrbitalScanTriangle> ScanTriangles=>scanView.Read().ReadOnlyFaces;
        public PlayableSnapshot WithScanLines(OrbitalScanLine[] lines,OrbitalScanTriangle[] triangles=null){var copy=CopyEnvelope();copy.scanView=OrbitalDrawView.Ready(lines,triangles??Array.Empty<OrbitalScanTriangle>());return copy;}
        public IReadOnlyList<OrbitalScanSnapshot> OrbitalScans{get;private set;}=Array.Empty<OrbitalScanSnapshot>();
        public PlayableSnapshot WithOrbitalScans(OrbitalScanSnapshot[] scans){var copy=CopyEnvelope();copy.OrbitalScans=Array.AsReadOnly(scans);return copy;}
        public OrbitalEscalationSnapshot Orbital{get;private set;}=OrbitalEscalationSnapshot.Empty;
        public PlayableSnapshot WithOrbital(OrbitalEscalationSnapshot state){var copy=CopyEnvelope();copy.Orbital=state;return copy;}

        public IReadOnlyList<PlayableMatchEvent> MatchEvents{get;private set;}=Array.Empty<PlayableMatchEvent>();
        public PlayableSnapshot WithMatchEvents(PlayableMatchEvent[] events){var copy=CopyEnvelope();copy.MatchEvents=Close(events);return copy;}
        public IReadOnlyList<PlayableAlliedOrder> AlliedOrders { get; private set; } = Array.Empty<PlayableAlliedOrder>();
        public PlayableSnapshot WithAlliedOrders(PlayableAlliedOrder[] orders)
        {
            if ((orders == null || orders.Length == 0) && AlliedOrders.Count == 0) return this;
            var copy = CopyEnvelope();
            copy.AlliedOrders = Close(orders);
            return copy;
        }

        public IReadOnlyList<PlayableTeamSignal> TeamSignals{get;private set;}=Array.Empty<PlayableTeamSignal>();
        public PlayableSnapshot WithTeamSignals(PlayableTeamSignal[] signals){var copy=CopyEnvelope();copy.TeamSignals=Close(signals);return copy;}
        public IReadOnlyList<PlayableBuildingDestruction> BuildingDestructions{get;}
        public IReadOnlyList<PlayableWreckSnapshot> Wrecks{get;}

        public BattleMarkView BattleMarks { get; private set; } = BattleMarkView.Empty;
        internal PlayableSnapshot WithBattleMarks(BattleMarkView marks)
        {
            if (ReferenceEquals(marks, BattleMarks)) return this;
            var copy = CopyEnvelope(); copy.BattleMarks = marks; return copy;
        }

        private IReadOnlyList<PlayableGroundTrail> visibleTrails;
        private Lazy<IReadOnlyList<PlayableGroundTrail>> pendingTrails;
        private PlayableGroundTrail[] pendingTrailSource;
        public IReadOnlyList<PlayableGroundTrail> GroundTrails
        {
            get => pendingTrails?.Value ?? visibleTrails;
            private set { visibleTrails = value; pendingTrails = null; pendingTrailSource = null; }
        }

        internal PlayableSnapshot WithDeferredTrails(PlayableGroundTrail[] detached)
        {
            if (detached.Length == 0) return this;
            var copy = CopyEnvelope();
            var vision = Vision;
            copy.pendingTrailSource = detached;
            copy.pendingTrails = new Lazy<IReadOnlyList<PlayableGroundTrail>>(
                () => Array.AsReadOnly(GroundTrailJournal.FilterVisible(detached, vision)));
            return copy;
        }

        internal bool HasTrailSource(PlayableGroundTrail[] detached, TeamVisionSnapshot vision)
            => ReferenceEquals(pendingTrailSource, detached) && ReferenceEquals(Vision, vision);

        internal PlayableSnapshot WithFrameTrails(PlayableGroundTrail[] detached)
            => WithVisibleTrails(Array.AsReadOnly(detached));

        internal PlayableSnapshot WithVisibleTrails(IReadOnlyList<PlayableGroundTrail> visible)
        {
            var copy = CopyEnvelope();
            copy.GroundTrails = visible;
            return copy;
        }
        internal PlayableSnapshot WithFrameMetrics(PlayableRuntimeMetrics metrics)
        {
            var copy = CopyEnvelope();
            copy.Metrics = metrics;
            return copy;
        }
        internal PlayableSnapshot WithReplayCombat(long tick, IReadOnlyList<PlayableSoundEvent> sounds,
            IReadOnlyList<PlayableProjectileSnapshot> shots, IReadOnlyList<PlayableImpactSnapshot> impacts)
        {
            var copy = CopyEnvelope();
            copy.Tick = tick;
            copy.Sounds = sounds;
            copy.Projectiles = shots;
            copy.Impacts = impacts;
            return copy;
        }

        public CampaignMissionView Mission{get;}
        public IReadOnlyList<Spacewars.Simulation.Ai.AiIntelEnvelope> IntelEnvelopes{get;}
        public IReadOnlyList<KnownRelay> MapRelayControl{get;}
        public PlayableDominationSnapshot? Domination{get;}
        public PlayableSnapshot(string profileId,int profileRevision,long generation,int seed,long sequence,long tick,RuntimeStatus status,bool paused,PlayableMatchOutcome outcome,int credits,NavGeometry geometry,PlayableEntitySnapshot[] entities,PlayableBuildingSnapshot[] buildings,PlayableProjectileSnapshot[] projectiles,PlayableRuntimeMetrics metrics,string failure,TerritorySiteSnapshot[] sites=null,double incomePerSecond=0,TeamVisionSnapshot vision=null,TerritorySite[] discoveredSites=null,PlayablePopulationSnapshot population=null,PlayableImpactSnapshot[] impacts=null,PlayableResearchAvailabilitySnapshot[] researchAvailability=null,PlayableResearchOrderSnapshot[] ownerResearch=null,PlayablePublicScoutObjective[] publicScoutObjectives=null,PlayableCenterDamageSnapshot[] ownCenterDamage=null,PlayableRouteProof[] routeProofs=null,PlayableArtillerySupportSnapshot[] artillerySupport=null,PlayableOwner owner=PlayableOwner.Player,double? exactCredits=null,string ownerId=null,int team=-1,OfflineParticipant[] participants=null,PlayableProfile activeProfile=null,int homeSiteId=0,bool ownerEliminated=false,double settledIncome=0,Spacewars.Simulation.Ai.AiIntelEnvelope[] intelEnvelopes=null,PlayableSoundEvent[] sounds=null,PlayableIncomeEvent[] incomeEvents=null,CampaignMissionView mission=null,PlayableGroundTrail[] groundTrails=null,PlayableBuildingDestruction[] buildingDestructions=null,PlayableWreckSnapshot[] wrecks=null,TerritorySite[] publicSites=null,KnownRelay[] mapRelayControl=null,int relayTransferRecipients=0,Dictionary<PlayableOwner,double> relayRecipientIncome=null,PlayableDominationSnapshot? domination=null)
        {
            Domination=domination;
            RelayTransferRecipients=relayTransferRecipients;
            RelayRecipientIncome=relayRecipientIncome==null?NoRelayRecipientIncome:
                new System.Collections.ObjectModel.ReadOnlyDictionary<PlayableOwner,double>(new Dictionary<PlayableOwner,double>(relayRecipientIncome));
            MapRelayControl=Close(mapRelayControl);
            PublicSites=Close(publicSites??discoveredSites??sites?.Select(s=>s.Site).ToArray());Wrecks=Close(wrecks);BuildingDestructions=Close(buildingDestructions);GroundTrails=Close(groundTrails);Mission=mission;IncomeEvents=Close(incomeEvents);Sounds=Close(sounds);IntelEnvelopes=Close(intelEnvelopes);SettledIncome=settledIncome;OwnerEliminated=ownerEliminated;HomeSiteId=homeSiteId>0?homeSiteId:(sites??Array.Empty<TerritorySiteSnapshot>()).Where(x=>x.Owner==owner&&x.Site.Kind==PlayableBuildingKind.Headquarters).OrderBy(x=>x.Site.Id).Select(x=>x.Site.Id).FirstOrDefault();ActiveProfile=activeProfile;OwnerId=ownerId??(owner==PlayableOwner.Player?"player-1":"enemy-1");Team=team<0?(int)owner:team;Participants=Close(participants);ExactCredits=exactCredits??credits;Owner=owner;ArtillerySupport=Close(artillerySupport);RouteProofs=Array.AsReadOnly(Array.ConvertAll(routeProofs??Array.Empty<PlayableRouteProof>(),x=>x.Copy()));OwnCenterDamage=Array.AsReadOnly(Array.ConvertAll(ownCenterDamage??Array.Empty<PlayableCenterDamageSnapshot>(),x=>x.Copy()));PublicScoutObjectives=Close(publicScoutObjectives);ResearchAvailability=Close(researchAvailability);OwnerResearch=Close(ownerResearch);Impacts=Close(impacts);Population=population;Vision=vision;DiscoveredSites=Close(discoveredSites);Sites=Close(sites);IncomePerSecond=incomePerSecond;ProfileId=profileId;ProfileRevision=profileRevision;Generation=generation;Seed=seed;Sequence=sequence;Tick=tick;Status=status;Paused=paused;Outcome=outcome;Credits=credits;Geometry=geometry;entityRows=CloseRequired(entities);buildingRows=CloseRequired(buildings);Projectiles=CloseRequired(projectiles);Metrics=metrics;Failure=failure;}
        public double OwnerHealthMultiplier => OfflineParticipant.HealthMultiplier(Participants,Owner);
        public double SettledIncome{get;} public bool OwnerEliminated{get;} public int HomeSiteId{get;} public string OwnerId{get;} public int Team{get;} public IReadOnlyList<OfflineParticipant> Participants{get;}
        public int RelayTransferRecipients {get;}
        private static readonly IReadOnlyDictionary<PlayableOwner,double> NoRelayRecipientIncome=
            new System.Collections.ObjectModel.ReadOnlyDictionary<PlayableOwner,double>(new Dictionary<PlayableOwner,double>());
        public IReadOnlyDictionary<PlayableOwner,double> RelayRecipientIncome {get;}
        public bool IsHostile(PlayableOwner other)=>Participants.Count==0?other!=Owner:Participants[(int)other].Team!=Team;
        public PlayablePopulationSnapshot Population{get;} public TeamVisionSnapshot Vision{get;} public IReadOnlyList<TerritorySite> DiscoveredSites{get;} public IReadOnlyList<TerritorySite> PublicSites{get;} public IReadOnlyList<TerritorySiteSnapshot> Sites{get;} public IReadOnlyList<PlayableResearchAvailabilitySnapshot> ResearchAvailability{get;} public IReadOnlyList<PlayableResearchOrderSnapshot> OwnerResearch{get;} public IReadOnlyList<PlayablePublicScoutObjective> PublicScoutObjectives{get;} public double IncomePerSecond{get;}
        public IReadOnlyList<PlayableImpactSnapshot> Impacts{get;private set;}
        public IReadOnlyList<PlayableSoundEvent> Sounds{get;private set;}
        public IReadOnlyList<PlayableIncomeEvent> IncomeEvents{get;}
        public IReadOnlyList<PlayableCenterDamageSnapshot> OwnCenterDamage{get;}
        public IReadOnlyList<PlayableRouteProof> RouteProofs{get;private set;}
        internal PlayableSnapshot WithDecisionRoutes(PlayableRouteProof[] proofs)
        {
            var copy=CopyEnvelope();copy.RouteProofs=Close(proofs);return copy;
        }
        public IReadOnlyList<PlayableArtillerySupportSnapshot> ArtillerySupport{get;private set;}
        internal PlayableSnapshot WithDecisionArtillery(PlayableArtillerySupportSnapshot[] support)
        {
            var copy=CopyEnvelope();copy.ArtillerySupport=Close(support);return copy;
        }
        public PlayableProfile ActiveProfile {get;}
        private readonly IReadOnlyList<PlayableEntitySnapshot> entityRows;
        private Func<IReadOnlyList<PlayableEntitySnapshot>> readEntityRows;
        private readonly IReadOnlyList<PlayableBuildingSnapshot> buildingRows;
        private Func<IReadOnlyList<PlayableBuildingSnapshot>> readBuildingRows;
        // Called only while constructing a fresh, unpublished envelope.
        internal void SetFrameRows(Func<IReadOnlyList<PlayableEntitySnapshot>> units, Func<IReadOnlyList<PlayableBuildingSnapshot>> buildings)
        {
            readEntityRows = units;
            readBuildingRows = buildings;
        }

        public PlayableOwner Owner{get;} public string ProfileId{get;} public int ProfileRevision{get;} public long Generation{get;} public int Seed{get;} public long Sequence{get;} public long Tick{get;private set;} public RuntimeStatus Status{get;} public bool Paused{get;} public PlayableMatchOutcome Outcome{get;} public int Credits{get;} public double ExactCredits{get;} public NavGeometry Geometry{get;} public IReadOnlyList<PlayableEntitySnapshot> Entities => readEntityRows?.Invoke() ?? entityRows; public IReadOnlyList<PlayableBuildingSnapshot> Buildings => readBuildingRows?.Invoke() ?? buildingRows; public IReadOnlyList<PlayableProjectileSnapshot> Projectiles{get;private set;} public PlayableRuntimeMetrics Metrics{get;private set;} public string Failure{get;}
    }
}
