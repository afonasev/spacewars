using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;
namespace Spacewars.Runtime
{
    public enum AiResearchProgress { Available, Waiting, Active, Completed }
    public sealed class InfrastructureRequest
    {
        internal InfrastructureRequest(PlayableResearchKind research,double utility){Research=research;Utility=utility;}
        public PlayableResearchKind Research{get;} public double Utility{get;}
        public PlayableBuildingKind Building=>AiResearchCatalog.For(Research).Prerequisite;
    }
    public sealed class AiResearchAssessment
    {
        internal AiResearchAssessment(AiResearchDescriptor d,AiResearchProgress progress,double affected,double utility,double missing,double wait)
        {Descriptor=d;Progress=progress;AffectedValue=affected;Utility=utility;MissingCost=missing;WaitingSeconds=wait;}
        public AiResearchDescriptor Descriptor{get;} public AiResearchProgress Progress{get;}
        public double AffectedValue{get;} public double Utility{get;} public double MissingCost{get;} public double WaitingSeconds{get;}
    }
    public sealed class AiTechnologyPlan
    {
        internal AiTechnologyPlan(AiResearchAssessment[] branches,InfrastructureRequest infrastructure,PlayableAiAction action,string reason,InfrastructureRequest fundingGoal=null,bool priorityResearch=false)
        {Branches=Array.AsReadOnly(branches);Infrastructure=infrastructure;Action=action;Reason=reason;FundingGoal=fundingGoal;PriorityResearch=priorityResearch;}
        public IReadOnlyList<AiResearchAssessment> Branches{get;} public InfrastructureRequest Infrastructure{get;}
        public PlayableAiAction Action{get;} public string Reason{get;}
        public InfrastructureRequest FundingGoal{get;} public bool PriorityResearch{get;}
    }
    // Pure proposals. Ordinary owner research orders are the durable progress authority:
    // an interrupted active order disappears; waiting orders survive and completed effects persist.
    // Pending callbacks and exact paid receipts remain in the existing C9 policy/shared ledger.
    public sealed class AiTechnologyPlanner
    {
        public static bool ProductivePrerequisiteReady(PlayableAiObservation o,AiResearchDescriptor research,AiRosterCatalog catalog=null)
        {
            catalog=catalog??AiRosterCatalog.Initial;
            if(!PlayableResearchRules.Prerequisite(research.Kind,o.OwnerResearch))return false;
            if(research.Buildings)return o.Buildings.Any(b=>b.Owner==o.Owner&&b.Health>0&&b.Phase==ConstructionPhase.Ready);
            if(research.Global)return Enum.GetValues(typeof(PlayableEntityKind)).Cast<PlayableEntityKind>().Any(kind=>{var d=catalog.For(kind);return String.IsNullOrWhiteSpace(d.exclusionReason)&&d.unlockDependencies.All(k=>o.OwnerResearch.Any(r=>r.Kind==k&&r.Complete))&&AiProductionDemand.Lines(o,catalog,kind).Any();});
            var descriptor=catalog.For(research.Unit);
            return String.IsNullOrWhiteSpace(descriptor.exclusionReason)&&descriptor.unlockDependencies.All(kind=>o.OwnerResearch.Any(r=>r.Kind==kind&&r.Complete))&&
                AiProductionDemand.Lines(o,catalog,research.Unit).Any();
        }
        internal static PlayableBuildingSnapshot[] ResearchSlots(PlayableAiObservation o)
        {
            return o.Buildings.Where(b => b.Owner == o.Owner && b.Kind == PlayableBuildingKind.ScientificCenter &&
                    b.Phase == ConstructionPhase.Ready && b.Health > 0 && !b.SystemsDisabled && b.PrivateState?.Lifecycle?.Selling != true &&
                    !o.OwnerResearch.Any(r => r.CenterId == b.Id && !r.Active && !r.Complete))
                .OrderBy(b => o.OwnerResearch.Any(r => r.CenterId == b.Id && r.Active))
                .ThenBy(b => b.Id).ToArray();
        }
        internal static PlayableBuildingSnapshot ResearchSlot(PlayableBuildingSnapshot[] slots, PlayableProfile p, PlayableResearchKind kind)
            => slots.FirstOrDefault(b => b.ScientificCenterUpgraded || !PlayableResearchRules.NeedsUpgradedCenter(kind, p));

        internal static bool MassAirThreat(PlayableAiObservation o,AiProfile ai,AiKnowledgeState knowledge)
        {
            var visible=o.Entities.Where(u=>o.IsHostile(u.Owner)&&u.Health>0&&(o.Vision==null||o.Vision.IsVisible(u.Position)));
            var contacts=visible.Where(u=>u.Kind!=PlayableEntityKind.Skat)
                .Select(u=>(u.Id,u.Owner,u.Kind)).ToDictionary(u=>u.Id);
            if(knowledge!=null)
                foreach(var contact in knowledge.Contacts)
                    if(!contact.Building&&contact.Kind!=(int)PlayableEntityKind.Skat&&o.IsHostile(contact.Owner)&&
                        o.Tick-contact.LastSeenTick<=30*ai.Value("scouting.contactHalfLifeSeconds")&&
                        (o.Vision==null||!o.Vision.IsVisible(contact.Position)||contact.Visible))
                        contacts.TryAdd(contact.Id,(contact.Id,contact.Owner,(PlayableEntityKind)contact.Kind));
            int airOpponents=0;
            foreach(var opponent in contacts.Values.GroupBy(u=>u.Owner))
            {
                int air=opponent.Count(u=>u.Kind==PlayableEntityKind.Hawk);
                if(air>=ai.Value("technology.massAirMinimum")&&100d*air>=opponent.Count()*ai.Value("technology.massAirPercent"))return true;
                if(air>=ai.Value("technology.massAirPerOpponent")&&++airOpponents>=2)return true;
            }
            return false;
        }

        public static bool ArmySizeAllows(PlayableAiObservation o,PlayableProfile p,PlayableResearchKind kind,AiProfile ai=null)=>kind==PlayableResearchKind.ExplorerRocketLauncher?
            o.Entities.Count(u=>u.Owner==o.Owner&&u.Health>0&&u.Kind==PlayableEntityKind.Explorer)>=(ai??AiProfile.Initial).Value("technology.rocketExplorers"):
            kind==PlayableResearchKind.ReinforcedConcrete||PlayableResearchRules.Local(kind)|| (PlayableResearchRules.Global(kind)?o.Entities.Count(u=>u.Owner==o.Owner&&u.Health>0)>=p.ArmySystemsMinimumUnits:o.Entities.Count(u=>u.Owner==o.Owner&&u.Health>0&&u.Kind==AiResearchCatalog.For(kind).Unit)>=(ai??AiProfile.Initial).Value("openingsMidgame.specializedLiving"));
        public AiTechnologyPlan Plan(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiBudgetState budget,bool emergency=false,AiRosterCatalog catalog=null,PlayableResearchKind? preferredFunding=null,AiArmyResearchPolicy armyPolicy=null,AiDoctrinePolicy doctrine=null)
            =>PlanWithProduction(o,p,ai,budget,emergency,catalog,preferredFunding,armyPolicy,doctrine,false);
        public AiTechnologyPlan PlanWithProduction(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiBudgetState budget,bool emergency=false,AiRosterCatalog catalog=null,PlayableResearchKind? preferredFunding=null,AiArmyResearchPolicy armyPolicy=null,AiDoctrinePolicy doctrine=null,bool usefulProductionPending=false,bool massAirThreat=false,int nextProductionCost=0)
        {
            if(o==null||p==null||ai==null||budget==null)throw new ArgumentNullException();
            if(budget.OwnerId!=o.OwnerId||budget.Generation!=o.Generation||p.ProfileId!=o.ProfileId||p.Revision!=o.ProfileRevision)throw new ArgumentException("Foreign technology context.");
            catalog=catalog??AiRosterCatalog.Initial;
            var centers=o.Buildings.Where(b=>b.Owner==o.Owner&&(b.Health>0||b.Phase==ConstructionPhase.Pending||b.Phase==ConstructionPhase.Constructing&&b.Progress==0)&&b.Kind==PlayableBuildingKind.ScientificCenter&&b.PrivateState?.Lifecycle?.Selling!=true).OrderBy(b=>b.Id).ToArray();
            var center=centers.FirstOrDefault(b=>b.Phase==ConstructionPhase.Ready);
            double missing=centers.Length==0?TerritoryRules.Cost(p,PlayableBuildingKind.ScientificCenter):0;
            double construction=centers.Length==0?p.ScienceBuildSeconds:center==null?centers.Min(b=>Math.Max(0,1-b.Progress)*p.ScienceBuildSeconds):0;
            double wait=construction+o.OwnerResearch.Where(r=>!r.Complete).Sum(r=>r.Active?Math.Max(0,r.Duration-r.Elapsed):PlayableResearchRules.Duration(p,r.Kind));
            double horizon=ai.Value("utility.forceHorizonSeconds");
            var visible=o.Entities.Where(u=>o.IsHostile(u.Owner)&&u.Health>0).ToArray();
            var own=o.Entities.Where(u=>u.Owner==o.Owner&&u.Health>0).ToArray();
            double ownForce=AiDefensePlanner.Force(own,p,ai),hostileForce=AiDefensePlanner.Force(visible,p,ai);
            double danger=ownForce+hostileForce==0?0:hostileForce/(ownForce+hostileForce);
            bool viableArmy=own.Count(u=>catalog.LineWeight(u.Kind)>0)>=p.ArmySystemsMinimumUnits;
            bool militaryBasicsComplete=new[]{PlayableResearchKind.ImprovedWeaponSystems,PlayableResearchKind.ImprovedDefensiveSystems}.All(kind=>o.OwnerResearch.Any(r=>r.Kind==kind&&r.Complete));
            var branches=AiResearchCatalog.All.Concat(o.ResearchAvailability.Any(r=>r.Kind==PlayableResearchKind.ReinforcedConcrete)||o.OwnerResearch.Any(r=>r.Kind==PlayableResearchKind.ReinforcedConcrete)?new[]{AiResearchCatalog.BuildingDurability}:Array.Empty<AiResearchDescriptor>()).Where(d=>PlayableResearchRules.AvailableIn(p,d.Kind)).Select(d=>{
                var order=o.OwnerResearch.SingleOrDefault(r=>r.Kind==d.Kind);
                var progress=order==null?AiResearchProgress.Available:order.Complete?AiResearchProgress.Completed:order.Active?AiResearchProgress.Active:AiResearchProgress.Waiting;
                // Each paid queue and accepted unpaid production command contributes once; paid ledger history never does.
                bool rocket=d.Kind==PlayableResearchKind.ExplorerRocketLauncher;
                bool NeedsUpgrade(PlayableEntitySnapshot u)=>d.Kind switch
                {
                    PlayableResearchKind.HawkWarheads=>!u.Warheads,
                    PlayableResearchKind.IglaPiercing=>!u.Piercing,
                    PlayableResearchKind.TankChassis when p.TypedCombat=>!u.Chassis,
                    PlayableResearchKind.ExplorerRocketLauncher=>!u.RocketLauncher,
                    _=>!u.Upgraded
                };
                double affected=own.Where(u=>d.Affects(u.Kind)&&(d.Global||NeedsUpgrade(u))).Sum(u=>PlayableUnitRules.Cost(p,u.Kind)*Math.Min(1,PlayableUnitRules.HealthRatio(p,u)))+
                    o.Buildings.Where(b=>b.Owner==o.Owner&&b.Health>0&&b.PrivateState!=null).SelectMany(b=>b.PrivateState.Orders).Where(q=>d.Affects(q.Kind)).Sum(q=>q.PaidCost)+
                    budget.Unpaid.Where(e=>!e.AwaitingPayment&&PlayableUnitRules.ProductionKind(e.Action.Kind).HasValue&&d.Affects(PlayableUnitRules.ProductionKind(e.Action.Kind).Value)).Sum(e=>(double)e.Amount);
                if(d.Buildings)affected=o.Buildings.Where(b=>b.Owner==o.Owner&&b.Health>0&&b.Phase==ConstructionPhase.Ready&&b.PrivateState?.Lifecycle?.Selling!=true)
                    .Sum(b=>TerritoryRules.Cost(p,b.Kind)*Math.Min(1,b.Health/Math.Max(1,TerritoryRules.MaximumHealth(p,b))))*ai.Value("positionDevelopment.concreteValue");
                else if(d.Effect==AiResearchEffect.GlobalDamage)affected+=o.Buildings.Where(b=>b.Owner==o.Owner&&b.Health>0&&b.Phase==ConstructionPhase.Ready&&TerritoryRules.ArmedDefense(b.Kind)&&b.PrivateState?.Lifecycle?.Selling!=true)
                    .Sum(b=>TerritoryRules.Cost(p,b.Kind)*Math.Min(1,b.Health/Math.Max(1,TerritoryRules.MaximumHealth(p,b))));
                // One credit is the native ledger quantum used only for a finite free-upgrade denominator.
                // Credit-valued fractional gameplay gain; common time discount and visible force penalty.
                double utility=(progress!=AiResearchProgress.Available&&progress!=AiResearchProgress.Waiting)||emergency||d.Buildings&&progress==AiResearchProgress.Available&&(!viableArmy||!militaryBasicsComplete||usefulProductionPending)||armyPolicy?.Allows(d.Kind)==false||!PlayableResearchRules.Prerequisite(d.Kind,o.OwnerResearch)||(progress==AiResearchProgress.Available&&!ArmySizeAllows(o,p,d.Kind,ai)&&!(rocket&&massAirThreat))?0:affected*d.RelativeGain(p)/Math.Max(1,d.Cost(p)+missing)*horizon/(horizon+wait+d.Duration(p))*(1-danger);
                if(d.Global&&armyPolicy!=null)utility*=armyPolicy.UtilityScale;
                return new AiResearchAssessment(d,progress,affected,utility,missing,wait);
            }).ToArray();
            // Discretionary concrete cannot consume cash needed for a useful
            // currently available military improvement, even when that upgrade
            // still needs saving. Already paid research keeps its queue contract.
            if(branches.Any(b=>!b.Descriptor.Buildings&&b.Utility>0&&b.Progress==AiResearchProgress.Available&&ProductivePrerequisiteReady(o,b.Descriptor,catalog)&&o.ResearchAvailability.Any(r=>r.Kind==b.Descriptor.Kind&&r.Available)))
                branches=branches.Select(b=>b.Descriptor.Buildings&&b.Progress==AiResearchProgress.Available?new AiResearchAssessment(b.Descriptor,b.Progress,b.AffectedValue,0,b.MissingCost,b.WaitingSeconds):b).ToArray();
            bool fast=ai.OpeningPlans&&doctrine?.FastScienceCover(o,ai)==true;
            if(centers.Length==0&&!fast&&own.Length<ai.Value("technology.minimumUnitsForScienceCenter"))
                return new AiTechnologyPlan(branches,null,null,"await own living units before science center");
            if(centers.Length==0&&!TerritoryRules.HasScienceProducer(o.Buildings,o.Owner))
                return new AiTechnologyPlan(branches,null,null,"ready factory or hangar prerequisite");
            if(centers.Length==0&&AiEconomicInvestmentPlanner.ScienceIncomeRejection(o,p,ai) is string incomeRejection)
                return new AiTechnologyPlan(branches,null,null,incomeRejection);
            long available=(long)budget.Liquid-budget.SafetyReserve-budget.Reserved.Sum(e=>(long)e.Amount)-budget.Unpaid.Sum(e=>(long)e.Amount);
            // Existing-center proposals remain visible to shared admission/retry diagnostics.
            // Science and research are separate purchases. Preserve doctrine ranking
            // while funding only the currently actionable purchase stage.
            var slots=ResearchSlots(o);
            bool CanQueue(AiResearchAssessment b)
            {
                if(center==null)return true;
                var slot=ResearchSlot(slots,p,b.Descriptor.Kind);
                if(slot==null)return false;
                // A waiting research invoice reserves its entire price immediately.
                // Keep one useful unit affordable when science is already running.
                return nextProductionCost==0 || !o.OwnerResearch.Any(r=>r.Active&&r.CenterId==slot.Id) ||
                    available+AiTechnologyFunding.CoveredAmount(budget,b.Descriptor.Kind,p)>=b.Descriptor.Cost(p)+nextProductionCost;
            }
            var goal=branches.Where(b=>CanQueue(b)&&b.Progress==AiResearchProgress.Available&&b.Utility>0&&ProductivePrerequisiteReady(o,b.Descriptor,catalog)&&o.ResearchAvailability.Any(r=>r.Kind==b.Descriptor.Kind&&r.Available)).OrderBy(b=>massAirThreat&&b.Descriptor.Kind==PlayableResearchKind.ExplorerRocketLauncher?-1:doctrine?.ResearchRank(b.Descriptor.Kind)??int.MaxValue).ThenByDescending(b=>armyPolicy?.Prioritizes(b.Descriptor.Kind)==true).ThenByDescending(b=>b.Descriptor.Kind==preferredFunding).ThenByDescending(b=>b.Utility).ThenBy(b=>b.Descriptor.Cost(p)).ThenBy(b=>b.Descriptor.Kind).FirstOrDefault();
            var fundingGoal=goal==null?null:new InfrastructureRequest(goal.Descriptor.Kind,goal.Utility);
            bool priority=goal!=null&&armyPolicy?.Prioritizes(goal.Descriptor.Kind)==true;
            var best=branches.Where(b=>CanQueue(b)&&(!priority||armyPolicy.Prioritizes(b.Descriptor.Kind))&&b.Utility>0&&ProductivePrerequisiteReady(o,b.Descriptor,catalog)&&(b.Progress==AiResearchProgress.Waiting?center==null:o.ResearchAvailability.Any(r=>r.Kind==b.Descriptor.Kind&&r.Available))&&
                (center!=null?available+AiTechnologyFunding.CoveredAmount(budget,b.Descriptor.Kind,p)>=b.Descriptor.Cost(p):available+AiTechnologyFunding.CoveredAmount(budget,b.Descriptor.Kind,p)>=Math.Ceiling(missing)))
                .OrderBy(b=>massAirThreat&&b.Descriptor.Kind==PlayableResearchKind.ExplorerRocketLauncher?-1:doctrine?.ResearchRank(b.Descriptor.Kind)??int.MaxValue).ThenByDescending(b=>b.Utility).ThenBy(b=>b.Descriptor.Cost(p)).ThenBy(b=>b.Descriptor.Kind).FirstOrDefault();
            if(best==null&&fundingGoal==null&&centers.Length==0&&!emergency&&
                (doctrine?.ScienceSupportDemand(o,ai)??(fast?doctrine.FirstTechTarget:(PlayableEntityKind?)null)) is PlayableEntityKind support)
            {
                // The existing descriptor identifies the shared science prerequisite
                // and funding key only. Guidance is neither an unlock nor an order:
                // once science exists, ordinary production/research eligibility owns it.
                double value=PlayableUnitRules.Cost(p,support)/Math.Max(1,missing)*
                    horizon/(horizon+construction+PlayableUnitRules.Duration(p,support))*(1-danger);
                var science=new InfrastructureRequest(PlayableResearchKind.ShkvalGuidance,value);
                bool affordable=available+AiTechnologyFunding.CoveredAmount(budget,science.Research,p)>=Math.Ceiling(missing);
                return new AiTechnologyPlan(branches,affordable?science:null,null,"science for unmet ordinary "+support+" production; Guidance optional",science);
            }
            if(best==null)return new AiTechnologyPlan(branches,null,null,emergency?"visible center threat: defer new technology":branches.Any(b=>b.Utility>0)&&!branches.Any(b=>b.Utility>0&&ProductivePrerequisiteReady(o,b.Descriptor,catalog))?"compatible productive prerequisite unresolved":"no affordable useful available research",fundingGoal,priority);
            if(center==null)return new AiTechnologyPlan(branches,centers.Length==0?new InfrastructureRequest(best.Descriptor.Kind,best.Utility):null,null,centers.Length==0?"request science prerequisite through shared macro":"science construction pending",fundingGoal,priority);
            center=ResearchSlot(slots,p,best.Descriptor.Kind);
            var action=new PlayableAiAction(1,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,PlayableCommandKind.QueueResearch,new[]{center.Id},researchKind:best.Descriptor.Kind,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
            return new AiTechnologyPlan(branches,null,action,"highest gameplay payoff research",fundingGoal,priority);
        }
    }
}
