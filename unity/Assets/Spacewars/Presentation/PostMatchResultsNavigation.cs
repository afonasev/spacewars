using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    // Only the active menu scope consumes these hooks; the caller retains device ownership.
    public interface INativeMenuScope
    {
        bool Move(Vector2 direction);
        bool Submit(VisualElement focused);
        bool Cancel(bool gamepadBack = false);
        bool ReadGamepad(Gamepad pad,float now);
        bool IncludesControl(VisualElement control);
        string Hints(Gamepad pad);
    }
    public sealed partial class PostMatchResultsView
    {
        private bool inspecting,usingPad;
        private NativeControllerGlyph shoulderLeft, shoulderRight, menuExitGlyph;
        private Gamepad hintPad;
        private float lastPadTime,nextEventAt;
        private int selectedStack=-1;
        bool INativeMenuScope.IncludesControl(VisualElement control)
        {
            if(popup!=null)return popup.Contains(control)&&control.GetFirstAncestorOfType<OrbitalGlyph>()==null&&control.parent?.ClassListContains("result-focusable")!=true;
            return inspecting||!control.ClassListContains("result-event-marker");
        }
        bool INativeMenuScope.Move(Vector2 direction)
        {
            if(popup!=null)return false;
            if(!inspecting)return false;
            if(direction.y!=0)
            {
                activeGraphIndex=(Math.Max(0,activeGraphIndex)+(direction.y>0?graphs.Count-1:1))%graphs.Count;
                selectedStack=-1;FocusInspectedGraph();return true;
            }
            StepEvent(direction.x<0?-1:1);return true;
        }
        private void FocusInspectedGraph()
        {
            var chart=graphs[activeGraphIndex];
            chart.Focus();
            graphScroll.ScrollTo(chart.parent.parent);
            InspectTime(cursorTime);
        }

        private void StepEvent(int direction)
        {
            var chart=graphs[Math.Max(0,activeGraphIndex)];var stacks=chart.Stacks.OrderBy(s=>s.Time).ThenBy(s=>s.Facts[0].Sequence).ToArray();
            if(stacks.Length==0){InspectTime(cursorTime+direction);return;}
            int next=direction>0?Array.FindIndex(stacks,s=>s.Time>cursorTime+1e-6):Array.FindLastIndex(stacks,s=>s.Time<cursorTime-1e-6);
            // Select separately even when several stacks share exactly the same timestamp.
            if(selectedStack>=0&&selectedStack<stacks.Length)next=Mathf.Clamp(selectedStack+direction,0,stacks.Length-1);
            if(next<0)next=direction>0?stacks.Length-1:0;selectedStack=next;InspectTime(stacks[next].Time);stacks[next].Anchor.Focus();
        }
        bool INativeMenuScope.Submit(VisualElement focused)
        {
            if(focused?.userData is Action action){action();return true;}
            int graph=graphs.FindIndex(g=>g==focused);
            if(graph<0)return false;
            if(!inspecting){inspecting=true;activeGraphIndex=graph;selectedStack=-1;FocusInspectedGraph();return true;}
            var stack=graphs[activeGraphIndex].Stacks.OrderBy(s=>Math.Abs(s.Time-cursorTime)).ThenBy(s=>s.Facts[0].Sequence).FirstOrDefault();
            if(stack!=null)OpenEvents(stack.Anchor,stack.Facts);return true;
        }
        bool INativeMenuScope.Cancel(bool gamepadBack)
        {
            if(popup!=null){CloseDetails(true);return true;}
            if(inspecting){inspecting=false;selectedStack=-1;graphTip.style.display=DisplayStyle.None;if(activeGraphIndex>=0&&activeGraphIndex<graphs.Count)graphs[activeGraphIndex].Focus();return true;}
            if (!gamepadBack || menuExit == null) return false;

            menuExit();
            return true;
        }
        bool INativeMenuScope.ReadGamepad(Gamepad pad,float now)
        {
            float dt=lastPadTime>0?Mathf.Clamp(now-lastPadTime,0,.1f):0;lastPadTime=now;
            if(pad.leftShoulder.wasPressedThisFrame||pad.rightShoulder.wasPressedThisFrame)
            {
                usingPad=true;int next=(SelectedTab+(pad.rightShoulder.wasPressedThisFrame?1:2))%3;ShowTab(next);
                VisualElement preferred=rememberedFocus.TryGetValue(next,out var id)?Root.Q(id):null;(preferred??tabs[next]).Focus();return true;
            }
            if(pad.rightStick.ReadValue().sqrMagnitude>.08f)
            {
                usingPad=true;var focused=Root.focusController?.focusedElement as VisualElement;
                var axis=pad.rightStick.ReadValue();
                var scroll=popupScroll??focused?.GetFirstAncestorOfType<ScrollView>()??focused?.parent?.Q<ScrollView>()??content.Q<ScrollView>();
                if(Mathf.Abs(axis.y)>Mathf.Abs(axis.x)&&descriptionScroll!=null&&descriptionScroll.verticalScroller.highValue>0)
                    scroll=descriptionScroll;
                if(scroll!=null){scroll.scrollOffset=new Vector2(Mathf.Clamp(scroll.scrollOffset.x+axis.x*dt*420,0,Math.Max(0,scroll.horizontalScroller.highValue)),Mathf.Clamp(scroll.scrollOffset.y-axis.y*dt*420,0,Math.Max(0,scroll.verticalScroller.highValue)));}
            }
            if(!inspecting||popup!=null)return false;
            var stick=pad.leftStick.ReadValue();if(Math.Abs(stick.x)>.2f){selectedStack=-1;InspectTime(cursorTime+stick.x*dt*Math.Max(1,Result.Duration/8));}
            Vector2 dpad=pad.dpad.ReadValue();
            if(dpad.sqrMagnitude>.2f&&now>=nextEventAt){((INativeMenuScope)this).Move(dpad);nextEventAt=now+.18f;}
            return true;
        }
        string INativeMenuScope.Hints(Gamepad pad)
        {
            usingPad = true;
            SetShortcutHints(true, pad);
            return "";
        }

        public void HideGamepadHints()
        {
            usingPad = false;
            SetShortcutHints(false, null);
        }

        private void SetShortcutHints(bool visible, Gamepad pad)
        {
            hintPad = pad;
            tabs[0].Q("result-shoulder-left").style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            tabs[2].Q("result-shoulder-right").style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            shoulderLeft.SetMenuVisibility(visible, pad);
            shoulderRight.SetMenuVisibility(visible, pad);
            tabs[0].style.paddingLeft = visible ? 44 : 12;
            tabs[2].style.paddingRight = visible ? 44 : 12;

            bool showExit = visible && menuExit != null && popup == null && !inspecting;
            menuButton.Q("result-exit-shortcut").style.display = showExit ? DisplayStyle.Flex : DisplayStyle.None;
            menuExitGlyph.SetMenuVisibility(showExit, pad);
            const int shortcutPadding = 43;
            menuButton.style.paddingRight = showExit ? shortcutPadding : 8;
            if (showExit)
            {
                float captionWidth = menuButton.MeasureTextSize(menuButton.text, 0, VisualElement.MeasureMode.Undefined,
                    0, VisualElement.MeasureMode.Undefined).x;
                menuButton.style.minWidth = Mathf.Ceil(menuButton.style.paddingLeft.value.value + captionWidth + shortcutPadding + 2);
            }
            else menuButton.style.minWidth = StyleKeyword.Null;
        }
    }
}
