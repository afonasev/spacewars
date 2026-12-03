using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    // Detached, stateless decisions. Membership, receipts and regroup phase use
    // the existing registry/mission wire; navigation remains the native authority.
    internal static class AiReinforcementPolicy
    {
        internal const string RegroupReason="reinforcement core lost: safe regroup";
        internal const string AssemblyPrefix="regroup-assembly:";

        internal static bool Settled(PlayableEntitySnapshot unit) =>
            unit.CurrentOrder==null && unit.Queue?.Pending==null && unit.Queue?.Active==null &&
            (unit.Queue==null || unit.Queue.Deferred.Count==0) && !unit.Moving;

        // A stationary unit can still own a pending or obsolete joining command.
        // Only the ordinary Stop path may clear it before the mission is released.
        internal static bool NeedsRegroupStop(PlayableAiObservation o,AiArmyState army,PlayableEntitySnapshot unit,
            IEnumerable<PlayableAiTraceRecord> records,long regroupTick) =>
            Available(unit) && (unit.CurrentOrder?.Kind==PlayableTacticalOrderKind.Follow ||
                unit.CurrentOrder?.Kind==PlayableTacticalOrderKind.AttackMove ||
                unit.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack && unit.CurrentOrder.IssuedTick<regroupTick ||
                unit.CurrentOrder?.Kind==PlayableTacticalOrderKind.Move && unit.CurrentOrder.IssuedTick<regroupTick &&
                    army.Reinforcements.Contains(unit.Id) && OwnedJoiningOrder(o,army,unit,records) ||
                OldQueuedJoin(unit.Queue?.Pending) || OldQueuedJoin(unit.Queue?.Active) ||
                unit.Queue?.Deferred.Any(OldQueuedJoin)==true);
        private static bool OldQueuedJoin(PlayableQueuedOrderSnapshot order) =>
            order?.AiActionId>0 && (order.Kind==PlayableCommandKind.AttackMove ||
                order.Kind==PlayableCommandKind.Attack || order.Kind==PlayableCommandKind.Follow);
        private static string AssemblyKey(AiArmyState army,PlayableEntitySnapshot unit)=>AssemblyPrefix+army.Id+":"+unit.Id+":"+unit.OrderStamp?.ActionId+":"+unit.OrderStamp?.Sequence;
        internal static bool RememberedAssembly(AiArmyState army,PlayableEntitySnapshot unit,IReadOnlyDictionary<string,long> memory)=>
            unit.OrderStamp!=null&&memory.TryGetValue(AssemblyKey(army,unit),out long tick)&&tick==unit.OrderStamp.Tick;
        internal static void RememberAssembly(PlayableAiObservation o,AiArmyState army,System.Collections.Generic.IDictionary<string,long> memory,System.Collections.Generic.IEnumerable<PlayableAiTraceRecord> records)
        {
            var units=o.Entities.Where(u=>u.Owner==o.Owner&&Available(u)&&army.Members.Contains(u.Id)).ToArray();
            var live=new System.Collections.Generic.HashSet<string>(units.Select(u=>AssemblyKey(army,u)));
            foreach(var key in memory.Keys.Where(k=>k.StartsWith(AssemblyPrefix,StringComparison.Ordinal)&&!live.Contains(k)).ToArray())memory.Remove(key);
            foreach(var u in units)if(AppliedAssembly(o,army,u,records,AiArmyPlanner.IsArmyPolicy(army.TacticalOwner)&&army.Role==AiArmyRole.MobileDefense))memory[AssemblyKey(army,u)]=u.OrderStamp.Tick;
        }
        internal static bool AssembledAtHome(PlayableAiObservation o,AiArmyState army,PlayableEntitySnapshot unit,PlayableProfile p,AiProfile ai,System.Collections.Generic.IEnumerable<PlayableAiTraceRecord> records,System.Collections.Generic.IDictionary<string,long> memory=null,AiKnowledgeState knowledge=null)
        {
            if(unit.Owner!=o.Owner||army.OwnerId!=o.OwnerId||!army.Members.Contains(unit.Id)||!Available(unit))return false;
            var stamp=unit.OrderStamp;
            bool effective=stamp!=null&&stamp.UnitId==unit.Id&&stamp.Owner==o.Owner&&stamp.Generation==o.Generation&&stamp.Tick>=army.CreatedTick&&stamp.Tick<=o.Tick&&
                stamp.Origin==PlayableOrderOrigin.Ai&&stamp.Kind==PlayableCommandKind.Move&&stamp.Source==PlayableAiOpeningComposition.SourceIdentity&&stamp.ActionId>0&&stamp.JobId==stamp.ActionId&&
                (unit.CurrentOrder==null&&unit.NavigationOutcome==NavigationOutcome.Arrived||unit.CurrentOrder?.Kind==PlayableTacticalOrderKind.Move&&unit.CurrentOrder.Owner==o.Owner&&unit.CurrentOrder.Generation==o.Generation&&unit.CurrentOrder.UnitId==unit.Id&&unit.CurrentOrder.CommandSequence==stamp.Sequence&&unit.CurrentOrder.IssuedTick==stamp.Tick);
            if(!effective||!(AppliedAssembly(o,army,unit,records)||memory!=null&&memory.TryGetValue(AssemblyKey(army,unit),out var tick)&&tick==stamp.Tick))return false;
            // Physical compact assembly uses the existing core radius. Several
            // aircraft cannot all finish at one exact home point. Preserve the
            // owned Applied Move and current safe home proof, without requiring
            // another member's occupied arrival slot or an unbounded trace.
            double radius=ai.Value("safeReinforcements.coreRadius");
            return o.RouteProofs.Any(r=>r.UnitId==unit.Id&&Home(o,r)&&AiTacticalExecutor.SafeRoute(o,r,p,knowledge)&&
                Distance(unit.Position,r.Goal)<=radius&&(unit.CurrentOrder==null||Distance(unit.CurrentOrder.Destination,r.Goal)<=radius));
        }
        private static double Distance(NavPoint a,NavPoint b)=>AiOpponentSelector.Distance(a,b);
        internal static bool Available(PlayableEntitySnapshot u)=>u.Health>0&&u.MaterializationProgress>=1&&!u.Held&&!u.Departing&&u.OrderStamp?.Origin!=PlayableOrderOrigin.Human;
        internal static PlayableEntitySnapshot[] Core(PlayableAiObservation o,AiArmyState army)=>o.Entities.Where(u=>u.Owner==o.Owner&&Available(u)&&army.Members.Contains(u.Id)&&!army.Reinforcements.Contains(u.Id)&&AiRosterCatalog.Initial.LineWeight(u.Kind)>0).OrderBy(u=>u.Id).ToArray();
        internal static bool Viable(PlayableEntitySnapshot[] units,int minimum,PlayableProfile p,AiProfile ai)=>units.Length>=minimum&&units.Sum(u=>PlayableUnitRules.HealthRatio(p,u))>=minimum*ai.Value("safeReinforcements.coreHealthShare");
        internal static long PreferredReceiver(PlayableAiObservation o,AiArmyRegistry registry,AiArmyState current,PlayableEntitySnapshot unit,PlayableProfile p,AiProfile ai,AiKnowledgeState knowledge)
        {
            var active = registry.Capture().Armies;
            if (PlayableUnitRules.RequiresTierThree(unit.Kind))
            {
                var ownUnitsOfKind = o.Entities.Where(e => e.Owner == o.Owner &&
                    e.Kind == unit.Kind && e.Health > 0).Select(e => e.Id).ToHashSet();
                var homes = o.Buildings.Where(b => b.Owner == o.Owner && b.Kind == PlayableBuildingKind.Headquarters)
                    .Select(b => ((int)PlayableRouteTargetKind.FriendlyAnchor) + ":" + b.Id).ToHashSet();
                bool Strike(AiArmyState army) =>
                    AiArmyPlanner.IsArmyPolicy(army.TacticalOwner) &&
                    army.Role is AiArmyRole.Attack or AiArmyRole.AlliedSupport;
                bool ForwardGuard(AiArmyState army) => AiRepairUsePolicy.GuardMission(army) && !homes.Contains(army.Objective);
                // An existing forward guard can receive the tank if there
                // is no reachable strike group. Quiet headquarters stay out.
                return active.Where(army => Strike(army) || ForwardGuard(army))
                    .Select(army => new { Army = army, Core = ReceivingCore(o, army, p, ai, knowledge) })
                    .Where(entry => entry.Core.Length > 0 &&
                        o.RouteProofs.Any(route => route.UnitId == unit.Id && route.Kind == PlayableRouteTargetKind.FriendlyAnchor &&
                            entry.Core.Any(member => member.Id == route.TargetId) && AiTacticalExecutor.SafeRoute(o, route, p, knowledge)))
                    .OrderBy(entry => !Strike(entry.Army))
                    .ThenBy(entry => entry.Army.Members.Count(ownUnitsOfKind.Contains))
                    .ThenBy(entry => entry.Army.Id).Select(entry => entry.Army.Id).FirstOrDefault();
            }
            bool sniper=unit.Kind==PlayableEntityKind.Igla;
            int SnipersIn(AiArmyState army)=>o.Entities.Count(member=>member.Owner==o.Owner&&member.Health>0&&
                member.Kind==PlayableEntityKind.Igla&&army.Members.Contains(member.Id));
            var choices=active.Where(a=>a.Id==current.Id||a.TacticalOwner!=current.TacticalOwner&&AiArmyPlanner.IsArmyPolicy(a.TacticalOwner)&&(a.Phase==AiArmyPhase.Advancing||a.Phase==AiArmyPhase.Engaging))
                .Select(a=>new{Army=a,Core=ReceivingCore(o,a,p,ai,knowledge)})
                .Where(x=>x.Core.Length>0&&(!sniper||x.Core.Any(c=>AiEconomyAdmission.IglaCover(c.Kind)>0)))
                .ToArray();
            if(sniper)
            {
                var preferred=choices.Where(x=>AiEconomyAdmission.IglaCoverAllowsOrder(
                    x.Core.Sum(c=>AiEconomyAdmission.IglaCover(c.Kind)),SnipersIn(x.Army))).ToArray();
                if(preferred.Any(x=>o.RouteProofs.Any(r=>r.UnitId==unit.Id&&r.Kind==PlayableRouteTargetKind.FriendlyAnchor&&
                    x.Core.Any(c=>c.Id==r.TargetId&&(!sniper||AiEconomyAdmission.IglaCover(c.Kind)>0))&&AiTacticalExecutor.SafeRoute(o,r,p,knowledge))))choices=preferred;
            }
            var reachable=choices.SelectMany(x=>o.RouteProofs.Where(r=>r.UnitId==unit.Id&&r.Kind==PlayableRouteTargetKind.FriendlyAnchor&&x.Core.Any(c=>c.Id==r.TargetId&&(!sniper||AiEconomyAdmission.IglaCover(c.Kind)>0))&&AiTacticalExecutor.SafeRoute(o,r,p,knowledge))
                .Select(r=>new{Id=x.Army.Id,Length=r.Path.Zip(r.Path.Skip(1),(a,b)=>Distance(a,b)).Sum()+Distance(r.Origin,r.Path.First())})).OrderBy(x=>x.Length).ThenBy(x=>x.Id).FirstOrDefault();
            if(sniper)return reachable?.Id??0;
            return reachable?.Id??choices.OrderBy(x=>x.Army.Id).Select(x=>x.Army.Id).FirstOrDefault();
        }
        internal static PlayableEntitySnapshot[] ReceivingCore(PlayableAiObservation o,AiArmyState army,PlayableProfile p,AiProfile ai,AiKnowledgeState knowledge=null,bool allowRecovering=false,int requiredAnchor=0)
        {
            if(army.Phase==AiArmyPhase.Disbanded||army.Phase==AiArmyPhase.Regrouping||army.Phase==AiArmyPhase.Retreating||
                army.Phase==AiArmyPhase.Recovering&&!allowRecovering)return Array.Empty<PlayableEntitySnapshot>();
            var core=Core(o,army);
            foreach(var cluster in CompactCores(core,army.MinimumViableForce,p,ai))
            {
                var threats=o.Entities.Where(e=>o.IsHostile(e.Owner)&&e.Health>0&&o.Vision!=null&&o.Vision.IsVisible(e.Position)&&cluster.Any(u=>AiRosterCatalog.Initial.Targets(e.Kind,PlayableUnitRules.Aircraft(u.Kind)?"air":"ground")&&Distance(e.Position,u.Position)<=PlayableUnitRules.Range(p,e.Kind,e.Upgraded)+PlayableUnitRules.Radius(p,u.Kind)+PlayableUnitRules.Radius(p,e.Kind))).ToArray();
                if(AiDefensePlanner.Force(threats,p,ai)>AiDefensePlanner.Force(cluster,p,ai)*ai.Value("safeReinforcements.maximumThreatRatio"))continue;
                // An anchor under known compatible turret fire is not a safe join side.
                var safe=cluster.Where(u=>AiStaticDefenseSafety.Withdrawal(o,p,u,new[]{u.Position},knowledge)).ToArray();
                if(Viable(safe,army.MinimumViableForce,p,ai)&&(requiredAnchor==0||safe.Any(u=>u.Id==requiredAnchor)))return safe;
            }
            return Array.Empty<PlayableEntitySnapshot>();
        }
        private static IEnumerable<PlayableEntitySnapshot[]> CompactCores(PlayableEntitySnapshot[] core,int minimum,
            PlayableProfile p,AiProfile ai)
        {
            double radius=ai.Value("safeReinforcements.coreRadius");
            return core.Select(center=>core.Where(u=>Distance(u.Position,center.Position)<=radius).ToArray())
                .Where(cluster=>Viable(cluster,minimum,p,ai));
        }

        // A fast member can outrun a viable column even on a clear certified path.
        // Only wait for an actual cluster advancing toward the same objective.
        internal static HashSet<int> AdvanceScreen(PlayableAiObservation o,AiArmyState army,NavPoint goal,PlayableProfile p,AiProfile ai,Func<PlayableEntitySnapshot,bool> onMarch)
        {
            var waiting=new HashSet<int>();
            var core=Core(o,army);
            double radius=ai.Value("safeReinforcements.coreRadius");
            // In a small sortie the escort may be a single slower unit. Two fast
            // scouts ahead of it do not make a separate assault group.
            if(core.Length<=army.MinimumViableForce+1)
            {
                foreach(var escortUnit in core.Where(u=>u.Moving&&onMarch(u)))
                {
                    double frontLimit=Distance(escortUnit.Position,goal)-radius;
                    double speed=PlayableUnitRules.Speed(p,escortUnit);
                    foreach(var unit in core)
                        if(PlayableUnitRules.Speed(p,unit)>speed&&Distance(unit.Position,goal)<frontLimit)
                            waiting.Add(unit.Id);
                }
            }
            if(core.Length<=army.MinimumViableForce)return waiting;
            // Prefer the main body over a smaller viable pocket that happens to be farther forward.
            int escort=army.MinimumViableForce;
            if(AiArmyPlanner.CoordinatesStrikeGroups(o.Difficulty))
                escort=Math.Max(escort,Math.Min(core.Length/2+1,core.Max(u=>core.Count(peer=>Distance(peer.Position,u.Position)<=radius))));
            var column=core.Where(u=>core.Count(peer=>Distance(peer.Position,u.Position)<=radius)>=escort)
                .OrderBy(u=>Distance(u.Position,goal)).FirstOrDefault();
            if(column==null)return waiting;
            double front=Distance(column.Position,goal)-radius;
            foreach(var u in core)
                if(Distance(u.Position,goal)<front&&core.Count(peer=>Distance(u.Position,peer.Position)<=radius)<escort)
                    waiting.Add(u.Id);
            return waiting;
        }

        internal static bool IsolatedVanguard(PlayableAiObservation o,AiArmyState army,PlayableProfile p,AiProfile ai)
        {
            var core=Core(o,army);
            if(core.Length<army.MinimumViableForce)return false;
            double radius=ai.Value("safeReinforcements.coreRadius");
            bool NearEnemy(PlayableEntitySnapshot u)
            {
                double approach=PlayableUnitRules.Vision(p,u.Kind)+radius;
                var target=PlayableUnitRules.TargetFor(u.Kind);
                return o.Entities.Any(e=>o.IsHostile(e.Owner)&&e.Health>0&&PlayableUnitRules.CanDamage(e.Kind,target)&&
                        Distance(e.Position,u.Position)<=approach)||
                    o.Buildings.Any(b=>o.IsHostile(b.Owner)&&b.Health>0&&o.Vision?.IsVisible(b.Position)==true&&
                        b.Phase==ConstructionPhase.Ready&&PlayableUnitRules.DefenseWeapon(p,b.Kind,target).Dps>0&&Distance(b.Position,u.Position)<=approach);
            }
            var front=core.Where(NearEnemy).ToArray();
            return front.Length>0&&!front.Any(u=>core.Count(peer=>Distance(u.Position,peer.Position)<=radius)>=army.MinimumViableForce);
        }

        internal static bool LostReceivingCore(PlayableAiObservation o,AiArmyState army,PlayableProfile p,
            AiProfile ai,AiKnowledgeState knowledge,bool checkSafety)
        {
            var core=Core(o,army);
            if(!Viable(core,army.MinimumViableForce,p,ai))return true;
            if(!checkSafety||ReceivingCore(o,army,p,ai,knowledge).Length>0)return false;
            // Spacing alone pauses joining orders while the core keeps its objective.
            // A compact core with no safe anchor, or an exposed dispersed core,
            // must send its incoming units to regroup.
            return CompactCores(core,army.MinimumViableForce,p,ai).Any()||
                AiTacticalExecutor.Withdraw(o,army,p,ai,ai.Value("safeReinforcements.maximumThreatRatio"))||
                !Viable(core.Where(u=>AiStaticDefenseSafety.Withdrawal(o,p,u,new[]{u.Position},knowledge)).ToArray(),
                    army.MinimumViableForce,p,ai);
        }

        internal static bool AppliedAssembly(PlayableAiObservation o,AiArmyState army,PlayableEntitySnapshot unit,IEnumerable<PlayableAiTraceRecord> records,bool allowAttackMove=false)
        {
            var stamp=unit.OrderStamp;
            return stamp!=null&&stamp.UnitId==unit.Id&&stamp.Owner==o.Owner&&stamp.Generation==o.Generation&&stamp.Tick>=army.CreatedTick&&stamp.Tick<=o.Tick&&
                stamp.Origin==PlayableOrderOrigin.Ai&&(stamp.Kind==PlayableCommandKind.Move||allowAttackMove&&stamp.Kind==PlayableCommandKind.AttackMove)&&stamp.Source==PlayableAiOpeningComposition.SourceIdentity&&stamp.ActionId>0&&stamp.JobId==stamp.ActionId&&
                (unit.CurrentOrder==null&&unit.NavigationOutcome==NavigationOutcome.Arrived||unit.CurrentOrder?.Kind==(stamp.Kind==PlayableCommandKind.AttackMove?PlayableTacticalOrderKind.AttackMove:PlayableTacticalOrderKind.Move)&&unit.CurrentOrder.CommandSequence==stamp.Sequence&&unit.CurrentOrder.IssuedTick==stamp.Tick)&&
                (records??Array.Empty<PlayableAiTraceRecord>()).Any(r=>r.Policy==army.TacticalOwner&&r.Kind==stamp.Kind&&r.OwnerId==o.OwnerId&&r.SourceIdentity==stamp.Source&&r.ActionId==stamp.ActionId&&r.CommandSequence==stamp.Sequence&&r.ApplicationTick==stamp.Tick&&r.Status==PlayableAiDeliveryStatus.Applied&&r.RuntimeStatus==PlayableCommandStatus.Applied&&r.ReceiptIdentity?.Generation==o.Generation&&r.ReceiptIdentity.OwnerId==o.OwnerId);
        }
        internal static bool OwnedJoiningOrder(PlayableAiObservation o,AiArmyState army,PlayableEntitySnapshot unit,IEnumerable<PlayableAiTraceRecord> records)
        {
            var order=unit.CurrentOrder;var stamp=unit.OrderStamp;
            var kind=order?.Kind==PlayableTacticalOrderKind.Follow?PlayableCommandKind.Follow:order?.Kind==PlayableTacticalOrderKind.Move?PlayableCommandKind.Move:(PlayableCommandKind?)null;
            return kind.HasValue&&stamp!=null&&stamp.Kind==kind.Value&&stamp.UnitId==unit.Id&&stamp.Owner==o.Owner&&stamp.Generation==o.Generation&&stamp.Tick>=army.CreatedTick&&stamp.Tick<=o.Tick&&
                stamp.Origin==PlayableOrderOrigin.Ai&&stamp.Source==PlayableAiOpeningComposition.SourceIdentity&&stamp.ActionId>0&&stamp.JobId==stamp.ActionId&&
                order.Owner==o.Owner&&order.Generation==o.Generation&&order.UnitId==unit.Id&&order.CommandSequence==stamp.Sequence&&order.IssuedTick==stamp.Tick&&
                (records??Array.Empty<PlayableAiTraceRecord>()).Any(r=>r.Policy==army.TacticalOwner&&r.Kind==kind.Value&&r.OwnerId==o.OwnerId&&r.SourceIdentity==stamp.Source&&r.ActionId==stamp.ActionId&&r.CommandSequence==stamp.Sequence&&r.ApplicationTick==stamp.Tick&&r.Status==PlayableAiDeliveryStatus.Applied&&r.RuntimeStatus==PlayableCommandStatus.Applied&&r.ReceiptIdentity?.Generation==o.Generation&&r.ReceiptIdentity.OwnerId==o.OwnerId);
        }
        internal static bool AtHome(PlayableAiObservation o,PlayableEntitySnapshot unit,PlayableProfile p,AiKnowledgeState knowledge=null)=>o.RouteProofs.Any(r=>r.UnitId==unit.Id&&Home(o,r)&&AiTacticalExecutor.SafeRoute(o,r,p,knowledge)&&Distance(unit.Position,r.Goal)<=p.Navigation.ArrivalTolerance+PlayableUnitRules.Radius(p,unit.Kind));
        internal static bool Home(PlayableAiObservation o,PlayableRouteProof route)=>route.Kind==PlayableRouteTargetKind.FriendlyAnchor&&o.Buildings.Any(b=>b.Id==route.TargetId&&Home(o,b));
        internal static bool Home(PlayableAiObservation o,PlayableBuildingSnapshot building)=>Home(o.Owner,building);
        internal static bool Home(PlayableOwner owner,PlayableBuildingSnapshot building)=>building.Owner==owner&&building.Health>0&&building.Phase==ConstructionPhase.Ready&&
            (building.Kind==PlayableBuildingKind.Headquarters||building.Kind==PlayableBuildingKind.Outpost||building.Kind==PlayableBuildingKind.Factory||building.Kind==PlayableBuildingKind.RepairTower);
        internal static PlayableAiAction RedirectWithdrawingClients(PlayableAiObservation o,AiArmyState army,
            PlayableProfile p,long id,long withdrawalTick,IEnumerable<PlayableAiTraceRecord> records,AiKnowledgeState knowledge)
        {
            var clients=o.Entities.Where(u=>u.Owner==o.Owner&&army.Reinforcements.Contains(u.Id)&&
                !(u.Queue?.PendingAiRouteViable==true&&u.Queue.Pending?.Kind==PlayableCommandKind.Move)&&
                NeedsRegroupStop(o,army,u,records,withdrawalTick)).OrderBy(u=>u.Id).ToArray();
            if(clients.Length==0)return null;

            var home=o.RouteProofs.Where(r=>clients.Any(u=>u.Id==r.UnitId)&&Home(o,r)&&
                AiTacticalExecutor.SafeRoute(o,r,p,knowledge)).OrderBy(AiTacticalExecutor.RouteLength)
                .ThenBy(r=>r.UnitId).ThenBy(r=>r.TargetId).FirstOrDefault();
            if(home!=null)
                return new PlayableAiAction(id,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,
                    PlayableCommandKind.Move,new[]{home.UnitId},home.Goal,parentId:home.TargetId,seed:o.Seed,
                    sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);

            return new PlayableAiAction(id,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,
                PlayableCommandKind.Stop,clients.Select(u=>u.Id).ToArray(),seed:o.Seed,
                sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
        }

        internal const string FailedRegroupPrefix="regroup-failed:";
        private static string FailedLegKey(PlayableRouteProof route,NavPoint goal) =>
            FormattableString.Invariant($"{FailedRegroupPrefix}{route.UnitId}:{route.GeometryRevision}:{route.Origin.X:R},{route.Origin.Z:R}:{goal.X:R},{goal.Z:R}");

        internal static void RememberFailedRegroupLegs(PlayableAiObservation o,AiArmyState army,long since,
            IEnumerable<PlayableAiTraceRecord> records,IDictionary<string,long> memory)
        {
            foreach(var unit in o.Entities.Where(u=>army.Members.Contains(u.Id)&&u.Owner==o.Owner&&Available(u)&&u.Queue?.PendingRouteFailed==true))
            {
                var pending=unit.Queue.Pending;
                if(pending?.Kind!=PlayableCommandKind.Move||pending.AiActionId<=0||!pending.Anchor.HasValue)continue;
                var receipt=(records??Array.Empty<PlayableAiTraceRecord>()).FirstOrDefault(r=>r.OwnerId==o.OwnerId&&r.ReceiptIdentity?.Generation==o.Generation&&
                    r.Policy==army.TacticalOwner&&r.Kind==PlayableCommandKind.Move&&r.CommandSequence==pending.CommandSequence&&
                    r.ActionId==pending.AiActionId&&r.ApplicationTick>=since&&r.SourceIdentity==PlayableAiOpeningComposition.SourceIdentity&&
                    r.Status==PlayableAiDeliveryStatus.Applied&&r.RuntimeStatus==PlayableCommandStatus.Applied);
                if(receipt==null)continue;
                // The queue retains its failure while the world may change. Bind
                // the refusal once so a new origin or geometry can be tried.
                string seen=FailedRegroupPrefix+"receipt:"+unit.Id;
                if(memory.TryGetValue(seen,out var tick)&&tick==receipt.ApplicationTick)continue;
                var route=o.RouteProofs.FirstOrDefault(r=>r.UnitId==unit.Id&&r.Origin.Equals(unit.Position)&&Home(o,r));
                if(route==null)continue;
                memory[FailedLegKey(route,pending.Anchor.Value.Position)]=o.Tick;
                memory[seen]=receipt.ApplicationTick;
            }
        }

        internal static PlayableAiAction Gather(PlayableAiObservation o,AiArmyState army,PlayableProfile p,long id,IEnumerable<PlayableAiTraceRecord> records,AiKnowledgeState knowledge=null,long regroupTick=0,AiProfile ai=null,System.Collections.Generic.IDictionary<string,long> memory=null)
        {
            var members=o.Entities.Where(u=>u.Owner==o.Owner&&Available(u)&&army.Members.Contains(u.Id)).OrderBy(u=>u.Id).ToArray();
            // Stop the old stream as one ordinary command before serial escape
            // admissions. A low-ID core must not leave followers chasing its old
            // battle while their safe home leg waits for shared attention.
            var stale=members.Where(u=>NeedsRegroupStop(o,army,u,records,regroupTick)&&!AssembledAtHome(o,army,u,p,ai??AiProfile.Initial,records,memory,knowledge)).Select(u=>u.Id).ToArray();
            if(stale.Length>0)return new PlayableAiAction(id,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,PlayableCommandKind.Stop,stale,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
            // Prefer one mutually reachable home, then the widest safe rendezvous.
            // Deterministic IDs avoid separate nearest-home streams and oscillation.
            bool SafeHomeLeg(PlayableRouteProof route, PlayableEntitySnapshot unit) =>
                Home(o,route) && (AiTacticalExecutor.SafeRoute(o,route,p,knowledge) ||
                    AiTacticalExecutor.WithdrawalRoute(o,route,p) && AiStaticDefenseSafety.Withdrawal(o,p,unit,route.Path,knowledge));
            var safeHomeLegs=o.RouteProofs.Where(r=>members.Any(u=>u.Id==r.UnitId&&SafeHomeLeg(r,u))).ToLookup(r=>r.UnitId);
            var home=safeHomeLegs.SelectMany(g=>g)
                .GroupBy(r=>r.TargetId).OrderByDescending(g=>g.Select(r=>r.UnitId).Distinct().Count()).ThenBy(g=>g.Key).FirstOrDefault();
            bool Exposed(PlayableEntitySnapshot u)=>!AiTacticalExecutor.SafePathForUnit(o,u.Position,new[]{u.Position},PlayableUnitRules.Radius(p,u.Kind),p,PlayableUnitRules.Aircraft(u.Kind))||!AiStaticDefenseSafety.Withdrawal(o,p,u,new[]{u.Position},knowledge);
            foreach(var unit in members.OrderByDescending(Exposed).ThenBy(u=>u.Queue?.PendingRouteFailed==true).ThenBy(u=>u.CurrentOrder!=null).ThenByDescending(u=>army.Reinforcements.Contains(u.Id)).ThenBy(u=>u.Id))
            {
                if(!Exposed(unit)&&AssembledAtHome(o,army,unit,p,ai??AiProfile.Initial,records,memory,knowledge))continue;
                var pending=unit.Queue?.Pending;
                if(unit.Queue?.PendingAiRouteViable==true&&pending?.Kind==PlayableCommandKind.Move&&
                    pending.AiActionId>0&&pending.Anchor.HasValue)continue;
                var order=unit.CurrentOrder;
                if(order?.Kind==PlayableTacticalOrderKind.Move&&order.IssuedTick>=regroupTick&&
                    (unit.Moving||unit.Queue?.ActiveAiOrderViable==true)&&
                    (OwnedJoiningOrder(o,army,unit,records)||memory is IReadOnlyDictionary<string,long> retained&&RememberedAssembly(army,unit,retained)))
                {
                    // A home proof can disappear while the path worker refreshes it.
                    // Only a current adverse proof may replace a live regroup leg.
                    var current=o.RouteProofs.Where(r=>r.UnitId==unit.Id&&Home(o,r)&&r.Goal.Equals(order.Destination)).ToArray();
                    if(current.Length==0||current.Any(r=>SafeHomeLeg(r,unit)))continue;
                }
                var routes=safeHomeLegs[unit.Id].OrderBy(r=>r.TargetId!=home?.Key)
                    .ThenBy(AiTacticalExecutor.RouteLength).ThenBy(r=>r.TargetId).ToArray();
                bool Failed(PlayableRouteProof leg,NavPoint point)=>memory?.ContainsKey(FailedLegKey(leg,point))==true;
                var route=routes.FirstOrDefault(r=>!Failed(r,r.Goal));
                NavPoint goal;
                if(route!=null)goal=route.Goal;
                else
                {
                    // All direct home legs failed from this position. Use a safe
                    // intermediate point on the observed path, then replan after motion.
                    route=null;
                    goal=default;
                    foreach(var leg in routes)
                    {
                        var first=leg.Path[0];
                        var step=first.Equals(leg.Goal)?new NavPoint((leg.Origin.X+first.X)/2,(leg.Origin.Z+first.Z)/2):first;
                        if(Failed(leg,step)||!AiTacticalExecutor.WithdrawalLeg(o,leg,p,step)||
                            !AiStaticDefenseSafety.Withdrawal(o,p,unit,new[]{step},knowledge))continue;
                        route=leg;goal=step;break;
                    }
                    if(route==null)continue;
                }
                if(order?.Kind==PlayableTacticalOrderKind.Move&&order.Destination.Equals(goal)&&unit.Moving||
                    AtHome(o,unit,p,knowledge)&&AppliedAssembly(o,army,unit,records))continue;
                return new PlayableAiAction(id,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,PlayableCommandKind.Move,new[]{unit.Id},goal,parentId:route.TargetId,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
            }
            return null;
        }
    }
}
