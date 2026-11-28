using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    // A fresh decision from the owner's visible battle, also used before delayed delivery.
    internal sealed class AiHeadquartersRace
    {
        internal int Home, Target;
        internal bool Continue;
        internal HashSet<int> Strike;
        internal int[] Raiders;

        // Integrate each gun only from the time it can open fire.
        internal static double TimeToDestroy(PlayableProfile p, PlayableBuildingSnapshot center,
            IEnumerable<PlayableEntitySnapshot> units, Func<PlayableEntitySnapshot,double> arrival)
        {
            double health=center.ExactHealth??center.Health, elapsed=0, dps=0;
            double damageScale=center.Phase==ConstructionPhase.Ready?1:p.ConstructionDamageMultiplier;
            if(center.Phase==ConstructionPhase.Pending)return double.PositiveInfinity;
            foreach (var gun in units.Select(u=>(Dps:PlayableUnitRules.Weapon(p,u,DamageTarget.Building).Dps, At:Math.Max(u.StasisRemaining,arrival(u))))
                .Where(g=>g.Dps>0&&!double.IsInfinity(g.At)).OrderBy(g=>g.At))
            {
                if (dps>0 && health<=dps*(gun.At-elapsed)) return elapsed+health/dps;
                health-=dps*(gun.At-elapsed);
                elapsed=gun.At;
                dps+=gun.Dps*damageScale;
            }
            return dps>0 ? elapsed+health/dps : double.PositiveInfinity;
        }

        internal static AiHeadquartersRace Assess(PlayableAiObservation o, PlayableProfile p, AiProfile ai,
            AiDifficulty difficulty, AiKnowledgeState knowledge, PlayableEntitySnapshot[] threats,
            IReadOnlyList<PlayableAiAction> pendingAttacks=null, IReadOnlyList<AiVictoryBid> recentBids=null)
        {
            if (threats.Length==0) return null;
            int AttackTarget(PlayableEntitySnapshot u)
            {
                var pending=pendingAttacks?.FirstOrDefault(a=>a.Kind==PlayableCommandKind.Attack && a.EntityIds.Contains(u.Id));
                if(pending!=null)return pending.TargetId;
                if(u.Queue?.PendingAiRouteViable==true && u.Queue.Pending?.Kind==PlayableCommandKind.Attack)
                    return u.Queue.Pending.VisibleTargetId;
                return u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack?u.CurrentOrder.TargetId:0;
            }
            bool BuildingWeapon(PlayableEntitySnapshot u)=>PlayableUnitRules.Weapon(p,u,DamageTarget.Building).Dps>0;
            var assaults=o.Entities.Where(u=>u.Owner==o.Owner && u.Health>0 && !u.Held && !u.Departing &&
                u.OrderStamp?.Origin!=PlayableOrderOrigin.Human && BuildingWeapon(u)).ToLookup(AttackTarget);
            var target=o.Buildings.Where(b=>o.IsHostile(b.Owner) && b.Kind==PlayableBuildingKind.Headquarters &&
                b.Health>0 && b.Phase!=ConstructionPhase.Pending && assaults.Contains(b.Id) && o.Vision?.IsVisible(b.Position)==true)
                .OrderBy(b=>b.Health).ThenBy(b=>b.Id).FirstOrDefault();
            if(target==null) return null;

            double Approach(PlayableEntitySnapshot u, PlayableBuildingSnapshot b) =>
                Math.Max(0,AiOpponentSelector.Distance(u.Position,b.Position)-TerritoryRules.Radius(p,b.Kind)-
                    PlayableUnitRules.Weapon(p,u,DamageTarget.Building).Range);
            var homes=o.Buildings.Where(b=>b.Owner==o.Owner && b.Health>0 && b.Kind==PlayableBuildingKind.Headquarters &&
                b.Phase!=ConstructionPhase.Pending).Select(b=>{
                    var raiders=threats.Where(u=>BuildingWeapon(u) && (u.TargetId==b.Id ||
                        AiOpponentSelector.Distance(u.Position,b.Position)<=p.HeadquartersVisionRange ||
                        o.OwnCenterDamage.Any(h=>h.CenterId==b.Id && h.AttackerId==u.Id))).ToArray();
                    return (Center:b,Raiders:raiders,Time:TimeToDestroy(p,b,raiders,
                        u=>Approach(u,b)/PlayableUnitRules.Speed(p,u.Kind,u.Upgraded)));
                }).Where(h=>h.Raiders.Length>0).OrderBy(h=>h.Time).ThenBy(h=>h.Center.Id).ToArray();
            if(homes.Length==0) return null;
            var home=homes[0];
            var strike=assaults[target.Id].ToArray();
            var race=new AiHeadquartersRace {Home=home.Center.Id,Target=target.Id,
                Strike=strike.Select(u=>u.Id).ToHashSet(),Raiders=home.Raiders.Select(u=>u.Id).ToArray()};
            if(difficulty is AiDifficulty.Recruit or AiDifficulty.Fighter ||
                !AiVictoryBid.IsLastHostileCenter(o,knowledge,target)) return race;

            double Arrival(PlayableEntitySnapshot u)
            {
                if(u.TargetId==target.Id && Approach(u,target)==0) return 0;
                var route=o.RouteProofs.FirstOrDefault(r=>r.UnitId==u.Id && r.TargetId==target.Id &&
                    r.Kind==PlayableRouteTargetKind.VisibleEnemy);
                double speed=PlayableUnitRules.Speed(p,u.Kind,u.Upgraded);
                if(route!=null)return AiExpansionPlanner.RouteLength(route)/speed;
                // Delivery projections omit ordinary planning routes. Only reuse the
                // recent assessment for an already committed attack on this center.
                var known=recentBids?.FirstOrDefault(b=>b.Target==target.Id && b.Recipients.Contains(u.Id) && b.Kind==PlayableRouteTargetKind.VisibleEnemy &&
                    b.Tick<=o.Tick && o.Tick-b.Tick<=AiProfile.SecondsToTicks(ai.Value("team.claimTtlSeconds"),30));
                return known==null?double.PositiveInfinity:Math.Max(known.Eta,Approach(u,target)/speed);
            }
            var guns=strike.Concat(o.Entities.Where(u=>u.Owner!=o.Owner && !o.IsHostile(u.Owner) &&
                u.Health>0 && !u.Departing && BuildingWeapon(u) && u.TargetId==target.Id));
            double finish=TimeToDestroy(p,target,guns,Arrival);
            if(finish>=home.Time || o.Domination is PlayableDominationSnapshot clock && clock.Rising &&
                clock.LeadingTeam!=o.Team && finish>=clock.SecondsToVictory) return race;
            // One draw per pair of centers. Replanning or restoring cannot turn
            // a rare retreat into a certainty by repeatedly drawing each tick.
            race.Continue=AiProfile.UsesExpertPolicy(difficulty) ||
                AiRandom.Key(o.Seed,o.OwnerId,ai.Hash,"hq-race-"+home.Center.Id,target.Id)/4294967296d >=
                ai.Value("victoryConversion.veteranRaceRetreatChance");
            return race;
        }
    }
}
