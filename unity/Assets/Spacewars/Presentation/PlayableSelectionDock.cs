using System;
using System.Linq;
using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private RadialCardProfile selectionDockProfile;
        private VisualElement selectionGroupPanel,selectionSummary,selectionStats;
        private Label selectionGroupCount,selectionCost,selectionRosterHint;
        private Button selectionExpand;
        private VisualElement selectionExpandControl,selectionChevron;
        private Label selectionTriggerHint;
        private PlayableEntitySnapshot[] selectionDockUnits=Array.Empty<PlayableEntitySnapshot>();
        private bool selectionRosterExpanded,selectionRosterPadFocus,selectionRosterReleaseGate;
        private int selectionRosterFocusId,selectionRosterColumns=10;
        private string selectionMembership,selectionSummarySignature,selectionStatsSignature;
        private float selectionSummaryWidth;
        private readonly List<(Label Key,Label Value)> selectionStatCells=new();

        private void ConfigureSelectionDock()
        {
            selectionDockProfile=RadialCardProfile.Load();
            selectionCost=SelectionText("selection-cost");selectionCost.style.flexShrink=0;dockIdentity.Add(selectionCost);
            selectionStats=new VisualElement{name="selection-stats"};selectionStats.style.flexDirection=FlexDirection.Row;selectionStats.style.flexWrap=Wrap.Wrap;dockContents.Add(selectionStats);
            selectionGroupPanel=new VisualElement{name="selection-group-panel"};dockBody.Add(selectionGroupPanel);
            var header=new VisualElement{name="selection-group-header"};header.style.flexDirection=FlexDirection.Row;header.style.alignItems=Align.Center;selectionGroupPanel.Add(header);
            selectionGroupCount=SelectionText("selection-group-count");selectionGroupCount.style.flexGrow=1;header.Add(selectionGroupCount);
            selectionExpandControl=new VisualElement{name="selection-expand-control"};selectionExpandControl.style.flexDirection=FlexDirection.Row;selectionExpandControl.style.alignItems=Align.Center;selectionExpandControl.style.flexShrink=0;
            selectionTriggerHint=SelectionText("selection-trigger-hint");selectionTriggerHint.text="RT";selectionTriggerHint.style.color=Muted;selectionExpandControl.Add(selectionTriggerHint);
            selectionExpand=Button("",()=>ToggleSelectionRoster(false));selectionExpand.name="selection-expand";selectionExpand.tooltip="Развернуть состав · RT на геймпаде";
            selectionChevron=new VisualElement{name="selection-chevron",pickingMode=PickingMode.Ignore};selectionChevron.style.flexGrow=1;selectionChevron.generateVisualContent+=ctx=>{
                var painter=ctx.painter2D;var center=selectionChevron.contentRect.center;float half=selectionDockProfile.selectionFont/2;float direction=selectionRosterExpanded?-1:1;
                painter.strokeColor=Ink;painter.lineWidth=2;painter.BeginPath();painter.MoveTo(center+new Vector2(-half,direction*half/2));painter.LineTo(center-new Vector2(0,direction*half/2));painter.LineTo(center+new Vector2(half,direction*half/2));painter.Stroke();
            };selectionExpand.Add(selectionChevron);selectionExpandControl.Add(selectionExpand);header.Add(selectionExpandControl);
            selectionSummary=new VisualElement{name="selection-summary"};selectionSummary.style.flexDirection=FlexDirection.Row;selectionSummary.style.flexWrap=Wrap.Wrap;selectionGroupPanel.Add(selectionSummary);
            selectionGroupPanel.Add(selectionRoster);
            selectionRosterHint=SelectionText("selection-roster-hint");selectionRosterHint.text="Крестовина — выбор · A — юнит · B — назад";selectionGroupPanel.Add(selectionRosterHint);
            selectionGroupPanel.style.display=selectionStats.style.display=selectionCost.style.display=DisplayStyle.None;
        }
        private Label SelectionText(string name)
        {
            var l=new Label{name=name,pickingMode=PickingMode.Ignore};l.style.color=Ink;l.style.fontSize=selectionDockProfile.selectionFont;
            l.style.marginLeft=l.style.marginRight=l.style.marginTop=l.style.marginBottom=0;
            l.style.paddingLeft=l.style.paddingRight=l.style.paddingTop=l.style.paddingBottom=0;return l;
        }
        private void ToggleSelectionRoster(bool controller)
        {
            if(selectionDockUnits.Length<1&&inspectionEntityId==0)return;
            selectionRosterExpanded=!selectionRosterExpanded;selectionRosterPadFocus=controller&&selectionRosterExpanded&&!spectatorMode;
            selectionRosterFocusId=selectionDockUnits.Any(e=>e.Id==selectionRosterFocusId)?selectionRosterFocusId:selectionDockUnits.FirstOrDefault()?.Id??0;
            if(!selectionRosterPadFocus)root.Focus();
            UpdateSelectionRosterVisibility();LayoutBuildingDock(root.resolvedStyle.width);
        }
        private void EndSelectionRosterFocus()
        {
            if(!selectionRosterPadFocus)return;
            selectionRosterPadFocus=false;selectionRosterReleaseGate=true;root?.Focus();UpdateSelectionRosterVisibility();
        }
        private void SelectRosterUnit(int id,bool remove)
        {
            if(!selectionDockUnits.Any(e=>e.Id==id&&e.Health>0)||spectatorMode)return;
            runtime?.RecordHumanAction(LocalOwnerId);
            if(remove){selection.Remove(id);SelectionMarkerEvent();}
            else SetPadSelection(new[]{id});
            selectionRosterExpanded=false;EndSelectionRosterFocus();root.Focus();
        }
        private void RefreshSelectionDock(PlayableBuildingSnapshot building,PlayableEntitySnapshot[] units)
        {
            selectionDockUnits=building==null?units.Where(e=>e.Health>0).OrderBy(e=>e.Id).ToArray():Array.Empty<PlayableEntitySnapshot>();
            var ids=building!=null?"b"+building.Id:string.Join(",",selectionDockUnits.Select(e=>e.Id));
            if(ids!=selectionMembership)
            {
                // A subset caused by deaths retains expansion; an explicit replacement starts compact.
                bool deathsOnly=selectionMembership!=null&&selectionDockUnits.Length>1&&selectionDockUnits.All(e=>selectionMembership.Split(',').Contains(e.Id.ToString()));
                if(!deathsOnly){selectionRosterExpanded=spectatorMode&&inspectionEntityId!=0;EndSelectionRosterFocus();}
                selectionMembership=ids;
            }
            bool group=selectionDockUnits.Length>1,single=selectionDockUnits.Length==1;
            bool inspectedBuilding=building!=null&&inspectionEntityId!=0;
            if(!single&&!group&&!inspectedBuilding){selectionRosterExpanded=false;EndSelectionRosterFocus();}
            dockIdentity.style.display=group?DisplayStyle.None:DisplayStyle.Flex;
            selectionGroupPanel.style.display=group?DisplayStyle.Flex:DisplayStyle.None;
            contextStats.style.display=DisplayStyle.None;
            armyRegion.Q("context-health").style.display=building!=null?DisplayStyle.Flex:DisplayStyle.None;
            selectionStats.style.display=single&&selectionRosterExpanded?DisplayStyle.Flex:DisplayStyle.None;selectionCost.style.display=single&&selectionRosterExpanded?DisplayStyle.Flex:DisplayStyle.None;
            var expandParent=single||inspectedBuilding?dockIdentity:selectionGroupPanel.Q("selection-group-header");
            if(selectionExpandControl.parent!=expandParent)expandParent.Add(selectionExpandControl);
            selectionExpandControl.style.display=single||group||inspectedBuilding?DisplayStyle.Flex:DisplayStyle.None;
            var hintParent=single||inspectedBuilding?dockContents:selectionGroupPanel;if(selectionRosterHint.parent!=hintParent)hintParent.Add(selectionRosterHint);
            armyRegion.Q("context-health").style.display=building!=null||single?DisplayStyle.Flex:DisplayStyle.None;
            foreach(var id in selectionTiles.Keys.Where(id=>!selectionDockUnits.Any(e=>e.Id==id)).ToArray())
            {selectionTiles[id].RemoveFromHierarchy();selectionTiles.Remove(id);}
            if(group)
            {
                selectionGroupCount.text="ВЫБРАНО "+selectionDockUnits.Length;
                var groups=selectionDockUnits.GroupBy(e=>(e.Kind,e.Upgraded,e.RocketLauncher)).OrderBy(g=>RadialActionPresentation.UnitDisplayOrder(g.Key.Kind)).ThenBy(g=>g.Key.Upgraded).ToArray();
                string signature=UseDesktopConsole+"|"+string.Join(";",groups.Select(g=>g.Key+":"+g.Count()));
                if(signature!=selectionSummarySignature)
                {
                    selectionSummarySignature=signature;selectionSummary.Clear();selectionSummaryWidth=0;
                    foreach(var g in groups)
                    {
                        var item=new VisualElement{name="selection-type-"+g.Key.Kind+"-"+g.Key.Upgraded};item.style.flexDirection=FlexDirection.Row;item.style.alignItems=Align.Center;item.style.marginRight=selectionDockProfile.selectionGap*2;
                        item.tooltip=UnitName(g.Key.Kind)+(g.Key.Upgraded?" · улучшенный":"")+" × "+g.Count();
                        var art=new ModelPortrait("selection-type-portrait");art.Set(RadialActionPresentation.UnitArtwork(g.Key.Kind,g.Key.Upgraded,g.Key.RocketLauncher));art.style.width=art.style.height=selectionDockProfile.selectionIconSize;item.Add(art);
                        var count=SelectionText("selection-type-count");count.text=UseDesktopConsole?UnitName(g.Key.Kind)+" ×"+g.Count():g.Count().ToString();item.Add(count);selectionSummary.Add(item);
                        selectionSummaryWidth+=selectionDockProfile.selectionIconSize+count.text.Length*selectionDockProfile.selectionFont+selectionDockProfile.selectionGap*2;
                    }
                }
                foreach(var entity in selectionDockUnits)
                {
                    if(!selectionTiles.TryGetValue(entity.Id,out var tile))
                    {
                        int id=entity.Id;tile=Button("",()=>SelectRosterUnit(id,(input?.AssignedKeyboard??Keyboard.current)?.shiftKey.isPressed==true||(input?.AssignedKeyboard??Keyboard.current)?.ctrlKey.isPressed==true));tile.name="selection-unit-"+id;
                        var portrait=new ModelPortrait("selected-unit-portrait"){name="selected-unit-artwork"};portrait.style.position=Position.Absolute;portrait.style.left=portrait.style.right=portrait.style.top=0;portrait.style.bottom=5;tile.Add(portrait);
                        var hp=new VisualElement{name="unit-health",pickingMode=PickingMode.Ignore};hp.style.position=Position.Absolute;hp.style.left=2;hp.style.bottom=2;hp.style.height=2;hp.style.backgroundColor=Cyan;tile.Add(hp);
                        selectionRoster.Add(tile);selectionTiles.Add(id,tile);
                    }
                    tile.Q<ModelPortrait>().Set(RadialActionPresentation.UnitArtwork(entity.Kind,entity.Upgraded,entity.RocketLauncher));
                    tile.Q("unit-health").style.width=Length.Percent((float)(100*PlayableUnitRules.HealthRatio(profile,entity)));
                    tile.tooltip=PlayableMenuDescriptions.Unit(profile,entity.Kind,entity:entity,freeEconomy:provingGround!=null);
                }
                if(!selectionDockUnits.Any(e=>e.Id==selectionRosterFocusId))selectionRosterFocusId=selectionDockUnits[0].Id;
            }
            if(single)UpdateSelectionStats(selectionDockUnits[0]);
            else if(inspectedBuilding)UpdateInspectedBuildingStats(building);
            UpdateSelectionRosterVisibility();
        }
        private void UpdateSelectionStats(PlayableEntitySnapshot unit)
        {
            var description=PlayableMenuDescriptions.Unit(profile,unit.Kind,entity:unit,freeEconomy:provingGround!=null);
            selectionCost.text=provingGround!=null?"Бесплатно":"◆ "+PlayableUnitRules.Cost(profile,unit.Kind).ToString("0.##");
            UpdateSelectionStatCells(description,hideProduction:inspectionEntityId!=0);
        }

        private void UpdateInspectedBuildingStats(PlayableBuildingSnapshot building)
        {
            string description=PlayableMenuDescriptions.Building(profile,building.Kind,building.ModelUpgraded,
                freeEconomy:provingGround!=null,maxHealth:TerritoryRules.MaximumHealth(profile,building));
            var weapons=CompletedResearch(WeaponResearch(building.WeaponSystemsLevel));
            var defense=PlayableMenuDescriptions.DefenseStats(profile,building.Kind,weapons);
            if(defense.Length>0)description+="\n"+string.Join("\n",defense);
            UpdateSelectionStatCells(description);
        }

        private void UpdateSelectionStatCells(string description,bool hideProduction=false)
        {
            string signature=description+(hideProduction?"|inspect":"");
            if(signature==selectionStatsSignature)return;
            selectionStatsSignature=signature;
            var lines=description.Split('\n').Skip(2).Where(s=>!string.IsNullOrWhiteSpace(s)&&
                !s.StartsWith("Стоимость:")&&s!="Бесплатно"&&
                (!hideProduction||!s.StartsWith("Производство:"))).ToArray();
            while(selectionStatCells.Count<lines.Length)
            {
                var cell=new VisualElement{name="selection-stat"};cell.style.width=Length.Percent(50);cell.style.flexDirection=FlexDirection.Row;cell.style.alignItems=Align.Center;cell.style.paddingRight=selectionDockProfile.selectionGap;cell.style.borderBottomWidth=1;cell.style.borderBottomColor=OrbitalTheme.Line;
                var key=SelectionText("selection-stat-label");key.style.color=Muted;key.style.flexGrow=1;key.style.flexShrink=1;key.style.whiteSpace=WhiteSpace.Normal;key.style.marginRight=selectionDockProfile.selectionGap;
                var value=SelectionText("selection-stat-value");value.style.flexShrink=0;value.style.unityFontStyleAndWeight=FontStyle.Bold;cell.Add(key);cell.Add(value);selectionStats.Add(cell);selectionStatCells.Add((key,value));
            }
            for(int i=0;i<selectionStatCells.Count;i++)
            {
                var (key,value)=selectionStatCells[i];key.parent.style.display=i<lines.Length?DisplayStyle.Flex:DisplayStyle.None;if(i>=lines.Length)continue;
                string stat=lines[i];
                string detail=ArmourStat.Split(ref stat,out var armour,out var tooltip);
                var cell=key.parent;
                cell.Q("armour-tag")?.RemoveFromHierarchy();
                cell.style.width=Length.Percent(detail!=null?100:50);
                int split=stat.IndexOf(':');
                key.text=(split<0?stat:stat.Substring(0,split)).Replace("Урон за попадание","Урон").Replace("Дальность огня","Дальность");
                value.text=split<0?"":stat.Substring(split+1).Trim();
                if(detail!=null)ArmourStat.Append(cell,detail,armour,tooltip,selectionDockProfile.selectionFont);
            }
        }
        private void UpdateSelectionRosterVisibility()
        {
            if(selectionExpand==null)return;
            bool inspectedBuilding=inspectionEntityId!=0&&selectionDockUnits.Length==0;
            bool expanded=selectionRosterExpanded&&(selectionDockUnits.Length>0||inspectedBuilding),single=selectionDockUnits.Length==1;
            selectionRoster.style.display=expanded&&!single&&!inspectedBuilding?DisplayStyle.Flex:DisplayStyle.None;
            selectionStats.style.display=expanded&&(single||inspectedBuilding)?DisplayStyle.Flex:DisplayStyle.None;
            selectionCost.style.display=expanded&&single&&(inspectionEntityId==0||spectatorMode)?DisplayStyle.Flex:DisplayStyle.None;
            selectionChevron.MarkDirtyRepaint();selectionTriggerHint.text=NativeControllerGlyph.Symbol("RT",SeatPad);selectionTriggerHint.style.display=battleController&&SeatPad!=null?DisplayStyle.Flex:DisplayStyle.None;selectionExpand.tooltip=(expanded?"Свернуть":"Развернуть")+(single||inspectedBuilding?" подробности":" состав")+" · RT на геймпаде";
            selectionRosterHint.text=single||inspectedBuilding?(inspectionEntityId!=0?"RT — свернуть · B — закрыть осмотр":"RT — свернуть · B — назад"):"Крестовина — выбор · A — юнит · B — назад";
            selectionRosterHint.style.display=selectionRosterPadFocus?DisplayStyle.Flex:DisplayStyle.None;
            foreach(var pair in selectionTiles)
            {
                var color=selectionRosterPadFocus&&pair.Key==selectionRosterFocusId?Cyan:OrbitalTheme.Line;
                pair.Value.style.borderTopColor=pair.Value.style.borderBottomColor=pair.Value.style.borderLeftColor=pair.Value.style.borderRightColor=color;
            }
        }
        private void LayoutSelectionExpandControl()
        {
            var p=selectionDockProfile;
            selectionExpand.style.width=selectionExpand.style.minWidth=p.selectionIconSize;selectionExpand.style.height=selectionExpand.style.minHeight=p.selectionIconSize;
            selectionExpand.style.backgroundColor=Color.clear;selectionExpand.style.backgroundImage=StyleKeyword.None;
            selectionExpand.style.borderLeftWidth=selectionExpand.style.borderRightWidth=selectionExpand.style.borderTopWidth=selectionExpand.style.borderBottomWidth=0;
            selectionExpand.style.marginRight=0;selectionTriggerHint.style.fontSize=p.selectionFont;selectionTriggerHint.style.marginLeft=p.selectionGap;
            selectionExpand.style.marginLeft=p.selectionGap;selectionExpand.style.marginTop=selectionExpand.style.marginBottom=0;
            selectionExpand.style.paddingLeft=selectionExpand.style.paddingRight=selectionExpand.style.paddingTop=selectionExpand.style.paddingBottom=0;selectionExpand.style.whiteSpace=WhiteSpace.NoWrap;selectionExpand.style.fontSize=p.selectionFont+4;
        }

        private void LayoutUnitSelectionDock(float available)
        {
            var p=selectionDockProfile;bool group=selectionDockUnits.Length>1;
            float grid=p.selectionColumns*(p.selectionTileWidth+p.selectionGap);
            float desired=group?(selectionRosterExpanded?Mathf.Max(grid,selectionSummaryWidth):Mathf.Max(p.dockActiveWidth,selectionSummaryWidth))+p.dockPadding*2:selectionRosterExpanded?p.selectionWidth:p.dockActiveWidth+p.selectionIconSize*(battleController?3:2)+p.dockPadding*2;
            armyRegion.style.width=Mathf.Min(desired,available);dockPortrait.style.width=dockPortrait.style.height=p.selectionIconSize;
            bool compactSingle=!group&&!selectionRosterExpanded;
            armyRegion.style.height=StyleKeyword.Auto;armyRegion.style.minHeight=0;dockBody.style.flexGrow=0;dockContents.style.flexGrow=selectionRosterExpanded?1:0;
            armyRegion.style.paddingTop=armyRegion.style.paddingBottom=compactSingle?p.selectionGap*2:p.dockPadding;
            dockIdentity.style.marginBottom=compactSingle?0:p.selectionGap;selectionLabel.style.minHeight=0;
            var health=armyRegion.Q("context-health");health.style.width=StyleKeyword.Auto;health.style.flexWrap=Wrap.NoWrap;health[0].style.flexGrow=1;health[0].style.minWidth=0;
            contextHealthText.style.width=StyleKeyword.Auto;contextHealthText.style.marginLeft=p.selectionGap;contextHealthText.style.marginTop=0;
            dockContents.style.display=group||!selectionRosterExpanded?DisplayStyle.None:DisplayStyle.Flex;
            selectionRoster.style.marginTop=p.selectionGap;selectionSummary.style.marginTop=p.selectionGap;
            selectionGroupCount.style.fontSize=selectionCost.style.fontSize=selectionRosterHint.style.fontSize=p.selectionFont;
            foreach(var label in selectionSummary.Query<Label>().ToList())label.style.fontSize=p.selectionFont+2;
            foreach(var pair in selectionStatCells){pair.Key.style.fontSize=pair.Value.style.fontSize=p.selectionFont;pair.Key.parent.style.minHeight=p.selectionRowHeight;}
            selectionRosterColumns=Mathf.Max(1,Mathf.Min((int)p.selectionColumns,Mathf.FloorToInt((Mathf.Min(desired,available)-p.dockPadding*2)/(p.selectionTileWidth+p.selectionGap))));
            foreach(var tile in selectionTiles.Values)
            {
                tile.style.width=tile.style.minWidth=tile.style.maxWidth=p.selectionTileWidth;tile.style.height=tile.style.minHeight=tile.style.maxHeight=p.selectionTileHeight;
                tile.style.paddingLeft=tile.style.paddingRight=tile.style.paddingTop=tile.style.paddingBottom=0;
                tile.style.marginLeft=tile.style.marginTop=0;tile.style.marginRight=tile.style.marginBottom=p.selectionGap;
                tile.style.flexShrink=0;tile.style.flexGrow=0;
            }
        }
        private bool PollSelectionRosterPad(Gamepad pad)
        {
            bool unavailable=spectatorMode||mapOpen||inLobby||preparing||paused||restarting||quitting||ResultsVisible||view?.Outcome!=PlayableMatchOutcome.Playing||PadAuxiliaryWheel||signalWheelOpen;
            if(unavailable){EndSelectionRosterFocus();selectionRosterReleaseGate=false;return false;}
            if(selectionRosterReleaseGate)
            {
                battleGestures.Cancel();
                if(OrdinaryPadButtonMask(pad)==0&&!pad.rightTrigger.isPressed&&pad.dpad.ReadValue()==Vector2.zero)
                {
                    selectionRosterReleaseGate=false;
                    // Buttons are genuinely neutral; stick motion was never owned by
                    // the card, so it must not require an extra neutral-stick frame.
                    battleGestures.StepDetailed(Time.unscaledTimeAsDouble*1000,0,true,true,battleInputProfile);
                }
                return true;
            }
            if(pad.rightTrigger.wasPressedThisFrame&&(selectionDockUnits.Length>0||inspectionEntityId!=0))
            {
                battleController=true;battleGestures.Cancel();ToggleSelectionRoster(true);
                if(!selectionRosterPadFocus)selectionRosterReleaseGate=true;return true;
            }
            if(!selectionRosterPadFocus)return false;
            if(selectionDockUnits.Length<1&&inspectionEntityId==0){EndSelectionRosterFocus();return true;}
            battleController=true;battleGestures.Cancel();
            if(pad.startButton.wasPressedThisFrame){EndSelectionRosterFocus();if(localCoordinator!=null)localCoordinator.PauseFrom(this,true);else PauseFrom(this,true);return true;}
            if(pad.buttonEast.wasPressedThisFrame){EndSelectionRosterFocus();return true;}
            if(selectionDockUnits.Length<=1)return true;
            int index=Array.FindIndex(selectionDockUnits,e=>e.Id==selectionRosterFocusId);if(index<0)index=0;
            int delta=pad.dpad.right.wasPressedThisFrame?1:pad.dpad.left.wasPressedThisFrame?-1:pad.dpad.down.wasPressedThisFrame?selectionRosterColumns:pad.dpad.up.wasPressedThisFrame?-selectionRosterColumns:0;
            index=Mathf.Clamp(index+delta,0,selectionDockUnits.Length-1);selectionRosterFocusId=selectionDockUnits[index].Id;UpdateSelectionRosterVisibility();
            if(pad.buttonSouth.wasPressedThisFrame)SelectRosterUnit(selectionRosterFocusId,false);
            return true;
        }
    }
}
