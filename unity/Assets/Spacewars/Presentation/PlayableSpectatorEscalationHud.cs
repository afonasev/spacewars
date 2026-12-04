using System;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private PlayableProfile spectatorEscalationDataProfile;
        private PlayableProfileData spectatorEscalationData;
        private void UpdateSpectatorTableViewport()
        {
            if(spectatorTableScroll==null||!(root.resolvedStyle.width>0))return;

            const float gutter=8;
            const float gap=6;
            float width=root.resolvedStyle.width;
            float rightEdge=width-gutter;
            if(spectatorPerspective.HasValue)rightEdge-=Mathf.Max(0,top.resolvedStyle.width)+gutter;
            float maxWidth=Mathf.Max(220,rightEdge-gutter);
            float scale=(ownedPanelSettings??localCoordinator?.ownedPanelSettings)?.scale??1f;
            if(width*scale>=1600)maxWidth=Mathf.Min(maxWidth,Mathf.Floor(width*.49f));

            float tableTop=gutter;
            if(localHumanCount==1&&dominationFlag!=null)
            {
                var flagLeft=new Length(50,LengthUnit.Percent);
                if(spectatorPanel.style.display.value!=DisplayStyle.None&&dominationFlag.style.display.value!=DisplayStyle.None)
                {
                    float flagWidth=dominationFlag.style.width.value.value;
                    float center=width*.5f;
                    float rightmostCenter=Mathf.Min(center+flagWidth*1.5f,rightEdge-flagWidth*.5f);
                    float widthBesideFlag=rightmostCenter-flagWidth*.5f-gap-gutter;
                    float controlsWidth=SpectatorControlsWidth+
                        (NativeDevicePreferences.ShowFps||NativeDevicePreferences.ShowTps?SpectatorDiagnosticsWidth:0);

                    float widthBeforeCenteredFlag=center-flagWidth*.5f-gap-gutter;
                    if(spectatorTableMode==SpectatorTableMode.Collapsed&&
                        Mathf.Min(maxWidth,widthBeforeCenteredFlag)>=SpectatorPrimaryControlsWidth+SpectatorColorCounterWidth)
                    {
                        maxWidth=Mathf.Min(maxWidth,widthBeforeCenteredFlag);
                    }
                    else if(rightmostCenter>=center&&Mathf.Min(maxWidth,widthBesideFlag)>=controlsWidth)
                    {
                        maxWidth=Mathf.Min(maxWidth,widthBesideFlag);
                        float tableRight=gutter+Mathf.Min(spectatorPanel.style.width.value.value,maxWidth);
                        float shiftedCenter=Mathf.Max(center,tableRight+gap+flagWidth*.5f);
                        if(shiftedCenter>center)flagLeft=new Length(shiftedCenter);
                    }
                    else
                    {
                        tableTop=dominationFlag.style.height.value.value+gutter;
                    }
                }
                dominationFlag.style.left=flagLeft;
            }

            spectatorPanel.style.top=tableTop;
            spectatorPanel.style.maxWidth=maxWidth;
            LayoutSpectatorColorButton(Mathf.Min(maxWidth,spectatorPanel.style.width.value.value));
            bool overflow=spectatorTable.style.width.value.value>maxWidth;
            spectatorTableScroll.horizontalScrollerVisibility=overflow?ScrollerVisibility.AlwaysVisible:ScrollerVisibility.Hidden;
            float visibleRowsHeight=spectatorRows.Children()
                .Where(row=>row.style.display.value!=DisplayStyle.None)
                .Sum(row=>row.style.height.value.value);
            float totalHeight=spectatorHead.style.height.value.value+visibleRowsHeight+
                (overflow?spectatorTableScroll.horizontalScroller.style.height.value.value:0);
            float bottom=root.resolvedStyle.height;
            var mapFrame=compactMap?.parent;
            if(mapFrame!=null&&mapFrame.resolvedStyle.display!=DisplayStyle.None&&mapFrame.worldBound.height>0)
            {
                var mapTop=root.WorldToLocal(mapFrame.worldBound.min);
                if(mapTop.y>tableTop&&mapTop.x<Mathf.Min(maxWidth,spectatorPanel.style.width.value.value)+gutter)
                    bottom=Mathf.Min(bottom,mapTop.y);
            }
            float availableHeight=bottom-tableTop-spectatorPrimaryControls.style.height.value.value-
                (spectatorColorControls.style.display.value==DisplayStyle.Flex?spectatorColorControls.resolvedStyle.height:0)-gutter;
            spectatorTableScroll.style.height=Mathf.Min(totalHeight,Mathf.Max(0,availableHeight));
            spectatorTableScroll.verticalScrollerVisibility=ScrollerVisibility.Auto;
        }
        private void RegisterSpectatorTooltip(VisualElement element)
        {
            element.focusable=true;
            element.RegisterCallback<PointerEnterEvent>(_=>ShowSpectatorTooltip(element));
            element.RegisterCallback<PointerLeaveEvent>(_=>spectatorTooltip.style.display=DisplayStyle.None);
            element.RegisterCallback<FocusInEvent>(_=>ShowSpectatorTooltip(element));
            element.RegisterCallback<FocusOutEvent>(_=>spectatorTooltip.style.display=DisplayStyle.None);
        }
        private VisualElement CreateSpectatorEscalation()
        {
            var cell=SpectatorIcons(SpectatorEscalationWidth);cell.name="spectator-escalation";cell.style.paddingLeft=4;
            var level=new VisualElement{name="spectator-escalation-level"};level.style.width=level.style.height=26;level.style.flexShrink=0;level.style.marginRight=4;RegisterSpectatorTooltip(level);cell.Add(level);
            var ring=new OrbitalProgressRing{name="spectator-escalation-progress",LineWidth=2};AbsoluteFill(ring);level.Add(ring);
            var text=new Label{name="spectator-escalation-number",pickingMode=PickingMode.Ignore};AbsoluteFill(text);text.style.unityTextAlign=TextAnchor.MiddleCenter;text.style.unityFontStyleAndWeight=FontStyle.Bold;text.style.marginLeft=text.style.marginRight=text.style.marginTop=text.style.marginBottom=0;text.style.paddingLeft=text.style.paddingRight=0;level.Add(text);
            var slots=new VisualElement{name="spectator-escalation-abilities"};slots.style.flexDirection=FlexDirection.Row;slots.style.flexShrink=0;cell.Add(slots);return cell;
        }
        private void UpdateSpectatorEscalation(VisualElement cell,OrbitalEscalationSnapshot state)
        {
            state=state??OrbitalEscalationSnapshot.Empty;
            bool max=state.IsMax;
            var level=cell[0];var ring=level.Q<OrbitalProgressRing>();ring.Fraction=max?1:(float)(state.Progress/Math.Max(1,state.Threshold));ring.Pending=state.PendingLevel>0;ring.Color=ring.Pending?Amber:Cyan;
            var number=level.Q<Label>();number.text=max?"MAX":state.Level.ToString();number.style.fontSize=max?8:12;number.style.color=ring.Pending?Amber:Ink;
            level.tooltip=(max?"MAX · максимальный уровень":"Эскалация · уровень "+state.Level+"\n"+state.Progress.ToString("0.##")+" / "+state.Threshold.ToString("0.##")+" до следующего уровня")+(state.PendingLevel>0?"\nОжидается выбор умения уровня "+state.PendingLevel:"");
            var slots=cell[1];string signature=string.Join(",",state.Abilities.Select(a=>a.Id));
            if(slots.userData as string!=signature)
            {
                slots.Clear();slots.userData=signature;
                foreach(var ability in state.Abilities)
                {
                    var tile=new VisualElement{name="spectator-ability-"+ability.Id};tile.style.width=tile.style.height=22;tile.style.flexShrink=0;tile.style.marginRight=2;tile.style.backgroundColor=PanelColor;tile.style.overflow=Overflow.Hidden;
                    tile.style.borderLeftWidth=tile.style.borderRightWidth=tile.style.borderTopWidth=tile.style.borderBottomWidth=1;RegisterSpectatorTooltip(tile);
                    var sweep=new OrbitalCooldownSweep{name="cooldown"};AbsoluteFill(sweep);tile.Add(sweep);
                    var art=new OrbitalPlaceholderImage(ability.Id){name="ability-artwork",pickingMode=PickingMode.Ignore};AbsoluteFill(art);tile.Add(art);
                    var seconds=new Label{name="seconds",pickingMode=PickingMode.Ignore};AbsoluteFill(seconds);seconds.style.unityTextAlign=TextAnchor.MiddleCenter;seconds.style.unityFontStyleAndWeight=FontStyle.Bold;seconds.style.fontSize=11;seconds.style.color=Ink;seconds.style.marginLeft=seconds.style.marginRight=seconds.style.marginTop=seconds.style.marginBottom=0;seconds.style.paddingLeft=seconds.style.paddingRight=0;tile.Add(seconds);slots.Add(tile);
                }
            }
            if(!ReferenceEquals(spectatorEscalationDataProfile,profile)){spectatorEscalationDataProfile=profile;spectatorEscalationData=profile.CopyData();}
            var data=spectatorEscalationData;
            for(int i=0;i<state.Abilities.Count;i++)
            {
                var ability=state.Abilities[i];var tile=slots[i];
                double remaining=ability.Remaining;
                // Older recorded frames may already contain the invalid timer from network deserialization.
                if(double.IsNaN(remaining)||double.IsInfinity(remaining))
                    remaining=ability.Recovery/(state.IsMax?data.orbitalFinalSpeed:1);
                double wait=Math.Max(remaining,state.CommonRemaining);bool cooling=wait>1e-9;
                var sweep=tile.Q<OrbitalCooldownSweep>();sweep.Fraction=(float)(remaining>=state.CommonRemaining?1-ability.Recovery/Math.Max(.001,ability.Duration):1-state.CommonRemaining/Math.Max(.001,data.orbitalCommonSeconds));sweep.style.display=cooling?DisplayStyle.Flex:DisplayStyle.None;
                var art=tile.Q<OrbitalPlaceholderImage>("ability-artwork");
                art.SetId(ability.Id,state.ReinforcementQuote.Kind);
                art.style.opacity=cooling?(float)data.orbitalUiCoolingArtworkOpacity:1;
                tile.Q<Label>("seconds").text=cooling?Math.Ceiling(wait).ToString():string.Empty;
                var edge=cooling?OrbitalTheme.Line:Cyan;tile.style.borderLeftColor=tile.style.borderRightColor=tile.style.borderTopColor=tile.style.borderBottomColor=edge;
                tile.tooltip=OrbitalAbilities.Name(ability.Id)+(cooling?" · перезарядка · "+Math.Ceiling(wait)+" с":" · готово");
            }
            if(spectatorTooltipTarget!=null&&spectatorTooltip.style.display.value==DisplayStyle.Flex&&cell.Contains(spectatorTooltipTarget))spectatorTooltip.text=spectatorTooltipTarget.tooltip;
        }
    }
}
