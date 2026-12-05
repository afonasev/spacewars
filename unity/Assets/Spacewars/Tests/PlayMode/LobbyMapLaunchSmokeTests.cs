using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Input;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Spacewars.Tests.PlayMode
{
    public sealed class LobbyMapLaunchSmokeTests : InputTestFixture
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        const int Seed=19092026;
        GameObject host;PlayableBootstrap app;
        T Get<T>(string field)=>app?(T)typeof(PlayableBootstrap).GetField(field,Hidden).GetValue(app):default;
        void Set(string field,object value)=>typeof(PlayableBootstrap).GetField(field,Hidden).SetValue(app,value);
        object Call(string method,params object[] args)=>typeof(PlayableBootstrap).GetMethods(Hidden).Single(m=>m.Name==method&&m.GetParameters().Length==args.Length).Invoke(app,args);
        [Serializable] sealed class Result {public string map,expectedMapId,actualMapId,status="NotRun",reason="",screenshot;public int participants,humans,errors;public bool spectator;public long firstTick,lastTick;public float startupSeconds;public List<string> logs=new List<string>();}
        [Serializable] sealed class Report {public int seed=Seed,liveTicks;public string source;public List<Result> maps=new List<Result>();}
        public override void Setup(){base.Setup();InputSystem.AddDevice<Keyboard>().MakeCurrent();InputSystem.AddDevice<Mouse>().MakeCurrent();}
        public override void TearDown(){if(host)UnityEngine.Object.DestroyImmediate(host);base.TearDown();}
        void CreateHost()
        {
            host=new GameObject("Map launch audit");app=host.AddComponent<PlayableBootstrap>();app.enabled=false;Set("profile",PlayableProfile.ThreeCrossingsDefault);
            Call("CreateWorld");Call("CreateHud");Call("CreateSpectatorHud");Set("input",host.AddComponent<PlayableInput>());Call("BindLocalKeyboardInput");Call("CreateLobby");Call("ShowLobby");
        }
#if UNITY_EDITOR
        [Test]
        public void EveryLobbyMapIsCoveredByTheMapRenderContract()
        {
            const string preference = "last-match-map";
            string previousMap = PlayerPrefs.HasKey(preference) ? PlayerPrefs.GetString(preference) : null;
            try
            {
                CreateHost();
                var choices = Get<VisualElement>("lobbyScreen").Q<DropdownField>("lobby-map-choice");
                var registered = new HashSet<string>(MapCoverContractTests.MapKeys);
                Assert.That(choices.choices, Is.Not.Empty);
                foreach (string name in choices.choices)
                {
                    choices.value = name;
                    var terrain = Get<PlayableProfile>("profile").AuthoredMap;
                    Assert.That(terrain, Is.Not.Null, name);
                    Assert.That(registered, Does.Contain(PreparedMapCache.MapKey(terrain)), name);
                }
            }
            finally
            {
                // In the interactive Editor each selection saves the player's last map.
                if (!Application.isBatchMode)
                {
                    if (previousMap == null) PlayerPrefs.DeleteKey(preference);
                    else PlayerPrefs.SetString(preference, previousMap);
                    PlayerPrefs.Save();
                }
            }
        }
#endif

        void Frame(){InputSystem.QueueDeltaStateEvent(Mouse.current.position,new Vector2(Screen.width/2f,Screen.height/2f));InputSystem.Update();Call("OnApplicationFocus",true);Call("UpdateFrame");}
        string UiFailure()=>Get<Label>("lobbyStatus")?.text??"";
        IEnumerator Capture(string path)
        {
            var root=Get<VisualElement>("root");var panel=host.GetComponent<UIDocument>().panelSettings;var camera=Get<Camera>("cameraView");
            var image=new RenderTexture(1280,800,24);var scene=new RenderTexture(1280,800,24);image.Create();scene.Create();var layer=new VisualElement{pickingMode=PickingMode.Ignore};
            layer.style.position=Position.Absolute;layer.style.left=layer.style.top=layer.style.right=layer.style.bottom=0;layer.style.backgroundImage=new StyleBackground(Background.FromRenderTexture(scene));root.Insert(0,layer);
            var prior=camera.targetTexture;float aspect=camera.aspect;camera.targetTexture=scene;camera.aspect=1280f/800;root.style.width=1280;root.style.height=800;panel.targetTexture=image;
            try{
                for(int i=0;i<4;i++){Frame();camera.Render();yield return null;}
                var active=RenderTexture.active;RenderTexture.active=image;var pixels=new Texture2D(1280,800,TextureFormat.RGB24,false);pixels.ReadPixels(new Rect(0,0,1280,800),0,0);pixels.Apply();RenderTexture.active=active;
                File.WriteAllBytes(path,pixels.EncodeToPNG());UnityEngine.Object.DestroyImmediate(pixels);
            }finally{panel.targetTexture=null;camera.targetTexture=prior;camera.aspect=aspect;layer.RemoveFromHierarchy();image.Release();scene.Release();UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(scene);}
        }
        [UnityTest, Timeout(180000)]
        public IEnumerator StartingScoutIsVisibleSelectableAndMovesThroughTheOrdinaryHost()
        {
            CreateHost();
            Get<VisualElement>("lobbyScreen").Q<DropdownField>("lobby-map-choice").value=MossHighlandMap.DisplayName;
            var draft=Get<NativeLobbyConfiguration>("lobbySetup");
            draft.HasExplicitSeed=true;
            draft.ExplicitSeed=Seed;
            draft.Participants.RemoveRange(2,draft.Participants.Count-2);
            Call("LaunchLobbyMatch");

            double deadline=Time.realtimeSinceStartupAsDouble+110;
            PlayableRuntime match=null;
            while(Time.realtimeSinceStartupAsDouble<deadline)
            {
                Frame();
                match=Get<PlayableRuntime>("runtime");
                if(match?.IsStopped==true||(!Get<bool>("preparing")&&match?.Latest?.Tick>0))break;
                yield return null;
            }
            Assert.That(match?.Latest?.Tick,Is.GreaterThan(0),UiFailure());
            Assert.That(match.Latest.Failure,Is.Null.Or.Empty);
            var view=Get<PlayableSnapshot>("view");
            var scout=view.Entities.Single(e=>e.Owner==view.Owner&&e.Kind==PlayableEntityKind.Explorer);
            var home=view.Buildings.Single(b=>b.Owner==view.Owner&&b.Kind==PlayableBuildingKind.Headquarters);
            var camera=Get<Camera>("cameraView");
            var world=Get<PlayableWorld>("world");
            Assert.Greater(home.Position.Z-scout.Position.Z,Get<PlayableProfile>("profile").HeadquartersFootprintRadius);
            var screen=(Vector2)camera.WorldToScreenPoint(world.Point(scout.Position)+Vector3.up*.3f);
            Assert.True(camera.pixelRect.Contains(screen),"The explorer is on the initial camera field.");
            Call("Select",screen,screen,false);
            Assert.That(Get<HashSet<int>>("selection"),Does.Contain(scout.Id),"Select the model with the ordinary pointer path.");

            var output=Environment.GetEnvironmentVariable("SPACEWARS_START_SCOUT_EVIDENCE");
            if(!string.IsNullOrEmpty(output))
            {
                Directory.CreateDirectory(output);
                yield return Capture(Path.Combine(output,"starting-scout-moss.png"));
            }

            var profile=Get<PlayableProfile>("profile");
            double x=scout.Position.X-home.Position.X,z=scout.Position.Z-home.Position.Z;
            Assert.Less(Math.Sqrt(x*x+z*z),profile.SlotRingRadius,"The scout waits inside the HQ's ring of building plots.");
            double radius=PlayableUnitRules.Radius(profile,PlayableEntityKind.Explorer);
            double distance=2*radius+profile.Navigation.ArrivalSlotSpacing;
            Assert.True(profile.AuthoredMap.TryLocate(scout.Position,radius,out var surface));
            NavPoint Goal(int direction)=>new NavPoint(scout.Position.X+Math.Sin(direction*Math.PI/4)*distance,
                scout.Position.Z-Math.Cos(direction*Math.PI/4)*distance);
            int next=Enumerable.Range(0,8).First(direction=>view.Geometry.SegmentFree(scout.Position,Goal(direction),radius)&&
                profile.AuthoredMap.TryTraverse(surface,Goal(direction),radius,out _));
            var target=(Vector2)camera.WorldToScreenPoint(world.Point(Goal(next)));
            Call("Order",target,false,false);
            double end=Time.realtimeSinceStartupAsDouble+16;
            bool moved=false,aiMoved=false;
            var config=(OfflineMatchConfiguration)typeof(PlayableRuntime).GetField("offlineConfiguration",Hidden).GetValue(match);
            var aiView=match.ParticipantView("foundry-2");
            var aiStart=aiView.Entities.Single(e=>e.Owner==aiView.Owner&&e.Kind==PlayableEntityKind.Explorer);
            var aiAnchor=config.Starts[config.Assignments[(int)aiView.Owner]].ExplorerAnchor;
            while(Time.realtimeSinceStartupAsDouble<end&&(!moved||!aiMoved))
            {
                Frame();
                var current=match.ParticipantView("player-1").Entities.Single(e=>e.Id==scout.Id);
                moved=Vector2.Distance(new Vector2((float)scout.Position.X,(float)scout.Position.Z),
                    new Vector2((float)current.Position.X,(float)current.Position.Z))>.25f;
                aiMoved=match.ParticipantView("foundry-2").Entities.Any(e=>e.Id==aiStart.Id&&!e.Position.Equals(aiAnchor));
                Assert.That(match.Latest.Failure,Is.Null.Or.Empty);
                yield return null;
            }
            Assert.True(moved,"The selected Explorer starts moving after its real host accepts the pointer order.");
            Assert.True(aiMoved,"The bot's starting Explorer also leaves its position.");
            TestContext.WriteLine($"{profile.ProfileId}@{profile.Revision}, {profile.AuthoredMap.Id}, seed {Seed}");
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator NereidaLobbyShowsItsDescriptionAndOverheadTerrain()
        {
            CreateHost();
            var lobby = Get<VisualElement>("lobbyScreen");
            lobby.Q<DropdownField>("lobby-map-choice").value = PlayableBootstrap.NereidaLobbyName;
            var profile = Get<PlayableProfile>("profile");
            var description = lobby.Q<Label>("lobby-map-description").text;
            Assert.That(description, Does.Contain("В свой первый рейс").And.Contain("снабжение колонии")
                .And.Contain("за посадочные вышки начались бои").And.Contain("веточка винограда"));
            Assert.That(profile.AuthoredMap.Sites(profile).Count(s => s.Kind == PlayableBuildingKind.RelayTower), Is.EqualTo(4));

            var terrain = Get<Texture2D>("lobbyTerrain");
            int resolution = PlayableTacticalMapTerrain.Resolution(profile);
            Assert.That(terrain, Is.Not.Null, "The lobby must load the packaged orthographic capture.");
            Assert.That((terrain.width, terrain.height), Is.EqualTo((resolution, resolution)));
            var preview = lobby.Q<PlayableMapSurface>("lobby-map-preview");
            Assert.That(typeof(PlayableMapSurface).GetField("terrain", Hidden).GetValue(preview), Is.SameAs(terrain));

            string output = Environment.GetEnvironmentVariable("SPACEWARS_NEREIDA_LOBBY_EVIDENCE");
            if (!string.IsNullOrEmpty(output))
            {
                Directory.CreateDirectory(output);
                File.WriteAllBytes(Path.Combine(output, "overhead.png"), terrain.EncodeToPNG());
                yield return Capture(Path.Combine(output, "lobby.png"));
                Assert.That(preview.layout.width, Is.Positive);
                Assert.That(preview.layout.height, Is.EqualTo(preview.layout.width).Within(1f));
            }

            var draft = Get<NativeLobbyConfiguration>("lobbySetup");
            draft.HasExplicitSeed = true;
            draft.ExplicitSeed = Seed;
            Call("LaunchLobbyMatch");
            float until = Time.realtimeSinceStartup + 120;
            while (Get<bool>("preparing") && Time.realtimeSinceStartup < until)
            {
                Frame();
                yield return null;
            }
            Assert.That(Get<bool>("inLobby"), Is.False, UiFailure());
            Assert.That(Get<bool>("preparing"), Is.False, "The match must reach its first playable frame.");
            Assert.That(Get<PlayableRuntime>("runtime")?.Latest?.Failure, Is.Null.Or.Empty);
            var detail = Get<PlayableTacticalMapTerrain>("tacticalTerrain");
            Assert.That(detail.Texture.width, Is.EqualTo(resolution));
            Assert.That(detail.IsOverhead, Is.True, "The compact map must use a downsample of the overhead terrain.");
            Assert.That(Get<PlayableTacticalMapFog>("tacticalFog")?.Texture, Is.Not.Null);
            if (!string.IsNullOrEmpty(output))
            {
                yield return Capture(Path.Combine(output, "compact.png"));
                Call("ToggleMap");
                yield return Capture(Path.Combine(output, "tactical.png"));
            }
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator LocalLobbyRecordsAndReopensMatchThroughReplayLibrary()
        {
            string path = Path.Combine(Path.GetTempPath(), "spacewars-native-replay-" + Guid.NewGuid().ToString("N"));
            var library = new MatchReplayLibrary(path);
            PlayableRuntime match = null;
            try
            {
                CreateHost();
                Set("replayLibrary", library);
                Get<VisualElement>("lobbyScreen").Q<DropdownField>("lobby-map-choice").value = PlayableBootstrap.NereidaLobbyName;
                var lobby = Get<NativeLobbyConfiguration>("lobbySetup");
                lobby.HasExplicitSeed = true;
                lobby.ExplicitSeed = Seed;
                Call("LaunchLobbyMatch");

                double deadline = Time.realtimeSinceStartupAsDouble + 120;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    Frame();
                    match = Get<PlayableRuntime>("runtime");
                    if (!Get<bool>("preparing") && match?.Latest.Tick > 3) break;
                    if (match?.IsStopped == true) break;
                    yield return null;
                }
                Assert.That(match?.Latest?.Tick, Is.GreaterThan(3), UiFailure());
                Assert.That(match.Latest.Failure, Is.Null.Or.Empty);
                match.RequestFinish();
                deadline = Time.realtimeSinceStartupAsDouble + 12;
                while (Time.realtimeSinceStartupAsDouble < deadline && !library.Read().Last.HasValue)
                {
                    Frame();
                    yield return null;
                }
                var entry = library.Read().Entries.Single();
                Assert.That(entry.Match.Statistics, Is.Not.Null);
                Assert.That(entry.Match.LastTick, Is.EqualTo(match.Result.Tick));
                Assert.That(Get<VisualElement>("root").Q<Button>("result-save-replay"), Is.Not.Null);
                Call("ReturnToMainMenu");
                deadline = Time.realtimeSinceStartupAsDouble + 12;
                while (Time.realtimeSinceStartupAsDouble < deadline && Get<PlayableRuntime>("runtime") != null)
                {
                    Frame();
                    yield return null;
                }
                Assert.That(Get<PlayableRuntime>("runtime"), Is.Null);

                Call("ShowReplayLibrary");
                Assert.That(Get<VisualElement>("replayScreen").Q<Button>("replay-watch").enabledSelf, Is.True);
                var map = (PlayableProfile)typeof(PlayableBootstrap).GetMethod("ReplayMap", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { entry.Match });
                Call("OpenReplayPlayback", entry, map);
                deadline = Time.realtimeSinceStartupAsDouble + 45;
                while (Time.realtimeSinceStartupAsDouble < deadline && Get<bool>("preparing"))
                {
                    Frame();
                    yield return null;
                }
                Frame();
                var playback = Get<MatchReplayPlayback>("replayPlayback");
                Assert.That(playback, Is.Not.Null);
                Assert.That(Get<VisualElement>("replayControls").Q<Slider>("replay-position"), Is.Not.Null);
                Call("SeekReplay", playback.Duration / 2);
                Call("SeekReplay", playback.Duration);
                var queued = Get<System.Threading.Tasks.Task<MatchReplayPlayback.PreparedSeek>>("replaySeek");
                Assert.That(queued, Is.Not.Null);
                double seekDeadline = Time.realtimeSinceStartupAsDouble + 5;
                do
                {
                    Frame();
                    if (Get<System.Threading.Tasks.Task<MatchReplayPlayback.PreparedSeek>>("replaySeek") == null)
                        break;
                    yield return null;
                }
                while (Time.realtimeSinceStartupAsDouble < seekDeadline);
                Assert.That(Get<PlayableSnapshot>("view").Tick, Is.EqualTo(entry.Match.LastTick));
                Call("ExitReplayPlayback", true);
                Assert.That(Get<VisualElement>("root").Q<Button>("result-menu").text, Is.EqualTo("К повторам"));
            }
            finally
            {
                match?.RequestStop();
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            }
        }

        [UnityTest] public IEnumerator EveryLobbyMapReachesLiveGameplay()=>RunCatalog(60,15,"launch");
        [UnityTest,Timeout(1800000)] public IEnumerator EveryLobbyMapContinuesWithoutErrors()=>RunCatalog(1800,180,"continuation");
        IEnumerator RunCatalog(int liveTicks,float liveBudget,string packet)
        {
            var folder=Environment.GetEnvironmentVariable("SPACEWARS_MAP_LAUNCH_EVIDENCE");if(!string.IsNullOrEmpty(folder)){folder=Path.Combine(folder,packet);Directory.CreateDirectory(folder);}
            var report=new Report{liveTicks=liveTicks,source=Environment.GetEnvironmentVariable("SPACEWARS_MAP_LAUNCH_SOURCE")??"unrecorded"};Result current=null;
            bool previousIgnore=LogAssert.ignoreFailingMessages;
            void Log(string message,string stack,LogType type){if(current==null)return;current.logs.Add(type+": "+message+"\n"+stack);if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)current.errors++;}
            void Save(){if(!string.IsNullOrEmpty(folder))File.WriteAllText(Path.Combine(folder,"results.json"),JsonUtility.ToJson(report,true));}
            Application.logMessageReceived+=Log;LogAssert.ignoreFailingMessages=true;
            try{
                CreateHost();var maps=Get<VisualElement>("lobbyScreen").Q<DropdownField>("lobby-map-choice").choices.ToArray();UnityEngine.Object.DestroyImmediate(host);host=null;app=null;yield return null;
                Assert.AreEqual(12,maps.Length,"Every shipped lobby map must be covered.");var ordered=maps.OrderBy(m=>m==AntennaCityMap.DisplayName?0:1).ToArray();
                for(int index=0;index<ordered.Length;index++){
                    current=new Result{map=ordered[index]};report.maps.Add(current);Save();if(!string.IsNullOrEmpty(folder))File.WriteAllText(Path.Combine(folder,"phase.txt"),(index+1)+"/"+ordered.Length+" "+current.map+" preparation");
                    PlayableRuntime launched=null;Exception setup=null;float started=Time.realtimeSinceStartup;
                    try{
                        CreateHost();Get<VisualElement>("lobbyScreen").Q<DropdownField>("lobby-map-choice").value=current.map;
                        var draft=Get<NativeLobbyConfiguration>("lobbySetup");draft.HasExplicitSeed=true;draft.ExplicitSeed=Seed;Call("RebuildRoster");Call("RefreshLobbyValidation");
                        current.expectedMapId=Get<PlayableProfile>("profile").AuthoredMap?.Id;current.participants=draft.Participants.Count;current.humans=draft.Participants.Count(p=>p.Human);current.spectator=draft.Spectator;
                        if(!Get<Button>("launchButton").enabledSelf)throw new InvalidOperationException("Launch disabled: "+UiFailure());Call("LaunchLobbyMatch");
                    }catch(Exception error){setup=error.InnerException??error;}
                    if(setup!=null){current.status="FAIL";current.reason="Lobby setup/selection: "+setup;}
                    else{
                        float end=Time.realtimeSinceStartup+120;bool ready=false;
                        while(Time.realtimeSinceStartup<end){
                            Frame();var active=Get<PlayableRuntime>("runtime");if(active!=null)launched=active;
                            if(!Get<bool>("preparing")&&Get<bool>("inLobby")){current.status="FAIL";current.reason="Returned to lobby: "+UiFailure()+" runtime="+launched?.Latest?.Failure;break;}
                            if(launched!=null&&launched.IsStopped){current.status="FAIL";current.reason="Runtime stopped during launch: "+launched.Latest?.Failure;break;}
                            if(!Get<bool>("preparing")&&!Get<bool>("inLobby")&&launched?.Latest!=null){ready=true;break;}
                            yield return null;
                        }
                        current.startupSeconds=Time.realtimeSinceStartup-started;
                        if(ready){
                            current.firstTick=launched.Latest.Tick;current.actualMapId=Get<PlayableProfile>("profile").AuthoredMap?.Id;long target=current.firstTick+liveTicks;end=Time.realtimeSinceStartup+liveBudget;
                            while(Time.realtimeSinceStartup<end&&launched.Latest.Tick<target&&!launched.IsStopped&&!Get<bool>("inLobby")&&string.IsNullOrEmpty(launched.Latest.Failure)){Frame();yield return null;}
                            current.lastTick=launched.Latest.Tick;
                            bool live=current.lastTick>=target&&!Get<bool>("inLobby")&&!Get<bool>("preparing")&&!launched.IsStopped&&string.IsNullOrEmpty(launched.Latest.Failure)&&launched.Latest.Entities.Count>0&&Get<Camera>("cameraView").enabled&&Get<PlayableWorld>("world").Actors.Count>0;
                            current.status=live&&current.actualMapId==current.expectedMapId&&current.errors==0?"PASS":"FAIL";
                            current.reason=current.status=="PASS"?"Normal lobby launch, rendered world and "+liveTicks+" live ticks.":"Live/map/error contract failed; failure="+launched.Latest.Failure+" paused="+launched.Latest.Paused+" stopped="+launched.IsStopped;
                        }else if(current.status=="NotRun")current.reason="Startup did not finish within the recorded120s observation budget.";
                    }
                    if(host&&Get<PlayableRuntime>("runtime")!=null)launched=Get<PlayableRuntime>("runtime");
                    if(host&&!string.IsNullOrEmpty(folder)){current.screenshot="map-"+index.ToString("D2")+".png";yield return Capture(Path.Combine(folder,current.screenshot));}
                    if(launched!=null){launched.RequestStop();float end=Time.realtimeSinceStartup+30;while(!launched.IsStopped&&Time.realtimeSinceStartup<end){if(app)Frame();yield return null;}if(!launched.IsStopped){current.status="FAIL";current.reason+="; owned Runtime did not stop within30s";}}
                    if(current.errors>0&&current.status=="PASS"){current.status="FAIL";current.reason="Unity errors during rendering/cleanup.";}
                    Save();TestContext.WriteLine(current.map+" "+current.status+" ticks="+current.firstTick+".."+current.lastTick+" errors="+current.errors+" "+current.reason);
                    if(host)UnityEngine.Object.DestroyImmediate(host);host=null;app=null;current=null;yield return null;yield return null;
                }
                Save();Assert.AreEqual(maps.Length,report.maps.Count);Assert.IsTrue(report.maps.All(m=>m.status=="PASS"),string.Join("\n",report.maps.Where(m=>m.status!="PASS").Select(m=>m.map+": "+m.status+" "+m.reason)));
            }finally{Application.logMessageReceived-=Log;LogAssert.ignoreFailingMessages=previousIgnore;Save();}
        }
    }
}
