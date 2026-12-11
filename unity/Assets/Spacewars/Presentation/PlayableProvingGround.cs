using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private NativeBalanceView laboratoryPage;
        private Vector3 provingReturnCameraPosition;
        private Quaternion provingReturnCameraRotation;
        private float provingReturnCameraZoom;
        private ProvingGroundSetup provingGround;
        private GameplayAudioProfile provingGroundAudio;
        private bool provingGroundBattle,provingGroundBusy;
        private VisualElement provingGroundLayer,provingLeft,provingRight;
        private Label provingStatus;
        private VisualElement provingUnitDetail;
        private float provingDetailAnchorY;
        private int provingSide;
        private PlayableEntityKind? provingUnit;
        private VisualElement provingConstruction,provingMapParent;
        private Button provingPhaseButton, provingLandscapeButton;
        private VisualElement provingLandscapeChoices;
        private int provingMapIndex;
        private bool ProvingPreparation=>provingGround!=null&&!provingGroundBattle&&!provingGroundBusy;
        private void RestoreProvingMap()
        {
            if(provingMapParent==null)return;
            var frame=compactMap.parent;frame.RemoveFromHierarchy();provingMapParent.Insert(Math.Min(provingMapIndex,provingMapParent.childCount),frame);
            frame.style.position=Position.Relative;frame.style.left=frame.style.bottom=StyleKeyword.Auto;
            provingMapParent=null;
        }
        private void CloseProvingConstruction(){provingConstruction?.RemoveFromHierarchy();provingConstruction=null;}

        private readonly string[] provingTabs={"Юниты","Юниты"};
        private static readonly PlayableResearchKind[][] ProvingResearchChains={
            new[]{PlayableResearchKind.TankChassis,PlayableResearchKind.TankHull},new[]{PlayableResearchKind.ExplorerAssaultGuns,PlayableResearchKind.ExplorerRocketLauncher},
            new[]{PlayableResearchKind.ShkvalGuidance},new[]{PlayableResearchKind.HawkSalvoSystems,PlayableResearchKind.HawkWarheads},new[]{PlayableResearchKind.IglaPiercing},
            new[]{PlayableResearchKind.ImprovedWeaponSystems,PlayableResearchKind.AdvancedWeaponSystems,PlayableResearchKind.UltimateWeaponSystems},
            new[]{PlayableResearchKind.ImprovedDefensiveSystems,PlayableResearchKind.AdvancedDefensiveSystems,PlayableResearchKind.UltimateDefensiveSystems},
            new[]{PlayableResearchKind.ReinforcedConcrete,PlayableResearchKind.AdvancedReinforcedConcrete}};
        private readonly Dictionary<(int side,PlayableResearchKind root),int> provingResearchStages=new();
        private PlayableRuntime provingResearchUiRuntime;
        private void BindProvingResearchRuntime()
        {
            if(ReferenceEquals(provingResearchUiRuntime,runtime))return;
            provingResearchUiRuntime=runtime;provingResearchStages.Clear();
        }

        private void OpenProvingGround(PlayableProfile snapshot,GameplayAudioProfile audio)
        {
            if(provingGroundBusy||provingGround!=null)return;
            provingReturnCameraPosition=keyboardHomePosition;provingReturnCameraRotation=keyboardHomeRotation;provingReturnCameraZoom=keyboardHomeZoom;
            audio.Validate();provingGround=new ProvingGroundSetup(snapshot);provingGroundAudio=audio;
            laboratoryPage.Page.style.display=DisplayStyle.None;childMenu=null;menuNavigation.SetScope(null);
            campaignConfiguration=null;matchSetup=null;provingGroundBattle=false;
            RebuildProvingGround(true);
        }
        private void RebuildProvingGround(bool terrain=false)
        {
            if(provingGroundBusy||provingGround==null)return;
            provingGroundBusy=true;provingGroundLayer?.SetEnabled(false);preparing=preparingPresentation=true;
            input.WorldInputEnabled=input.CommandInputEnabled=false;
            StartCoroutine(LoadingPreparation.Run(PrepareProvingGround(terrain),FailProvingGround));
        }
        private IEnumerator PrepareProvingGround(bool terrain)
        {
            runtime?.RequestStop();while(runtime!=null&&!runtime.IsStopped)yield return null;
            profile=provingGround.Profile;NativeGameplayAudioProfile.UseSession(provingGroundAudio);
            var cameraPosition=cameraView.transform.position;var cameraRotation=cameraView.transform.rotation;float cameraZoom=cameraView.orthographicSize;
            StartSessionCore(false);paused=true;
            if(!terrain){cameraView.transform.SetPositionAndRotation(cameraPosition,cameraRotation);cameraView.orthographicSize=cameraZoom;}
            if(terrain){OrbitalLoadingView.SetTitle(loadingScreen, "Полигон");loadingScreen.Q<Label>("loading-profile").style.display=DisplayStyle.None;loadingScreen.Q<Label>("loading-status").text="Подготовка полигона…";loadingScreen.style.display=DisplayStyle.Flex;loadingScreen.BringToFront();yield return PrepareMapPresentation();yield return PrepareLocalPresentations();}
            while(!runtime.IsPrepared){if(runtime.IsStopped)throw new InvalidOperationException(runtime.Latest?.Failure??"Полигон остановлен.");yield return null;}
            ReadPresentationFrame();cameraView.enabled=true;
            if(terrain){
                // Use the same profile framing as an ordinary match, focused on the left headquarters.
                cameraView.orthographicSize=(float)profile.CameraOrthoSize;
                cameraView.transform.position=new Vector3((float)profile.CameraOffsetX,(float)profile.CameraHeight,(float)profile.CameraOffsetZ);
                cameraView.transform.LookAt(Vector3.zero);
                var home=profile.Headquarters(LocalOwner);
                cameraView.transform.position+=new Vector3((float)home.X,0,(float)home.Z);RememberKeyboardCamera();
            }
            ServiceRoutes();Render();UpdateMaps();
            inLobby=false;preparing=preparingPresentation=false;provingGroundBusy=false;
            loadingScreen.style.display=DisplayStyle.None;paused=false;runtime.RequestPause(false);SetMatchUi(true);CreateProvingGroundUi();
        }
        private void FailProvingGround(Exception error)
        {
            Debug.LogException(error);preparing=preparingPresentation=false;provingGroundBusy=false;
            loadingScreen.style.display=DisplayStyle.None;notice="Ошибка полигона: "+error.Message;
            if(provingStatus!=null)provingStatus.text=notice;
            ExitProvingGround();
        }
        private void CreateProvingGroundUi()
        {
            RestoreProvingMap();CloseProvingConstruction();
            provingGroundLayer?.RemoveFromHierarchy();provingGroundLayer=new VisualElement{name="proving-ground",pickingMode=PickingMode.Ignore};
            provingGroundLayer.style.position=Position.Absolute;provingGroundLayer.style.left=provingGroundLayer.style.right=provingGroundLayer.style.top=provingGroundLayer.style.bottom=0;root.Add(provingGroundLayer);
            provingLeft=provingRight=null;provingStatus=null;provingUnitDetail=null;
            provingLandscapeButton=null;provingLandscapeChoices=null;

            provingLeft=ProvingPanel(0);provingRight=ProvingPanel(1);
            var phaseRow=new VisualElement{pickingMode=PickingMode.Ignore};phaseRow.style.position=Position.Absolute;phaseRow.style.left=Length.Percent(26);phaseRow.style.right=Length.Percent(26);phaseRow.style.top=8;phaseRow.style.alignItems=Align.Center;
            provingPhaseButton=Button(provingGroundBattle?"К расстановке":provingStartButton.text,()=>{if(provingGroundBattle)ResetProvingGround();else StartProvingGround();});
            provingPhaseButton.name="proving-phase";provingPhaseButton.style.width=200;provingPhaseButton.style.height=40;phaseRow.Add(provingPhaseButton);
            if (!provingGroundBattle) AddProvingLandscapeControl(phaseRow);
            ProvingMouseOnly(phaseRow);
            provingStatus=LobbyText("ПОЛИГОН · свободное управление",14);provingStatus.name="proving-status";
            provingStatus.pickingMode=PickingMode.Ignore;provingStatus.style.position=Position.Absolute;
            provingStatus.style.left=Length.Percent(26);provingStatus.style.right=Length.Percent(26);provingStatus.style.top=70;
            provingStatus.style.whiteSpace=WhiteSpace.Normal;provingStatus.style.unityTextAlign=TextAnchor.UpperCenter;provingGroundLayer.Add(provingStatus);
            provingGroundLayer.Add(phaseRow);
            if(provingGroundBattle){provingStatus.text="ПОЛИГОН · общие вложения в армию и исследования";return;}
            // The live sandbox uses the ordinary HUD row, which reserves space for
            // the minimap beside construction/production/research context cards.
            ProvingMouseOnly(provingGroundLayer);provingGroundLayer.BringToFront();root.Focus();
        }
        private readonly PlayableFaction[] provingFactions=new PlayableFaction[2];

        private void AddProvingFactionSwitch(VisualElement panel,int side)
        {
            var row=new VisualElement{name="proving-factions-"+side};
            row.style.flexDirection=FlexDirection.Row;row.style.flexShrink=0;panel.Add(row);
            foreach(PlayableFaction faction in Enum.GetValues(typeof(PlayableFaction)))
            {
                var tab=Button(PlayableFactions.Name(faction),()=>{
                    provingFactions[side]=faction;
                    if(provingSide==side)provingUnit=null;
                    CreateProvingGroundUi();
                });
                tab.name="proving-faction-"+side+"-"+faction;
                tab.style.flexGrow=1;tab.style.flexBasis=0;tab.style.minWidth=0;
                tab.style.color=faction==provingFactions[side]?OrbitalTheme.Cyan:OrbitalTheme.Muted;
                tab.style.backgroundColor=faction==provingFactions[side]?new Color(.10f,.25f,.29f):OrbitalTheme.Panel;
                row.Add(tab);
            }
        }

        private VisualElement ProvingPanel(int side)
        {
            var panel=Panel();panel.name="proving-side-"+side;panel.style.top=8;panel.style.width=Length.Percent(20);panel.style.minWidth=280;panel.style.maxHeight=Length.Percent(62);
            panel.style.paddingLeft=panel.style.paddingRight=10;panel.style.paddingTop=panel.style.paddingBottom=8;
            if(side==0)panel.style.left=8;else panel.style.right=8;provingGroundLayer.Add(panel);
            var heading=LobbyText("ИГРОК "+(side+1),16,side==0?new Color(.4f,.75f,1):new Color(1,.5f,.45f));heading.style.marginBottom=4;heading.style.flexShrink=0;panel.Add(heading);
            var costs=LobbyText("",12);costs.style.marginBottom=6;costs.style.flexShrink=0;costs.name="proving-cost-"+side;panel.Add(costs);
            if(provingGroundBattle)return panel;
            var tabs=new VisualElement{name="proving-tab-"+side};tabs.style.flexDirection=FlexDirection.Row;tabs.style.flexShrink=0;tabs.style.marginBottom=6;panel.Add(tabs);
            foreach(var title in new[]{"Юниты","Исследования"}){
                var value=title;var tab=Button(title,()=>{provingTabs[side]=value;provingUnit=null;CreateProvingGroundUi();});
                tab.name="proving-tab-"+side+"-"+(title=="Юниты"?"units":"research");tab.style.flexGrow=1;tab.style.minWidth=0;tab.style.flexBasis=0;tab.style.whiteSpace=WhiteSpace.NoWrap;
                tab.style.fontSize=13;tab.style.paddingLeft=tab.style.paddingRight=8;tab.style.unityTextAlign=TextAnchor.MiddleCenter;
                tab.style.height=tab.style.minHeight=32;tab.style.flexShrink=0;tab.style.marginBottom=0;tab.style.marginRight=title=="Юниты"?6:0;
                bool active=provingTabs[side]==title;tab.EnableInClassList("proving-tab-active",active);
                tab.style.backgroundColor=active?new Color(.10f,.25f,.29f):OrbitalTheme.Panel;
                tab.style.color=active?OrbitalTheme.Cyan:OrbitalTheme.Muted;
                tab.style.borderTopColor=tab.style.borderBottomColor=tab.style.borderLeftColor=tab.style.borderRightColor=active?OrbitalTheme.Cyan:OrbitalTheme.Line;
                tab.style.unityFontStyleAndWeight=active?FontStyle.Bold:FontStyle.Normal;tabs.Add(tab);
            }
            if(provingTabs[side]=="Юниты")AddProvingFactionSwitch(panel,side);
            var list=OrbitalTheme.Scroll();list.style.flexShrink=1;list.style.minHeight=0;panel.Add(list);
            if(provingTabs[side]=="Юниты"){
                var units=Enum.GetValues(typeof(PlayableEntityKind)).Cast<PlayableEntityKind>()
                    .Where(k=>PlayableUnitRules.RangePlaceable(k)&&PlayableFactions.Of(k)==provingFactions[side]).OrderBy(RadialActionPresentation.UnitDisplaysLast).ThenBy(PlayableUnitRules.Aircraft);
                foreach(var kind in units){
                    var b=Button(UnitName(kind),()=>{provingUnit=provingSide==side&&provingUnit==kind?null:(PlayableEntityKind?)kind;provingSide=side;provingStatus.text="Игрок "+(side+1)+": "+UnitName(kind)+" — укажите точку на своей половине";});b.name="proving-unit-"+side+"-"+kind;b.style.flexShrink=0;b.style.height=b.style.minHeight=34;b.style.fontSize=14;b.style.marginBottom=4;
                    b.style.paddingLeft=36;b.style.unityTextAlign=TextAnchor.MiddleLeft;
                    var iconFrame=new VisualElement{pickingMode=PickingMode.Ignore};
                    iconFrame.style.position=Position.Absolute;iconFrame.style.left=6;iconFrame.style.top=4;
                    iconFrame.style.width=iconFrame.style.height=24;
                    var icon=new ModelPortrait("proving-unit-portrait");
                    icon.style.position=Position.Absolute;
                    icon.Set(RadialActionPresentation.UnitArtwork(kind,false));
                    icon.FitSquareContent(0);
                    iconFrame.Add(icon);b.Add(iconFrame);
                    b.RegisterCallback<PointerEnterEvent>(_=>ShowProvingUnitDetail(b,side,kind));
                    b.RegisterCallback<PointerLeaveEvent>(_=>{if(provingUnitDetail!=null)provingUnitDetail.style.display=DisplayStyle.None;});list.Add(b);}
                foreach(var action in new[]{Button("Убрать последний юнит",()=>runtime.RemoveProvingGroundUnits(side,false)),Button("Очистить юнитов стороны",()=>runtime.RemoveProvingGroundUnits(side,true))}){
                    action.style.height=action.style.minHeight=30;action.style.fontSize=13;action.style.marginBottom=4;list.Add(action);
                }
            }else{
                BindProvingResearchRuntime();
                foreach(var options in ProvingResearchChains)
                {
                    var chain=options.Where(kind=>PlayableResearchRules.AvailableIn(profile,kind)).ToArray();
                    if(chain.Length==0)continue;
                    var rootKind=chain[0];
                    if(rootKind==PlayableResearchKind.ImprovedWeaponSystems){var groupHeading=LobbyText("Общие улучшения",11,OrbitalTheme.Muted);groupHeading.style.marginTop=3;groupHeading.style.marginBottom=1;list.Add(groupHeading);}
                    var row=new VisualElement{name="proving-research-row-"+side+"-"+rootKind};row.style.marginBottom=1;row.style.flexShrink=0;row.style.width=Length.Percent(100);list.Add(row);
                    var button=Button("",()=>CycleProvingResearch(side,chain));button.name="proving-research-"+side+"-"+rootKind;
                    button.style.height=button.style.minHeight=24;button.style.paddingTop=button.style.paddingBottom=0;button.style.marginTop=button.style.marginBottom=button.style.marginLeft=button.style.marginRight=0;
                    button.style.flexDirection=FlexDirection.Row;button.style.alignItems=Align.Center;button.style.width=Length.Percent(100);row.Add(button);
                    var artwork=new RadialArtwork();artwork.style.width=artwork.style.height=22;artwork.style.flexShrink=0;artwork.style.marginRight=6;button.Add(artwork);
                    var label=new Label(ProvingResearchTitle(rootKind)){name="proving-research-label-"+side+"-"+rootKind,pickingMode=PickingMode.Ignore};
                    label.style.fontSize=13;label.style.flexGrow=1;label.style.flexShrink=1;label.style.minWidth=0;label.style.whiteSpace=WhiteSpace.NoWrap;label.style.overflow=Overflow.Hidden;label.style.textOverflow=TextOverflow.Ellipsis;button.Add(label);
                    var badge=new Label{name="proving-research-stage-"+side+"-"+rootKind,pickingMode=PickingMode.Ignore};badge.style.width=36;badge.style.height=22;badge.style.flexShrink=0;badge.style.fontSize=13;badge.style.unityFontStyleAndWeight=FontStyle.Bold;badge.style.borderTopLeftRadius=badge.style.borderTopRightRadius=badge.style.borderBottomLeftRadius=badge.style.borderBottomRightRadius=3;badge.style.unityTextAlign=TextAnchor.MiddleCenter;button.Add(badge);
                    RefreshProvingResearchRow(side,chain);
                    row.RegisterCallback<PointerEnterEvent>(_=>ShowProvingDetail(row,side,ProvingResearchDescription(side,chain)));
                    row.RegisterCallback<PointerLeaveEvent>(_=>{if(provingUnitDetail!=null)provingUnitDetail.style.display=DisplayStyle.None;});
                }
            }
            return panel;
        }
        private static string ProvingResearchTitle(PlayableResearchKind root)=>root switch {
            PlayableResearchKind.TankChassis=>UnitName(PlayableEntityKind.Tank),
            PlayableResearchKind.ExplorerAssaultGuns=>UnitName(PlayableEntityKind.Explorer),
            PlayableResearchKind.ShkvalGuidance=>UnitName(PlayableEntityKind.Shkval),
            PlayableResearchKind.HawkSalvoSystems=>UnitName(PlayableEntityKind.Hawk),
            PlayableResearchKind.IglaPiercing=>UnitName(PlayableEntityKind.Igla),
            PlayableResearchKind.ImprovedWeaponSystems=>"Урон",
            PlayableResearchKind.ImprovedDefensiveSystems=>"Здоровье",
            PlayableResearchKind.ReinforcedConcrete=>"Усиленный бетон",
            _=>PlayableResearchRules.Name(root)};
        private static string ProvingStageLabel(int stage)=>
            stage==0?"—":stage==3?"III":stage==2?"II":"I";
        private static string ProvingResearchArtwork(PlayableResearchKind kind)=>kind switch {
            PlayableResearchKind.TankChassis or PlayableResearchKind.TankHull or PlayableResearchKind.HawkWarheads=>RadialActionPresentation.ResearchArtwork(kind),
            PlayableResearchKind.ExplorerAssaultGuns=>RadialActionPresentation.UnitArtwork(PlayableEntityKind.Explorer,true),
            PlayableResearchKind.ShkvalGuidance=>RadialActionPresentation.UnitArtwork(PlayableEntityKind.Shkval,true),
            PlayableResearchKind.HawkSalvoSystems=>RadialActionPresentation.ResearchArtwork(kind),_=>OrbitalPrecision.ResearchGlyph(kind)};
        private void CycleProvingResearch(int side,PlayableResearchKind[] chain)
        {
            if(runtime==null||provingGroundBusy||provingGroundBattle)return;
            BindProvingResearchRuntime();var key=(side,chain[0]);int stage=provingResearchStages.TryGetValue(key,out var current)?current:0;
            int next=(stage+1)%(chain.Length+1);
            if(!runtime.SelectProvingGroundResearch(side,chain[0],next==0?null:(PlayableResearchKind?)chain[next-1])){provingStatus.text="Действие сейчас недоступно";return;}
            provingResearchStages[key]=next;RefreshProvingResearchRow(side,chain,optimistic:true);
        }
        private void RefreshProvingResearchRow(int side,PlayableResearchKind[] chain,bool optimistic=false)
        {
            var button=provingGroundLayer?.Q<Button>("proving-research-"+side+"-"+chain[0]);if(button==null)return;
            var key=(side,chain[0]);bool cached=provingResearchStages.TryGetValue(key,out var current);int stage=cached?current:0;
            if(!optimistic&&(!cached||runtime?.ProvingGroundEditsPending!=true))
            {
                IEnumerable<PlayableResearchKind> selected=runtime!=null?runtime.ProvingGroundResearchSelection(side):provingGround.Research(side);
                stage=0;for(int i=0;i<chain.Length;i++)if(selected.Contains(chain[i]))stage=i+1;
            }
            provingResearchStages[key]=stage;
            if(button.userData is int shown&&shown==stage)return;
            button.userData=stage;
            var badge=button.Q<Label>("proving-research-stage-"+side+"-"+chain[0]);badge.text=ProvingStageLabel(stage);badge.style.color=stage>0?OrbitalTheme.Cyan:OrbitalTheme.Muted;badge.style.backgroundColor=stage>0?PanelColor:Color.clear;
            button.Q<RadialArtwork>().Set(ProvingResearchArtwork(chain[Math.Max(0,stage-1)]),upgraded:true,available:stage>0);
            button.tooltip=PlayableResearchRules.Name(chain[Math.Max(0,stage-1)])+" · "+ProvingStageLabel(stage)+"\nНажмите для следующей ступени; после последней цепочка выключается.";
        }
        private string ProvingResearchDescription(int side,PlayableResearchKind[] chain)
        {
            int stage=provingResearchStages.TryGetValue((side,chain[0]),out var current)?current:0;
            var kind=chain[Math.Max(0,stage-1)];string cycle=chain.Length==2&&chain[0]==PlayableResearchKind.ExplorerAssaultGuns?"выкл. → орудия → ракеты → выкл.":"выкл. → "+string.Join(" → ",Enumerable.Range(1,chain.Length).Select(level=>ProvingStageLabel(level)))+" → выкл.";
            return PlayableResearchRules.Name(kind)+" · "+ProvingStageLabel(stage)+"\n"+PlayableMenuDescriptions.ResearchDetail(profile,kind,ProvingView(side)?.OwnerResearch)+"\n\nНажатие по строке: "+cycle+"\nПредыдущие ступени включаются автоматически. Применяется сразу, без зданий.";
        }
        private void ShowProvingUnitDetail(VisualElement button,int side,PlayableEntityKind kind)=>ShowProvingDetail(button,side,PlayableMenuDescriptions.Unit(profile,kind,ProvingView(side)?.OwnerResearch,freeEconomy:true),RadialActionPresentation.UnitArtwork(kind,false));
        private void ShowProvingDetail(VisualElement button,int side,string description,string portraitKey=null)
        {
            const int portraitSize=76;
            const int portraitTopMargin=5;
            if(provingUnitDetail==null){
                provingUnitDetail=new VisualElement{name="proving-unit-detail",pickingMode=PickingMode.Ignore};
                provingUnitDetail.style.position=Position.Absolute;OrbitalPrecision.Frame(provingUnitDetail);provingGroundLayer.Add(provingUnitDetail);
                provingUnitDetail.RegisterCallback<GeometryChangedEvent>(evt=>ClampProvingDetailTop(evt.newRect.height));
                var portrait=new ModelPortrait(){name="proving-detail-portrait"};
                portrait.style.width=portrait.style.height=portraitSize;portrait.style.marginLeft=8;portrait.style.marginTop=portraitTopMargin;
                provingUnitDetail.Add(portrait);
                var text=new Label{name="proving-unit-description",pickingMode=PickingMode.Ignore};
                text.style.whiteSpace=WhiteSpace.Normal;text.style.color=OrbitalTheme.Ink;text.style.fontSize=13;
                text.style.paddingLeft=text.style.paddingRight=10;text.style.paddingTop=text.style.paddingBottom=6;provingUnitDetail.Add(text);
            }
            var artwork=provingUnitDetail.Q<ModelPortrait>();artwork.Set(portraitKey);
            bool hasPortrait=artwork.Texture!=null;
            if(hasPortrait)artwork.FitSquareContent(0);
            artwork.style.display=hasPortrait?DisplayStyle.Flex:DisplayStyle.None;
            var label=provingUnitDetail.Q<Label>("proving-unit-description");
            label.text=description;
            provingUnitDetail.Q("proving-armour-detail")?.RemoveFromHierarchy();
            float width=Mathf.Min(320,root.contentRect.width-24);
            float height=label.MeasureTextSize(description,width-20,VisualElement.MeasureMode.Exactly,0,VisualElement.MeasureMode.Undefined).y+16+(hasPortrait?portraitSize+portraitTopMargin:0);
            int health=description.IndexOf("\nЗдоровье: ",StringComparison.Ordinal);
            if(health>=0)
            {
                int next=description.IndexOf('\n',health+1);
                if(next<0)next=description.Length;
                string stat=description.Substring(health+1,next-health-1);
                string tag=ArmourStat.Split(ref stat,out var armour,out _);
                if(tag!=null)
                {
                    label.text=description.Substring(0,health).TrimEnd();
                    var details=new VisualElement{name="proving-armour-detail",pickingMode=PickingMode.Ignore};
                    details.style.paddingLeft=details.style.paddingRight=10;
                    details.style.paddingBottom=6;
                    var row=new VisualElement{pickingMode=PickingMode.Ignore};
                    row.style.flexDirection=FlexDirection.Row;row.style.alignItems=Align.Center;
                    var healthLabel=new Label(stat){pickingMode=PickingMode.Ignore};
                    healthLabel.style.fontSize=13;healthLabel.style.color=OrbitalTheme.Ink;
                    row.Add(healthLabel);
                    ArmourStat.Append(row,tag,armour,null,13);details.Add(row);
                    var suffix=new Label{pickingMode=PickingMode.Ignore,text=description.Substring(next).TrimStart()};
                    suffix.style.whiteSpace=WhiteSpace.Normal;suffix.style.color=OrbitalTheme.Ink;suffix.style.fontSize=13;
                    details.Add(suffix);provingUnitDetail.Add(details);
                }
            }
            var anchor=provingGroundLayer.WorldToLocal(button.worldBound.position);
            float left=side==0?provingLeft.layout.x+provingLeft.layout.width+8:provingRight.layout.x-width-8;
            provingUnitDetail.style.width=width;provingUnitDetail.style.left=Mathf.Clamp(left,6,Mathf.Max(6,root.contentRect.width-width-6));
            provingDetailAnchorY=anchor.y;
            ClampProvingDetailTop(height);
            provingUnitDetail.style.display=DisplayStyle.Flex;provingUnitDetail.BringToFront();
        }
        private void ClampProvingDetailTop(float height)
        {
            float top=Mathf.Clamp(provingDetailAnchorY,6,Mathf.Max(6,root.contentRect.height-height-6));
            if(!Mathf.Approximately(provingUnitDetail.style.top.value.value,top))
                provingUnitDetail.style.top=top;
        }
        private static string ProvingLandscapeLabel(ProvingGroundLandscape landscape) => landscape switch
        {
            ProvingGroundLandscape.OpenField => "Открытое поле",
            ProvingGroundLandscape.Narrow => "Узкий проход · 12 м",
            ProvingGroundLandscape.Medium => "Средний проход · 24 м",
            ProvingGroundLandscape.Wide => "Широкий проход · 36 м",
            _ => throw new ArgumentOutOfRangeException(nameof(landscape))
        };

        private void AddProvingLandscapeControl(VisualElement row)
        {
            row.style.flexDirection=FlexDirection.Row;
            row.style.justifyContent=Justify.Center;
            provingPhaseButton.style.width=Length.Percent(38);
            var control=new VisualElement { pickingMode=PickingMode.Ignore };
            control.style.width=Length.Percent(62);
            row.Add(control);

            provingLandscapeChoices=new VisualElement { name="proving-landscape-choices" };
            provingLandscapeChoices.style.position=Position.Absolute;
            provingLandscapeChoices.style.top=42;
            provingLandscapeChoices.style.left=0;
            provingLandscapeChoices.style.right=0;
            provingLandscapeChoices.style.paddingTop=4;
            provingLandscapeChoices.style.paddingBottom=4;
            provingLandscapeChoices.style.backgroundColor=OrbitalTheme.Background;
            provingLandscapeChoices.style.display=DisplayStyle.None;

            provingLandscapeButton=Button("", () =>
                SetProvingLandscapeChoices(provingLandscapeChoices.style.display.value!=DisplayStyle.Flex));
            provingLandscapeButton.name="proving-landscape";
            provingLandscapeButton.style.height=40;
            var title="Ландшафт · "+ProvingLandscapeLabel(provingGround.Landscape);
            provingLandscapeButton.tooltip=title+"\nСмена ландшафта сбросит обе стороны";
            provingLandscapeButton.style.flexDirection=FlexDirection.Row;
            provingLandscapeButton.style.alignItems=Align.Center;
            var caption=new Label(title) { pickingMode=PickingMode.Ignore };
            caption.style.flexGrow=1;
            caption.style.flexShrink=1;
            caption.style.minWidth=0;
            caption.style.overflow=Overflow.Hidden;
            caption.style.textOverflow=TextOverflow.Ellipsis;
            caption.style.whiteSpace=WhiteSpace.NoWrap;
            var arrow=new Label("▾") { pickingMode=PickingMode.Ignore };
            arrow.style.flexShrink=0;
            provingLandscapeButton.Add(caption);
            provingLandscapeButton.Add(arrow);
            control.Add(provingLandscapeButton);
            control.Add(provingLandscapeChoices);

            foreach (ProvingGroundLandscape landscape in Enum.GetValues(typeof(ProvingGroundLandscape)))
            {
                string label=ProvingLandscapeLabel(landscape);
                var choice=Button((landscape==provingGround.Landscape?"✓ ":"")+label,()=>SelectProvingLandscape(landscape));
                choice.name="proving-landscape-"+landscape;
                choice.style.height=30;
                provingLandscapeChoices.Add(choice);
            }
            var hint=LobbyText("Смена ландшафта сбросит обе стороны",12);
            hint.style.paddingLeft=4;
            hint.style.whiteSpace=WhiteSpace.Normal;
            provingLandscapeChoices.Add(hint);
        }

        private void SetProvingLandscapeChoices(bool open)
        {
            provingLandscapeChoices.style.display=open?DisplayStyle.Flex:DisplayStyle.None;
            provingStatus.style.visibility=open?Visibility.Hidden:Visibility.Visible;
        }

        private void SelectProvingLandscape(ProvingGroundLandscape landscape)
        {
            if (!ProvingPreparation) return;
            SetProvingLandscapeChoices(false);
            if (landscape!=provingGround.Landscape) RestoreProvingPreparation(landscape);
        }

        private bool ProvingGroundOverUi(Vector2 point)=>provingGround!=null&&(provingLeft?.worldBound.Contains(point)==true||provingRight?.worldBound.Contains(point)==true||provingConstruction?.worldBound.Contains(point)==true||provingPhaseButton?.worldBound.Contains(point)==true||provingLandscapeButton?.worldBound.Contains(point)==true||
            (provingLandscapeChoices?.style.display.value==DisplayStyle.Flex&&provingLandscapeChoices.worldBound.Contains(point)));
        private static void ProvingMouseOnly(VisualElement panel)
        {
            // Keep pointer callbacks, but never let Toolkit focus/submit navigation capture camera keys.
            panel.focusable=false;panel.tabIndex=-1;
            foreach(var control in panel.Query<VisualElement>().ToList()){control.focusable=false;control.tabIndex=-1;}
        }
        private void CloseProvingMenu()
        {
            menuPaused=false;modal.style.display=DisplayStyle.None;CloseChildMenu();menuNavigation.SetScope(null);SyncModalFocus();root.Focus();
        }
        private void UpdateProvingMenu()
        {
            bool proving=provingGround!=null;
            provingStartButton.RemoveFromClassList("orbital-primary");
            resumeButton.RemoveFromClassList("orbital-primary");
            modalRestartButton.RemoveFromClassList("orbital-primary");
            provingStartButton.style.display=proving&&!provingGroundBattle?DisplayStyle.Flex:DisplayStyle.None;
            provingLabButton.style.display=proving?DisplayStyle.Flex:DisplayStyle.None;
            modalRestartButton.text=proving?(provingGroundBattle?"К расстановке":"Сбросить"):"Начать заново";
            if(!proving){resumeButton.text="Продолжить";return;}
            modalRestartButton.style.display=DisplayStyle.Flex;pauseMain.style.display=modalExitButton.style.display=DisplayStyle.None;
            modalTitle.text="Полигон";resumeButton.text="Продолжить";
        }
        // Ordinary input handles maps/camera. This is the sole preparation world-click path.
        private NavPoint ProvingPlacementPoint(Vector2 screen)
        {
            if(!provingUnit.HasValue||!PlayableUnitRules.Aircraft(provingUnit.Value))return Ground(screen);
            var ray=cameraView.ScreenPointToRay(screen);
            // The proving map is flat. Test every possible clearance plane and keep
            // the nearest valid body center, including flight above buildings.
            double center=PlayableUnitRules.AircraftBodyHeight(profile,provingUnit.Value)/2;
            var heights=new[]{profile.HawkClearance+center}.Concat(view.Buildings.Where(b=>b.Phase!=ConstructionPhase.Pending).Select(b=>PlayableUnitRules.AirBuildingHeight(profile,b.Kind)+profile.HawkClearance+center));
            double nearest=double.PositiveInfinity;NavPoint result=new NavPoint(double.NaN,double.NaN);
            foreach(double height in heights){
                if(!new Plane(Vector3.up,new Vector3(0,(float)height,0)).Raycast(ray,out float distance)||distance>=nearest)continue;
                var at=ray.GetPoint(distance);var point=new NavPoint(at.x,at.z);double actual=profile.HawkClearance+center;
                foreach(var building in view.Buildings.Where(b=>b.Phase!=ConstructionPhase.Pending))
                    if(ProvingDistance(point,building.Position)<TerritoryRules.Radius(profile,building.Kind)+profile.HawkRadius)actual=Math.Max(actual,PlayableUnitRules.AirBuildingHeight(profile,building.Kind)+profile.HawkClearance+center);
                if(Math.Abs(actual-height)>1e-6)continue;
                nearest=distance;result=point;
            }
            return result;
        }
        private void PlaceProvingGround(NavPoint point)
        {
            if(!ProvingPreparation)return;
            if(!provingUnit.HasValue&&OpenProvingConstruction(point))return;
            CloseProvingConstruction();
            if(!provingUnit.HasValue)return;
            if(!runtime.PlaceProvingGroundUnit(provingSide,provingUnit.Value,point))provingStatus.text="Расстановка недоступна";
        }
        private bool OpenProvingConstruction(NavPoint point)
        {
            var sites=profile.AuthoredMap.Sites(profile);
            var building=view.Buildings.OrderBy(b=>ProvingDistance(b.Position,point)).FirstOrDefault(b=>ProvingDistance(b.Position,point)<=TerritoryRules.Radius(profile,b.Kind)+profile.BuildingPickRadius);
            var pads=sites.SelectMany(site=>site.Slots.Concat(site.DefenseSlots(profile)).Select(slot=>new{Site=site,Slot=slot})).OrderBy(p=>ProvingDistance(p.Slot.Position,point)).ToArray();
            var pad=pads.FirstOrDefault();
            bool free=pad!=null&&!view.Buildings.Any(b=>b.SiteId==pad.Site.Id&&b.SlotId==pad.Slot.Id)&&ProvingDistance(pad.Slot.Position,point)<=profile.BuildingPickRadius;
            if(free&&building!=null&&ProvingDistance(building.Position,point)<ProvingDistance(pad.Slot.Position,point))free=false;
            if(!free&&(building==null||building.Owner==LocalOwner))return false;
            CloseProvingConstruction();provingConstruction=Panel();provingConstruction.name="proving-construction";provingConstruction.style.width=280;provingConstruction.style.maxHeight=Length.Percent(80);
            provingGroundLayer.Add(provingConstruction);
            var anchor=free?pad.Slot.Position:building.Position;
            var screen=cameraView.WorldToScreenPoint(new Vector3((float)anchor.X,0,(float)anchor.Z));var at=PanelPoint(screen);
            provingConstruction.style.left=Mathf.Clamp(at.x,8,Mathf.Max(8,root.contentRect.width-288));
            provingConstruction.style.top=Mathf.Clamp(at.y,8,Mathf.Max(8,root.contentRect.height-330));
            int side=free?(pad.Site.Id-1)%2:(int)building.Owner;
            provingConstruction.Add(LobbyText("ИГРОК "+(side+1)+" · "+(free?"ПЛОЩАДКА":BuildingDisplayName(building)),16));
            if(free){
                foreach(var kind in ProvingGroundSetup.Buildable.Where(k=>TerritoryRules.DefenseSlot(pad.Slot.Id)==(TerritoryRules.Defensive(k)))){var k=kind;var position=pad.Slot.Position;
                    var button=Button(BuildingName(k)+" · бесплатно",()=>{ProvingCommand(side,PlayableCommandKind.BuildAt,site:pad.Site.Id,slot:pad.Slot.Id,buildingKind:k,parent:ProvingView(side).Buildings.First(b=>b.SiteId==pad.Site.Id&&b.SlotId==0).Id);CloseProvingConstruction();});
                    button.name="proving-build-"+kind;
                    if(kind==PlayableBuildingKind.ExperimentalWorkshop)
                    {
                        button.userData=side;
                        UpdateProvingWorkshopBuild(button);
                    }
                    provingConstruction.Add(button);
                }
            }else{
                int site=building.SiteId,slot=building.SlotId;
                if(PlayableUnitRules.Producer(building.Kind)){
                    foreach(var kind in Enum.GetValues(typeof(PlayableEntityKind)).Cast<PlayableEntityKind>()
                        .Where(k=>PlayableUnitRules.Produces(building.Kind,k)).OrderBy(RadialActionPresentation.UnitDisplayOrder))
                    {
                        var order=Button(UnitName(kind)+" · произвести",()=>ProvingCommand(side,PlayableUnitRules.ProductionCommand(kind),new[]{building.Id}));
                        if(kind==PlayableEntityKind.Igla||kind==PlayableEntityKind.Skat||PlayableUnitRules.RequiresTierThree(kind))
                        {
                            order.name="proving-produce-"+kind;
                            order.text=UnitName(kind)+" · бесплатно";
                            order.userData=(side,building.Id);
                            UpdateProvingGatedOrder(order);
                        }
                        provingConstruction.Add(order);
                    }
                }

                if(building.Kind==PlayableBuildingKind.Refinery||building.Kind==PlayableBuildingKind.ScientificCenter||building.Kind==PlayableBuildingKind.Factory||building.Kind==PlayableBuildingKind.Hangar){
                    bool upgraded=building.ModelUpgraded||building.PrivateState?.Upgrade?.Complete==true;
                    var upgrade=Button(upgraded?"Улучшено ✓":"Улучшить · бесплатно",()=>{ProvingCommand(side,building.Kind==PlayableBuildingKind.ScientificCenter?PlayableCommandKind.QueueResearch:building.Kind==PlayableBuildingKind.Refinery?PlayableCommandKind.UpgradeRefinery:PlayableCommandKind.UpgradeProducer,new[]{building.Id},research:PlayableResearchKind.ScientificCenterUpgrade);CloseProvingConstruction();});
                    bool science=building.Kind==PlayableBuildingKind.ScientificCenter||(building.Kind==PlayableBuildingKind.Refinery?PlayableResearchRules.UpgradedCenterReady(ProvingView(side).Buildings,building.Owner):building.PrivateState?.Upgrade?.BlockedReason==null);
                    upgrade.name="proving-upgrade";upgrade.SetEnabled(!upgraded&&science);upgrade.tooltip=!science?(building.Kind==PlayableBuildingKind.Refinery?"Нужен готовый собственный улучшенный научный центр":building.PrivateState?.Upgrade?.BlockedReason??"Нужен готовый собственный Научный центр"):upgraded?"Здание уже улучшено":"Бесплатно · "+profile.ProvingGroundActionSeconds+" с";provingConstruction.Add(upgrade);
                }else provingConstruction.Add(LobbyText("У этого здания нет улучшения",14));
                if(slot!=0){var remove=Button("Убрать здание",()=>{ProvingCommand(side,building.Progress<1?PlayableCommandKind.CancelBuilding:PlayableCommandKind.SellBuilding,new[]{building.Id});CloseProvingConstruction();});remove.name="proving-remove-building";provingConstruction.Add(remove);}
            }
            var close=Button("Закрыть",()=>{CloseProvingConstruction();root.Focus();});provingConstruction.Add(close);ProvingMouseOnly(provingConstruction);provingConstruction.BringToFront();return true;
        }
        private void UpdateProvingWorkshopBuild(Button button)
        {
            var view=ProvingView((int)button.userData);
            bool ready=view!=null&&OfflinePadWorldActions.TierThreeAvailable(view);
            button.SetEnabled(ready);
            button.text=ready?"Экспериментальный цех · бесплатно":"Экспериментальный цех · "+PlayableUnitRules.WorkshopRequirement;
            button.tooltip=PlayableMenuDescriptions.Building(profile,PlayableBuildingKind.ExperimentalWorkshop,freeEconomy:true)
                +(ready?"":"\n"+PlayableUnitRules.WorkshopRequirement);
        }

        private void UpdateProvingGatedOrder(Button order)
        {
            var (side,id)=((int,int))order.userData;
            var perspective=ProvingView(side);
            var hangar=perspective?.Buildings.FirstOrDefault(b=>b.Id==id);
            bool ready=hangar?.Phase==ConstructionPhase.Ready&&!hangar.SystemsDisabled&&hangar.PrivateState?.Lifecycle?.Selling!=true;
            bool cerberus=order.name=="proving-produce-Cerberus";
            bool tierThree=cerberus||order.name=="proving-produce-Leviathan";
            bool science=perspective!=null&&(tierThree?OfflinePadWorldActions.TierThreeAvailable(perspective):OfflinePadWorldActions.ShkvalAvailable(perspective));
            bool workshopFull=tierThree&&perspective!=null&&
                PlayableUnitRules.WorkshopSlotsUsed(perspective.Entities,perspective.Buildings,perspective.Owner)>=PlayableUnitRules.WorkshopUnitLimit;
            order.SetEnabled(ready&&science&&!workshopFull);
            string blocked=!ready?(tierThree?"Нужен готовый экспериментальный цех":order.name=="proving-produce-Igla"?"Нужна готовая фабрика":"Нужен готовый ангар"):
                !science?(tierThree?PlayableUnitRules.WorkshopRequirement:"Нужен готовый собственный научный центр"):
                workshopFull?PlayableUnitRules.WorkshopUnitLimitMessage:null;
            var kind=(PlayableEntityKind)Enum.Parse(typeof(PlayableEntityKind),order.name.Substring("proving-produce-".Length));
            order.text=UnitName(kind)+" · "+(blocked??"бесплатно");
            order.tooltip=blocked??"Бесплатно";
        }
        private PlayableSnapshot ProvingView(int side)=>runtime?.ParticipantView(side==0?"player-1":"enemy-1");
        private void ProvingCommand(int side,PlayableCommandKind kind,int[] ids=null,int site=0,int slot=0,PlayableBuildingKind buildingKind=PlayableBuildingKind.Headquarters,int parent=0,PlayableResearchKind research=PlayableResearchKind.TankChassis)
        {
            var command=new PlayableCommand(generation,++sequence,side==0?"player-1":"enemy-1",kind,ids,siteId:site,slotId:slot,buildingKind:buildingKind,parentId:parent,researchKind:research);
            if(!runtime.EditProvingGround(command))provingStatus.text="Действие сейчас недоступно";
        }
        private void DeleteProvingSelection()
        {
            if(!ProvingPreparation||KeyboardBlocksCamera||runtime==null||view==null)return;
            var ids=view.Entities.Where(e=>e.Health>0&&(selection.Contains(e.Id)||e.Id==inspectionEntityId)).Select(e=>e.Id).ToArray();
            if(ids.Length==0)return;
            if(!runtime.RemoveProvingGroundSelection(ids)){provingStatus.text="Действие сейчас недоступно";return;}
            selection.ExceptWith(ids);if(ids.Contains(inspectionEntityId))inspectionEntityId=0;
            keyboardGroups.Observe(selection);SelectionMarkerEvent();
        }
        private void UpdateProvingGroundUi()
        {
            if(provingGround==null||provingGroundBusy||runtime==null)return;
            for(int side=0;side<2;side++){
                var cost=runtime.ProvingGroundCosts(side);var label=provingGroundLayer?.Q<Label>("proving-cost-"+side);
                if(label!=null)label.text="Армия: "+cost.Army.ToString("N0")+"\nИсследования: "+cost.Research.ToString("N0")+"\nВсего: "+(cost.Army+cost.Research).ToString("N0");
                if(provingGroundBattle||provingTabs[side]!="Исследования")continue;
                var view=ProvingView(side);
                BindProvingResearchRuntime();
                foreach(var chain in ProvingResearchChains)RefreshProvingResearchRow(side,chain);
            }
            var skatOrder=provingConstruction?.Q<Button>("proving-produce-Skat");
            if(skatOrder!=null)UpdateProvingGatedOrder(skatOrder);
            var iglaOrder=provingConstruction?.Q<Button>("proving-produce-Igla");
            if(iglaOrder!=null)UpdateProvingGatedOrder(iglaOrder);
            var cerberusOrder=provingConstruction?.Q<Button>("proving-produce-Cerberus");
            if(cerberusOrder!=null)UpdateProvingGatedOrder(cerberusOrder);
            var cruiserOrder=provingConstruction?.Q<Button>("proving-produce-Leviathan");
            if(cruiserOrder!=null)UpdateProvingGatedOrder(cruiserOrder);
            var workshopBuild=provingConstruction?.Q<Button>("proving-build-ExperimentalWorkshop");
            if(workshopBuild!=null)UpdateProvingWorkshopBuild(workshopBuild);
            if(runtime.ProvingGroundEditStatus!=null&&provingStatus!=null)provingStatus.text=runtime.ProvingGroundEditStatus;
        }
        private static double ProvingDistance(NavPoint a,NavPoint b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));
        private void StartProvingGround()
        {
            if(provingGroundBusy||provingGroundBattle||runtime==null)return;
            if(!runtime.StartProvingGroundBattle()){provingStatus.text="Не удалось начать бой.";return;}
            CloseProvingMenu();provingGroundBattle=true;paused=menuPaused=false;provingUnit=null;
            CloseMap();RestoreProvingMap();SetMatchUi(true);CreateProvingGroundUi();menuNavigation.SetScope(null);root.Focus();
        }
        private void ResetProvingGround() => RestoreProvingPreparation();

        private void RestoreProvingPreparation(ProvingGroundLandscape? landscape = null)
        {
            if(provingGroundBusy||provingGround==null)return;
            bool terrainChanged=landscape.HasValue&&landscape.Value!=provingGround.Landscape;
            var setup=provingGroundBattle&&!terrainChanged
                ? runtime.ProvingGroundResetSetup??provingGround
                : new ProvingGroundSetup(provingGround.Profile,landscape);
            CloseProvingMenu();
            provingGround=setup;
            provingGroundBattle=false;provingUnit=null;CloseOrbital();CancelScanTarget();paused=true;RebuildProvingGround(terrainChanged);
        }
        private void ExitProvingGround()
        {
            if(provingGround==null||provingGroundBusy)return;
            CloseProvingMenu();provingGroundBusy=true;input.WorldInputEnabled=input.CommandInputEnabled=false;menuNavigation.SetScope(null);
            StartCoroutine(ReturnFromProvingGround());
        }
        private IEnumerator ReturnFromProvingGround()
        {
            runtime?.RequestStop();while(runtime!=null&&!runtime.IsStopped)yield return null;
            runtime=null;view=null;routeService?.Dispose();routeService=null;DisposeLocalChildren();ResetLocalViewport();ResetPostMatch();world.Clear();selection.Clear();CloseMap();
            RestoreProvingMap();CloseProvingConstruction();
            RestoreProvingMap();CloseProvingConstruction();provingGroundLayer?.RemoveFromHierarchy();provingGroundLayer=null;provingGround=null;provingGroundBattle=provingGroundBusy=false;
            inLobby=true;paused=menuPaused=false;matchSetup=null;keyboardHomePosition=provingReturnCameraPosition;keyboardHomeRotation=provingReturnCameraRotation;keyboardHomeZoom=provingReturnCameraZoom;ResetKeyboardCamera();SetMatchUi(false);NativeGameplayAudioProfile.UseSession(balanceStore.ActiveAudio);ModelDetailProfile.UseSession(balanceStore.ActiveModelDetail);
            childMenu=laboratoryPage.Page;laboratoryPage.RestoreFromProvingGround();
        }
    }
}
