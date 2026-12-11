using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
namespace Spacewars.Input.Tests
{
    public sealed partial class OrdinaryLocalPadTests
    {
        [UnityTest] public IEnumerator SingleDetailsUseRosterRtBackAndStayLocal()
        {
            compactBases.Clear();yield return StartOrdinary(2);CompactContext(1,PlayableEntityKind.Tank,true);var first=Seats[0];var other=Seats[1];var pad=pads[0];
            Assert.AreEqual(DisplayStyle.None,Get<VisualElement>(first,"selectionStats").style.display.value);float zoom=Get<Camera>(first,"cameraView").orthographicSize;int receipts=Runtime.OfflineFrame.Receipts.Count;
            Press(pad.rightTrigger);InputSystem.Update();Call(first,"PollOrdinaryPad");
            Assert.False(Get<bool>(first,"orbitalOpen"),"RT expands details without opening orbital support");Assert.True(Get<bool>(first,"selectionRosterExpanded"));Assert.True(Get<bool>(first,"selectionRosterPadFocus"));Assert.False(Get<bool>(other,"selectionRosterExpanded"));Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>(first,"selectionStats").style.display.value);StringAssert.Contains("RT",Get<Button>(first,"selectionExpand").tooltip);
            Release(pad.rightTrigger);InputSystem.Update();Call(first,"PollOrdinaryPad");Press(pad.dpad.down);InputSystem.Update();Call(first,"PollOrdinaryPad");Assert.AreEqual(zoom,Get<Camera>(first,"cameraView").orthographicSize);Release(pad.dpad.down);InputSystem.Update();Call(first,"PollOrdinaryPad");
            Press(pad.buttonEast);InputSystem.Update();Call(first,"PollOrdinaryPad");Assert.False(Get<bool>(first,"selectionRosterPadFocus"));Assert.True(Get<bool>(first,"selectionRosterExpanded"),"B leaves details open, matching existing roster focus semantics");Release(pad.buttonEast);InputSystem.Update();Call(first,"PollOrdinaryPad");
            Press(pad.rightTrigger);InputSystem.Update();Call(first,"PollOrdinaryPad");Assert.False(Get<bool>(first,"selectionRosterExpanded"));Assert.AreEqual(DisplayStyle.None,Get<VisualElement>(first,"selectionStats").style.display.value);Release(pad.rightTrigger);InputSystem.Update();Call(first,"PollOrdinaryPad");
            Call(first,"ToggleSelectionRoster",false);Assert.True(Get<bool>(first,"selectionRosterExpanded"));CompactContext(2,reset:true);Selection(first).Clear();Selection(first).Add(20001);Call(first,"UpdateHud");Assert.False(Get<bool>(first,"selectionRosterExpanded"),"replacement starts collapsed");
            Assert.AreEqual(receipts,Runtime.OfflineFrame.Receipts.Count);Runtime.RequestStop();yield return Wait(()=>Runtime.IsStopped,"stop");
        }
        [UnityTest] public IEnumerator RtSingleDetailsKeepCameraPanAndZoom()=>RtCardKeepsStickMotion(1);
        [UnityTest] public IEnumerator RtGroupRosterKeepsCameraPanAndZoom()=>RtCardKeepsStickMotion(50);
        private IEnumerator RtCardKeepsStickMotion(int count)
        {
            compactBases.Clear();yield return StartOrdinary(2);CompactContext(count,reset:true);
            // The pad-only seat avoids unrelated keyboard-seat mouse edge panning.
            var seat=Seats[1];var other=Seats[0];var pad=pads[1];var camera=Get<Camera>(seat,"cameraView");
            var otherCamera=Get<Camera>(other,"cameraView").transform.position;var otherCursor=Get<Vector2>(other,"battleCursor");
            var selection=Selection(seat).ToArray();long sequence=Get<long>(seat,"sequence");float zoom=camera.orthographicSize;
            Press(pad.rightTrigger);InputSystem.Update();Call(seat,"PollOrdinaryPad");Release(pad.rightTrigger);InputSystem.Update();Call(seat,"PollOrdinaryPad");
            Assert.True(Get<bool>(seat,"selectionRosterPadFocus"));Assert.True(Get<bool>(seat,"selectionRosterExpanded"));
            var start=camera.transform.position;
            Set(pad.leftStick,Vector2.right);Set(pad.rightStick,Vector2.up);InputSystem.Update();
            for(int i=0;i<3;i++){yield return null;Call(seat,"PollOrdinaryPad");}
            Assert.Greater(Vector3.Distance(start,camera.transform.position),.01f,"LS must pan while RT card is focused");
            Assert.AreEqual(camera.pixelRect.center,Get<Vector2>(seat,"battleCursor"),"RT card preserves centered aim");
            Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>(seat,"battleCursorVisual").style.display.value,"center aim remains visible");
            Assert.True(Get<bool>(seat,"selectionRosterPadFocus"));Assert.Less(camera.orthographicSize,zoom,"RS still zooms while the card owns the buttons");
            CollectionAssert.AreEqual(selection,Selection(seat));Assert.AreEqual(sequence,Get<long>(seat,"sequence"));
            yield return Capture("rt-card-motion-"+count,()=>Call(seat,"PollOrdinaryPad"),1600,1000,captureChecks:()=>
            {
                Assert.True(Get<bool>(seat,"selectionRosterExpanded"));Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>(seat,"battleCursorVisual").style.display.value);
            },refreshWorld:false);
            // Keep both sticks held across B, its release gate, and the next field frame.
            start=camera.transform.position;Press(pad.buttonEast);InputSystem.Update();Call(seat,"PollOrdinaryPad");
            Assert.False(Get<bool>(seat,"selectionRosterPadFocus"));Release(pad.buttonEast);InputSystem.Update();Call(seat,"PollOrdinaryPad");
            for(int i=0;i<3;i++){yield return null;Call(seat,"PollOrdinaryPad");}
            Assert.Greater(Vector3.Distance(start,camera.transform.position),.01f,"closing must not wait for neutral sticks");
            Assert.False(Get<OfflinePadGestures>(seat,"battleGestures").Blocked,"real neutral buttons rearm field gestures even while panning");
            Assert.AreEqual(sequence,Get<long>(seat,"sequence"),"B/release cannot issue Stop or any field command");
            // Reopen then close with RT while the same sticks remain held.
            Press(pad.rightTrigger);InputSystem.Update();Call(seat,"PollOrdinaryPad");Release(pad.rightTrigger);InputSystem.Update();Call(seat,"PollOrdinaryPad");
            Assert.False(Get<bool>(seat,"selectionRosterExpanded"));start=camera.transform.position;
            for(int i=0;i<3;i++){yield return null;Call(seat,"PollOrdinaryPad");}
            Assert.Greater(Vector3.Distance(start,camera.transform.position),.01f);Assert.AreEqual(sequence,Get<long>(seat,"sequence"));
            Assert.AreEqual(otherCamera,Get<Camera>(other,"cameraView").transform.position);Assert.AreEqual(otherCursor,Get<Vector2>(other,"battleCursor"));
            // A real focus loss still cancels card ownership and preserves the
            // normal neutral-stick gate; it must not use the card-close shortcut.
            Press(pad.rightTrigger);InputSystem.Update();Call(seat,"PollOrdinaryPad");Release(pad.rightTrigger);InputSystem.Update();Call(seat,"PollOrdinaryPad");
            Assert.True(Get<bool>(seat,"selectionRosterPadFocus"));Put(seat,"localInputFocused",false);start=camera.transform.position;Call(seat,"PollOrdinaryPad");
            Assert.AreEqual(start,camera.transform.position);Assert.False(Get<bool>(seat,"selectionRosterPadFocus"));Assert.False(Get<bool>(seat,"selectionRosterReleaseGate"));
            Put(seat,"localInputFocused",true);Call(seat,"PollOrdinaryPad");Assert.AreEqual(start,camera.transform.position);Assert.True(Get<OfflinePadGestures>(seat,"battleGestures").Blocked);
            Set(pad.leftStick,Vector2.zero);Set(pad.rightStick,Vector2.zero);InputSystem.Update();Call(seat,"PollOrdinaryPad");
            Assert.False(Get<OfflinePadGestures>(seat,"battleGestures").Blocked);Assert.AreEqual(sequence,Get<long>(seat,"sequence"));
        }
        [UnityTest] public IEnumerator MouseUsesIconDirectlyAndLevelOpensOnlyPendingCards()
        {
            yield return StartMouseOrbital();
            var seat=Seats[0];var other=Seats[1];var selected=Selection(seat).ToArray();
            Assert.AreEqual(DisplayStyle.None,Get<Label>(seat,"orbitalLtHint").style.display.value);Assert.AreEqual(DisplayStyle.None,Get<Label>(seat,"orbitalXpTooltip").style.display.value);
            var level=Get<Button>(seat,"orbitalLevelButton");using(var enter=PointerEnterEvent.GetPooled()){enter.target=level;level.SendEvent(enter);}Call(seat,"UpdateOrbitalHud");Assert.AreEqual(DisplayStyle.Flex,Get<Label>(seat,"orbitalXpTooltip").style.display.value);StringAssert.Contains("0 / 1000",Get<Label>(seat,"orbitalXpTooltip").text);
            yield return Capture("floating-mouse-hover",()=>{Put(seat,"orbitalLevelHovered",true);Call(seat,"UpdateOrbitalHud");},1600,1000,captureChecks:()=>Inside(Get<VisualElement>(seat,"root").worldBound,Get<Label>(seat,"orbitalXpTooltip").worldBound,"XP tooltip"));
            using(var leave=PointerLeaveEvent.GetPooled()){leave.target=level;level.SendEvent(leave);}Call(seat,"UpdateOrbitalHud");Assert.AreEqual(DisplayStyle.None,Get<Label>(seat,"orbitalXpTooltip").style.display.value);
            var nav=Get<NativeMenuNavigation>(seat,"menuNavigation");nav.ActivateElement(Get<VisualElement>(seat,"orbitalSlots").Q<Button>("orbital-slot-1"));
            Assert.True(Get<bool>(seat,"scanTargeting"));Assert.Zero(Get<PlayableSnapshot>(seat,"view").Orbital.Abilities[0].Remaining,"choosing the icon only enters targeting");Call(seat,"ConfirmScan",new NavPoint(0,0),false);yield return Wait(()=>Get<PlayableSnapshot>(seat,"view").Orbital.Abilities[0].Remaining>0,"mouse use applied");Assert.False(Get<bool>(seat,"orbitalOpen"));CollectionAssert.AreEqual(selected,Selection(seat));Assert.AreEqual(0,Get<PlayableSnapshot>(other,"view").Orbital.Level);
            yield return Capture("floating-mouse-cooldown",captureWidth:1600,captureHeight:1000,captureChecks:()=>Assert.False(Get<bool>(seat,"orbitalOpen")));
            long sequence=Get<long>(seat,"sequence");nav.ActivateElement(Get<VisualElement>(seat,"orbitalSlots").Q<Button>("orbital-slot-1"));Assert.AreEqual(sequence,Get<long>(seat,"sequence"),"cooling click cannot submit another command");
            nav.ActivateElement(level);Assert.True(Get<bool>(seat,"orbitalOpen"));Assert.AreEqual(3,Get<VisualElement>(seat,"orbitalCards").childCount);Assert.AreEqual(DisplayStyle.None,Get<OrbitalBattleRing>(seat,"orbitalRing").style.display.value);Assert.AreEqual(DisplayStyle.None,Get<Button>(seat,"orbitalSwitch").style.display.value);
            yield return Capture("floating-mouse-cards",captureWidth:1600,captureHeight:1000,captureChecks:()=>Assert.AreEqual(DisplayStyle.None,Get<OrbitalBattleRing>(seat,"orbitalRing").style.display.value));
            nav.ActivateElement(Get<VisualElement>(seat,"orbitalCards").Q<Button>("orbital-card-3"));yield return Wait(()=>Get<PlayableSnapshot>(seat,"view").Orbital.Abilities.Count==2,"mouse choice applied");Assert.False(Get<bool>(seat,"orbitalOpen"));Assert.False((bool)Call(seat,"OpenOrbital",false),"mouse cannot open a wheel when no choice is pending");CollectionAssert.AreEqual(selected,Selection(seat));
            Runtime.RequestStop();yield return Wait(()=>Runtime.IsStopped,"stop");
        }

        [UnityTest] public IEnumerator MouseHoverShowsOrbitalAbilityState()
        {
            yield return StartMouseOrbital();
            var seat = Seats[0];
            var root = Get<VisualElement>(seat, "root");
            var slot = root.Q<Button>("orbital-slot-1");
            var tip = root.Q("orbital-ability-tooltip");
            var status = tip.Q<Label>("orbital-tooltip-status");
            void HoverAbility()
            {
                using var enter = PointerEnterEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = slot.worldBound.center });
                enter.target = slot;
                slot.SendEvent(enter);
                Call(seat, "UpdateOrbitalHud");
            }
            HoverAbility();
            Assert.AreEqual(DisplayStyle.Flex, tip.style.display.value);
            Assert.AreEqual(OrbitalAbilities.Name(1), tip.Q<Label>("orbital-tooltip-title").text);
            Assert.AreEqual("Готово", status.text);
            var data=Get<PlayableProfile>(seat,"profile").CopyData();
            var stats=tip.Q<Label>("orbital-tooltip-stats").text;
            StringAssert.Contains("Радиус: "+data.orbitalScanRadius.ToString("0.##")+" м",stats);
            StringAssert.Contains("Время: "+data.orbitalScanSeconds.ToString("0.##")+" с",stats);
            StringAssert.DoesNotContain("Откат",stats);
            yield return Capture("orbital-ability-hover", HoverAbility, 1600, 1000, captureChecks: () =>
            {
                Inside(root.worldBound, tip.worldBound, "ability tooltip");
                Assert.Greater(tip.worldBound.xMin, slot.worldBound.xMax);
                Assert.AreEqual(PickingMode.Ignore, tip.pickingMode);
                Assert.AreSame(slot, root.panel.Pick(slot.worldBound.center));
            });
            using (var leave = PointerLeaveEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = tip.worldBound.center }))
            {
                leave.target = slot;
                slot.SendEvent(leave);
            }
            Assert.AreEqual(DisplayStyle.None, tip.style.display.value);
            var nav = Get<NativeMenuNavigation>(seat, "menuNavigation");
            nav.ActivateElement(slot);
            HoverAbility();
            Assert.AreEqual("Выбор цели", status.text);
            Call(seat, "ConfirmScan", new NavPoint(0, 0), false);
            yield return Wait(() => Get<PlayableSnapshot>(seat, "view").Orbital.Abilities[0].Remaining > 0, "mouse use applied");
            HoverAbility();
            Assert.AreEqual(DisplayStyle.Flex, tip.style.display.value);
            Assert.AreEqual("Перезарядка",status.text);
            nav.ActivateElement(Get<Button>(seat, "orbitalLevelButton"));
            Assert.True(Get<bool>(seat, "orbitalOpen"));
            Assert.AreEqual(DisplayStyle.None, tip.style.display.value);
            Runtime.RequestStop();
            yield return Wait(() => Runtime.IsStopped, "stop");
        }

        [UnityTest] public IEnumerator MouseRightClickOffersReplacementAndKeepsPendingUnlock()
        {
            yield return StartMouseOrbital(withPendingUnlock:true);
            var seat=Seats[0];
            var other=Seats[1];
            var input=Get<PlayableInput>(seat,"input");
            var root=Get<VisualElement>(seat,"root");
            var nav=Get<NativeMenuNavigation>(seat,"menuNavigation");
            var initial=Get<PlayableSnapshot>(seat,"view").Orbital;
            int pending=initial.PendingLevel;
            Assert.AreEqual(2,pending);
            nav.ActivateElement(root.Q<Button>("orbital-slot-1"));
            Call(seat,"ConfirmScan",new NavPoint(0,0),false);
            yield return Wait(()=>Get<PlayableSnapshot>(seat,"view").Orbital.Abilities[0].Remaining>0,"scan cooldown");
            double before=Get<PlayableSnapshot>(seat,"view").Orbital.Abilities[0].Remaining;
            long sequence=Get<long>(seat,"sequence");

            void RightClickSlot()
            {
                var center=root.Q<Button>("orbital-slot-1").worldBound.center;
                float scale=host.GetComponent<UIDocument>().panelSettings.scale;
                var position=new Vector2(center.x*scale,Screen.height-center.y*scale);
                var mouse=input.AssignedMouse??Mouse.current;
                InputSystem.QueueStateEvent(mouse,new MouseState{position=position,buttons=2});
                InputSystem.QueueStateEvent(mouse,new MouseState{position=position});
                InputSystem.Update();
                input.Poll();
            }

            yield return null;
            RightClickSlot();
            Assert.True(Get<bool>(seat,"orbitalOpen"));
            Assert.False(Get<bool>(other,"orbitalOpen"));
            Assert.Null(root.Q("orbital-card-1"));
            Assert.NotNull(root.Q("orbital-card-2"));
            Assert.NotNull(root.Q("orbital-card-8"));
            Assert.That(root.Q<Label>("orbital-replacement-ready").text,Does.StartWith("Готовность через "));
            yield return Capture("orbital-replacement-mouse",captureWidth:1280,captureHeight:720,captureChecks:()=>
            {
                Inside(root.worldBound,root.Q("orbital-cards").worldBound,"replacement choices");
                Assert.False(root.Q("orbital-choice-details").worldBound.Overlaps(root.Q("orbital-controls").worldBound));
            });
            nav.ActivateElement(Get<Button>(seat,"orbitalClose"));
            Assert.False(Get<bool>(seat,"orbitalOpen"));
            Assert.AreEqual(sequence,Get<long>(seat,"sequence"),"cancellation sends no command");
            Assert.AreEqual(1,Get<PlayableSnapshot>(seat,"view").Orbital.Abilities[0].Id);
            Call(seat,"UpdateOrbitalHud");
            yield return null;

            RightClickSlot();
            nav.ActivateElement(root.Q<Button>("orbital-card-8"));
            yield return Wait(()=>Get<PlayableSnapshot>(seat,"view").Orbital.Abilities[0].Id==OrbitalAbilities.ControlHack&&
                !Get<bool>(seat,"orbitalOpen"),"mouse replacement applied");
            var result=Get<PlayableSnapshot>(seat,"view").Orbital;
            double incoming=OrbitalAbilities.Duration(OrbitalAbilities.ControlHack,Get<PlayableProfile>(seat,"profile").CopyData());
            Assert.Greater(result.Abilities[0].Remaining,incoming,"the scan's remaining cooldown carries over");
            Assert.LessOrEqual(result.Abilities[0].Remaining,incoming+before,"cancellation did not add a cooldown cycle");
            Assert.AreEqual(pending,result.PendingLevel);
            Assert.IsEmpty(Get<PlayableSnapshot>(other,"view").Orbital.Abilities);
            Runtime.RequestStop();
            yield return Wait(()=>Runtime.IsStopped,"stop");
        }

        [UnityTest] public IEnumerator PadShortXSwitchesPageAndHeldXReplacesInTheSameWheelSlot()
        {
            yield return StartOrdinary(2);
            var seat=Seats[1];
            var other=Seats[0];
            var pad=pads[1];
            var owner=Get<PlayableSnapshot>(seat,"view").Owner;
            Runtime.RequestPause(true);
            yield return Wait(()=>Runtime.Latest.Paused,"paused fixture setup");
            var domain=typeof(PlayableRuntime).GetField("domain",F).GetValue(Runtime);
            var type=domain.GetType();
            var data=Get<PlayableProfile>(seat,"profile").CopyData();
            double damage=OrbitalAbilities.Threshold(0,data)+OrbitalAbilities.Threshold(1,data);
            type.GetMethod("CreditOrbital",F).Invoke(domain,new object[]{(PlayableOwner?)owner,Get<PlayableSnapshot>(other,"view").Owner,damage});
            Assert.AreEqual(PlayableCommandStatus.Applied,type.GetMethod("ChooseOrbital",F).Invoke(domain,new object[]{owner,1}));
            Runtime.RequestPause(false);
            yield return Wait(()=>!Runtime.Latest.Paused&&Get<PlayableSnapshot>(seat,"view").Orbital.Abilities.Count==1,"seed published");

            void Poll(){InputSystem.Update();Call(seat,"PollOrbitalPad",pad);}
            void TapOrbital(UnityEngine.InputSystem.Controls.ButtonControl button){Press(button);Poll();Release(button);Poll();}
            TapOrbital(pad.leftTrigger);
            Assert.True(Get<bool>(seat,"orbitalShowChoices"));
            TapOrbital(pad.buttonWest);
            Assert.False(Get<bool>(seat,"orbitalShowChoices"));

            IEnumerator OpenReplacement()
            {
                Set(pad.leftStick,Vector2.up);
                Poll();
                Press(pad.buttonWest);
                Poll();
                float end=Time.realtimeSinceStartup+2;
                while(Get<int>(seat,"orbitalReplacementLevel")==0&&Time.realtimeSinceStartup<end)
                {
                    yield return null;
                    Poll();
                }
                Assert.AreEqual(1,Get<int>(seat,"orbitalReplacementLevel"));
                Release(pad.buttonWest);
                Set(pad.leftStick,Vector2.zero);
                Poll();
            }

            yield return OpenReplacement();
            long sequence=Get<long>(seat,"sequence");
            TapOrbital(pad.buttonEast);
            Assert.True(Get<bool>(seat,"orbitalOpen"));
            Assert.AreEqual(0,Get<int>(seat,"orbitalFocus"));
            Assert.AreEqual(sequence,Get<long>(seat,"sequence"));
            yield return OpenReplacement();
            TapOrbital(pad.buttonSouth);
            yield return Wait(()=>Get<PlayableSnapshot>(seat,"view").Orbital.Abilities[0].Id==2&&
                Get<int>(seat,"orbitalReplacementLevel")==0,"pad replacement applied");
            Assert.True(Get<bool>(seat,"orbitalOpen"));
            Assert.AreEqual(0,Get<int>(seat,"orbitalFocus"));
            Assert.False(Get<bool>(other,"orbitalOpen"));
            Assert.IsEmpty(Get<PlayableSnapshot>(other,"view").Orbital.Abilities);
            Runtime.RequestStop();
            yield return Wait(()=>Runtime.IsStopped,"stop");
        }

        private IEnumerator StartMouseOrbital(bool withPendingUnlock=false)
        {
            yield return StartOrdinary(2,configureRoster:d=>d.Participants[0].DeviceId=0);var seat=Seats[0];var other=Seats[1];var initial=Get<PlayableSnapshot>(seat,"view");
            Runtime.RequestPause(true);yield return Wait(()=>Runtime.Latest.Paused,"paused fixture setup");
            // Fixture initialization at the paused authority boundary. Real command execution below
            // uses the ordinary threaded runtime, not a substituted presentation snapshot.
            var domain=typeof(PlayableRuntime).GetField("domain",F).GetValue(Runtime);var type=domain.GetType();
            var data=Get<PlayableProfile>(seat,"profile").CopyData();
            double damage=withPendingUnlock?OrbitalAbilities.Threshold(0,data)+OrbitalAbilities.Threshold(1,data):750d;
            type.GetMethod("CreditOrbital",F).Invoke(domain,new object[]{(PlayableOwner?)initial.Owner,Get<PlayableSnapshot>(other,"view").Owner,damage});
            Assert.AreEqual(PlayableCommandStatus.Applied,type.GetMethod("ChooseOrbital",F).Invoke(domain,new object[]{initial.Owner,1}));
            Runtime.RequestPause(false);yield return Wait(()=>Get<PlayableSnapshot>(seat,"view").Orbital.Abilities.Count==1,"seed published");Call(seat,"UpdateOrbitalHud");
        }
    }
}
