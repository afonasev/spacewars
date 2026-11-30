using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    [Serializable] public sealed class AiOpeningExecutionState
    {
        public string Template{get;internal set;} public PlayableAiOpeningPhase Phase{get;internal set;}
        public long StartedTick{get;internal set;}=-1; public long ProgressTick{get;internal set;}=-1;
        public int Replans{get;internal set;} public string Reason{get;internal set;}="not started";
        public bool InitialForceFulfilled{get;internal set;}
        public int ProtectedCapturerId{get;internal set;}
        public IReadOnlyList<string> Completed{get;internal set;}=Array.Empty<string>();
        public string Fallback=>Phase==PlayableAiOpeningPhase.Aborted?"ordinary-macro-army":null;
    }
    internal sealed partial class PlayableDomain
    {
        internal string FinancialOwnerId(PlayableOwner owner)=>offline!=null&&((int)owner)<offline.Roster.Count?offline.Roster[(int)owner].Id:owner==PlayableOwner.Player?PlayerId:"enemy-1";
    }
    // Produces ordinary economy/army requests. World facts, not command receipts, fulfil production.
    public sealed class AiOpeningExecutor
    {
        internal const string IncomeChoiceClaim="opening-income";
        private readonly PlayableAiOpeningCompositionState opening;
        private readonly long generation;
        private readonly HashSet<string> completed=new HashSet<string>();
        private long started=-1,progress=-1;
        // The retired second-income clock used -1 or a nonnegative tick.
        // Its reserved negative value persists the proactive opening draw without a wire migration.
        private const long GreedyPressureSelected=-2;
        private long openingChoiceSlot=-1;
        private bool producerChosen,air,initialForceFulfilled;
        private int requiredForce,refineries,capturer;
        // Retain the existing wire field so loaded checkpoints round-trip exactly.
        private int outpostThreshold;
        private bool legacyTeamResolved;
        private string legacyTeamAirWinner;
        private bool mixedForce;
        private bool capturerReleased,greedyAir,reinforceChosen,reinforce,reinforcementFulfilled;
        private int reinforcementTarget;
        internal long SpendableCredits{get;set;}
        internal Func<int,bool> CombatAvailable{get;set;}
        internal bool AggressivePersonality{get;set;}
        internal int ProtectedUnit=>capturerReleased?0:capturer;
        private PlayableEntityKind forceKind=PlayableEntityKind.Tank;
        private PlayableAiOpeningPhase phase=PlayableAiOpeningPhase.Active;
        private string reason="not started";
        public AiOpeningExecutor(PlayableAiOpeningCompositionState opening,long generation){this.opening=opening;this.generation=generation;}
        private double Sample(string key)=>AiRandom.Key(opening.MatchSeed,opening.OwnerId,opening.ProfileIdentity,key,0)/4294967296d;
        private static double V(AiProfile p,string key)=>p.Value("openingsMidgame."+key);
        private int Range(AiProfile p,string min,string max,string key)=>(int)V(p,min)+(int)Math.Floor(Sample(key)*(V(p,max)-V(p,min)+1));
        public AiScoutPlan ScoutPlan=>AiScoutPlan.Standard;
        public bool AllowsExpansion=>true;
        internal bool AllowsOutposts(PlayableAiObservation o,AiProfile ai)=>(!ai.OpeningPlans||!FastTrack(ai)||Ready(o,PlayableBuildingKind.ScientificCenter))&&initialForceFulfilled&&HomeEconomyReady(o,ai)&&
            ReadyHomeBuildings(o)>=V(ai,"outpostHomeBuildings");
        internal static int ReadyHomeBuildings(PlayableAiObservation o)
        {
            var home=o.Sites.FirstOrDefault(s=>s.Site.Id==o.HomeSiteId&&s.Owner==o.Owner&&s.Ready);
            return home==null?0:o.Buildings.Count(b=>b.Owner==o.Owner&&b.SiteId==home.Site.Id&&Live(b)&&
                b.Phase==ConstructionPhase.Ready&&home.Site.Slots.Any(slot=>slot.Id==b.SlotId));
        }
        internal bool PrefersTwoProducers(AiProfile ai,bool outpostProspect)=>
            !FastTech && Sample("midgame-two-producers")<V(ai,outpostProspect||ai.OpeningPlans&&opening.Opening==PlayableAiOpening.GreedySafe?"outpostTwoProducerShare":"noOutpostTwoProducerShare");
        public bool AllowsPressure=>initialForceFulfilled;
        // An aborted template remains marked Aborted even after its historical
        // first-force and deployment obligations have subsequently been fulfilled.
        internal bool AllowsSecondMission(AiDifficulty difficulty)=>phase==PlayableAiOpeningPhase.Complete||
            phase==PlayableAiOpeningPhase.Aborted&&AiArmyPlanner.CoordinatesStrikeGroups(difficulty)&&
            initialForceFulfilled&&!InitialAttackPending;
        internal bool InitialAttackPending=>!completed.Contains("pressure");
        internal bool Air=>air;
        internal bool FastTrack(AiProfile ai)=>FastTech||opening.Opening==PlayableAiOpening.GreedySafe&&!PrefersTwoProducers(ai,false);
        internal bool PairPressure(AiProfile ai)=>ai.OpeningPlans&&air&&opening.Opening==PlayableAiOpening.Safe&&Sample("early-hawk-pair")<0.5;
        internal bool FastTech=>opening.Opening==PlayableAiOpening.FastTech;
        internal bool Economic=>opening.Opening==PlayableAiOpening.Safe||opening.Opening==PlayableAiOpening.GreedySafe;
        private long firstAssault;
        private bool assaultEnded;
        internal bool AssaultSpending {get;private set;}
        internal bool FirstWaveToBase => opening.Opening==PlayableAiOpening.ExplorerAllIn && AssaultSpending;
        internal void ObserveAssault(PlayableAiObservation o,AiProfile ai,PlayableProfile p,AiArmyMissionState mission)
        {
            if(!ai.OpeningPlans||assaultEnded||opening.Opening is not (PlayableAiOpening.BlindRush or PlayableAiOpening.ExplorerAllIn))return;
            bool allIn=opening.Opening==PlayableAiOpening.ExplorerAllIn;
            bool withdrawing=mission.Phase is AiArmyPhase.Retreating or AiArmyPhase.Recovering||
                mission.Phase==AiArmyPhase.Regrouping&&mission.Reason=="withdrawal";
            if(allIn && firstAssault!=0 && mission.ArmyId==0 &&
                (mission.Reason=="public objective reached" || mission.Reason=="public target empty or whereabouts unconfirmed"))
            {
                // An approach or an empty scouting destination is one leg of the wave.
                firstAssault=0;
            }
            if(firstAssault!=0&&(mission.ArmyId!=firstAssault||withdrawing))
            {
                assaultEnded=true;
                AssaultSpending=false;
                return;
            }
            bool visibleEnemy=mission.TargetKind==PlayableRouteTargetKind.VisibleEnemy;
            bool probableEnemyStart=allIn&&mission.TargetKind==PlayableRouteTargetKind.PublicObjective&&
                o.PublicScoutObjectives.Any(target=>target.SiteId==mission.TargetId&&target.Role==PlayablePublicScoutObjectiveRole.PossibleEnemyStart);
            if(mission.ArmyId!=0&&!withdrawing&&(visibleEnemy||probableEnemyStart))
            {
                firstAssault=mission.ArmyId;
                var target=o.Buildings.FirstOrDefault(b=>b.Id==mission.TargetId&&o.IsHostile(b.Owner)&&b.Health>0);
                if(!allIn&&target?.Kind==PlayableBuildingKind.Headquarters)
                {
                    var enemy=o.Entities.Where(u=>u.Health>0&&o.IsHostile(u.Owner)).ToArray();
                    var own=o.Entities.Where(u=>u.Health>0&&u.Owner==o.Owner&&u.Kind!=PlayableEntityKind.Skat&&u.Id!=ProtectedUnit).ToArray();
                    if(AiDefensePlanner.Force(own,p,ai)>AiDefensePlanner.Force(enemy,p,ai)*ai.Value("armies.retreatThreatRatio"))
                        AssaultSpending=true;
                }
            }
            if(allIn)AssaultSpending=phase!=PlayableAiOpeningPhase.Aborted||firstAssault!=0;
        }
        internal void WriteAssault(BinaryWriter w){w.Write(firstAssault);w.Write(assaultEnded);w.Write(AssaultSpending);}
        internal void ReadAssault(BinaryReader r){firstAssault=r.ReadInt64();assaultEnded=WorldWire.Boolean(r);AssaultSpending=WorldWire.Boolean(r);AiStateWire.Require(firstAssault>=0&&(!assaultEnded||!AssaultSpending),"opening assault");}
        internal AiDoctrine GroundCore=>mixedForce?AiDoctrine.Balanced:forceKind==PlayableEntityKind.Explorer?AiDoctrine.Explorers:AiDoctrine.Tanks;
        internal bool SecondHangar(AiProfile ai)=>!air&&Sample("second-hangar")<ai.Value("plans.hangarShare");
        internal bool GreedyPressure => openingChoiceSlot==GreedyPressureSelected &&
            phase==PlayableAiOpeningPhase.Active && InitialAttackPending;
        private bool HawkAllIn=>air&&opening.Opening==PlayableAiOpening.ExplorerAllIn;
        private int AirFirstWave(AiProfile profile,string ordinaryField)=>
            (int)(HawkAllIn?profile.Value("plans.hawkAllInFirstWave"):V(profile,ordinaryField));
        private bool GroundRush=>!air&&(opening.Opening==PlayableAiOpening.BlindRush||opening.Opening==PlayableAiOpening.ExplorerAllIn);
        internal bool EarlyGroundPending=>GroundRush&&started>=0&&phase==PlayableAiOpeningPhase.Active&&InitialAttackPending;
        // Keep the starter out of automatic reinforcement after the first field
        // order. A scout or mine worker must not turn into the first assault's filler.
        internal int GroundScout=>GroundRush?capturer:0;
        internal bool DrawLocalMine(AiProfile ai)=>Sample("opening-local-mine")*100<ai.Value("economy.openingLocalMinePercent");
        internal bool PreferOpeningMine(PlayableAiObservation o,AiProfile ai)=>GroundRush&&initialForceFulfilled&&
            HomeEconomyReady(o,ai)&&(InitialAttackPending||HasContinuationCommitment(ai))&&
            !o.Buildings.Any(b=>b.Owner==o.Owner&&b.Kind==PlayableBuildingKind.Mine&&Live(b));
        internal bool ProducerChosen=>producerChosen;
        internal int RequiredForce=>requiredForce;
        internal bool HasContinuationCommitment(AiProfile p)=>reinforceChosen&&refineries<V(p,"doubleIncome");
        private bool ReinforcementPending(PlayableAiObservation o)=>reinforceChosen&&reinforce&&!reinforcementFulfilled;
        internal PlayableBuildingKind Producer=>air?PlayableBuildingKind.Hangar:PlayableBuildingKind.Factory;
        public AiOpeningExecutionState Capture()=>new AiOpeningExecutionState{Template=AiOpeningCatalog.For(opening.Opening).Id,Phase=phase,StartedTick=started,ProgressTick=progress,InitialForceFulfilled=initialForceFulfilled,ProtectedCapturerId=ProtectedUnit,Reason=reason,Completed=completed.OrderBy(x=>x).ToArray()};
        private static bool Live(PlayableBuildingSnapshot b)=>(b.Health>0||b.Phase==ConstructionPhase.Pending||b.Phase==ConstructionPhase.Constructing)&&b.PrivateState?.Lifecycle?.Selling!=true;
        private static int Income(PlayableAiObservation o)=>o.Buildings.Count(b=>b.Owner==o.Owner&&Live(b)&&b.Phase==ConstructionPhase.Ready&&(b.Kind==PlayableBuildingKind.Refinery||b.Kind==PlayableBuildingKind.Mine));
        // Paid foundations cover construction targets, but provide neither income nor readiness.
        private static int CommittedIncome(PlayableAiObservation o)=>o.Buildings.Count(b=>b.Owner==o.Owner&&Live(b)&&(b.Kind==PlayableBuildingKind.Refinery||b.Kind==PlayableBuildingKind.Mine));
        private static bool Ready(PlayableAiObservation o,PlayableBuildingKind k)=>o.Buildings.Any(b=>b.Owner==o.Owner&&Live(b)&&b.Phase==ConstructionPhase.Ready&&b.Kind==k);
        internal static bool ReplacementAvailable(PlayableAiObservation o,PlayableProfile p,long spendable)
        {
            if(spendable<PlayableUnitRules.Cost(p,PlayableEntityKind.Explorer))return false;
            return o.Buildings.Where(b=>b.Owner==o.Owner&&b.Kind==PlayableBuildingKind.Factory).Any(b=>
            {
                var a=new PlayableAiAction(1,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,PlayableCommandKind.QueueExplorer,new[]{b.Id},unitKind:PlayableEntityKind.Explorer,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
                return AiEconomyAdmission.Reject(o,p,a)==null;
            });
        }
        public void Observe(PlayableAiObservation o,AiKnowledgeState knowledge,AiArmyDeployment deployment,AiProfile p)
        {
            if(o.OwnerId!=opening.OwnerId||o.Generation!=generation)throw new ArgumentException("Opening observation binding");
            if(knowledge!=null&&(knowledge.OwnerId!=o.OwnerId||knowledge.Generation!=generation||knowledge.ObservationTick!=o.Tick))throw new ArgumentException("Opening knowledge binding");
            if(deployment!=null&&(deployment.OwnerId!=o.OwnerId||deployment.Generation!=generation||deployment.Seed!=o.Seed||deployment.ProfileId!=o.ProfileId||deployment.ProfileRevision!=o.ProfileRevision||deployment.ObservedTick!=o.Tick||deployment.StartedTick>o.Tick||deployment.ArmyId<=0))throw new ArgumentException("Opening deployment binding");
            int previousMilestones=completed.Count;
            if(started<0)
            {
                started=progress=o.Tick;
                if(opening.Opening==PlayableAiOpening.GreedySafe&&Sample("greedy-opening-pressure")<V(p,"greedyPressureShare"))
                    openingChoiceSlot=GreedyPressureSelected;
                bool airIntent=opening.Opening==PlayableAiOpening.Air||p.OpeningPlans&&Sample("first-hangar")<p.Value("plans.hangarShare");
                air=p.OpeningPlans&&airIntent;
                if(airIntent||GroundRush)capturer=o.Entities.Where(u=>u.Owner==o.Owner&&u.Health>0&&u.Kind==PlayableEntityKind.Explorer).OrderBy(u=>u.Id).Select(u=>u.Id).FirstOrDefault();
                greedyAir=!p.OpeningPlans&&airIntent&&Sample("solo-air-income")<V(p,"greedyAirShare");
                forceKind=Sample("opening-force-kind")<V(p,"openingExplorerShare")?PlayableEntityKind.Explorer:PlayableEntityKind.Tank;
                mixedForce=Sample("mixed-opening")<V(p,"openingExplorerShare");
                if(!p.OpeningPlans&&opening.Opening==PlayableAiOpening.BlindRush)
                {
                    mixedForce|=forceKind==PlayableEntityKind.Explorer;
                    forceKind=PlayableEntityKind.Tank;
                }
                if(!p.OpeningPlans&&opening.Opening==PlayableAiOpening.ExplorerAllIn)
                {
                    mixedForce=false;
                    forceKind=PlayableEntityKind.Explorer;
                }
            }
            // Relay openings use the first unit for useful field work, including contest combat.
            if(!o.Domination.HasValue&&AiRelayObjectives.HasRelays(o)&&(!p.OpeningPlans||!air))capturerReleased=true;
            if(capturer>0&&!capturerReleased&&ReplacementAvailable(o,PlayableProfileForObservation??PlayableProfile.ThreeCrossingsDefault,SpendableCredits))capturerReleased=true;
            refineries=Income(o);
            int requested=RequiredHomeRefineryCount(p);
            if(!producerChosen&&CommittedIncome(o)>=requested)
            {
                if(!p.OpeningPlans)air=opening.Opening==PlayableAiOpening.Air;
                producerChosen=true;
                if(producerChosen&&!air)capturerReleased=true;
                if(producerChosen)requiredForce=FastTech?(int)p.Value("plans.techCover"):air?AirFirstWave(p,"airCalm"):
                    opening.Opening==PlayableAiOpening.BlindRush?(int)V(p,"aggressiveFirst"):
                    opening.Opening==PlayableAiOpening.ExplorerAllIn?Range(p,"allInMin","allInMax","all-in-size"):Range(p,"reinforcedMin","reinforcedMax","opening-size");
            }
            if(refineries>=requested)completed.Add("income");
            bool lostProducer=phase==PlayableAiOpeningPhase.Active&&completed.Contains("factory")&&!Ready(o,Producer);
            if(lostProducer)
            {
                completed.Remove("factory");completed.Remove("force");completed.Remove("pressure");
                progress=o.Tick;
            }
            if(completed.Contains("income")&&producerChosen&&Ready(o,Producer))completed.Add("factory");

            if(air&&producerChosen&&!FastTech)
            {
                var hawks=o.Entities.Where(u=>u.Owner==o.Owner&&u.Health>0&&u.Kind==PlayableEntityKind.Hawk).Select(u=>u.Id).ToArray();
                bool suitable=o.RouteProofs.Where(r=>hawks.Contains(r.UnitId)&&r.Kind==PlayableRouteTargetKind.VisibleEnemy&&
                    (o.Entities.Any(u=>u.Id==r.TargetId&&o.IsHostile(u.Owner)&&u.Health>0)||o.Buildings.Any(b=>b.Id==r.TargetId&&o.IsHostile(b.Owner)&&b.Health>0))).GroupBy(r=>r.TargetId).Any(g=>g.Select(r=>r.UnitId).Distinct().Count()>=V(p,"airFirst"));
                bool pairRaid=PairPressure(p)&&o.OwnCenterDamage.Count==0;
                requiredForce=pairRaid?2:AirFirstWave(p,suitable?"airFirst":"airCalm");
            }
            if(EarlyGroundPending&&(capturer>0||o.HomeSiteId>0)&&!o.Entities.Any(u=>u.Id==capturer&&u.Owner==o.Owner&&u.Health>0))
                capturer=o.Entities.Where(u=>u.Owner==o.Owner&&u.Health>0&&u.Kind==PlayableEntityKind.Explorer)
                    .OrderBy(u=>u.Id).Select(u=>u.Id).FirstOrDefault();
            var wave=DesiredForce(p,requiredForce);
            if(p.OpeningPlans&&!initialForceFulfilled&&producerChosen)
            {
                int assembled=wave.Sum(x=>Math.Min(x.Value,AvailableFighters(o,x.Key)));
                if(assembled>outpostThreshold){outpostThreshold=assembled;progress=o.Tick;}
            }
            if(producerChosen&&completed.Contains("factory")&&wave.All(x=>AvailableFighters(o,x.Key)>=x.Value))
            {initialForceFulfilled=true;completed.Add("force");}
            if(initialForceFulfilled&&(!air||p.OpeningPlans)&&!reinforceChosen&&opening.Opening==PlayableAiOpening.BlindRush)
            {
                reinforceChosen=true;reinforcementTarget=Range(p,"reinforcedMin","reinforcedMax","aggressive-reinforcement-size");
                bool contact=o.Entities.Any(u=>o.IsHostile(u.Owner)&&u.Health>0);
                bool incomeFirst=p.DifficultyValue(o.Difficulty,"opening.incomeBeforeReinforcement")>0;
                reinforce=o.OwnCenterDamage.Count>0||(!incomeFirst||refineries>=V(p,"doubleIncome"))&&
                    (!air&&AggressivePersonality||contact&&o.Entities.Count(u=>u.Owner==o.Owner&&u.Health>0)>=o.Entities.Count(u=>o.IsHostile(u.Owner)&&u.Health>0)||Sample("aggressive-continuation")<V(p,"reinforceShare"));
            }
            if(reinforceChosen&&reinforce&&!reinforcementFulfilled&&DesiredForce(p,reinforcementTarget).All(x=>AvailableFighters(o,x.Key)>=x.Value))reinforcementFulfilled=true;
            // Keep observing the historical first force after fallback. A deadline
            // releases opening execution, not its unpaid recovery/force obligations.
            if(deployment!=null&&initialForceFulfilled&&completed.Contains("factory"))
            {completed.Add("pressure");if(phase==PlayableAiOpeningPhase.Active)phase=PlayableAiOpeningPhase.Complete;}
            if(phase==PlayableAiOpeningPhase.Aborted)return;
            if(phase==PlayableAiOpeningPhase.Active&&o.Tick-(p.OpeningPlans?progress:started)>=AiProfile.SecondsToTicks(p.Value("opening.deadlineSeconds"),30))
            {phase=PlayableAiOpeningPhase.Aborted;reason="opening deadline reached; fallback ordinary-macro-army";return;}
            bool needsBuilding=CommittedIncome(o)<requested||producerChosen&&!o.Buildings.Any(b=>b.Owner==o.Owner&&b.Kind==Producer&&Live(b));
            bool openSlot=o.Sites.Any(s=>s.Owner==o.Owner&&s.Ready&&!s.Contested&&s.Site.Slots.Any(slot=>!o.Buildings.Any(b=>b.SiteId==s.Site.Id&&b.SlotId==slot.Id)));
            if(phase==PlayableAiOpeningPhase.Active&&needsBuilding&&!openSlot)
            {phase=PlayableAiOpeningPhase.Aborted;reason="opening has no free building slot; fallback ordinary-macro-army";return;}
            if(completed.Count>previousMilestones)progress=o.Tick;
            reason=producerChosen?(air?"air producer selected":"ground producer selected"):"waiting for opening income";
            if(lostProducer)reason="replan: producer lost";
        }
        internal PlayableProfile PlayableProfileForObservation{get;set;}
        internal int RequiredHomeRefineryCount(AiProfile p)=>opening.Opening==PlayableAiOpening.GreedySafe||greedyAir?(int)V(p,"greedyIncome"):opening.Opening==PlayableAiOpening.Safe||opening.Opening==PlayableAiOpening.Air||FastTech?(int)V(p,"doubleIncome"):1;
        internal int OpeningIncomeShortfall(PlayableAiObservation o,AiProfile ai)=>
            Math.Max(0,RequiredHomeRefineryCount(ai)-CommittedIncome(o));
        // A new strategic savings clock starts only after the actual chosen
        // home producer and required income are ready (Hangar for Air).
        internal bool CanFundIncomeCapture(PlayableAiObservation o,AiProfile p)=>HomeEconomyReady(o,p);
        internal bool HomeEconomyReady(PlayableAiObservation o,AiProfile p)=>producerChosen&&Ready(o,Producer)&&Income(o)>=RequiredHomeRefineryCount(p);
        public bool MissingEssentialEconomy(PlayableAiObservation o,AiProfile p)=>!HomeEconomyReady(o,p)||!initialForceFulfilled||ReinforcementPending(o);
        internal bool InitialGrowthCommitmentPending(PlayableAiObservation o,AiProfile p)=>HomeEconomyReady(o,p)&&(!initialForceFulfilled||ReinforcementPending(o));
        private int AvailableFighters(PlayableAiObservation o,PlayableEntityKind kind)=>o.Entities.Count(u=>u.Owner==o.Owner&&u.Health>0&&u.Kind==kind&&u.Id!=ProtectedUnit&&u.Id!=GroundScout&&(!EarlyGroundPending||!u.Held&&!u.Departing&&!(u.CurrentOrder!=null&&u.OrderStamp?.Origin==PlayableOrderOrigin.Human))&&(CombatAvailable==null||CombatAvailable(u.Id)));
        internal IReadOnlyDictionary<PlayableEntityKind,int> DesiredForce(AiProfile p,int size)
        {
            var result=new Dictionary<PlayableEntityKind,int>();
            if(air){result[PlayableEntityKind.Hawk]=size;return result;}
            if(mixedForce&&size>1)
            {int explorers=Math.Max(1,Math.Min(size-1,(int)Math.Round(size*V(p,"openingExplorerShare"))));result[PlayableEntityKind.Explorer]=explorers;result[PlayableEntityKind.Tank]=size-explorers;}
            else result[forceKind]=size;
            return result;
        }
        internal int[] InitialMembers(PlayableAiObservation o,AiProfile p)
        {
            if(!InitialAttackPending)return null;
            // A wounded oldest body must not permanently pin a fulfilled opening
            // at home while healthy replacements of the required kind exist.
            return DesiredForce(p,requiredForce).SelectMany(x=>o.Entities.Where(u=>u.Owner==o.Owner&&u.Health>0&&u.Kind==x.Key&&u.Id!=ProtectedUnit&&u.Id!=GroundScout&&!u.Held&&!u.Departing&&!(u.CurrentOrder!=null&&u.OrderStamp?.Origin==PlayableOrderOrigin.Human)&&(CombatAvailable==null||CombatAvailable(u.Id)))
                .OrderByDescending(u=>PlayableUnitRules.HealthRatio(PlayableProfileForObservation??PlayableProfile.Default,u)).ThenBy(u=>u.Id).Take(x.Value).Select(u=>u.Id)).OrderBy(x=>x).ToArray();
        }
        private int Committed(PlayableAiObservation o,PlayableEntityKind kind,AiBudgetState budget=null)=>AvailableFighters(o,kind)+o.Buildings.Where(b=>b.Owner==o.Owner&&b.PrivateState!=null).SelectMany(b=>b.PrivateState.Orders).Count(q=>q.Kind==kind)+(budget?.Unpaid??Array.Empty<AiBudgetEntry>()).Count(e=>e.Action.Kind==PlayableUnitRules.ProductionCommand(kind));
        internal int InitialForceFundingProtection(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiBudgetState budget)
        {
            if(!InitialGrowthCommitmentPending(o,ai)&&!(EarlyGroundPending&&!initialForceFulfilled))return 0;
            return DesiredForce(ai,ReinforcementPending(o)?reinforcementTarget:requiredForce).Sum(x=>Math.Max(0,Math.Max(0,x.Value-Committed(o,x.Key,budget))*PlayableUnitRules.Cost(p,x.Key)-(budget?.Reserved??Array.Empty<AiBudgetEntry>()).Where(e=>e.Purpose=="factory-startup"&&e.Action.UnitKind==x.Key).Sum(e=>e.Amount)));
        }
        internal bool AllowsNormalProductionFunding(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiEconomyCandidate candidate,bool initialGrowthCommitmentPending=false)
            =>candidate!=null&&MacroRequests(o,p,ai,new[]{candidate},initialGrowthCommitmentPending).Any(c=>
                c.Policy=="production"&&AiEconomyAdmission.IntentId(c.Policy,c.Action)==AiEconomyAdmission.IntentId(candidate.Policy,candidate.Action));
        internal int HomeEconomyQuote(PlayableAiObservation o,PlayableProfile p,AiProfile ai,IEnumerable<AiEconomyCandidate> normal)=>MacroRequests(o,p,ai,normal).Where(c=>c.Policy=="economy"&&(c.Legal||c.Reason=="insufficient credits")).Select(c=>TerritoryRules.Cost(p,c.Action.BuildingKind)).DefaultIfEmpty(0).Min();
        internal int HomeEconomyFundingProtection(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiBudgetState ledger)
            =>HomeEconomyFundingProtection(o,p,ai,ledger,out _);
        internal int HomeEconomyFundingProtection(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiBudgetState ledger,out int refineryQuote)
        {
            refineryQuote=0;
            var goals=MacroRequests(o,p,ai,Array.Empty<AiEconomyCandidate>()).Where(c=>c.Action.Kind==PlayableCommandKind.BuildAt&&(c.Legal||c.Reason=="insufficient credits")).GroupBy(c=>c.Action.BuildingKind);
            int quote=0;
            foreach(var g in goals)
            {
                // World foundations already suppress a request. Accepted unpaid builds and
                // true building holds cover only the matching goal; startup cycles cover units.
                if((ledger?.Unpaid??Array.Empty<AiBudgetEntry>()).Any(e=>e.Action.Kind==PlayableCommandKind.BuildAt&&e.Action.BuildingKind==g.Key))continue;
                int held=(ledger?.Reserved??Array.Empty<AiBudgetEntry>()).Where(e=>e.Purpose!="factory-startup"&&e.Action.Kind==PlayableCommandKind.BuildAt&&e.Action.BuildingKind==g.Key).Sum(e=>e.Amount);
                int unheld=Math.Max(0,TerritoryRules.Cost(p,g.Key)-held);
                if(g.Key==PlayableBuildingKind.Refinery)refineryQuote=unheld;
                quote+=unheld;
            }
            return quote;
        }
        public void ObserveReceipt(PlayableAiAction action,PlayableAiTraceRecord receipt){} // Pressure completion uses a deployed army, never a receipt alone.
        internal bool AllowsPostAirFactory(PlayableAiObservation o,AiProfile ai)
        {
            bool solo=!o.Participants.Any(x=>x.Team==o.Team&&x.Id!=o.OwnerId);
            bool capturer=o.Entities.Any(u=>u.Owner==o.Owner&&u.Kind==PlayableEntityKind.Explorer&&u.Health>0);
            bool threat=o.Entities.Any(u=>o.IsHostile(u.Owner)&&u.Health>0)||o.OwnCenterDamage.Count>0;
            return ai.OpeningPlans||!air||!solo||!capturer||Income(o)>=V(ai,threat?"airFactoryThreat":"airFactoryCalm");
        }
        public IReadOnlyList<AiEconomyCandidate> MacroRequests(PlayableAiObservation o,PlayableProfile p,AiProfile ai,IEnumerable<AiEconomyCandidate> normal,bool initialGrowthCommitmentPending=false,IEnumerable<AiEconomyCandidate> doctrineProducers=null)
        {
            var result=new List<AiEconomyCandidate>();
            void Build(PlayableBuildingKind k)
            {
                foreach(var site in o.Sites.Where(s=>s.Owner==o.Owner&&s.Ready&&!s.Contested).OrderBy(s=>s.Site.Id==o.HomeSiteId?0:1).ThenBy(s=>s.Site.Id))
                foreach(var slot in site.Site.Slots.OrderBy(s=>s.Id))
                {
                    var a=new PlayableAiAction(1,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,PlayableCommandKind.BuildAt,siteId:site.Site.Id,slotId:slot.Id,parentId:site.CenterId,buildingKind:k,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
                    result.Add(new AiEconomyCandidate("economy",a,AiEconomyAdmission.Reject(o,p,a,true),1));
                }
            }
            int requested=RequiredHomeRefineryCount(ai);
            int committedIncome=CommittedIncome(o);
            bool missingProducer=producerChosen&&!o.Buildings.Any(b=>b.Owner==o.Owner&&b.Kind==Producer&&Live(b));
            // A completed opening must not repeatedly spend the last producer's
            // rebuilding funds on cheaper income. Illegal rebuilds own no quote.
            if(initialForceFulfilled&&missingProducer&&o.IncomePerSecond>0)
            {
                Build(Producer);
            }
            if(committedIncome<requested)Build(PlayableBuildingKind.Refinery);
            if(missingProducer&&(!initialForceFulfilled||o.IncomePerSecond<=0))Build(Producer);
            bool lostCapturer=!o.Entities.Any(u=>u.Owner==o.Owner&&u.Health>0&&u.Kind==PlayableEntityKind.Explorer);
            bool solo=!o.Participants.Any(x=>x.Team==o.Team&&x.Id!=o.OwnerId);
            bool threat=o.Entities.Any(u=>o.IsHostile(u.Owner)&&u.Health>0)||o.OwnCenterDamage.Count>0;
            bool groundNeeded=air&&(lostCapturer||!ai.OpeningPlans&&solo&&Income(o)>=V(ai,threat?"airFactoryThreat":"airFactoryCalm"));
            if(groundNeeded&&!o.Buildings.Any(b=>b.Owner==o.Owner&&b.Kind==PlayableBuildingKind.Factory&&Live(b)))Build(PlayableBuildingKind.Factory);
            int freeSlots=o.Sites.Where(s=>s.Owner==o.Owner&&s.Ready&&!s.Contested).Sum(s=>s.Site.Slots.Count(slot=>!o.Buildings.Any(b=>b.SiteId==s.Site.Id&&b.SlotId==slot.Id)));
            // Keep the final real slot for the mandatory Factory. The fourth calm income
            // can come from an existing Mine; never fill every slot with Refinery.
            bool reserveFactory=!ai.OpeningPlans&&air&&solo&&!o.Buildings.Any(b=>b.Owner==o.Owner&&b.Kind==PlayableBuildingKind.Factory&&Live(b));
            if(!ai.OpeningPlans&&air&&solo&&initialForceFulfilled&&committedIncome<V(ai,threat?"airFactoryThreat":"airFactoryCalm")&&freeSlots>1)Build(PlayableBuildingKind.Refinery);
            if((!initialForceFulfilled||ReinforcementPending(o))&&producerChosen)
            {
                var goal=DesiredForce(ai,ReinforcementPending(o)?reinforcementTarget:requiredForce);
                // Do not let a cheaper combat Explorer consume the first Tank's
                // bank or queue slot while the aggressive opening is saving for it.
                bool firstTank=EarlyGroundPending&&!initialForceFulfilled&&goal.ContainsKey(PlayableEntityKind.Tank)&&
                    Committed(o,PlayableEntityKind.Tank)==0;
                foreach(var wanted in goal.Where(x=>(!firstTank||x.Key==PlayableEntityKind.Tank)&&Committed(o,x.Key)<x.Value)
                    .OrderBy(x=>(double)Committed(o,x.Key)/Math.Max(1,x.Value)).ThenBy(x=>x.Key))
                {
                    var kind=wanted.Key;
                    foreach(var b in AiEconomyAdmission.Producers(o,AiRosterCatalog.Initial.For(kind)))
                    {
                        var a=new PlayableAiAction(1,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,PlayableUnitRules.ProductionCommand(kind),new[]{b.Id},unitKind:kind,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
                        result.Add(new AiEconomyCandidate("production",a,AiEconomyAdmission.Reject(o,p,a,true),1));
                    }
                    if(result.Any(c=>c.Policy=="production"&&c.Legal))break;
                }
            }
            else if(initialForceFulfilled&&reinforceChosen&&Income(o)<V(ai,"doubleIncome")&&(!reinforce||DesiredForce(ai,reinforcementTarget).All(x=>AvailableFighters(o,x.Key)>=x.Value)))
            {if(committedIncome<V(ai,"doubleIncome"))Build(PlayableBuildingKind.Refinery);}
            else if(initialForceFulfilled&&!reserveFactory)result.AddRange(normal.Where(c=>c.Policy=="production"||c.Action.BuildingKind!=PlayableBuildingKind.Factory&&c.Action.BuildingKind!=PlayableBuildingKind.Hangar));
            // Recover capturers through a real Factory. Existing research/repair/infrastructure is retained after the opening force.
            if(lostCapturer&&Ready(o,PlayableBuildingKind.Factory)&&(!EarlyGroundPending||!result.Any(c=>c.Policy=="production"&&(c.Legal||c.Reason=="insufficient credits"))))
                foreach(var b in AiProductionDemand.Lines(o))
                {var a=new PlayableAiAction(1,o.OwnerId,o.ProfileId,o.ProfileRevision,o.Generation,o.SnapshotSequence,PlayableCommandKind.QueueExplorer,new[]{b.Id},unitKind:PlayableEntityKind.Explorer,seed:o.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);result.Add(new AiEconomyCandidate("production",a,AiEconomyAdmission.Reject(o,p,a,true),1));}
            // A producer already present in the observation can spend a useful
            // idle cycle while the opening still waits for its income milestone.
            // These candidates already include live admission and ledger holds.
            if(!producerChosen)result.AddRange(normal.Where(c=>c.Policy=="production"));
            // Opening recovery owns an overlapping producer obligation. Doctrine contributes
            // complementary requests before canonical request admission, not a second intent.
            // The existing identity retains different types, sites and slots; opening priority wins.
            if(doctrineProducers!=null)result.AddRange(doctrineProducers);
            var requiredProducers=result.Where(c=>c.Policy=="economy"&&c.Action.Kind==PlayableCommandKind.BuildAt&&
                (c.Action.BuildingKind==PlayableBuildingKind.Factory||c.Action.BuildingKind==PlayableBuildingKind.Hangar)&&
                (c.Legal||c.Reason=="insufficient credits")).Select(c=>c.Action.BuildingKind).Distinct().ToArray();
            bool recoverProduction=initialForceFulfilled&&o.IncomePerSecond>0&&requiredProducers.Length>0;
            return result.Where(c=>!recoverProduction||c.Policy!="economy"||requiredProducers.Contains(c.Action.BuildingKind))
                .GroupBy(c=>AiEconomyAdmission.IntentId(c.Policy,c.Action)).Select(g=>g.First()).ToArray();
        }
        internal void WriteState(BinaryWriter w)
        {w.Write(legacyTeamResolved);WorldWire.String(w,legacyTeamAirWinner);w.Write(mixedForce);w.Write(reinforcementFulfilled);w.Write(greedyAir);w.Write(reinforceChosen);w.Write(reinforce);w.Write(reinforcementTarget);w.Write(capturer);w.Write(capturerReleased);w.Write(started);w.Write(progress);w.Write(openingChoiceSlot);w.Write(producerChosen);w.Write(air);w.Write(initialForceFulfilled);w.Write(requiredForce);w.Write(refineries);w.Write(outpostThreshold);w.Write((int)forceKind);w.Write((int)phase);WorldWire.String(w,reason);WorldWire.Array(w,completed.OrderBy(x=>x).ToArray(),x=>WorldWire.String(w,x));}
        internal void ReadState(BinaryReader r,long tick)
        {legacyTeamResolved=WorldWire.Boolean(r);legacyTeamAirWinner=WorldWire.String(r);mixedForce=WorldWire.Boolean(r);reinforcementFulfilled=WorldWire.Boolean(r);greedyAir=WorldWire.Boolean(r);reinforceChosen=WorldWire.Boolean(r);reinforce=WorldWire.Boolean(r);reinforcementTarget=r.ReadInt32();capturer=r.ReadInt32();capturerReleased=WorldWire.Boolean(r);started=r.ReadInt64();progress=r.ReadInt64();openingChoiceSlot=r.ReadInt64();producerChosen=WorldWire.Boolean(r);air=WorldWire.Boolean(r);initialForceFulfilled=WorldWire.Boolean(r);requiredForce=r.ReadInt32();refineries=r.ReadInt32();outpostThreshold=r.ReadInt32();forceKind=WorldWire.EnumValue<PlayableEntityKind>(r);phase=WorldWire.EnumValue<PlayableAiOpeningPhase>(r);reason=WorldWire.String(r);foreach(var x in WorldWire.Array(r,()=>WorldWire.String(r)))AiStateWire.Require(new[]{"income","factory","force","pressure"}.Contains(x)&&completed.Add(x),"opening milestone");AiStateWire.Require(started>=-1&&started<=tick&&openingChoiceSlot>=GreedyPressureSelected&&openingChoiceSlot<=tick&&requiredForce>=0&&refineries>=0&&outpostThreshold>=0&&reason!=null,"opening clocks/values");
            AiStateWire.Require((!completed.Contains("factory")||completed.Contains("income"))&&(!completed.Contains("force")||completed.Contains("factory")&&initialForceFulfilled)&&(!completed.Contains("pressure")||completed.Contains("force"))&&(phase!=PlayableAiOpeningPhase.Complete||completed.Count==4),"opening milestone dependency state");}
    }
}
