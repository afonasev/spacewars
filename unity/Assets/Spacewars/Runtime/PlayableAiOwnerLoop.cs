using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
#if UNITY_INCLUDE_TESTS
using Newtonsoft.Json;
#endif
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    // Immutable publication from the match authority. This is diagnostic evidence, not a save format.
    [Serializable]
    public sealed class PlayableAiOwnerCheckpoint
    {
        private readonly PlayableAiTraceRecord[] records;
        public PlayableAiOwnerCheckpoint(string ownerId,string sourceIdentity,string profileId,int profileRevision,int seed,long generation,long decisionTick,long lastScoutTick,long pendingActionId,long pendingDueTick,long lastCommandSequence,
            string lastPolicy,PlayableCommandKind? lastActionKind,PlayableAiOpeningCompositionState opening,PlayableAiCombatMission mission,PlayableAiMidgameCheckpoint strategy,PlayableAiArtilleryState artillery,IEnumerable<PlayableAiTraceRecord> records,AiEconomyDecision economyDecision=null,long lastScoutOrderTick=-1)
        {
            OwnerId=ownerId;SourceIdentity=sourceIdentity;ProfileId=profileId;ProfileRevision=profileRevision;Seed=seed;
            Generation=generation;DecisionTick=decisionTick;LastScoutTick=lastScoutTick;LastScoutOrderTick=lastScoutOrderTick;
            PendingActionId=pendingActionId;PendingDueTick=pendingDueTick;LastCommandSequence=lastCommandSequence;
            LastPolicy=lastPolicy;LastActionKind=lastActionKind;Opening=opening?.Restore();Mission=mission?.Copy();Strategy=strategy;Artillery=artillery;
            this.records=records.ToArray();EconomyDecision=economyDecision;
        }
        public AiPhaseCompositionState GamePhase{get;private set;}
        public AiCompositionAssessment Composition{get;private set;}
        internal PlayableAiOwnerCheckpoint BindComposition(AiPhaseCompositionState phase,AiCompositionAssessment assessment){GamePhase=phase;Composition=assessment;return this;}
        public AiDoctrineState Doctrine{get;private set;}
        internal PlayableAiOwnerCheckpoint BindDoctrine(AiDoctrineState state){Doctrine=state;return this;}
        public AiOpeningExecutionState OpeningExecution{get;private set;}
        internal PlayableAiOwnerCheckpoint BindOpeningExecution(AiOpeningExecutionState state){OpeningExecution=state;return this;}
        public AiKnowledgeState Knowledge{get;private set;}
        internal PlayableAiOwnerCheckpoint BindKnowledge(AiKnowledgeState state){Knowledge=state;return this;}
        public AiArmyMissionState ArmyMission{get;private set;}
        internal PlayableAiOwnerCheckpoint BindArmyMission(AiArmyMissionState state){ArmyMission=state;return this;}
        public AiArmyRegistryState Armies{get;private set;}
        internal PlayableAiOwnerCheckpoint BindArmies(AiArmyRegistryState state){Armies=state;return this;}
        public AiEconomyDecision EconomyDecision{get;}
        public AiInfrastructureState Infrastructure{get;private set;}
        internal PlayableAiOwnerCheckpoint BindInfrastructure(AiInfrastructureState s){Infrastructure=s;return this;}
        public AiExpansionState Expansion{get;private set;}
        internal PlayableAiOwnerCheckpoint BindExpansion(AiExpansionState state){Expansion=state;return this;}
        public string AiProfileId{get;private set;} public int AiRevision{get;private set;} public string AiHash{get;private set;}
        public AiDifficulty Difficulty{get;private set;} public uint PersonalitySeed{get;private set;}
        internal PlayableAiOwnerCheckpoint BindNativeProfile(AiProfile native,AiOwnerConfig config)
        {AiProfileId=native.Id;AiRevision=native.Revision;AiHash=native.Hash;Difficulty=config.Difficulty;PersonalitySeed=config.PersonalitySeed;return this;}
        public string OwnerId{get;} public string SourceIdentity{get;} public string ProfileId{get;} public int ProfileRevision{get;} public int Seed{get;} public long Generation{get;}
        public long DecisionTick{get;} public long LastScoutTick{get;} public long LastScoutOrderTick{get;} public long PendingActionId{get;} public long PendingDueTick{get;} public long LastCommandSequence{get;}
        public string LastPolicy{get;} public PlayableCommandKind? LastActionKind{get;}
        public PlayableAiOpeningCompositionState Opening{get;} public PlayableAiCombatMission Mission{get;}
        public PlayableAiMidgameCheckpoint Strategy{get;} public PlayableAiArtilleryState Artillery{get;}
        public IReadOnlyList<PlayableAiTraceRecord> Records=>Array.AsReadOnly(records);
    }

    // Called only by PlayableRuntime's authority thread. All policy input is a fog-safe projection.
#if UNITY_INCLUDE_TESTS
    // Immutable snapshot of values already produced by the ordinary decision path.
    internal sealed class PlayableAiProposalAdmissionReadback
    {
        internal PlayableAiProposalAdmissionReadback(string owner,long tick,string policy,PlayableAiAction action,string stage,string reason)
        {OwnerId=owner;Tick=tick;Policy=policy;Action=action;Stage=stage;Reason=reason;}
        internal string OwnerId{get;} internal long Tick{get;} internal string Policy{get;} internal PlayableAiAction Action{get;}
        internal string Stage{get;} internal string Reason{get;}
    }
    internal sealed class CurrentExpansionDecisionReadback
    {
        internal CurrentExpansionDecisionReadback(PlayableAiObservation observation,AiBudgetState ledger,int protectedFunds,
            int financeSite,bool financeReady,bool threatened,bool urgentRepair,bool allowsExpansion,
            PlayableAiAction expansionAction,PlayableAiIntentReadback expansionIntent,IEnumerable<PlayableAiIntentReadback> proposals,
            IEnumerable<string> selected,IReadOnlyDictionary<string,string> rejections,AiBudgetState beforeFinanceDetach,
            AiBudgetState afterTechnologyAllocation,AiBudgetState afterFinancialAllocation,int[] threatIds,bool missingScout,
            bool essentialScale,string scalingReason,long scalingStartup,int[] armyActors,int[] pendingActors,AiExpansionState expansionState)
        {Observation=observation;Ledger=ledger;ProtectedFunds=protectedFunds;FinanceSite=financeSite;FinanceReady=financeReady;
            Threatened=threatened;UrgentRepair=urgentRepair;AllowsExpansion=allowsExpansion;ExpansionAction=expansionAction;
            ExpansionIntent=expansionIntent;Proposals=proposals.ToArray();Selected=selected.ToArray();Rejections=new Dictionary<string,string>(rejections);
            BeforeFinanceDetach=beforeFinanceDetach;AfterTechnologyAllocation=afterTechnologyAllocation;AfterFinancialAllocation=afterFinancialAllocation;
            ThreatIds=threatIds.ToArray();MissingScout=missingScout;EssentialScale=essentialScale;ScalingReason=scalingReason;ScalingStartup=scalingStartup;
            ArmyActors=armyActors.ToArray();PendingActors=pendingActors.ToArray();ExpansionState=expansionState;}
        internal PlayableAiObservation Observation{get;} internal AiBudgetState Ledger{get;} internal int ProtectedFunds{get;}
        internal int FinanceSite{get;} internal bool FinanceReady{get;} internal bool Threatened{get;} internal bool UrgentRepair{get;}
        internal bool AllowsExpansion{get;} internal PlayableAiAction ExpansionAction{get;} internal PlayableAiIntentReadback ExpansionIntent{get;}
        internal PlayableAiIntentReadback[] Proposals{get;} internal string[] Selected{get;} internal IReadOnlyDictionary<string,string> Rejections{get;}
        internal AiBudgetState BeforeFinanceDetach{get;} internal AiBudgetState AfterTechnologyAllocation{get;} internal AiBudgetState AfterFinancialAllocation{get;}
        internal int[] ThreatIds{get;} internal bool MissingScout{get;} internal bool EssentialScale{get;} internal string ScalingReason{get;} internal long ScalingStartup{get;}
        internal int[] ArmyActors{get;} internal int[] PendingActors{get;} internal AiExpansionState ExpansionState{get;}
    }
    internal sealed partial class PlayableAiOwnerLoop
    {
        // Test-only isolation keeps the real scheduler, authority and threaded motion.
        internal static bool IsolatedRotationForTests;
        internal static Action<PlayableAiAction,AiCombatMicroPhase,long> IsolatedRotationAppliedForTests;
        internal static string IsolatedRotationOwnerForTests;
        internal static Action<CurrentExpansionDecisionReadback> CurrentExpansionDecisionReadbackForTests;
        internal static string CurrentExpansionDecisionOwnerFilterForTests;
        internal static Action<PlayableAiProposalAdmissionReadback> ProposalAdmissionReadbackForTests;
        internal static string ProposalAdmissionOwnerFilterForTests;
        internal static Action<string> CurrentSafeFundingReadbackForTests;
        internal static string CurrentSafeFundingOwnerFilterForTests;
        internal static Func<string,string,bool> CurrentSafeFundingStageFilterForTests;
        internal static Action<string,long,PlayableAiObservation,AiArmyRegistryState,PlayableAiAction[]> CurrentOwnerDecisionReadbackForTests;
        internal static string CurrentOwnerDecisionOwnerFilterForTests;
    }
#endif
#if UNITY_INCLUDE_TESTS
    internal sealed class PlayableAiIntentReadback
    {
        private readonly string[] claims;
        internal PlayableAiIntentReadback(AiIntent intent,string armyRejection)
        {if(intent==null)return;Id=intent.Id;Policy=intent.Policy;Action=intent.Action;ExpiresTick=intent.ExpiresTick;Credits=intent.Credits;
            Population=intent.Population;claims=intent.Claims.ToArray();Priority=intent.Priority;StartupFund=intent.StartupFund;
            ReservationId=intent.ReservationId;Conditions=intent.Conditions;ArmyRejection=armyRejection;}
        public string Id{get;} public string Policy{get;} public PlayableAiAction Action{get;} public long ExpiresTick{get;}
        public int Credits{get;} public int Population{get;} public int Priority{get;} public long StartupFund{get;}
        public string ReservationId{get;} public string Conditions{get;} public string ArmyRejection{get;}
        public string[] Claims=>claims?.ToArray()??Array.Empty<string>();
    }
    // Detached, test-only preselection evidence captured after the actual expansion proposal is
    // assembled and before arbitration. The planner fork exists only for isolated counterfactual probes.
    internal sealed class PlayableAiPreselectionReadback
    {
        private readonly int[] armyActors,pendingActors;
        internal PlayableAiPreselectionReadback(PlayableAiObservation observation,AiBudgetState ledger,int protectedFunds,
            int financeSite,bool financeReady,bool threatened,bool urgentRepair,bool allowsExpansion,long lastDecisionTick,
            long decisionIntervalTicks,long observationDelayTicks,IEnumerable<int> armyActors,IEnumerable<int> pendingActors,
            AiExpansionState expansionState,AiExpansionPlanner expansionProbe,AiKnowledgeState knowledge,IEnumerable<PlayableAiTraceRecord> trace,
            PlayableAiAction counterfactualAlternative,PlayableAiIntentReadback counterfactualProposal,bool pendingExpansion,int availableActions,
            PlayableAiAction actualExpansionAction,PlayableAiIntentReadback actualExpansionProposal)
        {Observation=observation;Ledger=ledger;ProtectedFunds=protectedFunds;FinanceSite=financeSite;FinanceReady=financeReady;Threatened=threatened;
            UrgentRepair=urgentRepair;AllowsExpansion=allowsExpansion;LastDecisionTick=lastDecisionTick;DecisionIntervalTicks=decisionIntervalTicks;
            ObservationDelayTicks=observationDelayTicks;this.armyActors=armyActors.OrderBy(x=>x).ToArray();this.pendingActors=pendingActors.OrderBy(x=>x).ToArray();
            ExpansionState=expansionState;ExpansionProbe=expansionProbe;Knowledge=knowledge;Trace=trace.ToArray();
            CounterfactualAlternative=counterfactualAlternative;CounterfactualProposal=counterfactualProposal;PendingExpansion=pendingExpansion;AvailableActions=availableActions;
            ActualExpansionAction=actualExpansionAction;ActualExpansionProposal=actualExpansionProposal;}
        internal PlayableAiObservation Observation{get;} internal AiBudgetState Ledger{get;} internal int ProtectedFunds{get;}
        internal int FinanceSite{get;} internal bool FinanceReady{get;} internal bool Threatened{get;} internal bool UrgentRepair{get;}
        internal bool AllowsExpansion{get;} internal long LastDecisionTick{get;} internal long DecisionIntervalTicks{get;}
        internal long ObservationDelayTicks{get;} internal AiExpansionState ExpansionState{get;} internal AiExpansionPlanner ExpansionProbe{get;}
        internal AiKnowledgeState Knowledge{get;} internal PlayableAiTraceRecord[] Trace{get;} internal int[] ArmyActors=>armyActors.ToArray();internal int[] PendingActors=>pendingActors.ToArray();
        internal PlayableAiAction CounterfactualAlternative{get;} internal PlayableAiIntentReadback CounterfactualProposal{get;}
        internal bool PendingExpansion{get;} internal int AvailableActions{get;}
        internal PlayableAiAction ActualExpansionAction{get;} internal PlayableAiIntentReadback ActualExpansionProposal{get;}
        internal bool FreshActor(int id)=>!armyActors.Contains(id)&&!pendingActors.Contains(id);
    }
#endif
    internal sealed partial class PlayableAiOwnerLoop
    {
#if UNITY_INCLUDE_TESTS
        internal static Action<PlayableAiPreselectionReadback> PreselectionReadbackForTests;
        internal static string PreselectionReadbackOwnerFilterForTests;
        internal static long PreselectionReadbackElapsedStopwatchTicksForTests;
        internal static int PreselectionReadbackOwnerCallsForTests;
#endif
        internal string OwnerId{get;}
        private long DecisionIntervalTicks;
        private long ObservationDelayTicks;
        private sealed class Pending
        {
            public PlayableAiObservation Observation;
            public string ObservationIdentity;public long ObservationTick,SnapshotSequence;
            public PlayableAiAction Action;
            public long DueTick,HumanSequence,Ordinal;
            public Action<PlayableAiTraceRecord> Receipt;
            public bool Scout;
            public string PolicyName;
            public AiIntent Intent;public AiReceiptIdentity Identity;public long LocalActionId;
        }
        private PlayableProfile profile;
        internal void Rebind(PlayableProfile next){if(WorldWire.Binding(profile).SequenceEqual(WorldWire.Binding(next)))return;victory.Bids=Array.Empty<AiVictoryBid>();while(pending!=null)Cancel(PlayableAiDeliveryStatus.Cancelled,"Balance revision changed.");var previousFinancial=expansionFinancial.Detach(budget);profile=next;arbiter.ClearPositionSaving();armyPlanner.Rebind(next);flankPlanner.Rebind(next);foreach(var witness in budget.Capture().Reserved.Where(AiEconomicInvestmentPlanner.IsDemand))budget.Release(witness.Id);budget.RepriceReservations(e=>launches.IsStartup(e)?launches.Reprice(e,next):infrastructure.IsConversion(e)?infrastructure.Reprice(e,next):AiTechnologyFunding.IsFunding(e)?technologyFunding.Reprice(e,next):AiEconomicInvestmentPlanner.IsDemand(e)?0:BudgetCost(e.Action),BudgetTerms);infrastructure.Rebind(next,budget,authorityTick);technologyFunding.Rebind(next,nativeProfile,budget,arbiter);launches.ReconcileFunding(budget,next,authorityTick);expansion.ReconcileFunding(budget,next,authorityTick,pendingItems.Select(x=>x.Intent));expansionFinancial.Rebind(next,nativeProfile,authorityTick,budget,arbiter,previousFinancial);production.Rebind(next);mission.Rebind(next);midgame.Rebind(next);artillery.Rebind(next);Checkpoint=Capture().BindNativeProfile(nativeProfile,nativeConfig);}
        private AiKnowledgeTracker knowledge;
        private AiProfile nativeProfile;
        private readonly AiRosterCatalog roster=AiRosterCatalog.Initial;
        private AiOwnerConfig nativeConfig;
        private readonly PlayableAiOpeningCompositionState opening;
        private readonly AiOpeningExecutor openingExecutor;
        private readonly AiDoctrinePolicy doctrine;
        private PlayableAiEconomicLivenessPolicy economy;
        internal AiEconomyPlan EconomyPlan{get;private set;}
        private AiEconomyDecision economyDecision;
        private PlayableAiProductionLivenessPolicy production;
        private PlayableAiResearchLivenessPolicy research;
        private readonly AiTechnologyPlanner technology=new AiTechnologyPlanner();
        private AiTechnologyFunding technologyFunding;
        public AiTechnologyPlan TechnologyPlan{get;private set;}
        private PlayableAiScoutLivenessPolicy scout;
        private readonly AiScoutPlanner scoutPlanner=new AiScoutPlanner();
        private bool relayMap; // Derived from public map geography on every review; no additional save state.
        private int ScoutBudget=>nativeProfile.OpeningPlans?Math.Min(scoutPlanner.ForceBudget,(int)nativeProfile.DifficultyValue(Difficulty,"scoutAssignments")):!relayMap&&!openingExecutor.Air&&!openingExecutor.EarlyGroundPending&&openingExecutor.Capture().Phase==PlayableAiOpeningPhase.Active?0:scoutPlanner.Budget(nativeProfile,nativeConfig.Difficulty,nativeConfig.PersonalitySeed,openingExecutor.ScoutPlan);
        private PlayableAiMissionDefensePolicy mission;
        private readonly PlayableAiMidgameStrategyPolicy midgame;
        private PlayableAiArtillerySupportPolicy artillery;
        private readonly List<PlayableAiTraceRecord> records=new List<PlayableAiTraceRecord>();
        private readonly List<Pending> pendingItems=new List<Pending>();
        private Pending pending=>pendingItems.FirstOrDefault();
        private readonly AiDecisionArbiter arbiter;
        private AiBudgetLedger budget;
        private AiArmyRegistry armies;
        private AiArmyPlanner armyPlanner;
        private readonly AiArmyPlanner flankPlanner;
        private readonly HashSet<int> utilityReserved=new HashSet<int>();
        private AiDefensePlanner defense;
        private AiPhaseCompositionPlanner composition;
        private AiCompositionAssessment compositionAssessment;
        private AiProductionDemand demand=new AiProductionDemand();
        private AiFactoryLaunchCommitments launches=new AiFactoryLaunchCommitments();
        private AiExpansionPlanner expansion;
        private AiExpansionFinancial expansionFinancial;
        private AiInfrastructurePlanner infrastructure;
        internal AiBudgetLedger Budget=>budget;
        private string BudgetTerms=>profile.ProfileId+"@"+profile.Revision;
        internal void ReconcileBudget(PlayableDomain domain)=>domain.ReconcileAiPayments(budget);
        internal void ValidateBudget(PlayableDomain domain)=>ValidateReviewBudget(domain,null);
        internal bool ValidateReviewBudget(PlayableDomain domain,PlayableSnapshot reviewed)
        {
            var intents=pendingItems.Select(x=>x.Intent).ToArray();
            launches.Validate(budget,intents,pendingItems.Select(x=>x.Identity).ToArray(),profile,domain.Tick);
            expansion.ValidateFunding(budget,intents,profile,Generation);
            infrastructure.ValidateFunding(budget,intents,profile,domain.Tick);
            if(!technologyFunding.ValidateAtPublication(domain.TechnologyFundingValidationView(OwnerId,opening.MatchSeed),profile,budget,arbiter,intents,reviewed))
                return false;
            AiStateWire.Require(pendingItems.Where(x=>x.Intent.ReservationId!=null).All(x=>x.PolicyName=="production"||x.PolicyName=="expansion"||x.PolicyName=="infrastructure"||x.Intent.ReservationId.StartsWith(AiTechnologyFunding.Purpose+":",StringComparison.Ordinal)&&(x.PolicyName=="economy"||x.PolicyName=="research")),"unknown reservation policy");
            expansionFinancial.Validate(profile,nativeProfile,budget,arbiter,domain.Tick,opening.MatchSeed,domain.FinancialPublicCatalog,domain.OwnerIds.Count());
            expansionFinancial.ValidateHome(arbiter,domain.FinancialOwnerHome(OwnerId));
            AiEconomicInvestmentPlanner.ValidateDemand(budget,profile,domain.Tick);
            domain.ValidateAiBudget(budget);
            domain.ValidateAiProductionDemand(demand,OwnerId);
            domain.ValidateAiArmies(armies);
            domain.ValidateAiKnowledge(knowledge.Capture());
            return true;
        }
        private int actionLimit;
        private long repeatTicks;
        private Func<long> allocateAction;
        internal void BindActionAllocator(Func<long> allocator){allocateAction=allocator;}
        private long lastScoutOrderTick=-1;
        private long lastDecisionTick,lastScoutTick=-1,lastCommandSequence,ordinal,authorityTick;
        private readonly Action<PlayableAiEvaluationEvent> audit;
        private string lastPolicy;
        private PlayableCommandKind? lastActionKind;

        internal PlayableAiOwnerLoop(PlayableProfile profile,PlayableAiOpeningCompositionState opening,long generation,Action<PlayableAiEvaluationEvent> audit=null)
            :this(profile,opening,generation,audit,null,AiDifficulty.Fighter){}
        internal PlayableAiOwnerLoop(PlayableProfile profile,PlayableAiOpeningCompositionState opening,long generation,Action<PlayableAiEvaluationEvent> audit,AiProfile aiProfile,AiDifficulty aiDifficulty)
        :this(profile,opening,generation,audit,aiProfile,aiDifficulty,false){}
        private PlayableAiOwnerLoop(PlayableProfile profile,PlayableAiOpeningCompositionState opening,long generation,Action<PlayableAiEvaluationEvent> audit,AiProfile aiProfile,AiDifficulty aiDifficulty,bool restoring)
        {
            this.audit=audit;
            nativeProfile=aiProfile??AiProfile.Initial;
            DecisionIntervalTicks=AiProfile.SecondsToTicks(nativeProfile.DifficultyValue(aiDifficulty,"decisionSeconds"),30);
            ObservationDelayTicks=AiProfile.SecondsToTicks(nativeProfile.DifficultyValue(aiDifficulty,"reactionSeconds"),30);
            this.profile=profile??throw new ArgumentNullException(nameof(profile));
            this.opening=opening??throw new ArgumentNullException(nameof(opening));
            if(!PlayableAiOpeningComposition.HasNativeBinding(opening)||!restoring&&opening.ProfileIdentity!=PlayableAiOpeningComposition.ProfileBinding(nativeProfile))throw new ArgumentException("Owner/native opening profile/RNG mismatch.",nameof(opening));
            AiCombatMicroSafety.PrepareExecutionAssets(this.profile);
            OwnerId=opening.OwnerId;doctrine=new AiDoctrinePolicy(opening,generation);composition=new AiPhaseCompositionPlanner(OwnerId,generation,roster){Doctrine=doctrine};openingExecutor=new AiOpeningExecutor(opening,generation){PlayableProfileForObservation=profile};knowledge=new AiKnowledgeTracker(OwnerId,generation);
            nativeConfig=new AiOwnerConfig(OwnerId,aiDifficulty,opening.MatchSeed,nativeProfile);
            arbiter=new AiDecisionArbiter(nativeProfile,aiDifficulty);actionLimit=(int)nativeProfile.DifficultyValue(aiDifficulty,"actionsPerDecision");
            repeatTicks=AiProfile.SecondsToTicks(nativeProfile.DifficultyValue(aiDifficulty,"decision.repeatOrderSeconds"),30);
            Generation=generation;mission=new PlayableAiMissionDefensePolicy(profile,ownerId:OwnerId);midgame=new PlayableAiMidgameStrategyPolicy(profile,OwnerId);artillery=new PlayableAiArtillerySupportPolicy(profile,ownerId:OwnerId);
            budget=new AiBudgetLedger(OwnerId,generation,AiProfile.SecondsToTicks(nativeProfile.Value("economy.reservationExpirySeconds"),30));
            armies=new AiArmyRegistry(OwnerId,generation,nativeProfile,aiDifficulty);
            armyPlanner=new AiArmyPlanner(OwnerId,generation);flankPlanner=new AiArmyPlanner(OwnerId,generation,AiArmyPlanner.FlankPolicy);flankPlanner.Rebind(profile);armyPlanner.Rebind(profile);flankPlanner.Bypass=armyPlanner.Bypass;flankPlanner.OwnsBypassWire=false;doctrine.CombatCountable=id=>!utilityReserved.Contains(id)&&!expansion.ClaimsActor(id)&&!armies.IsScoutMember(id);doctrine.UtilityAvailable=id=>armies.ArmyFor(id)==0||armies.IsScoutMember(id);defense=new AiDefensePlanner(OwnerId,generation);technologyFunding=new AiTechnologyFunding(OwnerId,generation);expansionFinancial=new AiExpansionFinancial(OwnerId,generation);
            expansion=new AiExpansionPlanner(OwnerId);infrastructure=new AiInfrastructurePlanner(OwnerId);
            if(!restoring)expansionFinancial.InitializeNewMatch(profile,nativeProfile,arbiter);
            economy=new PlayableAiEconomicLivenessPolicy(ownerId:OwnerId);research=new PlayableAiResearchLivenessPolicy(ownerId:OwnerId);scout=new PlayableAiScoutLivenessPolicy(ownerId:OwnerId);
            production=new PlayableAiProductionLivenessPolicy(profile:profile,ownerId:OwnerId,catalog:roster);
            if(!restoring)Checkpoint=Capture().BindNativeProfile(nativeProfile,nativeConfig);
        }
        internal long Generation{get;}
        internal AiKnowledgeState CaptureKnowledge()=>knowledge.Capture();
        // Stable publication survives replacement of a detached review owner.
        // Existing subscribers retain this cell, never a chain of former owners.
        private sealed class CheckpointPublication {internal PlayableAiOwnerCheckpoint Value;}
        private CheckpointPublication checkpointPublication=new CheckpointPublication();
        internal PlayableAiOwnerCheckpoint Checkpoint
        {get=>System.Threading.Volatile.Read(ref checkpointPublication.Value);private set=>System.Threading.Volatile.Write(ref checkpointPublication.Value,value);}
        internal void AdoptCheckpointPublication(PlayableAiOwnerLoop original)
        {
            if(original==null||original.OwnerId!=OwnerId||original.Generation!=Generation)throw new ArgumentException("Checkpoint publication owner/generation mismatch.");
            var prepared=Checkpoint;checkpointPublication=original.checkpointPublication;Checkpoint=prepared;
        }
        internal void Deliver(PlayableDomain domain,long humanSequence,bool paused)
        {
            if(!DeliverReady(domain,humanSequence,paused,true))
                domain.Navigation.RoutePort.CancelCommandPreparation(scheduledAi:true);
        }
        internal bool ProductionExpiredOnDelivery {get;private set;}
        internal bool DeliverReady(PlayableDomain domain,long humanSequence,bool paused,bool coverageReady)
        {
            ReconcileBudget(domain);
            bool awaitingRouteBoundary=false;
            ProductionExpiredOnDelivery=false;
            // A path/host wait must not hide ready defense or economy work.
            foreach(var item in DeliveryOrder(domain.Tick))
                if(pendingItems.Contains(item))DeliverSelected(domain,humanSequence,paused,item,coverageReady,ref awaitingRouteBoundary);
            return awaitingRouteBoundary;
        }
        private void DeliverOne(PlayableDomain domain,long humanSequence,bool paused)
        {
            bool awaitingRouteBoundary=false;
            DeliverSelected(domain,humanSequence,paused,pending,true,ref awaitingRouteBoundary);
            if(!awaitingRouteBoundary)domain.Navigation.RoutePort.CancelCommandPreparation(scheduledAi:true);
        }
        private void DeliverSelected(PlayableDomain domain,long humanSequence,bool paused,Pending pending,bool coverageReady,ref bool awaitingRouteBoundary)
        {
            authorityTick=domain.Tick;
            if(!domain.Authorizes(OwnerId)){Stop(domain.Tick);return;}
            if(pending==null)return;
            if(paused){CancelItem(pending,PlayableAiDeliveryStatus.Cancelled,"Runtime paused.");return;}
            if(domain.Outcome!=PlayableMatchOutcome.Playing){CancelItem(pending,PlayableAiDeliveryStatus.Stopped,"Match finished.");return;}
            if(humanSequence!=pending.HumanSequence){CancelItem(pending,PlayableAiDeliveryStatus.Cancelled,"Newer human command has priority.");return;}
            if(domain.Tick<pending.DueTick)return;
            var item=pending;int itemIndex=pendingItems.IndexOf(item);pendingItems.Remove(item);
            var action=item.Action;
            if(domain.Tick>item.Intent.ExpiresTick)
            {
                ProductionExpiredOnDelivery |= item.PolicyName=="production" && AiProfile.BehaviorDifficulty(Difficulty)==AiDifficulty.Veteran;
                Finish(item,0,0,PlayableAiDeliveryStatus.Stale,PlayableCommandStatus.StaleGeneration,"Intent expired before delivery.");
                return;
            }
            if(item.Intent.Conditions?.StartsWith(AiCombatMicroPolicy.PendingRepairHandoff,StringComparison.Ordinal)==true){
                var current=PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)));
                if(!combatMicro.CanYieldPendingRepair(current,profile,nativeProfile,nativeConfig.Difficulty,armies,item.PolicyName,action))
                {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Pending local repair changed before army handoff.");return;}
            }
            if(action.Generation!=Generation||action.PlayerId!=OwnerId||action.Seed!=opening.MatchSeed||action.SourceIdentity!=opening.SourceIdentity||action.ProfileId!=profile.ProfileId||action.ProfileRevision!=profile.Revision||action.SnapshotSequence!=item.SnapshotSequence)
            {
                Finish(item,0,0,PlayableAiDeliveryStatus.Stale,PlayableCommandStatus.StaleGeneration,"Observation binding changed.");return;
            }
            if(item.PolicyName==AiCombatMicroPolicy.Policy)BindCombatMicro(PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId))));
            bool ownsRecipients=item.PolicyName!=AiCombatMicroPolicy.Policy&&
                (MicroReserved(action)||ProtectsCombatReturn(action,domain.CombatExecutionActor,domain.Tick));
            bool preemptMicro=ownsRecipients&&item.Intent.Priority>=2;
            if(ownsRecipients&&!preemptMicro)
            {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Current local micro still owns the recipients.");return;}
            if(item.PolicyName==AiRelayObjectives.DominationPolicy&&!domain.ActiveDominationMission(OwnerId,action.SiteId))
            {
                Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Domination lead changed.");
                return;
            }
            string ownership=armies.Reject(item.Intent);
            if(ownership!=null){Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Rejected,ownership);return;}
            if(!coverageReady&&(Offensive(item)||Technology(item))){pendingItems.Insert(itemIndex,item);return;}
            NavLocation? reinforcementEndpoint=null;
            PlayableAiObservation repairDelivery=null;
            try{
            if(item.PolicyName==AiExplorerRaid.Policy&&
                !AiExplorerRaid.CanDeliver(domain,action,profile,nativeProfile,knowledge.Capture(),armies,Difficulty,RaidReserved))
            {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Explorer raid conditions changed.");return;}
            if(item.PolicyName==AiStrategicFallback.Policy&&action.Kind==PlayableCommandKind.Move&&
                !AiStrategicFallback.CanDeliver(domain,action,profile,knowledge.Capture(),nativeProfile,Difficulty))
            {
                Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Fallback route or defensive situation changed.");
                return;
            }
            var deliveryPlanner=item.PolicyName==AiArmyPlanner.FlankPolicy?flankPlanner:armyPlanner;
            var deliveryMission=deliveryPlanner.Capture();
            if(AiArmyPlanner.IsArmyPolicy(item.PolicyName)&&(deliveryMission.Reason==AiReinforcementPolicy.RegroupReason||
                (action.Kind==PlayableCommandKind.Follow||action.Kind==PlayableCommandKind.Attack||action.Kind==PlayableCommandKind.AttackMove)&&
                armies.CaptureArmy(deliveryMission.ArmyId).Any(a=>action.EntityIds.Any(a.Reinforcements.Contains))))
            {
                var reinforcementView=PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)));
                if (action.Kind is (PlayableCommandKind.Attack or PlayableCommandKind.AttackMove) &&
                    action.SlotId != AiArmyPlanner.DirectReinforcement)
                {
                    var army = armies.CaptureArmy(deliveryMission.ArmyId).Single();
                    var requests = AiTacticalExecutor.ArrivalRouteRequests(reinforcementView, army, profile, action);
                    if (requests.Length > 0)
                        reinforcementView = PlayableAiObservation.From(domain.PlayerSnapshotForDelivery(0, RuntimeStatus.Running,
                            false, new PlayableRuntimeMetrics(0,0,0,0,0), null, opening.MatchSeed, domain.OwnerFor(OwnerId), requests));
                }
                if(!deliveryPlanner.CanDeliverReinforcement(reinforcementView,profile,nativeProfile,armies,action))
                {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Receiving core changed before reinforcement delivery.");return;}
            }
            if(AiArmyPlanner.IsArmyPolicy(item.PolicyName)&&deliveryPlanner.IsPassageFire(action))
            {
                var firingView=PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)));
                if(!deliveryPlanner.PassageFireSafe(firingView,profile,action))
                {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Uncovered firing position changed before delivery.");return;}
            }
            if((AiArmyPlanner.IsArmyPolicy(item.PolicyName)||item.PolicyName==AiDefensePlanner.Policy)&&(action.Kind==PlayableCommandKind.Move||action.Kind==PlayableCommandKind.Follow||AiArmyPlanner.IsGuardDeployment(action)))
            {
                if(AiArmyPlanner.IsArmyPolicy(item.PolicyName)&&action.Kind==PlayableCommandKind.Move&&action.TargetId>0&&!deliveryPlanner.OwnsPassage(action))
                {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Turret passage mission changed before delivery.");return;}
                bool foreignLeader=action.Kind==PlayableCommandKind.Follow&&(armies.ArmyFor(action.TargetId)==0||action.EntityIds.Any(id=>armies.ArmyFor(id)!=armies.ArmyFor(action.TargetId))||armies.Capture().Armies.Single(a=>a.Id==armies.ArmyFor(action.TargetId)).Reinforcements.Contains(action.TargetId));
                bool withdrawal=action.Kind==PlayableCommandKind.Move&&deliveryMission.Phase==AiArmyPhase.Retreating&&deliveryMission.Reason=="withdrawal"&&action.EntityIds.All(id=>armies.ArmyFor(id)==deliveryMission.ArmyId&&!armies.Capture().Armies.Single(a=>a.Id==deliveryMission.ArmyId).Reinforcements.Contains(id));
                bool homeRedirect=AiArmyPlanner.IsArmyPolicy(item.PolicyName)&&action.Kind==PlayableCommandKind.Move&&action.ParentId>0&&
                    deliveryMission.Reason=="withdrawal"&&deliveryMission.Phase is (AiArmyPhase.Regrouping or AiArmyPhase.Retreating)&&
                    armies.CaptureArmy(deliveryMission.ArmyId).Any(a=>action.EntityIds.All(a.Reinforcements.Contains));
                withdrawal|=homeRedirect||action.Kind==PlayableCommandKind.Move&&
                    (deliveryMission.Reason==AiReinforcementPolicy.RegroupReason||item.PolicyName==AiDefensePlanner.Policy&&AiDefensePlanner.RecoveryOrder(action));
                if(AiArmyPlanner.IsArmyPolicy(item.PolicyName)&&deliveryPlanner.OwnsPendingRepairReturn(action,item.LocalActionId))
                {
                    repairDelivery=PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)));
                    if(!deliveryPlanner.CanDeliverRepairReturn(repairDelivery,profile,nativeProfile,armies,action,item.LocalActionId))
                    {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Repair return certificate changed before delivery.");return;}
                    withdrawal=true;
                }
                string rejection=foreignLeader?"leader registry changed":deliveryPlanner.OwnsPassage(action)?domain.TurretPassageRejection(action,nativeProfile,nativeConfig.Difficulty,knowledge.Capture(),deliveryPlanner.Bypass.For(deliveryMission.ArmyId),deliveryPlanner.ReadyTowerMemo):homeRedirect?domain.WithdrawingReinforcementMoveRejection(action,knowledge.Capture()):domain.ArmyMoveRejection(action,withdrawal);
                if(rejection!=null){Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,rejection==AiArmyPlanner.InvalidApproach?rejection:"Current observed army path rejected: "+rejection+".");return;}
            }
            if (item.PolicyName == ProducerRallyPolicy && action.SlotId != PlayableDomain.ClearAiRallySlot)
            {
                var live = PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)));
                var currentMission = armyPlanner.Capture();
                bool valid;
                if(action.TargetId==0)
                {
                    bool dispatch=action.Kind==PlayableCommandKind.AttackMove;
                    var factoryId=dispatch?action.ParentId:action.EntityIds.Single();
                    var factory=live.Buildings.FirstOrDefault(b=>b.Id==factoryId);
                    var point=AiPositionDevelopmentPlanner.DefensiveFactoryRally(live,profile,nativeProfile,
                        knowledge.Capture(),factory,AiTacticalExecutor.ObservedGroundGeometry(live,profile));
                    valid=point.HasValue&&point.Value.Equals(action.Target)&&(!dispatch||
                        factory.PrivateState?.HasRally==true&&factory.Rally.Equals(action.Target)&&
                        !factory.PrivateState.PendingRally.HasValue&&action.EntityIds.All(id=>
                            live.Entities.Any(u=>u.Id==id&&CanStageAtFactory(live,u,factory,action.Target))));
                }
                else valid=AiDefensePlanner.Threats(live,profile).Length==0&&live.Vision?.IsVisible(action.Target)==true&&
                    armyPlanner.Active&&currentMission.TargetId==action.TargetId&&
                    currentMission.Phase is (AiArmyPhase.Advancing or AiArmyPhase.Engaging or AiArmyPhase.Staging);
                if (!valid)
                {
                    Finish(item, 0, domain.Tick, PlayableAiDeliveryStatus.Cancelled, PlayableCommandStatus.Cancelled,
                        "Producer rally no longer supports a live mission.");
                    return;
                }
            }
            if (AiArmyPlanner.IsArmyPolicy(item.PolicyName) && action.Kind == PlayableCommandKind.AttackMove &&
                action.SlotId == AiArmyPlanner.DirectReinforcement && !(reinforcementEndpoint = domain.ReinforcementEndpoint(action, knowledge.Capture())).HasValue)
            {
                Finish(item, 0, domain.Tick, PlayableAiDeliveryStatus.Rejected, PlayableCommandStatus.Rejected,
                    "The direct reinforcement path changed.");
                return;
            }
            if((AiArmyPlanner.IsArmyPolicy(item.PolicyName)||item.PolicyName==AiDefensePlanner.Policy&&AiDefensePlanner.RecoveryOrder(action))&&
                action.Kind==PlayableCommandKind.AttackMove&&!domain.ArmyDestinationObservedFree(action))
            {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,AiArmyPlanner.InvalidApproach);return;}
            if(item.PolicyName==AiCombatMicroPolicy.Policy)
            {
                string rejection=domain.CombatMicroRejection(action,combatMicro.PendingPhase,knowledge.Capture(),nativeProfile,nativeConfig.Difficulty,combatMicro);
                if(rejection!=null){Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,rejection);return;}
            }
            }catch(ObservedPathPending){pendingItems.Insert(0,item);return;}

            // Pending tactical proposals can become redundant during their reaction delay.
            // Check the actual owner projection before allocating a command sequence.
            if(Tactical(action))
            {
                var delivery=repairDelivery??PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)));
                var recipients=delivery.Entities.Where(u=>u.Owner==delivery.Owner&&u.Health>0&&action.EntityIds.Contains(u.Id)).ToArray();
                if(item.Scout&&action.Kind==PlayableCommandKind.Attack&&
                    !scoutPlanner.CanDeliverAttack(delivery,profile,nativeProfile,armies,action))
                {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Scout contact no longer fits its health budget.");return;}
                if(item.PolicyName==AiDefensePlanner.Policy&&AiDefensePlanner.RecoveryOrder(action)&&
                    !defense.OwnsRecoveryOrder(delivery,armies,action))
                {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Defense recovery group changed before delivery.");return;}
                if(item.PolicyName==AiDefensePlanner.Policy&&action.Kind==PlayableCommandKind.Stop&&
                    (recipients.Length!=1||!AiTacticalExecutor.IsCurrentAppliedDefenseAssemblyOrder(delivery,recipients[0],records)))
                {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Defense assembly order changed before its safety Stop was due.");return;}
                if(recipients.Length==action.EntityIds.Count&&recipients.Length>0&&recipients.All(u=>SameOrder(action,u,item.PolicyName,item.PolicyName==AiArmyPlanner.FlankPolicy?flankPlanner.HasAppliedOrder:armyPlanner.HasAppliedOrder,OwnerId,Generation)))
                {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Effective tactical order already matches at delivery.");return;}
            }
            if(!CombatAttentionAllows(domain,item,itemIndex))return;
            if(item.PolicyName==AiOrbitalPolicy.Policy&&(action.Kind==PlayableCommandKind.UseOrbital||action.Kind==PlayableCommandKind.ChooseOrbital))
            {
                var live=PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)));
                if(!AiOrbitalPolicy.CanDeliver(live,profile,nativeProfile,knowledge.Capture(),action,point=>arbiter.LastOrbitalScan(point,AiOrbitalPolicy.ScanRadius(profile))))
                {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Orbital opportunity changed before delivery.");return;}
            }
            if(action.Kind==PlayableCommandKind.BuildAt&&AiEconomicInvestmentPlanner.MixAction(action.BuildingKind))
            {
                var live=PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)),Difficulty);
                var rejection=action.UnitKind==PlayableEntityKind.Skat&&action.BuildingKind==PlayableBuildingKind.Hangar
                    ? (SkatHangarOpportunity(live)?null:"Repair support prerequisites changed.")
                    : FundedOpeningRecovery(live,action,item.Intent.Credits)?null:AiEconomicInvestmentPlanner.MixRejection(live,profile,nativeProfile,action.BuildingKind,action.SiteId,groundKind:action.UnitKind,
                        fundedFactoryConversion:item.PolicyName=="infrastructure"&&infrastructure.IsRefineryToFactoryBuild(action));
                if(rejection!=null){Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,rejection);return;}
            }
            if(item.PolicyName=="infrastructure"&&action.Kind==PlayableCommandKind.SellBuilding&&
                infrastructure.Capture().SourceKind==PlayableBuildingKind.Refinery)
            {
                var live=PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)),Difficulty);
                bool secondFactory=action.BuildingKind==PlayableBuildingKind.Factory;
                var capacity=secondFactory?demand.Assess(live,profile,nativeProfile,budget.Available,roster,action.UnitKind):null;
                bool outpost=secondFactory&&expansionFinancial.HasOutpostProspect(live,profile,nativeProfile,arbiter,expansion);
                if(!AiInfrastructurePlanner.CanSellRefinery(live,profile,nativeProfile,action,budget.Available,capacity,outpost,
                    missingGroundLine:secondFactory&&doctrine.NeedsGroundFactory(live,profile)))
                {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Refinery replacement no longer supports the live economy.");return;}
            }
            if(action.Kind==PlayableCommandKind.BuildAt&&action.BuildingKind==PlayableBuildingKind.GaussTower||
                item.PolicyName=="infrastructure"&&action.Kind==PlayableCommandKind.SellBuilding&&TerritoryRules.ArmedDefense(infrastructure.Capture().SourceKind))
            {
                var live=PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)));
                bool rejected=action.Kind==PlayableCommandKind.BuildAt?
                    AiPositionDevelopmentPlanner.PreferSentry(live,profile,nativeProfile,knowledge.Capture(),action.SiteId):
                    AiPositionDevelopmentPlanner.Retrofit(live,profile,nativeProfile,knowledge.Capture(),nativeConfig.Difficulty,budget.Available)?.EntityIds.SingleOrDefault()!=action.EntityIds.Single();
                if(rejected)
                {Finish(item,0,domain.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Defensive composition or coverage changed before delivery.");return;}
            }
            NavLocation? repairOrigin=item.PolicyName==AiCombatMicroPolicy.Policy&&combatMicro.PendingPhase==AiCombatMicroPhase.Repair
                ?domain.CombatExecutionActor(action.EntityIds[0])?.Location:null;
            IDisposable commandBoundary=null;
            if(domain.NonblockingNavigationPreparation&&domain.Navigation.HasCertifiedHost&&
                PlayableDomain.UsesPreparedTacticalCommand(action.Kind))
            {
                try{commandBoundary=domain.Navigation.RoutePort.TryAcquireCommandPreparation(
                    domain.NavigationResultPreparationCancelled,scheduledAi:true);}
                catch{pendingItems.Insert(itemIndex,item);throw;}
                if(commandBoundary==null){
                    pendingItems.Insert(itemIndex,item);
                    awaitingRouteBoundary=true;
                    return;
                }
            }
            long sequence=0;
            PlayableCommand command;
            PlayableCommandStatus status;string message;
            try{
                using(commandBoundary){
                    sequence=domain.AllocateAiSequence();lastCommandSequence=sequence;
                    command=new PlayableCommand(action.Generation,sequence,action.PlayerId,action.Kind,action.CopyEntityIds(),action.Target,
                        siteId:action.SiteId,slotId:action.SlotId,buildingKind:action.BuildingKind,parentId:action.ParentId,targetId:action.TargetId,
                        productionOrderId:action.ProductionOrderId,unitKind:action.UnitKind,researchKind:action.ResearchKind,origin:PlayableOrderOrigin.Ai,source:action.SourceIdentity,jobId:action.ActionId,actionId:action.ActionId);
                    bool localCombatMove = item.PolicyName == AiCombatMicroPolicy.Policy &&
                        (combatMicro.PendingPhase is AiCombatMicroPhase.Withdraw or AiCombatMicroPhase.Resume ||
                            AiCombatMicroPolicy.CerberusManeuver(combatMicro.PendingPhase));
                    if (reinforcementEndpoint.HasValue) command = command.WithMoveDestination(reinforcementEndpoint.Value);
                    status=localCombatMove||reinforcementEndpoint.HasValue?domain.ApplyLocalCombatMove(command,out message):domain.Apply(command,out message);
                }
            }
            catch(Exception ex){
                if(ex is PlayableDomain.TacticalCommitFailure committed&&committed.Phase==PlayableDomain.TacticalCommitPhase.Committed){
                    // The accepted replacement survives a failed postcommit observer.
                    if(preemptMicro){var secondary=PreemptCombatMicro(action);if(secondary!=null)PlayableDomain.PreserveTacticalSecondary(ex,secondary);}
                    try{Finish(item,sequence,domain.Tick,PlayableAiDeliveryStatus.Rejected,PlayableCommandStatus.Rejected,ex.ToString());}
                    catch(Exception secondary){PlayableDomain.PreserveTacticalSecondary(ex,secondary);}
                }else Finish(item,sequence,domain.Tick,PlayableAiDeliveryStatus.Rejected,PlayableCommandStatus.Rejected,ex.ToString());
                throw;
            }
            if (item.PolicyName == ProducerRallyPolicy && action.Kind == PlayableCommandKind.SetRally && status == PlayableCommandStatus.Accepted)
            {
                combatAttention.Charge(domain.Tick, nativeProfile, nativeConfig.Difficulty, false);
                // The owner applied the placement intent. Native rally admission
                // owns the subsequent route result and publishes its own receipt.
                Finish(item, sequence, domain.Tick, PlayableAiDeliveryStatus.Applied, status, message);
                return;
            }
            if(status==PlayableCommandStatus.Applied)
            {
                Exception failure=preemptMicro?PreemptCombatMicro(action):null;
                void Attempt(Action operation){try{operation();}catch(Exception error){if(failure==null)failure=error;else PlayableDomain.PreserveTacticalSecondary(failure,error);}}
                Attempt(()=>combatAttention.Charge(domain.Tick,nativeProfile,nativeConfig.Difficulty,item.PolicyName==AiCombatMicroPolicy.Policy));
                #if UNITY_INCLUDE_TESTS
                if(item.PolicyName==AiCombatMicroPolicy.Policy)IsolatedRotationAppliedForTests?.Invoke(action,combatMicro.PendingPhase,domain.Tick);
#endif
                if(item.PolicyName==AiCombatMicroPolicy.Policy)Attempt(()=>combatMicro.Applied(action,sequence,domain.Tick,item.Identity,repairOrigin));
                Attempt(()=>domain.BindAiRepairPayment(action,item.Identity));
                Attempt(()=>domain.RecordBotCameraActivity(command));
                if(EconomyContinuity&&item.PolicyName=="production"&&
                    action.Kind is not (PlayableCommandKind.QueueSkat or PlayableCommandKind.QueueLeviathan or PlayableCommandKind.QueueCerberus or PlayableCommandKind.QueueIgla)&&AiRosterCatalog.IsProduction(action.Kind))
                    Attempt(()=>EnableRepeatProduction(domain,item));
                // Preserve command cadence as a separate receipt clock, never intel success.
                if(item.Scout&&item.Action.Kind==PlayableCommandKind.Move)lastScoutOrderTick=domain.Tick;
                Attempt(()=>budget.ObserveBank(domain.AiLiquidCredits(OwnerId)));
                Attempt(()=>Finish(item,sequence,domain.Tick,PlayableAiDeliveryStatus.Applied,status,message,domain.AiCommandPaid(action)));
                if(failure!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                return;
            }

            budget.ObserveBank(domain.AiLiquidCredits(OwnerId));
            Finish(item,sequence,domain.Tick,PlayableAiDeliveryStatus.Rejected,status,message,domain.AiCommandPaid(action));
        }
        internal sealed class ReviewCloneInput
        {
            private readonly ArraySegment<byte> bytes;private readonly PlayableProfile profile;private readonly AiProfile native;
            private readonly long generation,tick;private readonly int seed;private readonly AiTeamAssignment assignment;
            internal ReviewCloneInput(ArraySegment<byte> bytes,PlayableProfile profile,AiProfile native,long generation,int seed,long tick,AiTeamAssignment assignment)
            {this.bytes=bytes;this.profile=profile;this.native=native;this.generation=generation;this.seed=seed;this.tick=tick;this.assignment=assignment;}
            internal PlayableAiOwnerLoop Restore()
            {
                using(var stream=new System.IO.MemoryStream(bytes.Array,bytes.Offset,bytes.Count,false,true))
                using(var reader=new System.IO.BinaryReader(stream)){
                    var clone=ReadState(reader,profile,native,generation,seed,tick,reviewClone:true);
                    if(stream.Position!=stream.Length)throw new InvalidOperationException("Trailing owner review state.");
                    clone.BindTeamAssignment(CopyReviewAssignment(assignment));return clone;
                }
            }
        }
        private static AiTeamAssignment CopyReviewAssignment(AiTeamAssignment value)=>value==null?null:new AiTeamAssignment{
            TargetId=value.TargetId,SecondaryTargetId=value.SecondaryTargetId,Helping=value.Helping,WaitUntilTick=value.WaitUntilTick,Reason=value.Reason,Victory=value.Victory,VictoryDraws=value.VictoryDraws,
            RelaySite=value.RelaySite,RelayDeparture=value.RelayDeparture,
            DeniedSites=new HashSet<int>(value.DeniedSites)};
        internal ReviewCloneInput CaptureReviewInput(long tick)=>new ReviewCloneInput(WorldWire.PackReviewBuffer(WriteState),profile,nativeProfile,Generation,opening.MatchSeed,tick,CopyReviewAssignment(teamAssignment));
        internal PlayableAiOwnerLoop CreateReviewClone(long tick)=>CaptureReviewInput(tick).Restore();
        internal void UnitLost(int unit, long tick)
        {
            if (!armies.RemoveLostMember(unit, out var disbanded)) return;
            if (disbanded != 0)
            {
                // An empty mission cannot own a callback. A surviving army keeps
                // its scheduled action and ordinary delivery checks every recipient.
                string policy = armyPlanner.ArmyId == disbanded ? AiArmyPlanner.Policy :
                    flankPlanner.ArmyId == disbanded ? AiArmyPlanner.FlankPolicy :
                    defense.ArmyId == disbanded ? AiDefensePlanner.Policy : null;
                if (policy != null)
                {
                    var item = pendingItems.Find(p => p.PolicyName == policy);
                    if (item != null)
                    {
                        authorityTick = tick;
                        pendingItems.Remove(item);
                        Finish(item,0,tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,
                            "The army lost its last member.");
                    }
                    armyPlanner.ReconcileRegistry(armies,tick,"army lost its last member");
                    flankPlanner.ReconcileRegistry(armies,tick,"army lost its last member");
                    defense.ReconcileRegistry(armies);
                }
            }
            Checkpoint = Capture().BindNativeProfile(nativeProfile,nativeConfig);
        }

        // Only current own-unit membership crosses back from the world. Decisions
        // remain bound to their original fog-safe observation and normal delivery guards.
        internal void ReconcileReviewMembership(PlayableDomain current,PlayableOwner owner)
        {
            var live=current.LivingReviewRecipients(owner);
            authorityTick=current.Tick;
            foreach(var item in pendingItems.Where(p=>p.Action.EntityIds.Any(id=>!live.Contains(id))&&Tactical(p.Action)).ToArray())
            {pendingItems.Remove(item);Finish(item,0,current.Tick,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Observed recipients are no longer alive.");}
            armies.ObserveMembership(current.FinancialOwnerId(owner),current.Navigation.Generation,live);
            armyPlanner.ReconcileRegistry(armies,current.Tick);flankPlanner.ReconcileRegistry(armies,current.Tick);defense.ReconcileRegistry(armies);
            Checkpoint=Capture().BindNativeProfile(nativeProfile,nativeConfig);
        }
        internal bool MergeReviewBudget(AiBudgetState initial,AiBudgetState current,long tick)
        {
            if(!expansionFinancial.ReviewClocksCurrent(budget,arbiter,tick))return false;
            if(!AiBudgetLedger.TryMergeReview(initial,budget.Capture(),current,tick,out var merged))return false;
            budget=merged;Checkpoint=Capture().BindNativeProfile(nativeProfile,nativeConfig);return true;
        }
        internal bool NewReviewIntentsExpired(long observationTick,long deliveryTick)
        {
            bool expired=false;
            foreach(var item in pendingItems)
            {
                if(item.ObservationTick!=observationTick)continue;
                if(item.Intent.ExpiresTick>=deliveryTick)return false;
                expired=true;
            }
            return expired;
        }
        internal void ReconcileReviewClocks(long tick)=>expansionFinancial.ReconcileReviewClocks(budget,arbiter,tick);
        internal long StartupReviewTick=>DecisionIntervalTicks;
        internal AiDifficulty Difficulty=>nativeConfig.Difficulty;
        internal double IncomeMultiplier=>nativeProfile.IncomeMultiplier(Difficulty);
        internal bool RelayShareDue(long tick)=>tick%DecisionIntervalTicks==0;
        internal PlayableAiOwnerLoop CreateStartupWarmup()=>new PlayableAiOwnerLoop(profile,
            PlayableAiOpeningComposition.Initialize(opening.MatchSeed,OwnerId,aiProfile:nativeProfile,difficulty:nativeConfig.Difficulty),
            Generation,null,nativeProfile,nativeConfig.Difficulty);
        internal AiArmyRegistryState ArmyState=>armies.Capture();
        internal AiProfile TeamProfile=>nativeProfile;
        private AiTeamAssignment teamAssignment;
        private readonly AiVictoryEpisode victory=new AiVictoryEpisode();
        internal bool NeedsVictorySearch=>victory.Ready>=0;
        internal NavPoint[] KnownVictoryOutposts=>NeedsVictorySearch?Array.Empty<NavPoint>():knowledge.Capture().Contacts
            .Where(c=>c.Building&&(PlayableBuildingKind)c.Kind==PlayableBuildingKind.Outpost).Select(c=>c.Position).ToArray();
        internal void BindTeamAssignment(AiTeamAssignment assignment){teamAssignment=assignment;armyPlanner.TeamAssignment=assignment;flankPlanner.TeamAssignment=assignment==null?null:new AiTeamAssignment{TargetId=assignment.SecondaryTargetId,Helping=assignment.SecondaryTargetId>0,Reason=assignment.SecondaryTargetId>0?"allied secondary defense":"independent second direction"};expansion.TeamDeniedSites=assignment?.DeniedSites;}
        internal AiTeamPublication PublishTeam(PlayableAiObservation o)
        {
            using var measured=PerformanceProfile.Measure(ProfileStage.TeamPublish);
            var homeThreats=AiDefensePlanner.Threats(o,profile);
            bool homeThreatened=homeThreats.Length>0;
            bool canExpand=!expansionFinancial.BootstrapActive(arbiter)&&!homeThreatened;
            var intel=knowledge.Capture();
            // Publish only voluntary objectives, never the private balance/queues.
            var sites=RequestedTeamSites(o,intel,canExpand);
            return TeamPublication(o.Participants.Count==0?(int)o.Owner:o.Team,o.Tick,AiOpponentSelector.Assess(o,profile,nativeProfile,armyPlanner.Capture().TargetId),sites,homeThreats.Select(t=>t.Id).OrderBy(id=>id).ToArray(),o.Domination);
        }
        internal AiTeamPublication PublishTeam(AiTeamPublicationObservation observation)
        {
            using var measured=PerformanceProfile.Measure(ProfileStage.TeamPublish);
            var o=PlayableAiObservation.From(observation.DefenseSnapshot);
            return TeamPublication(o.Participants.Count==0?(int)o.Owner:o.Team,o.Tick,Array.Empty<AiOpponentAssessment>(),Array.Empty<int>(),AiDefensePlanner.Threats(o,profile).Select(t=>t.Id).OrderBy(id=>id).ToArray(),o.Domination);
        }
        private AiTeamPublication TeamPublication(int team,long tick,AiOpponentAssessment[] targets,int[] sites,int[] threats,PlayableDominationSnapshot? domination)
        {
            var active=expansion.Capture();
            return new AiTeamPublication{Owner=OwnerId,Team=team,Tick=tick,Mission=armyPlanner.Capture(),Targets=targets,
                RelayBids=arbiter.RelayAssault(tick).Bids,RelaySeconds=domination is PlayableDominationSnapshot d&&d.Rising&&d.LeadingTeam!=team?d.SecondsToVictory:0,
                ExpansionSite=active.SiteId,ExpansionExpires=active.ExpiresTick,RequestedSites=sites,Victory=victory,
                MinimumVictoryForce=AiVictoryBid.TankForce(profile,nativeProfile)*nativeProfile.Value("victoryConversion.minimumTankEquivalent"),ThreatTargets=threats,HomeThreatened=threats.Length>0};
        }

        private int[] RequestedTeamSites(PlayableAiObservation o,AiKnowledgeState intel,bool canExpand)
        {
            // All predicates read this detached observation. Reject ineligible sites
            // before the full nearest-safe-site/remote-territory calculation; retain
            // the same filters, actor checks and final ordering.
            return o.Sites.Where(s=>canExpand&&s.CenterId==0&&!s.Contested&&AiIncomeSiteSelection.Available(s,o)&&
                (s.Site.Kind==PlayableBuildingKind.Mine||s.Site.Kind==PlayableBuildingKind.Outpost||s.Site.Kind==PlayableBuildingKind.RelayTower&&!o.Domination.HasValue)&&TerritoryRules.Income(profile,s.Site.Kind)>0&&o.Credits>=TerritoryRules.Cost(profile,s.Site.Kind)&&
                AiIncomeSiteSelection.TerritoryAllowed(o,profile,nativeProfile,intel,s)&&AiIncomeSiteSelection.SiteSafe(o,profile,intel,s))
                .Where(s=>o.Entities.Any(u=>u.Owner==o.Owner&&u.Kind==PlayableEntityKind.Explorer&&u.Health>0&&!u.Moving&&u.CurrentOrder==null&&armies.ArmyFor(u.Id)==0&&!pendingItems.Any(i=>i.Action.EntityIds.Contains(u.Id))&&
                    o.RouteProofs.Any(r=>r.UnitId==u.Id&&r.TargetId==s.Site.Id&&r.Kind==PlayableRouteTargetKind.PublicObjective)))
                .OrderBy(s=>o.Entities.Where(u=>u.Owner==o.Owner&&u.Kind==PlayableEntityKind.Explorer&&u.Health>0).Select(u=>AiOpponentSelector.Distance(u.Position,s.Site.Position)).DefaultIfEmpty(double.MaxValue).Min()).ThenBy(s=>s.Site.Id).Select(s=>s.Site.Id).ToArray();
        }

        internal Func<int,NavPoint,bool> RejectedDominationApproaches(long tick)=>arbiter.RejectedDominationApproaches(tick);
        internal bool NeedsArmyRoutes(long tick)=>(pendingItems.Any(Technology))||defense.Active&&(pendingItems.Any(Offensive)||technologyFunding.HasHold(budget))||tick-lastDecisionTick>=DecisionIntervalTicks||
            armies.HasReinforcements&&records.Any(r=>AiArmyPlanner.IsArmyPolicy(r.Policy)&&r.Status==PlayableAiDeliveryStatus.Applied&&
                (r.Kind==PlayableCommandKind.Attack||r.Kind==PlayableCommandKind.AttackMove)&&r.ApplicationTick==tick-1);
        internal bool NeedsTerritorialRoutes=>openingExecutor.EarlyGroundPending&&openingExecutor.AllowsPressure||armyPlanner.TerritorialGuard||composition.Capture().Phase!=AiGamePhase.Early&&
            (!openingExecutor.InitialAttackPending||openingExecutor.Capture().Phase!=PlayableAiOpeningPhase.Active);
        internal bool NeedsDefenseRoutes(PlayableSnapshot snapshot)=>(!defense.EmergencyObserved||technologyFunding.HasHold(budget)||pendingItems.Any(Offensive))&&AiDefensePlanner.Threats(PlayableAiObservation.From(snapshot),profile).Length>0;
        private int LocalMinePreparation(PlayableAiObservation o)
        {
            int site=expansion.PreferredMineSite;
            return site>0&&(o.Credits>=TerritoryRules.Cost(profile,PlayableBuildingKind.Mine)||
                expansionFinancial.ActiveSite(arbiter)==site)?site:0;
        }
        private static bool NeedsFirstDuelSurvey(PlayableAiObservation o,AiKnowledgeState intel)
        {
            if(o.Participants.Count!=2)return false;
            var starts=o.PublicScoutObjectives.Where(g=>g.Role==PlayablePublicScoutObjectiveRole.PossibleEnemyStart).ToArray();
            return starts.Length==1&&starts[0].Reachable&&
                !intel.Areas.Any(a=>a.AreaId==starts[0].SiteId&&a.ActuallyCoveredTick>=0)&&
                !intel.Contacts.Any(c=>c.Building&&c.Kind==(int)PlayableBuildingKind.Headquarters&&o.IsHostile(c.Owner));
        }
        private const string ProducerRallyPolicy = "producer-rally";

        private bool CanStageAtFactory(PlayableAiObservation o,PlayableEntitySnapshot unit,PlayableBuildingSnapshot factory,NavPoint point)
        {
            return unit.Owner==o.Owner&&!PlayableUnitRules.Aircraft(unit.Kind)&&AiReinforcementPolicy.Available(unit)&&
                unit.OrderStamp==null&&unit.TargetId==0&&AiReinforcementPolicy.Settled(unit)&&armies.ArmyFor(unit.Id)==0&&
                !utilityReserved.Contains(unit.Id)&&!expansion.ClaimsActor(unit.Id)&&
                AiOpponentSelector.Distance(unit.Position,FactoryReleaseRules.Exit(profile,factory.Position,factory.Heading,unit.Kind))<=profile.DefaultRallyDistance&&
                AiOpponentSelector.Distance(unit.Position,point)>profile.Navigation.ArrivalSlotSpacing&&
                AiTacticalExecutor.SafePath(o,unit.Position,new[]{point},PlayableUnitRules.Radius(profile,unit.Kind),profile);
        }

        private PlayableAiAction PlanProducerRally(PlayableAiObservation observation)
        {
            var producers = observation.Buildings.Where(b => b.Owner == observation.Owner && b.Health > 0 &&
                b.Phase == ConstructionPhase.Ready && b.PrivateState != null &&
                b.Kind is (PlayableBuildingKind.Factory or PlayableBuildingKind.Hangar)).ToArray();
            var threatened = AiDefensePlanner.Threats(observation, profile).Length > 0;
            var groundRally = threatened || raidPreparation?.LocalProduction==true ? null : armyPlanner.ReinforcementRally(observation, profile, nativeProfile, armies, aircraft: false);
            var airRally = threatened ? null : armyPlanner.ReinforcementRally(observation, profile, nativeProfile, armies, aircraft: true);
            var chosenGround = RallyProducer(PlayableBuildingKind.Factory, groundRally);
            var chosenAir = RallyProducer(PlayableBuildingKind.Hangar, airRally);

            PlayableAiAction dispatch=null;
            NavGeometry geometry=null;
            AiKnowledgeState intel=null;
            foreach (var b in producers.OrderByDescending(b=>b.Id==chosenGround||b.Id==chosenAir).ThenBy(b=>b.Id))
            {
                bool mission=b.Id==chosenGround||b.Id==chosenAir;
                NavPoint? desired=b.Id==chosenGround?groundRally:b.Id==chosenAir?airRally:null;
                if(!mission&&b.Kind==PlayableBuildingKind.Factory&&!b.BoostSelling)
                    desired=AiPositionDevelopmentPlanner.DefensiveFactoryRally(observation,profile,nativeProfile,
                        intel??=knowledge.Capture(),b,geometry??=AiTacticalExecutor.ObservedGroundGeometry(observation,profile));
                if(!desired.HasValue)
                {
                    if(b.PrivateState.HasRally||b.PrivateState.PendingRally.HasValue)return Action(b,null,0);
                    continue;
                }
                if(Nullable.Equals(b.PrivateState.PendingRally,desired)||
                    b.PrivateState.HasRally&&b.Rally.Equals(desired.Value)&&!b.PrivateState.PendingRally.HasValue)
                {
                    if(!mission&&dispatch==null&&b.PrivateState.HasRally&&!b.PrivateState.PendingRally.HasValue)
                    {
                        var recruits=observation.Entities.Where(u=>CanStageAtFactory(observation,u,b,desired.Value))
                            .Select(u=>u.Id).OrderBy(id=>id).ToArray();
                        if(recruits.Length>0)
                            dispatch=new PlayableAiAction(1,OwnerId,observation.ProfileId,observation.ProfileRevision,Generation,
                                observation.SnapshotSequence,PlayableCommandKind.AttackMove,recruits,desired.Value,
                                parentId:b.Id,seed:observation.Seed,sourceIdentity:opening.SourceIdentity);
                    }
                    continue;
                }
                return Action(b,desired,mission?armyPlanner.Capture().TargetId:0);
            }
            return dispatch;

            int RallyProducer(PlayableBuildingKind kind, NavPoint? point)
            {
                if (!point.HasValue) return 0;
                return producers.Where(b => b.Kind == kind && !b.BoostSelling &&
                    (kind != PlayableBuildingKind.Hangar ||
                        (b.PrivateState.Orders.FirstOrDefault()?.Kind == PlayableEntityKind.Hawk ||
                         b.QueueCount == 0 && b.PrivateState.Repeat && b.PrivateState.RepeatKind == PlayableEntityKind.Hawk) &&
                         AiTacticalExecutor.SafePathForUnit(observation, b.Position, new[] { point.Value }, profile.HawkRadius, profile, true)))
                    .OrderByDescending(b => b.QueueCount > 0 || b.PrivateState.Repeat)
                    .ThenBy(b => AiOpponentSelector.Distance(b.Position, point.Value)).ThenBy(b => b.Id)
                    .Select(b => b.Id).FirstOrDefault();
            }

            PlayableAiAction Action(PlayableBuildingSnapshot b, NavPoint? point,int missionTarget) => new PlayableAiAction(
                1, OwnerId, observation.ProfileId, observation.ProfileRevision, Generation, observation.SnapshotSequence,
                PlayableCommandKind.SetRally, new[] { b.Id }, point.GetValueOrDefault(),
                slotId: point.HasValue ? 0 : PlayableDomain.ClearAiRallySlot, targetId: missionTarget,
                seed: observation.Seed, sourceIdentity: opening.SourceIdentity);
        }

        private static bool Offensive(Pending p)=>AiArmyPlanner.IsArmyPolicy(p.PolicyName)||p.PolicyName=="artillery"||p.PolicyName=="expansion";
        private static bool Technology(Pending p)=>p.PolicyName=="research"||p.Action.Kind==PlayableCommandKind.BuildAt&&p.Action.BuildingKind==PlayableBuildingKind.ScientificCenter;
        internal bool CanFundTechnology(PlayableAiObservation o,bool urgentRepair,bool essentialScale)
        {
#if UNITY_INCLUDE_TESTS
            if(FundingReadbacksEnabledFor("CanFundTechnology"))
            {
                bool emergency=TechnologyEmergency(o);bool? missingOpening=null;
                bool allowed=!emergency&&!urgentRepair&&!essentialScale&&!(bool)(missingOpening=openingExecutor.MissingEssentialEconomy(o,nativeProfile));
                FundingReadback("CanFundTechnology",new{Emergency=emergency,UrgentRepair=urgentRepair,EssentialScale=essentialScale,MissingOpeningEconomy=missingOpening,Allowed=allowed});
                return allowed;
            }
#endif
            return !TechnologyEmergency(o)&&!urgentRepair&&!essentialScale&&!openingExecutor.MissingEssentialEconomy(o,nativeProfile);
        }
        private bool TechnologyEmergency(PlayableAiObservation o)
        {
#if UNITY_INCLUDE_TESTS
            var threats=AiDefensePlanner.Threats(o,profile);bool? covered=threats.Length>0?defense.CoversTechnologyThreats(o,profile,nativeProfile,armies,records):(bool?)null;
            bool emergency=threats.Length>0&&!covered.Value;
            if(FundingReadbacksEnabledFor("TechnologyEmergency"))FundingReadback("TechnologyEmergency",new{ThreatIds=threats.Select(t=>t.Id).ToArray(),Coverage=covered.HasValue?(covered.Value?"covered":"uncovered"):"no-threats/not-evaluated",Emergency=emergency});
            return emergency;
#else
            return AiDefensePlanner.Threats(o,profile).Length>0&&!defense.CoversTechnologyThreats(o,profile,nativeProfile,armies,records);
#endif
        }
#if UNITY_INCLUDE_TESTS
        private void FundingReadback(string stage,object data)
        {if(FundingReadbacksEnabledFor(stage))CurrentSafeFundingReadbackForTests(JsonConvert.SerializeObject(new{Owner=OwnerId,Tick=authorityTick,Stage=stage,Data=data}));}
        private bool FundingReadbacksEnabledFor(string stage)=>FundingReadbacksEnabled&&(CurrentSafeFundingStageFilterForTests==null||CurrentSafeFundingStageFilterForTests(OwnerId,stage));
        private bool FundingReadbacksEnabled=>CurrentSafeFundingReadbackForTests!=null&&(CurrentSafeFundingOwnerFilterForTests==null||CurrentSafeFundingOwnerFilterForTests==OwnerId);
#endif
        private AiHeadquartersRace HeadquartersRace(PlayableAiObservation o,PlayableEntitySnapshot[] threats) =>
            threats.Length==0?null:AiHeadquartersRace.Assess(o,profile,nativeProfile,Difficulty,knowledge.Capture(),threats,
                pendingItems.Where(i=>AiArmyPlanner.IsArmyPolicy(i.PolicyName)&&i.Action.Kind==PlayableCommandKind.Attack)
                    .Select(i=>i.Action).ToArray(),victory.Bids);

        private void GuardDefense(PlayableAiObservation o,bool coveragePending=false)
        {
            var threats=AiDefensePlanner.Threats(o,profile);
            bool uncovered=!coveragePending&&threats.Length>0&&!defense.CoversTechnologyThreats(o,profile,nativeProfile,armies,records);
#if UNITY_INCLUDE_TESTS
            bool critical;
            if(FundingReadbacksEnabledFor("GuardDefense"))
            {
                bool threatPresent=threats.Length>0;bool? technologyPending=threatPresent?(bool?)pendingItems.Any(Technology):null;
                bool? technologyHold=threatPresent&&!technologyPending.Value?(bool?)technologyFunding.HasHold(budget):null;
                bool technologyWork=technologyPending==true||technologyHold==true;bool? emergency=threatPresent&&technologyWork?(bool?)TechnologyEmergency(o):null;
                critical=!coveragePending&&threatPresent&&technologyWork&&emergency==true;
                FundingReadback("GuardDefense",new{ThreatIds=threats.Select(x=>x.Id).ToArray(),TechnologyPending=technologyPending.HasValue?technologyPending.Value.ToString():"NotReached-no-threat",TechnologyHold=technologyHold.HasValue?technologyHold.Value.ToString():technologyPending==true?"NotReached-short-circuit":"NotReached-no-threat",TechnologyEmergency=emergency.HasValue?emergency.Value.ToString():"NotReached-no-technology-work",Critical=critical});
            }
            else critical=!coveragePending&&threats.Length>0&&(pendingItems.Any(Technology)||technologyFunding.HasHold(budget))&&TechnologyEmergency(o);
#else
            bool critical=!coveragePending&&threats.Length>0&&(pendingItems.Any(Technology)||technologyFunding.HasHold(budget))&&TechnologyEmergency(o);
#endif
#if UNITY_INCLUDE_TESTS
            if(critical)technologyFunding.Suppress(o,budget,arbiter,true,"center-threat-uncovered");
#else
            if(critical)technologyFunding.Suppress(o,budget,arbiter);
#endif
            var race=uncovered&&pendingItems.Any(p=>AiArmyPlanner.IsArmyPolicy(p.PolicyName)||p.PolicyName==AiDefensePlanner.Policy)?
                HeadquartersRace(o,threats):null;
            bool KeepArmyOrder(Pending item)
            {
                if(!AiArmyPlanner.IsArmyPolicy(item.PolicyName))return false;
                var action=item.Action;
                if(race?.Continue==true&&action.Kind==PlayableCommandKind.Attack&&action.TargetId==race.Target)return true;
                var planner=item.PolicyName==AiArmyPlanner.Policy?armyPlanner:flankPlanner;
                if(!planner.RecallingHeadquarters)return false;
                return action.Kind==PlayableCommandKind.Attack&&threats.Any(t=>t.Id==action.TargetId)||
                    AiArmyPlanner.IsGuardDeployment(action)&&o.Buildings.Any(b=>b.Id==action.ParentId&&
                        b.Owner==o.Owner&&b.Kind==PlayableBuildingKind.Headquarters);
            }
            foreach(var item in pendingItems.Where(p=>uncovered&&Offensive(p)&&!KeepArmyOrder(p)||critical&&Technology(p)||
                race?.Continue==true&&p.PolicyName==AiDefensePlanner.Policy&&race.Strike.Overlaps(p.Action.EntityIds)||
                p.PolicyName==AiDefensePlanner.Policy&&p.Action.Kind==PlayableCommandKind.Attack&&!threats.Any(t=>t.Id==p.Action.TargetId)).ToArray())
            {pendingItems.Remove(item);Finish(item,0,0,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Observed center threat changed tactical priority.");}
        }
        internal void GuardDefenseDelivery(PlayableDomain domain)=>GuardDefenseReadiness(domain);
        internal bool NeedsDeliveryCheck(long tick)=>pendingItems.Any(item=>item.DueTick<=tick);
        internal bool GuardDefenseReadiness(PlayableDomain domain)
        {
            if(!technologyFunding.HasHold(budget)&&!pendingItems.Any(p=>Offensive(p)||Technology(p)||p.PolicyName==AiDefensePlanner.Policy)||!domain.Authorizes(OwnerId)||domain.Outcome!=PlayableMatchOutcome.Playing)return true;
            authorityTick=domain.Tick;
            var current=PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)));
            // Actual orders/receipts, live force and every threatened center are
            // checked before waiting. A new front or lost defense preempts now.
            if(defense.StructurallyCoversThreats(current,profile,nativeProfile,armies,records))
            {
                var routes=defense.TechnologyCoverageRoutes(current,profile,armies,records);
                if(routes.Count>0){
                    try{current=PlayableAiObservation.From(domain.PlayerSnapshotForDelivery(0,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,opening.MatchSeed,domain.OwnerFor(OwnerId),routes));}
                    catch(ObservedPathPending){GuardDefense(current,true);return false;}
                }
            }
            GuardDefense(current);return true;
        }
        internal void InitializeOpeningProtection(PlayableDomain domain)
        {
            if(openingExecutor.Capture().StartedTick>=0)return;
            var view=PlayableAiObservation.From(domain.AiExecutionSnapshot(opening.MatchSeed,domain.OwnerFor(OwnerId)));
            openingExecutor.Observe(view,null,null,nativeProfile);
        }
        private AiRaidPreparation raidPreparation;
        private bool RaidReserved(int id)=>expansion.ClaimsActor(id)||raidPreparation?.HomeGuard.Contains(id)==true||
            combatMicro.Reserves(id);

        private void BindUtilityReservations(PlayableAiObservation o,int preparationSite=0,bool considerProspectiveScout=false)
        {
            utilityReserved.Clear();
            utilityReserved.UnionWith(AiRelayObjectives.CaptureGuards(o,profile));
            foreach(var id in armies.Capture().Armies.Where(a=>a.Role==AiArmyRole.Scout&&a.Phase!=AiArmyPhase.Disbanded).SelectMany(a=>a.Members))utilityReserved.Add(id);
            foreach(var id in pendingItems.Where(p=>p.Scout).SelectMany(p=>p.Action.EntityIds))utilityReserved.Add(id);
            // A spare scout slot is not an assignment. Protect only the actor of a
            // current, admissible proposal; free combat Explorers must remain
            // available to army reinforcement between ordinary decisions.
            if(considerProspectiveScout&&pendingItems.Count<actionLimit&&!scout.HasPendingObligation&&!pendingItems.Any(p=>p.Scout))
            {
                var candidate=scoutPlanner.Plan(o,knowledge.Capture(),armies,profile,nativeProfile,ScoutBudget,preparationSite,
                    reservedActors:AiRelayObjectives.CommittedRecipients(o,arbiter).Concat(raidPreparation.HomeGuard).ToHashSet());
                if(candidate!=null&&candidate.EntityIds.All(id=>o.Entities.Any(u=>u.Id==id&&!u.Held&&!(u.CurrentOrder!=null&&u.OrderStamp?.Origin==PlayableOrderOrigin.Human))&&!pendingItems.Any(p=>p.Action.EntityIds.Contains(id))&&(!expansion.ClaimsActor(id)||expansion.AllowsScoutReuse(id))))
                    foreach(var id in candidate.EntityIds)utilityReserved.Add(id);
            }
            armyPlanner.UtilityMembers=flankPlanner.UtilityMembers=utilityReserved.Concat(raidPreparation.HomeGuard).ToHashSet();
        }
        private int[] FlankReservations(PlayableAiObservation o)
        {
            int minimum=(int)nativeProfile.Value("armies.minimumUnits");
            if(nativeConfig.Difficulty==AiDifficulty.Recruit||flankPlanner.Active||!openingExecutor.AllowsSecondMission(nativeConfig.Difficulty)||
                o.Entities.Count(u=>u.Owner==o.Owner&&u.Health>0&&!expansion.ClaimsActor(u.Id)&&!utilityReserved.Contains(u.Id)&&roster.For(u.Kind).lineWeight>0)<minimum*2)return Array.Empty<int>();
            if(AiArmyPlanner.CoordinatesStrikeGroups(nativeConfig.Difficulty)&&armyPlanner.Active)
            {
                var mission=armyPlanner.Capture();
                var main=armies.CaptureArmy(mission.ArmyId).SingleOrDefault();
                var unavailable=pendingItems.SelectMany(item=>item.Action.EntityIds)
                    .Concat(o.Entities.Where(u=>expansion.ClaimsActor(u.Id)).Select(u=>u.Id))
                    .Concat(AiRepairUsePolicy.Clients(mission.RepairClients)).ToHashSet();
                return flankPlanner.ReserveSecondMission(o,armies,nativeProfile,main,unavailable,mission.TargetId);
            }
            var members=o.Entities.Where(u=>u.Owner==o.Owner&&u.Health>0&&!expansion.ClaimsActor(u.Id)&&!utilityReserved.Contains(u.Id)&&
                !u.Held&&!(u.CurrentOrder!=null&&u.OrderStamp?.Origin==PlayableOrderOrigin.Human)&&roster.For(u.Kind).lineWeight>0&&armies.ArmyFor(u.Id)==0).OrderBy(u=>u.Id).Take(minimum).Select(u=>u.Id).ToArray();
            // An incomplete second force cannot be admitted. Let these units
            // reinforce the existing army instead of reserving them indefinitely.
            return members.Length==minimum?members:Array.Empty<int>();
        }
        internal void Review(PlayableSnapshot snapshot,long humanSequence)
        {
            using var measured=PerformanceProfile.Measure(ProfileStage.AiReview);
            authorityTick=snapshot.Tick;
            if(snapshot.OwnerEliminated||snapshot.Generation!=Generation||snapshot.Status==RuntimeStatus.Stopped||snapshot.Status==RuntimeStatus.Failed||snapshot.Outcome!=PlayableMatchOutcome.Playing){while(pending!=null)Cancel(PlayableAiDeliveryStatus.Stopped,"Match ended.");armies.DisbandAll();armyPlanner.Stop();flankPlanner.Stop();defense.Stop();Checkpoint=Capture().BindNativeProfile(nativeProfile,nativeConfig);return;}
            if(snapshot.Paused)return;
            var current=PlayableAiObservation.From(snapshot,Difficulty);
            foreach(var scan in current.OrbitalScans)arbiter.RememberOrbitalScan(scan.Point,current.Tick);
            BindCombatMicro(current);
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            using var qaRouteAudit=QaAiRouteAudit.Begin(current,profile);
#endif
            raidPreparation=AiRaidPreparation.Assess(current,profile,nativeProfile,knowledge.Capture(),armies);
            armyPlanner.RaidPreparation=flankPlanner.RaidPreparation=raidPreparation;
            BindUtilityReservations(current);
            openingExecutor.SpendableCredits=budget.Available;
            relayMap=AiRelayObjectives.HasRelays(current);
            openingExecutor.CombatAvailable=id=>!utilityReserved.Contains(id)&&!expansion.ClaimsActor(id)&&!armies.IsScoutMember(id);
            budget.ObserveBank(current.Credits);
            doctrine.SpendableCredits=budget.Available;
            doctrine.Observe(current,profile,nativeProfile,openingExecutor,nativeConfig.Difficulty);
            raidPreparation.ExplorerCore=doctrine.ExplorerCore;
            openingExecutor.AggressivePersonality=!nativeProfile.OpeningPlans&&doctrine.Personality==AiPersonality.Aggressive;
            openingExecutor.Observe(current,null,null,nativeProfile);
            openingExecutor.ObserveAssault(current,nativeProfile,profile,armyPlanner.Capture());
            armyPlanner.Personality=flankPlanner.Personality=doctrine.Personality;
            armyPlanner.HarassAllowed=flankPlanner.HarassAllowed=nativeProfile.OpeningPlans&&openingExecutor.InitialAttackPending?
                nativeConfig.Difficulty!=AiDifficulty.Recruit&&(openingExecutor.PairPressure(nativeProfile)||openingExecutor.GreedyPressure):
                doctrine.HarassAllowed(nativeConfig.Difficulty);
            armyPlanner.FinishFirstAttack=openingExecutor.AssaultSpending;
            armyPlanner.FirstWaveToBase=openingExecutor.FirstWaveToBase;
            armyPlanner.SplitLargeArmies=flankPlanner.SplitLargeArmies=nativeConfig.Difficulty!=AiDifficulty.Recruit;
            if(nativeProfile.OpeningPlans)
            {
                int fighters=current.Entities.Count(u=>u.Owner==current.Owner&&u.Health>0&&u.Kind!=PlayableEntityKind.Skat&&
                    !utilityReserved.Contains(u.Id)&&!expansion.ClaimsActor(u.Id)&&u.Id!=openingExecutor.ProtectedUnit&&u.Id!=openingExecutor.GroundScout);
                int activeScouts=armies.Capture().Armies.Count(a=>a.UsesScoutSlot);
                // A newly assigned explorer leaves the combat count. Existing scouts are already excluded.
                int perScout=(int)nativeProfile.Value("plans.fightersPerScout");
                scoutPlanner.ForceBudget=AiScoutPlanner.ArmyScoutLimit(fighters,activeScouts,perScout);
                string level=AiProfile.UsesExpertPolicy(Difficulty)?"expert":AiProfile.DifficultyId(Difficulty);
                double low=nativeProfile.Value("plans.scout."+level+"Min"), high=nativeProfile.Value("plans.scout."+level+"Max");
                double trait=AiRandom.Key(opening.MatchSeed,OwnerId,opening.ProfileIdentity,"scouting",0)/4294967296d;
                scoutPlanner.SurveyDelay=AiProfile.SecondsToTicks(low+(high-low)*(1-trait),30);
            }
            scoutPlanner.RevisitScale=!nativeProfile.OpeningPlans&&doctrine.Personality==AiPersonality.Harassing?nativeProfile.Value("openingsMidgame.personality.harassingScoutScale"):1;
            armyPlanner.DeployTerritorially=flankPlanner.DeployTerritorially=NeedsTerritorialRoutes;
            armyPlanner.EarlyGroundOpening=openingExecutor.EarlyGroundPending;
            armyPlanner.GreedyOpeningPressure=(openingExecutor.GreedyPressure||openingExecutor.PairPressure(nativeProfile)&&openingExecutor.InitialAttackPending)&&openingExecutor.AllowsPressure&&
                openingExecutor.HomeEconomyReady(current,nativeProfile);
            scoutPlanner.OpeningScout=openingExecutor.EarlyGroundPending?openingExecutor.GroundScout:0;
            armyPlanner.OpeningMinimum=openingExecutor.InitialAttackPending?openingExecutor.RequiredForce:0;
            armyPlanner.OpeningMembers=openingExecutor.InitialMembers(current,nativeProfile);
            int capturer=openingExecutor.ProtectedUnit;
            int workingCapturer=capturer>0&&(expansion.ClaimsActor(capturer)||armies.IsScoutMember(capturer)||
                pendingItems.Any(item=>item.Action.EntityIds.Contains(capturer)))?capturer:0;
            armyPlanner.ProtectedUnit=workingCapturer;
            armyPlanner.RecruitOpeningScouts=openingExecutor.InitialAttackPending&&openingExecutor.AllowsPressure;
            armyPlanner.MassAssault=openingExecutor.Capture().Phase!=PlayableAiOpeningPhase.Active&&
                midgame.Capture()?.Strategy==PlayableAiMidgameStrategy.MassAssault;
            armyPlanner.ScoutBusy=id=>expansion.ClaimsActor(id)||combatMicro.Reserves(id)||
                pendingItems.Any(item=>item.Action.EntityIds.Contains(id));
            scoutPlanner.ProtectedUnit=openingExecutor.ProtectedUnit;
            defense.ProtectedUnit=workingCapturer;
            expansion.AllowOutposts=openingExecutor.AllowsOutposts(current,nativeProfile);
            scoutPlanner.SurveyOutposts=expansion.AllowOutposts&&
                !current.Sites.Any(s=>s.Site.Kind==PlayableBuildingKind.Outpost&&s.Owner==current.Owner&&s.Ready);
            IReadOnlyList<int> newCoverage;
            using(PerformanceProfile.Measure(ProfileStage.Knowledge))newCoverage=knowledge.Observe(current,nativeProfile);
            var reviewSection=PerformanceProfile.Measure(ProfileStage.AiReviewGuard);
            expansion.Knowledge=knowledge.Capture();
            bool openingMineDraw=openingExecutor.DrawLocalMine(nativeProfile);
            // A normal duel opening keeps its first reconnaissance goal even when
            // growing income advances the economic phase before the scout gets there.
            bool prioritizeMine=openingMineDraw&&!current.Buildings.Any(b=>b.Owner==current.Owner&&b.Kind==PlayableBuildingKind.Mine)||
                composition.Capture().Phase!=AiGamePhase.Early&&(openingMineDraw||!NeedsFirstDuelSurvey(current,expansion.Knowledge));
            expansion.PreferredMineSite=prioritizeMine&&expansion.Capture().SiteId==0?
                AiIncomeSiteSelection.LocalMine(current,profile,nativeProfile,expansion.Knowledge,
                    id=>expansion.TeamAllowsSite(id)&&!expansionFinancial.IsExpiredFingerprint(current.Sites.FirstOrDefault(s=>s.Site.Id==id),arbiter)):0;
            scoutPlanner.MineSurveySite=expansion.PreferredMineSite;
            armyPlanner.Knowledge=knowledge.Capture();
            flankPlanner.Knowledge=knowledge.Capture();
            if(newCoverage.Any(id=>current.PublicScoutObjectives.Any(p=>p.SiteId==id)))lastScoutTick=current.Tick;
            GuardDefense(current);
            reviewSection.Dispose();reviewSection=PerformanceProfile.Measure(ProfileStage.AiReviewFinance);
            budget.ObserveBank(current.Credits);
            expansionFinancial.Reconcile(current,profile,nativeProfile,openingExecutor,budget,arbiter,expansion);
            int preparationSite=expansionFinancial.PreparationSite(current,profile,nativeProfile,budget,arbiter,expansion,openingExecutor.AllowsExpansion);
            if(preparationSite==0&&!defense.Active)preparationSite=LocalMinePreparation(current);
            if(preparationSite==0)
            {
                var heldExpansion=expansion.Capture();
                if(heldExpansion.SiteId>0&&scoutPlanner.IsPreparationActor(armies,heldExpansion.SiteId,heldExpansion.ActorId))preparationSite=heldExpansion.SiteId;
            }
            reviewSection.Dispose();reviewSection=PerformanceProfile.Measure(ProfileStage.AiReviewArmies);
#if UNITY_INCLUDE_TESTS
            if(IsolatedRotationForTests&&armies.Capture().Armies.Length==0)
            {
                var members=current.Entities.Where(u=>u.Owner==current.Owner&&u.Health>0).Select(u=>u.Id).ToArray();
                if(members.Length>0&&armies.TryCreate(current,AiArmyRole.Attack,AiArmyPlanner.Policy,members,out var isolatedArmy,requiredMinimum:1))
                    armies.UpdateMission(isolatedArmy,AiArmyPlanner.Policy,AiArmyPhase.Engaging,current.Tick,"isolated-rotation");
            }
#endif
            armies.Observe(current);
            scoutPlanner.Observe(current,knowledge.Capture(),armies,nativeProfile,ScoutBudget,preparationSite,profile,
                pendingItems.FirstOrDefault(i=>i.Scout)?.Action.EntityIds.SingleOrDefault()??0);
            foreach(var item in pendingItems.Where(x=>x.Scout&&x.Action.EntityIds.Any(id=>armies.ArmyFor(id)==0)).ToArray())
            {pendingItems.Remove(item);Finish(item,0,0,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Scout assignment released.");}
            BindUtilityReservations(current,preparationSite,current.Tick-lastDecisionTick>=DecisionIntervalTicks);
            armyPlanner.PressureEnemyEconomy=flankPlanner.PressureEnemyEconomy=victory.Team>=0&&victory.Ready<0;
            armyPlanner.Observe(current,armies,nativeProfile,records,opening,openingExecutor.AllowsPressure,current.Tick-lastDecisionTick>=DecisionIntervalTicks);
            flankPlanner.ProtectedUnit=workingCapturer;flankPlanner.OtherTargetId=armyPlanner.Active?armyPlanner.Capture().TargetId:0;
            flankPlanner.Observe(current,armies,nativeProfile,records,opening,openingExecutor.AllowsPressure,current.Tick-lastDecisionTick>=DecisionIntervalTicks);
            bool newEmergency=defense.Observe(current,armies,profile,nativeProfile);
            // An applied, currently certified and sufficient defense already owns
            // this threat. Spare production must remain available for pressure.
            bool defenseCovered=defense.Active&&defense.CoversTechnologyThreats(current,profile,nativeProfile,armies,records);
            var flankReserve=FlankReservations(current);
            flankPlanner.SecondMissionSource=armyPlanner.Active?armyPlanner.Capture().ArmyId:0;
            flankPlanner.SecondMissionReserve=flankReserve.ToHashSet();
            var unavailableTacticalActors=pendingItems.SelectMany(x=>x.Action.EntityIds).Concat(current.Entities.Where(u=>expansion.ClaimsActor(u.Id)).Select(u=>u.Id)).Concat(flankReserve).Concat(utilityReserved).ToArray();
            if(defense.Active&&!defense.Recovering)AiTacticalExecutor.Observe(current,armies,defense.ArmyId,profile,
                defenseCovered?unavailableTacticalActors.Concat(current.Entities.Where(u=>u.Owner==current.Owner&&armies.ArmyFor(u.Id)==0).Select(u=>u.Id)):unavailableTacticalActors,AiDefensePlanner.Policy,records,nativeProfile,knowledge.Capture());
            else if(armyPlanner.Active)AiTacticalExecutor.Observe(current,armies,armyPlanner.Capture().ArmyId,profile,
                unavailableTacticalActors.Concat(raidPreparation.HomeGuard).Concat(current.Entities.Where(u=>u.Held||u.CurrentOrder!=null&&u.OrderStamp?.Origin==PlayableOrderOrigin.Human).Select(u=>u.Id)),AiArmyPlanner.Policy,records,nativeProfile,knowledge.Capture(),armyPlanner.AllowAutomaticReinforcement,armyPlanner.OmitExplorerReinforcements(current,armies));
            foreach(var item in pendingItems.Where(x=>x.PolicyName==AiDefensePlanner.Policy&&!defense.Active).ToArray())
            {pendingItems.Remove(item);Finish(item,0,0,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Defense army released.");}
            if((!defense.Active||defense.Recovering)&&flankPlanner.Active)AiTacticalExecutor.Observe(current,armies,flankPlanner.Capture().ArmyId,profile,unavailableTacticalActors.Concat(raidPreparation.HomeGuard),AiArmyPlanner.FlankPolicy,records,nativeProfile,knowledge.Capture(),flankPlanner.AllowAutomaticReinforcement,flankPlanner.OmitExplorerReinforcements(current,armies));
            foreach(var item in pendingItems.Where(x=>x.PolicyName==AiArmyPlanner.FlankPolicy&&!flankPlanner.Active).ToArray())
            {pendingItems.Remove(item);Finish(item,0,0,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Rejected,"Flank mission released.");}
            foreach(var item in pendingItems.Where(x=>x.PolicyName==AiArmyPlanner.Policy&&!armyPlanner.Active).ToArray())
            {pendingItems.Remove(item);Finish(item,0,0,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Rejected,"Army mission released.");}
            reviewSection.Dispose();reviewSection=PerformanceProfile.Measure(ProfileStage.AiReviewFunding);
            budget.Expire(snapshot.Tick,entry=>BudgetReservationValid(entry,current));technologyFunding.Reconcile(current,budget,arbiter);
            launches.Observe(current,budget,profile);
            foreach(var item in pendingItems.Where(x=>x.PolicyName=="production"&&x.Intent.ReservationId!=null&&!launches.Contains(x.Intent.ReservationId)).ToArray())
            {pendingItems.Remove(item);Finish(item,0,0,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Rejected,"Factory startup commitment expired or target lost.");}
            reviewSection.Dispose();reviewSection=PerformanceProfile.Measure(ProfileStage.AiReviewExpansion);
#if UNITY_INCLUDE_TESTS
            expansion.Observe(current,profile,nativeProfile,snapshot.ExactCredits);
#else
            expansion.Observe(current,profile,nativeProfile);
#endif
            expansion.ReconcileFunding(budget,profile,authorityTick,pendingItems.Select(x=>x.Intent));
            foreach(var item in pendingItems.Where(x=>x.PolicyName=="expansion"&&!expansion.ClaimsSite(x.Action.SiteId)).ToArray())
            {pendingItems.Remove(item);Finish(item,0,0,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Rejected,"Expansion claim released.");}
            infrastructure.RetargetDefenseConversion(current,profile,budget,nativeProfile,knowledge.Capture());
            infrastructure.Observe(current,profile,budget);
            foreach(var item in pendingItems.Where(x=>x.PolicyName=="infrastructure"&&(x.Action.Kind==PlayableCommandKind.SellBuilding||x.Action.Kind==PlayableCommandKind.BuildAt)&&!infrastructure.ClaimsSlot(x.Action.SiteId,x.Action.SlotId)).ToArray())
            {pendingItems.Remove(item);Finish(item,0,0,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Rejected,"Conversion released.");}
            reviewSection.Dispose();reviewSection=PerformanceProfile.Measure(ProfileStage.AiReviewOpening);
            openingExecutor.Observe(current,knowledge.Capture(),armyPlanner.Deployment(current,armies,includeFieldGuard:openingExecutor.EarlyGroundPending,records:records),nativeProfile);
            demand.Observe(current,nativeProfile);composition.Observe(current,profile,nativeProfile);
            var actualThreats=AiDefensePlanner.Threats(current,profile);bool threatened=actualThreats.Length>0;
            bool decisionDue=snapshot.Tick-lastDecisionTick>=DecisionIntervalTicks;
            var race=threatened&&(newEmergency||decisionDue)?
                HeadquartersRace(current,actualThreats):null;
            var earlyDefense=newEmergency&&(Difficulty!=AiDifficulty.Recruit||race==null)?
                defense.Propose(current,profile,nativeProfile,armies,race):null;
            // A non-admissible threat must not open an early macro/scout decision.
            // Only actual survival admission can override ordinary decision cadence.
            reviewSection.Dispose();
            combatMicro.Observe(current,profile,nativeProfile,nativeConfig.Difficulty,armies);
            // Observation can retire a pending recipient before the reaction
            // delay ends. Cancel its whole intent in the same owner review.
            if(combatMicro.PendingId!=0&&!combatMicro.HasPendingRecipients)
            {
                var item=pendingItems.Single(x=>x.PolicyName==AiCombatMicroPolicy.Policy&&x.LocalActionId==combatMicro.PendingId);
                CancelItem(item,PlayableAiDeliveryStatus.Cancelled,"Combat micro recipient no longer eligible.");
            }
            if(snapshot.Tick-lastDecisionTick<DecisionIntervalTicks&&earlyDefense==null)
            {
                TryEarlyCombatMicro(current,humanSequence);
                return;
            }
            using var decisionMeasured=PerformanceProfile.Measure(ProfileStage.AiReviewDecision);
            lastDecisionTick=snapshot.Tick;
#if UNITY_INCLUDE_TESTS
            bool captureExpansionDecisionReadback=CurrentExpansionDecisionReadbackForTests!=null&&(CurrentExpansionDecisionOwnerFilterForTests==null||CurrentExpansionDecisionOwnerFilterForTests==OwnerId);
            var beforeFinanceDetach=captureExpansionDecisionReadback?budget.Capture():null;
#endif
            var previousFinancial=expansionFinancial.Detach(budget);
            var observation=current;
            if(observation.OwnerId!=OwnerId)throw new InvalidOperationException("Owner loop received a foreign projection.");
#if UNITY_INCLUDE_TESTS
            // Diagnostic-only capture of the actual pre-proposal observation; never feeds planner decisions.
            if(CurrentOwnerDecisionReadbackForTests!=null&&(CurrentOwnerDecisionOwnerFilterForTests==null||CurrentOwnerDecisionOwnerFilterForTests==OwnerId))
                CurrentOwnerDecisionReadbackForTests(OwnerId,observation.Tick,observation,armies.Capture(),pendingItems.Select(p=>p.Action).ToArray());
#endif
            budget.ObserveBank(observation.Credits);
            budget.Expire(snapshot.Tick,entry=>BudgetReservationValid(entry,observation));technologyFunding.Reconcile(observation,budget,arbiter);
            var strategy=midgame.Review(observation,opening.WithPhase(openingExecutor.Capture().Phase),mission.Mission,nativeDeployment:armyPlanner.Deployment(observation,armies,records:records),personality:doctrine.Personality);
            BindCombatMicro(observation);
            var fallbackActors=new HashSet<int>();
            // The base assault assesses losses and orders a collective withdrawal.
            // An individual fallback order would cancel the entire wave on its next review.
            var wave=openingExecutor.FirstWaveToBase && armyPlanner.Active
                ? armies.CaptureArmy(armyPlanner.Capture().ArmyId).FirstOrDefault(a=>a.Role==AiArmyRole.Attack) : null;
            var strategicFallback=AiStrategicFallback.Plan(observation,profile,nativeProfile,knowledge.Capture(),fallbackActors,records,
                wave?.Members.ToHashSet());
            var proposals=new List<AiIntent>();
            bool Available(string name)=>(name!="economy"||!economy.HasPendingObligation)&&
                !pendingItems.Any(p=>p.PolicyName==name);
            AiIntent Propose(string name,PlayableAiAction candidate,Action commit,Action<PlayableAiTraceRecord> feedback,int priority=0,int? requireFullyFundableAfterProtection=null,bool openingIncomeAlternative=false)
            {
#if UNITY_INCLUDE_TESTS
                if(IsolatedRotationForTests&&name!=AiCombatMicroPolicy.Policy)return null;
#endif
                if(race?.Continue==true && AiArmyPlanner.IsArmyPolicy(name) && candidate!=null &&
                    race.Strike.Overlaps(candidate.EntityIds) &&
                    !(candidate.Kind==PlayableCommandKind.Attack && candidate.TargetId==race.Target))return null;
                if(name!=AiStrategicFallback.Policy && candidate!=null && candidate.EntityIds.Any(fallbackActors.Contains) &&
                    !(name==AiDefensePlanner.Policy && candidate.Kind==PlayableCommandKind.Attack))return null;
                bool repairHandoff=candidate!=null&&combatMicro.CanYieldPendingRepair(observation,profile,nativeProfile,nativeConfig.Difficulty,armies,name,candidate)&&
                    observation.RouteProofs.Any(r=>r.UnitId==candidate.EntityIds[0]&&r.Kind==PlayableRouteTargetKind.FriendlyAnchor&&r.TargetId==candidate.ParentId&&r.Goal.Equals(candidate.Target)&&AiTacticalExecutor.WithdrawalRoute(observation,r,profile));
                if(repairHandoff)priority=2; // Existing survival band; no extra attention, actions or reaction time.
                if(candidate!=null&&name!=AiCombatMicroPolicy.Policy&&priority<2&&
                    (MicroReserved(candidate)||ProtectsCombatReturn(candidate,id=>observation.Entities.FirstOrDefault(u=>u.Id==id&&u.Owner==observation.Owner),observation.Tick)))return null;
                if(candidate==null||!Available(name))
                {
#if UNITY_INCLUDE_TESTS
                    if(name=="expansion"&&ProposalAdmissionReadbackForTests!=null&&(ProposalAdmissionOwnerFilterForTests==null||ProposalAdmissionOwnerFilterForTests==OwnerId))
                        ProposalAdmissionReadbackForTests(new PlayableAiProposalAdmissionReadback(OwnerId,observation.Tick,name,candidate,candidate==null?"planner-result":"policy-cooldown",candidate==null?"actual planner returned null":"policy already pending"));
#endif
                    return null;
                }
                if(name!="expansion"&&candidate.EntityIds.Any(id=>expansion.ClaimsActor(id)&&!(name=="scout"&&candidate.Kind==PlayableCommandKind.Move&&expansion.AllowsScoutReuse(id)))&&priority<2)return null;
                if(candidate.PlayerId!=OwnerId||candidate.Generation!=Generation||candidate.Seed!=observation.Seed||candidate.SourceIdentity!=opening.SourceIdentity||candidate.ProfileId!=observation.ProfileId||candidate.ProfileRevision!=observation.ProfileRevision||candidate.SnapshotSequence!=observation.SnapshotSequence)
                    throw new InvalidOperationException("AI policy returned an action outside its owner observation.");
                var intent=Proposal(name,candidate,observation,priority,repairHandoff,openingIncomeAlternative);
                if(intent==null)return null;
                if(requireFullyFundableAfterProtection.HasValue&&!AiExpansionFinancial.FullyFundable(budget,requireFullyFundableAfterProtection.Value,intent))
                {
#if UNITY_INCLUDE_TESTS
                    if(name=="expansion"&&ProposalAdmissionReadbackForTests!=null&&(ProposalAdmissionOwnerFilterForTests==null||ProposalAdmissionOwnerFilterForTests==OwnerId))
                        ProposalAdmissionReadbackForTests(new PlayableAiProposalAdmissionReadback(OwnerId,observation.Tick,name,candidate,"fully-fundable-after-protection","actual ledger/protection funding admission failed"));
#endif
                    return null;
                }
                intent.Commit=commit;intent.Feedback=feedback;proposals.Add(intent);return intent;
            }
            Propose(AiStrategicFallback.Policy,strategicFallback,()=>{},_=>{},2);
            var orbitalAction=AiOrbitalPolicy.Plan(observation,profile,nativeProfile,knowledge.Capture(),doctrine.Personality,records,opening.SourceIdentity,
                point=>arbiter.LastOrbitalScan(point,AiOrbitalPolicy.ScanRadius(profile)),
                reactionSeconds:nativeProfile.DifficultyValue(nativeConfig.Difficulty,"control.reactionMaxSeconds"));
            bool reinforcement=orbitalAction?.Kind==PlayableCommandKind.UseOrbital&&orbitalAction.TargetId==OrbitalAbilities.Reinforcement;
            if(!reinforcement)Propose(AiOrbitalPolicy.Policy,orbitalAction,()=>{},_=>{},
                orbitalAction?.Kind==PlayableCommandKind.UseOrbital&&orbitalAction.TargetId==OrbitalAbilities.ControlHack?2:1);
            // TryPlan is a legacy stateful API. Each candidate runs on a transaction fork;
            // only selected forks become live policies. Unselected RNG/pending/mission changes disappear.
            AssignSkatSupport(observation);
            var da=earlyDefense!=null&&armies.CanAdmitDefense(earlyDefense.EntityIds)?
                earlyDefense:defense.Propose(observation,profile,nativeProfile,armies,race);
            var defenseAssembly=da==null&&AiDefensePlanner.LastHeadquartersAttackers(observation).Length==0?defense.ProposeAssembly(observation,profile,armies,records,nativeProfile,knowledge.Capture()):null;
            var defenseAction=defenseAssembly??da;
            Propose(AiDefensePlanner.Policy,defenseAction,()=>
            {
                if(defenseAssembly!=null)defense.CommitAssembly(observation,defenseAssembly,armies,profile,records);
                else {defense.Commit(observation,da,armies,profile);armyPlanner.ReconcileRegistry(armies,authorityTick,"defense preempted offensive ownership");flankPlanner.ReconcileRegistry(armies,authorityTick,"defense preempted flank ownership");}
            },defense.ObserveReceipt,2);
            if(race!=null&&!race.Continue)
                foreach(var planner in new[]{armyPlanner,flankPlanner})
                {
                    var recallAction=planner.ProposeHeadquartersRecall(observation,armies,race);
                    Propose(planner==armyPlanner?AiArmyPlanner.Policy:AiArmyPlanner.FlankPolicy,recallAction,
                        ()=>planner.CommitHeadquartersRecall(observation,recallAction,armies),planner.ObserveReceipt,2);
                }
            bool allowAssault=race!=null?race.Continue:!threatened||defenseCovered;
            bool mayFinish=!openingExecutor.FirstWaveToBase&&openingExecutor.Capture().Phase!=PlayableAiOpeningPhase.Active&&allowAssault;
            var victoryBids=mayFinish?armyPlanner.VictoryBids(observation,profile,nativeProfile,armies,victory.Ready>=0?victory.Team:-1,flankPlanner):Array.Empty<AiVictoryBid>();
            bool hasAlliedBot=observation.Participants.Any(p=>p.Id!=OwnerId&&p.Control==OfflineControl.Ai&&p.Team==observation.Team);
            var finish=victory.Review(observation,profile,nativeProfile,doctrine.Personality,victoryBids,teamAssignment,hasAlliedBot,mayFinish);
            armyPlanner.PressureEnemyEconomy=flankPlanner.PressureEnemyEconomy=victory.Team>=0&&victory.Ready<0;
            bool launching=finish!=null&&victory.Pursuing&&observation.Tick>=victory.Departure;
            bool waitingForFinish=victory.WaitingToDepart(finish,observation.Tick);
            bool finishHeadquarters=launching&&finish.KnownHeadquarters||
                mayFinish&&victory.Pursuing&&finish==null&&!victoryBids.Any(b=>b.KnownHeadquarters)&&
                (armyPlanner.AwaitingHeadquartersRoute(observation,nativeProfile)||flankPlanner.AwaitingHeadquartersRoute(observation,nativeProfile));
            bool losingControl = observation.Domination is PlayableDominationSnapshot clock && clock.Rising &&
                clock.LeadingTeam != observation.Team;
            if (losingControl)
                finishHeadquarters = launching && finish.CanBeatDominationClock(observation, profile, nativeProfile, knowledge.Capture());
            if(race?.Continue==true)finishHeadquarters=true;
            bool chooseCounterRaid = losingControl && AiProfile.BehaviorDifficulty(observation.Difficulty) >= AiDifficulty.Veteran &&
                AiRelayObjectives.EnemyHoldsAll(observation);
            bool canAddressDomination = !openingExecutor.FirstWaveToBase && !finishHeadquarters && observation.Domination?.Rising == true &&
                AiDefensePlanner.LastHeadquartersAttackers(observation).Length == 0;
            var committedRelayActors = canAddressDomination ? AiRelayObjectives.CommittedRecipients(observation, arbiter) : new HashSet<int>();
            int raidTarget = chooseCounterRaid && !finishHeadquarters && teamAssignment?.RelaySite is not > 0 &&
                committedRelayActors.Count == 0 && !pendingItems.Any(item => item.PolicyName == AiRelayObjectives.DominationPolicy)
                ? AiRelayObjectives.FindCounterRaid(observation, profile, nativeProfile) : 0;
            armyPlanner.CounterRaidTarget = flankPlanner.CounterRaidTarget = raidTarget;
            if (losingControl && !finishHeadquarters && (chooseCounterRaid || observation.Domination.Value.WarningActive))
            {
                launching = false;
                waitingForFinish = false;
            }
            if(finishHeadquarters)
                foreach(var pending in pendingItems.Where(item=>item.PolicyName==AiRelayObjectives.DominationPolicy).ToArray())
                    CancelItem(pending,PlayableAiDeliveryStatus.Cancelled,"Committed headquarters assault.");
            var domination=canAddressDomination&&raidTarget==0?AiRelayObjectives.PlanDomination(observation,profile,armies,
                RejectedDominationApproaches(observation.Tick),nativeProfile,arbiter,teamAssignment,recall:chooseCounterRaid):null;
            bool urgentDomination=canAddressDomination&&(chooseCounterRaid&&raidTarget==0||losingControl&&observation.Domination.Value.WarningActive||domination!=null||teamAssignment?.RelaySite>0||
                committedRelayActors.Count>0||pendingItems.Any(item=>item.PolicyName==AiRelayObjectives.DominationPolicy));
            bool preserveRaid=urgentDomination&&observation.Domination.Value.LeadingTeam==observation.Team&&
                AiProfile.BehaviorDifficulty(observation.Difficulty)>=AiDifficulty.Veteran;
            if(urgentDomination)
            {
                foreach(var pending in pendingItems.Where(item=>item.PolicyName==AiArmyPlanner.Policy||
                    item.PolicyName==AiArmyPlanner.FlankPolicy&&!preserveRaid).ToArray())
                    CancelItem(pending,PlayableAiDeliveryStatus.Cancelled,"Domination superseded the offensive order.");
                if(domination!=null)
                {
                    committedRelayActors.UnionWith(domination.EntityIds);
                    foreach(var pending in pendingItems.Where(item=>item.Scout&&item.Action.EntityIds.Any(committedRelayActors.Contains)).ToArray())
                        CancelItem(pending,PlayableAiDeliveryStatus.Cancelled,"Domination superseded this scout order.");
                }
                foreach(var pending in pendingItems.Where(item=>item.PolicyName==AiRelayObjectives.DominationPolicy))
                    committedRelayActors.UnionWith(pending.Action.EntityIds);
                Propose(AiRelayObjectives.DominationPolicy,domination,()=>{
                    foreach(var group in armies.Capture().Armies.Where(army=>army.Members.Any(domination.EntityIds.Contains)))
                        armies.ReleaseMembers(group.Id,group.TacticalOwner,domination.EntityIds);
                    armyPlanner.ReconcileRegistry(armies,authorityTick,"domination redeployment");
                    flankPlanner.ReconcileRegistry(armies,authorityTick,"domination redeployment");
                },_=>{},2);
            }
            if (Available(ProducerRallyPolicy))
                Propose(ProducerRallyPolicy, PlanProducerRally(observation), () => {}, _ => {});
            int relayProductionSite=domination?.SiteId??teamAssignment?.RelaySite??0;
            if(relayProductionSite<=0&&committedRelayActors.Count>0)
                relayProductionSite=arbiter.RelayAssault(observation.Tick).Site;
            if((!urgentDomination||preserveRaid)&&allowAssault)
            {
                armyPlanner.OtherTargetId=flankPlanner.Active?flankPlanner.Capture().TargetId:0;
                var passage=urgentDomination?null:armyPlanner.ProposePassage(observation,profile,nativeProfile,armies);
                var primaryMission=armyPlanner.Capture();
                bool parallelPursuit=AiArmyPlanner.CoordinatesStrikeGroups(nativeConfig.Difficulty)&&!urgentDomination&&
                    race==null&&!losingControl&&finish?.Kind==PlayableRouteTargetKind.PublicObjective&&
                    (flankPlanner.Active||flankReserve.Length>0)&&armyPlanner.Active&&
                    primaryMission.TargetId==finish.Target&&primaryMission.TargetKind==finish.Kind;
                var victoryAction=passage==null&&launching?armyPlanner.ProposeVictory(observation,nativeProfile,armies,finish,
                    parallelPursuit?flankPlanner.SecondMissionReserve:null):null;
                var recall=finish==null&&!waitingForFinish?armyPlanner.ProposeVictoryRecall(observation,nativeProfile,armies,victory.Bids):null;
                var armyAction=urgentDomination?null:passage??victoryAction??recall??(waitingForFinish&&!armyPlanner.KeepRecoveryDuringVictory(observation,nativeProfile)?
                    armyPlanner.ReinforceCurrentAssault(observation,profile,nativeProfile,armies,records):
                    armyPlanner.Active||openingExecutor.AllowsPressure?armyPlanner.ProposeWithRecords(observation,opening.WithPhase(openingExecutor.Capture().Phase),profile,nativeProfile,armies,records):armyPlanner.ProposePositioning(observation,profile,nativeProfile,armies));
                var mission=primaryMission;
                if(!urgentDomination)
                    relayProductionSite=armyAction?.SiteId>0?armyAction.SiteId:
                        mission.TargetKind==PlayableRouteTargetKind.PublicObjective&&
                        mission.Phase is AiArmyPhase.Forming or AiArmyPhase.Advancing or AiArmyPhase.Engaging?mission.TargetId:0;
                var armyIntent=Propose(AiArmyPlanner.Policy,armyAction,()=>
                {
                    if(victoryAction!=null)armyPlanner.CommitVictory(observation,victoryAction,armies,finish,victory);
                    else armyPlanner.Commit(observation,armyAction,armies);
                },armyPlanner.ObserveReceipt,victoryAction!=null?1:armyPlanner.ReinforcementPriority(observation,armies,armyAction));
                if(armyIntent!=null)
                    armyIntent.RecruitsScouts=victoryAction!=null||!armyPlanner.Active&&
                        (armyPlanner.RecruitOpeningScouts||armyPlanner.MassAssault);
                if(!openingExecutor.FirstWaveToBase && (AiArmyPlanner.CoordinatesStrikeGroups(nativeConfig.Difficulty)&&flankPlanner.Active||
                    armyPlanner.Active&&nativeConfig.Difficulty!=AiDifficulty.Recruit&&openingExecutor.AllowsSecondMission(nativeConfig.Difficulty)&&current.Entities.Count(u=>u.Owner==current.Owner&&u.Health>0&&!utilityReserved.Contains(u.Id)&&roster.For(u.Kind).lineWeight>0)>=nativeProfile.Value("armies.minimumUnits")*2))
                {
                    flankPlanner.OtherTargetId=armyPlanner.Active?armyPlanner.Capture().TargetId:0;
                    var flankPassage=flankPlanner.ProposePassage(observation,profile,nativeProfile,armies);
                    var flankFinish=flankPassage==null&&launching&&flankPlanner.Active&&!parallelPursuit?flankPlanner.ProposeVictory(observation,nativeProfile,armies,finish):null;
                    var flankAction=flankPassage??flankFinish??(parallelPursuit||(!launching&&!waitingForFinish)||flankPlanner.KeepRecoveryDuringVictory(observation,nativeProfile)?
                        flankPlanner.ProposeVictoryRecall(observation,nativeProfile,armies,victory.Bids)??flankPlanner.ProposeWithRecords(observation,opening.WithPhase(PlayableAiOpeningPhase.Complete),profile,nativeProfile,armies,records):
                        flankPlanner.ReinforceCurrentAssault(observation,profile,nativeProfile,armies,records));
                    Propose(AiArmyPlanner.FlankPolicy,flankAction,()=>
                    {
                        if(flankFinish!=null)flankPlanner.CommitVictory(observation,flankFinish,armies,finish,victory);
                        else flankPlanner.Commit(observation,flankAction,armies);
                    },flankPlanner.ObserveReceipt,flankFinish!=null||AiArmyPlanner.CoordinatesStrikeGroups(nativeConfig.Difficulty)&&!flankPlanner.Active&&flankAction!=null&&
                        (flankAction.Kind==PlayableCommandKind.Attack||flankAction.Kind==PlayableCommandKind.AttackMove&&!AiArmyPlanner.IsGuardDeployment(flankAction))?1:flankPlanner.ReinforcementPriority(observation,armies,flankAction));
                }
                // Generic composition now owns artillery production; Army/TacticalExecutor retain combat ownership.
            }
            bool usefulScout=scoutPlanner.UsefulProductionDemand(observation,knowledge.Capture(),nativeProfile,ScoutBudget);
            bool massAir=AiTechnologyPlanner.MassAirThreat(observation,nativeProfile,knowledge.Capture());
            bool relayGroundSupport=relayProductionSite>0&&openingExecutor.Capture().Phase!=PlayableAiOpeningPhase.Active&&
                AiRelayObjectives.NeedsGroundSupport(observation,profile,relayProductionSite);
            AiEconomyPlan normalEconomy=null;
            AiEconomyPlan ComposeEconomy()
            {
                compositionAssessment=composition.Assess(observation,profile,nativeProfile,budget.Capture(),ScoutBudget,
                    observation.Buildings.Where(b=>launches.ContainsProducer(b.Id)).Select(b=>b.Id),usefulScoutDemand:usefulScout,massAirThreat:massAir,relayGroundSupport:relayGroundSupport);
                normalEconomy=new AiEconomyPlanner(roster).Plan(observation,profile,demand,nativeProfile,budget.Available,
                    productionKind:doctrine.Ready?doctrine.GroundProductionKind(observation,nativeProfile):compositionAssessment.Candidates.LastOrDefault()?.Action.UnitKind??PlayableEntityKind.Tank);
                return new AiEconomyPlan(normalEconomy.Candidates.Where(c=>c.Policy!="production").Concat(compositionAssessment.Candidates).Concat(
                    compositionAssessment.Candidates.Count==0?normalEconomy.Candidates.Where(c=>c.Policy=="production").Select(c=>new AiEconomyCandidate(c.Policy,c.Action,c.Reason??compositionAssessment.Reason)):Array.Empty<AiEconomyCandidate>()),
                    normalEconomy.ExpansionSiteIds,normalEconomy.ExpansionReason,normalEconomy.Capacity);
            }
            EconomyPlan=ComposeEconomy();
            var armyResearchPolicy=AiArmyResearchPolicy.Observe(observation,profile,nativeConfig.Difficulty,composition.Capture().Phase,arbiter);
            bool technologyEmergency=TechnologyEmergency(observation);
            int nextProductionCost=0;
            int dueProductionCost=0;
            if(SeniorProduction&&EconomyContinuity)
            {
                var readyOrders=compositionAssessment.Candidates.Where(c=>c.Legal&&c.Policy=="production"&&PlayableUnitRules.ProductionKind(c.Action.Kind).HasValue)
                    .Select(c=>(producer:c.Action.EntityIds[0],kind:c.Action.UnitKind));
                var repeatOrders=observation.Buildings.Where(b=>b.Owner==observation.Owner&&b.Health>0&&!b.SystemsDisabled&&b.PrivateState?.Repeat==true&&
                        b.Phase==ConstructionPhase.Ready&&b.PrivateState.Lifecycle?.Selling!=true&&b.PrivateState.Orders.Count<=1)
                    .Select(b=>(producer:b.Id,kind:b.PrivateState.RepeatKind));
                int room=observation.Population==null?0:observation.Population.Capacity-observation.Population.Living-observation.Population.Reserved;
                var cycles=readyOrders.Concat(repeatOrders).Select(order=>(order.producer,
                    price:PlayableUnitRules.Cost(profile,order.kind),population:roster.PopulationCost(order.kind,profile)))
                    .Where(order=>order.population<=room).OrderBy(order=>order.price).ThenBy(order=>order.population).ThenBy(order=>order.producer)
                    .GroupBy(order=>order.producer).Select(group=>group.First());
                foreach(var cycle in cycles)
                {
                    if(room<cycle.population||launches.ContainsProducer(cycle.producer))continue;
                    nextProductionCost+=cycle.price;
                    var line=observation.Buildings.First(b=>b.Id==cycle.producer);
                    var paidOrder=line.PrivateState?.Orders.FirstOrDefault();
                    // The refinery competes with orders payable before income settles again.
                    if(line.LaunchPhase==0&&(paidOrder?.Active!=true||paidOrder.Remaining<=profile.IncomeSettlementSeconds))
                        dueProductionCost+=cycle.price;
                    room-=cycle.population;
                }
            }
            TechnologyPlan=technology.PlanWithProduction(observation,profile,nativeProfile,budget.Capture(),technologyEmergency,roster,technologyFunding.Preferred(arbiter),armyResearchPolicy,doctrine,usefulProductionPending:compositionAssessment.Candidates.Any(c=>c.Policy=="production"&&c.Legal),massAirThreat:massAir,nextProductionCost:nextProductionCost);
#if UNITY_INCLUDE_TESTS
            if(FundingReadbacksEnabledFor("TechnologyPlanBeforeFunding"))FundingReadback("TechnologyPlanBeforeFunding",new{Emergency=technologyEmergency,Reason=TechnologyPlan.Reason,Action=TechnologyPlan.Action==null?null:new{TechnologyPlan.Action.Kind,TechnologyPlan.Action.ResearchKind,TechnologyPlan.Action.SiteId,TechnologyPlan.Action.SlotId},Goal=TechnologyPlan.FundingGoal==null?null:new{TechnologyPlan.FundingGoal.Research,TechnologyPlan.FundingGoal.Utility},Branches=TechnologyPlan.Branches.Select(b=>new{Research=b.Descriptor.Kind,Progress=b.Progress.ToString(),b.Utility,b.MissingCost,b.WaitingSeconds,b.AffectedValue}).ToArray()});
#endif
            bool missingScout=usefulScout&&!observation.Entities.Any(u=>u.Owner==observation.Owner&&u.Kind==PlayableEntityKind.Explorer&&u.Health>0)&&!observation.Buildings.Where(b=>b.Owner==observation.Owner&&b.PrivateState!=null).SelectMany(b=>b.PrivateState.Orders).Any(q=>q.Kind==PlayableEntityKind.Explorer)&&!budget.Capture().Unpaid.Any(e=>e.Action.Kind==PlayableCommandKind.QueueExplorer);
            bool urgentRepair=infrastructure.Plan(observation,profile,nativeProfile,EconomyPlan.Capacity).Any(c=>c.Legal&&c.Priority>0&&c.Action.Kind==PlayableCommandKind.StartBuildingRepair);
            // Assess scaling with our own held cash restored to the available band: a
            // funding goal cannot manufacture its own "startup unavailable" blocker.
            var scaling=demand.Assess(observation,profile,nativeProfile,budget.Available+budget.Capture().Reserved.Where(AiTechnologyFunding.IsFunding).Sum(e=>(long)e.Amount),roster,
                doctrine.Ready?doctrine.GroundProductionKind(observation,nativeProfile):compositionAssessment.Candidates.LastOrDefault()?.Action.UnitKind??PlayableEntityKind.Tank);
            bool essentialScale=scaling.CanScale&&normalEconomy.Candidates.Any(c=>c.Policy=="economy"&&c.Action.Kind==PlayableCommandKind.BuildAt&&c.Action.BuildingKind==PlayableBuildingKind.Factory&&AiEconomyAdmission.Reject(observation,profile,c.Action)==null&&!expansion.ClaimsSite(c.Action.SiteId)&&!infrastructure.ClaimsSlot(c.Action.SiteId,c.Action.SlotId));
            bool homeEconomyReady=openingExecutor.HomeEconomyReady(observation,nativeProfile);
            bool initialGrowthCommitmentPending=openingExecutor.InitialGrowthCommitmentPending(observation,nativeProfile);
            int scoutProtection=missingScout?PlayableUnitRules.Cost(profile,PlayableEntityKind.Explorer):0;
            bool financialAllowed=!openingExecutor.AssaultSpending&&!TechnologyPlan.PriorityResearch&&!threatened&&!urgentRepair&&openingExecutor.AllowsExpansion;
            int localMineCost=financialAllowed&&homeEconomyReady&&!initialGrowthCommitmentPending?
                expansionFinancial.LocalMineQuote(observation,profile,nativeProfile,arbiter,expansion):0;
            int firstIncomeCost=expansionFinancial.BootstrapActive(arbiter)?
                openingExecutor.HomeEconomyQuote(observation,profile,nativeProfile,normalEconomy.Candidates):
                expansionFinancial.PriorityCost(observation,profile,nativeProfile,arbiter,expansion,previousFinancial,financialAllowed);
            if(firstIncomeCost==0&&homeEconomyReady&&!initialGrowthCommitmentPending)
                firstIncomeCost=expansionFinancial.FundedGrowthCost(observation,profile,nativeProfile,arbiter,expansion,previousFinancial,financialAllowed,budget.Available+(technologyFunding.HasAcceptedScience(budget,arbiter)?0:budget.Capture().Reserved.Where(AiTechnologyFunding.IsFunding).Sum(e=>(long)e.Amount)));
            firstIncomeCost=Math.Max(firstIncomeCost,localMineCost);
            var doctrineCore=!initialGrowthCommitmentPending&&!missingScout&&!threatened&&!urgentRepair&&!TechnologyPlan.PriorityResearch?
                doctrine.MissingCoreProduction(observation,profile,nativeProfile,budget.Capture()):null;
            if(doctrineCore!=null&&!openingExecutor.AllowsNormalProductionFunding(observation,profile,nativeProfile,doctrineCore,initialGrowthCommitmentPending))doctrineCore=null;
            int doctrineCoreProtection=doctrineCore==null?0:PlayableUnitRules.Cost(profile,doctrineCore.Action.UnitKind);
            int continuationProtection=openingExecutor.HasContinuationCommitment(nativeProfile)?openingExecutor.HomeEconomyFundingProtection(observation,profile,nativeProfile,budget.Capture()):0;
            var continuationActions=continuationProtection>0?new HashSet<string>(openingExecutor.MacroRequests(observation,profile,nativeProfile,Array.Empty<AiEconomyCandidate>())
                .Where(c=>c.Policy=="economy"&&(c.Legal||c.Reason=="insufficient credits")).Select(c=>AiEconomyAdmission.IntentId(c.Policy,c.Action)),StringComparer.Ordinal):null;
            bool factoryOutpostProspect=expansionFinancial.HasOutpostProspect(observation,profile,nativeProfile,arbiter,expansion);
            bool outpostProspect=expansion.AllowOutposts&&factoryOutpostProspect;
            bool preferTwoProducers=openingExecutor.PrefersTwoProducers(nativeProfile,outpostProspect);
            bool oneProducer=AiEconomicInvestmentPlanner.ProducerCount(observation)==1;
            bool hasScience=AiEconomicInvestmentPlanner.HasScience(observation);
            var doctrineProducers=doctrine.ProducerRequests(observation,profile).Where(candidate=>
                (!nativeProfile.OpeningPlans&&!AiProfile.UsesExpertPolicy(Difficulty))||AiEconomicInvestmentPlanner.MixRejection(observation,profile,nativeProfile,
                    candidate.Action.BuildingKind,candidate.Action.SiteId)==null).ToArray();
            bool plans=nativeProfile.OpeningPlans;
            bool ownedOutpost=plans&&observation.Sites.Any(s=>s.Owner==observation.Owner&&s.Ready&&s.Site.Kind==PlayableBuildingKind.Outpost);
            if(ownedOutpost||plans&&opening.Opening==PlayableAiOpening.GreedySafe&&technologyEmergency)preferTwoProducers=true;
            // On the last pad, compare the first science center with an optional
            // complementary producer. The opening still owns missing essential lines.
            bool lastSciencePad=Difficulty==AiDifficulty.Veteran&&plans&&oneProducer&&!hasScience&&!ownedOutpost&&!technologyEmergency&&
                (openingExecutor.Air||doctrineProducers.Any(c=>c.Action.BuildingKind==PlayableBuildingKind.Hangar)||
                 TechnologyPlan.PriorityResearch||doctrine.ScienceSupportDemand(observation,nativeProfile).HasValue||openingExecutor.FastTech)&&
                AiEconomicInvestmentPlanner.ScienceIncomeRejection(observation,profile,nativeProfile)==null&&
                !AiEconomicInvestmentPlanner.HasIncomeSlot(observation,nativeProfile,competingNextSlot:true);
            if(lastSciencePad)preferTwoProducers=false;
            // When both projects are funded, an unavailable second line cannot
            // veto a useful science center on a spare pad indefinitely.
            bool canFundBoth=SeniorProduction&&budget.Available>=scaling.StartupFund+
                TerritoryRules.Cost(profile,PlayableBuildingKind.ScientificCenter);
            bool waitForSecond=preferTwoProducers&&oneProducer&&(!canFundBoth||scaling.CanScale);
            bool prioritizeSecond=waitForSecond&&!hasScience&&!TechnologyPlan.PriorityResearch;
            bool scienceBranch=(!AiProfile.UsesExpertPolicy(Difficulty)||plans)&&!preferTwoProducers&&oneProducer&&
                (!outpostProspect||plans&&!ownedOutpost);
            if(plans&&scienceBranch&&!hasScience&&!technologyEmergency)doctrineProducers=Array.Empty<AiEconomyCandidate>();
            var investment=AiEconomicInvestmentPlanner.Plan(observation,profile,nativeProfile,scaling,homeEconomyReady,threatened||urgentRepair,
                AiEconomicInvestmentPlanner.Demand(budget),initialGrowthCommitmentPending,checked(scoutProtection+doctrineCoreProtection),budget.Available+(technologyFunding.HasAcceptedScience(budget,arbiter)?0:budget.Capture().Reserved.Where(AiTechnologyFunding.IsFunding).Sum(e=>(long)e.Amount)),doctrine.Ready?doctrine.GroundProductionKind(observation,nativeProfile):PlayableEntityKind.Tank,preferTwoProducers,outpostProspect);
            bool missingUsefulScience=TechnologyPlan.FundingGoal!=null&&!initialGrowthCommitmentPending&&
                !observation.Buildings.Any(b=>b.Owner==observation.Owner&&b.Health>0&&b.Kind==PlayableBuildingKind.ScientificCenter);
            // The first safe income capture supplies growth without consuming home
            // slots. Useful missing science can precede another discretionary factory.
            if(doctrineProducers.Any(c=>c.Legal||c.Reason=="insufficient credits")||openingExecutor.HasContinuationCommitment(nativeProfile)||!openingExecutor.Capture().InitialForceFulfilled||!plans&&openingExecutor.Air&& !observation.Buildings.Any(b=>b.Owner==observation.Owner&&b.Kind==PlayableBuildingKind.Factory)||firstIncomeCost>0||
                investment?.Candidate.Action.BuildingKind==PlayableBuildingKind.Factory&&(missingUsefulScience&&!prioritizeSecond||
                    scienceBranch&&!observation.Buildings.Any(b=>b.Owner==observation.Owner&&b.ScientificCenterUpgraded&&b.Health>0&&b.Phase==ConstructionPhase.Ready)))investment=null;
            // On a developed outpost an optional refinery can repeatedly spend the
            // first center's budget even when its site and ongoing income are ready.
            if(missingUsefulScience&&ownedOutpost&&investment?.Candidate.Action.BuildingKind==PlayableBuildingKind.Refinery&&
                AiEconomicInvestmentPlanner.HasRefineryAndTwoWorkingFactories(observation,investment.Candidate.Action.SiteId)&&
                new AiEconomyPlanner(roster).InfrastructureRequests(observation,profile,TechnologyPlan.FundingGoal,nativeProfile)
                    .Any(c=>c.Legal||c.Reason=="insufficient credits"))
                investment=null;
            AiEconomicInvestmentPlanner.RememberDemand(observation,profile,budget,investment);
            bool preserveScience=technologyFunding.HasAcceptedScience(budget,arbiter);
            bool priorityResearch=TechnologyPlan.PriorityResearch;
            bool deferTechnology=!preserveScience&&!priorityResearch&&(prioritizeSecond||investment!=null&&
                (investment.Candidate.Action.BuildingKind==PlayableBuildingKind.Factory||!missingUsefulScience));
            if(plans&&!hasScience&&(ownedOutpost||waitForSecond))
                deferTechnology=ownedOutpost?AiEconomicInvestmentPlanner.ScienceIncomeRejection(observation,profile,nativeProfile)!=null:true;
            int protectedFunds=0;
#if UNITY_INCLUDE_TESTS
            int productiveCycleReadback=0,initialForceProtectionReadback=0;
#endif
            // A useful idle-line cycle must remain payable outside discretionary savings.
            // Its actual composition/admission and current gameplay price select the band.
            var held=budget.Capture();
            if(held.Reserved.Any(launches.IsStartup))
            {
                // Pure preflight only: own discretionary savings cannot hide a useful
                // old-line cycle. All other holds, safety and unpaid invoices stay counted.
                var withoutOwnSavings=new AiBudgetState(held.OwnerId,held.Generation,held.Liquid,held.SafetyReserve,held.PaidTotal,
                    held.Reserved.Where(e=>!AiTechnologyFunding.IsFunding(e)),held.Unpaid,held.Paid,held.ReservationLifetimeTicks,held.AdmittedDecision,held.AdmittedAction,held.RepairPaidTotal);
                var usefulCycle=composition.Assess(observation,profile,nativeProfile,withoutOwnSavings,ScoutBudget,
                    observation.Buildings.Where(b=>launches.ContainsProducer(b.Id)).Select(b=>b.Id),usefulScoutDemand:usefulScout,massAirThreat:massAir);
                int productiveCycle=usefulCycle.Candidates.Where(c=>c.Legal&&c.Policy=="production"&&PlayableUnitRules.ProductionKind(c.Action.Kind).HasValue).Select(c=>PlayableUnitRules.Cost(profile,c.Action.UnitKind)).DefaultIfEmpty(0).Min();
#if UNITY_INCLUDE_TESTS
                productiveCycleReadback=productiveCycle;
#endif
                protectedFunds=Math.Max(protectedFunds,productiveCycle);
            }
            int initialForceProtection=openingExecutor.InitialForceFundingProtection(observation,profile,nativeProfile,held);
            int openingProtection=openingExecutor.HomeEconomyFundingProtection(observation,profile,nativeProfile,held,out int refineryQuote);
            if(localMineCost==0)
                protectedFunds=Math.Max(protectedFunds,doctrineProducers.Where(c=>c.Legal||c.Reason=="insufficient credits").Select(c=>TerritoryRules.Cost(profile,c.Action.BuildingKind)).DefaultIfEmpty(0).Min());
#if UNITY_INCLUDE_TESTS
            initialForceProtectionReadback=initialForceProtection;
#endif
#if UNITY_INCLUDE_TESTS
            long startupProtection=scaling.CanScale||scaling.ScalingReason=="factory startup fund unavailable"?scaling.StartupFund:0L;
#endif
            // Position development competes with discretionary growth quotes while
            // retaining opening, scout and existing paid/startup ledger protections.
            protectedFunds=Math.Max(protectedFunds,doctrineCoreProtection);
            int commonProtection=protectedFunds;
            protectedFunds=Math.Max(commonProtection,checked(initialForceProtection+openingProtection));
            int positionProtectedFunds=checked(protectedFunds+scoutProtection);
            int startupProtectionQuote=localMineCost==0&&!lastSciencePad&&!priorityResearch&&!(missingUsefulScience&&AiEconomicInvestmentPlanner.ProducerCount(observation)>=2)&&(scaling.CanScale||scaling.ScalingReason=="factory startup fund unavailable")?(int)scaling.StartupFund:0;
            int investmentProtection=investment!=null&&!preserveScience&&!priorityResearch?investment.Credits:0;
            int ProtectGrowth(int openingQuote,bool includeStartup=true)
            {
                int openingAndArmy=checked(initialForceProtection+openingQuote);
                int withStartup=checked(Math.Max(commonProtection,openingAndArmy)+(includeStartup?startupProtectionQuote:0));
                return checked(Math.Max(withStartup,investmentProtection)+scoutProtection);
            }
            protectedFunds=ProtectGrowth(openingProtection);
            // These two options buy the same missing opening income. Release
            // only the competing unaccepted Refinery quote for the Mine bid.
            int earlyMineProtection=ProtectGrowth(openingProtection-refineryQuote);
            // A local growth proposal is not exclusive ownership of the entire
            // development budget. Safe capture keeps its ordinary ledger admission.
#if UNITY_INCLUDE_TESTS
            if(FundingReadbacksEnabledFor("ExpansionFinancialAdmissionInputs"))FundingReadback("ExpansionFinancialAdmissionInputs",new{FinancialAllowed=financialAllowed,Threatened=threatened,UrgentRepair=urgentRepair,AllowsExpansion=openingExecutor.AllowsExpansion,
                ProtectedFunds=protectedFunds,ProtectionSources=new{Scout=scoutProtection,ProductiveCycle=productiveCycleReadback,InitialForce=initialForceProtectionReadback,Startup=startupProtection,Investment=investment?.Credits??0},FirstIncomeCost=firstIncomeCost,
                PreviousFinancial=previousFinancial,LedgerBeforeTechnologyAllocation=budget.Capture(),DynamicSites=observation.Sites.ToArray(),DiscoveredObjectives=observation.PublicScoutObjectives.ToArray(),
                ActorClaims=new{Army=armies.Capture().Armies.SelectMany(a=>a.Members).Distinct().OrderBy(id=>id).ToArray(),Pending=pendingItems.SelectMany(i=>i.Action.EntityIds).Distinct().OrderBy(id=>id).ToArray()},
                Explorers=observation.Entities.Where(e=>e.Owner==observation.Owner&&e.Kind==PlayableEntityKind.Explorer).Select(e=>new{e.Id,e.Health,e.Moving,e.Position,e.CurrentOrder,e.NavigationOutcome}).ToArray()});
#endif
            var positionKnowledge=knowledge.Capture();
            var positionPhase=openingExecutor.Capture().Phase;
            bool productiveConstruction=normalEconomy.Candidates.Any(c=>c.Policy=="economy"&&c.Action.Kind==PlayableCommandKind.BuildAt&&
                (c.Action.BuildingKind==PlayableBuildingKind.Refinery||c.Action.BuildingKind==PlayableBuildingKind.Factory||c.Action.BuildingKind==PlayableBuildingKind.Hangar)&&
                (c.Legal||c.Reason=="insufficient credits"));
            bool discretionaryDefense=firstIncomeCost==0&&continuationProtection==0&&!urgentRepair&&!essentialScale&&
                !priorityResearch&&investment==null&&!productiveConstruction&&!initialGrowthCommitmentPending&&
                !openingExecutor.MissingEssentialEconomy(observation,nativeProfile);
            var positionChoices=AiPositionDevelopmentPlanner.Plan(observation,profile,nativeProfile,opening.WithPhase(positionPhase),
                positionKnowledge,true,openingExecutor.Air,pendingItems.Select(item=>item.Action).ToArray(),nativeConfig.Difficulty,raidPreparation.NeedsSentry?raidPreparation.Bearing:(NavPoint?)null);
            int NextOrdersCost()
            {
                var readyStudy=TechnologyPlan.Action;
                if(readyStudy?.Kind!=PlayableCommandKind.QueueResearch||
                    observation.OwnerResearch.Any(r=>r.Active&&r.CenterId==readyStudy.EntityIds[0]))
                    return dueProductionCost;
                // Once first military science is in use, its next unreserved study
                // can compete with the first income retrofit on equal terms.
                bool firstRetrofit=observation.OwnerResearch.Any(r=>r.Complete&&r.Kind!=PlayableResearchKind.ScientificCenterUpgrade)&&
                    !observation.Buildings.Any(b=>b.Owner==observation.Owner&&b.Health>0&&b.Kind==PlayableBuildingKind.Refinery&&
                        (b.RefineryUpgraded||b.PrivateState?.Upgrade?.Active==true));
                if(firstRetrofit)return dueProductionCost;
                double uncovered=Math.Max(0,PlayableResearchRules.Cost(profile,readyStudy.ResearchKind)-
                    AiTechnologyFunding.CoveredAmount(budget.Capture(),readyStudy.ResearchKind,profile));
                return checked(dueProductionCost+(int)Math.Ceiling(uncovered));
            }
            int nextOrderProtection=NextOrdersCost();
            var positionSaving=AiPositionDevelopmentFunding.Quote(observation,profile,nativeProfile,arbiter,
                positionChoices.Where(c=>c.Action.Kind==PlayableCommandKind.UpgradeRefinery).ToArray(),positionProtectedFunds,
                continuationProtection==0&&!urgentRepair&&!openingExecutor.MissingEssentialEconomy(observation,nativeProfile)&&
                !pendingItems.Any(p=>p.PolicyName=="economy")&&!priorityResearch&&firstIncomeCost==0&&
                (nextOrderProtection==0||budget.Available>=Math.Max(nextOrderProtection,positionProtectedFunds)+profile.RefineryUpgradeCost));
            int positionPrice=positionSaving?.Credits??0;
            int discretionaryProtection=Math.Max(continuationProtection,Math.Max(doctrineCoreProtection,positionSaving!=null?checked(positionProtectedFunds+positionPrice):0));
            int? discretionaryFundingGuard=discretionaryProtection>0?(int?)discretionaryProtection:null;
            // Reconcile only unaccepted discretionary research through its existing
            // allocator; accepted science, invoices and startup reservations stay owned.
            technologyFunding.Observe(observation,profile,nativeProfile,budget,arbiter,TechnologyPlan,CanFundTechnology(observation,urgentRepair,essentialScale&&!priorityResearch&&!missingUsefulScience)&&!deferTechnology,protectedFunds,Math.Max(firstIncomeCost,positionPrice));
            // The chosen upgrade pays its own quote. Only competing decisions
            // must keep that price on top of the other protected funds.
            int positionPurchaseProtection=protectedFunds;
            if(positionSaving!=null)
            {
                int positionProtection=checked(positionProtectedFunds+positionPrice);
                protectedFunds=Math.Max(protectedFunds,positionProtection);
                earlyMineProtection=Math.Max(earlyMineProtection,positionProtection);
            }
#if UNITY_INCLUDE_TESTS
            if(FundingReadbacksEnabledFor("TechnologyAllocation"))FundingReadback("TechnologyAllocation",new{ProtectedFunds=protectedFunds,MissingScout=missingScout,UrgentRepair=urgentRepair,EssentialScale=essentialScale,ScalingReason=scaling.ScalingReason,Startup=scaling.StartupFund,Ledger=budget.Capture().Reserved.Where(e=>AiTechnologyFunding.IsFunding(e)).Select(e=>new{e.Id,e.Amount,e.CreatedTick,e.ExpiresTick}).ToArray()});
#endif
#if UNITY_INCLUDE_TESTS
            var afterTechnologyAllocation=captureExpansionDecisionReadback?budget.Capture():null;
#endif
            // An entirely protected first-wave bank cannot begin useful savings.
            // Do not age a new zero goal into a permanent expiry before it can be
            // funded. Existing goals keep their original clocks and tombstones.
            bool incomeFundingAllowed=financialAllowed&&(!initialGrowthCommitmentPending||budget.Available>protectedFunds);
            expansionFinancial.Observe(observation,profile,nativeProfile,openingExecutor,budget,arbiter,expansion,previousFinancial,protectedFunds,incomeFundingAllowed);
            if(reinforcement)
            {
                var admitted=Propose(AiOrbitalPolicy.Policy,orbitalAction,()=>{},_=>{},1,protectedFunds);
                if(admitted==null&&orbitalAction.EntityIds.Count>0)
                {
                    var fallback=AiOrbitalPolicy.Plan(observation,profile,nativeProfile,knowledge.Capture(),doctrine.Personality,records,
                        opening.SourceIdentity,allowLinkedReinforcement:false);
                    if(fallback?.TargetId==OrbitalAbilities.Reinforcement)
                        Propose(AiOrbitalPolicy.Policy,fallback,()=>{},_=>{},1,protectedFunds);
                }
            }
            int financialSite=expansionFinancial.ActiveSite(arbiter);
            bool financialReady=expansionFinancial.Ready(profile,budget,arbiter,observation.Tick);
            int preparationScoutSite=financialAllowed&&financialSite!=0?
                expansionFinancial.PreparationSite(observation,profile,nativeProfile,budget,arbiter,expansion,openingExecutor.AllowsExpansion):0;
            if(preparationScoutSite==0&&financialAllowed)preparationScoutSite=LocalMinePreparation(observation);
            if(preparationScoutSite==0)
            {
                var heldExpansion=expansion.Capture();
                if(heldExpansion.SiteId>0&&scoutPlanner.IsPreparationActor(armies,heldExpansion.SiteId,heldExpansion.ActorId))preparationScoutSite=heldExpansion.SiteId;
            }
#if UNITY_INCLUDE_TESTS
            var afterFinancialAllocation=captureExpansionDecisionReadback?budget.Capture():null;
            if(FundingReadbacksEnabledFor("ExpansionFinancialAllocation"))FundingReadback("ExpansionFinancialAllocation",new{FinancialAllowed=financialAllowed,FirstIncomeCost=firstIncomeCost,ProtectedFunds=protectedFunds,
                PreviousFinancial=previousFinancial,BeforeFinanceDetach=beforeFinanceDetach,AfterTechnologyAllocation=afterTechnologyAllocation,AfterFinancialAllocation=budget.Capture()});
#endif
            EconomyPlan=ComposeEconomy(); // Real ledger after allocation, never the preflight band.
            TechnologyPlan=technology.PlanWithProduction(observation,profile,nativeProfile,budget.Capture(),TechnologyEmergency(observation),roster,technologyFunding.Preferred(arbiter),armyResearchPolicy,doctrine,usefulProductionPending:compositionAssessment.Candidates.Any(c=>c.Policy=="production"&&c.Legal),massAirThreat:massAir,nextProductionCost:nextProductionCost);
#if UNITY_INCLUDE_TESTS
            if(FundingReadbacksEnabledFor("TechnologyPlanAfterFunding"))FundingReadback("TechnologyPlanAfterFunding",new{Reason=TechnologyPlan.Reason,Action=TechnologyPlan.Action==null?null:new{TechnologyPlan.Action.Kind,TechnologyPlan.Action.ResearchKind},Goal=TechnologyPlan.FundingGoal==null?null:new{TechnologyPlan.FundingGoal.Research,TechnologyPlan.FundingGoal.Utility},Branches=TechnologyPlan.Branches.Select(b=>new{Research=b.Descriptor.Kind,Progress=b.Progress.ToString(),b.Utility,b.MissingCost,b.WaitingSeconds,b.AffectedValue}).ToArray()});
#endif
            if(deferTechnology)TechnologyPlan=new AiTechnologyPlan(TechnologyPlan.Branches.ToArray(),null,null,
                prioritizeSecond?"midgame production before new science":investment?.Reason??"outpost production commitment");
            EconomyPlan=new AiEconomyPlan(EconomyPlan.Candidates.Concat(new AiEconomyPlanner(roster).InfrastructureRequests(observation,profile,TechnologyPlan.Infrastructure,nativeProfile)),EconomyPlan.ExpansionSiteIds,EconomyPlan.ExpansionReason,EconomyPlan.Capacity);
            EconomyPlan=new AiEconomyPlan(openingExecutor.MacroRequests(observation,profile,nativeProfile,EconomyPlan.Candidates,initialGrowthCommitmentPending,doctrineProducers),EconomyPlan.ExpansionSiteIds,EconomyPlan.ExpansionReason,EconomyPlan.Capacity);
            if(investment!=null)
            {
                var investCandidate=investment.Candidate;
                EconomyPlan=new AiEconomyPlan(new[]{investCandidate}.Concat(EconomyPlan.Candidates.Where(c=>AiEconomyAdmission.IntentId(c.Policy,c.Action)!=AiEconomyAdmission.IntentId(investCandidate.Policy,investCandidate.Action)).Select(c=>
                    c.Policy=="production"&&!investment.AllowsProduction(budget.Available,PlayableUnitRules.Cost(profile,c.Action.UnitKind),launches.ReservationFor(c.Action)!=null,
                        missingScout&&c.Action.UnitKind==PlayableEntityKind.Explorer||doctrineCore!=null&&c.Action.UnitKind==doctrineCore.Action.UnitKind)?
                    new AiEconomyCandidate(c.Policy,c.Action,c.Reason??investment.Reason,c.Priority):c)),EconomyPlan.ExpansionSiteIds,EconomyPlan.ExpansionReason,EconomyPlan.Capacity);
            }
            bool FreshActor(int id)
            {
                if(raidPreparation.HomeGuard.Contains(id))return false;
#if UNITY_INCLUDE_TESTS
                bool tacticalUnclaimed=armies.ArmyFor(id)==0;
                if(!AiExpansionPlanner.Guard(OwnerId,observation.Tick,0,id,"actor-tactical-owner",tacticalUnclaimed))return false;
                bool noPendingAction=!pendingItems.Any(i=>i.Action.EntityIds.Contains(id));
                return AiExpansionPlanner.Guard(OwnerId,observation.Tick,0,id,"actor-pending-action",noPendingAction);
#else
                return armies.ArmyFor(id)==0&&!pendingItems.Any(i=>i.Action.EntityIds.Contains(id));
#endif
            }
            bool OpeningIncomeActor(int id)=>!openingExecutor.EarlyGroundPending||openingExecutor.GroundScout==id;
            bool FreshFinancialActor(int id)=>OpeningIncomeActor(id)&&(FreshActor(id)||
                preparationScoutSite>0&&scoutPlanner.IsPreparationActor(armies,preparationScoutSite,id)&&!pendingItems.Any(i=>i.Action.EntityIds.Contains(id)));
            bool AdmissibleNewSite(int id)=>(teamAssignment==null||!teamAssignment.DeniedSites.Contains(id))&&!expansionFinancial.IsExpiredFingerprint(observation.Sites.FirstOrDefault(s=>s.Site.Id==id),arbiter);
            expansion.PreferRemote=expansionFinancial.RemotePreference(observation,nativeProfile,arbiter);
            expansion.LocalSiteId=expansionFinancial.LocalSite(observation,profile,nativeProfile,arbiter,expansion);
            PlayableAiAction expansionAction=null;
            bool earlyMineProposed=false;
            bool earlyMineCommitted=false;
            if(!threatened&&openingExecutor.AllowsExpansion)
            {
                if(expansion.Capture().SiteId!=0)
                {
                    // A live owner commitment continues through the ordinary planner even
                    // when a separate financial memo is no longer ready.
                    var continuing=expansion.Fork();
                    earlyMineCommitted=expansionFinancial.BootstrapActive(arbiter)&&observation.Sites.Any(s=>
                        s.Site.Id==continuing.Capture().SiteId&&s.Site.Kind==PlayableBuildingKind.Mine);
                    expansionAction=continuing.TryPlan(observation,profile,nativeProfile,0,FreshActor,AdmissibleNewSite);
                    Propose("expansion",expansionAction,()=>expansion=continuing,continuing.ObserveReceipt,1);
                }
                else if(!expansionFinancial.BootstrapActive(arbiter))
                {
                    bool financeIntentAdded=false;
                    if(financialSite!=0&&expansionFinancial.Ready(profile,budget,arbiter,observation.Tick))
                    {
                        var financial=expansion.Fork();
                        var candidate=financial.TryPlan(observation,profile,nativeProfile,financialSite,FreshFinancialActor,AdmissibleNewSite);
                        var intent=Propose("expansion",candidate,()=>expansion=financial,financial.ObserveReceipt,1);
                        if(intent!=null){expansionAction=candidate;financeIntentAdded=true;}
                    }
                    if(!financeIntentAdded&&financialAllowed&&(openingExecutor.PreferOpeningMine(observation,nativeProfile)||
                        expansion.PreferredMineSite>0&&!initialGrowthCommitmentPending))
                    {
                        // Spend only after the first wave and existing growth/production
                        // protections. Reuse the local, safe, profitable Mine admission.
                        var openingMine=expansion.Fork();
                        int localSite=expansion.PreferredMineSite;
                        var candidate=openingMine.TryPlan(observation,profile,nativeProfile,localSite,
                            localSite!=0&&localSite==preparationScoutSite?FreshFinancialActor:id=>OpeningIncomeActor(id)&&FreshActor(id),
                            AdmissibleNewSite,earlyMine:true);
                        if(Propose("expansion",candidate,()=>expansion=openingMine,openingMine.ObserveReceipt,1,protectedFunds)!=null)
                        {expansionAction=candidate;financeIntentAdded=true;}
                    }
                    if(!financeIntentAdded)
                    {
                        // The one fallback cannot reuse the active financial site or an
                        // unchanged expiry tombstone; its ordinary startup must fit free cash
                        // after every hold and the higher protected bands.
                        bool AdmissibleFallbackSite(int id)=>id!=financialSite&&AdmissibleNewSite(id);
                        var ordinary=expansion.Fork();
                        expansionAction=ordinary.TryPlan(observation,profile,nativeProfile,0,id=>OpeningIncomeActor(id)&&FreshActor(id),AdmissibleFallbackSite);
                        Propose("expansion",expansionAction,()=>expansion=ordinary,ordinary.ObserveReceipt,1,protectedFunds);
                    }
                }
                // A rush has a single income purchase on the critical path
                // to its first troops. Let the faster home build own that path.
                else if(financialAllowed&&openingExecutor.RequiredHomeRefineryCount(nativeProfile)>1&&
                    openingExecutor.OpeningIncomeShortfall(observation,nativeProfile)>held.Unpaid.Count(e=>
                        e.Action.Kind==PlayableCommandKind.BuildAt&&(e.Action.BuildingKind==PlayableBuildingKind.Refinery||e.Action.BuildingKind==PlayableBuildingKind.Mine))&&
                    EconomyPlan.Candidates.Any(c=>c.Policy=="economy"&&c.Action.BuildingKind==PlayableBuildingKind.Refinery&&
                        (c.Legal||c.Reason=="insufficient credits")))
                {
                    var early=expansion.Fork();
                    int localSite=expansion.PreferredMineSite;
                    expansionAction=early.TryPlan(observation,profile,nativeProfile,localSite,
                        localSite!=0&&localSite==preparationScoutSite?FreshFinancialActor:FreshActor,AdmissibleNewSite,earlyMine:true);
                    earlyMineProposed=Propose("expansion",expansionAction,()=>expansion=early,early.ObserveReceipt,1,earlyMineProtection,openingIncomeAlternative:true)!=null;
                }
            }
#if UNITY_INCLUDE_TESTS
            if(PreselectionReadbackForTests!=null&&(PreselectionReadbackOwnerFilterForTests==null||PreselectionReadbackOwnerFilterForTests==OwnerId))
            {
                long preselectionStarted=Stopwatch.GetTimestamp();
                bool PreselectionFreshActor(int id)=>armies.ArmyFor(id)==0&&!pendingItems.Any(i=>i.Action.EntityIds.Contains(id));
                bool PreselectionAdmissibleSite(int id)=>id!=financialSite&&AdmissibleNewSite(id);
                var counterfactual=expansion.Fork().TryPlan(observation,profile,nativeProfile,0,PreselectionFreshActor,PreselectionAdmissibleSite);
                var counterfactualIntent=counterfactual==null?null:Proposal("expansion",counterfactual,observation,1);
                if(!AiExpansionFinancial.FullyFundable(budget,protectedFunds,counterfactualIntent))counterfactualIntent=null;
                var counterfactualRejection=counterfactualIntent==null?null:armies.Reject(counterfactualIntent);
                var actualIntent=proposals.SingleOrDefault(p=>p.Policy=="expansion");
                PreselectionReadbackForTests(new PlayableAiPreselectionReadback(observation,budget.Capture(),protectedFunds,
                    expansionFinancial.ActiveSite(arbiter),expansionFinancial.Ready(profile,budget,arbiter,observation.Tick),threatened,urgentRepair,
                    openingExecutor.AllowsExpansion,lastDecisionTick,DecisionIntervalTicks,ObservationDelayTicks,
                    armies.Capture().Armies.SelectMany(a=>a.Members),pendingItems.SelectMany(p=>p.Action.EntityIds),expansion.Capture(),
                    expansion.Fork(),knowledge.Capture(),records,counterfactual,
                    counterfactualIntent==null?null:new PlayableAiIntentReadback(counterfactualIntent,counterfactualRejection),
                    pendingItems.Any(p=>p.PolicyName=="expansion"),actionLimit-pendingItems.Count,expansionAction,
                    actualIntent==null?null:new PlayableAiIntentReadback(actualIntent,armies.Reject(actualIntent))));
                PreselectionReadbackElapsedStopwatchTicksForTests+=Stopwatch.GetTimestamp()-preselectionStarted;
                PreselectionReadbackOwnerCallsForTests++;
            }
#endif
            bool RaidSentry(PlayableAiAction a)=>raidPreparation.NeedsSentry && a.Kind==PlayableCommandKind.BuildAt &&
                a.SiteId==observation.HomeSiteId && a.BuildingKind==PlayableBuildingKind.SentryTurret;
            var sentry=positionChoices.FirstOrDefault(c=>RaidSentry(c.Action));
            if(sentry!=null && Available("economy") && !infrastructure.ClaimsSlot(sentry.Action.SiteId,sentry.Action.SlotId))
            {
                var planner=economy.Fork();
                Propose("economy",planner.Admit(observation,sentry.Action),()=>economy=planner,planner.ObserveReceipt,2);
            }
            if(continuationProtection==0)
            {
                ProposePositionDevelopment(observation,proposals,positionPurchaseProtection,urgentRepair,
                    positionChoices.Where(c=>!RaidSentry(c.Action)&&(discretionaryDefense||c.Action.Kind==PlayableCommandKind.UpgradeRefinery)).ToArray(),
                    positionSaving,NextOrdersCost());
            }
            var defenseRetrofit=discretionaryDefense&&!threatened&&positionPhase==PlayableAiOpeningPhase.Complete&&
                infrastructure.Capture().SiteId==0&&!pendingItems.Any(item=>item.Action.Kind==PlayableCommandKind.BuildAt&&TerritoryRules.Defensive(item.Action.BuildingKind))?
                AiPositionDevelopmentPlanner.Retrofit(observation,profile,nativeProfile,positionKnowledge,nativeConfig.Difficulty,
                    Math.Max(0,budget.Available-protectedFunds)):null;
            IEnumerable<AiEconomyCandidate> infrastructureChoices=infrastructure.Plan(observation,profile,nativeProfile,scaling,
                financialAllowed?Math.Max(0,budget.Available-protectedFunds):0,
                doctrine.Ready?doctrine.GroundProductionKind(observation,nativeProfile):PlayableEntityKind.Tank,TechnologyPlan.FundingGoal,
                factoryOutpostProspect,financialAllowed?Math.Max(0,budget.Available-ProtectGrowth(openingProtection,includeStartup:false)):0,
                missingGroundLine:SeniorProduction&&doctrine.NeedsGroundFactory(observation,profile));
            if(defenseRetrofit!=null)
                infrastructureChoices=infrastructureChoices.Append(new AiEconomyCandidate("infrastructure",defenseRetrofit,null,0));
            foreach(var candidate in infrastructureChoices.Where(c=>c.Legal&&
                (c.Action.Kind!=PlayableCommandKind.SellBuilding||!launches.ContainsProducer(c.Action.EntityIds.Single()))))
            {if(!Available("infrastructure"))break;var ip=infrastructure.Fork();Propose("infrastructure",ip.Admit(observation,candidate.Action,budget),()=>infrastructure=ip,ip.ObserveReceipt,candidate.Priority,candidate.Priority==0?discretionaryFundingGuard:null);}
            var upgradeGroundKind=doctrine.Ready?doctrine.GroundProductionKind(observation,nativeProfile):PlayableEntityKind.Tank;
            bool considerProducerUpgrade=financialAllowed&&homeEconomyReady&&openingExecutor.Capture().InitialForceFulfilled&&
                !initialGrowthCommitmentPending&&!missingScout;
            bool productiveUpgrade=SeniorProduction&&!priorityResearch&&observation.OwnerResearch.Any(r=>r.Active||r.Complete)&&
                scaling.MeasuredTicks>=AiProfile.SecondsToTicks(nativeProfile.Value("economy.incomeWindowSeconds"),30)&&
                scaling.Utilization>=nativeProfile.Value("economy.factoryUtilization")&&scaling.BlockedExits==0&&
                scaling.PopulationWaitingLines==0&&budget.Available-protectedFunds>=nextProductionCost+
                    PlayableResearchRules.Cost(profile,PlayableResearchKind.ScientificCenterUpgrade);
            var upgrade=considerProducerUpgrade?
                AiEconomicInvestmentPlanner.BuildingUpgrade(observation,profile,nativeProfile,upgradeGroundKind,
                    Math.Max(0,budget.Available-protectedFunds),!scienceBranch&&!productiveUpgrade&&(TechnologyPlan.FundingGoal!=null||TechnologyPlan.Action!=null),prioritizeAirDefense:massAir,waitingProductionCost:Math.Max(0,nextProductionCost-protectedFunds)):null;
            AiIntent producerUpgrade=null;
            if(upgrade?.Kind==PlayableCommandKind.UpgradeProducer&&Available("economy"))
            {
                var e=economy.Fork();
                producerUpgrade=Propose("economy",e.Admit(observation,upgrade),()=>economy=e,e.ObserveReceipt,1,protectedFunds);
            }
            bool preparingOpeningMine=financialAllowed&&expansionFinancial.BootstrapActive(arbiter)&&
                openingExecutor.DrawLocalMine(nativeProfile)&&openingExecutor.RequiredHomeRefineryCount(nativeProfile)>1&&
                scoutPlanner.HasRecentPreparation(armies,expansion.PreferredMineSite,observation.Tick,
                    AiProfile.SecondsToTicks(nativeProfile.Value("economy.reservationExpirySeconds"),30));
            // Production and defense can ask for the same unit on the same line.
            // Give that ordinary factory order the raid priority once.
            var raidRecruit=budget.Capture().Unpaid.Any(e=>e.Action.Kind==PlayableCommandKind.QueueExplorer)?null:
                raidPreparation.OrderExplorer(observation,profile);
            if(raidRecruit!=null)
            {
                string id=AiEconomyAdmission.IntentId("production",raidRecruit);
                var candidates=EconomyPlan.Candidates.Where(c=>AiEconomyAdmission.IntentId(c.Policy,c.Action)!=id)
                    .Append(new AiEconomyCandidate("production",raidRecruit,null,2));
                EconomyPlan=new AiEconomyPlan(candidates,EconomyPlan.ExpansionSiteIds,EconomyPlan.ExpansionReason,EconomyPlan.Capacity);
            }
            foreach(var candidate in EconomyPlan.Candidates.Where(c=>c.Legal&&Available(c.Policy)&&!expansion.ClaimsSite(c.Action.SiteId)&&!infrastructure.ClaimsSlot(c.Action.SiteId,c.Action.SlotId)))
            {
                if(candidate.Policy=="production"&&candidate.Action!=raidRecruit&&producerUpgrade!=null&&
                    candidate.Action.EntityIds.SequenceEqual(producerUpgrade.Action.EntityIds))continue;
                if(positionSaving!=null&&candidate.Policy=="production"&&candidate.Priority<2&&openingExecutor.Capture().InitialForceFulfilled&&launches.ReservationFor(candidate.Action)==null&&
                    !(missingScout&&candidate.Action.UnitKind==PlayableEntityKind.Explorer||doctrineCore!=null&&candidate.Action.UnitKind==doctrineCore.Action.UnitKind)&&
                    !positionSaving.AllowsProduction(budget.Available,PlayableUnitRules.Cost(profile,candidate.Action.UnitKind)))continue;
                if(candidate.Policy=="economy")
                {
                    bool refinery=candidate.Action.Kind==PlayableCommandKind.BuildAt&&candidate.Action.BuildingKind==PlayableBuildingKind.Refinery;
                    if(refinery&&earlyMineCommitted&&openingExecutor.OpeningIncomeShortfall(observation,nativeProfile)==1)continue;
                    if(refinery&&preparingOpeningMine&&!earlyMineProposed&&
                        budget.Available<TerritoryRules.Cost(profile,PlayableBuildingKind.Refinery)+
                            TerritoryRules.Cost(profile,PlayableBuildingKind.Mine))continue;
                    var e=economy.Fork();
                    Propose("economy",e.Admit(observation,candidate.Action),()=>economy=e,e.ObserveReceipt,candidate.Priority,
                        continuationActions!=null&&continuationActions.Contains(AiEconomyAdmission.IntentId(candidate.Policy,candidate.Action))?null:discretionaryFundingGuard,
                        openingIncomeAlternative:refinery&&earlyMineProposed);
                }
                else
                {
                    var producer=observation.Buildings.First(b=>b.Id==candidate.Action.EntityIds[0]);
                    bool extraCycle=producer.QueueCount>0&&!PlayableUnitRules.RequiresTierThree(candidate.Action.UnitKind);
                    // Let the line empty when its affordable speed upgrade is next.
                    if(extraCycle && (!openingExecutor.Capture().InitialForceFulfilled ||
                        !producer.ProducerUpgraded && PlayableResearchRules.UpgradedCenterReady(observation.Buildings,observation.Owner) &&
                        financialAllowed && budget.Available-protectedFunds>=profile.ProducerUpgradeCost(producer.Kind)))continue;
                    var pr=production.Fork();
                    Propose("production",pr.Admit(observation,candidate.Action),()=>production=pr,pr.ObserveReceipt,
                        launches.ReservationFor(candidate.Action)!=null?1:candidate.Priority,extraCycle?protectedFunds:null);
                }
            }
            // A failed opening may still be saving for its missing original producer.
            // Keep the rebuilding quote, but let a different ready line use the surplus.
            if(SeniorProduction&&openingExecutor.Capture().Phase==PlayableAiOpeningPhase.Aborted&&
                Available("production")&&!proposals.Any(intent=>intent.Policy=="production")&&
                !EconomyPlan.Candidates.Any(c=>c.Policy=="production"&&c.Legal))
            {
                int recoveryQuote=Math.Max(protectedFunds,TerritoryRules.Cost(profile,openingExecutor.Producer));
                foreach(var candidate in compositionAssessment.Candidates.Where(c=>c.Policy=="production"&&c.Legal))
                {
                    var line=observation.Buildings.First(b=>b.Id==candidate.Action.EntityIds[0]);
                    if(line.QueueCount!=0||line.Kind==openingExecutor.Producer||line.SystemsDisabled)continue;
                    var pr=production.Fork();
                    if(Propose("production",pr.Admit(observation,candidate.Action),()=>production=pr,
                        pr.ObserveReceipt,candidate.Priority,recoveryQuote)!=null)break;
                }
            }
            if (!threatened && !urgentRepair && Available("production") && openingExecutor.Capture().InitialForceFulfilled)
            {
                foreach (var kind in HeavyProductionKinds)
                {
                    if (budget.Available - protectedFunds < PlayableUnitRules.Cost(profile, kind)) continue;
                    var order = PlanHeavyProduction(observation, kind);
                    if (order == null) continue;
                    var planner = production.Fork();
                    Propose("production", planner.Admit(observation, order), () => production = planner,
                        planner.ObserveReceipt, 1, protectedFunds);
                }
            }
            if(!threatened&&!urgentRepair&&Available("economy")&&openingExecutor.Capture().InitialForceFulfilled)
            {
                var workshop=PlanWorkshop(observation,Math.Max(0,budget.Available-protectedFunds));
                if(workshop!=null)
                {
                    var planner=economy.Fork();
                    Propose("economy",planner.Admit(observation,workshop),()=>economy=planner,
                        planner.ObserveReceipt,1,protectedFunds);
                }
            }
            var repairSupport = PlanSkatSupport(observation, Math.Max(0, budget.Available - protectedFunds));
            if (repairSupport?.Kind == PlayableCommandKind.BuildAt && Available("economy"))
            {
                var planner = economy.Fork();
                Propose("economy", planner.Admit(observation, repairSupport), () => economy = planner,
                    planner.ObserveReceipt, 0, protectedFunds + profile.SkatCreditCost);
            }
            else if (repairSupport?.Kind == PlayableCommandKind.QueueSkat && Available("production"))
            {
                var planner = production.Fork();
                Propose("production", planner.Admit(observation, repairSupport), () => production = planner,
                    planner.ObserveReceipt, 1, protectedFunds);
            }
            var raid=AiExplorerRaid.Plan(observation,profile,nativeProfile,knowledge.Capture(),armies,
                id=>RaidReserved(id)||committedRelayActors.Contains(id)||race?.Strike.Contains(id)==true&&race.Continue);
            if(raid!=null)Propose(AiExplorerRaid.Policy,raid,()=>{},_=>{},
                raid.SlotId==AiExplorerRaid.EscapeSlot||raid.Kind==PlayableCommandKind.Stop?2:1);
            var sc=scout.Fork();
            // Detached candidates compete through the arbiter's shared recipient
            // claims; an unselected expansion does not own its proposed actor.
            committedRelayActors.UnionWith(AiRelayObjectives.CaptureGuards(observation,profile));
            committedRelayActors.UnionWith(raidPreparation.HomeGuard);
            committedRelayActors.UnionWith(observation.Entities.Where(u=>u.Owner==observation.Owner&&AiExplorerRaid.Busy(u)).Select(u=>u.Id));
            var scoutAction=sc.Admit(observation,scoutPlanner.Plan(observation,knowledge.Capture(),armies,profile,nativeProfile,ScoutBudget,preparationScoutSite,reservedActors:committedRelayActors));
            bool scoutDisengagement=scoutAction!=null&&scoutAction.Kind!=PlayableCommandKind.Attack&&
                observation.Entities.Any(u=>scoutAction.EntityIds.Contains(u.Id)&&u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack&&armies.IsScoutMember(u.Id));
            Propose("scout",scoutAction,()=>{scoutPlanner.Commit(observation,scoutAction,armies,preparationScoutSite,nativeProfile);scout=sc;},
                sc.ObserveReceipt,scoutDisengagement?2:relayMap?1:0);
            // The pure technology plan applies the same productive prerequisite to
            // science infrastructure AND QueueResearch; opening/scout/ledger bands remain.
            int researchProtection=Math.Max(priorityResearch?0:continuationProtection,Math.Max(doctrineCoreProtection,positionSaving!=null&&!priorityResearch&&!technologyFunding.HasAcceptedScience(budget,arbiter)?checked(positionProtectedFunds+positionPrice):0));
            var researchAction=TechnologyPlan.Action;
            if(upgrade?.Kind==PlayableCommandKind.QueueResearch&&(researchAction==null||(scienceBranch||massAir||productiveUpgrade)&&!priorityResearch))
            {
                researchAction=upgrade;
                researchProtection=Math.Max(researchProtection,protectedFunds);
            }
            var re=research.Fork();Propose("research",re.Admit(observation,researchAction),()=>research=re,re.ObserveReceipt,0,researchProtection>0?(int?)researchProtection:null);

            var microPlan=combatMicro.Plan(observation,profile,nativeProfile,nativeConfig.Difficulty,armies);
            if(microPlan!=null)Propose(AiCombatMicroPolicy.Policy,microPlan.Action,()=>combatMicro.Commit(microPlan,Generation,observation.Tick),combatMicro.Receipt,microPlan.Survival?2:0);

            var free=observation.Population==null?0:Math.Max(0,observation.Population.Capacity-observation.Population.Living-observation.Population.Reserved);
            if(SeniorProduction)
            {
                productionProtection=Math.Max(Math.Max(protectedFunds,researchProtection),investment?.Credits??0);
                var state=openingExecutor.Capture();
                if(state.Phase==PlayableAiOpeningPhase.Aborted&&!state.InitialForceFulfilled&&
                    !observation.Buildings.Any(b=>b.Owner==observation.Owner&&b.Kind==openingExecutor.Producer&&
                        (b.Health>0||b.Phase==ConstructionPhase.Pending)&&b.PrivateState?.Lifecycle?.Selling!=true))
                    productionProtection=Math.Max(productionProtection.Value,TerritoryRules.Cost(profile,openingExecutor.Producer));
                productionReviewUntil=observation.Tick+AiProfile.SecondsToTicks(nativeProfile.Value("economy.incomeWindowSeconds"),30);
                upgradeProducerWhenIdle=considerProducerUpgrade&&AiEconomicInvestmentPlanner.SupportsBuildingUpgrade(observation,profile,nativeProfile,upgradeGroundKind)&&
                    PlayableResearchRules.UpgradedCenterReady(observation.Buildings,observation.Owner)?
                    observation.Buildings.Where(b=>b.Owner==observation.Owner&&b.Health>0&&b.Phase==ConstructionPhase.Ready&&
                        !b.ProducerUpgraded&&!b.SystemsDisabled&&b.PrivateState?.Lifecycle?.Selling!=true&&
                        b.Kind is PlayableBuildingKind.Factory or PlayableBuildingKind.Hangar&&
                        budget.Available-protectedFunds>=profile.ProducerUpgradeCost(b.Kind)).OrderBy(b=>b.Id)
                        .Select(b=>b.Id).FirstOrDefault():0;
            }
            int availableActions=actionLimit-pendingItems.Count;
            if(availableActions==0&&da!=null)
            {
                // C3 survival outranks a delayed macro obligation. Release one complete
                // transaction through its ordinary terminal receipt, never exceed C9 capacity.
                var displaced=pendingItems.OrderBy(p=>p.Intent.Priority).ThenByDescending(p=>p.Ordinal).ThenBy(p=>p.PolicyName,StringComparer.Ordinal).First();
                pendingItems.Remove(displaced);Finish(displaced,0,0,PlayableAiDeliveryStatus.Cancelled,PlayableCommandStatus.Cancelled,"Survival defense needs bounded pending attention.");availableActions=1;
            }
            if(availableActions==0)
            {
#if UNITY_INCLUDE_TESTS
                if(FundingReadbacksEnabledFor("DecisionAttentionExit"))FundingReadback("DecisionAttentionExit",new{AvailableActions=availableActions,Pending=pendingItems.Select(p=>new{p.PolicyName,Action=p.Action.Kind,Actors=p.Action.CopyEntityIds()}).ToArray(),TechnologyAction=TechnologyPlan.Action==null?null:new{TechnologyPlan.Action.Kind,TechnologyPlan.Action.ResearchKind},TechnologyReason=TechnologyPlan.Reason,Proposals=proposals.Select(p=>new{p.Policy,p.Action.Kind,p.Action.ResearchKind,p.Credits}).ToArray()});
#endif
                Checkpoint=Capture().BindNativeProfile(nativeProfile,nativeConfig);return;
            }
 #if UNITY_INCLUDE_TESTS
            if(FundingReadbacksEnabledFor("ActualCandidatesBeforeSelection"))FundingReadback("ActualCandidatesBeforeSelection",new{Proposals=proposals.Select(p=>new{p.Policy,p.Id,p.Credits,p.StartupFund,p.Priority,p.ReservationId,Kind=p.Action.Kind,Research=p.Action.ResearchKind,Site=p.Action.SiteId}).ToArray(),PriorSelectionRejections=arbiter.Rejections.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>new{x.Key,x.Value}).ToArray(),AvailableActions=availableActions,Ledger=budget.Capture().Reserved.Select(e=>new{e.Id,e.Purpose,e.Amount}).ToArray()});
 #endif
            var selected=arbiter.Select(proposals,snapshot.Tick,observation.Credits,free,availableActions,budget,armies,profile);
#if UNITY_INCLUDE_TESTS
            if(FundingReadbacksEnabledFor("ActualSelection"))FundingReadback("ActualSelection",new{Selected=selected.Select(p=>new{p.Policy,p.Id,p.Credits,Kind=p.Action.Kind,Research=p.Action.ResearchKind,Site=p.Action.SiteId}).ToArray(),Rejections=arbiter.Rejections.OrderBy(x=>x.Key,StringComparer.Ordinal).ToArray()});
#endif
#if UNITY_INCLUDE_TESTS
            if(CurrentExpansionDecisionReadbackForTests!=null&&(CurrentExpansionDecisionOwnerFilterForTests==null||CurrentExpansionDecisionOwnerFilterForTests==OwnerId))
            {
                var actualExpansion=proposals.SingleOrDefault(p=>p.Policy=="expansion");
                CurrentExpansionDecisionReadbackForTests(new CurrentExpansionDecisionReadback(observation,budget.Capture(),protectedFunds,
                    financialSite,financialReady,threatened,urgentRepair,
                    openingExecutor.AllowsExpansion,expansionAction,actualExpansion==null?null:new PlayableAiIntentReadback(actualExpansion,null),
                    proposals.Select(p=>new PlayableAiIntentReadback(p,null)),
                    selected.Select(p=>p.Policy+":"+p.Id+":"+p.Action.Kind+":"+p.Action.SiteId+":"+string.Join(",",p.Action.CopyEntityIds())),arbiter.Rejections,
                    beforeFinanceDetach,afterTechnologyAllocation,afterFinancialAllocation,actualThreats.Select(t=>t.Id).ToArray(),missingScout,
                    essentialScale,scaling.ScalingReason,scaling.StartupFund,armies.Capture().Armies.SelectMany(a=>a.Members).Distinct().OrderBy(id=>id).ToArray(),
                    pendingItems.SelectMany(i=>i.Action.EntityIds).Distinct().OrderBy(id=>id).ToArray(),expansion.Capture()));
            }
#endif
            var decision=++ordinal;int actionOrdinal=0;
            economyDecision=new AiEconomyDecision(observation,profile,nativeProfile,decision,EconomyPlan,selected,arbiter.Rejections,budget);
            foreach(var chosenIntent in selected)
            {
                var identity=new AiReceiptIdentity(Generation,OwnerId,decision,++actionOrdinal);
                CommitSelectedIntent(chosenIntent,identity,observation,humanSequence);
            }
            Checkpoint=Capture().BindNativeProfile(nativeProfile,nativeConfig);
        }
        private void CommitSelectedIntent(AiIntent intent,AiReceiptIdentity identity,PlayableAiObservation observation,long humanSequence)
        {
            if(expansionFinancial.ShouldConsume(intent,budget,arbiter,profile))intent=expansionFinancial.Consume(intent,budget,arbiter,profile);
            bool scoutReusesBuiltExpansion=intent.Policy=="scout"&&intent.Action.Kind==PlayableCommandKind.Move&&intent.Action.EntityIds.Any(expansion.AllowsScoutReuse);
            if(intent.Policy!="expansion"&&!scoutReusesBuiltExpansion&&intent.Action.EntityIds.Any(expansion.ClaimsActor)){expansion.Release("survival preemption");expansion.ReconcileFunding(budget,profile,authorityTick);}
            bool quickReturn=intent.Policy==AiCombatMicroPolicy.Policy&&
                combatMicro.IsQuickRecovery(observation,profile,nativeProfile,Difficulty,intent.Action);
            intent.Commit();
            intent.RecruitsScouts=false; // Delivery must see the new tactical owner.
            bool fundedTechnology=intent.ReservationId!=null&&intent.ReservationId.StartsWith(AiTechnologyFunding.Purpose+":",StringComparison.Ordinal);
            if(fundedTechnology)
            {if(!technologyFunding.Accept(intent,identity,observation,profile,budget,arbiter))throw new InvalidOperationException("Selected technology goal exceeds owner budget.");}
            else
            {
                if(intent.Policy=="infrastructure")infrastructure.Use(intent,budget);
                else if(intent.Policy=="expansion")expansion.UseFunding(intent,budget);else launches.Use(intent,identity,budget,profile);
                if(!budget.Accept(new AiBudgetEntry(intent.Id,intent.Policy,intent.Action,intent.Credits,intent.Priority,observation.Tick,intent.ExpiresTick,
                    "terminal receipt / invalid target / expiry",intent.Claims,BudgetTerms,identity)))throw new InvalidOperationException("Selected intent exceeds owner budget.");
            }
            if(intent.Policy=="expansion")expansion.BeginFunding(intent,budget,profile);else launches.Begin(intent,identity,observation.Tick,budget,profile,nativeProfile);
            EnqueueIntent(intent,identity,observation,humanSequence,quickReturn);
        }
        private void EnqueueIntent(AiIntent intent,AiReceiptIdentity identity,PlayableAiObservation observation,long humanSequence,bool quickReturn)
        {
            var local=intent.Action;
            var action=Reidentify(local,allocateAction!=null?allocateAction():checked(identity.DecisionOrdinal*actionLimit+identity.ActionOrdinal));
            var item=new Pending{Observation=observation,ObservationIdentity=observation.Identity,ObservationTick=observation.Tick,SnapshotSequence=observation.SnapshotSequence,Action=action,DueTick=observation.Tick+(quickReturn?ObservationDelayTicks:CombatReaction(action,observation.Tick,intent.ExpiresTick)),HumanSequence=humanSequence,Receipt=intent.Feedback,Scout=intent.Policy=="scout",PolicyName=intent.Policy,Ordinal=identity.DecisionOrdinal,Identity=identity,LocalActionId=local.ActionId,Intent=intent};
            pendingItems.Add(item);
            Emit(item,PlayableAiDeliveryStatus.Scheduled,0,null,null,null,null,"Authority scheduled.");
            Record(new PlayableAiTraceRecord(observation.Identity,action.ActionId,item.DueTick,0,0,PlayableAiDeliveryStatus.Scheduled,null,AiArmyPlanner.IsArmyPolicy(item.PolicyName)?(item.PolicyName==AiArmyPlanner.FlankPolicy?flankPlanner:armyPlanner).Capture().Reason:"Authority scheduled.",OwnerId,action.SourceIdentity,identity,item.PolicyName,action.Kind));
        }

        private void TryEarlyCombatMicro(PlayableAiObservation observation,long humanSequence)
        {
            if(pendingItems.Count>=actionLimit||pendingItems.Any(item=>item.PolicyName==AiCombatMicroPolicy.Policy))return;
            var plan=combatMicro.PlanSwitchedReturn(observation,profile,nativeProfile,Difficulty,armies)??
                combatMicro.PlanEarlyWithdrawal(observation,profile,nativeProfile,Difficulty,armies);
            if(plan==null||plan.Action.EntityIds.Any(expansion.ClaimsActor))return;
            var intent=Proposal(AiCombatMicroPolicy.Policy,plan.Action,observation,plan.Survival?2:0);
            if(intent==null)return;
            intent.Feedback=combatMicro.Receipt;
            int free=observation.Population==null?0:Math.Max(0,observation.Population.Capacity-observation.Population.Living-observation.Population.Reserved);
            if(arbiter.Select(new[]{intent},observation.Tick,observation.Credits,free,1,budget,armies,profile).Count==0)return;
            var identity=new AiReceiptIdentity(Generation,OwnerId,++ordinal,1);
            if(!budget.Accept(new AiBudgetEntry(intent.Id,intent.Policy,intent.Action,intent.Credits,intent.Priority,observation.Tick,intent.ExpiresTick,
                "terminal receipt / invalid target / expiry",intent.Claims,BudgetTerms,identity)))
                throw new InvalidOperationException("Selected combat return exceeds owner budget.");
            combatMicro.Commit(plan,Generation,observation.Tick);
            EnqueueIntent(intent,identity,observation,humanSequence,quickReturn:plan.Phase==AiCombatMicroPhase.Resume);
            Checkpoint=Capture().BindNativeProfile(nativeProfile,nativeConfig);
        }
        private bool RecentGroupOrder(PlayableAiObservation o,PlayableEntitySnapshot u)
        {
            if(u.CurrentOrder!=null&&o.Tick-u.CurrentOrder.IssuedTick<repeatTicks)return true;
            // The native authority's persistent stamp survives arrival and Stop. It is already
            // saved with the world and projected only for own units; no second attention clock.
            var stamp=u.OrderStamp;
            return stamp!=null&&stamp.UnitId==u.Id&&stamp.Owner==o.Owner&&stamp.Generation==Generation&&
                stamp.Origin==PlayableOrderOrigin.Ai&&stamp.Source==opening.SourceIdentity&&stamp.ActionId>0&&stamp.JobId>0&&
                stamp.Tick>=0&&stamp.Tick<=o.Tick&&o.Tick-stamp.Tick<repeatTicks;
        }
        private static bool Tactical(PlayableAiAction a)=>a.Kind==PlayableCommandKind.Move||a.Kind==PlayableCommandKind.Attack||a.Kind==PlayableCommandKind.AttackMove||a.Kind==PlayableCommandKind.Stop||a.Kind==PlayableCommandKind.Follow;
        private static bool SameOrder(PlayableAiAction a,PlayableEntitySnapshot u,string policy,bool missionApplied,string owner,long generation)
        {
            var queue=u.Queue;
            var current=u.CurrentOrder;
            if(a.Kind==PlayableCommandKind.Stop)return current==null&&!u.Held&&queue?.Active==null&&
                queue?.Pending==null&&(queue==null||queue.Deferred.Count==0);
            if(a.Kind==PlayableCommandKind.Follow)return queue?.Pending==null&&(queue==null||queue.Deferred.Count==0)&&
                current?.Kind==PlayableTacticalOrderKind.Follow&&current.TargetId==a.TargetId;
            if(a.PlayerId!=owner||a.Generation!=generation||a.SourceIdentity!=PlayableAiOpeningComposition.SourceIdentity||
                !a.EntityIds.Contains(u.Id)||u.Held||u.OrderStamp?.Origin==PlayableOrderOrigin.Human)return false;

            bool Matches(PlayableQueuedOrderSnapshot order)=>order!=null&&order.AiActionId>0&&order.Kind==a.Kind&&
                (a.Kind==PlayableCommandKind.Attack?a.TargetId>0&&order.VisibleTargetId==a.TargetId:
                    order.CommandSiteId==a.SiteId&&order.Anchor is NavLocation anchor&&anchor.Position.Equals(a.Target));
            if(queue?.Pending!=null)
            {
                // A new army mission must bind its own command. Plain moves are
                // also distinct from an objective-bound scout or expansion order.
                bool canReuse=AiArmyPlanner.IsArmyPolicy(policy)?missionApplied:
                    policy!=AiScoutPlanner.Policy&&policy!="expansion"||a.SiteId>0;
                return canReuse&&queue.PendingAiRouteViable&&Matches(queue.Pending);
            }
            if(queue?.Deferred.Count>0)return false;
            if(queue?.Active!=null)
                return queue.ActiveAiOrderViable&&Matches(queue.Active);
            // Legacy local commands can execute outside the tactical queue.
            if(current==null||current.Owner!=u.Owner||current.Generation!=generation)return false;
            return a.Kind==PlayableCommandKind.Attack?current.Kind==PlayableTacticalOrderKind.Attack&&current.TargetId==a.TargetId:
                (u.Moving||u.NavigationOutcome is NavigationOutcome.Moving or NavigationOutcome.Waiting)&&
                current.Kind==(a.Kind==PlayableCommandKind.Move?PlayableTacticalOrderKind.Move:PlayableTacticalOrderKind.AttackMove)&&
                current.Destination.Equals(a.Target);
        }
        private static readonly PlayableEntityKind[] HeavyProductionKinds = { PlayableEntityKind.Cerberus, PlayableEntityKind.Leviathan };
        private PlayableAiAction PlanWorkshop(PlayableAiObservation observation,long available)
        {
            const PlayableBuildingKind workshop=PlayableBuildingKind.ExperimentalWorkshop;
            if(available<TerritoryRules.Cost(profile,workshop)||
                !PlayableResearchRules.UpgradedCenterReady(observation.Buildings,observation.Owner)||
                observation.Buildings.Any(b=>b.Owner==observation.Owner&&b.Kind==workshop)||
                pendingItems.Any(item=>item.Action.Kind==PlayableCommandKind.BuildAt&&item.Action.BuildingKind==workshop)||
                HeavyProductionKinds.All(kind=>AiEconomyAdmission.HeavyOrderRejection(observation,profile,kind)!=null))return null;

            foreach(var site in observation.Sites.Where(s=>s.Owner==observation.Owner&&s.Ready).OrderBy(s=>s.Site.Id))
            foreach(var slot in site.Site.Slots.OrderBy(s=>s.Id))
            {
                if(infrastructure.ClaimsSlot(site.Site.Id,slot.Id))continue;
                var action=new PlayableAiAction(1,observation.OwnerId,observation.ProfileId,observation.ProfileRevision,
                    observation.Generation,observation.SnapshotSequence,PlayableCommandKind.BuildAt,
                    siteId:site.Site.Id,slotId:slot.Id,parentId:site.CenterId,buildingKind:workshop,
                    seed:observation.Seed,sourceIdentity:opening.SourceIdentity);
                if(AiEconomyAdmission.Reject(observation,profile,action)==null)return action;
            }
            return null;
        }

        internal PlayableAiAction PlanHeavyProduction(PlayableAiObservation observation, PlayableEntityKind kind)
        {
            if (!PlayableResearchRules.UpgradedCenterReady(observation.Buildings, observation.Owner) ||
                AiEconomyAdmission.HeavyOrderRejection(observation, profile, kind,
                    pendingItems.Count(item => item.Action.Kind == PlayableUnitRules.ProductionCommand(kind))) != null)
                return null;

            foreach (var factory in AiProductionDemand.Lines(observation, roster, kind))
            {
                if (factory.SystemsDisabled) continue;
                var action = new PlayableAiAction(1, observation.OwnerId, observation.ProfileId, observation.ProfileRevision,
                    observation.Generation, observation.SnapshotSequence, PlayableUnitRules.ProductionCommand(kind),
                    new[] { factory.Id }, unitKind: kind,
                    seed: observation.Seed, sourceIdentity: opening.SourceIdentity);
                if (AiEconomyAdmission.Reject(observation, profile, action, idleProducer: true, catalog: roster) == null) return action;
            }
            return null;
        }

        private int BudgetCost(PlayableAiAction action)
        {
            if(action.Kind==PlayableCommandKind.BuildAt)return TerritoryRules.Cost(profile,action.BuildingKind);
            if(action.Kind==PlayableCommandKind.UpgradeRefinery)return (int)Math.Ceiling(profile.RefineryUpgradeCost);
            if(AiRosterCatalog.IsProduction(action.Kind))
                return (int)roster.CreditCost(roster.Production(action.Kind).kind,profile);
            if(action.Kind==PlayableCommandKind.UpgradeProducer)return profile.ProducerUpgradeCost(action.BuildingKind);
            if(action.Kind==PlayableCommandKind.QueueResearch)return (int)Math.Ceiling(PlayableResearchRules.Cost(profile,action.ResearchKind));
            return 0;
        }
        private bool BudgetReservationValid(AiBudgetEntry entry,PlayableAiObservation o)=>AiExpansionFinancial.IsFunding(entry)?expansionFinancial.Valid(entry,arbiter):AiTechnologyFunding.IsFunding(entry)?technologyFunding.Valid(entry,o,profile,budget,arbiter):AiExpansionPlanner.IsFunding(entry)?expansion.FundTargetValid(entry,o):BudgetTargetValid(entry.Action,o);
        private static bool BudgetTargetValid(PlayableAiAction action,PlayableAiObservation observation)=>
            action.EntityIds.All(id=>observation.Entities.Any(x=>x.Id==id&&x.Owner==observation.Owner&&x.Health>0)||observation.Buildings.Any(x=>x.Id==id&&x.Owner==observation.Owner&&x.Health>0))&&
            (action.Kind!=PlayableCommandKind.BuildAt||observation.Sites.Any(x=>x.Site.Id==action.SiteId&&(x.Owner==observation.Owner||action.SlotId==0&&x.Claimant==observation.Owner&&x.Progress>=1))&&
                (action.ParentId==0||observation.Buildings.Any(x=>x.Id==action.ParentId&&x.Owner==observation.Owner&&x.Health>0)));
        private bool FundedOpeningRecovery(PlayableAiObservation view,PlayableAiAction action,long acceptedCost=0)
        {
            if(!SeniorProduction||action.Kind!=PlayableCommandKind.BuildAt||action.BuildingKind!=openingExecutor.Producer)return false;
            var start=openingExecutor.Capture();
            if(start.Phase!=PlayableAiOpeningPhase.Aborted||start.InitialForceFulfilled)return false;
            long cash=(long)view.Credits-budget.SafetyReserve-budget.Reserved-budget.Unpaid+acceptedCost;
            return AiEconomicInvestmentPlanner.CanFinanceMissingProducer(view,profile,nativeProfile,action.BuildingKind,cash);
        }
        private AiIntent Proposal(string policyName,PlayableAiAction action,PlayableAiObservation o,int priority,bool pendingRepairHandoff=false,bool openingIncomeAlternative=false)
        {
            bool refineryReplacement=policyName=="infrastructure"&&infrastructure.IsRefineryToFactoryBuild(action);
            bool openingRecovery=FundedOpeningRecovery(o,action);
            if(nativeProfile.OpeningPlans && action.Kind==PlayableCommandKind.BuildAt&&!refineryReplacement)
            {
                bool producer=action.BuildingKind is PlayableBuildingKind.Factory or PlayableBuildingKind.Hangar;
                int lines=AiEconomicInvestmentPlanner.ProducerCount(o);
                if(openingExecutor.AssaultSpending&&openingExecutor.HomeEconomyReady(o,nativeProfile))return null;
                if(producer&&lines==1&&!openingRecovery)
                {
                    bool needsCapturer=!o.Entities.Any(u=>u.Owner==o.Owner&&u.Health>0&&u.Kind==PlayableEntityKind.Explorer);
                    var first=o.Buildings.First(b=>b.Owner==o.Owner&&b.Kind is (PlayableBuildingKind.Factory or PlayableBuildingKind.Hangar)&&
                        b.PrivateState?.Lifecycle?.Selling!=true&&(b.Health>0||b.Phase!=ConstructionPhase.Ready));
                    var second=first.Kind==PlayableBuildingKind.Factory&&openingExecutor.SecondHangar(nativeProfile)?
                        PlayableBuildingKind.Hangar:PlayableBuildingKind.Factory;
                    if(action.BuildingKind!=second||openingExecutor.FastTrack(nativeProfile)&&!AiEconomicInvestmentPlanner.HasScience(o)&&
                        !needsCapturer&&!TechnologyEmergency(o)&&!o.Sites.Any(s=>s.Owner==o.Owner&&s.Site.Kind==PlayableBuildingKind.Outpost&&s.Ready))return null;
                }
                if(action.BuildingKind==PlayableBuildingKind.Hangar&&composition.Capture().Phase!=AiGamePhase.Late&&
                    o.Buildings.Any(b=>b.Owner==o.Owner&&b.Kind==PlayableBuildingKind.Hangar&&b.PrivateState?.Lifecycle?.Selling!=true&&(b.Health>0||b.Phase!=ConstructionPhase.Ready)))return null;
            }
            if(openingExecutor.AssaultSpending&&action.Kind is (PlayableCommandKind.UpgradeProducer or PlayableCommandKind.QueueResearch or PlayableCommandKind.UpgradeRefinery))return null;
            // Incidental capture is not permission for a second unselected remote income build.
            if(policyName=="economy"&&action.Kind==PlayableCommandKind.BuildAt&&action.SlotId==0&&
                (action.BuildingKind==PlayableBuildingKind.Mine||action.BuildingKind==PlayableBuildingKind.Outpost))
            {
                var target=AiIncomeSiteSelection.Select(o,profile,nativeProfile,knowledge.Capture(),
                    o.Sites.Where(s=>AiIncomeSiteSelection.Free(s,o,profile)&&AiIncomeSiteSelection.SiteSafe(o,profile,knowledge.Capture(),s)),
                    expansionFinancial.RemotePreference(o,nativeProfile,arbiter));
                int committed=expansionFinancial.ActiveSite(arbiter);
                if(action.SiteId!=(committed!=0?committed:target?.Site.Id??0))return null;
                var site=o.Sites.FirstOrDefault(s=>s.Site.Id==action.SiteId);
                if(site==null||!AiIncomeSiteSelection.SiteSafe(o,profile,knowledge.Capture(),site)||!AiIncomeSiteSelection.TerritoryAllowed(o,profile,nativeProfile,knowledge.Capture(),site))return null;
            }
            if(action.Kind==PlayableCommandKind.BuildAt&&action.BuildingKind==PlayableBuildingKind.Factory&&doctrine.Ready)
            {
                var kind=doctrine.GroundProductionKind(o,nativeProfile);
                action=new PlayableAiAction(action.ActionId,action.PlayerId,action.ProfileId,action.ProfileRevision,action.Generation,action.SnapshotSequence,action.Kind,action.CopyEntityIds(),action.Target,action.SiteId,action.SlotId,action.BuildingKind,action.ParentId,action.TargetId,action.ProductionOrderId,kind,action.ResearchKind,action.Seed,action.SourceIdentity);
            }
            var actualAdmissionRejection=(action.Kind==PlayableCommandKind.BuildAt?
                action.UnitKind==PlayableEntityKind.Skat&&action.BuildingKind==PlayableBuildingKind.Hangar
                    ? (SkatHangarOpportunity(o)?null:"Repair support prerequisites changed.")
                    : openingRecovery?null:AiEconomicInvestmentPlanner.MixRejection(o,profile,nativeProfile,action.BuildingKind,action.SiteId,
                        groundKind:action.UnitKind,fundedFactoryConversion:refineryReplacement):null)??
                AiEconomyAdmission.Reject(o,profile,action,catalog:roster);
            if (actualAdmissionRejection == null && action.Kind == PlayableCommandKind.QueueIgla)
                actualAdmissionRejection = AiEconomyAdmission.IglaOrderRejection(o,
                    pendingItems.Count(item => item.Action.Kind == PlayableCommandKind.QueueIgla));
            if(actualAdmissionRejection!=null)
            {
#if UNITY_INCLUDE_TESTS
                if(policyName=="expansion"&&ProposalAdmissionReadbackForTests!=null&&(ProposalAdmissionOwnerFilterForTests==null||ProposalAdmissionOwnerFilterForTests==OwnerId))
                    ProposalAdmissionReadbackForTests(new PlayableAiProposalAdmissionReadback(OwnerId,o.Tick,policyName,action,"economy-admission",actualAdmissionRejection));
#endif
                return null;
            }
            if(AiOrbitalPolicy.IsHack(action)&&!AiOrbitalPolicy.HackValid(o,profile,action.EntityIds.SingleOrDefault()))return null;
            int cost=0,pop=0;var claims=action.EntityIds.Select(id=>(AiOrbitalPolicy.IsHack(action)?"orbital-target:":"recipient:")+id).ToList();
            if(action.Kind==PlayableCommandKind.UseOrbital&&action.TargetId==OrbitalAbilities.Reinforcement)
            {
                cost=o.Orbital.ReinforcementQuote.Credits;
                pop=o.Orbital.ReinforcementQuote.Population;
            }
            if(AiRepairUsePolicy.IsAction(o,action))claims.Add("repair-tower:"+action.ParentId);
            if(action.Kind==PlayableCommandKind.UpgradeRefinery||action.Kind==PlayableCommandKind.UpgradeProducer)cost=BudgetCost(action);
            // Wire v2 has one pending callback per policy. Alternative candidates compete
            // for that policy as well as their physical recipients/slots.
            claims.Add("policy:"+policyName);
            if(openingIncomeAlternative)claims.Add(AiOpeningExecutor.IncomeChoiceClaim);
            if(NeedsTerritorialRoutes&&AiArmyPlanner.IsArmyPolicy(policyName)&&AiArmyPlanner.IsGuardDeployment(action)&&
                !(policyName==AiArmyPlanner.Policy?armyPlanner:flankPlanner).Active)
                claims.Add(action.SiteId>0?"guard-site:"+action.SiteId:"guard-asset:"+action.ParentId);
            if(policyName=="expansion")
            claims.Add("expansion-site:"+action.SiteId);
            bool queue=AiRosterCatalog.IsProduction(action.Kind);
            if(queue)
            {
                var kind=roster.Production(action.Kind).kind;
                cost=(int)roster.CreditCost(kind,profile);pop=roster.PopulationCost(kind,profile);
            }
            if(action.Kind==PlayableCommandKind.StartBuildingRepair)
                claims.Add("repair:"+action.EntityIds.Single());
            if(action.Kind==PlayableCommandKind.StartBuildingRepair)
                cost=(int)Math.Ceiling(o.Buildings.Single(b=>b.Id==action.EntityIds.Single()).PrivateState.Lifecycle.RepairAllocation);
            if(action.Kind==PlayableCommandKind.SellBuilding)claims.Add("slot:"+action.SiteId+":"+action.SlotId);
            if(action.Kind==PlayableCommandKind.BuildAt)
            {
                cost=TerritoryRules.Cost(profile,action.BuildingKind);claims.Add("slot:"+action.SiteId+":"+action.SlotId);
                var site=o.Sites.SingleOrDefault(x=>x.Site.Id==action.SiteId);
                if(site==null||site.Contested||o.Buildings.Any(b=>b.SiteId==action.SiteId&&b.SlotId==action.SlotId))
                {
#if UNITY_INCLUDE_TESTS
                    if(policyName=="expansion"&&ProposalAdmissionReadbackForTests!=null&&(ProposalAdmissionOwnerFilterForTests==null||ProposalAdmissionOwnerFilterForTests==OwnerId))
                        ProposalAdmissionReadbackForTests(new PlayableAiProposalAdmissionReadback(OwnerId,o.Tick,policyName,action,"build-site-admission",site==null?"site missing":site.Contested?"site contested":"slot occupied"));
#endif
                    return null;
                }
            }
            if(action.Kind==PlayableCommandKind.QueueResearch)
            {
                var researchCost=o.ResearchAvailability.SingleOrDefault(x=>x.Kind==action.ResearchKind);
                if(researchCost==null||!researchCost.Available||!PlayableResearchRules.Prerequisite(action.ResearchKind,o.OwnerResearch)||!AiTechnologyPlanner.ArmySizeAllows(o,profile,action.ResearchKind,nativeProfile))
                {
#if UNITY_INCLUDE_TESTS
                    if(policyName=="expansion"&&ProposalAdmissionReadbackForTests!=null&&(ProposalAdmissionOwnerFilterForTests==null||ProposalAdmissionOwnerFilterForTests==OwnerId))
                        ProposalAdmissionReadbackForTests(new PlayableAiProposalAdmissionReadback(OwnerId,o.Tick,policyName,action,"research-availability",researchCost==null?"descriptor missing":"unavailable"));
#endif
                    return null;
                }cost=(int)Math.Ceiling(researchCost.Cost);
            }
            if(!AiOrbitalPolicy.IsHack(action)&&action.EntityIds.Any(id=>!o.Entities.Any(u=>u.Id==id&&u.Owner==o.Owner&&u.Health>0)&&!o.Buildings.Any(b=>b.Id==id&&b.Owner==o.Owner&&b.Health>0)))
            {
#if UNITY_INCLUDE_TESTS
                if(policyName=="expansion"&&ProposalAdmissionReadbackForTests!=null&&(ProposalAdmissionOwnerFilterForTests==null||ProposalAdmissionOwnerFilterForTests==OwnerId))
                    ProposalAdmissionReadbackForTests(new PlayableAiProposalAdmissionReadback(OwnerId,o.Tick,policyName,action,"actor-admission","actor missing, foreign, or dead"));
#endif
                return null;
            }
            // Same effective tactical order is a no-op, even after cooldown. A changed order must
            // also respect the profile recipient interval (survival commands may preempt it).
            if(Tactical(action))
            {
                var units=o.Entities.Where(u=>action.EntityIds.Contains(u.Id)).ToArray();
                if(units.Length==0||units.All(u=>SameOrder(action,u,policyName,policyName==AiArmyPlanner.FlankPolicy?flankPlanner.HasAppliedOrder:armyPlanner.HasAppliedOrder,OwnerId,Generation)))
                {
#if UNITY_INCLUDE_TESTS
                    if(policyName=="expansion"&&ProposalAdmissionReadbackForTests!=null&&(ProposalAdmissionOwnerFilterForTests==null||ProposalAdmissionOwnerFilterForTests==OwnerId))
                        ProposalAdmissionReadbackForTests(new PlayableAiProposalAdmissionReadback(OwnerId,o.Tick,policyName,action,"same-effective-order",units.Length==0?"no projected actor":"all actors already match"));
#endif
                    return null;
                }
                // Attention belongs to the durable group, not the selected subset. A different
                // member cannot bypass its army's cooldown; survival may still preempt it.
                var groupIds=new HashSet<int>(action.EntityIds);
                var armyIds=new HashSet<long>(action.EntityIds.Select(armies.ArmyFor).Where(id=>id!=0));
                foreach(var a in armies.Capture().Armies.Where(a=>armyIds.Contains(a.Id)))groupIds.UnionWith(a.Members);
                bool recovering=policyName==AiCombatMicroPolicy.Policy&&combatMicro.IsWithdrawalRecovery(o,action);
                if(priority<2&&!recovering&&o.Entities.Any(u=>groupIds.Contains(u.Id)&&RecentGroupOrder(o,u)))
                {
#if UNITY_INCLUDE_TESTS
                    if(policyName=="expansion"&&ProposalAdmissionReadbackForTests!=null&&(ProposalAdmissionOwnerFilterForTests==null||ProposalAdmissionOwnerFilterForTests==OwnerId))
                        ProposalAdmissionReadbackForTests(new PlayableAiProposalAdmissionReadback(OwnerId,o.Tick,policyName,action,"group-order-cooldown","actual recipient/army order interval active"));
#endif
                    return null;
                }
            }
            string key=AiEconomyAdmission.IntentId(policyName,action);
            // Relevant admission condition changes reopen bounded retries; tick, snapshot and
            // unrelated income do not reset a recipient/placement rejection.
            string conditions=(o.Credits>=cost)+":"+(o.Population!=null&&Math.Max(0,o.Population.Capacity-o.Population.Living-o.Population.Reserved)>=pop?1:0)+":"+
                string.Join(",",o.Buildings.Where(b=>b.SiteId==action.SiteId||action.EntityIds.Contains(b.Id)).OrderBy(b=>b.Id).Select(b=>b.Id+"/"+b.Phase+"/"+(b.PrivateState?.QueueCount??0)+(policyName=="infrastructure"?"/"+b.Health+"/"+b.PrivateState?.Lifecycle?.RepairBlockedReason+"/"+b.PrivateState?.Lifecycle?.SaleBlockedReason:"")))+":"+
                string.Join(",",o.Entities.Where(u=>action.EntityIds.Contains(u.Id)||u.Id==action.TargetId).OrderBy(u=>u.Id).Select(u=>u.Id+"/"+u.CurrentOrder?.Kind+"/"+u.CurrentOrder?.TargetId));
            if(action.Kind==PlayableCommandKind.Move||action.Kind==PlayableCommandKind.AttackMove)conditions+=":"+MovementRetryConditions(o,action,profile);
            if(pendingRepairHandoff)conditions=AiCombatMicroPolicy.PendingRepairHandoff+conditions;
            long startup=policyName=="expansion"&&action.Kind==PlayableCommandKind.Move&&!expansion.HasFundingFor(action,budget)?(long)TerritoryRules.Cost(profile,action.BuildingKind):action.Kind==PlayableCommandKind.BuildAt&&action.BuildingKind==PlayableBuildingKind.Factory&&o.Buildings.Any(b=>b.Owner==o.Owner&&b.Kind==PlayableBuildingKind.Factory)?(long)nativeProfile.Value("economy.factoryLaunchCycles")*PlayableUnitRules.Cost(profile,action.UnitKind):0;
            double utility=policyName=="research"&&!PlayableResearchRules.Local(action.ResearchKind)?TechnologyPlan.Branches.Single(b=>b.Descriptor.Kind==action.ResearchKind).Utility:
                action.Kind==PlayableCommandKind.BuildAt&&action.BuildingKind==PlayableBuildingKind.ScientificCenter?TechnologyPlan.Infrastructure?.Utility??1:1;
            string reason=policyName=="research"||action.Kind==PlayableCommandKind.BuildAt&&action.BuildingKind==PlayableBuildingKind.ScientificCenter?TechnologyPlan.Reason:null;
            return new AiIntent(key,policyName,action,checked(o.Tick+IntentLifetime(action)),cost,pop,claims,priority,utility,conditions,reason,startupFund:startup,reservationId:technologyFunding.ReservationFor(action,budget,arbiter)??(policyName=="expansion"?expansionFinancial.ReservationFor(action,o,profile,budget,arbiter):null)??(policyName=="infrastructure"?infrastructure.ReservationFor(action,budget):policyName=="expansion"?expansion.ReservationFor(action,budget):launches.ReservationFor(action)),overdue:policyName=="production"&&priority==1&&launches.ReservationFor(action)==null||policyName==AiArmyPlanner.Policy&&o.Tick-armyPlanner.Capture().LastInitiativeTick>=AiProfile.SecondsToTicks(nativeProfile.Value("armies.offensiveOverdueSeconds"),30));
        }
        internal static string MovementRetryConditions(PlayableAiObservation o,PlayableAiAction action,PlayableProfile p)
        {
            // Retry only after a changed navigation admission condition. Tick,
            // publication sequence and unrelated income cannot defeat the cap.
            // Coarse existing local-grid cells ignore floating point jitter.
            double cell=p.Navigation.LocalGridCell;
            // Only geometry revisions already present in this owner's route
            // proofs may reopen a retry; hidden world changes are not evidence.
            string geometry=string.Join(",",o.RouteProofs.Where(r=>action.EntityIds.Contains(r.UnitId)).Select(r=>r.GeometryRevision).Distinct().OrderBy(r=>r));
            double radius=o.Entities.Where(u=>u.Owner==o.Owner&&action.EntityIds.Contains(u.Id)).Select(u=>PlayableUnitRules.Radius(p,u.Kind)).DefaultIfEmpty(p.Navigation.Radius).Max();
            string occupancy=string.Join(",",o.Entities.Where(u=>u.Health>0&&!action.EntityIds.Contains(u.Id)&&
                Math.Pow(u.Position.X-action.Target.X,2)+Math.Pow(u.Position.Z-action.Target.Z,2)<=Math.Pow(radius+PlayableUnitRules.Radius(p,u.Kind)+p.Navigation.ArrivalTolerance,2)).OrderBy(u=>u.Id).Select(u=>u.Id));
            return geometry+":"+occupancy+":"+string.Join(",",o.Entities.Where(u=>u.Owner==o.Owner&&action.EntityIds.Contains(u.Id)).OrderBy(u=>u.Id)
                .Select(u=>u.Id+"/"+Math.Floor(u.Position.X/cell)+"/"+Math.Floor(u.Position.Z/cell)+"/"+u.Location?.SurfaceId+"/"+u.NavigationOutcome+"/"+u.Held+"/"+u.OrderStamp?.Revision+"/"+u.Queue?.Active?.IssuanceId+"/"+u.Queue?.Pending?.IssuanceId));
        }
        private static PlayableAiAction Reidentify(PlayableAiAction a,long id)=>new PlayableAiAction(id,a.PlayerId,a.ProfileId,a.ProfileRevision,a.Generation,a.SnapshotSequence,a.Kind,a.CopyEntityIds(),a.Target,a.SiteId,a.SlotId,a.BuildingKind,a.ParentId,a.TargetId,a.ProductionOrderId,a.UnitKind,a.ResearchKind,a.Seed,a.SourceIdentity);
        internal void Stop(long? tick=null){ReleaseExecutionAuthority();if(tick.HasValue)authorityTick=tick.Value;while(pending!=null)Cancel(PlayableAiDeliveryStatus.Stopped,"Runtime stopped.");combatMicro.Stop();budget.ReleaseAllReservations();arbiter.ClearFundingMemory();arbiter.ClearSiteFundingMemory();arbiter.ClearPositionSaving();launches.Clear(budget);expansion.Release("runtime stopped");infrastructure.Release("runtime stopped");armies.DisbandAll();armyPlanner.Stop();flankPlanner.Stop();defense.Stop();Checkpoint=Capture().BindNativeProfile(nativeProfile,nativeConfig);}
        private void Cancel(PlayableAiDeliveryStatus status,string message)
        =>CancelItem(pending,status,message);
        private void CancelItem(Pending item,PlayableAiDeliveryStatus status,string message)
        {pendingItems.Remove(item);Finish(item,0,0,status,status==PlayableAiDeliveryStatus.Stopped?PlayableCommandStatus.Stopped:PlayableCommandStatus.Cancelled,message);}
        private void Finish(Pending item,long sequence,long applicationTick,PlayableAiDeliveryStatus status,PlayableCommandStatus runtimeStatus,string message,bool gameplayPaid=true)
        {
            var record=new PlayableAiTraceRecord(item.ObservationIdentity,item.Action.ActionId,item.DueTick,sequence,
                applicationTick,status,runtimeStatus,message,OwnerId,item.Action.SourceIdentity,item.Identity,item.PolicyName,item.Action.Kind);
            Emit(item,status,sequence,sequence!=0||status==PlayableAiDeliveryStatus.Stale?(long?)authorityTick:null,authorityTick,status==PlayableAiDeliveryStatus.Applied?(long?)applicationTick:null,runtimeStatus,message);
            lastPolicy=item.PolicyName;lastActionKind=item.Action.Kind;
            arbiter.Terminal(item.Intent,authorityTick,status);
            if(item.PolicyName==AiRelayObjectives.DominationPolicy&&status==PlayableAiDeliveryStatus.Rejected&&
                sequence!=0&&(runtimeStatus==PlayableCommandStatus.InvalidTarget||runtimeStatus==PlayableCommandStatus.Overflow))
                arbiter.RejectDominationApproach(item.Action.SiteId,item.Action.Target,applicationTick,
                    AiProfile.SecondsToTicks(nativeProfile.Value("armies.stallSeconds"),30));
            if(item.PolicyName==AiOrbitalPolicy.Policy&&item.Action.Kind==PlayableCommandKind.UseOrbital&&item.Action.TargetId==1&&status==PlayableAiDeliveryStatus.Applied)
                arbiter.RememberOrbitalScan(item.Action.Target,applicationTick);
            budget.Reconcile(item.Intent.Id,item.Identity,status,gameplayPaid);
            technologyFunding.Terminal(item.Intent,status,budget,arbiter);
            launches.Terminal(item.Intent,item.Identity,status,gameplayPaid,budget,profile);
            var terminalReceipt=new PlayableAiTraceRecord(record.ObservationIdentity,item.LocalActionId,record.DueTick,sequence,applicationTick,status,runtimeStatus,message,OwnerId,item.Action.SourceIdentity,item.Identity,item.PolicyName,item.Action.Kind);
            if (item.PolicyName==AiDefensePlanner.Policy && AiDefensePlanner.RecoveryOrder(item.Action))
                defense.ApplyRecoveryReceipt(item.Action,terminalReceipt,armies);
            item.Receipt(terminalReceipt);
            if(item.Scout)scoutPlanner.ObserveReceipt(armies,item.Action,status);
            if(item.PolicyName=="expansion"&&item.Action.Kind==PlayableCommandKind.BuildAt&&status==PlayableAiDeliveryStatus.Applied)
                scoutPlanner.ReleasePreparation(armies,item.Action.SiteId,item.Action.EntityIds.SingleOrDefault());
            openingExecutor.ObserveReceipt(item.Action,terminalReceipt);if(item.PolicyName=="expansion")expansion.TerminalFunding(item.Intent,status,budget,profile);expansion.ReconcileFunding(budget,profile,authorityTick,pendingItems.Select(x=>x.Intent));Record(record);
#if DEVELOPMENT_BUILD
            Console.WriteLine("[Spacewars owner AI] owner="+OwnerId+" source="+PlayableAiOpeningComposition.SourceIdentity+" profile="+profile.ProfileId+"@"+profile.Revision+
                " seed="+opening.MatchSeed+" policy="+item.PolicyName+" kind="+item.Action.Kind+" status="+status+" generation="+Generation+
                " observation="+item.ObservationIdentity+" action="+item.Action.ActionId+" due="+item.DueTick+" sequence="+sequence+" tick="+applicationTick+
                " commandStatus="+runtimeStatus+" decisionOrdinal="+item.Ordinal+" observationTick="+item.ObservationTick+
                " actionTick="+item.ObservationTick+" receiptTick="+authorityTick+" applicationTick="+
                (status==PlayableAiDeliveryStatus.Applied?applicationTick.ToString(System.Globalization.CultureInfo.InvariantCulture):"none"));
#endif
        }
        private void Emit(Pending item,PlayableAiDeliveryStatus status,long sequence,long? delivery,long? receipt,long? application,PlayableCommandStatus? runtimeStatus,string message)
        {if(item.Observation!=null)audit?.Invoke(new PlayableAiEvaluationEvent(item.Observation,item.Action,item.PolicyName,item.Ordinal,item.DueTick,status,sequence,delivery,receipt,application,runtimeStatus,message));}
        private void Record(PlayableAiTraceRecord record)
        {records.Add(record);if(records.Count>128)records.RemoveAt(0);Checkpoint=Capture().BindNativeProfile(nativeProfile,nativeConfig);}
        private PlayableAiOwnerCheckpoint Capture()=>new PlayableAiOwnerCheckpoint(OwnerId,PlayableAiOpeningComposition.SourceIdentity,profile.ProfileId,profile.Revision,opening.MatchSeed,Generation,lastDecisionTick,lastScoutTick,
            pending?.Action.ActionId??0,pending?.DueTick??0,lastCommandSequence,lastPolicy,lastActionKind,opening,mission.Mission,midgame.Capture(),artillery.Capture(),records,economyDecision,lastScoutOrderTick).BindExpansion(expansion.Capture()).BindInfrastructure(infrastructure.Capture()).BindArmies(armies.Capture()).BindArmyMission(armyPlanner.Capture()).BindKnowledge(knowledge.Capture()).BindDoctrine(doctrine.Capture()).BindOpeningExecution(openingExecutor.Capture()).BindComposition(composition.Capture(),compositionAssessment);
    }
}
