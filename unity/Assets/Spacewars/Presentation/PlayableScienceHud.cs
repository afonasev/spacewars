using Spacewars.Simulation;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private VisualElement scienceControls;
        private Button upgradeRefinery;
        private OrbitalGlyph refineryUpgradeIcon;
        private ProgressBar upgradeProgress;
        private Label upgradeReason;
        private readonly Button[] researchButtons=new Button[11];
        private readonly ResearchSlot[] researchSlots=new ResearchSlot[6];
        private sealed class ResearchSlot { public Button Button; public int Center; public long Order; }
        private int scienceRefinery;
        private bool scienceProducer;private long scienceUpgradeOrder;
        private bool scienceActionAllowed,scienceCancelling;
        private bool researchActionsShown;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
        private static readonly bool refreshHiddenHud=
            System.Environment.GetEnvironmentVariable("SPACEWARS_QA_REFRESH_HIDDEN_HUD")=="1";
#else
        private const bool refreshHiddenHud=false;
#endif
        private void CreateScienceHud(VisualElement parent)
        {
            researchActionsShown=true;
            scienceControls=new VisualElement{name="science-controls"};scienceControls.style.minWidth=0;parent.Add(scienceControls);
            upgradeRefinery=Button("Улучшить завод",()=>
            {
                if(scienceActionAllowed&&scienceRefinery!=0)Submit(scienceProducer?(scienceUpgradeOrder!=0?PlayableCommandKind.CancelProductionOrder:PlayableCommandKind.UpgradeProducer):scienceCancelling?PlayableCommandKind.CancelRefineryUpgrade:PlayableCommandKind.UpgradeRefinery,new[]{scienceRefinery},productionOrderId:scienceProducer?scienceUpgradeOrder:0);
            });upgradeRefinery.name="upgrade-refinery";scienceControls.Add(upgradeRefinery);
            refineryUpgradeIcon=new OrbitalGlyph("upgrade"){name="refinery-upgrade-queue-icon",pickingMode=PickingMode.Ignore};
            refineryUpgradeIcon.style.position=Position.Absolute;
            refineryUpgradeIcon.style.left=8;refineryUpgradeIcon.style.top=Length.Percent(50);
            refineryUpgradeIcon.style.marginTop=-11;
            refineryUpgradeIcon.style.height=refineryUpgradeIcon.style.width=22;
            upgradeRefinery.Add(refineryUpgradeIcon);
            upgradeProgress=new ProgressBar{lowValue=0,highValue=100,name="refinery-upgrade-progress"};scienceControls.Add(upgradeProgress);StyleProgress(upgradeProgress);
            upgradeReason=new Label{name="refinery-upgrade-reason"};upgradeReason.style.whiteSpace=WhiteSpace.Normal;scienceControls.Add(upgradeReason);
            var row=new VisualElement{name="research-queue"};row.style.flexDirection=FlexDirection.Row;row.style.flexWrap=Wrap.Wrap;scienceControls.Add(row);
            for(int i=0;i<researchButtons.Length;i++){
                var kind=ResearchButtonKind(i,System.Array.Empty<PlayableResearchOrderSnapshot>());Button button=null;
                button=Button(ResearchName(kind),()=>ResearchClick((PlayableResearchKind)button.userData));button.userData=kind;button.name="research-"+kind;
                button.style.flexGrow=1;button.style.flexBasis=Length.Percent(30);button.style.minWidth=0;button.style.flexShrink=1;button.style.paddingLeft=6;button.style.paddingRight=6;button.style.whiteSpace=WhiteSpace.Normal;button.style.height=62;button.style.fontSize=11;button.style.paddingTop=22;
                var glyph=new OrbitalGlyph(OrbitalPrecision.ResearchGlyph(kind));
                glyph.SetArtwork(glyph.Kind,fitSquarePortrait:false,markResearchUpgrade:RadialActionPresentation.ResearchUsesUpgradeMark(kind));glyph.style.position=Position.Absolute;glyph.style.top=2;glyph.style.alignSelf=Align.Center;glyph.style.height=20;button.Add(glyph);
                row.Add(button);researchButtons[i]=button;
            }
            var slots=new VisualElement{name="research-slots"};slots.style.flexDirection=FlexDirection.Row;slots.style.flexWrap=Wrap.Wrap;slots.style.alignItems=Align.Center;scienceControls.Add(slots);
            for(int i=0;i<researchSlots.Length;i++){var slot=new ResearchSlot();slot.Button=Button("—",()=>CancelResearchSlot(slot));slot.Button.name="research-slot-"+i;slot.Button.style.flexGrow=1;slot.Button.style.flexBasis=0;slot.Button.style.minWidth=0;slot.Button.style.paddingLeft=4;slot.Button.style.paddingRight=4;slot.Button.style.height=52;slot.Button.style.fontSize=12;slot.Button.style.whiteSpace=WhiteSpace.Normal;slots.Add(slot.Button);researchSlots[i]=slot;}
        }
        private void UpdateScienceHud(PlayableBuildingSnapshot building)
        {
            using var measured=PerformanceProfile.Measure(ProfileStage.HudScience);
            var state=building?.PrivateState?.Upgrade;
            bool science=building?.Kind==PlayableBuildingKind.ScientificCenter;
            bool show=building?.PrivateState!=null&&(spectatorMode||building.Owner==LocalOwner)&&(state!=null||science);
            scienceControls.style.display=show?DisplayStyle.Flex:DisplayStyle.None;
            if(!show&&!refreshHiddenHud)
            {
                scienceRefinery=0;
                scienceUpgradeOrder=0;
                scienceProducer=scienceActionAllowed=scienceCancelling=false;
                HideResearchActions();
                return;
            }
            scienceProducer=building?.Kind==PlayableBuildingKind.Factory||building?.Kind==PlayableBuildingKind.Hangar;
            scienceUpgradeOrder=scienceProducer?building.PrivateState?.Orders.FirstOrDefault(o=>o.IsUpgrade)?.Id??0:0;
            scienceRefinery=show?building.Id:0;scienceCancelling=!science&&(state?.Active==true||scienceUpgradeOrder!=0);
            scienceActionAllowed=!spectatorMode&&show&&building?.SystemsDisabled!=true&&!paused&&!restarting&&!quitting&&view.Outcome==PlayableMatchOutcome.Playing&&building.PrivateState.Lifecycle?.Selling!=true&&(science||scienceCancelling||state.BlockedReason==null);
            // Keep blocked actions focusable so keyboard users can discover the reason.
            upgradeRefinery.style.opacity=scienceActionAllowed?1:.45f;
            bool showRefineryOrder=building?.Kind==PlayableBuildingKind.Refinery&&state?.Active==true;
            refineryUpgradeIcon.style.display=showRefineryOrder?DisplayStyle.Flex:DisplayStyle.None;
            upgradeRefinery.style.paddingLeft=showRefineryOrder?36:StyleKeyword.Null;
            if(showRefineryOrder)refineryUpgradeIcon.Set("upgrade",OrbitalTheme.Ink,state.Progress);
            upgradeRefinery.text=scienceCancelling?(provingGround!=null?"Отменить улучшение":"Отменить улучшение · +"+state.PaidCost.ToString("0")):state?.Complete==true?"Завод улучшен":(provingGround!=null?"Улучшить завод · бесплатно":"Улучшить завод · "+profile.RefineryUpgradeCost.ToString("0"));
            if(scienceProducer)upgradeRefinery.text=scienceCancelling?"Отменить улучшение":state?.Complete==true?"Здание улучшено":"Улучшить · "+(provingGround!=null?"бесплатно":profile.ProducerUpgradeCost(building.Kind).ToString());
            string reason=paused?"Матч на паузе":state?.BlockedReason;
            upgradeRefinery.tooltip=(provingGround!=null?"Бесплатно":"Цена: "+profile.RefineryUpgradeCost.ToString("0"))+" · Время: "+(provingGround!=null?profile.ProvingGroundActionSeconds:profile.RefineryUpgradeSeconds).ToString("0.#")+" с"+(scienceCancelling?(provingGround!=null?"":" · Возврат оплаченной суммы"):reason==null?"":" · "+reason);
            upgradeReason.text=state==null?"":state.Active?"Доход пока обычный · "+(state.Duration-state.Elapsed).ToString("0.0")+" с":state.Complete?PlayableResearchRules.RefineryDescription(profile):reason??"Научный центр готов";
            upgradeProgress.style.display=state?.Active==true?DisplayStyle.Flex:DisplayStyle.None;
            upgradeProgress.value=(float)((state?.Progress??0)*100);upgradeProgress.title="Улучшение · "+upgradeProgress.value.ToString("0")+"%";
            if(scienceProducer)
            {
                upgradeRefinery.tooltip="Скорость производства ×"+profile.UpgradedProducerSpeedMultiplier.ToString("0.##")+" · "+profile.ProducerUpgradeSeconds(building.Kind).ToString("0.#")+" с · оплата при старте"+(reason==null?"":" · "+reason);
                upgradeReason.text=state?.Complete==true?"Производство ×"+profile.UpgradedProducerSpeedMultiplier.ToString("0.##"):scienceCancelling?"Улучшение в общей очереди производства":reason??"Научный центр готов";
                // Progress belongs to the shared production queue, never a second parallel lane.
                upgradeProgress.style.display=DisplayStyle.None;
            }
            upgradeRefinery.style.display=science?DisplayStyle.None:DisplayStyle.Flex;upgradeReason.style.display=science?DisplayStyle.None:DisplayStyle.Flex;upgradeProgress.style.display=science?DisplayStyle.None:upgradeProgress.style.display;
            if(!science&&!refreshHiddenHud)
            {
                HideResearchActions();
                return;
            }
            researchActionsShown=science;
            var research=building?.PrivateState?.Research?.Where(order=>!order.Complete&&order.CenterId==building.Id).ToArray();
            var all=building?.PrivateState?.Research??System.Array.Empty<PlayableResearchOrderSnapshot>();
            for(int i=0;i<researchButtons.Length;i++){
                var kind=ResearchButtonKind(i,all);var order=all.FirstOrDefault(o=>o.Kind==kind&&(!PlayableResearchRules.Local(kind)||o.CenterId==scienceRefinery));var button=researchButtons[i];button.userData=kind;button.name="research-"+kind;
                bool visible=science&&OfflinePadWorldActions.ResearchVisibleAtCenter(profile,kind,building.ScientificCenterUpgraded,all);
                button.style.display=visible?DisplayStyle.Flex:DisplayStyle.None;
                if(!visible){button.SetEnabled(false);continue;}
                var availability=view.ResearchAvailability.FirstOrDefault(a=>a.Kind==kind);
                bool prerequisite=availability?.BlockedReason==null,canCancel=order?.Active==true&&order.CenterId==scienceRefinery;
                button.SetEnabled(scienceActionAllowed&&!view.Buildings.Any(b=>b.Id==scienceRefinery&&b.SystemsDisabled)&&(canCancel||order==null&&prerequisite));
                double cost=PlayableResearchRules.Cost(profile,kind),duration=provingGround!=null?profile.ProvingGroundActionSeconds:PlayableResearchRules.Duration(profile,kind);
                button.text=ResearchName(kind)+(order==null?(provingGround!=null?" · бесплатно":" · "+cost.ToString("0")):order.Complete?" · готово":order.Active?" · "+(canCancel?"отменить ":"")+(int)(order.Progress*100)+"%":" · ждёт");
                button.tooltip=ResearchName(kind)+(provingGround!=null?" · бесплатно":" · "+cost.ToString("0")+" кредитов")+" · "+duration.ToString("0.#")+" с\n"+PlayableMenuDescriptions.ResearchDetail(profile,kind,view.OwnerResearch,view.OwnerHealthMultiplier)+(!prerequisite?"\n"+(availability?.BlockedReason??"Сначала завершите предыдущий уровень"):"");
                button.Q<OrbitalGlyph>().Set(OrbitalPrecision.ResearchGlyph(kind),Ink,order?.Active==true?order.Progress:-1,
                    markResearchUpgrade:RadialActionPresentation.ResearchUsesUpgradeMark(kind));
            }
            for(int i=0;i<researchSlots.Length;i++){var slot=researchSlots[i];var order=research!=null&&i<research.Length?research[i]:null;slot.Center=science?order?.CenterId??scienceRefinery:0;slot.Order=order?.Id??0;slot.Button.style.display=science?DisplayStyle.Flex:DisplayStyle.None;slot.Button.SetEnabled(science&&scienceActionAllowed&&!view.Buildings.Any(b=>b.Id==scienceRefinery&&b.SystemsDisabled)&&order!=null&&order.CenterId==scienceRefinery);slot.Button.text=order==null?"—":order.Active?(int)(order.Progress*100)+"%\n"+System.Math.Ceiling(order.Duration-order.Elapsed)+"с":order.Complete?"готово":"ждёт";OrbitalPrecision.QueueCard(slot.Button,order==null?"science":RadialActionPresentation.ResearchArtwork(order.Kind),order?.Active==true?order.Progress:-1,order!=null,title:order==null?null:ResearchName(order.Kind),status:order?.Active==true?System.Math.Ceiling(order.Duration-order.Elapsed)+" с · "+(int)(order.Progress*100)+"%":null,markResearchUpgrade:order!=null&&RadialActionPresentation.ResearchUsesUpgradeMark(order.Kind),compact:UseDesktopConsole && !battleDismissed && desktopGrid != null);slot.Button.tooltip=order==null?"Свободный слот":ResearchName(order.Kind)+(order.Active?" · осталось "+System.Math.Ceiling(order.Duration-order.Elapsed)+" с"+(!spectatorMode&&building?.SystemsDisabled!=true&&order.CenterId==scienceRefinery?(provingGround!=null?" · отменить":" · отменить: вернуть "+order.PaidCost):order.CenterId!=scienceRefinery?" · другой центр":""):" · ожидает"+(slot.Button.enabledSelf?" · нажмите, чтобы отменить":""));}
        }
        private void HideResearchActions()
        {
            if(!researchActionsShown)return;
            researchActionsShown=false;
            foreach(var button in researchButtons)
            {
                button.style.display=DisplayStyle.None;
                button.SetEnabled(false);
            }
            foreach(var slot in researchSlots)
            {
                slot.Center=0;
                slot.Order=0;
                slot.Button.style.display=DisplayStyle.None;
                slot.Button.SetEnabled(false);
            }
        }
        private void ResearchClick(PlayableResearchKind kind){if(!scienceActionAllowed||scienceRefinery==0)return;var b=view?.Buildings.FirstOrDefault(x=>x.Id==scienceRefinery);var order=b?.PrivateState?.Research==null?null:System.Linq.Enumerable.FirstOrDefault(b.PrivateState.Research,x=>x.Kind==kind&&(!PlayableResearchRules.Local(kind)||x.CenterId==scienceRefinery));if(order?.Active==true)Submit(PlayableCommandKind.CancelResearch,new[]{scienceRefinery},productionOrderId:order.Id);else Submit(PlayableCommandKind.QueueResearch,new[]{scienceRefinery},researchKind:kind);}
        private void CancelResearchSlot(ResearchSlot slot){if(!spectatorMode&&slot.Center!=0&&slot.Order!=0)Submit(PlayableCommandKind.CancelResearch,new[]{slot.Center},productionOrderId:slot.Order);}
        private static PlayableResearchKind ResearchButtonKind(int index,System.Collections.Generic.IEnumerable<PlayableResearchOrderSnapshot> orders)
        {
            if(index==8)return PlayableResearchKind.TankHull;
            if(index==10)return PlayableResearchKind.IglaPiercing;
            if(index==9)return PlayableResearchKind.HawkWarheads;
            if(index==7)return PlayableResearchKind.ScientificCenterUpgrade;
            if(index==6)return orders.Any(o=>o.Kind==PlayableResearchKind.ReinforcedConcrete&&o.Complete)?PlayableResearchKind.AdvancedReinforcedConcrete:PlayableResearchKind.ReinforcedConcrete;
            if(index==1&&orders.Any(o=>o.Kind==PlayableResearchKind.ExplorerAssaultGuns&&o.Complete))return PlayableResearchKind.ExplorerRocketLauncher;
            if(index==3)return PlayableResearchKind.HawkSalvoSystems;
            if(index<3)return (PlayableResearchKind)index;
            var first=index==4?PlayableResearchKind.ImprovedWeaponSystems:PlayableResearchKind.ImprovedDefensiveSystems;
            var second=index==4?PlayableResearchKind.AdvancedWeaponSystems:PlayableResearchKind.AdvancedDefensiveSystems;
            return orders.Any(o=>o.Kind==second&&o.Complete)?index==4?PlayableResearchKind.UltimateWeaponSystems:PlayableResearchKind.UltimateDefensiveSystems:orders.Any(o=>o.Kind==first&&o.Complete)?second:first;
        }
        private static string ResearchName(PlayableResearchKind kind)=>PlayableResearchRules.Name(kind);
    }
}
