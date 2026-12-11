using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
namespace Spacewars.Input.Tests
{
    public sealed partial class OrdinaryLocalPadTests
    {
        private float RadialHoldWait(PlayableBootstrap seat)=>(float)Get<NativeLocalInputProfile>(seat,"battleInputProfile").RadialHoldMs/1000f+.05f;
        [UnityTest] public IEnumerator RbAddsWithAAndRemovesWithXWithoutChangingOtherSeats()
        {
            yield return StartOrdinary(2,false,true);
            var seat=Seats[0];var other=Seats[1];var pad=pads[0];var v=Get<PlayableSnapshot>(seat,"view");
            float radialWait=RadialHoldWait(seat);
            var ids=v.Entities.Where(e=>e.Owner==v.Owner).Select(e=>e.Id).Take(1).ToArray();Assert.AreEqual(1,ids.Length);
            var groups=Get<KeyboardControlGroups>(seat,"keyboardGroups");var entities=(KeyboardSelectable[])Call(seat,"KeyboardEntities");
            var otherBefore=Selection(other).ToArray();long sequence=Get<long>(seat,"sequence");
            Selection(seat).Clear();Selection(seat).Add(ids[0]);Call(app,"UpdateFrame");
            ButtonFrame(pad,pad.rightShoulder,true);Assert.AreEqual("groupWheel",Get<OfflinePadGestures>(seat,"battleGestures").Mode);
            Set(pad.leftStick,Vector2.up);InputSystem.Update();Call(app,"UpdateFrame");yield return new WaitForSecondsRealtime(radialWait);Call(app,"UpdateFrame");
            Assert.IsEmpty(groups.Members(1,entities),"RB only opens the wheel");
            ButtonFrame(pad,pad.buttonSouth,true);yield return new WaitForSecondsRealtime(radialWait);Call(app,"UpdateFrame");
            Assert.IsEmpty(groups.Members(1,entities),"release of A confirms the hold");ButtonFrame(pad,pad.buttonSouth,false);
            CollectionAssert.AreEqual(new[]{ids[0]},groups.Members(1,entities));ButtonFrame(pad,pad.rightShoulder,false);Set(pad.leftStick,Vector2.zero);InputSystem.Update();Call(app,"UpdateFrame");
            var building=v.Buildings.First(b=>b.Owner==v.Owner&&b.Health>0);
            groups.Apply(1,true,0,new[]{building.Id},entities,300,out _);
            Selection(seat).Clear();Selection(seat).Add(ids[0]);Call(app,"UpdateFrame");ButtonFrame(pad,pad.rightShoulder,true);Set(pad.leftStick,Vector2.up);InputSystem.Update();Call(app,"UpdateFrame");
            yield return new WaitForSecondsRealtime(radialWait);Call(app,"UpdateFrame");
            yield return Capture("rb-group-actions",captureWidth:1600,captureHeight:1000,captureChecks:()=>
            {
                var ring=Get<OrbitalBattleRing>(seat,"padAuxiliaryRing");Inside(Get<VisualElement>(seat,"root").worldBound,ring.Q<RadialActionCard>().worldBound,"group action card");
                Assert.True(ring.Query<Label>().ToList().Any(l=>l.text=="Удержать — добавить выбранных (1)"));
                Assert.False(ring.Query<Label>().ToList().Any(l=>l.text.StartsWith("Добавить +")));Assert.True(ring.Query<Label>().ToList().Any(l=>l.text=="Выбрать"));Assert.False(ring.Query<Label>().ToList().Any(l=>l.text.Contains("RT")));
            });
            Tap(pad,pad.buttonWest);
            CollectionAssert.AreEqual(new[]{building.Id},groups.Members(1,entities),"Short X leaves an eligible addition untouched");
            ButtonFrame(pad,pad.buttonSouth,true);
            yield return new WaitForSecondsRealtime(radialWait);Call(app,"UpdateFrame");
            CollectionAssert.AreEqual(new[]{building.Id},groups.Members(1,entities),"A adds on release");
            ButtonFrame(pad,pad.buttonSouth,false);
            CollectionAssert.AreEquivalent(ids,groups.Members(1,entities));CollectionAssert.AreEqual(new[]{ids[0]},Selection(seat));
            ButtonFrame(pad,pad.rightShoulder,false);Set(pad.leftStick,Vector2.zero);InputSystem.Update();Call(app,"UpdateFrame");CollectionAssert.AreEqual(new[]{ids[0]},Selection(seat));
            ButtonFrame(pad,pad.rightShoulder,true);Set(pad.leftStick,Vector2.up);InputSystem.Update();Call(app,"UpdateFrame");
            yield return new WaitForSecondsRealtime(radialWait);Call(app,"UpdateFrame");
            var removalRing=Get<OrbitalBattleRing>(seat,"padAuxiliaryRing");
            Assert.True(removalRing.Query<Label>().ToList().Any(l=>l.text=="Удержать — убрать выбранных (1)"));
            Assert.False(removalRing.Query<Label>().ToList().Any(l=>l.text.Contains("добавить выбранных")||l.text.StartsWith("Добавить")));
            yield return Capture("rb-group-remove-hold",context:()=>
            {
                // The render fixture starts with one real unit. Add a selectable ID to
                // the HUD projection so the same card shows both available actions.
                const int additionalUnit=1000000;
                var mixedEntities=entities.Append(new KeyboardSelectable(additionalUnit,0,true,false,0,0)).ToArray();
                var actions=AuxiliaryWheelPresentation.Groups(groups,ids.Append(additionalUnit),mixedEntities,Get<PlayableSnapshot>(seat,"view"),
                    false,AuxiliaryWheelPresentation.GroupSlots(groups,mixedEntities));
                removalRing.Set(actions,"Группы","1",contextGlyph:"army",groupRemoval:.6);
            },captureWidth:1600,captureHeight:1000,captureChecks:()=>
            {
                var card=removalRing.Q<RadialActionCard>();
                Inside(Get<VisualElement>(seat,"root").worldBound,card.worldBound,"group edit card");
                var hints=card.Query<Label>().ToList().Select(l=>l.text).ToArray();
                Assert.Contains("Удержать — добавить выбранных (1)",hints);
                Assert.Contains("Удержать — убрать выбранных (1)",hints);
                Assert.False(hints.Any(h=>h.StartsWith("Добавить +")));
            });
            Tap(pad,pad.buttonWest);
            CollectionAssert.AreEquivalent(ids,groups.Members(1,entities),"Short X leaves an eligible removal untouched");
            ButtonFrame(pad,pad.buttonWest,true);yield return new WaitForSecondsRealtime(radialWait);Call(app,"UpdateFrame");
            Assert.IsEmpty(groups.Members(1,entities));CollectionAssert.AreEquivalent(ids,Selection(seat));
            ButtonFrame(pad,pad.buttonWest,false);ButtonFrame(pad,pad.rightShoulder,false);Set(pad.leftStick,Vector2.zero);
            InputSystem.Update();Call(app,"UpdateFrame");
            groups.Apply(1,true,0,ids,entities,300,out _);
            Selection(seat).Clear();Call(app,"UpdateFrame");ButtonFrame(pad,pad.rightShoulder,true);Set(pad.leftStick,Vector2.up);InputSystem.Update();Call(app,"UpdateFrame");yield return new WaitForSecondsRealtime(radialWait);Call(app,"UpdateFrame");
            var camera=Get<Camera>(seat,"cameraView");
            camera.transform.position+=camera.transform.right*(6*camera.orthographicSize*camera.aspect);
            var beforeRecall=camera.transform.position;
            Tap(pad,pad.buttonSouth);
            Assert.Greater(Vector3.Distance(beforeRecall,camera.transform.position),1,"confirming a group from the wheel starts camera focus");
            ButtonFrame(pad,pad.rightShoulder,false);Set(pad.leftStick,Vector2.zero);InputSystem.Update();Call(app,"UpdateFrame");CollectionAssert.AreEquivalent(ids,Selection(seat));
            Tap(pad,pad.rightTrigger);
            Assert.True(Get<bool>(seat,"selectionRosterPadFocus"),"RT opens the recalled unit's details");Assert.False(Get<bool>(seat,"orbitalOpen"));
            CollectionAssert.AreEquivalent(ids,Selection(seat));Tap(pad,pad.buttonEast);
            Tap(pad,pad.leftTrigger);
            Assert.AreEqual("world",Get<OfflinePadGestures>(seat,"battleGestures").Mode);
            Assert.True(Get<bool>(seat,"orbitalOpen"),"LT opens orbital support");CollectionAssert.AreEquivalent(ids,Selection(seat));Call(seat,"CloseOrbital");
            Assert.AreEqual(sequence,Get<long>(seat,"sequence"),"group and trigger menus cannot issue simulation commands");CollectionAssert.AreEquivalent(otherBefore,Selection(other));Assert.IsEmpty(Get<KeyboardControlGroups>(other,"keyboardGroups").Members(1,(KeyboardSelectable[])Call(other,"KeyboardEntities")));
        }
        [UnityTest] public IEnumerator BumperTapsConfirmBeforeSelectingOrMoving()
        {
            yield return StartOrdinary(2,false,true);
            var seat=Seats[0];var pad=pads[0];var other=Seats[1];var before=Selection(other).ToArray();
            var v=Get<PlayableSnapshot>(seat,"view");
            float radialWait=RadialHoldWait(seat);var building=v.Buildings.First(b=>b.Owner==v.Owner&&b.Kind==PlayableBuildingKind.Headquarters);
            var unit=v.Entities.First(e=>e.Owner==v.Owner);var groups=Get<KeyboardControlGroups>(seat,"keyboardGroups");var entities=(KeyboardSelectable[])Call(seat,"KeyboardEntities");
            groups.Apply(1,true,0,new[]{building.Id},entities,300,out _);groups.Apply(2,true,0,new[]{unit.Id},entities,300,out _);
            Selection(seat).Clear();Call(app,"UpdateFrame");long sequence=Get<long>(seat,"sequence");
            void Hidden()
            {
                Assert.False(Get<OfflinePadGestures>(seat,"battleGestures").AuxiliaryWheelVisible);
                Assert.AreEqual(DisplayStyle.None,Get<OrbitalBattleRing>(seat,"padAuxiliaryRing").style.display.value,"auxiliary wheel flashed");
                Assert.AreEqual(DisplayStyle.None,Get<OrbitalBattleRing>(seat,"battleRing").style.display.value,"intermediate building wheel flashed");
            }
            var camera=Get<Camera>(seat,"cameraView");
            var focus=Get<PlayableWorld>(seat,"world").Point(building.Position);
            var forward=camera.transform.forward;
            var target=focus+forward*((camera.transform.position.y-focus.y)/forward.y);
            var screenWidth=camera.transform.right*(2*camera.orthographicSize*camera.aspect);
            var matchProfile=Get<PlayableProfile>(seat,"profile");
            TestContext.WriteLine($"Profile {matchProfile.ProfileId} @{matchProfile.Revision}");
            camera.transform.position=target+3*screenWidth;
            var cameraBefore=camera.transform.position;
            float doubleTapWait=Get<NativeLocalInputProfile>(seat,"battleInputProfile").rbDoubleTapMs/1000f+.05f;
            void Pending()
            {
                Hidden();
                Assert.IsEmpty(Selection(seat));
                Assert.AreEqual(cameraBefore,camera.transform.position,"pending and double RB must keep the camera in place");
            }
            ButtonFrame(pad,pad.rightShoulder,true);Pending();
            ButtonFrame(pad,pad.rightShoulder,false);Pending();
            ButtonFrame(pad,pad.rightShoulder,true);Pending();
            ButtonFrame(pad,pad.rightShoulder,false);Hidden();
            CollectionAssert.AreEquivalent(v.Entities.Where(e=>e.Owner==v.Owner&&e.Health>0).Select(e=>e.Id),Selection(seat),"second short release selects army immediately");
            Assert.AreEqual(cameraBefore,camera.transform.position,"double RB selects the army in place");
            yield return new WaitForSecondsRealtime(doubleTapWait);Call(app,"UpdateFrame");Hidden();
            Assert.AreEqual(cameraBefore,camera.transform.position,"confirmed double RB leaves no pending movement");

            Selection(seat).Clear();Call(app,"UpdateFrame");
            Tap(pad,pad.rightShoulder);Pending();
            yield return new WaitForSecondsRealtime(doubleTapWait);Call(app,"UpdateFrame");Hidden();
            CollectionAssert.AreEqual(new[]{building.Id},Selection(seat));
            var projected=camera.WorldToViewportPoint(focus);
            Assert.That(Vector2.Distance(projected,new Vector2(.5f,.5f)),Is.LessThan(.001f),"confirmed far focus centers the group in one frame");

            Selection(seat).Clear();Call(app,"UpdateFrame");
            camera.transform.position=target+screenWidth;
            cameraBefore=camera.transform.position;
            Tap(pad,pad.rightShoulder);Pending();
            yield return new WaitForSecondsRealtime(doubleTapWait);Call(app,"UpdateFrame");Hidden();
            float firstFrameDistance=Vector3.Distance(camera.transform.position,target);
            Assert.Greater(firstFrameDistance,.05f,"near focus is a pan");
            Assert.Less(firstFrameDistance,screenWidth.magnitude,"near focus starts in the confirmation frame");
            // The test disables MonoBehaviour.Update and drives the match itself.
            double panDeadline=Time.realtimeSinceStartupAsDouble+.25;
            while(Time.realtimeSinceStartupAsDouble<panDeadline)
            {
                yield return null;
                Call(app,"UpdateFrame");
                Hidden();
            }
            Assert.That(Vector3.Distance(camera.transform.position,target),Is.LessThan(.05f),"near focus finishes within 250 ms");
            camera.transform.position+=new Vector3(50,0,50);cameraBefore=camera.transform.position;
            ButtonFrame(pad,pad.leftShoulder,true);Hidden();ButtonFrame(pad,pad.leftShoulder,false);Hidden();
            Assert.Greater(Vector3.Distance(cameraBefore,camera.transform.position),1,"first LB release focuses base immediately");
            Call(app,"UpdateFrame");ButtonFrame(pad,pad.leftShoulder,true);Hidden();ButtonFrame(pad,pad.leftShoulder,false);Hidden();
            yield return Capture("bumper-short-no-wheel",captureWidth:1600,captureHeight:1000,captureChecks:Hidden);
            cameraBefore=camera.transform.position;
            ButtonFrame(pad,pad.rightShoulder,true);Hidden();yield return new WaitForSecondsRealtime(radialWait);Call(app,"UpdateFrame");
            Assert.AreEqual(cameraBefore,camera.transform.position,"holding RB opens the wheel in place");
            Assert.True(Get<OfflinePadGestures>(seat,"battleGestures").AuxiliaryWheelVisible);Assert.AreEqual(DisplayStyle.Flex,Get<OrbitalBattleRing>(seat,"padAuxiliaryRing").style.display.value);
            yield return Capture("bumper-held-group-wheel",captureWidth:1600,captureHeight:1000,captureChecks:()=>Assert.AreEqual(DisplayStyle.Flex,Get<OrbitalBattleRing>(seat,"padAuxiliaryRing").style.display.value));
            ButtonFrame(pad,pad.rightShoulder,false);Call(app,"UpdateFrame");Hidden();
            ButtonFrame(pad,pad.leftShoulder,true);Hidden();yield return new WaitForSecondsRealtime(radialWait);Call(app,"UpdateFrame");
            Assert.True(Get<OfflinePadGestures>(seat,"battleGestures").AuxiliaryWheelVisible);Assert.AreEqual(DisplayStyle.Flex,Get<OrbitalBattleRing>(seat,"padAuxiliaryRing").style.display.value);
            camera.transform.position+=new Vector3(50,0,50);cameraBefore=camera.transform.position;
            Set(pad.leftStick,Vector2.up);InputSystem.Update();Call(app,"UpdateFrame");
            yield return Capture("lb-base-actions",captureWidth:1600,captureHeight:1000,captureChecks:()=>
            {
                var ring=Get<OrbitalBattleRing>(seat,"padAuxiliaryRing");
                Assert.True(ring.Query<Label>().ToList().Any(l=>l.text=="Перейти"));
            });
            Tap(pad,pad.buttonSouth);Assert.Greater(Vector3.Distance(cameraBefore,camera.transform.position),1,"A focuses the highlighted base");
            Assert.Zero(Get<OfflinePadGestures>(seat,"battleGestures").Progress);
            ButtonFrame(pad,pad.leftShoulder,false);Set(pad.leftStick,Vector2.zero);InputSystem.Update();Call(app,"UpdateFrame");Hidden();
            CollectionAssert.AreEquivalent(before,Selection(other));Assert.AreEqual(sequence,Get<long>(seat,"sequence"),"navigation must not issue simulation commands");
        }
        [UnityTest] public IEnumerator AHeldTwoSecondsShowsOwnViewportRectangleAndSelectsOnce()
        {
            yield return StartOrdinary(2,false,true);var seat=Seats[1];var other=Seats[0];var pad=pads[1];var before=Selection(other).ToArray();
            // Use the pad-only seat: the synthetic mouse starts at the keyboard seat edge
            // and otherwise pans that camera during the real two-second hold.
            var own=Get<PlayableSnapshot>(seat,"view").Entities.First(e=>e.Owner==Get<PlayableSnapshot>(seat,"view").Owner);
            var camera=Get<Camera>(seat,"cameraView");var point=Get<PlayableWorld>(seat,"world").Point(own.Position);camera.transform.position=point-camera.transform.forward*((camera.transform.position.y-point.y)/-camera.transform.forward.y);Call(app,"UpdateFrame");
            Assert.True(OfflinePadSelection.InViewport(camera,point),"controlled own unit must be visible before A");
            ButtonFrame(pad,pad.buttonSouth,true);yield return new WaitForSecondsRealtime(.5f);Call(app,"UpdateFrame");var preview=Get<VisualElement>(seat,"padAreaPreview");Assert.Greater(preview.style.borderTopLeftRadius.value.value,0);
            yield return new WaitForSecondsRealtime(1.55f);Call(app,"UpdateFrame");Assert.True(Get<OfflinePadGestures>(seat,"battleGestures").ScreenPreview);Assert.IsNotEmpty(Selection(seat),"ground="+Get<NavPoint>(seat,"padCursorGround")+" visible="+string.Join(",",((OfflinePadSelectable[])Call(seat,"OrdinaryPadUnits")).Select(u=>u.Id+":"+u.Own+":"+u.Visible)));
            var expected=OfflinePadSelection.Area((OfflinePadSelectable[])Call(seat,"OrdinaryPadUnits"),0,0,double.PositiveInfinity,false);CollectionAssert.AreEquivalent(expected,Selection(seat));
            yield return Capture("a-full-viewport",captureWidth:1600,captureHeight:1000,captureChecks:()=>
            {
                var root=Get<VisualElement>(seat,"root");Assert.AreEqual(root.contentRect.width,preview.resolvedStyle.width,.5f);Assert.AreEqual(root.contentRect.height,preview.resolvedStyle.height,.5f);Assert.AreEqual(0,preview.resolvedStyle.borderTopLeftRadius);Assert.AreEqual(root.worldBound.xMin,preview.worldBound.xMin,.5f);Assert.AreEqual(root.worldBound.yMin,preview.worldBound.yMin,.5f);
                Assert.AreEqual(DisplayStyle.None,Get<VisualElement>(other,"padAreaPreview").style.display.value);
            });
            Selection(seat).Clear();Call(app,"UpdateFrame");Assert.IsEmpty(Selection(seat),"threshold cannot reselect on later frames");ButtonFrame(pad,pad.buttonSouth,false);Assert.IsEmpty(Selection(seat),"release cannot duplicate screen select");CollectionAssert.AreEquivalent(before,Selection(other));
        }
    }
}
