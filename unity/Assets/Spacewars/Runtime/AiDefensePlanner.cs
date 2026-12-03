using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
#if UNITY_INCLUDE_TESTS
using Newtonsoft.Json;
#endif
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    // Authority-owned defense transaction. Inputs are detached owner observations;
    // reachability and distance come from the ordinary native route proofs.
    public sealed class AiDefensePlanner
    {
#if UNITY_INCLUDE_TESTS
        private sealed class CoverageGuardReadback{public string Guard;public bool Evaluated;public bool? Pass;public object Data;}
        internal static Action<string> TechnologyCoverageReadbackForTests;
        internal static string TechnologyCoverageOwnerFilterForTests;
#endif
        internal int ProtectedUnit{get;set;}
        public const string Policy="defense";
        private readonly string owner;private readonly long generation;
        private long armyId,nextId=1,pendingId,pendingGeneration;
        private int targetId;
        private bool emergencyObserved;
        private double previousDistance=double.MaxValue,previousTargetHealth=-1;
        internal bool EmergencyObserved=>emergencyObserved;
        internal bool Recovering => Active && targetId == 0;
        private const int RecoverySlot = 30004;
        internal static bool RecoveryOrder(PlayableAiAction action) =>
            action.SlotId == RecoverySlot && (action.Kind == PlayableCommandKind.Move || action.Kind == PlayableCommandKind.AttackMove);
        public long ArmyId=>armyId;
        public long PendingId=>pendingId;
        internal long PendingGeneration=>pendingGeneration;
        public bool Active=>armyId!=0;
        public AiDefensePlanner(string owner,long generation)
        {if(string.IsNullOrWhiteSpace(owner)||generation<=0)throw new ArgumentException("Defense identity");this.owner=owner;this.generation=generation;}
        private void Bind(PlayableAiObservation o)
        {if(o==null||o.OwnerId!=owner||o.Generation!=generation)throw new ArgumentException("Defense observation binding");}
        internal static PlayableEntitySnapshot[] LastHeadquartersAttackers(PlayableAiObservation o)
        {
            var headquarters=o.Buildings.Where(b=>b.Owner==o.Owner&&b.Health>0&&b.Phase!=ConstructionPhase.Pending&&b.Kind==PlayableBuildingKind.Headquarters).ToArray();
            if(headquarters.Length!=1)return Array.Empty<PlayableEntitySnapshot>();
            var sources=o.OwnCenterDamage.Where(d=>d.CenterId==headquarters[0].Id).Select(d=>d.AttackerId).ToArray();
            return o.Entities.Where(e=>sources.Contains(e.Id)&&o.IsHostile(e.Owner)&&e.Health>0&&o.Vision!=null&&o.Vision.IsVisible(e.Position)).OrderBy(e=>e.Id).ToArray();
        }
        public static PlayableEntitySnapshot[] Threats(PlayableAiObservation o,PlayableProfile p)
        {
            var centers=o.Buildings.Where(b=>b.Owner==o.Owner&&b.Health>0&&b.Phase==ConstructionPhase.Ready).ToArray();
            return o.Entities.Where(e=>o.IsHostile(e.Owner)&&e.Health>0&&centers.Any(c=>Distance(e.Position,c.Position)<=(DefenseRange(c,p))))
                .Concat(LastHeadquartersAttackers(o)).GroupBy(e=>e.Id).Select(g=>g.First()).OrderBy(e=>e.Id).ToArray();
        }
        private static PlayableEntitySnapshot[] LocalThreats(PlayableAiObservation o,PlayableProfile p,PlayableEntitySnapshot target)
        {
            var centers=o.Buildings.Where(b=>b.Owner==o.Owner&&b.Health>0&&b.Phase==ConstructionPhase.Ready&&Distance(target.Position,b.Position)<=(DefenseRange(b,p))).ToArray();
            return Threats(o,p).Where(e=>centers.Any(c=>Distance(e.Position,c.Position)<=(DefenseRange(c,p)))).ToArray();
        }
        // Infrastructure uses the existing base perimeter, not a new hidden query/radius.
        private static double DefenseRange(PlayableBuildingSnapshot b,PlayableProfile p)=>b.Kind==PlayableBuildingKind.Headquarters?p.HeadquartersVisionRange:p.OutpostVisionRange;
        private static double Distance(NavPoint a,NavPoint b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));
        private static double RouteDistance(PlayableRouteProof r)
        {var at=r.Origin;double result=0;foreach(var point in r.Path){result+=Distance(at,point);at=point;}return result;}
        // Compatible ground damage uses one configured horizon for both sides;
        // reload is DPS, with no fabricated health/stat multiplier.
        public static double Force(PlayableEntitySnapshot[] units,PlayableProfile p,AiProfile ai,AiRosterCatalog catalog=null)
            =>ForceAgainst(units.Where(u=>catalog==null||catalog.Targets(u.Kind,"ground")),p,ai,DamageTarget.Ground);

        internal static double ForceAgainst(IEnumerable<PlayableEntitySnapshot> units,PlayableProfile p,AiProfile ai,
            params DamageTarget[] targets)=>units.Sum(u=>targets.Select(t=>PlayableUnitRules.Weapon(p,u,t).Dps)
                .DefaultIfEmpty().Max()*ai.Value("utility.forceHorizonSeconds")*PlayableUnitRules.CombatEndurance(p,u));

        internal static double ForceAgainst(IEnumerable<PlayableEntitySnapshot> units,PlayableProfile p,AiProfile ai,
            (DamageTarget Class,TargetArmour Armour)[] targets)=>units.Sum(u=>targets
                .Select(t=>PlayableUnitRules.Weapon(p,u,t.Class,armour:t.Armour).Dps)
                .DefaultIfEmpty().Max()*ai.Value("utility.forceHorizonSeconds")*PlayableUnitRules.CombatEndurance(p,u));

        internal static (DamageTarget Class,TargetArmour Armour)[] TargetClasses(IEnumerable<PlayableEntitySnapshot> units)=>
            units.Select(u=>(PlayableUnitRules.TargetFor(u.Kind),PlayableUnitRules.Armour(u.Kind))).Distinct().ToArray();
        public bool Observe(PlayableAiObservation o,AiArmyRegistry registry,PlayableProfile p,AiProfile ai=null)
        {
            Bind(o);var threats=Threats(o,p);bool entered=threats.Length>0&&!emergencyObserved;
            if(!Active){emergencyObserved=threats.Length>0;return entered;}
            var a=registry.Capture().Armies.FirstOrDefault(a=>a.Id==armyId&&a.Phase!=AiArmyPhase.Disbanded&&a.TacticalOwner==Policy);
            if(a==null){armyId=0;targetId=0;emergencyObserved=threats.Length>0;return entered;}
            if(threats.Length==0||LastHeadquartersAttackers(o).Length==0&&AiPositionDevelopmentPlanner.StaticDefenseCovers(o,p,threats))
            {
                if (!Recovering)
                {
                    // A proposal that never reached the units has no active march to recover.
                    if (a.Anchor == null && !RecoveryMembers(o,a).Any(u =>
                        u.OrderStamp?.Origin == PlayableOrderOrigin.Ai && u.OrderStamp.Kind == PlayableCommandKind.Attack))
                    {
                        registry.Disband(armyId);
                        armyId=0;
                    }
                    else
                        registry.UpdateMission(armyId,Policy,AiArmyPhase.Regrouping,o.Tick,a.Objective,anchor:a.Anchor);
                    targetId=0;
                }
                emergencyObserved=threats.Length>0;
                if (Recovering) ObserveRecovery(o,registry,ai??AiProfile.Initial);
                return entered;
            }
            emergencyObserved=true;
            var target=threats.FirstOrDefault(e=>e.Id==targetId);
            if(target==null){target=threats[0];targetId=target.Id;previousDistance=double.MaxValue;previousTargetHealth=-1;}
            var members=o.Entities.Where(u=>u.Owner==o.Owner&&a.Members.Contains(u.Id)).ToArray();
            double distance=members.Average(u=>Distance(u.Position,target.Position));
            bool progressed=distance<previousDistance&&previousDistance!=double.MaxValue||previousTargetHealth>=0&&target.Health<previousTargetHealth;
            previousDistance=Math.Min(previousDistance,distance);previousTargetHealth=target.Health;
            registry.UpdateMission(armyId,Policy,a.Members.Any(id=>o.Entities.Any(u=>u.Id==id&&u.TargetId==targetId))?AiArmyPhase.Engaging:AiArmyPhase.Advancing,o.Tick,a.Objective,anchor:a.Anchor,rally:target.Position,progressed:progressed);
            return entered;
        }
        private static PlayableEntitySnapshot[] RecoveryMembers(PlayableAiObservation o,AiArmyState army) =>
            o.Entities.Where(u=>u.Owner==o.Owner && army.Members.Contains(u.Id) &&
                AiReinforcementPolicy.Available(u)).OrderBy(u=>u.Id).ToArray();

        private void ObserveRecovery(PlayableAiObservation o,AiArmyRegistry registry,AiProfile ai)
        {
            var army=registry.CaptureArmy(armyId).Single();
            var members=RecoveryMembers(o,army);
            var unavailable=army.Members.Except(members.Select(u=>u.Id)).ToArray();
            if (unavailable.Length>0)
                registry.ReleaseMembers(armyId,Policy,unavailable);
            if (members.Length==0)
            {
                ReconcileRegistry(registry);
                return;
            }
            if (pendingId!=0 || army.Phase!=AiArmyPhase.Recovering || !army.Rally.HasValue ||
                !SettledAt(members,army.Rally.Value,ai) ||
                members.Any(u=>u.OrderStamp?.Kind!=PlayableCommandKind.AttackMove || u.OrderStamp.Tick<army.ProgressTick) ||
                members.Select(u=>u.OrderStamp.Sequence).Distinct().Count()!=1)
                return;

            // The regrouped force has executed its common assignment. A friendly
            // post can remain a normal guard, where later strategy may redeploy it.
            if (TryObjective(army.Objective,out var kind,out _) &&
                (kind==PlayableRouteTargetKind.FriendlyAnchor || kind==PlayableRouteTargetKind.TerritorialPosition))
            {
                registry.UpdateMission(armyId,Policy,AiArmyPhase.Staging,o.Tick,army.Objective,rally:army.Rally);
                registry.TryClaim(armyId,Policy,AiArmyPlanner.Policy);
            }
            else
                registry.Disband(armyId);
            armyId=0;
            targetId=0;
        }

        private static bool SettledAt(PlayableEntitySnapshot[] members,NavPoint point,AiProfile ai) =>
            members.All(u=>!u.Moving && u.CurrentOrder==null && u.Queue?.Pending==null &&
                Distance(u.Position,point)<=ai.Value("safeReinforcements.coreRadius"));

        private static string Objective(PlayableRouteTargetKind kind,int id) => ((int)kind)+":"+id;

        private static bool TryObjective(string text,out PlayableRouteTargetKind kind,out int id)
        {
            kind=default;
            id=0;
            var parts=text?.Split(':');
            if (parts?.Length!=2 || !int.TryParse(parts[0],out var value) ||
                !Enum.IsDefined(typeof(PlayableRouteTargetKind),value) || !int.TryParse(parts[1],out id) || id<=0)
                return false;
            kind=(PlayableRouteTargetKind)value;
            return true;
        }

        private static bool OnRecoveryLeg(PlayableEntitySnapshot unit,AiArmyState army,PlayableTacticalOrderKind kind)
        {
            var order=unit.CurrentOrder;
            var stamp=unit.OrderStamp;
            var command=kind==PlayableTacticalOrderKind.Move?PlayableCommandKind.Move:PlayableCommandKind.AttackMove;
            // Air formations expose the individual slot as Destination. The common
            // dispatch is identified by its authority stamp, not the slot location.
            return order?.Kind==kind && stamp?.Origin==PlayableOrderOrigin.Ai && stamp.Kind==command &&
                stamp.Sequence==order.CommandSequence && stamp.Tick>=army.ProgressTick;
        }

        private PlayableAiAction ProposeRecovery(PlayableAiObservation o,AiArmyState army,PlayableProfile p,
            AiProfile ai,AiKnowledgeState knowledge)
        {
            var members=RecoveryMembers(o,army);
            if (members.Length==0 || members.Length!=army.Members.Length ||
                members.Any(u=>u.Queue?.Pending!=null))
                return null;
            var ids=members.Select(u=>u.Id).ToArray();
            bool Covers(IEnumerable<PlayableRouteProof> routes) => routes.Select(r=>r.UnitId).Distinct().Count()==ids.Length;
            var proofs=o.RouteProofs.Where(r=>ids.Contains(r.UnitId)).ToArray();

            PlayableAiAction Order(PlayableCommandKind command, NavPoint point, int objective, PlayableRouteTargetKind kind) =>
                new PlayableAiAction(nextId,owner,o.ProfileId,o.ProfileRevision,generation,o.SnapshotSequence,
                    command,ids,point,siteId:kind==PlayableRouteTargetKind.TerritorialPosition || kind==PlayableRouteTargetKind.PublicObjective?objective:0,
                    slotId:RecoverySlot,parentId:kind==PlayableRouteTargetKind.FriendlyAnchor || kind==PlayableRouteTargetKind.TerritorialPosition?objective:0,
                    targetId:kind==PlayableRouteTargetKind.VisibleEnemy?objective:0,
                    seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);

            if (army.Phase==AiArmyPhase.Recovering)
            {
                if (!army.Rally.HasValue || members.Any(u=>OnRecoveryLeg(u,army,PlayableTacticalOrderKind.AttackMove)))
                    return null;
                // Re-evaluate an interrupted or refused common order from fresh proofs.
            }
            if (army.Anchor.HasValue && TryObjective(army.Objective,out var previousKind,out var previousId))
            {
                bool useful=previousKind switch
                {
                    PlayableRouteTargetKind.PublicObjective => AiRelayObjectives.IsRelay(o,previousId)
                        ? AiRelayObjectives.Needed(o,p,previousId) : AiPublicEnemyStarts.CanAttack(o,knowledge,previousId),
                    PlayableRouteTargetKind.FriendlyAnchor => o.Buildings.Any(b=>b.Id==previousId && b.Owner==o.Owner &&
                        b.Health>0 && b.Phase==ConstructionPhase.Ready),
                    PlayableRouteTargetKind.TerritorialPosition => true, // Every member must still have a current territorial proof.
                    PlayableRouteTargetKind.VisibleEnemy => o.Entities.Any(e=>e.Id==previousId && e.Health>0 && o.IsHostile(e.Owner)) ||
                        o.Buildings.Any(b=>b.Id==previousId && b.Health>0 && o.IsHostile(b.Owner) && o.Vision?.IsVisible(b.Position)==true),
                    _ => false
                };
                var routes=proofs.Where(r=>r.Kind==previousKind && r.TargetId==previousId &&
                    (previousKind==PlayableRouteTargetKind.VisibleEnemy ||
                        (previousKind==PlayableRouteTargetKind.PublicObjective ? AiTacticalExecutor.SafeOffensiveRoute(o,r,p,knowledge) :
                            AiTacticalExecutor.SafeRoute(o,r,p,knowledge)))).ToArray();
                if (useful && Covers(routes))
                {
                    var point=routes.OrderByDescending(r=>r.Radius).ThenBy(r=>r.UnitId).First().Goal;
                    return Order(PlayableCommandKind.AttackMove,point,previousId,previousKind);
                }
            }

            var homes=proofs.Where(r=>r.Kind==PlayableRouteTargetKind.FriendlyAnchor &&
                o.Buildings.Any(b=>b.Id==r.TargetId && AiReinforcementPolicy.Home(o,b)) &&
                AiTacticalExecutor.SafeRoute(o,r,p,knowledge)).GroupBy(r=>r.TargetId).Where(Covers)
                .OrderBy(g=>g.GroupBy(r=>r.UnitId).Sum(u=>u.Min(AiTacticalExecutor.RouteLength))).ThenBy(g=>g.Key).ToArray();
            if (army.Rally.HasValue && SettledAt(members,army.Rally.Value,ai))
            {
                var post=proofs.Where(r=>r.Kind==PlayableRouteTargetKind.TerritorialPosition &&
                    AiTacticalExecutor.SafeRoute(o,r,p,knowledge)).GroupBy(r=>(r.TargetId,r.Goal)).Where(Covers)
                    .OrderBy(g=>g.Sum(AiTacticalExecutor.RouteLength)).ThenBy(g=>g.Key.TargetId).FirstOrDefault();
                if (post!=null)
                    return Order(PlayableCommandKind.AttackMove,post.Key.Goal,post.Key.TargetId,PlayableRouteTargetKind.TerritorialPosition);
                if (homes.Length>0)
                {
                    var home=homes.First();
                    var point=home.OrderByDescending(r=>r.Radius).ThenBy(r=>r.UnitId).First().Goal;
                    return Order(PlayableCommandKind.AttackMove,point,home.Key,PlayableRouteTargetKind.FriendlyAnchor);
                }
            }
            if (army.Rally.HasValue && members.Any(u=>OnRecoveryLeg(u,army,PlayableTacticalOrderKind.Move)))
                return null;
            if (homes.Length==0) return null;
            var regroup=homes[0];
            var regroupPoint=regroup.OrderByDescending(r=>r.Radius).ThenBy(r=>r.UnitId).First().Goal;
            return Order(PlayableCommandKind.Move,regroupPoint,regroup.Key,PlayableRouteTargetKind.FriendlyAnchor);
        }

        internal bool OwnsRecoveryOrder(PlayableAiObservation o,AiArmyRegistry registry,PlayableAiAction action)
        {
            if (!Recovering || !RecoveryOrder(action)) return false;
            var army=registry.CaptureArmy(armyId).SingleOrDefault(a=>a.TacticalOwner==Policy && a.Phase!=AiArmyPhase.Disbanded);
            return army!=null && army.Members.SequenceEqual(action.EntityIds) &&
                RecoveryMembers(o,army).Select(u=>u.Id).SequenceEqual(action.EntityIds);
        }

        private sealed class Choice {public long ArmyId;public PlayableEntitySnapshot[] Units;public PlayableEntitySnapshot Target;public double Distance;}
        private static PlayableRouteProof Route(PlayableAiObservation o,PlayableEntitySnapshot u,PlayableEntitySnapshot target)=>
            !PlayableUnitRules.CanDamage(u.Kind,PlayableUnitRules.TargetFor(target.Kind)) ? null :
            o.RouteProofs.FirstOrDefault(r=>r.UnitId==u.Id&&r.Owner==o.Owner&&r.Generation==o.Generation&&r.Tick==o.Tick&&r.Origin.Equals(u.Position)&&r.Kind==PlayableRouteTargetKind.VisibleEnemy&&r.TargetId==target.Id);
        private static bool CanReassignOrder(PlayableEntitySnapshot unit,bool airRaid)
        {
            if(unit.CurrentOrder!=null && unit.OrderStamp?.Origin==PlayableOrderOrigin.Human)return false;
            var queue=unit.Queue;
            return queue==null || airRaid && queue.Pending==null && queue.Deferred.Count==0 &&
                (queue.Active==null || queue.Active.AiActionId>0);
        }
        private bool LocalScout(PlayableAiObservation o,PlayableProfile p,AiArmyRegistry registry,PlayableEntitySnapshot u,PlayableEntitySnapshot target)=>
            u.Owner==o.Owner&&u.Health>0&&u.Kind==PlayableEntityKind.Explorer&&u.Id!=ProtectedUnit&&!u.Held&&
            CanReassignOrder(u,target.Kind==PlayableEntityKind.Hawk)&&
            (registry.ArmyFor(u.Id)==0||registry.CanYieldScout(u.Id))&&
            o.Buildings.Any(b=>b.Owner==o.Owner&&b.Health>0&&b.Phase==ConstructionPhase.Ready&&
                Distance(target.Position,b.Position)<=DefenseRange(b,p)&&Distance(u.Position,b.Position)<=DefenseRange(b,p));
        // O5 read-only coverage. Broad A3 threats/preemption remain unchanged.
        // A registry Active bit or Scheduled intent is not applied physical defense.
        public bool CoversTechnologyThreats(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiArmyRegistry registry,IEnumerable<PlayableAiTraceRecord> records)
            =>CoversCurrentThreats(o,p,ai,registry,records,true);
        internal bool StructurallyCoversThreats(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiArmyRegistry registry,IEnumerable<PlayableAiTraceRecord> records)
            =>CoversCurrentThreats(o,p,ai,registry,records,false);
        private bool CoversCurrentThreats(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiArmyRegistry registry,IEnumerable<PlayableAiTraceRecord> records,bool requireRoutes)
        {
            Bind(o);var threats=Threats(o,p);if(threats.Length==0)return true;
            if(LastHeadquartersAttackers(o).Length==0&&AiPositionDevelopmentPlanner.StaticDefenseCovers(o,p,threats))return true;
#if UNITY_INCLUDE_TESTS
            if(requireRoutes&&TechnologyCoverageReadbackForTests!=null&&TechnologyCoverageOwnerFilterForTests==o.OwnerId)
                return CoversTechnologyThreatsReadback(o,p,ai,registry,records,threats);
#endif
            if(!Active||pendingId!=0||registry.OwnerId!=owner||registry.Generation!=generation)return false;
            var army=registry.Capture().Armies.SingleOrDefault(a=>a.Id==armyId&&a.OwnerId==owner&&a.TacticalOwner==Policy&&a.Role==AiArmyRole.MobileDefense&&a.Phase!=AiArmyPhase.Disbanded);
            var target=threats.FirstOrDefault(t=>t.Id==targetId);if(army==null||target==null)return false;
            var members=o.Entities.Where(u=>u.Owner==o.Owner&&u.Health>0&&army.Members.Contains(u.Id)&&!army.Reinforcements.Contains(u.Id)).OrderBy(u=>u.Id).ToArray();
            if(members.Length<army.MinimumViableForce||members.Any(u=>!AppliedDefenseOrder(o,u,targetId,records)||requireRoutes&&!CertifiedDefenseRoute(o,u,target,p)))return false;
            // The defended visible target must lie in EACH threatened center's existing
            // defense region. A distant committed army cannot waive another front.
            foreach(var center in o.Buildings.Where(b=>b.Owner==o.Owner&&b.Health>0&&(b.Kind==PlayableBuildingKind.Headquarters||b.Kind==PlayableBuildingKind.Outpost)))
            {
                double region=center.Kind==PlayableBuildingKind.Headquarters?p.HeadquartersVisionRange:p.OutpostVisionRange;
                if(threats.Any(t=>Distance(t.Position,center.Position)<=region)&&Distance(target.Position,center.Position)>region)return false;
            }
            // Same sufficient-force comparison as ordinary A3 admission, for the union
            // of all threatened fronts (never spend one army's force twice).
            return ForceAgainst(members,p,ai,TargetClasses(threats))>=ForceAgainst(threats,p,ai,TargetClasses(members));
        }
#if UNITY_INCLUDE_TESTS
        private bool CoversTechnologyThreatsReadback(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiArmyRegistry registry,IEnumerable<PlayableAiTraceRecord> records,PlayableEntitySnapshot[] threats)
        {
            var guards=new List<CoverageGuardReadback>();bool Guard(string name,bool pass,object data){guards.Add(new CoverageGuardReadback{Guard=name,Evaluated=true,Pass=pass,Data=data});return pass;}
            if(!Guard("Active",Active,new{Active,ArmyId=armyId}))return CoverageResult(false,guards,o);
            if(!Guard("Pending",pendingId==0,new{PendingId=pendingId,PendingGeneration=pendingGeneration}))return CoverageResult(false,guards,o);
            if(!Guard("Owner",registry.OwnerId==owner,new{Expected=owner,Actual=registry.OwnerId}))return CoverageResult(false,guards,o);
            if(!Guard("Generation",registry.Generation==generation,new{Expected=generation,Actual=registry.Generation}))return CoverageResult(false,guards,o);
            var captured=registry.Capture();var army=captured.Armies.SingleOrDefault(a=>a.Id==armyId&&a.OwnerId==owner&&a.TacticalOwner==Policy&&a.Role==AiArmyRole.MobileDefense&&a.Phase!=AiArmyPhase.Disbanded);
            if(!Guard("ArmyBinding",army!=null,new{ArmyId=armyId,TargetId=targetId,RegistryOwner=captured.OwnerId,RegistryGeneration=captured.Generation,Army=army==null?null:new{army.Id,army.OwnerId,army.TacticalOwner,army.Role,army.Phase,army.Objective,Members=army.Members.ToArray(),Reinforcements=army.Reinforcements.ToArray(),army.MinimumViableForce}}))return CoverageResult(false,guards,o);
            var target=threats.FirstOrDefault(t=>t.Id==targetId);
            if(!Guard("VisibleTarget",target!=null,new{TargetId=targetId,ThreatIds=threats.Select(t=>t.Id).ToArray(),Target=target==null?null:new{target.Id,target.Owner,target.Health,target.Position}}))return CoverageResult(false,guards,o);
            var members=o.Entities.Where(u=>u.Owner==o.Owner&&u.Health>0&&army.Members.Contains(u.Id)&&!army.Reinforcements.Contains(u.Id)).OrderBy(u=>u.Id).ToArray();
            if(!Guard("MinimumViableMembers",members.Length>=army.MinimumViableForce,new{Actual=members.Length,Required=army.MinimumViableForce,MemberIds=members.Select(u=>u.Id).ToArray()}))return CoverageResult(false,guards,o);
            foreach(var member in members)
            {
                bool applied=AppliedDefenseOrderReadback(o,member,targetId,records,guards);
                if(!applied)return CoverageResult(false,guards,o);
                bool route=CertifiedDefenseRouteReadback(o,member,target,p,guards);
                if(!route)return CoverageResult(false,guards,o);
            }
            foreach(var center in o.Buildings.Where(b=>b.Owner==o.Owner&&b.Health>0&&(b.Kind==PlayableBuildingKind.Headquarters||b.Kind==PlayableBuildingKind.Outpost)))
            {
                double region=center.Kind==PlayableBuildingKind.Headquarters?p.HeadquartersVisionRange:p.OutpostVisionRange;
                int firstLocalThreat=-1;foreach(var threat in threats)if(Distance(threat.Position,center.Position)<=region){firstLocalThreat=threat.Id;break;}
                if(firstLocalThreat<0)continue;
                double targetDistance=Distance(target.Position,center.Position);bool inRegion=targetDistance<=region;
                if(!Guard("CenterFrontRegion",inRegion,new{CenterId=center.Id,center.Kind,center.Position,Region=region,TargetId=target.Id,TargetDistance=targetDistance,ThreatId=firstLocalThreat}))return CoverageResult(false,guards,o);
            }
            double memberForce=ForceAgainst(members,p,ai,TargetClasses(threats)),threatForce=ForceAgainst(threats,p,ai,TargetClasses(members));bool sufficient=memberForce>=threatForce;
            Guard("SufficientForce",sufficient,new{MemberForce=memberForce,ThreatForce=threatForce,MemberIds=members.Select(u=>u.Id).ToArray(),ThreatIds=threats.Select(t=>t.Id).ToArray()});
            return CoverageResult(sufficient,guards,o);
        }
        private bool CoverageResult(bool covered,List<CoverageGuardReadback> guards,PlayableAiObservation o)
        {
            TechnologyCoverageReadbackForTests(JsonConvert.SerializeObject(new{OwnerId=o.OwnerId,Tick=o.Tick,ArmyId=armyId,TargetId=targetId,Covered=covered,FirstFailedGuard=guards.FirstOrDefault(g=>g.Pass==false)?.Guard,Unreached="NotEvaluated",Guards=guards}));
            return covered;
        }
        private static bool AppliedDefenseOrderReadback(PlayableAiObservation o,PlayableEntitySnapshot u,int target,IEnumerable<PlayableAiTraceRecord> records,List<CoverageGuardReadback> guards)
        {
            var order=u.CurrentOrder;var stamp=u.OrderStamp;bool held=!u.Held;
            if(!CoverageGuard(guards,"AppliedDefenseOrder.CurrentOrder",held,new{u.Id,u.Held}))return false;
            if(!CoverageGuard(guards,"AppliedDefenseOrder.CurrentOrderPresent",order!=null,new{UnitId=u.Id,Present=order!=null}))return false;
            if(!CoverageGuard(guards,"AppliedDefenseOrder.Kind",order.Kind==PlayableTacticalOrderKind.Attack,new{UnitId=u.Id,order.Kind}))return false;
            if(!CoverageGuard(guards,"AppliedDefenseOrder.Target",order.TargetId==target,new{UnitId=u.Id,Expected=target,Actual=order.TargetId}))return false;
            if(!CoverageGuard(guards,"AppliedDefenseOrder.Owner",order.Owner==o.Owner,new{UnitId=u.Id,Expected=o.Owner,Actual=order.Owner}))return false;
            if(!CoverageGuard(guards,"AppliedDefenseOrder.Generation",order.Generation==o.Generation,new{UnitId=u.Id,Expected=o.Generation,Actual=order.Generation}))return false;
            if(!CoverageGuard(guards,"AppliedDefenseOrder.Unit",order.UnitId==u.Id,new{Expected=u.Id,Actual=order.UnitId}))return false;
            bool stampMatches=stamp!=null&&stamp.Owner==o.Owner&&stamp.Generation==o.Generation&&stamp.UnitId==u.Id&&stamp.Origin==PlayableOrderOrigin.Ai&&stamp.Kind==PlayableCommandKind.Attack&&stamp.Source==PlayableAiOpeningComposition.SourceIdentity&&stamp.ActionId>0&&stamp.JobId==stamp.ActionId&&stamp.Sequence==order.CommandSequence&&stamp.Tick==order.IssuedTick&&stamp.Tick<=o.Tick;
            if(!CoverageGuard(guards,"AppliedDefenseOrder.Stamp",stampMatches,new{Stamp=stamp==null?null:new{stamp.Owner,stamp.Generation,stamp.UnitId,stamp.Origin,stamp.Kind,stamp.Source,stamp.ActionId,stamp.JobId,stamp.Sequence,stamp.Tick}}))return false;
            var applied=(records??Array.Empty<PlayableAiTraceRecord>()).FirstOrDefault(r=>r.Policy==Policy&&r.Kind==PlayableCommandKind.Attack&&r.OwnerId==o.OwnerId&&r.SourceIdentity==stamp.Source&&r.ActionId==stamp.ActionId&&r.CommandSequence==stamp.Sequence&&r.ApplicationTick==stamp.Tick&&r.Status==PlayableAiDeliveryStatus.Applied&&r.RuntimeStatus==PlayableCommandStatus.Applied&&r.ReceiptIdentity?.Generation==o.Generation&&r.ReceiptIdentity.OwnerId==o.OwnerId);
            return CoverageGuard(guards,"AppliedDefenseOrder.AppliedReceipt",applied!=null,new{Receipt=applied==null?null:new{applied.Policy,applied.Kind,applied.OwnerId,applied.SourceIdentity,applied.ActionId,applied.CommandSequence,applied.ApplicationTick,applied.Status,applied.RuntimeStatus,ReceiptIdentity=applied.ReceiptIdentity}});
        }
        private static bool CertifiedDefenseRouteReadback(PlayableAiObservation o,PlayableEntitySnapshot u,PlayableEntitySnapshot target,PlayableProfile p,List<CoverageGuardReadback> guards)
        {
            var r=Route(o,u,target);bool certified=r!=null&&r.GeometryRevision>0&&r.Radius==PlayableUnitRules.Radius(p,u.Kind)&&r.Target.Equals(target.Position)&&r.Path.Count>0&&r.Path.Last().Equals(r.Goal);
            return CoverageGuard(guards,"CertifiedDefenseRoute",certified,new{UnitId=u.Id,Proof=r==null?null:new{r.UnitId,r.Owner,r.Generation,r.Tick,r.GeometryRevision,r.Radius,r.Target,Path=r.Path.ToArray(),r.Goal}});
        }
        private static bool CoverageGuard(List<CoverageGuardReadback> guards,string name,bool pass,object data){guards.Add(new CoverageGuardReadback{Guard=name,Evaluated=true,Pass=pass,Data=data});return pass;}
#endif
        private static bool AppliedDefenseOrder(PlayableAiObservation o,PlayableEntitySnapshot u,int target,IEnumerable<PlayableAiTraceRecord> records)
        {
            var order=u.CurrentOrder;var stamp=u.OrderStamp;
            return !u.Held&&order!=null&&order.Kind==PlayableTacticalOrderKind.Attack&&order.TargetId==target&&order.Owner==o.Owner&&order.Generation==o.Generation&&order.UnitId==u.Id&&
                stamp!=null&&stamp.Owner==o.Owner&&stamp.Generation==o.Generation&&stamp.UnitId==u.Id&&stamp.Origin==PlayableOrderOrigin.Ai&&stamp.Kind==PlayableCommandKind.Attack&&stamp.Source==PlayableAiOpeningComposition.SourceIdentity&&
                stamp.ActionId>0&&stamp.JobId==stamp.ActionId&&stamp.Sequence==order.CommandSequence&&stamp.Tick==order.IssuedTick&&stamp.Tick<=o.Tick&&
                (records??Array.Empty<PlayableAiTraceRecord>()).Any(r=>r.Policy==Policy&&r.Kind==PlayableCommandKind.Attack&&r.OwnerId==o.OwnerId&&r.SourceIdentity==stamp.Source&&r.ActionId==stamp.ActionId&&
                    r.CommandSequence==stamp.Sequence&&r.ApplicationTick==stamp.Tick&&r.Status==PlayableAiDeliveryStatus.Applied&&r.RuntimeStatus==PlayableCommandStatus.Applied&&r.ReceiptIdentity?.Generation==o.Generation&&r.ReceiptIdentity.OwnerId==o.OwnerId);
        }
        private static bool CertifiedDefenseRoute(PlayableAiObservation o,PlayableEntitySnapshot u,PlayableEntitySnapshot target,PlayableProfile p)
        {
            var r=Route(o,u,target);return r!=null&&r.GeometryRevision>0&&r.Radius==PlayableUnitRules.Radius(p,u.Kind)&&r.Target.Equals(target.Position)&&r.Path.Count>0&&r.Path.Last().Equals(r.Goal);
        }
        // Current proof requests use the existing detached native observer/router. No
        // cached proof, hidden query delegate, attention/army claim or new state schema.
        public IReadOnlyList<PlayableRouteRequest> TechnologyCoverageRoutes(PlayableAiObservation o,PlayableProfile p,AiArmyRegistry registry,IEnumerable<PlayableAiTraceRecord> records)
        {
            Bind(o);if(!Active||pendingId!=0)return Array.Empty<PlayableRouteRequest>();
            var target=Threats(o,p).FirstOrDefault(t=>t.Id==targetId);if(target==null)return Array.Empty<PlayableRouteRequest>();
            var army=registry.Capture().Armies.FirstOrDefault(a=>a.Id==armyId&&a.TacticalOwner==Policy&&a.Phase!=AiArmyPhase.Disbanded);if(army==null)return Array.Empty<PlayableRouteRequest>();
            return o.Entities.Where(u=>u.Owner==o.Owner&&u.Health>0&&army.Members.Contains(u.Id)&&!army.Reinforcements.Contains(u.Id)&&AppliedDefenseOrder(o,u,targetId,records)).OrderBy(u=>u.Id)
                .Select(u=>new PlayableRouteRequest(u.Id,PlayableRouteTargetKind.VisibleEnemy,target.Id,o.Generation,o.Tick,u.Position,PlayableUnitRules.Radius(p,u.Kind),target.Position)).ToArray();
        }
        private PlayableAiAction ProposeLocalReserve(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiArmyRegistry registry)
        {
            if(!Active)return null;
            var headquarters=o.Buildings.Where(b=>b.Owner==o.Owner&&b.Kind==PlayableBuildingKind.Headquarters&&
                b.Health>0&&b.Phase!=ConstructionPhase.Pending).ToArray();
            if(headquarters.Length!=1)return null;
            var home=headquarters[0];
            bool Near(PlayableEntitySnapshot u)=>Distance(u.Position,home.Position)<=p.HeadquartersVisionRange;
            var attackers=o.Entities.Where(e=>o.IsHostile(e.Owner)&&e.Health>0&&Near(e)&&
                o.Vision?.IsVisible(e.Position)==true).ToArray();
            if(attackers.Length==0)return null;
            var own=o.Entities.Where(u=>u.Owner==o.Owner&&u.Id!=ProtectedUnit&&
                AiReinforcementPolicy.Available(u)&&Near(u)).ToArray();
            var groups=registry.Capture().Armies;
            var guards=groups.Where(g=>AiArmyRegistry.HeadquartersGuard(g,home.Id)).ToArray();
            var front=own.Where(u=>registry.ArmyFor(u.Id)==armyId).ToArray();
            if(guards.Length==0||ForceAgainst(front,p,ai,TargetClasses(attackers))>=ForceAgainst(attackers,p,ai,TargetClasses(own)))return null;
            foreach(var enemy in attackers.OrderByDescending(e=>e.Id==targetId).ThenBy(e=>Distance(e.Position,home.Position)).ThenBy(e=>e.Id))
            {
                var reachable=own.Where(u=>Route(o,u,enemy)!=null).Select(u=>u.Id).ToHashSet();
                var reserves=guards.Where(g=>g.Members.All(reachable.Contains)).SelectMany(g=>g.Members).ToArray();
                if(reserves.Length==0)continue;
                var ids=front.Select(u=>u.Id).Where(reachable.Contains).Concat(reserves).OrderBy(id=>id).ToArray();
                if(!ids.Any(id=>registry.ArmyFor(id)==armyId)||!registry.CanAdmitDefense(ids))continue;
                return new PlayableAiAction(nextId,owner,o.ProfileId,o.ProfileRevision,generation,o.SnapshotSequence,
                    PlayableCommandKind.Attack,ids,enemy.Position,targetId:enemy.Id,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
            }
            return null;
        }
        public PlayableAiAction Propose(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiArmyRegistry registry)
            => Propose(o,p,ai,registry,null);
        internal PlayableAiAction Propose(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiArmyRegistry registry,AiHeadquartersRace race)
        {
            var protectedUnits=race?.Continue==true ? race.Strike : null;
            Bind(o);if(registry==null||registry.OwnerId!=owner||registry.Generation!=generation)throw new ArgumentException("Defense registry binding");if(pendingId!=0)return null;
            var reserve=ProposeLocalReserve(o,p,ai,registry);
            if(reserve!=null)return reserve;
            var survival=LastHeadquartersAttackers(o);
            if(survival.Length>0)return ProposeSurvival(o,p,registry,survival,protectedUnits);
            var threats=Threats(o,p);if(threats.Length==0)return null;
            var airRaid=threats.Where(t=>t.Kind==PlayableEntityKind.Hawk && o.Vision?.IsVisible(t.Position)==true &&
                o.Buildings.Any(b=>b.Owner==o.Owner && b.Kind==PlayableBuildingKind.Headquarters && b.Health>0 &&
                    Distance(t.Position,b.Position)<=DefenseRange(b,p))).ToArray();
            if(airRaid.Length>0)
            {
                var intercept=ProposeSurvival(o,p,registry,airRaid,protectedUnits);
                if(intercept!=null)return intercept;
            }
            if(AiPositionDevelopmentPlanner.StaticDefenseCovers(o,p,threats))return null;
            var own=o.Entities.Where(u=>protectedUnits?.Contains(u.Id)!=true&&u.Owner==o.Owner&&u.Health>0&&u.Id!=ProtectedUnit&&!u.Held&&!(u.CurrentOrder!=null&&u.OrderStamp?.Origin==PlayableOrderOrigin.Human)).ToArray();
            var groups=registry.Capture().Armies.Where(a=>protectedUnits?.Overlaps(a.Members)!=true&&a.Major&&a.Phase!=AiArmyPhase.Disbanded&&(Active?a.Id==armyId:true)).Select(a=>new
                {Id=a.Id,Units=own.Where(u=>a.Members.Contains(u.Id)&&(!Active||!a.Reinforcements.Contains(u.Id))).ToArray()}).ToList();
            if(!Active&&registry.ManeuverCount<registry.MajorCap)
            {
                // Scouts join below through the explicit local defense handoff.
                var free=own.Where(u=>(registry.ArmyFor(u.Id)==0||registry.CanYieldScout(u.Id))&&AiRosterCatalog.Initial.For(u.Kind).lineWeight>0).ToArray();
                if(free.Length>0)groups.Add(new{Id=0L,Units=free});
            }
            var choices=groups.SelectMany(g=>threats.Select(t=>
            {
                var reachable=g.Units.Where(u=>Route(o,u,t)!=null&&(g.Id!=0||!registry.CanYieldScout(u.Id)||LocalScout(o,p,registry,u,t))).OrderBy(u=>RouteDistance(Route(o,u,t))).ThenBy(u=>u.Id).ToArray();
                var local=LocalThreats(o,p,t);
                var targetClass=TargetClasses(new[]{t});
                if(g.Id!=0&&reachable.Length!=g.Units.Length)return null; // Whole-group atomic ownership.
                if(g.Id==0)
                {
                    int count=Math.Min(reachable.Length,(int)ai.Value("armies.minimumUnits"));if(count==0)return null; // Small available forces defend when actually sufficient.
                    while(count<reachable.Length&&ForceAgainst(reachable.Take(count),p,ai,targetClass)<ForceAgainst(local,p,ai,TargetClasses(reachable.Take(count))))count++;
                    reachable=reachable.Take(count).ToArray();
                }
                reachable=reachable.Concat(own.Where(u=>LocalScout(o,p,registry,u,t)&&Route(o,u,t)!=null))
                    .GroupBy(u=>u.Id).Select(g=>g.First()).OrderBy(u=>u.Id).ToArray();
                double force=ForceAgainst(reachable,p,ai,targetClass);
                if(force<=0||!registry.CanAdmitDefense(reachable.Select(u=>u.Id))||
                    force<ForceAgainst(local,p,ai,TargetClasses(reachable)))return null;
                return new Choice{ArmyId=g.Id,Units=reachable,Target=t,Distance=reachable.Average(u=>RouteDistance(Route(o,u,t)))};
            })).Where(c=>c!=null).OrderBy(c=>c.Distance).ThenBy(c=>c.ArmyId).ThenBy(c=>c.Target.Id).ToArray();
            var choice=choices.FirstOrDefault();if(choice==null)return null;
            var units=choice.Units;
            if(Active&&units.All(u=>u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack&&u.CurrentOrder.TargetId==choice.Target.Id))return null;
            return new PlayableAiAction(nextId,owner,o.ProfileId,o.ProfileRevision,generation,o.SnapshotSequence,PlayableCommandKind.Attack,units.Select(u=>u.Id).ToArray(),choice.Target.Position,targetId:choice.Target.Id,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
        }
        private PlayableAiAction ProposeSurvival(PlayableAiObservation o,PlayableProfile p,AiArmyRegistry registry,PlayableEntitySnapshot[] attackers,HashSet<int> protectedUnits)
        {
            bool airRaid=attackers.Any(t=>t.Kind==PlayableEntityKind.Hawk);
            var own=o.Entities.Where(u=>protectedUnits?.Contains(u.Id)!=true&&u.Owner==o.Owner&&u.Health>0&&u.Id!=ProtectedUnit&&!u.Held&&
                CanReassignOrder(u,airRaid)).ToArray();
            // New production is idle; nearby AI scouts may yield their assignment.
            var free=own.Where(u=>registry.ArmyFor(u.Id)==0&&(airRaid||u.CurrentOrder==null&&u.Queue==null&&u.NavigationOutcome==NavigationOutcome.Idle)&&AiRosterCatalog.Initial.For(u.Kind).lineWeight>0).ToArray();
            var groups=registry.Capture().Armies.Where(a=>protectedUnits?.Overlaps(a.Members)!=true&&a.Major&&a.Phase!=AiArmyPhase.Disbanded&&(Active?a.Id==armyId:true)).ToArray();
            var choices=new List<Choice>();
            foreach(var target in attackers)
            {
                var scouts=own.Where(u=>LocalScout(o,p,registry,u,target)&&Route(o,u,target)!=null).ToArray();
                var available=free.Where(u=>Route(o,u,target)!=null).Concat(scouts).GroupBy(u=>u.Id).Select(g=>g.First()).ToArray();
                foreach(var group in groups)
                {
                    var members=own.Where(u=>group.Members.Contains(u.Id)).ToArray();
                    // Keep whole-group ownership on first preemption. Once Defense owns
                    // the group, an unavailable member must not block reachable defenders.
                    var reachable=members.Where(u=>Route(o,u,target)!=null).ToArray();
                    if(!Active&&reachable.Length!=group.Members.Length)continue;
                    var units=reachable.Concat(Active||PlayableUnitRules.Aircraft(target.Kind)?available:scouts).GroupBy(u=>u.Id).Select(g=>g.First()).OrderBy(u=>u.Id).ToArray();
                    if(!units.Any(u=>AiRosterCatalog.Initial.For(u.Kind).lineWeight>0)||
                        !registry.CanAdmitDefense(units.Select(u=>u.Id)))continue;
                    choices.Add(new Choice{ArmyId=group.Id,Units=units,Target=target,Distance=units.Average(u=>RouteDistance(Route(o,u,target)))});
                }
                if(!Active&&registry.ManeuverCount<registry.MajorCap&&available.Length>0)
                    choices.Add(new Choice{Units=available,Target=target,Distance=available.Average(u=>RouteDistance(Route(o,u,target)))});
            }
            var choice=choices.OrderBy(c=>c.Distance).ThenBy(c=>c.ArmyId).ThenBy(c=>c.Target.Id).FirstOrDefault();
            if(choice==null||choice.Units.All(u=>u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack&&u.CurrentOrder.TargetId==choice.Target.Id))return null;
            return new PlayableAiAction(nextId,owner,o.ProfileId,o.ProfileRevision,generation,o.SnapshotSequence,PlayableCommandKind.Attack,choice.Units.Select(u=>u.Id).ToArray(),choice.Target.Position,targetId:choice.Target.Id,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
        }
        internal PlayableAiAction ProposeAssembly(PlayableAiObservation o,PlayableProfile p,AiArmyRegistry registry,IEnumerable<PlayableAiTraceRecord> records,AiProfile ai=null,AiKnowledgeState knowledge=null)
        {
            Bind(o);if(!Active||pendingId!=0||registry.OwnerId!=owner||registry.Generation!=generation)return null;
            var army=registry.Capture().Armies.FirstOrDefault(a=>a.Id==armyId&&a.TacticalOwner==Policy&&a.Phase!=AiArmyPhase.Disbanded);
            if (army == null || Recovering && RecoveryMembers(o, army).Any(u =>
                AiArmyPlanner.IsContinuingDirectAttack(o, u, Policy, records))) return null;
            return Recovering?ProposeRecovery(o,army,p,ai??AiProfile.Initial,knowledge):
                AiTacticalExecutor.Propose(o,army,p,nextId,assemblyOnly:true,records:records,knowledge:knowledge,ai:ai);
        }
        internal void CommitAssembly(PlayableAiObservation o,PlayableAiAction action,AiArmyRegistry registry,PlayableProfile p,IEnumerable<PlayableAiTraceRecord> records)
        {
            Bind(o);if(action==null||action.ActionId!=nextId||pendingId!=0||!Active||action.PlayerId!=owner||action.Generation!=generation||
                action.SnapshotSequence!=o.SnapshotSequence||registry.OwnerId!=owner||registry.Generation!=generation||
                action.Kind!=PlayableCommandKind.Move&&action.Kind!=PlayableCommandKind.Follow&&action.Kind!=PlayableCommandKind.Stop&&!RecoveryOrder(action))
                throw new InvalidOperationException("Defense assembly commit binding");
            var army=registry.Capture().Armies.FirstOrDefault(a=>a.Id==armyId&&a.TacticalOwner==Policy&&a.Phase!=AiArmyPhase.Disbanded);
            if (RecoveryOrder(action))
            {
                if (!OwnsRecoveryOrder(o,registry,action))
                    throw new InvalidOperationException("Defense recovery membership");
                pendingId=nextId++;
                pendingGeneration=generation;
                return;
            }
            if(army==null||action.EntityIds.Count==0||action.EntityIds.Any(id=>!army.Members.Contains(id)||!army.Reinforcements.Contains(id)))
                throw new InvalidOperationException("Defense assembly membership");
            bool route=action.Kind==PlayableCommandKind.Stop?
                action.EntityIds.Count==1&&AiTacticalExecutor.IsCurrentAppliedDefenseAssemblyOrder(o,o.Entities.SingleOrDefault(u=>u.Id==action.EntityIds[0]),records):
                action.Kind==PlayableCommandKind.Follow?
                action.EntityIds.Count==1&&o.RouteProofs.Any(r=>r.UnitId==action.EntityIds[0]&&r.Kind==PlayableRouteTargetKind.FriendlyAnchor&&r.TargetId==action.TargetId&&
                    o.Entities.Any(e=>e.Id==action.TargetId&&army.Members.Contains(e.Id)&&!army.Reinforcements.Contains(e.Id))&&
                    r.Target.Equals(PlayableUnitRules.FollowGoal(p,o.Entities.Single(e=>e.Id==action.TargetId).Position,o.Entities.Single(e=>e.Id==action.TargetId).HullHeading))&&AiTacticalExecutor.SafeRoute(o,r,p)):
                action.EntityIds.All(id=>o.RouteProofs.Any(r=>r.UnitId==id&&r.Kind==PlayableRouteTargetKind.FriendlyAnchor&&r.Goal.Equals(action.Target)&&
                    (army.Members.Contains(r.TargetId)&&!army.Reinforcements.Contains(r.TargetId)||o.Buildings.Any(b=>b.Id==r.TargetId&&b.Owner==o.Owner&&b.Health>0&&b.Phase==ConstructionPhase.Ready))&&
                    AiTacticalExecutor.SafeRoute(o,r,p)));
            if(!route)throw new InvalidOperationException("Defense assembly route is not currently safe");
            pendingId=nextId++;pendingGeneration=generation;
        }
        public void Commit(PlayableAiObservation o,PlayableAiAction action,AiArmyRegistry registry,PlayableProfile profile=null)
        {
            Bind(o);if(action==null||action.ActionId!=nextId||pendingId!=0||action.PlayerId!=owner||action.Generation!=generation||action.SnapshotSequence!=o.SnapshotSequence||registry.OwnerId!=owner||registry.Generation!=generation||action.Kind!=PlayableCommandKind.Attack||!o.Entities.Any(e=>e.Id==action.TargetId&&o.IsHostile(e.Owner)&&e.Health>0))throw new InvalidOperationException("Defense commit binding");
            if(action.EntityIds.Any(id=>id==ProtectedUnit||!o.Entities.Any(u=>u.Id==id&&u.Owner==o.Owner&&u.Health>0&&!u.Held&&!(u.CurrentOrder!=null&&u.OrderStamp?.Origin==PlayableOrderOrigin.Human))))throw new InvalidOperationException("Defense actor authority");
            if(!registry.CanAdmitDefense(action.EntityIds))throw new InvalidOperationException("Defense handoff admission");
            var yielded=action.EntityIds.Where(registry.CanYieldScout).ToArray();
            if(yielded.Any(id=>!LocalScout(o,profile??PlayableProfile.Default,registry,o.Entities.Single(u=>u.Id==id),o.Entities.Single(u=>u.Id==action.TargetId))))throw new InvalidOperationException("Defense scout is not local or protected");
            var assigned=action.EntityIds.Where(id=>!yielded.Contains(id)).Select(registry.ArmyFor).Where(assignedArmy=>assignedArmy!=0).Distinct().ToArray();
            var donors=Active?assigned.Where(group=>group!=armyId).ToArray():Array.Empty<long>();
            if(donors.Length>0)
            {
                var homes=o.Buildings.Where(b=>b.Owner==o.Owner&&b.Health>0&&b.Kind==PlayableBuildingKind.Headquarters&&b.Phase!=ConstructionPhase.Pending).ToArray();
                if(!assigned.Contains(armyId)||homes.Length!=1||donors.Any(group=>
                    !AiArmyRegistry.HeadquartersGuard(registry.CaptureArmy(group).Single(),homes[0].Id)))
                    throw new InvalidOperationException("Defense reserve ownership");
            }
            else if(assigned.Length>1)throw new InvalidOperationException("Defense crosses army ownership");
            var id=Active?armyId:assigned.FirstOrDefault();
            var interrupted=registry.CaptureArmy(id).SingleOrDefault();
            var priorGoal=interrupted?.TacticalOwner==Policy?interrupted.Anchor:interrupted?.Rally;
            var priorObjective=priorGoal.HasValue&&TryObjective(interrupted.Objective,out _,out _)?interrupted.Objective:null;
            foreach(var donor in donors)registry.Disband(donor);
            foreach(var scout in yielded)registry.Disband(registry.ArmyFor(scout));
            if(id==0){if(!registry.TryCreate(o,AiArmyRole.MobileDefense,Policy,action.EntityIds,out id))throw new InvalidOperationException("Defense slot admission");}
            else
            {
                var original=action.EntityIds.Where(unit=>registry.ArmyFor(unit)==id).ToArray();
                if(!(Active&&id==armyId&&registry.Capture().Armies.Any(a=>a.Id==id&&a.TacticalOwner==Policy))&&!registry.PreemptDefense(id,original))throw new InvalidOperationException("Defense atomic ownership admission");
                var additions=action.EntityIds.Where(unit=>registry.ArmyFor(unit)==0).ToArray();
                if(additions.Length>0&&!registry.TryReinforce(o,id,Policy,additions))throw new InvalidOperationException("Defense reinforcement admission");
            }
            registry.JoinReinforcements(id,Policy,action.EntityIds);
            armyId=id;targetId=action.TargetId;emergencyObserved=true;
            previousDistance=o.Entities.Where(u=>u.Owner==o.Owner&&action.EntityIds.Contains(u.Id)).Average(u=>Distance(u.Position,action.Target));previousTargetHealth=o.Entities.Single(e=>e.Id==targetId&&o.IsHostile(e.Owner)).Health;
            registry.UpdateMission(id,Policy,AiArmyPhase.Staging,o.Tick,priorObjective??"defend:"+targetId,anchor:priorObjective==null?null:priorGoal,rally:action.Target);
            pendingId=nextId++;pendingGeneration=generation;
        }
        internal void ApplyRecoveryReceipt(PlayableAiAction action,PlayableAiTraceRecord receipt,AiArmyRegistry registry)
        {
            if (receipt.Status!=PlayableAiDeliveryStatus.Applied || receipt.ActionId!=pendingId || !Recovering)
                return;

            // A scheduled intent can expire while navigation is preparing. Only
            // a delivered order replaces the last effective rendezvous or task.
            var army=registry.CaptureArmy(armyId).Single();
            var kind=action.ParentId>0
                ? action.SiteId>0?PlayableRouteTargetKind.TerritorialPosition:PlayableRouteTargetKind.FriendlyAnchor
                : action.SiteId>0?PlayableRouteTargetKind.PublicObjective:PlayableRouteTargetKind.VisibleEnemy;
            var id=action.ParentId>0?action.ParentId:action.SiteId>0?action.SiteId:action.TargetId;
            bool gathering=action.Kind==PlayableCommandKind.Move;
            registry.UpdateMission(armyId,Policy,gathering?AiArmyPhase.Regrouping:AiArmyPhase.Recovering,
                receipt.ApplicationTick,gathering?"rally:"+id:Objective(kind,id),
                anchor:gathering?null:army.Anchor,rally:action.Target,progressed:true);
        }

        public void ObserveReceipt(PlayableAiTraceRecord r)
        {
            if(r==null||r.ActionId!=pendingId||r.OwnerId!=owner||!AiStateWire.CallbackGenerationMatches(r,pendingGeneration)||r.SourceIdentity!=PlayableAiOpeningComposition.SourceIdentity||r.Status==PlayableAiDeliveryStatus.Scheduled||r.Status==PlayableAiDeliveryStatus.Accepted)return;
            pendingId=pendingGeneration=0;
        }
        internal void ReconcileRegistry(AiArmyRegistry registry)
        {if(Active&&!registry.Capture().Armies.Any(a=>a.Id==armyId&&a.Phase!=AiArmyPhase.Disbanded&&a.TacticalOwner==Policy)){armyId=0;targetId=0;}}
        public void Stop(){emergencyObserved=false;armyId=0;targetId=0;pendingId=pendingGeneration=0;}
        internal void WriteState(BinaryWriter w){w.Write(armyId);w.Write(targetId);w.Write(nextId);w.Write(pendingId);w.Write(pendingGeneration);w.Write(emergencyObserved);WorldWire.Number(w,previousDistance);WorldWire.Number(w,previousTargetHealth);}
        internal void ReadState(BinaryReader r,long tick,AiArmyRegistry registry)
        {
            armyId=r.ReadInt64();targetId=r.ReadInt32();nextId=r.ReadInt64();pendingId=r.ReadInt64();pendingGeneration=r.ReadInt64();emergencyObserved=WorldWire.Boolean(r);previousDistance=WorldWire.Number(r);previousTargetHealth=WorldWire.Number(r);
            AiStateWire.Require(previousDistance>=0&&previousTargetHealth>=-1&&registry.Capture().Armies.Count(a=>a.TacticalOwner==Policy&&a.Phase!=AiArmyPhase.Disbanded)==(Active?1:0)&&armyId>=0&&nextId>pendingId&&pendingId>=0&&(pendingId==0?pendingGeneration==0:pendingGeneration==generation&&Active)&&(Active?registry.Capture().Armies.Any(a=>a.Id==armyId&&a.TacticalOwner==Policy&&a.Role==AiArmyRole.MobileDefense&&a.Phase!=AiArmyPhase.Disbanded&&
                    (targetId>0&&emergencyObserved || targetId==0&&(a.Phase==AiArmyPhase.Regrouping||a.Phase==AiArmyPhase.Recovering))):targetId==0),"defense state/army/callback binding");
        }
    }
}
