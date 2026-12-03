using System;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    internal static class AiExplorerRaid
    {
        internal const string Policy="explorer-factory-raid";
        internal const int RaidSlot=30005, EscapeSlot=30006;

        internal static bool Factory(PlayableBuildingSnapshot b) =>
            b.Kind is PlayableBuildingKind.Factory or PlayableBuildingKind.Refinery &&
            b.Health>0 && b.Phase!=ConstructionPhase.Pending;

        internal static bool Allows(AiArmyState army,int id) => army==null ||
            army.Role==AiArmyRole.Scout && army.TacticalOwner==AiScoutPlanner.Policy &&
                army.Objective?.StartsWith("prepare:",StringComparison.Ordinal)!=true ||
            AiArmyPlanner.IsArmyPolicy(army.TacticalOwner) && army.Role is (AiArmyRole.Attack or AiArmyRole.Raid or AiArmyRole.AlliedSupport) &&
                army.Phase is (AiArmyPhase.Advancing or AiArmyPhase.Engaging) && !army.Reinforcements.Contains(id);

        private static PlayableQueuedOrderSnapshot Order(PlayableEntitySnapshot u) => u.Queue?.Pending??u.Queue?.Active;
        internal static bool Busy(PlayableEntitySnapshot u) => Order(u) is {AiActionId:>0,CommandSlotId:RaidSlot or EscapeSlot} &&
            u.Queue.PendingRouteFailed==false && (u.Queue.Pending!=null||u.CurrentOrder!=null);

        private static double Distance(NavPoint a,NavPoint b)=>AiOpponentSelector.Distance(a,b);
        private static bool Exposed(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiKnowledgeState knowledge,
            PlayableEntitySnapshot u,NavPoint at)
        {
            // Reserve enough time for a firing cycle and the owner's next reaction.
            double horizon=PlayableUnitRules.Weapon(p,u,DamageTarget.Building).Cycle+
                ai.DifficultyValue(o.Difficulty,"control.reactionMaxSeconds");
            return o.Entities.Any(e=>o.IsHostile(e.Owner)&&e.Health>0&&o.Vision?.IsVisible(e.Position)==true&&
                PlayableUnitRules.CanDamage(e.Kind,DamageTarget.Ground)&&Distance(e.Position,at)<=
                    PlayableUnitRules.Weapon(p,e,DamageTarget.Ground).Range+PlayableUnitRules.Radius(p,u.Kind)+
                    PlayableUnitRules.Radius(p,e.Kind)+PlayableUnitRules.Speed(p,e)*horizon) ||
                AiCombatMicroSafety.Towers(o,knowledge).Any(t=>AiCombatMicroSafety.Covers(o,p,t,u,at));
        }

        private static PlayableRouteProof Escape(PlayableAiObservation o,PlayableProfile p,AiKnowledgeState knowledge,PlayableEntitySnapshot u) =>
            o.RouteProofs.Where(r=>r.UnitId==u.Id&&AiReinforcementPolicy.Home(o,r)&&
                AiTacticalExecutor.WithdrawalRoute(o,r,p)&&AiStaticDefenseSafety.Withdrawal(o,p,u,r.Path,knowledge))
                .OrderBy(AiTacticalExecutor.RouteLength).ThenBy(r=>r.TargetId).FirstOrDefault();

        internal static PlayableAiAction Plan(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiKnowledgeState knowledge,
            AiArmyRegistry registry,Func<int,bool> reserved=null)
        {
            var targets=o.Buildings.Where(b=>Factory(b)&&o.IsHostile(b.Owner)&&o.Vision?.IsVisible(b.Position)==true).ToArray();
            PlayableAiAction opportunity=null;
            foreach(var u in o.Entities.Where(u=>u.Owner==o.Owner&&u.Kind==PlayableEntityKind.Explorer&&AiReinforcementPolicy.Available(u))
                .OrderBy(u=>u.Id))
            {
                bool busy=Busy(u);
                if((!busy&&targets.Length==0)||reserved?.Invoke(u.Id)==true)continue;
                var army=registry.CaptureArmy(registry.ArmyFor(u.Id)).FirstOrDefault();
                if(!Allows(army,u.Id))continue;
                var order=Order(u);
                if(busy&&order.CommandSlotId==EscapeSlot)continue;
                bool attackingFactory=u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack&&
                    targets.Any(b=>b.Id==u.CurrentOrder.TargetId);
                if(!busy&&!attackingFactory&&(u.Queue?.Pending!=null||u.Queue?.Deferred.Count>0||u.CurrentOrder?.Kind is
                    PlayableTacticalOrderKind.Attack or PlayableTacticalOrderKind.Follow||
                    u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Move&&army?.Role!=AiArmyRole.Scout))continue;
                var nearby=targets.Where(b=>Distance(u.Position,b.Position)<=PlayableUnitRules.Vision(p,u.Kind))
                    .OrderBy(b=>b.Id!=order?.VisibleTargetId).ThenBy(b=>Distance(u.Position,b.Position)).ThenBy(b=>b.Id).ToArray();
                if(!busy&&nearby.Length==0)continue;
                PlayableAiAction Action(PlayableCommandKind kind,NavPoint point,int target=0,int home=0) =>
                    new PlayableAiAction(1,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,kind,new[]{u.Id},
                        point,slotId:home>0?EscapeSlot:RaidSlot,parentId:home,targetId:target,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
                bool danger=Exposed(o,p,ai,knowledge,u,u.Position);
                var escape=Escape(o,p,knowledge,u);
                if(!danger&&escape!=null)
                {
                    bool suitable=false;
                    foreach(var b in nearby)
                    {
                        bool shoot=AiTurretBypassPolicy.UsefulShot(o,p,u,b,u.Position);
                        var route=shoot?null:o.RouteProofs.FirstOrDefault(r=>r.UnitId==u.Id&&r.Kind==PlayableRouteTargetKind.VisibleEnemy&&
                            r.TargetId==b.Id&&AiTacticalExecutor.SafeOffensiveRoute(o,r,p,knowledge)&&
                            AiTurretBypassPolicy.UsefulShot(o,p,u,b,r.Goal)&&!Exposed(o,p,ai,knowledge,u,r.Goal));
                        if(!shoot&&route==null)continue;
                        var kind=shoot?PlayableCommandKind.Attack:PlayableCommandKind.Move;
                        suitable=true;
                        if(!(busy&&order.Kind==kind&&order.VisibleTargetId==b.Id)&&
                            !(attackingFactory&&shoot&&u.CurrentOrder.TargetId==b.Id))
                            opportunity??=Action(kind,shoot?b.Position:route.Goal,b.Id);
                        break;
                    }
                    if(suitable)continue;
                }
                if(busy||attackingFactory&&danger)
                {
                    // A missing projection alone need not cancel a safe shot already being fired.
                    if(!danger&&nearby.Any(b=>b.Id==order.VisibleTargetId&&order.Kind==PlayableCommandKind.Attack&&
                        AiTurretBypassPolicy.UsefulShot(o,p,u,b,u.Position)))continue;
                    return escape!=null?Action(PlayableCommandKind.Move,escape.Goal,home:escape.TargetId):
                        Action(PlayableCommandKind.Stop,u.Position);
                }
            }
            return opportunity;
        }

        internal static bool CanDeliver(PlayableDomain domain,PlayableAiAction action,PlayableProfile p,AiProfile ai,
            AiKnowledgeState knowledge,AiArmyRegistry registry,AiDifficulty difficulty,Func<int,bool> reserved)
        {
            var owner=domain.OwnerFor(action.PlayerId);
            var metrics=new PlayableRuntimeMetrics(0,0,0,0,0);
            var view=domain.PlayerSnapshot(0,RuntimeStatus.Running,false,metrics,null,action.Seed,owner);
            int id=action.EntityIds.Single();
            var u=view.Entities.FirstOrDefault(e=>e.Id==id&&e.Owner==owner&&e.Kind==PlayableEntityKind.Explorer&&AiReinforcementPolicy.Available(e));
            if(u==null||reserved(id)||!Allows(registry.CaptureArmy(registry.ArmyFor(id)).FirstOrDefault(),id))return false;
            var requests=view.Buildings.Where(b=>AiReinforcementPolicy.Home(owner,b)||b.Id==action.TargetId&&Factory(b)&&view.IsHostile(b.Owner))
                .Select(b=>new PlayableRouteRequest(id,b.Owner==owner?PlayableRouteTargetKind.FriendlyAnchor:PlayableRouteTargetKind.VisibleEnemy,b.Id,
                    view.Generation,view.Tick,u.Position,PlayableUnitRules.Radius(p,u.Kind),b.Position)).ToArray();
            var now=PlayableAiObservation.From(domain.PlayerSnapshotForDelivery(0,RuntimeStatus.Running,false,metrics,null,action.Seed,owner,requests),difficulty);
            var current=Plan(now,p,ai,knowledge,registry,other=>other!=id);
            return current!=null&&current.Kind==action.Kind&&current.TargetId==action.TargetId&&current.ParentId==action.ParentId&&
                (action.Kind==PlayableCommandKind.Stop||current.Target.Equals(action.Target));
        }
    }
}
