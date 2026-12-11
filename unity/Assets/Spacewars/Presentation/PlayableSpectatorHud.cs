using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        internal enum SpectatorTableMode { Players, Teams, Collapsed }

        private bool spectatorMode;
        private SpectatorTableMode spectatorTableMode;
        private PlayableOwner? spectatorPerspective;
        private PlayableSpectatorFrame spectatorFrame;
        private OfflinePresentationFrame ownerFrame;
        private int inspectionEntityId;
        private VisualElement spectatorPanel,spectatorRows,spectatorHead;
        private Button spectatorModeButton;
        private VisualElement spectatorModeIndicators;
        private Label spectatorTooltip;
        private VisualElement spectatorTooltipTarget;
        private ScrollView spectatorTableScroll;
        private VisualElement spectatorTable;
        private const int SpectatorNameWidth=68, SpectatorCreditsWidth=80, SpectatorArmyWidth=54;
        private const int SpectatorIconColumnWidth=96, SpectatorEscalationWidth=154;
        private const int SpectatorTileWidth=24, SpectatorUpgradeRowHeight=26;
        // Preserve the usual table width and its clearance from the centered flag.
        private const int SpectatorLossWidth = 52;
        private const int SpectatorUpgradesWidth = 3 * SpectatorTileWidth;
        private const int SpectatorLossColumn = 3;
        private const int SpectatorTeamColumnsWidth=SpectatorNameWidth+SpectatorCreditsWidth+SpectatorArmyWidth+SpectatorLossWidth;
        private const int SpectatorTableWidth=SpectatorTeamColumnsWidth+2*SpectatorIconColumnWidth+SpectatorUpgradesWidth+SpectatorEscalationWidth;
        private const float SpectatorModeButtonWidth=88;
        private const float SpectatorPrimaryControlsWidth=4*(42+8)+SpectatorModeButtonWidth+2*8+2;
        private const float SpectatorControlsWidth=SpectatorPrimaryControlsWidth+SpectatorColorsButtonWidth+SpectatorColorsButtonGap;
        private const float SpectatorDiagnosticsWidth=96;
        private readonly HashSet<int> spectatorCollapsedTeams=new HashSet<int>();
        private readonly System.Collections.Generic.Dictionary<string,VisualElement> spectatorRowCache=new System.Collections.Generic.Dictionary<string,VisualElement>();
        private long spectatorSequence=-1;
        private double spectatorRate=1;
        private void ResetSpectatorPresentation()
        {
            spectatorMode=LanMatch ? lanHost?.LocalSpectator == true || LanGuest?.Start?.Spectator == true : matchSetup?.Spectator==true;spectatorPerspective=null;spectatorManualCamera=false;spectatorFrame=null;inspectionEntityId=0;spectatorTableMode=SpectatorTableMode.Players;spectatorSequence=-1;spectatorRate=1;
            spectatorPalette=null;SyncSpectatorColorsButton();
            spectatorCollapsedTeams.Clear();spectatorRowCache.Clear();spectatorRows?.Clear();if(spectatorPanel!=null){UpdateSpectatorSpeed();UpdateSpectatorTableMode();spectatorPanel.style.display=DisplayStyle.None;}if(spectatorTooltip!=null)spectatorTooltip.style.display=DisplayStyle.None;
            input?.ClearMode();if(input!=null){input.CommandInputEnabled=!spectatorMode;input.InspectionInputEnabled=spectatorMode;}
        }
        private void ReadPresentationFrame()
        {
            if (RemoteMatch)
            {
                if (!spectatorMode) { view = ReadLanView(LocalOwnerId); return; }
                var packet = LanGuest.ObserverFrame;
                if (packet == null) return;
                if (spectatorFrame?.Overview.Sequence != packet.Overview.Sequence)
                    spectatorFrame = new PlayableSpectatorFrame(LanGuest.PreparedObserver ?? packet.Materialize(profile, lanParticipants), spectatorFrame);
                view = spectatorFrame.Perspective(spectatorPerspective);
                ValidateInspection();
                return;
            }
            if (spectatorMode)
            {
                ownerFrame = localBinding != null ? runtime.OfflineFrame : null;
                spectatorFrame = lanHost?.LocalSpectator == true ? runtime.NetworkObserverFrame :
                    runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId);
                view = spectatorFrame?.Perspective(spectatorPerspective);
                ValidateInspection();
                return;
            }

            ownerFrame = matchSetup?.Participants != null ? runtime.OfflineFrame : null;
            view = ownerFrame != null ? ownerFrame.Views[LocalOwnerId] : runtime.Latest;
            if (LanMatch || view is not { OwnerEliminated: true, Outcome: PlayableMatchOutcome.Playing } ||
                !runtime.EnableLocalDefeatObservation(view.OwnerId)) return;

            var overview = runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId);
            if (overview == null) return;
            spectatorMode = true;
            spectatorFrame = overview;
            view = overview.Overview;
            input.enabled = true;
            selection.Clear();
            ValidateInspection();
        }
        private void CreateSpectatorHud()
        {
            spectatorPanel=new VisualElement{name="spectator-summary"};spectatorPanel.style.position=Position.Absolute;spectatorPanel.style.left=8;spectatorPanel.style.top=8;spectatorPanel.style.width=SpectatorTableWidth+2;spectatorPanel.style.maxWidth=Length.Percent(95);spectatorPanel.style.backgroundColor=PanelColor;spectatorPanel.style.display=DisplayStyle.None;OrbitalPrecision.Frame(spectatorPanel,flush:true);root.Add(spectatorPanel);
            var controls=new VisualElement{name="spectator-controls"};controls.style.paddingLeft=8;controls.style.paddingRight=8;controls.style.paddingTop=8;controls.style.paddingBottom=8;controls.style.flexDirection=FlexDirection.Row;controls.style.height=42;controls.style.alignItems=Align.Center;spectatorPanel.Add(controls);spectatorPrimaryControls=controls;
            foreach(double rate in new[]{.5,1,2,3,4}){var speed=Button(rate.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture)+"×",()=>{if(replayPlayback!=null)replayPlayback.SetSpeed(rate);else runtime?.SetSpectatorSpeed(PlayableRuntime.LocalSpectatorId,rate);spectatorRate=rate;UpdateSpectatorSpeed();});speed.name="spectator-speed-"+rate;speed.userData=rate;speed.style.width=42;speed.style.minWidth=42;speed.style.paddingLeft=2;speed.style.paddingRight=2;speed.style.paddingTop=0;speed.style.paddingBottom=0;speed.style.whiteSpace=WhiteSpace.NoWrap;speed.style.marginTop=0;speed.style.marginBottom=0;speed.style.height=26;speed.style.minHeight=26;speed.style.fontSize=12;speed.style.marginLeft=0;speed.style.marginRight=8;controls.Add(speed);}
            var spacer=new VisualElement();spacer.style.flexGrow=1;controls.Add(spacer);
            controls.Add(CreateSpectatorColorsButton());
            spectatorModeButton=Button("Игроки",()=>SetSpectatorTableMode(spectatorTableMode switch
            {
                SpectatorTableMode.Players=>SpectatorTableMode.Teams,
                SpectatorTableMode.Teams=>SpectatorTableMode.Collapsed,
                _=>SpectatorTableMode.Players
            }));
            spectatorModeButton.name="spectator-table-mode";
            spectatorModeButton.style.width=spectatorModeButton.style.minWidth=SpectatorModeButtonWidth;
            spectatorModeButton.style.paddingLeft=8;
            spectatorModeButton.style.paddingRight=24;
            spectatorModeButton.style.unityTextAlign=TextAnchor.MiddleLeft;
            spectatorModeButton.style.paddingTop=spectatorModeButton.style.paddingBottom=0;
            spectatorModeButton.style.marginTop=spectatorModeButton.style.marginBottom=0;
            spectatorModeButton.style.marginLeft=spectatorModeButton.style.marginRight=0;
            spectatorModeButton.style.height=spectatorModeButton.style.minHeight=26;
            spectatorModeButton.style.whiteSpace=WhiteSpace.NoWrap;
            spectatorModeButton.style.fontSize=11;
            spectatorModeButton.style.backgroundColor=Color.Lerp(ActionColor,Cyan,.05f);
            spectatorModeButton.style.borderTopLeftRadius=spectatorModeButton.style.borderTopRightRadius=5;
            spectatorModeButton.style.borderBottomLeftRadius=spectatorModeButton.style.borderBottomRightRadius=5;
            spectatorModeIndicators=new VisualElement{name="spectator-mode-indicators",pickingMode=PickingMode.Ignore};
            spectatorModeIndicators.style.position=Position.Absolute;
            spectatorModeIndicators.style.right=7;
            spectatorModeIndicators.style.top=spectatorModeIndicators.style.bottom=0;
            spectatorModeIndicators.style.flexDirection=FlexDirection.Row;
            spectatorModeIndicators.style.alignItems=Align.Center;
            for(int i=0;i<3;i++)
            {
                var dot=new VisualElement{pickingMode=PickingMode.Ignore};
                dot.style.width=dot.style.height=3;
                if(i>0)dot.style.marginLeft=2;
                dot.style.borderTopLeftRadius=dot.style.borderTopRightRadius=2;
                dot.style.borderBottomLeftRadius=dot.style.borderBottomRightRadius=2;
                spectatorModeIndicators.Add(dot);
            }
            spectatorModeButton.Add(spectatorModeIndicators);
            controls.Add(spectatorModeButton);
            spectatorColorControls=new VisualElement{name="spectator-secondary-controls"};
            spectatorColorControls.style.flexDirection=FlexDirection.Row;
            spectatorColorControls.style.justifyContent=Justify.FlexEnd;
            spectatorColorControls.style.paddingRight=8;
            spectatorColorControls.style.paddingBottom=8;
            spectatorColorControls.style.display=DisplayStyle.None;
            spectatorPanel.Add(spectatorColorControls);
            spectatorPanel.RegisterCallback<GeometryChangedEvent>(_=>OrbitalTheme.LayoutDeviceDiagnostics(panelRoot));
            top.RegisterCallback<GeometryChangedEvent>(_=>OrbitalTheme.LayoutDeviceDiagnostics(panelRoot));
            spectatorTableScroll=new ScrollView(ScrollViewMode.VerticalAndHorizontal){name="spectator-table-scroll"};spectatorTableScroll.horizontalScrollerVisibility=ScrollerVisibility.Auto;spectatorTableScroll.verticalScrollerVisibility=ScrollerVisibility.Hidden;spectatorTableScroll.style.flexShrink=0;spectatorPanel.Add(spectatorTableScroll);
            spectatorTableScroll.horizontalScroller.style.height=18;
            spectatorTable=new VisualElement{name="spectator-table"};spectatorTable.style.width=SpectatorTableWidth;spectatorTable.style.flexShrink=0;spectatorTableScroll.Add(spectatorTable);
            spectatorHead=SpectatorRow();var widths=new[]{SpectatorNameWidth,SpectatorCreditsWidth,SpectatorArmyWidth,SpectatorLossWidth,SpectatorIconColumnWidth,SpectatorIconColumnWidth,SpectatorUpgradesWidth,SpectatorEscalationWidth};var names=new[]{"ИГРОК","КРЕДИТЫ","АРМИЯ","ПОТЕРИ","ЮНИТЫ","ПРОИЗВОДСТВО","АПГРЕЙДЫ","ЭСКАЛАЦИЯ"};for(int i=0;i<names.Length;i++){var label=SpectatorCell(names[i],widths[i]);label.style.fontSize=10;label.style.color=Muted;spectatorHead.Add(label);}spectatorHead.style.height=26;spectatorTable.Add(spectatorHead);
            spectatorHead[SpectatorLossColumn].tooltip = "Стоимость потерянных юнитов и зданий, в кредитах";
            spectatorRows=new VisualElement();spectatorRows.RegisterCallback<GeometryChangedEvent>(_=>FitSpectatorNameColumn());spectatorTable.Add(spectatorRows);UpdateSpectatorSpeed();
            spectatorTooltip=new Label{name="spectator-tooltip",pickingMode=PickingMode.Ignore};spectatorTooltip.style.position=Position.Absolute;spectatorTooltip.style.backgroundColor=PanelColor;spectatorTooltip.style.paddingLeft=10;spectatorTooltip.style.paddingRight=10;spectatorTooltip.style.paddingTop=8;spectatorTooltip.style.paddingBottom=8;spectatorTooltip.style.maxWidth=300;spectatorTooltip.style.whiteSpace=WhiteSpace.Normal;spectatorTooltip.style.fontSize=12;spectatorTooltip.style.display=DisplayStyle.None;root.Add(spectatorTooltip);
            UpdateSpectatorTableMode();
            spectatorTooltip.RegisterCallback<GeometryChangedEvent>(_=>PlaceSpectatorTooltip());
        }
        private static VisualElement SpectatorRow(){var r=new VisualElement();r.style.flexDirection=FlexDirection.Row;r.style.alignItems=Align.Center;r.style.height=32;r.style.flexShrink=0;return r;}
        private static Label SpectatorCell(string text,float width){var l=new Label(text);l.style.width=width;l.style.minWidth=width;l.style.flexShrink=0;l.style.fontSize=11;l.style.marginLeft=0;l.style.marginRight=0;l.style.paddingLeft=8;l.style.unityTextAlign=TextAnchor.MiddleLeft;l.style.overflow=Overflow.Hidden;return l;}
        private VisualElement SpectatorIcons(float width){var e=new VisualElement();e.style.width=width;e.style.flexShrink=0;e.style.flexDirection=FlexDirection.Row;e.style.alignItems=Align.Center;e.style.overflow=Overflow.Hidden;return e;}
        private void SpectatorIcon(VisualElement parent,string glyph,string tooltip,double progress=-1,string badge=null,bool unitPortrait=false,bool markResearchUpgrade=false)
        {
            SpectatorTile(parent,glyph).Update(glyph,tooltip,progress,badge,unitPortrait:unitPortrait,markResearchUpgrade:markResearchUpgrade);
        }

        private SpectatorIconTile SpectatorTile(VisualElement parent,string glyph)
        {
            int index=parent.userData is int n?n:0;
            parent.userData=index+1;
            if(index<parent.childCount)return (SpectatorIconTile)parent[index];

            var tile=new SpectatorIconTile(glyph);
            parent.Add(tile);
            tile.RegisterCallback<PointerEnterEvent>(_=>ShowSpectatorTooltip(tile));
            tile.RegisterCallback<PointerLeaveEvent>(_=>spectatorTooltip.style.display=DisplayStyle.None);
            tile.RegisterCallback<FocusInEvent>(_=>ShowSpectatorTooltip(tile));
            tile.RegisterCallback<FocusOutEvent>(_=>spectatorTooltip.style.display=DisplayStyle.None);
            return tile;
        }
        // Keep the same visual tree between publications. Reusing the artwork
        // also avoids reloading/validating its immutable styling profile every frame.
        private sealed class SpectatorIconTile : VisualElement
        {
            readonly OrbitalGlyph icon;
            VisualElement bar;
            Label mark,overflow;
            internal SpectatorIconTile(string glyph)
            {
                focusable=true;style.width=SpectatorTileWidth-2;style.height=SpectatorUpgradeRowHeight;style.flexShrink=0;style.marginRight=2;
                icon=new OrbitalGlyph(glyph){pickingMode=PickingMode.Ignore};icon.style.width=21;icon.style.height=22;Add(icon);
            }
            internal void Update(string glyph,string text,double progress,string badge,bool unitCount=false,bool unitPortrait=false,bool markResearchUpgrade=false)
            {
                tooltip=text;overflow?.RemoveFromHierarchy();
                if(icon.parent!=this)Insert(0,icon);icon.SetArtwork(glyph,fitSquarePortrait:unitPortrait||unitCount,markResearchUpgrade:markResearchUpgrade);
                if(progress>=0){
                    if(bar==null){bar=new VisualElement{pickingMode=PickingMode.Ignore};bar.style.position=Position.Absolute;bar.style.left=0;bar.style.bottom=0;bar.style.height=2;bar.style.backgroundColor=Amber;}
                    if(bar.parent!=this)Insert(1,bar);
                    bar.style.width=Length.Percent((float)Math.Max(0,Math.Min(100,progress*100)));
                }else bar?.RemoveFromHierarchy();
                if(badge!=null){
                    if(mark==null){mark=new Label{pickingMode=PickingMode.Ignore};mark.style.position=Position.Absolute;mark.style.right=0;mark.style.top=-5;mark.style.fontSize=11;mark.style.color=Cyan;}
                    bool repeat=badge=="∞";
                    mark.style.left=repeat?new StyleLength(0f):new StyleLength(StyleKeyword.Auto);
                    mark.style.top=repeat?0:unitCount?5:-5;
                    mark.style.height=repeat?new StyleLength(22):new StyleLength(StyleKeyword.Auto);
                    mark.style.fontSize=repeat?17:11;
                    mark.style.unityTextAlign=repeat?TextAnchor.MiddleCenter:TextAnchor.UpperLeft;
                    mark.style.unityTextOutlineColor=Color.black;
                    mark.style.unityTextOutlineWidth=repeat?.65f:0;
                    mark.style.marginLeft=mark.style.marginRight=mark.style.marginTop=mark.style.marginBottom=0;
                    mark.style.paddingLeft=mark.style.paddingRight=mark.style.paddingTop=mark.style.paddingBottom=0;
                    mark.text=badge;if(mark.parent!=this)Add(mark);
                }else mark?.RemoveFromHierarchy();
            }
            internal void ShowOverflow(string text)
            {
                tooltip=text;icon.RemoveFromHierarchy();bar?.RemoveFromHierarchy();mark?.RemoveFromHierarchy();
                if(overflow==null){overflow=new Label{pickingMode=PickingMode.Ignore};overflow.style.fontSize=11;overflow.style.unityTextAlign=TextAnchor.MiddleCenter;overflow.style.flexGrow=1;}
                overflow.text="…";if(overflow.parent!=this)Add(overflow);
            }
        }

        private void ShowSpectatorTooltip(VisualElement tile)
        {
            spectatorTooltipTarget=tile;
            spectatorTooltip.text=tile.tooltip;
            spectatorTooltip.style.display=DisplayStyle.Flex;
            PlaceSpectatorTooltip();
            spectatorTooltip.BringToFront();
        }

        private void PlaceSpectatorTooltip()
        {
            if(spectatorTooltipTarget==null||spectatorTooltip.style.display.value==DisplayStyle.None)return;
            var bounds=spectatorTooltipTarget.worldBound;
            var corner=root.WorldToLocal(new Vector2(bounds.xMin,bounds.yMax));
            float height=spectatorTooltip.layout.height;
            if(float.IsNaN(height))height=0;
            spectatorTooltip.style.left=Mathf.Clamp(corner.x,8,Mathf.Max(8,root.resolvedStyle.width-308));
            spectatorTooltip.style.top=Mathf.Clamp(corner.y+6,8,Mathf.Max(8,root.resolvedStyle.height-height-8));
        }

        private void FinishSpectatorCell(VisualElement cell)
        {
            int count=(int)cell.userData;
            while(cell.childCount>count)
            {
                if(cell[cell.childCount-1]==spectatorTooltipTarget)spectatorTooltip.style.display=DisplayStyle.None;
                cell.RemoveAt(cell.childCount-1);
            }
            if(spectatorTooltipTarget==null||!cell.Contains(spectatorTooltipTarget)||
                spectatorTooltip.style.display.value==DisplayStyle.None)return;
            spectatorTooltip.text=spectatorTooltipTarget.tooltip;
        }

        private static readonly PlayableEntityKind[] SpectatorUnitKinds={PlayableEntityKind.Explorer,PlayableEntityKind.Tank,PlayableEntityKind.Shkval,PlayableEntityKind.Hawk,PlayableEntityKind.Skat,PlayableEntityKind.Igla,PlayableEntityKind.Cerberus,PlayableEntityKind.Leviathan};
        private void UpdateSpectatorUnits(VisualElement units,PlayableSnapshot player)
        {
            var counts=player.Entities.Where(e=>e.Owner==player.Owner&&e.Health>0)
                .GroupBy(e=>e.Kind).ToDictionary(group=>group.Key,group=>group.Count());
            var ranked=SpectatorUnitKinds.Where(counts.ContainsKey)
                .OrderByDescending(kind=>counts[kind]).ToArray();
            units.userData=0;
            foreach(var kind in ranked.Take(2))
            {
                int count=counts[kind];
                var glyph=SpectatorUnitGlyph(kind);
                var tile=SpectatorTile(units,glyph);
                tile.Update(glyph,UnitName(kind)+" ×"+count,-1,count.ToString(),unitCount:true);
                tile.style.width=35;
            }
            if(ranked.Length>2)
            {
                var overflow=SpectatorTile(units,"army");
                overflow.ShowOverflow(string.Join("\n",ranked.Select(kind=>UnitName(kind)+" ×"+counts[kind])));
                overflow.style.width=20;
            }
            FinishSpectatorCell(units);
        }

        private void UpdateSpectatorProduction(VisualElement production,PlayableSnapshot player)
        {
            var buildings=player.Buildings.Where(b=>b.Owner==player.Owner&&b.Health>0).OrderBy(b=>b.Id);
            var work=new List<(string Glyph,string Name,double Progress,string Badge,bool UnitPortrait)>();
            foreach(var building in buildings)
            {
                var state=building.PrivateState;
                var name=BuildingDisplayName(building);
                if(building.Phase==ConstructionPhase.Constructing)
                    work.Add((OrbitalPrecision.BuildingGlyph(building.Kind),name,building.Progress,null,false));
                if(state==null)continue;

                var producerUpgrade=state.Orders.FirstOrDefault(order=>order.Active&&order.IsUpgrade);
                var scienceUpgrade=state.Research.FirstOrDefault(order=>order.Active&&order.Kind==PlayableResearchKind.ScientificCenterUpgrade);
                if(producerUpgrade!=null||scienceUpgrade!=null||state.Upgrade?.Active==true)
                    work.Add((OrbitalPrecision.BuildingArtwork(building.Kind,true),"Улучшение · "+name,
                        producerUpgrade?.Progress??scienceUpgrade?.Progress??state.Upgrade.Progress,null,false));
            }
            foreach(var building in buildings)
            {
                var state=building.PrivateState;
                if(state==null)continue;
                foreach(var order in state.Orders.Where(order=>order.Active&&!order.IsUpgrade))
                    work.Add((SpectatorUnitGlyph(order.Kind),UnitName(order.Kind),order.Progress,
                        state.Repeat&&state.RepeatKind==order.Kind?"∞":null,true));
            }
            production.userData=0;
            foreach(var item in work.Take(3))SpectatorIcon(production,item.Glyph,item.Name,item.Progress,item.Badge,item.UnitPortrait);
            if(work.Count>3)
            {
                var names=work.GroupBy(item=>item.Name)
                    .Select(group=>group.Count()>1?group.Key+" ×"+group.Count():group.Key);
                SpectatorTile(production,"army").ShowOverflow(string.Join("\n",names));
            }
            FinishSpectatorCell(production);
        }

        private void UpdateSpectatorUpgrades(VisualElement upgrades,PlayableSnapshot player)
        {
            var research=player.OwnerResearch.Where(order=>order.Complete||order.Active)
                .GroupBy(order=>PlayableMenuDescriptions.ResearchFamily(order.Kind,foldExplorer:true))
                .OrderBy(group=>PlayableMenuDescriptions.ResearchFamilyPriority(group.Key))
                .ThenBy(group=>group.Key)
                .Select(group=>group.OrderByDescending(order=>PlayableMenuDescriptions.ResearchDisplayLevel(order.Kind)).First())
                .ToArray();
            upgrades.userData=0;
            foreach(var order in research)
                SpectatorIcon(upgrades,OrbitalPrecision.ResearchGlyph(order.Kind),
                    ResearchName(order.Kind)+"\n"+PlayableMenuDescriptions.ResearchDetail(profile,order.Kind,player.OwnerResearch,player.OwnerHealthMultiplier),
                    order.Active?order.Progress:-1,markResearchUpgrade:RadialActionPresentation.ResearchUsesUpgradeMark(order.Kind));
            int perLine=SpectatorUpgradesWidth/SpectatorTileWidth;
            int lines=(research.Length+perLine-1)/perLine;
            upgrades.parent.style.height=Mathf.Max(32,lines*SpectatorUpgradeRowHeight+6);
            FinishSpectatorCell(upgrades);
        }
        private static string SpectatorUnitGlyph(PlayableEntityKind kind)=>RadialActionPresentation.UnitArtwork(kind,false);
        private string SpectatorName(PlayableSnapshot player)=>playingReplay!=null?playingReplay.Match.Players[(int)player.Owner].Name:matchSetup==null?player.OwnerId:matchSetup.ParticipantName((int)player.Owner);
        private Color SpectatorPaint(PlayableOwner owner)=>matchSetup!=null?MatchPaint(owner):Color.HSVToRGB((int)owner/8f,.5f,.9f);
        private int SpectatorTeam(PlayableSnapshot player)=>player.Team;
        private void SetSpectatorPerspective(PlayableOwner owner)
        {
            if(!spectatorPerspective.HasValue||spectatorPerspective==owner)spectatorManualCamera=false;
            if(spectatorPerspective==owner){botCameraOwner=null;botCameraTarget=null;}
            spectatorPerspective=spectatorPerspective==owner?null:(PlayableOwner?)owner;spectatorSequence=-1;input?.ClearMode();selection.Clear();selectedSite=selectedSlot=0;root.Focus();
            if(spectatorFrame!=null){view=spectatorFrame.Perspective(spectatorPerspective);ValidateInspection();}
            // Personal signals and current speech cannot survive a perspective switch.
            matchNotifications.Reset(spectatorPerspective.HasValue?view:null);
            if(matchNotification!=null){matchNotification.text="";matchNotification.style.display=DisplayStyle.None;}
            SharedAudio?.ResetAudio();
            lastAiCommunication=0;heardTeamSignals.Clear();signalAudioBaselineTick=view?.Tick??-1;
        }
        private void ValidateInspection()
        {
            if(inspectionEntityId==0||view==null)return;
            if(!view.Entities.Any(e=>e.Id==inspectionEntityId&&e.Health>0)&&
                !view.Buildings.Any(b=>b.Id==inspectionEntityId&&b.Health>0&&b.Phase!=ConstructionPhase.Pending))
                inspectionEntityId=0;
        }

        private void InspectAsSpectator(int id)
        {
            inspectionEntityId=id;
            ValidateInspection();
            root.Focus();
        }

        private bool TryInspectForeign(int id)
        {
            if(id==0||spectatorMode)return false;
            bool inspectable=view.Entities.Any(e=>e.Id==id&&e.Owner!=LocalOwner&&e.Health>0)||
                view.Buildings.Any(b=>b.Id==id&&b.Owner!=LocalOwner&&b.Health>0&&b.Phase!=ConstructionPhase.Pending);
            if(!inspectable)return false;
            SetPadSelection(System.Array.Empty<int>());
            padRememberedBuilding=0;
            inspectionEntityId=id;
            battleGestures.SetMode("world");
            root.Focus();
            return true;
        }
        private void SetSpectatorTableMode(SpectatorTableMode mode)
        {
            if(spectatorTableMode==mode)return;
            spectatorTableMode=mode;
            spectatorSequence=-1;
            spectatorTooltip.style.display=DisplayStyle.None;
            spectatorTableScroll.scrollOffset=Vector2.zero;
            UpdateSpectatorTableMode();
            UpdateSpectatorHud();
        }
        private void UpdateSpectatorTableMode()
        {
            bool collapsed=spectatorTableMode==SpectatorTableMode.Collapsed;
            bool teamsOnly=spectatorTableMode==SpectatorTableMode.Teams;
            spectatorModeButton.text=spectatorTableMode switch
            {
                SpectatorTableMode.Teams=>"Команды",
                SpectatorTableMode.Collapsed=>"Свёрнуто",
                _=>"Игроки"
            };
            spectatorModeButton.tooltip=spectatorTableMode switch
            {
                SpectatorTableMode.Teams=>"Свернуть таблицу",
                SpectatorTableMode.Collapsed=>"Показать игроков",
                _=>"Показать только команды"
            };
            for(int i=0;i<spectatorModeIndicators.childCount;i++)
                spectatorModeIndicators[i].style.backgroundColor=i==(int)spectatorTableMode
                    ?Cyan:Color.Lerp(Line,Muted,.35f);
            spectatorTableScroll.style.display=spectatorHead.style.display=spectatorRows.style.display=
                collapsed?DisplayStyle.None:DisplayStyle.Flex;
            ((Label)spectatorHead[0]).text=teamsOnly?"КОМАНДА":"ИГРОК";
            for(int i=SpectatorLossColumn+1;i<spectatorHead.childCount;i++)
                spectatorHead[i].style.display=teamsOnly?DisplayStyle.None:DisplayStyle.Flex;
            FitSpectatorNameColumn();
        }
        private void UpdateSpectatorSpeed()
        {
            foreach (var button in spectatorPanel.Query<Button>().ToList())
            {
                if (!(button.userData is double rate)) continue;
                button.SetEnabled(!LanMatch);
                if (rate == 3) button.style.display = (runtime?.SupportsTripleSpeed == true || replayPlayback != null && (profile.AuthoredMap is ThreeCrossingsMap || profile.AuthoredMap is AntennaCityMap)) ? DisplayStyle.Flex : DisplayStyle.None;
                button.style.color = rate == spectatorRate ? Cyan : Ink;
            }
        }
        private void FitSpectatorNameColumn()
        {
            bool teamsOnly=spectatorTableMode==SpectatorTableMode.Teams;
            // Content-driven table geometry; keep the original non-name columns unchanged.
            float width=SpectatorNameWidth;
            foreach(var row in teamsOnly?Enumerable.Empty<VisualElement>():spectatorRowCache.Values)
            {
                var name=(Button)row[0];
                float text=name.MeasureTextSize(name.text,0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined).x;
                width=Mathf.Max(width,Mathf.Ceil(text+name.resolvedStyle.paddingLeft+name.resolvedStyle.paddingRight+name.resolvedStyle.borderLeftWidth+name.resolvedStyle.borderRightWidth));
            }
            spectatorHead[0].style.width=spectatorHead[0].style.minWidth=width;
            foreach(var row in spectatorRows.Children())row[0].style.width=row[0].style.minWidth=width;
            spectatorTable.style.width=(teamsOnly?SpectatorTeamColumnsWidth:SpectatorTableWidth)+width-SpectatorNameWidth;
            // A solo spectator can show two diagnostic counters beside the controls.
            spectatorPanel.style.width=spectatorTableMode==SpectatorTableMode.Players
                ?spectatorTable.style.width
                :new StyleLength(SpectatorControlsWidth+(localHumanCount>1?0:Mathf.Max(SpectatorDiagnosticsWidth,SpectatorColorCounterWidth)));
            UpdateSpectatorTableViewport();
        }
        private void UpdateSpectatorHud()
        {
            using var measured=PerformanceProfile.Measure(ProfileStage.HudSpectator);
            if(spectatorPanel==null)return;spectatorPanel.style.display=spectatorMode&&!inLobby&&!preparing&&!ModalVisible()?DisplayStyle.Flex:DisplayStyle.None;if(!spectatorMode||spectatorFrame==null)return;
            top.style.display=spectatorPerspective.HasValue?DisplayStyle.Flex:DisplayStyle.None;top.style.top=8;top.style.left=StyleKeyword.Auto;
            bool split=localHumanCount>1;
            // The top-left view ends at the same seam that centers the global counters.
            top.style.right=8+(split&&localViewportIndex==0?OrbitalTheme.SplitDiagnosticsInset():0);
            if(!spectatorPerspective.HasValue)ShowArmyComposition(false);noticeLabel.style.display=DisplayStyle.None;
            UpdateSpectatorTableViewport();
            if(!split)OrbitalTheme.LayoutDeviceDiagnostics(panelRoot);
            // A collapsed table has no visible rows. Leave its sequence stale so
            // reopening always projects the latest complete frame.
            if(spectatorTableMode==SpectatorTableMode.Collapsed)
            {
                if(spectatorRows.style.display.value!=DisplayStyle.None)UpdateSpectatorTableMode();
                return;
            }
            if(spectatorSequence==spectatorFrame.Overview.Sequence)return;spectatorSequence=spectatorFrame.Overview.Sequence;
            var players=spectatorFrame.Players.OrderBy(SpectatorTeam).ThenBy(p=>(int)p.Owner).ToArray();var teams=players.Select(SpectatorTeam).Distinct().ToArray();
            var shades=new[]{new Color(.10f,.20f,.24f,.95f),new Color(.20f,.16f,.20f,.95f),new Color(.13f,.22f,.19f,.95f),new Color(.24f,.21f,.13f,.95f),new Color(.18f,.18f,.25f,.95f),new Color(.24f,.17f,.13f,.95f),new Color(.12f,.22f,.22f,.95f),new Color(.22f,.22f,.22f,.95f)};
            bool teamsOnly=spectatorTableMode==SpectatorTableMode.Teams;
            foreach(var player in players)
            {
                bool created=!spectatorRowCache.TryGetValue(player.OwnerId,out var row);if(created){row=SpectatorRow();spectatorRowCache.Add(player.OwnerId,row);spectatorRows.Add(row);}row.name="spectator-row-"+player.OwnerId;bool eliminated=player.OwnerEliminated||!player.Buildings.Any(b=>b.Owner==player.Owner&&TerritoryRules.Center(b.Kind)&&b.Phase!=ConstructionPhase.Pending);StyleRosterElimination(row,eliminated,shades[Array.IndexOf(teams,SpectatorTeam(player))]);
                Button name;if(created){name=Button(SpectatorName(player),()=>SetSpectatorPerspective(player.Owner));name.name="spectator-player-"+player.OwnerId;name.style.width=SpectatorNameWidth;name.style.minWidth=SpectatorNameWidth;name.style.height=30;name.style.minHeight=30;name.style.fontSize=11;name.style.whiteSpace=WhiteSpace.NoWrap;name.style.paddingTop=name.style.paddingBottom=0;name.style.paddingLeft=8;name.style.paddingRight=2;name.style.marginRight=0;name.style.marginBottom=0;name.style.backgroundColor=Color.clear;name.style.unityTextAlign=TextAnchor.MiddleLeft;name.style.borderTopWidth=name.style.borderRightWidth=name.style.borderBottomWidth=0;name.style.borderLeftWidth=3;name.tooltip=SpectatorName(player);row.Add(name);
                row.RegisterCallback<ClickEvent>(e=>{var target=e.target as VisualElement;for(var at=target;at!=null&&at!=row;at=at.parent)if(at.focusable)return;SetSpectatorPerspective(player.Owner);});
                row.Add(SpectatorCell("",SpectatorCreditsWidth));row.Add(SpectatorCell("",SpectatorArmyWidth));row.Add(SpectatorCell("",SpectatorLossWidth));row.Add(SpectatorIcons(SpectatorIconColumnWidth));row.Add(SpectatorIcons(SpectatorIconColumnWidth));var upgrades=SpectatorIcons(SpectatorUpgradesWidth);upgrades.style.flexWrap=Wrap.Wrap;row.Add(upgrades);row.Add(CreateSpectatorEscalation());}
                row.style.display=teamsOnly||spectatorCollapsedTeams.Contains(SpectatorTeam(player))
                    ?DisplayStyle.None:DisplayStyle.Flex;
                if(teamsOnly)continue;
                UpdateSpectatorEscalation(row[7],player.Orbital);
                name=(Button)row[0];name.text=SpectatorName(player);name.style.backgroundColor=spectatorPerspective==player.Owner?new Color(1,1,1,.08f):Color.clear;name.style.color=name.style.borderLeftColor=SpectatorPaint(player.Owner);((Label)row[1]).text=player.Credits+" +"+player.IncomePerSecond.ToString("0.#")+"/с";((Label)row[2]).text=player.Population.Living+"/"+player.Population.Capacity;
                ((Label)row[SpectatorLossColumn]).text = FormatSpectatorLoss(spectatorFrame.LossCost(player.Owner));
                UpdateSpectatorUnits(row[4],player);
                UpdateSpectatorProduction(row[5],player);
                UpdateSpectatorUpgrades(row[6],player);
            }
            foreach(var team in players.GroupBy(SpectatorTeam))
            {
                var shade=shades[Array.IndexOf(teams,team.Key)];
                UpdateSpectatorTeamTotal(team,shade);
            }
            FitSpectatorNameColumn();
        }
        private void UpdateSpectatorTeamTotal(IGrouping<int,PlayableSnapshot> team,Color shade)
        {
            var id="spectator-team-total-"+team.Key;
            var row=spectatorRows.Q<Button>(id);
            bool teamsOnly=spectatorTableMode==SpectatorTableMode.Teams;
            bool multiple=team.Skip(1).Any();
            string teamName="Team "+team.Key;
            if(row==null&&!teamsOnly&&!multiple)return;
            if(row==null)
            {
                var players=team.Select(player=>spectatorRowCache[player.OwnerId]).ToArray();
                var title=SpectatorCell(teamName,SpectatorNameWidth);
                var header=new Button{name=id};
                header.style.flexDirection=FlexDirection.Row;
                header.style.alignItems=Align.Center;
                header.style.height=24;
                header.style.flexShrink=0;
                header.style.marginLeft=header.style.marginRight=header.style.marginTop=header.style.marginBottom=0;
                header.style.paddingLeft=header.style.paddingRight=header.style.paddingTop=header.style.paddingBottom=0;
                header.style.borderLeftWidth=header.style.borderRightWidth=header.style.borderBottomWidth=0;
                header.style.borderTopWidth=1;
                header.style.borderTopColor=new Color(Ink.r,Ink.g,Ink.b,.35f);
                header.style.backgroundColor=Color.Lerp(shade,Ink,.08f);
                header.style.color=Ink;
                header.style.unityFontStyleAndWeight=FontStyle.Bold;
                header.Add(title);
                header.Add(SpectatorCell("",SpectatorCreditsWidth));
                header.Add(SpectatorCell("",SpectatorArmyWidth));
                header.Add(SpectatorCell("",SpectatorLossWidth));
                foreach(var cell in header.Children())cell.pickingMode=PickingMode.Ignore;
                header.clicked+=()=>
                {
                    if(spectatorTableMode!=SpectatorTableMode.Players||!multiple)return;
                    bool collapsed=spectatorCollapsedTeams.Add(team.Key);
                    if(!collapsed)spectatorCollapsedTeams.Remove(team.Key);
                    foreach(var player in players)player.style.display=collapsed?DisplayStyle.None:DisplayStyle.Flex;
                    SetSpectatorTeamHeader(header,teamName,interactive:true,collapsed:collapsed);
                    if(collapsed)spectatorTooltip.style.display=DisplayStyle.None;
                    UpdateSpectatorTableViewport();
                };
                spectatorRows.Insert(spectatorRows.IndexOf(players[0]),header);
                row=header;
            }

            row.style.display=teamsOnly||multiple?DisplayStyle.Flex:DisplayStyle.None;
            SetSpectatorTeamHeader(row,teamName,interactive:!teamsOnly&&multiple,collapsed:spectatorCollapsedTeams.Contains(team.Key));
            ((Label)row[0]).style.color=UsesSpectatorTeamColors?MatchMapPaint(team.First().Owner):Ink;
            var active=team.Where(player=>!player.OwnerEliminated);
            var income=active.Sum(player=>player.IncomePerSecond);
            var living=active.Sum(player=>player.Population.Living);
            var capacity=active.Sum(player=>player.Population.Capacity);
            ((Label)row[1]).text="+"+income.ToString("0.#")+"/с";
            ((Label)row[2]).text=living+"/"+capacity;
            ((Label)row[SpectatorLossColumn]).text = FormatSpectatorLoss(
                spectatorFrame.LossCost(team.First().Owner).HasValue ? team.Sum(player => spectatorFrame.LossCost(player.Owner).Value) : null);
        }
        private static string FormatSpectatorLoss(long? cost) => cost?.ToString() ?? "—";

        private static void SetSpectatorTeamHeader(Button header,string teamName,bool interactive,bool collapsed)
        {
            header.focusable=interactive;
            header.pickingMode=interactive?PickingMode.Position:PickingMode.Ignore;
            ((Label)header[0]).text=interactive?(collapsed?"▸ ":"▾ ")+teamName:teamName;
            header.tooltip=interactive?(collapsed?"Раскрыть игроков команды":"Свернуть игроков команды"):"";
        }
    }
}
