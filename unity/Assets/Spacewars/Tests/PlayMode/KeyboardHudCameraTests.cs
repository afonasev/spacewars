using System;
using System.Collections;
using System.IO;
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
    public sealed class KeyboardHudCameraTests : InputTestFixture
    {
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
        GameObject host;PlayableBootstrap hud;PlayableInput input;Keyboard keyboard;Camera camera;
        T Get<T>(string name)=>(T)typeof(PlayableBootstrap).GetField(name,Flags).GetValue(hud);
        void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,Flags).SetValue(hud,value);
        void Call(string name,params object[] args)=>typeof(PlayableBootstrap).GetMethods(Flags).Single(m=>m.Name==name&&m.GetParameters().Length==args.Length).Invoke(hud,args);
        VisualElement Root=>Get<VisualElement>("root");
        void Keys(params Key[] keys){InputSystem.QueueStateEvent(keyboard,new KeyboardState(keys));InputSystem.Update();input.Poll();}
        static void SendKey(VisualElement target,KeyCode key){using(var evt=KeyDownEvent.GetPooled('\0',key,EventModifiers.None)){evt.target=target;target.SendEvent(evt);}}
        [SetUp] public override void Setup()
        {
            base.Setup();keyboard=InputSystem.AddDevice<Keyboard>();keyboard.MakeCurrent();var mouse=InputSystem.AddDevice<Mouse>();mouse.MakeCurrent();
            host=new GameObject("keyboard HUD camera fixture");hud=host.AddComponent<PlayableBootstrap>();hud.enabled=false;Set("profile",PlayableProfile.Default);Call("CreateHud");Call("CreateSpectatorHud");
            camera=new GameObject("camera").AddComponent<Camera>();camera.transform.SetParent(host.transform);camera.transform.position=new Vector3(0,40,-20);camera.transform.LookAt(Vector3.zero);Set("cameraView",camera);
            input=host.AddComponent<PlayableInput>();input.AssignedKeyboard=keyboard;input.AssignedMouse=mouse;input.SetFocus(true);Set("input",input);Call("BindLocalKeyboardInput");
            input.EdgePanAxis=_=>Vector2.zero;Root.style.width=1280;Root.style.height=720;
        }
        [TearDown] public override void TearDown(){UnityEngine.Object.DestroyImmediate(host);base.TearDown();}
        void Show(bool spectator)
        {
            Set("spectatorMode",spectator);input.CommandInputEnabled=!spectator;
            var players=Enumerable.Range(0,2).Select(i=>new PlayableSnapshot(PlayableProfile.RequiredProfileId,1,1,7,1,30,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,840,null,
                Array.Empty<PlayableEntitySnapshot>(),new[]{new PlayableBuildingSnapshot(i+1,(PlayableOwner)i,PlayableBuildingKind.Headquarters,new NavPoint(i*20,10),1000,1,0,0,default)},Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                incomePerSecond:12,population:new PlayablePopulationSnapshot(0,0,100),owner:(PlayableOwner)i,ownerId:"player-"+(i+1),activeProfile:PlayableProfile.Default)).ToArray();
            Set("view",players[0]);Set("spectatorFrame",Activator.CreateInstance(typeof(PlayableSpectatorFrame),Flags,null,new object[]{players[0],players},null));Call("UpdateHud");
        }
        [TestCase(Key.Digit0)]
        [TestCase(Key.F2)]
        public void WholeArmyIncludesOwnUnitsAcrossTheMap(Key key)
        {
            Show(false);
            PlayableEntitySnapshot Unit(int id,PlayableOwner owner,double x,int hp) =>
                new PlayableEntitySnapshot(id,owner,PlayableEntityKind.Tank,new NavPoint(x,0),hp,false,0,0,0);
            var units=new[]{Unit(10,PlayableOwner.Player,0,100),Unit(11,PlayableOwner.Player,120,100),
                Unit(12,PlayableOwner.Player,30,0),Unit(13,PlayableOwner.Enemy,40,100)};
            Set("view",new PlayableSnapshot(PlayableProfile.RequiredProfileId,1,1,7,1,30,RuntimeStatus.Running,false,
                PlayableMatchOutcome.Playing,840,null,units,
                new[]{new PlayableBuildingSnapshot(14,PlayableOwner.Player,PlayableBuildingKind.Headquarters,new NavPoint(0,0),1000,1,0,0,default)},
                Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                owner:PlayableOwner.Player,ownerId:"player-1",activeProfile:PlayableProfile.Default));
            Keys(key);
            CollectionAssert.AreEquivalent(new[]{10,11},Get<System.Collections.Generic.HashSet<int>>("selection"));
        }

        [Test] public void RFocusesOwnReadyBasesInOrderWithoutChangingSelection()
        {
            PlayableBuildingSnapshot Base(int id,PlayableOwner owner,PlayableBuildingKind kind,int x,
                ConstructionPhase phase=ConstructionPhase.Ready)
                => new PlayableBuildingSnapshot(id,owner,kind,new NavPoint(x,0),100,1,0,0,default,phase:phase);
            var buildings=new[]{
                Base(20,PlayableOwner.Player,PlayableBuildingKind.Headquarters,0),
                Base(21,PlayableOwner.Player,PlayableBuildingKind.Outpost,15),
                Base(22,PlayableOwner.Player,PlayableBuildingKind.Outpost,25),
                Base(23,PlayableOwner.Player,PlayableBuildingKind.Outpost,30,ConstructionPhase.Constructing),
                Base(24,PlayableOwner.Enemy,PlayableBuildingKind.Outpost,35)};
            Set("view",new PlayableSnapshot(PlayableProfile.RequiredProfileId,1,1,7,1,30,RuntimeStatus.Running,false,
                PlayableMatchOutcome.Playing,840,null,Array.Empty<PlayableEntitySnapshot>(),buildings,
                Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                owner:PlayableOwner.Player,ownerId:"player-1",activeProfile:PlayableProfile.Default));
            var selected=Get<System.Collections.Generic.HashSet<int>>("selection");
            selected.Add(21);
            foreach (var x in new[]{0,15,25,0})
            {
                Keys(Key.R);
                Assert.That(camera.transform.position.x,Is.EqualTo(x).Within(.001));
                Keys(Key.R);
                Assert.That(camera.transform.position.x,Is.EqualTo(x).Within(.001),"Holding R must not cycle again");
                Keys();
            }
            Keys(Key.LeftCtrl,Key.R);Keys();
            Assert.That(camera.transform.position.x,Is.EqualTo(0).Within(.001));
            input.CommandInputEnabled=false;
            Keys(Key.R);Keys();
            Assert.That(camera.transform.position.x,Is.EqualTo(0).Within(.001));
            CollectionAssert.AreEquivalent(new[]{21},selected);
        }

        [UnityTest] public IEnumerator SpectatorTableFocusKeepsArrowsOnCamera()=>CheckHudFocus(true);
        [UnityTest] public IEnumerator PausedReplayKeepsObserverCameraAndMapHotkeys()
        {
            Show(true);
            var map=new CrimsonGroveMap();
            var profile=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            var roster=new[]{new OfflineParticipant("player-1",1,1,OfflineControl.Ai),
                new OfflineParticipant("player-2",2,2,OfflineControl.Ai)};
            var configuration=map.Configuration(profile,7,roster);
            using var bytes=new MemoryStream();
            var authority=new PlayableDomain(profile,1,configuration);
            try
            {
                using var writer=new MatchReplayTimeline.Writer(bytes);
                var metrics=new PlayableRuntimeMetrics(0,0,0,0,0);
                writer.Append(authority.SpectatorSnapshot(1,RuntimeStatus.Running,false,metrics,null,7));
                authority.Step(.1);
                writer.Append(authority.SpectatorSnapshot(2,RuntimeStatus.Running,false,metrics,null,7));
            }
            finally { authority.DestroyOwnedNavigation(); }
            bytes.Position=0;
            using var timeline=new MatchReplayTimeline(bytes);
            var replay=new MatchReplayPlayback(timeline,profile,roster);
            replay.SetPaused(true);
            Set("replayPlayback",replay);Set("paused",true);
            input.InspectionInputEnabled=true;
            Call("RememberKeyboardCamera");
            var home=camera.transform.position;
            var button=Root.Q<Button>("spectator-player-player-1");
            yield return null;
            button.Focus();
            Assert.False(input.IsKeyboardBlockingCamera());
            Keys(Key.RightArrow);yield return null;Keys();
            Assert.AreNotEqual(home,camera.transform.position);
            Keys(Key.Home);Keys();
            Assert.AreEqual(home,camera.transform.position);
            Keys(Key.Tab);Keys();
            Assert.True(Get<bool>("mapOpen"));
            Keys(Key.Tab);Keys();
            Assert.False(Get<bool>("mapOpen"));
            Assert.True(replay.Paused);
            Call("AddReplayControls");
            yield return null;
            var pause=Root.Q<Button>("replay-pause");
            pause.Focus();
            SendKey(pause,KeyCode.Return);
            Assert.False(replay.Paused,"Enter activates replay controls once they have focus");
        }

        [UnityTest] public IEnumerator WheelMovesRealCameraInBothDirectionsAndHonorsLimitsAndUi()
        {
            Show(false);yield return null;yield return null;
            InputSystem.settings.scrollDeltaBehavior=InputSettings.ScrollDeltaBehavior.UniformAcrossAllPlatforms;
            input.MapAt=_=>0;input.IsPointerOverUi=_=>false;
            var profile=PlayableProfile.Default;camera.orthographic=true;camera.orthographicSize=(float)profile.CameraOrthoSize;
            float before=camera.orthographicSize;
            Scroll(1);Assert.AreEqual(before-120f*(float)profile.CameraZoomSpeed,camera.orthographicSize,.0001f);
            yield return null;
            Scroll(-1);Assert.AreEqual(before,camera.orthographicSize,.0001f);
            Scroll(100);Assert.AreEqual((float)profile.CameraMinZoom,camera.orthographicSize);
            Scroll(-100);Assert.AreEqual((float)profile.CameraMaxZoom,camera.orthographicSize);
            input.IsPointerOverUi=_=>true;Scroll(1);Assert.AreEqual((float)profile.CameraMaxZoom,camera.orthographicSize);
            input.IsPointerOverUi=_=>false;input.MapAt=_=>1;Scroll(1);Assert.AreEqual((float)profile.CameraMaxZoom,camera.orthographicSize);
            input.MapAt=_=>0;input.WorldInputEnabled=false;Scroll(1);Assert.AreEqual((float)profile.CameraMaxZoom,camera.orthographicSize);
            input.WorldInputEnabled=true;input.SetFocus(false);Scroll(1);Assert.AreEqual((float)profile.CameraMaxZoom,camera.orthographicSize);
        }
        void Scroll(float delta)
        {
            InputSystem.QueueStateEvent(input.AssignedMouse,new MouseState{position=new Vector2(600,300),scroll=new Vector2(0,delta)});
            InputSystem.Update();input.Poll();
        }
        [UnityTest] public IEnumerator PlayerHudFocusKeepsArrowsOnCamera()=>CheckHudFocus(false);
        IEnumerator CheckHudFocus(bool spectator)
        {
            Show(spectator);yield return null;yield return null;
            var button=spectator?Root.Q<Button>("spectator-player-player-1"):Root.Q<Button>("army-capacity");Assert.NotNull(button);button.Focus();yield return null;
            Assert.True(input.IsKeyboardInUi(),"HUD submit focus must still gate world commands");Assert.False(input.IsKeyboardBlockingCamera());
            var keys=new[]{Key.LeftArrow,Key.RightArrow,Key.UpArrow,Key.DownArrow};var codes=new[]{KeyCode.LeftArrow,KeyCode.RightArrow,KeyCode.UpArrow,KeyCode.DownArrow};
            var directions=new[]{NavigationMoveEvent.Direction.Left,NavigationMoveEvent.Direction.Right,NavigationMoveEvent.Direction.Up,NavigationMoveEvent.Direction.Down};
            for(int i=0;i<keys.Length;i++)
            {
                var before=camera.transform.position;Keys(keys[i]);SendKey(button,codes[i]);
                using(var move=NavigationMoveEvent.GetPooled(directions[i])){move.target=button;button.SendEvent(move);}
                yield return null;Assert.AreSame(button,Root.focusController.focusedElement,"Arrows must never walk the HUD/table focus");
                Assert.AreNotEqual(before,camera.transform.position,"A physical keyboard state must move the real presentation camera while HUD is focused");Keys();
            }
            int stops=0;input.Stop=()=>stops++;Keys(Key.S);Keys();Assert.Zero(stops,"Camera ownership must not enable command hotkeys through a focused HUD");
            input.WorldInputEnabled=false;var held=camera.transform.position;Keys(Key.RightArrow);Keys();Assert.AreEqual(held,camera.transform.position);input.WorldInputEnabled=true;
            input.SetFocus(false);Keys(Key.RightArrow);Keys();Assert.AreEqual(held,camera.transform.position);input.SetFocus(true);button.Focus();
            if(spectator){SendKey(button,KeyCode.Return);Assert.AreEqual(PlayableOwner.Player,Get<PlayableOwner?>("spectatorPerspective"),"Explicit activation must still select the player perspective");}
        }
        [UnityTest] public IEnumerator RealMenuAndTextEditingKeepKeyboardOwnership()
        {
            Show(true);var menu=new VisualElement();var a=new Button{text="First"};var b=new Button{text="Second"};menu.Add(a);menu.Add(b);Root.Add(menu);yield return null;
            Set("paused",true);Get<NativeMenuNavigation>("menuNavigation").SetScope(menu,null,a);a.Focus();Assert.True(input.IsKeyboardBlockingCamera());
            var before=camera.transform.position;Keys(Key.DownArrow);Keys();Assert.AreEqual(before,camera.transform.position);SendKey(a,KeyCode.DownArrow);Assert.AreSame(b,Root.focusController.focusedElement,"Actual pause/menu navigation must remain available");
            Get<NativeMenuNavigation>("menuNavigation").SetScope(null);Set("paused",false);menu.RemoveFromHierarchy();var field=new TextField{value="editing"};Root.Add(field);yield return null;field.Focus();
            Assert.True(input.IsKeyboardBlockingCamera(),"Text entry (including its inner input element) keeps caret arrows");Keys(Key.LeftArrow);Keys();Assert.AreEqual(before,camera.transform.position);
        }
    }
}
