using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    // Derived from the owner's current projection and knowledge. Rebuilt after restore.
    internal sealed class AiRaidPreparation
    {
        internal readonly HashSet<int> HomeGuard = new HashSet<int>();
        internal int MissingExplorers { get; private set; }
        internal bool ExplorerCore { get; set; }
        internal bool LocalProduction { get; private set; }
        internal bool NeedsSentry { get; private set; }
        internal NavPoint Bearing { get; private set; }
        private readonly Dictionary<int,(PlayableOwner owner,PlayableEntityKind kind,NavPoint point)> contacts = new();

        internal static AiRaidPreparation Assess(PlayableAiObservation o, PlayableProfile p, AiProfile ai,
            AiKnowledgeState knowledge, AiArmyRegistry registry)
        {
            var plan = new AiRaidPreparation();
            foreach (var c in AiPositionDevelopmentPlanner.RecentEnemies(o,ai,knowledge))
                // Losing sight of a moving tank clears its position as a target, but its
                // recently observed type still informs the next ground dispatch.
                if (!c.Building && (c.Kind!=(int)PlayableEntityKind.Hawk || c.Visible || o.Vision?.IsVisible(c.Position)!=true))
                    plan.contacts[c.Id]=(c.Owner,(PlayableEntityKind)c.Kind,c.Position);
            foreach (var u in o.Entities.Where(u=>o.IsHostile(u.Owner) && u.Health>0 && o.Vision?.IsVisible(u.Position)!=false))
                plan.contacts[u.Id]=(u.Owner,u.Kind,u.Position);
            var home=o.Buildings.FirstOrDefault(b=>b.Owner==o.Owner && b.Kind==PlayableBuildingKind.Headquarters &&
                b.SiteId==o.HomeSiteId && b.Phase==ConstructionPhase.Ready && b.Health>0);
            if(home==null)return plan;
            double Distance(NavPoint pos)=>AiPositionDevelopmentPlanner.Distance(home.Position,pos);
            var hawks=plan.contacts.Values.Where(c=>c.kind==PlayableEntityKind.Hawk).OrderBy(c=>Distance(c.point)).ToArray();
            if(hawks.Length==0)return plan;
            plan.Bearing=hawks[0].point;
            var sentries=o.Buildings.Where(b=>b.Owner==o.Owner && b.SiteId==home.SiteId && b.Kind==PlayableBuildingKind.SentryTurret &&
                AiPositionDevelopmentPlanner.Live(b)).ToArray();
            plan.NeedsSentry=sentries.Length==0 && (hawks.Length>1 || Distance(plan.Bearing)<=p.HeadquartersVisionRange);
            int ready=sentries.Count(b=>b.Phase==ConstructionPhase.Ready && !b.SystemsDisabled);
            int demand=Math.Max(0,hawks.Length-ready);
            var unavailable=registry.Capture().Armies.Where(a=>a.Phase!=AiArmyPhase.Disbanded && a.Role!=AiArmyRole.MobileDefense)
                .SelectMany(a=>a.Members).ToHashSet();
            var local=o.Entities.Where(u=>u.Owner==o.Owner && u.Health>0 && !u.Held && !u.Departing &&
                u.OrderStamp?.Origin!=PlayableOrderOrigin.Human && !unavailable.Contains(u.Id) &&
                (u.Kind==PlayableEntityKind.Explorer || u.Kind==PlayableEntityKind.Hawk) && Distance(u.Position)<=p.HeadquartersVisionRange)
                .OrderBy(u=>Distance(u.Position)).ThenBy(u=>u.Id).Take(demand);
            plan.HomeGuard.UnionWith(local.Select(u=>u.Id));
            int queued=o.Buildings.Where(b=>b.Owner==o.Owner && b.SiteId==home.SiteId && b.PrivateState!=null)
                .Sum(b=>b.PrivateState.Orders.Count(q=>q.Kind==PlayableEntityKind.Explorer));
            plan.LocalProduction=demand>plan.HomeGuard.Count;
            plan.MissingExplorers=Math.Max(0,demand-plan.HomeGuard.Count-queued);
            return plan;
        }

        internal bool OmitTankEscort(IEnumerable<PlayableEntitySnapshot> column,PlayableOwner? opponent=null)
        {
            var enemies=contacts.Values.Where(c=>(!opponent.HasValue || c.owner==opponent) && c.kind!=PlayableEntityKind.Skat).ToArray();
            if(enemies.Any(c=>c.kind==PlayableEntityKind.Hawk) || enemies.Count(c=>c.kind==PlayableEntityKind.Tank)<=enemies.Length/2)return false;
            int tanks=column.Count(u=>u.Kind==PlayableEntityKind.Tank);
            return tanks>0 && (!ExplorerCore || tanks>=column.Count(u=>u.Kind==PlayableEntityKind.Explorer));
        }

        internal PlayableAiAction OrderExplorer(PlayableAiObservation o,PlayableProfile p)
        {
            if(MissingExplorers==0)return null;
            foreach(var b in AiProductionDemand.Lines(o).Where(b=>b.SiteId==o.HomeSiteId).OrderBy(b=>b.PrivateState.Orders.Count).ThenBy(b=>b.Id))
            {
                var action=new PlayableAiAction(1,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,
                    PlayableCommandKind.QueueExplorer,new[]{b.Id},unitKind:PlayableEntityKind.Explorer,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
                if(AiEconomyAdmission.Reject(o,p,action,true)==null)return action;
            }
            return null;
        }
    }
}
