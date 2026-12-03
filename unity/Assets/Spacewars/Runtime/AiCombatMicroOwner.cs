using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    internal sealed partial class PlayableAiOwnerLoop
    {
        internal bool IsAppliedCombatFocus(PlayableOrderStamp stamp,int target)=>combatMicro.IsAppliedFocus(stamp,target);
        internal bool IsAppliedCombatWithdrawal(PlayableOrderStamp stamp)=>combatMicro.IsAppliedWithdrawal(stamp);
        internal bool IsAppliedCerberusManeuver(PlayableOrderStamp stamp) =>
            combatMicro.IsAppliedCerberusManeuver(stamp);
        internal void CombatReturnShot(PlayableOrderStamp stamp,long tick,bool completedWithdrawal=false)=>combatMicro.ReturnShot(stamp,OwnerId,tick,nativeProfile,Difficulty,completedWithdrawal);
        internal void RetireUnavailableGroundRepairs(PlayableDomain domain)
            =>combatMicro.RetireUnavailableGroundRepairs(domain,OwnerId,nativeProfile,Difficulty);
        internal void RetireDeniedGroundRepair(PlayableDomain domain,MotionExecutionBinding binding,string reason)
            =>combatMicro.RetireDeniedGroundRepair(domain,OwnerId,binding,reason,nativeProfile,Difficulty);
        internal bool MissedCombatRelease(PlayableAiOwnerLoop current,long observedTick)=>combatMicro.MissedRelease(current.combatMicro,observedTick,nativeProfile,Difficulty);
        private AiCombatMicroAttention combatAttention=new AiCombatMicroAttention();
        private AiCombatMicroPolicy combatMicro=new AiCombatMicroPolicy();
        private PlayableAiObservation microAdmission;
        internal AiCombatMicroAttention CombatAttention=>combatAttention;
        internal void InheritCombatAttention(PlayableAiOwnerLoop authoritative)
        {combatAttention=authoritative.combatAttention.Copy();}
        void BindCombatMicro(PlayableAiObservation view)
        {
            microAdmission=view;
            combatMicro.AssaultingCenter=id=>id==armyPlanner.FinishingArmyId||id==flankPlanner.FinishingArmyId;
            combatMicro.GroupPassage=id=>(armyPlanner.Passing&&armies.ArmyFor(id)==armyPlanner.Capture().ArmyId)||(flankPlanner.Passing&&armies.ArmyFor(id)==flankPlanner.Capture().ArmyId);
            // Rebind from this owner on every review/delivery; clones and restored
            // owners never inherit a closure into a former owner or unsaved truth.
            armyPlanner.CombatMicroOrder=flankPlanner.CombatMicroOrder=(o,a,u)=>combatMicro.CurrentOverride(o,a,u);
            armies.CombatMicroAuthorization=intent=>combatMicro.Authorizes(intent,microAdmission,profile,nativeProfile,nativeConfig.Difficulty,armies);
        }
        bool MicroReserved(PlayableAiAction a)=>Tactical(a)&&a.EntityIds.Any(combatMicro.Reserves);
        bool ProtectsCombatReturn(PlayableAiAction action,Func<int,PlayableEntitySnapshot> actor,long tick)=>
            Tactical(action)&&action.EntityIds.Any(id=>combatMicro.HasAppliedReturn(id)&&
                combatMicro.ProtectsReturn(actor(id),OwnerId,Generation,tick,nativeProfile,Difficulty,armies));
        Exception PreemptCombatMicro(PlayableAiAction a)
        {
            Exception failure=null;
            void Attempt(Action operation){try{operation();}catch(Exception error){if(failure==null)failure=error;else PlayableDomain.PreserveTacticalSecondary(failure,error);}}
            foreach(var item in pendingItems.Where(x=>x.PolicyName==AiCombatMicroPolicy.Policy&&x.Action.EntityIds.Intersect(a.EntityIds).Any()).ToArray())
                Attempt(()=>CancelItem(item,PlayableAiDeliveryStatus.Cancelled,"Urgent defense preempts local micro."));
            Attempt(()=>combatMicro.Preempt(a.EntityIds));
            return failure;
        }
        long CombatReaction(PlayableAiAction action,long tick,long expires)
        {
            long maximum=AiProfile.SecondsToTicks(nativeProfile.DifficultyValue(nativeConfig.Difficulty,"control.reactionMaxSeconds"),30);
            // Original intent lifetime remains authoritative for every policy.
            maximum=Math.Min(maximum,Math.Max(0,expires-tick));
            if(maximum<ObservationDelayTicks)throw new InvalidOperationException("New intent lacks its minimum reaction window.");
            long spread=maximum-ObservationDelayTicks;
            ulong key=unchecked((ulong)(tick*397+action.ActionId*7919+opening.MatchSeed));
            return ObservationDelayTicks+(long)(key%(ulong)(spread+1));
        }
        internal bool EconomyContinuity=>nativeProfile.Value("economy.continuityEnabled")>0;
        static bool EssentialEconomy(PlayableAiAction action)=>AiRosterCatalog.IsProduction(action.Kind)||
            action.Kind is PlayableCommandKind.BuildFactory or PlayableCommandKind.BuildRefinery||
            action.Kind==PlayableCommandKind.BuildAt&&action.BuildingKind is PlayableBuildingKind.Factory or
                PlayableBuildingKind.Hangar or PlayableBuildingKind.Refinery or PlayableBuildingKind.Mine or
                PlayableBuildingKind.Outpost or PlayableBuildingKind.Headquarters;
        Pending[] DeliveryOrder(long tick)
        {
            if(!EconomyContinuity||pendingItems.Count<2)return pendingItems.ToArray();
            long refill=AiCombatMicroAttention.RefillTicks(nativeProfile,Difficulty);
            int Rank(Pending item)
            {
                if(item.DueTick>tick||item.Intent.ExpiresTick<tick)return 0;
                if(EssentialEconomy(item.Action))return tick-item.DueTick>=refill?3:1;
                return item.Intent.Priority>=2?2:0;
            }
            return pendingItems.OrderByDescending(Rank).ToArray();
        }
        private PlayableEntityKind? repeatDecision;
        private PlayableEntityKind? nextGround, nextAir;
        private bool replaceScout;
        private bool recoverGround, recoverAir;
        private static bool OrdinarySuccessor(PlayableEntityKind kind)=>kind is PlayableEntityKind.Tank or
            PlayableEntityKind.Explorer or PlayableEntityKind.Shkval or PlayableEntityKind.Hawk;

        private int? productionProtection;
        private long productionReviewUntil;
        private int upgradeProducerWhenIdle;
        internal void KeepProductionProtection(PlayableAiOwnerLoop previous)
        {
            if(productionProtection.HasValue)return;
            productionProtection=previous.productionProtection;
            productionReviewUntil=previous.productionReviewUntil;
            upgradeProducerWhenIdle=previous.upgradeProducerWhenIdle;
        }
        private bool SeniorProduction => AiProfile.BehaviorDifficulty(Difficulty)==AiDifficulty.Veteran;
        internal void PrepareProductionRepeat(PlayableSnapshot snapshot)
        {
            var observation=PlayableAiObservation.From(snapshot,Difficulty);
            repeatDecision=null;
            nextGround=null;
            nextAir=null;
            replaceScout=ScoutReplacementNeeded(observation);
            var openingState=openingExecutor.Capture();
            bool recovering=SeniorProduction&&openingState.Phase==PlayableAiOpeningPhase.Aborted&&!openingState.InitialForceFulfilled;
            recoverGround=recovering&&openingExecutor.Producer!=PlayableBuildingKind.Factory;
            recoverAir=recovering&&openingExecutor.Producer!=PlayableBuildingKind.Hangar;
            if(!openingState.InitialForceFulfilled||!doctrine.Ready)return;
            var targets=doctrine.ProductionTargets(observation,nativeProfile);
            if(targets.Count(value=>value>0)==1)
            {
                if(targets[0]>0)repeatDecision=PlayableEntityKind.Tank;
                else if(targets[1]>0)repeatDecision=PlayableEntityKind.Explorer;
                else if(targets[2]>0)repeatDecision=PlayableEntityKind.Shkval;
                else if(targets[3]>0)repeatDecision=PlayableEntityKind.Hawk;
            }
            if(!SeniorProduction)return;
            if(targets[3]>0)nextAir=PlayableEntityKind.Hawk;
            if(targets[0]+targets[1]+targets[2]>0)
                nextGround=replaceScout?PlayableEntityKind.Explorer:doctrine.GroundProductionKind(observation,nativeProfile);
        }
        bool ScoutReplacementNeeded(PlayableAiObservation observation)=>ScoutBudget>0&&
            !observation.Entities.Any(u=>u.Owner==observation.Owner&&u.Kind==PlayableEntityKind.Explorer&&u.Health>0)&&
            !observation.Buildings.Any(b=>b.Owner==observation.Owner&&b.PrivateState?.Orders.Any(o=>o.Kind==PlayableEntityKind.Explorer)==true);
        void EnableRepeatProduction(PlayableDomain domain,Pending item)
        {
            if(launches.ReservationFor(item.Action)!=null)return;
            var kind=roster.Production(item.Action.Kind).kind;
            if(!domain.BackgroundDecisionProjections)PrepareProductionRepeat(RepeatSnapshot(domain));
            bool series=repeatDecision==kind;
            var successor=kind==PlayableEntityKind.Hawk?nextAir:nextGround;
            // Enrol the paid line even while its next cycle is being saved for.
            // Admission below prices that cycle again at the actual release tick.
            bool recovery=kind==PlayableEntityKind.Hawk?recoverAir:recoverGround;
            if(series||successor.HasValue||recovery)
                domain.SetAiProductionRepeat(item.Action.EntityIds.Single(),OwnerId,kind,SeniorProduction&&(successor.HasValue||recovery));
        }
        private int idleInvestmentProducer;
        private PlayableAiAction idleCompositionOrder;
        private long idleCompositionTick;
        private long idleCompositionProtection;
        private bool PendingOnLine(PlayableDomain domain,int id)=>pendingItems.Any(p=>p.Intent.ExpiresTick>=domain.Tick&&
            (AiRosterCatalog.IsProduction(p.Action.Kind)||p.Action.Kind==PlayableCommandKind.UpgradeProducer)&&p.Action.EntityIds.Contains(id));
        private bool LineHasCommitment(PlayableDomain domain,int id)
            =>id==upgradeProducerWhenIdle&&domain.AiProducerCanStillUpgrade(id,OwnerId)||
                PendingOnLine(domain,id);

        // An established line may have no standing order after a restore, opening
        // change or expired composition review. Price one unit from a fresh owner
        // view; it never creates an unlimited series or consumes a startup hold.
        internal PlayableEntityKind? FundIdleCycle(PlayableDomain domain,int id)
        {
            if(!SeniorProduction||!EconomyContinuity||(domain.Tick+id)%Math.Max(1,DecisionIntervalTicks)!=0||
                !domain.Authorizes(OwnerId)||PendingOnLine(domain,id))return null;
            if(launches.ContainsProducer(id)||id==upgradeProducerWhenIdle&&domain.AiProducerCanStillUpgrade(id,OwnerId))
            {
                idleInvestmentProducer=id;
                return null;
            }
            long free=FreeProductionCredits(domain);
            // The ledger already excludes accepted projects. While restoring a
            // plan keep one building affordable, plus any actual opening quote below.
            long floor=productionProtection??profile.FactoryCreditCost;
            if(domain.Tick>productionReviewUntil)floor=Math.Max(floor,profile.FactoryCreditCost);
            if(free<floor)return null;
            var state=openingExecutor.Capture();
            bool openingForce=!state.InitialForceFulfilled;
            bool activeOpening=openingForce&&state.Phase==PlayableAiOpeningPhase.Active;
            if(openingForce&&!activeOpening&&state.Phase!=PlayableAiOpeningPhase.Aborted)return null;
            var view=PlayableAiObservation.From(RepeatSnapshot(domain),Difficulty);
            var building=view.Buildings.FirstOrDefault(b=>b.Owner==view.Owner&&b.Id==id);
            if(building==null||activeOpening&&building.Kind!=openingExecutor.Producer)return null;
            var ledger=budget.Capture();
            if(openingExecutor.HasContinuationCommitment(nativeProfile)||openingForce)
                floor=Math.Max(floor,openingExecutor.HomeEconomyFundingProtection(view,profile,nativeProfile,ledger));
            // Each candidate below is priced against the reviewed protection.
            // The opening's own producer may buy a unit that the opening still
            // requests. Recovery can also use its other lines for ordinary composition.
            var choices=openingForce&&building.Kind==openingExecutor.Producer?
                openingExecutor.MacroRequests(view,profile,nativeProfile,Array.Empty<AiEconomyCandidate>()):
                composition.Assess(view,profile,nativeProfile,ledger,ScoutBudget,
                view.Buildings.Where(b=>b.Owner==view.Owner&&launches.ContainsProducer(b.Id)).Select(b=>b.Id),
                usefulScoutDemand:ScoutReplacementNeeded(view),idleProducer:id).Candidates;
            foreach(var c in choices)
            {
                if(!c.Legal||c.Policy!="production"||!c.Action.EntityIds.Contains(id)||
                    launches.ReservationFor(c.Action)!=null)continue;
                // A command still in flight on another line can already cover the opening deficit.
                if(activeOpening&&ledger.Unpaid.Any(entry=>entry.Action.Kind==c.Action.Kind))continue;
                if(state.Phase==PlayableAiOpeningPhase.Active&&!openingExecutor.AllowsNormalProductionFunding(view,profile,
                    nativeProfile,c,openingExecutor.InitialGrowthCommitmentPending(view,nativeProfile)))continue;
                int cost=PlayableUnitRules.Cost(profile,c.Action.UnitKind);
                if(free<floor+cost)continue;
                if(OrdinarySuccessor(c.Action.UnitKind))return c.Action.UnitKind;
                // Support needs a fresh role deficit and cover. Submit a single
                // normal command; never put the specialist on standing repeat.
                if(!PlayableUnitRules.RequiresTierThree(c.Action.UnitKind))
                {
                    idleInvestmentProducer=id;
                    idleCompositionOrder=c.Action;
                    idleCompositionTick=domain.Tick;
                    idleCompositionProtection=floor;
                }
                return null;
            }
            return null;
        }
        internal void ServiceIdleInvestment(PlayableDomain domain,long humanSequence)
        {
            int id=idleInvestmentProducer;
            if(id==0)return;
            idleInvestmentProducer=0;
            var compositionOrder=idleCompositionOrder;
            idleCompositionOrder=null;
            bool specialist=compositionOrder!=null&&compositionOrder.EntityIds.Contains(id)&&
                domain.Tick-idleCompositionTick<=DecisionIntervalTicks;
            if(pendingItems.Count>=actionLimit||!domain.Authorizes(OwnerId)||PendingOnLine(domain,id))return;
            bool startup=launches.ContainsProducer(id);
            bool upgradeDue=id==upgradeProducerWhenIdle;
            if(!startup&&!upgradeDue&&!specialist)return;
            string policy=startup||!upgradeDue?"production":"economy";
            if(pendingItems.Any(item=>item.PolicyName==policy)||policy=="economy"&&economy.HasPendingObligation)return;
            var view=PlayableAiObservation.From(RepeatSnapshot(domain),Difficulty);
            var line=view.Buildings.FirstOrDefault(b=>b.Owner==view.Owner&&b.Id==id&&b.Health>0&&
                b.Phase==ConstructionPhase.Ready&&!b.SystemsDisabled&&b.QueueCount==0&&b.LaunchPhase==0&&b.PrivateState?.Lifecycle?.Selling!=true);
            if(line==null)return;
            var ledger=budget.Capture();
            PlayableAiAction action;
            Action commit;
            Action<PlayableAiTraceRecord> feedback;
            if(policy=="production")
            {
                if(production.HasPendingObligation)return;
                var order=compositionOrder;
                if(startup)
                {
                    var hold=ledger.Reserved.FirstOrDefault(e=>launches.IsStartup(e)&&e.ExpiresTick>=view.Tick&&e.Action.EntityIds.Contains(id));
                    if(hold==null)return;
                    var kind=hold.Action.UnitKind;
                    order=new PlayableAiAction(1,OwnerId,view.ProfileId,view.ProfileRevision,Generation,view.SnapshotSequence,
                        PlayableUnitRules.ProductionCommand(kind),new[]{id},unitKind:kind,seed:view.Seed,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
                }
                else if(FreeProductionCredits(domain)<Math.Max(idleCompositionProtection,productionProtection??0)+
                        PlayableUnitRules.Cost(profile,order.UnitKind))return;
                if(AiEconomyAdmission.Reject(view,profile,order,true,roster,allowNextFactoryOrder:true)!=null)return;
                var planner=production.Fork();
                action=planner.Admit(view,order);commit=()=>production=planner;feedback=planner.ObserveReceipt;
            }
            else
            {
                long available=FreeProductionCredits(domain)-(productionProtection??0);
                var kind=doctrine.Ready?doctrine.GroundProductionKind(view,nativeProfile):PlayableEntityKind.Tank;
                var upgrade=AiEconomicInvestmentPlanner.BuildingUpgrade(view,profile,nativeProfile,kind,available,false);
                if(upgrade?.Kind!=PlayableCommandKind.UpgradeProducer||!upgrade.EntityIds.Contains(id))
                {
                    upgradeProducerWhenIdle=0;
                    return;
                }
                var planner=economy.Fork();
                action=planner.Admit(view,upgrade);commit=()=>economy=planner;feedback=planner.ObserveReceipt;
            }
            if(action==null)return;
            var intent=Proposal(policy,action,view,1);
            if(intent==null||startup&&intent.ReservationId==null)return;
            intent.Commit=commit;intent.Feedback=feedback;
            int free=view.Population.Capacity-view.Population.Living-view.Population.Reserved;
            if(arbiter.Select(new[]{intent},view.Tick,view.Credits,free,1,budget,armies,profile).Count==0)return;
            CommitSelectedIntent(intent,new AiReceiptIdentity(Generation,OwnerId,++ordinal,1),view,humanSequence);
        }
        PlayableSnapshot RepeatSnapshot(PlayableDomain domain)=>domain.PlayerSnapshot(0,RuntimeStatus.Running,false,
            new PlayableRuntimeMetrics(0,0,0,0,0),null,opening.MatchSeed,domain.OwnerFor(OwnerId));
        private long FreeProductionCredits(PlayableDomain domain)=>
            (long)domain.AiLiquidCredits(OwnerId)-budget.SafetyReserve-budget.Reserved-budget.Unpaid;
        private bool CanFundSuccessor(PlayableDomain domain,PlayableEntityKind kind)
        {
            if(!productionProtection.HasValue||domain.Tick>productionReviewUntil)return false;
            int cost=PlayableUnitRules.Cost(profile,kind);
            return FreeProductionCredits(domain)>=productionProtection.Value+cost;
        }
        internal AiProductionRefill RepeatProductionAdmission(PlayableDomain domain,int producerId,PlayableEntityKind previous)
        {
            if(!EconomyContinuity)return AiProductionRefill.Withdraw;
            if(LineHasCommitment(domain,producerId))return AiProductionRefill.Wait;
            long free=FreeProductionCredits(domain);
            int reserve=SeniorProduction?productionProtection??profile.FactoryCreditCost:profile.FactoryCreditCost;
            if(free<=reserve)return AiProductionRefill.Wait;
            if(!domain.BackgroundDecisionProjections)PrepareProductionRepeat(RepeatSnapshot(domain));
            if(repeatDecision==previous)
            {
                if(previous!=PlayableEntityKind.Hawk&&previous!=PlayableEntityKind.Explorer&&replaceScout)
                    return SeniorProduction&&CanFundSuccessor(domain,PlayableEntityKind.Explorer)?
                        AiProductionRefill.Once(PlayableEntityKind.Explorer):AiProductionRefill.Withdraw;
                return free>=reserve+PlayableUnitRules.Cost(profile,previous)?AiProductionRefill.Series(previous):AiProductionRefill.Wait;
            }
            // Keep a funded line working between reviews. The latest composition and
            // the next infrastructure quote expire with the measured income window.
            var kind=previous==PlayableEntityKind.Hawk?nextAir:nextGround;
            if(SeniorProduction&&(!productionProtection.HasValue||domain.Tick>productionReviewUntil))
                return AiProductionRefill.Wait;
            if(!kind.HasValue)
            {
                bool recovery=previous==PlayableEntityKind.Hawk?recoverAir:recoverGround;
                if(!recovery||!OrdinarySuccessor(previous))return AiProductionRefill.Withdraw;
                return CanFundSuccessor(domain,previous)?AiProductionRefill.Once(previous):AiProductionRefill.Wait;
            }
            return CanFundSuccessor(domain,kind.Value)?AiProductionRefill.Series(kind.Value):AiProductionRefill.Wait;
        }
        long IntentLifetime(PlayableAiAction action)
        {
            long ordinary=DecisionIntervalTicks+ObservationDelayTicks;
            bool fundedInvestment=SeniorProduction&&action.Kind is (PlayableCommandKind.QueueResearch or PlayableCommandKind.UpgradeProducer);
            if(!EconomyContinuity||!EssentialEconomy(action)&&!fundedInvestment)return ordinary;
            long maxReaction=AiProfile.SecondsToTicks(nativeProfile.DifficultyValue(Difficulty,"control.reactionMaxSeconds"),30);
            long service=maxReaction+2*AiCombatMicroAttention.RefillTicks(nativeProfile,Difficulty);
            return Math.Max(ordinary,Math.Min(service,budget.ReservationLifetimeTicks));
        }
        bool CombatAttentionAllows(PlayableDomain domain,Pending item,int index)
        {
            bool micro=item.PolicyName==AiCombatMicroPolicy.Policy;
            bool other=pendingItems.Any(p=>(p.PolicyName==AiCombatMicroPolicy.Policy)!=micro&&p.DueTick<=domain.Tick&&p.Intent.ExpiresTick>=domain.Tick);
            if(combatAttention.Allows(domain.Tick,nativeProfile,nativeConfig.Difficulty,micro,other))return true;
            pendingItems.Insert(Math.Min(index,pendingItems.Count),item);return false;
        }
    }
    internal sealed partial class PlayableDomain
    {
        internal bool RetireGroundRepairMove(string ownerId,int entity,int tower,long sequence,long action,long issued,
            long remainingTicks,AiProfile ai,AiDifficulty difficulty,out PlayableOrderStamp stamp,out NavLocation location,out string reason)
        {
            stamp=null;location=default;reason=null;
            if(!TryReadGroundRepairMove(ownerId,entity,sequence,action,issued,out var unit,out var actor,out var execution))return false;
            if(!CombatExecutionRepairReady(tower,unit.Owner,entity))reason="tower-unavailable";
            else if(remainingTicks<0)reason="repair-phase-expired";
            else if(!WaitingForWreck(entity)&&execution.TerminalFailure is TerminalRouteFailure failure&&TerminalProofMatches(execution,actor))
                reason="route-"+failure.Outcome.ToString().ToLowerInvariant();
            else if(execution.Assigned.HasValue&&!AtAssignedTacticalEndpoint(execution,actor)&&
                !AiCombatMicroPolicy.RepairFitsPhase(profile,ai,difficulty,unit.Kind,unit.Health,
                    UnitMaximumHealth(unit.Owner,unit.Kind),Distance(actor.Position,execution.Assigned.Value.Position),remainingTicks))
                reason="travel-and-healing-exceed-phase";
            if(reason==null)return false;
            stamp=execution.Stamp;location=actor.Location.Detached();
            return CommitInternalTactical(execution.Issuance,new[]{entity},InternalTacticalKind.CancelRepair,activationRevision:stamp.Revision);
        }

        internal bool CancelDeniedGroundRepairMove(MotionExecutionBinding binding,long action,long issued,out NavLocation location)
        {
            location=default;
            int entity=(int)binding.Entity;
            if(!TryReadGroundRepairMove(binding.Owner,entity,binding.Command,action,issued,out _,out var actor,out var execution)||
                execution.Stamp.Revision!=binding.Activation||!CombatExecutionGroundBindingCurrent(binding,actor))return false;
            location=actor.Location.Detached();
            return CommitInternalTactical(execution.Issuance,new[]{entity},InternalTacticalKind.CancelRepair,activationRevision:binding.Activation);
        }
        private bool TryReadGroundRepairMove(string ownerId,int entity,long sequence,long action,long issued,
            out Unit unit,out NavUnit actor,out QueueExecution execution)
        {
            actor=null;
            execution=null;
            if(!units.TryGetValue(entity,out unit)||unit.Air!=null||unit.Health<=0||unit.Owner!=OwnerFor(ownerId)||Frozen(unit)||
                !TryActor(entity,out actor)||actor.Held||unit.LastOrder is not PlayableOrderStamp stamp||
                stamp.UnitId!=entity||stamp.Owner!=unit.Owner||stamp.Generation!=navigation.Generation||stamp.Origin!=PlayableOrderOrigin.Ai||
                stamp.Source!=PlayableAiOpeningComposition.SourceIdentity||stamp.Kind!=PlayableCommandKind.Move||
                stamp.Sequence!=sequence||stamp.ActionId!=action||stamp.JobId!=action||stamp.Tick!=issued||
                !tacticalQueues.TryGetValue(entity,out var queue))return false;

            // If a repair replaces a fighting order, the old active execution
            // can coexist with the pending repair until its route is installed.
            execution=queue.Pending??queue.Active;
            var queuedStamp=execution?.Stamp;
            return execution!=null&&!execution.Interrupted&&execution.Incarnation==actor.Incarnation&&queuedStamp!=null&&
                queuedStamp.Revision==stamp.Revision&&queuedStamp.Sequence==stamp.Sequence&&queuedStamp.ActionId==stamp.ActionId;
        }
        private void ReleaseOutOfRangeMicroFocus(Unit unit,NavUnit self)
        {
            if(!unit.ExplicitTarget||unit.CurrentOrder?.Kind!=PlayableTacticalOrderKind.Attack||
                unit.LastOrder?.Origin!=PlayableOrderOrigin.Ai||combatExecutionOwners==null||
                !combatExecutionOwners().Any(owner=>owner.IsAppliedCombatFocus(unit.LastOrder,unit.Target)))return;
            if(Target(unit.Target,out var point,out _)&&Distance(self.Position,point)<=DefaultWeaponRange(unit)&&
                DefaultFireClear(unit,self,unit.Target))return;

            if(unit.Air==null)
            {
                if(self.Moving||navigation.IsPending(unit.Id))CombatStop(unit.Id);
                if(tacticalQueues.TryGetValue(unit.Id,out var queue)&&queue.Active?.Stamp.Sequence==unit.LastOrder.Sequence)
                    queue.Active=null;
            }
            else if(self.Moving)
            {
                self.Goal=self.Position;
                self.Moving=false;
                unit.Air.Short=false;
            }
            InterruptBurst(unit);
            unit.CurrentOrder=null;
            unit.Target=0;
            unit.ExplicitTarget=false;
            ResetDefaultCombat(unit);
        }
        internal string CombatMicroRejection(PlayableAiAction action,AiCombatMicroPhase phase,AiKnowledgeState knowledge,AiProfile ai,AiDifficulty difficulty,AiCombatMicroPolicy micro)
        {
            var view=PlayableAiObservation.From(PlayerSnapshot(0,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,action.Seed,OwnerFor(action.PlayerId)));
            var own=view.Entities.Where(u=>action.EntityIds.Contains(u.Id)&&u.Owner==view.Owner&&u.Health>0&&!u.Held&&!u.Departing&&u.OrderStamp?.Origin!=PlayableOrderOrigin.Human).ToArray();
            if(own.Length!=action.EntityIds.Count)return "micro actor changed";
            bool resume=phase==AiCombatMicroPhase.Resume&&action.Kind==PlayableCommandKind.AttackMove;
            bool lateral = AiCombatMicroPolicy.CerberusManeuver(phase);
            if(action.Kind==PlayableCommandKind.Move||action.Kind==PlayableCommandKind.Follow||resume)
            {
                bool withdrawal=phase==AiCombatMicroPhase.Withdraw||phase==AiCombatMicroPhase.Repair;
                bool shortWithdrawal=phase==AiCombatMicroPhase.Withdraw;
                bool returning=phase==AiCombatMicroPhase.Return&&action.Kind==PlayableCommandKind.Follow;
                var paths=new Dictionary<int,NavPoint[]>();
                // The live core can still be in contact after the enemy switches
                // targets. Follow is local recovery into that verified core.
                string rejection=ArmyMoveRejection(action,withdrawal,out var routeView,paths,resume||returning||lateral,shortWithdrawal,micro,exactReturn:resume,nativeAiProfile:ai,nativeDifficulty:difficulty,exactLateral:lateral);if(rejection!=null)return rejection;
                foreach(var unit in own)
                {
                    var current=routeView.Entities.FirstOrDefault(u=>u.Id==unit.Id&&u.Owner==routeView.Owner&&u.Health>0);
                    if(current==null||!paths.TryGetValue(unit.Id,out var path))return "micro validated path unavailable";
                    if (lateral && !AiCombatMicroPolicy.CerberusMoveStillHelpful(routeView, profile, difficulty,
                        current, action.TargetId, path.Last(), phase))
                        return "Cerberus maneuver no longer clears the danger";
                    if(shortWithdrawal)
                    {
                        if(!micro.RotationWithdrawalSafe(routeView,profile,ai,difficulty,current,path.Last()))return "withdrawal lost compatible cover or enters splash";
                        double length=0;
                        var at=current.Position;
                        foreach(var point in path){length+=Distance(at,point);at=point;}
                        if(length>AiCombatMicroPolicy.RotationLimit(profile,ai,difficulty,current)+profile.Navigation.ArrivalTolerance)
                            return "short withdrawal route exceeds its distance budget";
                    }
                    if(resume||returning)
                    {
                        if(!micro.RotationReturnSafe(routeView,profile,ai,difficulty,current,path.Last()))return "combat return enters artillery splash or loses cover";
                        var anchor=routeView.Entities.FirstOrDefault(e=>e.Id==action.TargetId&&e.Owner==routeView.Owner&&e.Health>0);
                        if(anchor==null||Distance(path.Last(),anchor.Position)>ai.DifficultyValue(difficulty,"micro.supportRadius"))
                            return "combat return endpoint lost its supporting army";
                        var at=current.Position;
                        foreach(var point in path)
                        {
                            if(!AiCombatMicroPolicy.SplashPathSafe(routeView,profile,current,at,point))return "combat return path enters artillery splash";
                            if(!VisibleSegment(Vision(view.Owner),at,point))return "combat return route left current vision";
                            at=point;
                        }
                    }
                    rejection=CombatMicroStaticPath(action,routeView,current,path,withdrawal,knowledge,phase==AiCombatMicroPhase.Repair,ai,difficulty,micro);if(rejection!=null)return rejection;
                }
                return null;
            }
            if(action.Kind==PlayableCommandKind.Stop)return null;
            var enemy=view.Entities.FirstOrDefault(e=>e.Id==action.TargetId&&view.IsHostile(e.Owner)&&e.Health>0&&view.Vision?.IsVisible(e.Position)==true);
            if(enemy==null)return "focus target unavailable";
            foreach(var unit in own)
            {
                if(!AiRosterCatalog.Initial.Targets(unit.Kind,enemy.Kind==PlayableEntityKind.Hawk?"air":"ground")||
                    Math.Sqrt(Math.Pow(unit.Position.X-enemy.Position.X,2)+Math.Pow(unit.Position.Z-enemy.Position.Z,2))>PlayableUnitRules.Range(profile,unit.Kind,unit.Upgraded))return "focus would require pursuit";
                if(unit.Kind==PlayableEntityKind.Hawk&&AiCombatMicroSafety.Towers(view,knowledge).Any(t=>AiCombatMicroSafety.Covers(view,profile,t,unit,unit.Position)))return "known antiair fire blocks air focus";
                if(!units.TryGetValue(unit.Id,out var actor)||!TryActor(unit.Id,out var nav)||!DefaultFireClear(actor,nav,enemy.Id))return "focus has no current firing line";
            }
            return null;
        }
    }
}
