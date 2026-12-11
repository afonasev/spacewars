using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Input;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Presentation
{
    public sealed class OfflinePadAction
    {
        public OfflinePadSector Sector;public string Label,Detail;public OfflinePadActionCommand Command,HoldCommand;
        public RadialActionPresentation Presentation;
        public PlayableBuildingKind? ConstructionPreview;
        public UnityEngine.Color? PlayerColor;
        public string PlayerIncome;
        public string[] BlockedReasons=Array.Empty<string>();
        public NavPoint? Point;public PlayableEntityKind? ProductionUnit;public bool MissingPrerequisite;public bool Repeat;public double? Progress;public double? Price;
        public string PriceText => Price.HasValue
            ? (Sector.Id.EndsWith(":repair", StringComparison.Ordinal) ? RepairCredits(Price.Value) : Price.Value.ToString("0"))
            : "";
        internal static string RepairCredits(double credits) =>
            credits > 0 && credits < .01 ? "<" + .01.ToString("0.00") : credits.ToString("0.##");

        public OfflinePadAction(string id,string label,bool enabled,string detail="",string hold=null){Sector=new OfflinePadSector(id,enabled,hold);Label=label;Detail=detail;}
    }
    public sealed class OfflinePadActionCommand
    {
        public PlayableCommandKind Kind;public int[] Entities=Array.Empty<int>();public NavPoint Point;
        public int Site,Slot,Parent,Target;public PlayableBuildingKind Building=PlayableBuildingKind.Factory;
        public long ProductionOrderId;
        public PlayableEntityKind Unit=PlayableEntityKind.Tank;public PlayableResearchKind Research;
        public PlayableCommandSubmitResult Submit(OfflineLocalSession session,string seat)=>session.Submit(seat,Kind,Entities,Point,Target,Site,Slot,Parent,Building,Unit,Research,productionOrderId:ProductionOrderId);
    }
    public sealed class OfflinePadBuildingX
    {
        public int BuildingId;
        public OfflinePadActionCommand Tap, Hold;
        public string RepeatSector, Hint;
        public bool CanEnableRepeat;
    }
    // SOURCE gamepadViewContext descriptors derived exclusively from the current
    // owner projection. Presentation never enumerates authority/private opponents.
    public static class OfflinePadWorldActions
    {
        // A captured center pad has one construction choice: keep it focused at rest.
        // Disabled choices remain focused for their reason, while gestures still reject them.
        public static int? RingSector(OfflinePadAction[] actions,double x,double y,double deadzone)
        {
            if(actions.Length==1&&(actions[0].Sector.Id.StartsWith("build:",StringComparison.Ordinal)||actions[0].Command?.Kind==PlayableCommandKind.TransferRelay))return 0;
            return OfflinePadGestures.RingSector(x,y,actions.Length,deadzone);
        }
        // Presentation order only; authority, prerequisites and research identifiers stay unchanged.
        public static int ResearchMenuOrder(PlayableResearchKind kind)=>kind switch {
            PlayableResearchKind.TankChassis or PlayableResearchKind.TankHull=>0,
            PlayableResearchKind.ExplorerAssaultGuns or PlayableResearchKind.ExplorerRocketLauncher=>1,
            PlayableResearchKind.ShkvalGuidance=>2,
            PlayableResearchKind.HawkSalvoSystems or PlayableResearchKind.HawkWarheads=>3,
            PlayableResearchKind.IglaPiercing=>4,
            PlayableResearchKind.ScientificCenterUpgrade=>5,
            _=>PlayableResearchRules.Weapon(kind)?6:PlayableResearchRules.Defense(kind)?7:8
        };
        internal static bool ResearchVisibleAtCenter(PlayableProfile profile,PlayableResearchKind kind,
            bool centerUpgraded,IEnumerable<PlayableResearchOrderSnapshot> orders)
        {
            if(!PlayableResearchRules.AvailableIn(profile,kind)||
                PlayableResearchRules.NeedsUpgradedCenter(kind,profile)&&!centerUpgraded||
                !PlayableResearchRules.Prerequisite(kind,orders))
                return false;

            // The Hawk's specialization is revealed after its first upgrade in the player menu.
            return kind!=PlayableResearchKind.HawkWarheads||
                orders.Any(order=>order.Kind==PlayableResearchKind.HawkSalvoSystems&&order.Complete);
        }
        public static bool TierThreeAvailable(PlayableSnapshot view)=>view.Buildings.Any(b=>b.Owner==view.Owner&&b.ScientificCenterUpgraded&&b.Phase==ConstructionPhase.Ready&&b.Health>0&&b.PrivateState?.Lifecycle?.Selling!=true);
        public static bool ShkvalAvailable(PlayableSnapshot view)=>view.Buildings.Any(b=>b.Owner==view.Owner&&b.Kind==PlayableBuildingKind.ScientificCenter&&b.Phase==ConstructionPhase.Ready&&b.Health>0&&b.PrivateState?.Lifecycle?.Selling!=true);
        internal const string VeprName="Вепрь";
        public static string Name(PlayableEntityKind kind)=>kind==PlayableEntityKind.Breacher?"Проломщик":kind==PlayableEntityKind.Leviathan?"Левиафан":kind==PlayableEntityKind.Igla?"Игла":kind==PlayableEntityKind.Cerberus?"Цербер":kind==PlayableEntityKind.Skat?"Скат":kind==PlayableEntityKind.Hawk?"Ястреб":kind==PlayableEntityKind.Explorer?"Исследователь":kind==PlayableEntityKind.Shkval?"Шквал":VeprName;
        public static string Name(PlayableBuildingKind kind)=>kind==PlayableBuildingKind.ExperimentalWorkshop?"Экспериментальный цех":kind==PlayableBuildingKind.GaussTower?"Панцирь":kind==PlayableBuildingKind.RepairTower?"Ремонтная вышка":kind==PlayableBuildingKind.SentryTurret?"Пулемётная турель":kind==PlayableBuildingKind.Hangar?"Ангар":kind==PlayableBuildingKind.Headquarters?"Штаб":kind==PlayableBuildingKind.Outpost?"Форпост":kind==PlayableBuildingKind.RelayTower?"Вышка связи":kind==PlayableBuildingKind.Mine?"Шахта":kind==PlayableBuildingKind.Factory?"Фабрика":kind==PlayableBuildingKind.Refinery?"Завод переработки":"Научный центр";
        private static OfflinePadActionCommand Command(PlayableCommandKind kind,int building,PlayableEntityKind unit=PlayableEntityKind.Tank,PlayableResearchKind research=PlayableResearchKind.TankChassis)=>new OfflinePadActionCommand{Kind=kind,Entities=new[]{building},Unit=unit,Research=research};
        public static OfflinePadBuildingX BuildingX(PlayableSnapshot view, int buildingId, string mode,
            OfflinePadAction[] actions, OfflinePadAction focused)
        {
            var building = view?.Buildings.FirstOrDefault(b => b.Id == buildingId && b.Owner == view.Owner);
            if (building == null || building.SystemsDisabled ||
                building.PrivateState?.Lifecycle?.Selling == true)
                return null;

            if (building.Phase != ConstructionPhase.Ready)
            {
                if (mode != "world" && mode != "buildingWheel") return null;
                return new OfflinePadBuildingX
                {
                    BuildingId = buildingId,
                    Tap = Command(PlayableCommandKind.CancelBuilding, buildingId),
                    Hint = "X — отменить стройку"
                };
            }
            if (mode != "buildingWheel" || actions.Length == 0 || building.Health <= 0) return null;

            var result = new OfflinePadBuildingX { BuildingId = buildingId };
            var state = building.PrivateState;
            if (state == null) return result;
            if (PlayableUnitRules.Producer(building.Kind))
            {
                var order = state.Orders.LastOrDefault(o => focused == null ||
                    (focused.ProductionUnit.HasValue && !o.IsUpgrade && o.Kind == focused.ProductionUnit.Value));
                if (order != null)
                {
                    result.Tap = Command(PlayableCommandKind.CancelProductionOrder, buildingId);
                    result.Tap.ProductionOrderId = order.Id;
                }
                if (state.Repeat)
                {
                    result.Hold = Command(PlayableCommandKind.StopRepeatProduction, buildingId, state.RepeatKind);
                    result.RepeatSector = actions.FirstOrDefault(a => a.Repeat)?.Sector.Id;
                    result.Hint = "Удерживать X — выключить ∞";
                }
                else if (focused?.HoldCommand?.Kind == PlayableCommandKind.ToggleRepeatProduction)
                {
                    result.CanEnableRepeat = true;
                    result.Hint = "Удерживать A — включить ∞";
                }
            }
            else if (focused == null && building.Kind == PlayableBuildingKind.ScientificCenter)
            {
                var order = state.Research.LastOrDefault(o => !o.Complete && o.CenterId == buildingId);
                if (order != null)
                {
                    result.Tap = Command(PlayableCommandKind.CancelResearch, buildingId);
                    result.Tap.ProductionOrderId = order.Id;
                }
            }
            else if (focused == null && building.Kind == PlayableBuildingKind.Refinery && state.Upgrade?.Active == true)
                result.Tap = Command(PlayableCommandKind.CancelRefineryUpgrade, buildingId);

            if (result.Tap != null)
                result.Hint = result.Hint == null ? "X — снять последний заказ" : "X — снять последний заказ\n" + result.Hint;
            return result;
        }

        public static OfflinePadAction[] Building(PlayableSnapshot view,PlayableProfile profile,int id,bool includeRally=true,bool freeEconomy=false)
        {
            if(view.Buildings.Any(b=>b.Id==id&&b.SystemsDisabled))return Array.Empty<OfflinePadAction>();
            var b=view.Buildings.FirstOrDefault(x=>x.Id==id&&x.Owner==view.Owner);var actions=new List<OfflinePadAction>();
            if(b==null||b.Phase!=ConstructionPhase.Ready||b.PrivateState==null)return actions.ToArray();var state=b.PrivateState;var lifecycle=state.Lifecycle;
            // Only actions admitted by the current owner projection are offered.
            if(lifecycle?.Selling!=true){
                if(PlayableUnitRules.Producer(b.Kind)){
                    bool workshopFull=b.Kind==PlayableBuildingKind.ExperimentalWorkshop&&
                        PlayableUnitRules.WorkshopSlotsUsed(view.Entities,view.Buildings,view.Owner)>=PlayableUnitRules.WorkshopUnitLimit;
                    int MenuOrder(PlayableEntityKind unit)=>unit==PlayableEntityKind.Explorer?profile.ExplorerProductionMenuOrder:unit==PlayableEntityKind.Shkval?profile.ShkvalProductionMenuOrder:profile.TankProductionMenuOrder;
                    foreach(var unit in new[]{PlayableEntityKind.Explorer,PlayableEntityKind.Tank,PlayableEntityKind.Shkval,PlayableEntityKind.Igla,PlayableEntityKind.Hawk,PlayableEntityKind.Skat,PlayableEntityKind.Cerberus,PlayableEntityKind.Leviathan}.Where(unit=>PlayableUnitRules.Produces(b.Kind,unit)).OrderBy(RadialActionPresentation.UnitDisplaysLast).ThenBy(MenuOrder)){
                        double cost=PlayableUnitRules.Cost(profile,unit);
                        bool tierThree=PlayableUnitRules.RequiresTierThree(unit);
                        bool prerequisite=tierThree?TierThreeAvailable(view):
                            unit is not (PlayableEntityKind.Igla or PlayableEntityKind.Shkval or PlayableEntityKind.Skat)||ShkvalAvailable(view);
                        var reasons=new List<string>();
                        if(!prerequisite)reasons.Add(tierThree?PlayableUnitRules.WorkshopRequirement:"Нужен готовый собственный научный центр");
                        if(!freeEconomy&&view.ExactCredits<cost)reasons.Add(MissingCredits(cost-view.ExactCredits)+" для разового заказа");
                        if(workshopFull)reasons.Add(PlayableUnitRules.WorkshopUnitLimitMessage);
                        if(state.Orders.Count>=6)reasons.Add("Очередь производства заполнена");
                        bool repeating=state.Repeat&&state.RepeatKind==unit;
                        string unitDetail=PlayableMenuDescriptions.Unit(profile,unit,view.OwnerResearch,freeEconomy:freeEconomy,healthMultiplier:view.OwnerHealthMultiplier);
                        if(reasons.Count>0)unitDetail+="\n"+string.Join("\n",reasons);
                        if(!prerequisite&&tierThree&&state.Orders.Any(o=>!o.IsUpgrade))
                            unitDetail+="\nОплаченные заказы будут завершены";
                        var action=new OfflinePadAction(id+":"+unit.ToString().ToLowerInvariant(),"Произвести: "+Name(unit),prerequisite||repeating,unitDetail,"repeat")
                        {
                            MissingPrerequisite=!prerequisite, ProductionUnit=unit, Price=freeEconomy?null:(double?)cost, Repeat=repeating,
                            Command=reasons.Count==0?Command(PlayableUnitRules.ProductionCommand(unit),id,unit):null,
                            HoldCommand=prerequisite||repeating?Command(PlayableCommandKind.ToggleRepeatProduction,id,unit):null
                        };
                        if(repeating)action.Label+=" ∞";
                        var active=state.Orders.FirstOrDefault(o=>!o.IsUpgrade&&o.Kind==unit&&o.Active);if(active!=null)action.Progress=active.Progress;
                        if(state.Orders.Count>0&&!action.Repeat&&!workshopFull)action.Detail+="\nПовтор сохраняет порядок общей очереди";
                        if(action.Repeat&&!action.Progress.HasValue&&!workshopFull)action.Detail+=freeEconomy?" · ∞: ожидание лимита или выпуска":" · ∞: ожидание ресурсов или лимита";actions.Add(action);
                    }
                }
                if(b.Kind==PlayableBuildingKind.Factory||b.Kind==PlayableBuildingKind.Hangar)
                {
                    if(!state.Orders.Any(o=>o.IsUpgrade)){
                    string reason=state.Upgrade?.BlockedReason;
                    bool enabled=reason==null;
                    string upgradeDetail="Скорость производства ×"+profile.UpgradedProducerSpeedMultiplier.ToString("0.##")+" · "+(freeEconomy?profile.ProvingGroundActionSeconds:profile.ProducerUpgradeSeconds(b.Kind))+" с\n"+(freeEconomy? "Бесплатно":"Оплата при старте: "+profile.ProducerUpgradeCost(b.Kind)+" кредитов")+"\n"+(reason??"Научный центр готов");
                    actions.Add(new OfflinePadAction(id+":producer-upgrade",state.Upgrade?.Complete==true?"Здание улучшено":"Улучшить здание",enabled,upgradeDetail){MissingPrerequisite=!enabled && state.Upgrade?.Complete!=true && !ShkvalAvailable(view),Price=freeEconomy?null:(double?)profile.ProducerUpgradeCost(b.Kind),Command=enabled?Command(PlayableCommandKind.UpgradeProducer,id):null});
                    }
                }
                if(b.Kind==PlayableBuildingKind.ScientificCenter){
                    foreach(var kind in System.Enum.GetValues(typeof(PlayableResearchKind)).Cast<PlayableResearchKind>().OrderBy(ResearchMenuOrder)){
                        // selectedWorldActions excludes a researched/queued action
                        // whose upgradeCommand is absent; do not retain a fake sector.
                        if(!ResearchVisibleAtCenter(profile,kind,b.ScientificCenterUpgraded,view.OwnerResearch)||
                            view.OwnerResearch.Any(o=>o.Kind==kind&&(!PlayableResearchRules.Local(kind)||o.CenterId==id)))
                            continue;
                        var availability=view.ResearchAvailability.FirstOrDefault(a=>a.Kind==kind);if(availability==null)continue;
                        bool enabled=availability.Available&&(freeEconomy||view.ExactCredits>=availability.Cost);
                        string suffix=kind==PlayableResearchKind.TankChassis?"tank-chassis":kind==PlayableResearchKind.ExplorerAssaultGuns?"explorer-assault-guns":kind==PlayableResearchKind.ShkvalGuidance?"shkval-guidance":kind.ToString(),label=PlayableResearchRules.Name(kind);
                        actions.Add(new OfflinePadAction(id+":"+suffix,label,enabled,label+(freeEconomy?" · бесплатно":" · "+availability.Cost+" кредитов")+" · "+(freeEconomy?profile.ProvingGroundActionSeconds:PlayableResearchRules.Duration(profile,kind))+" с · "+PlayableMenuDescriptions.ResearchDetail(profile,kind,view.OwnerResearch,view.OwnerHealthMultiplier)+"\n"+(enabled?"Готово к запуску":availability.BlockedReason??(freeEconomy?"Исследование недоступно":"Недостаточно кредитов"))){Price=freeEconomy?null:(double?)availability.Cost,Command=enabled?Command(PlayableCommandKind.QueueResearch,id,research:kind):null});
                    }
                }
                if(b.Kind==PlayableBuildingKind.Refinery&&state.Upgrade?.Active!=true&&state.Upgrade?.Complete!=true&&!b.RefineryUpgraded){
                    bool science=PlayableResearchRules.UpgradedCenterReady(view.Buildings,view.Owner),enabled=science&&(freeEconomy||view.ExactCredits>=profile.RefineryUpgradeCost);
                    actions.Add(new OfflinePadAction(id+":upgrade","Улучшить завод",enabled,(freeEconomy?"Улучшение завода · бесплатно · "+profile.ProvingGroundActionSeconds+" с\n":"Увеличивает доход завода переработки.\n"+PlayableResearchRules.RefineryDescription(profile)+"\nСтоимость улучшения: "+profile.RefineryUpgradeCost+" кредитов · "+profile.RefineryUpgradeSeconds+" с\n")+(!science?"Требуется готовый собственный улучшенный научный центр":enabled?"Готово к запуску":"Недостаточно кредитов")){MissingPrerequisite=!science,Price=freeEconomy?null:(double?)profile.RefineryUpgradeCost,Command=enabled?Command(PlayableCommandKind.UpgradeRefinery,id):null});
                }
                bool repairing=lifecycle?.Repairing==true;bool repair=repairing||lifecycle!=null&&string.IsNullOrEmpty(lifecycle.RepairBlockedReason)&&b.Health<TerritoryRules.MaximumHealth(profile,b);
                actions.Add(new OfflinePadAction(id+":repair",repairing?"Отменить ремонт":"Ремонт",repair,
                    repairing?(lifecycle.WaitingForCredits?"Ожидает кредитов":"Ремонт выполняется"):
                    lifecycle?.RepairBlockedReason??(repair?"Восстановить прочность здания":"Здание полностью исправно"))
                {
                    Price=!repairing&&!freeEconomy&&lifecycle?.RepairAllocation>0 ? lifecycle.RepairAllocation : (double?)null,
                    Command=repair?Command(repairing?PlayableCommandKind.CancelBuildingRepair:PlayableCommandKind.StartBuildingRepair,id):null
                });
                bool sale=lifecycle!=null&&string.IsNullOrEmpty(lifecycle.SaleBlockedReason);
                string detail=sale?"Продать здание":"Продажа запрещена: здание находится в бою";if(TerritoryRules.Center(b.Kind))detail+=" · Продажа удалит все зависимые здания";if(lifecycle?.LastCenter==true)detail+=" · Последний центр: поражение игрока";
                actions.Add(new OfflinePadAction(id+":sale","Продать здание",sale,detail,"sell"){Price=freeEconomy?null:lifecycle?.Refund,HoldCommand=sale?Command(PlayableCommandKind.SellBuilding,id):null});
            }
            if(includeRally&&lifecycle?.Selling!=true&&PlayableMenuDescriptions.RallyProducer(b.Kind))actions.Add(new OfflinePadAction("rally","Точка сбора",true,"Tab/Select — карта · B — отменить"));
            return RadialActionPresentation.Decorate(actions.ToArray(),view,profile,b,freeEconomy);
        }
        public static OfflinePadAction[] RelayTransfer(PlayableSnapshot view,int siteId,
            Func<int,string> name,Func<PlayableOwner,UnityEngine.Color> paint)
        {
            var site=view.Sites.FirstOrDefault(s=>s.Site.Id==siteId);
            if(site==null||site.Site.Kind!=PlayableBuildingKind.RelayTower||site.Owner!=view.Owner||
                site.Progress<1||site.Contested||view.RelayTransferRecipients==0)
                return Array.Empty<OfflinePadAction>();

            var actions=new List<OfflinePadAction>();
            for(int index=0;index<view.Participants.Count;index++)
            {
                if((view.RelayTransferRecipients&(1<<index))==0)continue;
                var recipient=(PlayableOwner)index;
                var title=name(index);
                var income=view.RelayRecipientIncome.TryGetValue(recipient,out var rate)?rate.ToString("0.#")+"/с":null;
                const string detail="Союзник получит контроль над вышкой и весь её дальнейший доход.";
                actions.Add(new OfflinePadAction("relay-transfer:"+index,title,true,detail)
                {
                    PlayerColor=paint(recipient),
                    PlayerIncome=income,
                    Presentation=new RadialActionPresentation{Title=title,Description=detail,
                        Stats=income==null?Array.Empty<string>():new[]{"Текущий доход: "+income}},
                    Command=new OfflinePadActionCommand{Kind=PlayableCommandKind.TransferRelay,Site=siteId,Target=index}
                });
            }
            return actions.ToArray();
        }

        private static string MissingCredits(double deficit)
        {
            double missing=Math.Ceiling(deficit);
            double last=missing%10,lastTwo=missing%100;
            string currency=last==1&&lastTwo!=11?"кредита":"кредитов";
            return "Не хватает "+missing.ToString("0")+" "+currency;
        }

        public static OfflinePadAction[] Build(PlayableSnapshot view,PlayableProfile profile,int siteId,int slotId,bool freeEconomy=false)
        {
            var site=view.Sites.FirstOrDefault(s=>s.Site.Id==siteId);if(site==null||site.Site.Kind==PlayableBuildingKind.RelayTower)return Array.Empty<OfflinePadAction>();
            bool occupied=view.Buildings.Any(b=>b.SiteId==siteId&&b.SlotId==slotId);
            if(occupied)return Array.Empty<OfflinePadAction>();
            if(slotId!=0&&(site.Owner!=view.Owner||!site.Ready||!site.Site.ConstructionSlots(profile).Any(s=>s.Id==slotId)||!view.Buildings.Any(b=>b.Id==site.CenterId&&b.Owner==view.Owner&&b.Phase==ConstructionPhase.Ready&&b.PrivateState?.Lifecycle?.Selling!=true)))return Array.Empty<OfflinePadAction>();
            if(slotId==0&&(site.Claimant!=view.Owner||site.Progress<1))return Array.Empty<OfflinePadAction>();
            var kinds=slotId==0?new[]{site.Site.Kind}:TerritoryRules.DefenseSlot(slotId)?new[]{PlayableBuildingKind.SentryTurret,PlayableBuildingKind.RepairTower,PlayableBuildingKind.GaussTower}:new[]{PlayableBuildingKind.Factory,PlayableBuildingKind.Refinery,PlayableBuildingKind.ScientificCenter,PlayableBuildingKind.Hangar,PlayableBuildingKind.ExperimentalWorkshop};
            return RadialActionPresentation.Decorate(kinds.Select(kind=>
            {
                int cost=TerritoryRules.Cost(profile,kind);
                bool science=kind!=PlayableBuildingKind.GaussTower||view.Buildings.Any(b=>b.Owner==view.Owner&&b.Kind==PlayableBuildingKind.ScientificCenter&&b.Phase==ConstructionPhase.Ready&&b.PrivateState?.Lifecycle?.Selling!=true);
                var reasons=new List<string>();
                if(!science)reasons.Add("Нужен научный центр");
                bool missingTierThree=kind==PlayableBuildingKind.ExperimentalWorkshop&&!TierThreeAvailable(view);
                if(missingTierThree)reasons.Add(PlayableUnitRules.WorkshopRequirement);
                bool missingProducer=kind==PlayableBuildingKind.ScientificCenter&&!TerritoryRules.HasScienceProducer(view.Buildings,view.Owner);
                if(missingProducer)reasons.Add("Нужна фабрика или ангар");
                if(!freeEconomy&&view.ExactCredits<cost)
                {
                    reasons.Add(MissingCredits(cost-view.ExactCredits));
                }
                bool enabled=reasons.Count==0;
                string detail=PlayableMenuDescriptions.Building(profile,kind,freeEconomy:freeEconomy,maxHealth:PlayableMenuDescriptions.PlannedBuildingHealth(profile,kind,view));
                if(reasons.Count>0)detail+="\n"+string.Join("\n",reasons);
                return new OfflinePadAction("build:"+siteId+":"+slotId+":"+kind,"Построить: "+Name(kind),enabled,detail)
                {
                    MissingPrerequisite=!science||missingProducer||missingTierThree,ConstructionPreview=kind,BlockedReasons=reasons.ToArray(),Price=freeEconomy?null:(double?)cost,
                    Command=enabled?new OfflinePadActionCommand{Kind=PlayableCommandKind.BuildAt,Site=siteId,Slot=slotId,Parent=slotId==0?0:site.CenterId,Building=kind}:null
                };
            }).ToArray(),view,profile,free:freeEconomy);
        }
    }
}
