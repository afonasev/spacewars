using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    // Detached policy only: public geometry, current observation and observed contact memory.
    internal static class AiIncomeSiteSelection
    {
        internal static bool Free(TerritorySiteSnapshot s,PlayableAiObservation o,PlayableProfile p)=>
            (s.Site.Kind==PlayableBuildingKind.Mine||s.Site.Kind==PlayableBuildingKind.Outpost||s.Site.Kind==PlayableBuildingKind.RelayTower)&&TerritoryRules.Income(p,s.Site.Kind)>0&&
            s.CenterId==0&&!s.Contested&&Available(s,o);
        internal static bool Available(TerritorySiteSnapshot s,PlayableAiObservation o)=>s.Site.Kind==PlayableBuildingKind.RelayTower?
            (!s.Owner.HasValue||o.IsHostile(s.Owner.Value))&&(!s.Claimant.HasValue||s.Claimant==o.Owner||o.IsHostile(s.Claimant.Value)):
            (!s.Owner.HasValue||s.Owner==o.Owner)&&(!s.Claimant.HasValue||s.Claimant==o.Owner);
        internal static double Distance(NavPoint a,NavPoint b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));
        private static NavPoint Position(PlayableAiObservation o,int site,NavPoint fallback)=>
            o.Intel.Areas.FirstOrDefault(a=>a.Envelope.AreaId==site)?.Envelope.Placement.FirstOrDefault().Position??
            o.Sites.FirstOrDefault(s=>s.Site.Id==site)?.Site.Position??fallback;
        internal static NavPoint Home(PlayableAiObservation o)=>Position(o,o.HomeSiteId,
            o.Buildings.FirstOrDefault(b=>b.Owner==o.Owner&&b.Kind==PlayableBuildingKind.Headquarters)?.Position??default);
        internal static int LocalMine(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiKnowledgeState knowledge,
            Func<int,bool> admissible)
        {
            if(TerritoryRules.Income(p,PlayableBuildingKind.Mine)<=0)return 0;
            var home=Home(o);
            var allies=o.Buildings.Where(b=>b.Health>0&&b.Owner!=o.Owner&&!o.IsHostile(b.Owner)&&
                b.Kind==PlayableBuildingKind.Headquarters&&o.Participants.Count>(int)b.Owner&&
                o.Participants[(int)b.Owner].Control==OfflineControl.Ai).ToArray();
            var observed=o.Sites.ToDictionary(s=>s.Site.Id);
            return o.PublicScoutObjectives.Where(g=>g.Reachable&&g.Role==PlayablePublicScoutObjectiveRole.ExpansionIncome&&admissible(g.SiteId))
                .Select(g=>(g.SiteId,Center:Position(o,g.SiteId,g.Approach)))
                .Where(g=>!observed.TryGetValue(g.SiteId,out var site)||
                    site.Site.Kind==PlayableBuildingKind.Mine&&Free(site,o,p)&&SiteSafe(o,p,knowledge,site)&&
                    TerritoryAllowed(o,p,ai,knowledge,site))
                .Select(g=>(g.SiteId,g.Center,Distance:Distance(g.Center,home)))
                .Where(g=>!allies.Any(ally=>
                {
                    double distance=Distance(g.Center,ally.Position);
                    return distance<g.Distance||distance==g.Distance&&(int)ally.Owner<(int)o.Owner;
                }))
                .OrderBy(g=>g.Distance).ThenBy(g=>g.SiteId).Select(g=>g.SiteId).FirstOrDefault();
        }
        internal static AiKnownContact[] Mains(PlayableAiObservation o,AiKnowledgeState knowledge)=>
            (knowledge?.Contacts??Array.Empty<AiKnownContact>()).Where(c=>c.Building&&c.Kind==(int)PlayableBuildingKind.Headquarters&&o.IsHostile(c.Owner))
                .Concat(o.Buildings.Where(b=>b.Kind==PlayableBuildingKind.Headquarters&&b.Health>0&&o.IsHostile(b.Owner))
                    .Select(b=>new AiKnownContact(b.Id,b.Owner,true,(int)b.Kind,b.Position,b.Health,o.Tick,1,true))).GroupBy(c=>c.Id).Select(g=>g.Last()).ToArray();
        internal static bool DrawRemote(PlayableAiObservation o,AiProfile ai,long ordinal)=>
            AiRandom.Key(o.Seed,o.OwnerId,ai.Hash,"income-site-remote",ordinal)/((double)uint.MaxValue+1)<ai.Value("economy.remoteExpansionShare");
        internal static bool RemoteAllowed(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiKnowledgeState knowledge,TerritorySiteSnapshot site)
        {
            foreach(var main in Mains(o,knowledge))
            {
                // Rank all public income locations, including occupied/hidden ones, without reading occupancy.
                var protectedSites=o.PublicScoutObjectives.Where(g=>g.Role!=PlayablePublicScoutObjectiveRole.PossibleEnemyStart)
                    .OrderBy(g=>Distance(Position(o,g.SiteId,g.Approach),main.Position)).ThenBy(g=>g.SiteId)
                    .Take((int)ai.Value("economy.enemyMainProtectedIncomeSites"));
                if(protectedSites.Any(g=>g.SiteId==site.Site.Id))return false;
                // Current observed free sites only. Hidden ownership is not guessed.
                var next=o.Sites.Where(s=>Free(s,o,p)).OrderBy(s=>Distance(s.Site.Position,main.Position)).ThenBy(s=>s.Site.Id).FirstOrDefault();
                if(next?.Site.Id==site.Site.Id)return false;
            }
            return true;
        }
        internal static bool NeedsBuildingTerritory(PlayableAiObservation o)
        {
            var sites=o.Sites.Where(s=>s.Owner==o.Owner&&s.Ready&&!s.Contested&&s.Site.Slots.Count>0).ToArray();
            return sites.Length>0&&sites.All(s=>s.Site.Slots.All(slot=>o.Buildings.Any(b=>b.SiteId==s.Site.Id&&b.SlotId==slot.Id)));
        }
        internal static TerritorySiteSnapshot Select(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiKnowledgeState knowledge,
            IEnumerable<TerritorySiteSnapshot> candidates,bool remote,int localSite=0,int preferredMine=0)
        {
            var home=Home(o);var ordered=candidates.GroupBy(s=>s.Site.Id).Select(g=>g.First())
                .OrderBy(s=>Distance(s.Site.Position,home)).ThenBy(s=>s.Site.Id).ToArray();
            var mine=ordered.FirstOrDefault(s=>s.Site.Id==preferredMine&&s.Site.Kind==PlayableBuildingKind.Mine);
            if(mine!=null)return mine;
            if(ai.OpeningPlans&&AiProfile.BehaviorDifficulty(o.Difficulty)==AiDifficulty.Veteran&&!NeedsBuildingTerritory(o))
            {
                var own=o.Entities.Where(u=>u.Owner==o.Owner&&u.Health>0).ToArray();
                var enemies=o.Entities.Where(u=>o.IsHostile(u.Owner)&&u.Health>0).ToArray();
                bool behind=AiDefensePlanner.Force(enemies,p,ai)>AiDefensePlanner.Force(own,p,ai)*ai.Value("armies.retreatThreatRatio");
                var viableMine=ordered.FirstOrDefault(s=>s.Site.Kind==PlayableBuildingKind.Mine);
                if(behind&&viableMine!=null&&AiRandom.Key(o.Seed,o.OwnerId,ai.Id,"recovery-mine",viableMine.Site.Id)%4!=0)
                    return viableMine;
            }
            // Keep the same ordering for equally productive or unexplored sites.
            double horizon=ai.Value("economy.earlyMinePaybackSeconds");
            double MineReturn(TerritorySiteSnapshot s)
            {
                if(s.Site.Kind!=PlayableBuildingKind.Mine||!s.MineReserve.HasValue)return 0;
                double earningSeconds=Math.Max(0,horizon-TerritoryRules.Duration(p,PlayableBuildingKind.Mine));
                return TerritoryRules.MineIncome(p,s.MineReserve,earningSeconds)
                    -TerritoryRules.MineIncome(p,null,earningSeconds);
            }
            ordered=ordered.OrderByDescending(MineReturn).ToArray();
            // Only admitted candidates compete here. Protect the local mine in
            // the opening; in midgame compare recurring income, cost and access.
            double Rate(TerritorySiteSnapshot s)=>s.Site.Kind==PlayableBuildingKind.Mine?
                TerritoryRules.MineIncome(p,s.MineReserve,horizon)*p.IncomePeriodSeconds/horizon:TerritoryRules.Income(p,s.Site.Kind);
            double OutpostValue(TerritorySiteSnapshot s)=>Rate(s)*
                (1d+s.Site.Slots.Count)/(Math.Max(1,TerritoryRules.Cost(p,s.Site.Kind))*
                (1d+Distance(s.Site.Position,home)/p.ExplorerVision));
            if(ordered.Any(s=>s.Site.Kind==PlayableBuildingKind.Outpost&&s.Site.Slots.Count>0)&&
                AiEconomicInvestmentPlanner.ReadyIncomeCount(o)>0)
            {
                if(NeedsBuildingTerritory(o))
                    ordered=ordered.Where(s=>s.Site.Kind==PlayableBuildingKind.Outpost&&s.Site.Slots.Count>0).ToArray();
                ordered=ordered.OrderByDescending(OutpostValue).ToArray();
                localSite=0;
            }
            var local=localSite==0?ordered.FirstOrDefault():ordered.FirstOrDefault(s=>s.Site.Id==localSite);if(!remote)return local;
            var mains=Mains(o,knowledge);
            return ordered.Where(s=>s.Site.Id!=(localSite!=0?localSite:local?.Site.Id??0)&&RemoteAllowed(o,p,ai,knowledge,s))
                .OrderByDescending(MineReturn)
                .ThenByDescending(s=>mains.Select(m=>Distance(s.Site.Position,m.Position)).DefaultIfEmpty(0).Min())
                .ThenBy(s=>Distance(s.Site.Position,home)).ThenBy(s=>s.Site.Id).FirstOrDefault()??local;
        }
        // Recheck unaccepted goals when a main becomes known, without penalizing the local fallback.
        internal static bool TerritoryAllowed(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiKnowledgeState knowledge,TerritorySiteSnapshot site)
        {
            var home=Home(o);
            var nearest=o.Sites.Where(s=>Free(s,o,p)&&SiteSafe(o,p,knowledge,s))
                .OrderBy(s=>Distance(s.Site.Position,home)).ThenBy(s=>s.Site.Id).FirstOrDefault();
            return nearest?.Site.Id==site.Site.Id||RemoteAllowed(o,p,ai,knowledge,site);
        }
        internal static bool SiteSafe(PlayableAiObservation o,PlayableProfile p,AiKnowledgeState knowledge,TerritorySiteSnapshot s)=>
            !s.Contested&&!o.Entities.Any(e=>o.IsHostile(e.Owner)&&e.Health>0&&Distance(e.Position,s.Site.Position)<=p.ExplorerVision)&&
            !o.Buildings.Any(b=>o.IsHostile(b.Owner)&&b.Health>0&&Distance(b.Position,s.Site.Position)<=p.ExplorerVision)&&
            !(knowledge?.Contacts??Array.Empty<AiKnownContact>()).Any(c=>c.Building&&o.IsHostile(c.Owner)&&Distance(c.Position,s.Site.Position)<=p.ExplorerVision);
    }
}
