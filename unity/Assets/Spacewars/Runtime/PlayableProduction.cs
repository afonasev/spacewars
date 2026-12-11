using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal readonly struct AiProductionRefill
    {
        internal readonly PlayableEntityKind? Kind;
        internal readonly bool KeepRepeat;
        private AiProductionRefill(PlayableEntityKind? kind,bool keep){Kind=kind;KeepRepeat=keep;}
        internal static AiProductionRefill Wait=>new AiProductionRefill(null,true);
        internal static AiProductionRefill Withdraw=>new AiProductionRefill(null,false);
        internal static AiProductionRefill Once(PlayableEntityKind kind)=>new AiProductionRefill(kind,false);
        internal static AiProductionRefill Series(PlayableEntityKind kind)=>new AiProductionRefill(kind,true);
    }

    internal sealed partial class PlayableDomain
    {
        // Six slots is the canonical structural queue contract (one head plus five waiting).
        internal const int MaximumProductionOrders=6;
        private long nextProductionSequence=1;
        private sealed class ProductionOrder
        { public int TermsRevision;
            public long Id;
            public PlayableEntityKind Kind;
            public int PaidCost,PopulationCost;
            public double Duration,Remaining;
            public bool Active,IsUpgrade;
            public double SpeedMultiplier=1;
            public int SpeedRevision;
        }
        private bool UpgradeCenterReady(PlayableOwner owner)=>buildings.Values.Any(b=>b.Owner==owner&&b.Kind==PlayableBuildingKind.ScientificCenter&&b.Ready&&b.Health>0&&b.Sale==null);
        private bool WorkshopLimitReached(PlayableOwner owner,PlayableEntityKind kind)
        {
            if(!PlayableUnitRules.IsWorkshopUnit(kind))return false;
            int living=units.Values.Count(unit=>unit.Owner==owner&&unit.Health>0&&PlayableUnitRules.IsWorkshopUnit(unit.Kind));
            if(living>=PlayableUnitRules.WorkshopUnitLimit)return true;
            return living+buildings.Values.Where(b=>b.Owner==owner).Sum(b=>
                b.Orders.Count(order=>!order.IsUpgrade&&PlayableUnitRules.IsWorkshopUnit(order.Kind)))>=PlayableUnitRules.WorkshopUnitLimit;
        }

        private bool UnitPrerequisite(PlayableOwner owner,PlayableEntityKind kind)=>PlayableUnitRules.RequiresTierThree(kind)?buildings.Values.Any(b=>b.Owner==owner&&b.Ready&&b.Health>0&&b.Sale==null&&CenterUpgraded(b.Id)):(kind!=PlayableEntityKind.Igla&&kind!=PlayableEntityKind.Shkval&&kind!=PlayableEntityKind.Skat)||UpgradeCenterReady(owner);
        private string ProducerUpgradeBlocked(Building b)
        {
            if(BoostRemaining(b.Id)>0)return BoostBlockedMessage;
            if(!b.Ready||b.Health<=0||b.Sale!=null)return "Нужно готовое собственное здание";
            if(b.ProducerUpgrade!=null)return "Здание уже улучшено";
            if(b.Orders.Any(o=>o.IsUpgrade))return "Улучшение уже в очереди";
            if(!UpgradeCenterReady(b.Owner))return "Нужен готовый собственный Научный центр";
            return b.Orders.Count>=MaximumProductionOrders?"Очередь заполнена":null;
        }
        private PlayableCommandStatus QueueProducerUpgrade(int id,PlayableOwner owner,out string message,bool requireImmediatePayment=false)
        {
            var b=Producer(id,owner);message="Выберите собственную фабрику или ангар";
            if(b==null||b.Kind==PlayableBuildingKind.ExperimentalWorkshop)return PlayableCommandStatus.InvalidEntity;
            // Capacity and prerequisite are admission gates; payment is deferred until head activation.
            if(b.Orders.Count>=MaximumProductionOrders){message="Очередь заполнена";return PlayableCommandStatus.Overflow;}
            message=ProducerUpgradeBlocked(b);if(message!=null)return PlayableCommandStatus.Rejected;
            if(requireImmediatePayment)
            {
                // The AI purchases only an idle upgrade it can settle under
                // its current receipt. Player orders retain normal deferred payment.
                if(b.Orders.Count!=0||b.LaunchPhase!=0||SystemsDisabled(b.Id))
                {message="Производитель занят";return PlayableCommandStatus.Rejected;}
                if(!CanAfford(owner,profile.ProducerUpgradeCost(b.Kind)))
                {message="Недостаточно кредитов";return PlayableCommandStatus.InsufficientCredits;}
            }
            var order=new ProductionOrder{Id=nextProductionSequence++,IsUpgrade=true,Kind=b.Kind==PlayableBuildingKind.Hangar?PlayableEntityKind.Hawk:PlayableEntityKind.Tank};
            b.Orders.Add(order);
            Sound(PlayableSoundKind.ResearchQueued,b.Position,PlayableEntityKind.Tank,owner,true);
            if(requireImmediatePayment)StartProducerUpgrade(b,order);
            message="Улучшение добавлено в очередь";return PlayableCommandStatus.Applied;
        }
        internal const string ProducerExitObstructed="Выход производителя занят";
        internal const string ProducerPopulationExceeded="Превышен лимит армии";
        private string ProductionWaitReason(Building b,ProductionOrder o)
        {
            if(o.Active)
            {
                if(!o.IsUpgrade){
                    var p=ProjectionPopulation(b.Owner);
                    if(p.Living+p.Reserved>p.Capacity)return ProducerPopulationExceeded;
                }
                // The paid order lives through normal gate opening and rollout.
                // Only a currently obstructed ground corridor is reported as blocked.
                if(!o.IsUpgrade&&o.Remaining<=0&&b.Kind==PlayableBuildingKind.Factory&&
                    (b.LaunchPhase==FactoryReleaseRules.Closed||
                     b.LaunchPhase==FactoryReleaseRules.Driving&&!FactoryCorridorFree(b,o.Kind,out _,out _)))return ProducerExitObstructed;
                return null;
            }
            if(b.LaunchPhase!=0)return "Ожидает завершения выпуска";
            if(!o.IsUpgrade)return "Ожидает места в армии или своей очереди";
            if(b.Orders[0]!=o)return "Ожидает своей очереди";
            if(!UpgradeCenterReady(b.Owner))return "Нужен готовый собственный Научный центр";
            return !CanAfford(b.Owner,profile.ProducerUpgradeCost(b.Kind))?"Недостаточно кредитов":"Ожидает старта";
        }
        private void StartProducerUpgrade(Building b,ProductionOrder o)
        {
            int cost=profile.ProducerUpgradeCost(b.Kind);
            if(BoostRemaining(b.Id)>0||!UpgradeCenterReady(b.Owner)||!CanAfford(b.Owner,cost))return;
            o.TermsRevision=profile.Revision;o.PaidCost=cost;o.Duration=ActionDuration(profile.ProducerUpgradeSeconds(b.Kind));o.Remaining=o.Duration;o.Active=true;
            AddCredits(b.Owner,-cost);Fact(b.Owner,MatchFactKind.RefineryUpgradeOrdered,cost,(int)b.Kind);Sound(PlayableSoundKind.UpgradeStarted,b.Position,o.Kind,b.Owner,true);
        }
        private void ActivateUnitOrder(Building b,ProductionOrder o)
        {
            o.SpeedRevision=profile.Revision;o.SpeedMultiplier=b.ProducerUpgrade?.Complete==true?profile.UpgradedProducerSpeedMultiplier:1;
            o.Duration=ActionDuration(PlayableUnitRules.Duration(Terms(o.TermsRevision),o.Kind))/o.SpeedMultiplier;o.Remaining=o.Duration;o.Active=true;
        }
        private PlayableRefineryUpgradeSnapshot ProducerUpgradeSnapshot(Building b)
        {
            if(!b.Ready)return null;
            var order=b.Orders.FirstOrDefault(o=>o.IsUpgrade);var done=b.ProducerUpgrade;
            return new PlayableRefineryUpgradeSnapshot(order?.Active==true,done?.Complete==true,order?.PaidCost??done?.PaidCost??0,
                order?.Active==true?order.Duration-order.Remaining:done?.Elapsed??0,
                order?.Active==true?order.Duration:done?.Duration??ActionDuration(profile.ProducerUpgradeSeconds(b.Kind)),ProducerUpgradeBlocked(b));
        }
        private Building Producer(int id,PlayableOwner owner)
            =>buildings.TryGetValue(id,out var b)&&b.Owner==owner&&PlayableUnitRules.Producer(b.Kind)&&b.Ready&&b.Sale==null&&!SystemsDisabled(b.Id)?b:null;
        private ProductionOrder NewOrder(PlayableEntityKind kind,bool active)
            =>new ProductionOrder{TermsRevision=profile.Revision,Id=nextProductionSequence++,Kind=kind,PaidCost=PlayableUnitRules.Cost(profile,kind),
                PopulationCost=PlayableUnitRules.Population(profile,kind),Duration=ActionDuration(PlayableUnitRules.Duration(profile,kind)),Remaining=ActionDuration(PlayableUnitRules.Duration(profile,kind)),Active=active};
        private PlayableCommandStatus QueueTank(int id,PlayableOwner owner,out string message)=>QueueUnit(id,owner,PlayableEntityKind.Tank,out message);
        private PlayableCommandStatus QueueUnit(int id,PlayableOwner owner,PlayableEntityKind kind,out string message)
        {
            var b=Producer(id,owner);message="Выберите готовое здание: "+(PlayableUnitRules.RequiresTierThree(kind)?"экспериментальный цех.":PlayableUnitRules.Aircraft(kind)?"ангар.":"фабрика.");
            if(b==null||!PlayableUnitRules.Produces(b.Kind,kind))return PlayableCommandStatus.InvalidEntity;
            if(!UnitPrerequisite(owner,kind)){message=PlayableUnitRules.RequiresTierThree(kind)?PlayableUnitRules.WorkshopRequirement:"Нужен готовый собственный Научный центр";return PlayableCommandStatus.Rejected;}
            if(WorkshopLimitReached(owner,kind))
            {
                message=PlayableUnitRules.WorkshopUnitLimitMessage;
                return PlayableCommandStatus.Rejected;
            }
            if (PlayableUnitRules.RequiresTierThree(kind) && AiHeavyOrderRejection(owner, kind) is string rejection)
            {
                message = rejection;
                return PlayableCommandStatus.Rejected;
            }
            if (kind == PlayableEntityKind.Igla && IsAiOwner(owner))
            {
                if (!AiIglaCoverAllowsOrder(owner))
                {
                    message = "AI Igla requires more live ground cover";
                    return PlayableCommandStatus.Rejected;
                }
                if (!units.Values.Any(unit => unit.Health > 0 && Hostile(owner, unit.Owner) &&
                    (unit.Kind is PlayableEntityKind.Tank or PlayableEntityKind.Cerberus) && VisibleTarget(owner, unit.Id)))
                {
                    message = "AI Igla requires observed enemy armor";
                    return PlayableCommandStatus.Rejected;
                }
            }
            if(b.Orders.Count>=MaximumProductionOrders){message="Очередь производства заполнена.";return PlayableCommandStatus.Overflow;}
            if(!CanAfford(owner,PlayableUnitRules.Cost(profile,kind))){message="Недостаточно кредитов для заказа.";return PlayableCommandStatus.InsufficientCredits;}
            var order=NewOrder(kind,false);AddCredits(owner,-order.PaidCost);b.Orders.Add(order);Fact(owner,MatchFactKind.UnitOrdered,order.PaidCost,(int)order.Kind,order.Kind.ToString());
            Sound(PlayableSoundKind.ProductionQueued,b.Position,kind,owner,true);message=kind+" ordered.";return PlayableCommandStatus.Applied;
        }
        private bool IsAiOwner(PlayableOwner owner) => offline != null && offline.Roster[(int)owner].Control == OfflineControl.Ai;

        private bool AiIglaCoverAllowsOrder(PlayableOwner owner)
        {
            var own = units.Values.Where(unit => unit.Owner == owner && unit.Health > 0);
            int cover = own.Where(unit => !Materializing(unit) && TryActor(unit.Id, out var actor) &&
                !actor.Held && unit.LastOrder?.Origin != PlayableOrderOrigin.Human)
                .Sum(unit => AiEconomyAdmission.IglaCover(unit.Kind));
            int committed = own.Count(unit => unit.Kind == PlayableEntityKind.Igla) +
                buildings.Values.Where(building => building.Owner == owner)
                    .Sum(building => building.Orders.Count(order => !order.IsUpgrade && order.Kind == PlayableEntityKind.Igla));
            return AiEconomyAdmission.IglaCoverAllowsOrder(cover, committed);
        }

        private string AiHeavyOrderRejection(PlayableOwner owner, PlayableEntityKind kind)
        {
            if (!IsAiOwner(owner)) return null;
            int committed = 0, supportingPopulation = 0;
            foreach (var unit in units.Values)
            {
                if (unit.Owner != owner || unit.Health <= 0) continue;
                if (unit.Kind == kind) committed++;
                else supportingPopulation += PlayableUnitRules.Population(profile, unit.Kind);
            }
            committed += buildings.Values.Where(building => building.Owner == owner)
                .Sum(building => building.Orders.Count(order => !order.IsUpgrade && order.Kind == kind));
            return AiEconomyAdmission.HeavyOrderRejection(offline.Seed, offline.Roster[(int)owner].Id, kind,
                committed, supportingPopulation);
        }

        private PlayableCommandStatus CancelProduction(int id,long orderId,PlayableOwner owner,out string message)
        {
            var b=Producer(id,owner);message="Order no longer exists.";
            if(b==null)return PlayableCommandStatus.InvalidEntity;
            int index=b.Orders.FindIndex(o=>o.Id==orderId);
            if(index<0)return PlayableCommandStatus.InvalidTarget;
            var order=b.Orders[index];b.Orders.RemoveAt(index);
            if(index==0&&b.Kind==PlayableBuildingKind.ExperimentalWorkshop){b.LaunchPhase=0;b.LaunchTime=0;}
            if(index==0&&b.Kind==PlayableBuildingKind.Factory&&b.LaunchPhase>0){b.LaunchPhase=FactoryReleaseRules.Closing;b.LaunchTime=0;}
            if(index==0&&b.Kind==PlayableBuildingKind.Hangar&&b.LaunchPhase>0&&b.LaunchPhase<4){b.LaunchPhase=5;b.LaunchTime=0;}
            AddCredits(owner,Math.Floor(order.PaidCost*(order.IsUpgrade?1:profile.UnitCancellationRefundRatio)));
            Sound(PlayableSoundKind.ProductionCancelled,b.Position,order.Kind,owner,true);message="Order cancelled.";return PlayableCommandStatus.Applied;
        }
        private PlayableCommandStatus StopRepeat(int id,PlayableOwner owner,PlayableEntityKind kind,out string message)
        {
            var building=Producer(id,owner);
            message="Repeat no longer active.";
            if(building==null||!building.RepeatTank||building.RepeatKind!=kind)return PlayableCommandStatus.InvalidTarget;
            building.RepeatTank=false;
            message="Repeat stopped.";
            return PlayableCommandStatus.Applied;
        }
        private PlayableCommandStatus ToggleRepeat(int id,PlayableOwner owner,out string message,PlayableEntityKind kind=PlayableEntityKind.Tank)
        {
            var b=Producer(id,owner);message="Выберите готовое здание: "+(PlayableUnitRules.RequiresTierThree(kind)?"экспериментальный цех.":PlayableUnitRules.Aircraft(kind)?"ангар.":"фабрика.");
            if(b==null||!PlayableUnitRules.Produces(b.Kind,kind))return PlayableCommandStatus.InvalidEntity;
            if(b.RepeatTank&&b.RepeatKind==kind)b.RepeatTank=false;
            else
            {
                if(!UnitPrerequisite(owner,kind)){message=PlayableUnitRules.RequiresTierThree(kind)?PlayableUnitRules.WorkshopRequirement:"Нужен готовый собственный Научный центр";return PlayableCommandStatus.Rejected;}
                if(kind==PlayableEntityKind.Igla&&IsAiOwner(owner))
                {message="AI Igla orders require individual admission";return PlayableCommandStatus.Rejected;}
                // Repeat is an unpaid tail intent; existing paid work keeps its order and progress.
                b.RepeatTank=true;b.RepeatKind=kind;
            }
            message="Repeat updated.";return PlayableCommandStatus.Applied;
        }
        private PlayablePopulationSnapshot Population(PlayableOwner owner)
        {
            int living=0,reserved=ReinforcementPopulation(owner);
            foreach(var u in units.Values)if(u.Owner==owner&&u.Health>0)living+=PlayableUnitRules.Population(profile,u.Kind);
            foreach(var b in buildings.Values)if(b.Owner==owner)foreach(var o in b.Orders)if(o.Active&&!o.IsUpgrade)reserved+=PlayableUnitRules.Population(profile,o.Kind);
            return new PlayablePopulationSnapshot(living,reserved,profile.ArmyCapacity);
        }
        private PlayableProductionOrderSnapshot[] ProductionSnapshot(Building b)
            =>b.Orders.Select(o=>new PlayableProductionOrderSnapshot(o.Id,o.Kind,o.PaidCost,o.PopulationCost,o.Duration,o.Remaining,o.Active,o.IsUpgrade,ProductionWaitReason(b,o))).ToArray();
        private Func<PlayableOwner,int,PlayableEntityKind,AiProductionRefill> aiProductionRepeat;
        private Func<PlayableOwner,int,PlayableEntityKind?> aiIdleCycle;
        internal void ConfigureAiIdleCycle(Func<PlayableOwner,int,PlayableEntityKind?> service)=>aiIdleCycle=service;
        internal bool AiProducerCanStillUpgrade(int id,string ownerId)=>Producer(id,OwnerFor(ownerId)) is Building b&&b.ProducerUpgrade?.Complete!=true;
        internal void ConfigureAiProductionRepeat(Func<PlayableOwner,int,PlayableEntityKind,AiProductionRefill> admission)=>aiProductionRepeat=admission;
        internal void SetAiProductionRepeat(int producerId,string ownerId,PlayableEntityKind kind,bool parallel)
        {
            var owner=OwnerFor(ownerId);
            var producer=Producer(producerId,owner);
            if(producer==null||aiProductionRepeat==null)return;
            if(!parallel)
                foreach(var building in buildings.Values)
                    if(building.Owner==owner&&building.RepeatTank&&building!=producer)building.RepeatTank=false;
            producer.RepeatTank=true;
            producer.RepeatKind=kind;
        }
        private void AdvanceProduction(double dt)
        {
            var factories=buildings.Values.Where(b=>PlayableUnitRules.Producer(b.Kind)&&b.Ready&&b.Sale==null&&!SystemsDisabled(b.Id)&&!eliminated.Contains(b.Owner)).OrderBy(b=>b.Id).ToArray();
            var overflow=new HashSet<PlayableOwner>();
            foreach(PlayableOwner owner in Owners)
            {
                var population=Population(owner);int usage=population.Living+population.Reserved;if(usage>profile.ArmyCapacity)overflow.Add(owner);
                foreach(var b in factories.Where(b=>b.Owner==owner&&b.Orders.Count>0&&!b.Orders[0].Active&&b.LaunchPhase==0).OrderBy(b=>b.Orders[0].Id).ThenBy(b=>b.Id))
                {
                    var order=b.Orders[0];
                    if(order.IsUpgrade){StartProducerUpgrade(b,order);continue;}
                    if(usage+PlayableUnitRules.Population(profile,order.Kind)>profile.ArmyCapacity)continue;
                    ActivateUnitOrder(b,order);Sound(PlayableSoundKind.ProductionStarted,b.Position,order.Kind,owner,true);usage+=PlayableUnitRules.Population(profile,order.Kind);
                }
                foreach(var b in factories)
                {
                    if(b.Owner!=owner||b.Orders.Count!=0||b.LaunchPhase!=0||usage>=profile.ArmyCapacity)continue;
                    var refill=b.RepeatTank?(aiProductionRepeat?.Invoke(owner,b.Id,b.RepeatKind)??AiProductionRefill.Series(b.RepeatKind)):AiProductionRefill.Withdraw;
                    if(!refill.Kind.HasValue&&aiIdleCycle!=null&&IsAiOwner(owner)&&
                        aiIdleCycle(owner,b.Id) is PlayableEntityKind chosen)
                        refill=b.RepeatTank&&refill.KeepRepeat?AiProductionRefill.Series(chosen):AiProductionRefill.Once(chosen);
                    if(!refill.Kind.HasValue){b.RepeatTank=refill.KeepRepeat;continue;}
                    var kind=refill.Kind.Value;
                    if(!PlayableUnitRules.Produces(b.Kind,kind))continue;
                    if(usage+PlayableUnitRules.Population(profile,kind)>profile.ArmyCapacity||!CanAfford(owner,PlayableUnitRules.Cost(profile,kind))||!UnitPrerequisite(owner,kind))continue;
                    if(WorkshopLimitReached(owner,kind))continue;
                    if(PlayableUnitRules.RequiresTierThree(kind)&&AiHeavyOrderRejection(owner,kind)!=null)continue;
                    b.RepeatKind=kind;
                    b.RepeatTank=refill.KeepRepeat;
                    var order=NewOrder(kind,false);ActivateUnitOrder(b,order);AddCredits(owner,-order.PaidCost);b.Orders.Add(order);Fact(owner,MatchFactKind.UnitOrdered,order.PaidCost,(int)order.Kind,order.Kind.ToString());usage+=PlayableUnitRules.Population(profile,order.Kind);
                    Sound(PlayableSoundKind.ProductionQueued,b.Position,order.Kind,owner,true);
                    Sound(PlayableSoundKind.ProductionStarted,b.Position,order.Kind,owner,true);
                }
            }
            foreach(var id in soundProductionLimits.Keys.Where(id=>!buildings.ContainsKey(id)).ToArray())soundProductionLimits.Remove(id);
            foreach(var b in factories)
            {
                ObserveProductionLimit(b,dt,overflow.Contains(b.Owner));
                // Capture can exceed the cap after an order has already paid/reserved space.
                // Preserve that work, but do not produce another unit until capacity returns.
                if(overflow.Contains(b.Owner)&&b.Orders.Count>0&&b.Orders[0].Active&&!b.Orders[0].IsUpgrade)continue;
                if(b.Kind==PlayableBuildingKind.Factory&&b.LaunchPhase!=0){AdvanceFactoryRelease(b,dt);continue;}
                if(b.Kind==PlayableBuildingKind.Hangar&&b.LaunchPhase!=0){AdvanceHangar(b,dt);continue;}
                if(b.Orders.Count==0||!b.Orders[0].Active)continue;
                var order=b.Orders[0];order.Remaining=Math.Max(0,order.Remaining-BoostedWork(b.Id,dt));
                if(order.Remaining>1e-9)continue;
                order.Remaining=0;
                if(order.IsUpgrade)
                {
                    b.ProducerUpgrade=new RefineryUpgrade{TermsRevision=order.TermsRevision,PaidCost=order.PaidCost,Duration=order.Duration,Elapsed=order.Duration,Complete=true};
                    b.Orders.RemoveAt(0);Fact(b.Owner,MatchFactKind.RefineryUpgradeCompleted,order.PaidCost,(int)b.Kind,"Ускорение производства");Sound(PlayableSoundKind.UpgradeComplete,b.Position,order.Kind,b.Owner,true);continue;
                }
                if(b.Kind==PlayableBuildingKind.Hangar){AdvanceHangar(b,dt);continue;}
                if(b.Kind==PlayableBuildingKind.Factory){AdvanceFactoryRelease(b,dt);continue;}
                if(b.Kind==PlayableBuildingKind.ExperimentalWorkshop)
                {
                    AdvanceWorkshop(b,order,dt);
                    continue;
                }
                if(!TryFactoryExit(b,order.Kind,out var spawn))continue;
                // Owner-thread transaction: there is no published gap between reserve and living population.
                if(!TrySpawnProduced(spawn,b.HasRally?(NavPoint?)b.Rally:null,b.Owner,order.Kind,RallySurface(b)))continue;
                Sound(PlayableSoundKind.ProductionComplete,b.Position,order.Kind,b.Owner,true,notificationPoint:spawn);b.Orders.RemoveAt(0);
            }
        }
        private void AdvanceWorkshop(Building building,ProductionOrder order,double dt)
        {
            bool aircraft=PlayableUnitRules.Aircraft(order.Kind);
            NavPoint spawn=building.Position;
            if(aircraft ? !ReserveAirExit(building) : !TryFactoryExit(building,order.Kind,out spawn))return;
            building.LaunchPhase=1;
            building.LaunchTime=Math.Min(PlayableUnitRules.WorkshopReleaseSeconds,building.LaunchTime+dt);
            if(building.LaunchTime<PlayableUnitRules.WorkshopReleaseSeconds)return;

            if(aircraft)
            {
                var rally=AirRallyDestination(building);
                if(!rally.HasValue)return;
                int id=SpawnUnit(spawn,building.Owner,order.Kind);
                var unit=units[id];
                unit.Air.Actor.Heading=building.Heading;
                unit.Air.Height=AirSurface(building.Position)+1.75;
                unit.Air.PreviousHeight=unit.Air.Height;
                CompleteProducedAt(id,rally,building.Owner,order.Kind,null);
            }
            else if(!TrySpawnProduced(spawn,building.HasRally?(NavPoint?)building.Rally:null,
                building.Owner,order.Kind,RallySurface(building)))return;

            Sound(PlayableSoundKind.ProductionComplete,building.Position,order.Kind,building.Owner,true,notificationPoint:spawn);
            building.Orders.RemoveAt(0);
            building.LaunchPhase=0;
            building.LaunchTime=0;
        }

        // Give automatic clearance time to turn and move before issuing a warning.
        private const double FactoryExitWarningWaitSeconds=2;
        private struct ProductionLimitObservation
        {
            public string Reason;
            public long OrderId;
            public double BestObstruction,StalledSeconds;
            public bool Warned;
        }
        private readonly Dictionary<int,ProductionLimitObservation> soundProductionLimits=new Dictionary<int,ProductionLimitObservation>();
        private void ObserveProductionLimit(Building b,double dt,bool overCapacity)
        {
            soundProductionLimits.TryGetValue(b.Id,out var previous);
            var order=b.Orders.Count>0?b.Orders[0]:null;
            var current=new ProductionLimitObservation{Reason=""};
            if(order!=null&&order.IsUpgrade)return;
            if(order!=null&&!order.Active&&b.LaunchPhase==0)current.Reason="capacity";
            else if(b.RepeatTank&&order==null)
                current.Reason=Population(b.Owner).Living+Population(b.Owner).Reserved+PlayableUnitRules.Population(profile,b.RepeatKind)>profile.ArmyCapacity?"capacity":!CanAfford(b.Owner,PlayableUnitRules.Cost(profile,b.RepeatKind))?"credits":"";
            else if(order!=null&&order.Remaining<=1e-9)
            {
                if(b.Kind!=PlayableBuildingKind.Factory)
                {
                    if(!TryFactoryExit(b,order.Kind,out _))current.Reason="exit";
                }
                else if(order.Active&&!overCapacity&&
                    (b.LaunchPhase==FactoryReleaseRules.Closed||b.LaunchPhase==FactoryReleaseRules.Driving)&&
                    !FactoryCorridorFree(b,order.Kind,out _,out _,out double obstruction,measureObstruction:true))
                {
                    current.Reason="exit";
                    current.OrderId=order.Id;
                    current.BestObstruction=obstruction;
                    if(previous.Reason==current.Reason&&previous.OrderId==current.OrderId)
                    {
                        current.Warned=previous.Warned;
                        // Progress must improve on the best clearance in this wait. Moving
                        // back and forth in the corridor cannot keep silencing the warning.
                        if(obstruction>=previous.BestObstruction-1e-6)
                        {
                            current.BestObstruction=previous.BestObstruction;
                            current.StalledSeconds=previous.StalledSeconds+dt;
                        }
                    }
                    if(!current.Warned&&current.StalledSeconds+1e-9>=FactoryExitWarningWaitSeconds)
                    {
                        current.Warned=true;
                        SignalProductionLimit(b,current.Reason);
                    }
                    soundProductionLimits[b.Id]=current;
                    return;
                }
            }
            if(current.Reason.Length>0&&previous.Reason!=current.Reason)
                SignalProductionLimit(b,current.Reason);
            soundProductionLimits[b.Id]=current;
        }

        private void SignalProductionLimit(Building b,string reason)
        {
            Sound(PlayableSoundKind.ProductionLimited,b.Position,b.RepeatKind,b.Owner,true);
            MatchEvent(reason=="capacity"?MatchEventKind.ProductionCapacity:reason=="credits"?MatchEventKind.ProductionCredits:MatchEventKind.ProductionExit,b.Owner,b.Position);
        }

        private NavPoint[] FactoryExitCandidates(Building b,PlayableEntityKind kind)
            // The accepted native TerritorySlot projects its authored outward anchor
            // through the existing profile distance; map/slot geometry is unchanged.
            =>FactoryProductionAnchors.Candidates(b.Position,BuildingRadius(b.Kind),PlayableUnitRules.Radius(profile,kind),new[]{FactoryExit(b)});
        private bool TryFactoryExit(Building b,PlayableEntityKind kind,out NavPoint spawn)
        {
            if(b.Kind==PlayableBuildingKind.Factory)return FactoryCorridorFree(b,kind,out spawn,out _);
            double radius=PlayableUnitRules.Radius(profile,kind);
            foreach(var candidate in FactoryExitCandidates(b,kind))
            {
                // Always current owner-thread geometry (including solid buildings) and
                // crowd footprints. No stale availability cache or blocking-unit mutation.
                // Native wreck authority is absent and remains a separate parity gap.
                if(!navigation.Crowd.CanPlace(candidate,radius))continue;
                spawn=candidate;return true;
            }
            spawn=default;return false;
        }
    }
}
