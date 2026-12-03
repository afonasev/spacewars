using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    internal static class AiStrategicFallback
    {
        internal const string Policy = "strategic-fallback";

        private static double Distance(NavPoint a, NavPoint b) => AiOpponentSelector.Distance(a, b);
        private static bool CanHit(PlayableEntitySnapshot a, PlayableEntitySnapshot b) =>
            PlayableUnitRules.CanDamage(a.Kind,PlayableUnitRules.TargetFor(b.Kind));

        private static DamageEstimate Weapon(PlayableProfile p,PlayableEntitySnapshot source,PlayableEntitySnapshot target) =>
            PlayableUnitRules.Weapon(p,source,PlayableUnitRules.TargetFor(target.Kind),armour:PlayableUnitRules.Armour(target.Kind));

        private static double InFlightDamage(PlayableAiObservation o, PlayableProfile p, PlayableEntitySnapshot unit,
            PlayableEntitySnapshot[] enemies) => o.ObservedHostileShots.Where(shot => shot.TargetId == unit.Id)
                .Sum(shot =>
                {
                    var shooter=enemies.FirstOrDefault(e=>e.Id==shot.OwnerId);
                    return shooter==null?0:PlayableUnitRules.Weapon(p,shot.Kind,PlayableUnitRules.TargetFor(unit.Kind),
                        shooter.Upgraded,shot.Rocket,shooter.WeaponSystemsLevel,
                        armour:PlayableUnitRules.Armour(unit.Kind),warheads:shooter.Warheads).Hit;
                });

        private static bool PendingFallback(PlayableEntitySnapshot unit, HashSet<long> appliedMoves) =>
            unit.Queue?.PendingAiRouteViable == true && unit.Queue.Pending?.Kind == PlayableCommandKind.Move &&
            unit.Queue.Pending.Anchor.HasValue && appliedMoves.Contains(unit.Queue.Pending.AiActionId);

        private static TargetArmour? IglaFollowThrough(PlayableProfile p,PlayableEntitySnapshot shooter,
            PlayableEntitySnapshot first,PlayableEntitySnapshot[] opponents)
        {
            if(!shooter.Piercing||PlayableUnitRules.Aircraft(first.Kind))return null;
            double distance=Distance(shooter.Position,first.Position);
            if(distance<=1e-9||distance>p.IglaRange)return null;
            double Ground(NavPoint point)=>p.AuthoredMap?.SurfaceHeight(point)??0;
            var from=new BallisticPoint(shooter.Position.X,Ground(shooter.Position)+1.037*PlayableUnitRules.IglaModelScale,shooter.Position.Z);
            var aim=new BallisticPoint(first.Position.X,Ground(first.Position)+.9*PlayableUnitRules.Radius(p,first.Kind),first.Position.Z);
            var end=HawkRocketFlight.Add(from,HawkRocketFlight.Scale(HawkRocketFlight.Sub(aim,from),p.IglaRange/distance));
            var solids=PlayableMap.SolidObstacles(p);
            TargetArmour? result=null;
            double nearest=double.PositiveInfinity;
            foreach(var target in opponents)
            {
                if(target.Id==first.Id||PlayableUnitRules.Aircraft(target.Kind)||Distance(shooter.Position,target.Position)>p.IglaRange)continue;
                double radius=PlayableUnitRules.Radius(p,target.Kind);
                var center=new BallisticPoint(target.Position.X,Ground(target.Position)+radius,target.Position.Z);
                if(!HawkRocketFlight.Contact(from,end,center,center,radius,out var fraction)||
                    fraction<=distance/p.IglaRange||fraction>=nearest)continue;
                var contact=HawkRocketFlight.Add(from,HawkRocketFlight.Scale(HawkRocketFlight.Sub(end,from),fraction));
                if(!PlayableBallistics.SupportLineClear(from,contact,0,solids,p.BallisticWallHeight,p.AuthoredMap))continue;
                nearest=fraction;
                result=PlayableUnitRules.Armour(target.Kind);
            }
            return result;
        }

        private static double Strength(PlayableProfile p, IEnumerable<PlayableEntitySnapshot> group,
            PlayableEntitySnapshot[] opponents) => group.Sum(u =>
                opponents.Select(e => PlayableUnitRules.Weapon(p,u,PlayableUnitRules.TargetFor(e.Kind),
                    armour:PlayableUnitRules.Armour(e.Kind),piercedArmour:IglaFollowThrough(p,u,e,opponents)).CombinedDps)
                    .DefaultIfEmpty().Max() * PlayableUnitRules.CombatEndurance(p, u));

        private static double Cover(PlayableAiObservation o,PlayableProfile p,bool hostile,PlayableEntitySnapshot[] targets)
        {
            double result=0;
            foreach(var b in o.Buildings.Where(b=>o.IsHostile(b.Owner)==hostile&&b.Health>0&&
                b.Phase==ConstructionPhase.Ready&&TerritoryRules.ArmedDefense(b.Kind)))
            {
                result+=targets.Where(t=>AiPositionDevelopmentPlanner.Covers(o,p,b.Position,b.Kind,t.Position,
                    PlayableUnitRules.Aircraft(t.Kind),b.Id,t.Id)).Select(t=>PlayableUnitRules.DefenseWeapon(p,b.Kind,
                    PlayableUnitRules.TargetFor(t.Kind),b.WeaponSystemsLevel,PlayableUnitRules.Armour(t.Kind)).Dps).DefaultIfEmpty().Max();
            }
            return result;
        }

        internal static IEnumerable<PlayableRouteRequest> RendezvousRoutes(PlayableProfile p,
            IReadOnlyList<PlayableEntitySnapshot> entities, PlayableOwner owner, Func<PlayableOwner,bool> hostile,
            long generation, long tick)
        {
            var enemies=entities.Where(e=>hostile(e.Owner)&&e.Health>0).ToArray();
            if(enemies.Length==0)yield break;
            var friends=entities.Where(e=>!hostile(e.Owner)&&e.Health>0&&AiRosterCatalog.Initial.LineWeight(e.Kind)>0).ToArray();
            foreach(var u in friends.Where(e=>e.Owner==owner&&!e.Held))
            {
                if(!enemies.Any(e=>CanHit(e,u)&&Distance(e.Position,u.Position)<=PlayableUnitRules.Vision(p,u.Kind)))continue;
                var anchor=friends.Where(f=>f.Id!=u.Id&&Distance(u.Position,f.Position)>p.RelayCaptureRadius &&
                        !enemies.Any(e=>CanHit(e,f)&&Distance(e.Position,f.Position)<=Weapon(p,e,f).Range))
                    .OrderBy(f=>Distance(u.Position,f.Position)).ThenBy(f=>f.Id).FirstOrDefault();
                if(anchor!=null)yield return new PlayableRouteRequest(u.Id,PlayableRouteTargetKind.FriendlyAnchor,
                    anchor.Id,generation,tick,u.Position,PlayableUnitRules.Radius(p,u.Kind),anchor.Position);
            }
        }

        private static bool LastStand(PlayableAiObservation o, PlayableProfile p, PlayableEntitySnapshot u,
            PlayableEntitySnapshot[] enemies, double detour)
        {
            var centers = o.Buildings.Where(b => b.Owner == o.Owner && b.Health > 0 &&
                b.Kind == PlayableBuildingKind.Headquarters).ToArray();
            if (centers.Length == 1 && Distance(u.Position, centers[0].Position) <= p.HeadquartersVisionRange &&
                enemies.Any(e => PlayableUnitRules.Weapon(p,e,DamageTarget.Building).Dps>0 &&
                    Distance(e.Position, centers[0].Position) <= p.HeadquartersVisionRange)) return true;

            return o.Domination is PlayableDominationSnapshot clock && clock.Rising && clock.LeadingTeam != o.Team &&
                clock.SecondsToVictory <= detour + p.RelayCaptureSeconds * 2 + PlayableDominationSnapshot.WarningSeconds &&
                o.PublicRelaySites.Any(s => s.Kind==PlayableBuildingKind.RelayTower && Distance(u.Position,s.Position)<=p.ExplorerVision &&
                    (AiRelayObjectives.Team(o,s.Id)!=o.Team || enemies.Any(e=>Distance(e.Position,s.Position)<=Math.Max(p.RelayCaptureRadius,PlayableUnitRules.Vision(p,e.Kind)))));
        }

        private static bool Survivable(PlayableAiObservation o, PlayableProfile p, PlayableEntitySnapshot u,
            PlayableRouteProof route, PlayableEntitySnapshot[] enemies, AiKnowledgeState knowledge, AiProfile ai)
        {
            if (!AiTacticalExecutor.WithdrawalPathForUnit(o, u.Position, route.Path, route.Radius,p,
                PlayableUnitRules.Aircraft(u.Kind)) || !AiStaticDefenseSafety.Withdrawal(o,p,u,route.Path,knowledge)) return false;
            var first=route.Path.FirstOrDefault(point=>!point.Equals(u.Position));
            double bearing=Math.Atan2(first.Z-u.Position.Z,first.X-u.Position.X);
            double turn=Math.Abs(Math.IEEERemainder(bearing-u.HullHeading,Math.PI*2))/PlayableUnitRules.Turn(p,u.Kind);
            double startup=turn+ai.DifficultyValue(o.Difficulty,"control.reactionMaxSeconds");
            var pressure=enemies.Where(e=>CanHit(e,u)&&Distance(e.Position,u.Position)<=
                Weapon(p,e,u).Range+route.Radius+PlayableUnitRules.Radius(p,e.Kind)+
                startup*PlayableUnitRules.Speed(p,e)).ToArray();
            double incoming=InFlightDamage(o,p,u,enemies);
            if(pressure.Length==0)return (u.ExactHealth??u.Health)>incoming;
            double dps=pressure.Sum(e=>Weapon(p,e,u).Dps);
            // A ready volley may land immediately. For units observed firing at this
            // actor also count the turn/reaction delay before it can leave the envelope.
            var engaged=o.ObservedHostileShots.Where(shot=>shot.TargetId==u.Id).Select(shot=>shot.OwnerId).ToHashSet();
            double speed=PlayableUnitRules.Speed(p,u);
            double toSupport=AiExpansionPlanner.RouteLength(route)/speed;
            double pursuitDamage=0;
            foreach(var e in pressure)
            {
                double envelope=Weapon(p,e,u).Range+route.Radius+PlayableUnitRules.Radius(p,e.Kind);
                double depth=envelope-Distance(e.Position,u.Position);
                // A stationary gun can fire during departure. Only an advancing
                // pursuer can maintain that fire all the way to the refuge.
                double closing=(u.Position.X-e.Position.X)*Math.Cos(e.HullHeading)+
                    (u.Position.Z-e.Position.Z)*Math.Sin(e.HullHeading);
                if(depth<0 || !(e.Moving && closing>0 || (u.ExactHealth??u.Health)<=2*Weapon(p,e,u).Volley))continue;
                double gain=speed-PlayableUnitRules.Speed(p,e);
                double exposure=gain>0?Math.Min(toSupport,depth/gain):toSupport;
                pursuitDamage+=Weapon(p,e,u).Dps*exposure;
            }
            if((u.ExactHealth??u.Health)<=incoming+pursuitDamage)return false;
            double committed=incoming+startup*pressure.Where(e=>engaged.Contains(e.Id)).Sum(e=>Weapon(p,e,u).Dps);
            return (u.ExactHealth??u.Health)>incoming+pressure.Sum(e=>Weapon(p,e,u).Volley) && dps>0 &&
                AiCombatMicroPolicy.RepairEscapeAllowed(p,u,dps,pressure,route.Path,committed);
        }

        // Rank defensible destinations in the current owner's projection. Public approaches
        // can also be rendezvous points for allied armies without issuing orders to allies.
        private static int Rank(PlayableAiObservation o, PlayableProfile p, PlayableEntitySnapshot u,
            PlayableRouteProof r, PlayableEntitySnapshot[] friends, PlayableEntitySnapshot[] enemies)
        {
            if (r.Kind != PlayableRouteTargetKind.PublicObjective && r.Kind != PlayableRouteTargetKind.FriendlyAnchor) return 0;
            if (Distance(r.Goal,u.Position) <= p.RelayCaptureRadius) return 0;
            var building = o.Buildings.FirstOrDefault(b => !o.IsHostile(b.Owner) && b.Health > 0 &&
                b.Phase == ConstructionPhase.Ready &&
                (r.Kind==PlayableRouteTargetKind.FriendlyAnchor && r.TargetId==b.Id || Distance(b.Position,r.Goal)<=p.RelayCaptureRadius) &&
                (TerritoryRules.Center(b.Kind) || b.Kind == PlayableBuildingKind.Mine));
            bool relay = r.Kind == PlayableRouteTargetKind.PublicObjective && AiRelayObjectives.Team(o,r.TargetId)==o.Team;
            var support = friends.Where(a => a.Id != u.Id && Distance(a.Position,r.Goal) <= p.ExplorerVision &&
                Distance(a.Position,r.Goal) < Distance(a.Position,u.Position)).ToArray();
            if (!relay && building == null && support.Length == 0) return 0;
            var pressure = enemies.Where(e => Distance(e.Position,r.Goal) <= p.ExplorerVision).ToArray();
            if (pressure.Length > 0 && Strength(p,pressure,support.Append(u).ToArray()) >
                Strength(p,support.Append(u),pressure)) return 0;
            if (pressure.Length > 0 && building?.Kind == PlayableBuildingKind.Headquarters) return 5;
            if (pressure.Length > 0 && (relay || building != null)) return 4;
            if (support.Length > 0 && (relay || building != null)) return 3;
            return support.Length > 0 ? 2 : 1;
        }

        internal static bool CanDeliver(PlayableDomain domain, PlayableAiAction action, PlayableProfile p,
            AiKnowledgeState knowledge,AiProfile ai,AiDifficulty difficulty)
        {
            var owner=domain.OwnerFor(action.PlayerId);
            var metrics=new PlayableRuntimeMetrics(0,0,0,0,0);
            var view=domain.PlayerSnapshot(0,RuntimeStatus.Running,false,metrics,null,action.Seed,owner);
            var u=view.Entities.FirstOrDefault(e=>e.Id==action.EntityIds[0]&&e.Owner==owner);
            if(u==null||u.Held||u.OrderStamp?.Origin==PlayableOrderOrigin.Human)return false;
            bool site=action.SiteId>0;
            int anchor=site?action.SiteId:action.ParentId;
            NavPoint? point=site?view.PublicScoutObjectives.FirstOrDefault(s=>s.SiteId==anchor&&s.Reachable)?.Approach:
                view.Buildings.FirstOrDefault(b=>b.Id==anchor&&b.Health>0)?.Position ??
                view.Entities.FirstOrDefault(e=>e.Id==anchor&&e.Health>0)?.Position;
            if(!point.HasValue)return false;
            var request=new PlayableRouteRequest(u.Id,site?PlayableRouteTargetKind.PublicObjective:PlayableRouteTargetKind.FriendlyAnchor,
                anchor,action.Generation,view.Tick,u.Position,PlayableUnitRules.Radius(p,u.Kind),point.Value);
            var o=PlayableAiObservation.From(domain.PlayerSnapshotForDelivery(0,RuntimeStatus.Running,false,metrics,null,
                action.Seed,owner,new[]{request}),difficulty);
            var route=o.RouteProofs.FirstOrDefault(r=>r.UnitId==u.Id&&r.TargetId==anchor&&r.Goal.Equals(action.Target));
            if(route==null)return false;
            var enemies=o.Entities.Where(e=>o.IsHostile(e.Owner)&&e.Health>0).ToArray();
            var friends=o.Entities.Where(e=>!o.IsHostile(e.Owner)&&e.Health>0).ToArray();
            return Rank(o,p,u,route,friends,enemies)>0 && Survivable(o,p,u,route,enemies,knowledge,ai) &&
                !LastStand(o,p,u,enemies,2*AiExpansionPlanner.RouteLength(route)/PlayableUnitRules.Speed(p,u));
        }

        internal static PlayableAiAction Plan(PlayableAiObservation o,PlayableProfile p,AiProfile ai,
            AiKnowledgeState knowledge, HashSet<int> reserved, IEnumerable<PlayableAiTraceRecord> records,
            ISet<int> committedAssault=null)
        {
            var enemies=o.Entities.Where(e=>o.IsHostile(e.Owner)&&e.Health>0&&o.Vision?.IsVisible(e.Position)==true).ToArray();
            // Preserve an accepted evacuation through loss of sight until physical arrival.
            var moving=records.Where(r=>r.Policy==Policy&&r.Kind==PlayableCommandKind.Move&&r.Status==PlayableAiDeliveryStatus.Applied)
                .Select(r=>r.ActionId).ToHashSet();
            if(enemies.Length==0)
            {
                foreach(var u in o.Entities.Where(u=>u.Owner==o.Owner&&(PendingFallback(u,moving)||
                    u.Moving&&u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Move&&u.OrderStamp!=null&&moving.Contains(u.OrderStamp.ActionId))))reserved.Add(u.Id);
                return null;
            }
            var friends=o.Entities.Where(e=>!o.IsHostile(e.Owner)&&e.Health>0&&
                PlayableUnitRules.Weapon(p,e,DamageTarget.Ground).Dps>0).ToArray();
            var difficulty=AiProfile.BehaviorDifficulty(o.Difficulty);
            var threshold=ai.Value("armies.retreatThreatRatio");
            PlayableAiAction choice=null;
            var contestedRelays=o.Sites.Where(s=>s.Contested&&s.Site.Kind==PlayableBuildingKind.RelayTower).ToArray();
            foreach(var unit in friends.Where(u=>committedAssault?.Contains(u.Id)!=true&&AiRelayObjectives.Available(o,u)&&!u.Departing).OrderBy(u=>u.Id))
            {
                var close=enemies.Where(e=>CanHit(e,unit)&&Distance(e.Position,unit.Position)<=
                    Math.Max(PlayableUnitRules.Vision(p,unit.Kind),Weapon(p,e,unit).Range)).ToArray();
                bool retreating=unit.CurrentOrder?.Kind==PlayableTacticalOrderKind.Move && unit.OrderStamp!=null &&
                    moving.Contains(unit.OrderStamp.ActionId);
                // An admitted route waits in Pending until navigation activates it.
                // Let the next defender plan while this one waits, unless waiting
                // exposes it to a lethal volley or abandons a decisive fight.
                if(PendingFallback(unit,moving))
                {
                    double travelTime=2*Distance(unit.Position,unit.Queue.Pending.Anchor.Value.Position)/PlayableUnitRules.Speed(p,unit);
                    var attackers=close.Where(e=>Distance(unit.Position,e.Position)<=Weapon(p,e,unit).Range+
                        PlayableUnitRules.Radius(p,e.Kind)+PlayableUnitRules.Radius(p,unit.Kind)).ToArray();
                    double volley=attackers.Sum(e=>Weapon(p,e,unit).Volley);
                    double inbound=InFlightDamage(o,p,unit,enemies);
                    if((unit.ExactHealth??unit.Health)>volley+inbound && !LastStand(o,p,unit,close,travelTime))
                    {reserved.Add(unit.Id);continue;}
                }
                var relay=PlayableUnitRules.Aircraft(unit.Kind)?null:contestedRelays.FirstOrDefault(s=>
                    Distance(s.Site.Position,unit.Position)<=p.RelayCaptureRadius);
                var blockers=relay==null?Array.Empty<PlayableEntitySnapshot>():enemies.Where(e=>
                    !PlayableUnitRules.Aircraft(e.Kind)&&Distance(e.Position,relay.Site.Position)<=p.RelayCaptureRadius).ToArray();
                bool contested=blockers.Length>0;
                if(contested)close=close.Concat(blockers).Distinct().ToArray();
                if(close.Length==0){if(retreating&&unit.Moving)reserved.Add(unit.Id);continue;}
                var local=friends.Where(a=>Distance(a.Position,unit.Position)<=p.ExplorerVision).ToArray();
                double friendlyForce=Strength(p,local,close)+Cover(o,p,false,close);
                double hostileForce=Strength(p,close,local)+Cover(o,p,true,local);
                bool losing=hostileForce>(contested?1:threshold)*friendlyForce;
                if(contested&&!losing&&!retreating)
                {
                    var attack=AiRelayObjectives.Combat(o,p,new[]{unit},relay.Site.Id,1);
                    if(attack==null)continue;
                    reserved.Add(unit.Id);
                    if(unit.CurrentOrder?.Kind!=PlayableTacticalOrderKind.Attack||unit.CurrentOrder.TargetId!=attack.TargetId)
                        choice??=attack;
                    continue;
                }
                if(!losing&&!retreating)continue;
                if(contested&&losing&&!retreating&&o.Difficulty is (AiDifficulty.Veteran or AiDifficulty.Expert)&&
                    !unit.Moving&&unit.Queue?.Pending==null&&unit.CurrentOrder==null&&
                    Distance(relay.Site.Position,unit.Position)>=p.RelayCaptureRadius/2&&Cover(o,p,true,new[]{unit})==0&&
                    close.All(e=>!CanHit(e,unit)||Distance(e.Position,unit.Position)>
                        Weapon(p,e,unit).Range+PlayableUnitRules.Radius(p,unit.Kind)+PlayableUnitRules.Radius(p,e.Kind)))
                {
                    reserved.Add(unit.Id);
                    continue;
                }
                if(!contested&&difficulty==AiDifficulty.Recruit && (local.Length>1||PlayableUnitRules.HealthRatio(p,unit)>=ai.Value("positionDevelopment.repairHealth")))continue;
                if(!contested&&difficulty==AiDifficulty.Fighter && unit.Health>=unit.MaxHealth)continue;
                var routes=o.RouteProofs.Where(r=>r.UnitId==unit.Id&&
                    (!contested||Distance(r.Goal,relay.Site.Position)>p.RelayCaptureRadius));
                var ranked=routes.Select(r=>(Route:r,Rank:Rank(o,p,unit,r,friends,enemies)))
                    .Where(x=>x.Rank>0).OrderByDescending(x=>x.Rank).ThenBy(x=>AiExpansionPlanner.RouteLength(x.Route))
                    .ThenBy(x=>x.Route.TargetId);
                var escape=ranked.Select(x=>x.Route).FirstOrDefault(r=>Survivable(o,p,unit,r,enemies,knowledge,ai));
                double travel=escape==null?0:2*AiExpansionPlanner.RouteLength(escape)/PlayableUnitRules.Speed(p,unit);
                var target=close.Where(e=>CanHit(unit,e)).OrderBy(e=>Distance(e.Position,unit.Position)).ThenBy(e=>e.Health).FirstOrDefault();
                bool stand=LastStand(o,p,unit,close,travel);
                if(escape==null&&!stand&&target==null)continue;
                if(stand||escape==null)
                {
                    if(target==null)continue;
                    reserved.Add(unit.Id);
                    if(unit.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack&&unit.CurrentOrder.TargetId==target.Id)continue;
                    choice??=new PlayableAiAction(1,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,
                        PlayableCommandKind.Attack,new[]{unit.Id},target.Position,targetId:target.Id,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
                    continue;
                }
                reserved.Add(unit.Id);
                if(retreating&&unit.Moving&&unit.CurrentOrder.Destination.Equals(escape.Goal))continue;
                choice??=new PlayableAiAction(1,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,
                    PlayableCommandKind.Move,new[]{unit.Id},escape.Goal,siteId:escape.Kind==PlayableRouteTargetKind.PublicObjective?escape.TargetId:0,
                    parentId:escape.Kind==PlayableRouteTargetKind.FriendlyAnchor?escape.TargetId:0,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
            }
            return choice;
        }
    }
}
