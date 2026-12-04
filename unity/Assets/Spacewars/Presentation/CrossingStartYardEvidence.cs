#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
namespace Spacewars.Presentation
{
    // Explicit development-only native review. Normal lobby, runtime and threaded
    // route service remain authoritative; this driver submits one human move.
    public sealed partial class CrossingStartYardEvidence : MonoBehaviour
    {
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
        PlayableBootstrap app;PlayableRuntime runtime;string output;StreamWriter log;
        double started,lastLog;bool finished,reveal;
        static string FrontMap
        {
            get
            {
                var args=Environment.GetCommandLineArgs();
                int index=Array.IndexOf(args,"-weatherFrontMap");
                return index>=0 && index+1<args.Length ? args[index+1] : null;
            }
        }
        static bool PolarReview => Environment.GetCommandLineArgs().Contains("-nereidaWeatherReview");
        static bool HighlandReview => Environment.GetCommandLineArgs().Contains("-highlandWeatherReview");
        static bool WeatherSpectator => FrontMap != null || BasaltReview || HighlandReview || PolarReview;
        static bool BasaltReview => Environment.GetCommandLineArgs().Contains("-basaltCrownWeatherReview");
        static bool DockReview => Environment.GetCommandLineArgs().Contains("-nullDockOrbitReview");
        static bool CityReview => Array.IndexOf(Environment.GetCommandLineArgs(), "-novaCityAtmosphereReview") >= 0;
        bool VisualOnly=>Environment.GetCommandLineArgs().Contains("-crossingYardVisualOnly");
        void LateUpdate(){if(reveal&&app)Get<PlayableWorld>("world")?.InspectionReveal();}
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] static void Install()
        {
            var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-crossingYardEvidence");
            if(i>=0&&i+1<args.Length){var driver=new GameObject("Crossing yard native review").AddComponent<CrossingStartYardEvidence>();driver.output=args[i+1];}
        }
        T Get<T>(string name)=>(T)typeof(PlayableBootstrap).GetField(name,Flags).GetValue(app);
        void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,Flags).SetValue(app,value);
        void Call(string name)=>typeof(PlayableBootstrap).GetMethod(name,Flags).Invoke(app,null);
        static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        static bool FarSpectator => Array.IndexOf(Environment.GetCommandLineArgs(), "-crossingsFarSpectator") >= 0;
        PlayableSnapshot View => FarSpectator || WeatherSpectator ? Get<PlayableSnapshot>("view") : runtime.ParticipantView("player-1");
        IEnumerator Start()
        {
            Directory.CreateDirectory(output);log=new StreamWriter(Path.Combine(output,"ordinary.txt")){AutoFlush=true};started=Time.realtimeSinceStartupAsDouble;
            var stack=new Stack<IEnumerator>();stack.Push(Run());
            while(stack.Count>0)
            {
                bool next=false;object value=null;Exception failure=null;
                try{next=stack.Peek().MoveNext();if(next)value=stack.Peek().Current;}catch(Exception ex){failure=ex;}
                if(failure!=null){Finish("FAIL",failure.ToString());yield break;}
                if(!next){stack.Pop();continue;}
                if(value is IEnumerator nested)stack.Push(nested);else yield return value;
            }
            Finish("PASS",Environment.GetCommandLineArgs().Contains("-thermalRiftReview") ? "Thermal Rift ordinary match and crossing." : Environment.GetCommandLineArgs().Contains("-battlefieldMaterialMap") ? "Battlefield material comparison complete." : Environment.GetCommandLineArgs().Contains("-novaCityMaterialReview")?"City material comparison complete.":Environment.GetCommandLineArgs().Contains("-constructionPadReview")?"Captured vacant pads and building previews in a live match.":Environment.GetCommandLineArgs().Contains("-crossingsRainTiming")?"Paired rain timing complete.":MovieStartMinute.HasValue?"Native atmosphere recording complete.":Environment.GetCommandLineArgs().Contains("-crossingsAtmosphereReview")?"Three Crossings atmosphere visual samples at specified match times.":VisualOnly?"Visual capture only: ordinary lobby and real HUD; gameplay witness is not rerun.":"Native lobby, live HUD, moved mine arrival and AI displacement; no full/device/FPS acceptance.");
        }
        void Finish(string result,string message)
        {
            if(finished)return;finished=true;log.WriteLine(result+" "+message);log.Dispose();File.WriteAllText(Path.Combine(output,"result.txt"),result+"\n"+message);Application.Quit(result=="PASS"?0:2);
        }
        void Update(){if(!finished&&started>0&&Time.realtimeSinceStartupAsDouble-started>360)Finish("FAIL","360-second overall review deadline");}
        IEnumerator Wait(Func<bool> condition,double seconds,string label)
        {
            double end=Time.realtimeSinceStartupAsDouble+seconds;
            while(!condition()&&Time.realtimeSinceStartupAsDouble<end)yield return null;
            Require(condition(),label);log.WriteLine("PASS "+label);
        }
        IEnumerator Shot(string name,Vector3 point,float size)
        {
            var p=Get<PlayableProfile>("profile");var camera=Get<Camera>("cameraView");
            var offset=new Vector3((float)p.CameraOffsetX,(float)p.CameraHeight,(float)p.CameraOffsetZ);
            // An orthographic overview needs room in front of the camera for the nearest edge.
            float distance=Mathf.Max(offset.magnitude,Mathf.Min(size*1.35f,camera.farClipPlane*.5f));
            camera.transform.position=point+offset.normalized*distance;camera.transform.LookAt(point);camera.orthographicSize=size;
            for(int i=0;i<4;i++)yield return null;
            yield return new WaitForEndOfFrame();ScreenCapture.CaptureScreenshot(Path.Combine(output,name+".png"));yield return null;
            log.WriteLine("FRAME "+name+" tick="+View.Tick+" camera="+size);
        }
        IEnumerator CaptureConstructionPads()
        {
            var view=Get<PlayableSnapshot>("view");
            var home=view.Sites.First(s=>s.Ready && s.Owner==view.Owner && s.Site.Kind==PlayableBuildingKind.Headquarters).Site;
            var world=Get<PlayableWorld>("world");var p=Get<PlayableProfile>("profile");var camera=Get<Camera>("cameraView");
            var controls=Get<Spacewars.Input.PlayableInput>("input");
            var mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
            var originalMouse=controls.AssignedMouse;controls.AssignedMouse=mouse;controls.SetFocus(true);
            try{
                IEnumerator Capture(string name,NavPoint position,float zoom){
                    var centre=world.Point(position);
                    camera.transform.position=centre+new Vector3((float)p.CameraOffsetX,(float)p.CameraHeight,(float)p.CameraOffsetZ);
                    camera.transform.LookAt(centre);camera.orthographicSize=zoom;
                    for(int i=0;i<3;i++)yield return null;
                    foreach(bool hover in new[]{false,true}){
                        var at=hover?(Vector2)camera.WorldToScreenPoint(centre):new Vector2(-50,-50);
                        UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse,new UnityEngine.InputSystem.LowLevel.MouseState{position=at});
                        for(int i=0;i<4;i++)yield return null;
                        var preview=app.GetComponentsInChildren<Transform>().FirstOrDefault(t=>t.name.StartsWith("Construction preview ",StringComparison.Ordinal));
                        Require(hover==(preview!=null),name+" hover="+hover+" cursor="+at+" model="+preview?.name);
                        if(hover && name=="ordinary")Require(preview.name=="Construction preview Refinery","Ordinary slot previews the refinery");
                        yield return new WaitForEndOfFrame();
                        ScreenCapture.CaptureScreenshot(Path.Combine(output,name+(hover?"-hover":"-empty")+".png"));
                        yield return null;
                    }
                }
                foreach(var kind in new[]{PlayableBuildingKind.Outpost,PlayableBuildingKind.Mine}){
                    var target=view.PublicSites.Where(s=>s.Kind==kind).OrderBy(s=>(world.Point(s.Position)-world.Point(home.Position)).sqrMagnitude).First();
                    yield return Capture(kind.ToString(),target.Position,kind==PlayableBuildingKind.Outpost?6:4);
                }
                var ordinary=home.Slots.First(s=>!view.Buildings.Any(b=>b.SiteId==home.Id&&b.SlotId==s.Id));
                var defense=home.DefenseSlots(p).First(s=>!view.Buildings.Any(b=>b.SiteId==home.Id&&b.SlotId==s.Id));
                yield return Capture("ordinary",ordinary.Position,4);
                yield return Capture("defense",defense.Position,4);
                log.WriteLine("Construction review profile "+p.ProfileId+"@"+p.Revision);
            }finally{controls.AssignedMouse=originalMouse;UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);}
        }
        IEnumerator Run()
        {
            Require(Environment.GetCommandLineArgs().Contains("-noaudio")&&Environment.GetCommandLineArgs().Contains("-muted"),"quiet startup");
            yield return Wait(()=>{app=UnityEngine.Object.FindFirstObjectByType<PlayableBootstrap>();return app&&Get<VisualElement>("lobbyScreen")!=null;},120,"ordinary lobby ready");
            yield return Wait(()=>Get<NativeMainMenu>("nativeMainMenu")?.ScreenRoot!=null,10,"native main menu ready");
            Get<NativeMainMenu>("nativeMainMenu").ScreenRoot.Q<Button>("main-play").Focus();Get<NativeMenuNavigation>("menuNavigation").Activate();
            yield return Wait(()=>Get<VisualElement>("lobbyScreen").style.display.value==DisplayStyle.Flex,10,"play button enters lobby");
            var lobby=Get<VisualElement>("lobbyScreen");
            if(Environment.GetCommandLineArgs().Contains("-thermalRiftReview")){yield return ReviewThermalRift(lobby);yield break;}
            lobby.Q<DropdownField>("lobby-map-choice").value=FrontMap == "grove" ? CrimsonGroveMap.DisplayName : FrontMap=="range" ? "Полигон (8)" : FrontMap=="moon" ? DeafMirrorMap.DisplayName : FrontMap == "meridian" ? WhiteMeridianMap.DisplayName : FrontMap == "city" ? AntennaCityMap.DisplayName : PolarReview ? PlayableBootstrap.NereidaLobbyName : HighlandReview ? MossHighlandMap.DisplayName : BasaltReview ? BasaltCrownMap.DisplayName : DockReview ? NullDockMap.DisplayName : CityReview ? AntennaCityMap.DisplayName : "Переправа (2)";
            string[] args = Environment.GetCommandLineArgs();
            int materialMap = Array.IndexOf(args, "-battlefieldMaterialMap");
            if (materialMap >= 0)
            {
                var choice = lobby.Q<DropdownField>("lobby-map-choice");
                string requested = args[materialMap+1];
                Require(choice.choices.Contains(requested), "Unknown map: " + requested + " choices=" + string.Join(", ",choice.choices));
                choice.value = requested;
            }
            var setup=Get<NativeLobbyConfiguration>("lobbySetup");setup.HasExplicitSeed=true;// Keep the render comparison on the same match when weather scheduling changes.
            setup.ExplicitSeed=FarSpectator ? 22 : MovieStartMinute.HasValue ? FindMovieSeed(MovieStartMinute.Value) : 7;
            if (FarSpectator || WeatherSpectator)
            {
                setup.InitializeParticipants();
                foreach (var participant in setup.Participants) { participant.Human=false; participant.ScreenSlot=-1; }
            }
            Set("battleHudUnattended",true);Call("LaunchLobbyMatch");
            yield return Wait(()=>!Get<bool>("inLobby")&&!Get<bool>("preparing"),120,"ordinary match launched");
            runtime=Get<PlayableRuntime>("runtime");Require(runtime!=null,"runtime");var profile=Get<PlayableProfile>("profile");if (materialMap < 0) Require(FrontMap=="grove" ? profile.AuthoredMap is CrimsonGroveMap : FrontMap=="range" ? profile.AuthoredMap is AiTestMap : FrontMap=="moon" ? profile.AuthoredMap is DeafMirrorMap : FrontMap == "meridian" ? profile.AuthoredMap is WhiteMeridianMap : FrontMap == "city" ? profile.AuthoredMap is AntennaCityMap : PolarReview ? profile.AuthoredMap is NereidaMap : HighlandReview ? profile.AuthoredMap is MossHighlandMap : BasaltReview ? profile.AuthoredMap is BasaltCrownMap : DockReview ? profile.AuthoredMap is NullDockMap : CityReview ? profile.AuthoredMap is AntennaCityMap : profile.AuthoredMap is ThreeCrossingsMap,"requested map");
            yield return Wait(()=>View.Tick>=5,10,"live simulation");
            if (materialMap >= 0)
            {
                var headquarters = View.Buildings.First(b=>b.Owner==View.Owner && b.Kind==PlayableBuildingKind.Headquarters);
                log.WriteLine("map=" + profile.AuthoredMap.Id);
                yield return CompareCityMaterials(profile, Get<PlayableWorld>("world").Point(headquarters.Position));
                yield break;
            }
            if (Environment.GetCommandLineArgs().Contains("-novaCityMaterialReview"))
            {
                Require(CityReview, "Nova City selected for material comparison");
                yield return CompareCityMaterials(profile);
                yield break;
            }
            if(Environment.GetCommandLineArgs().Contains("-constructionPadReview")){
                yield return CaptureConstructionPads();yield break;
            }
            if (FarSpectator)
            {
                Require(Get<bool>("spectatorMode") && View.Participants.All(p=>p.Control==OfflineControl.Ai), "global spectator with AI opponents");
                yield return MeasureRainFrameCost(new NavPoint(0,0));
                yield break;
            }
            if (WeatherSpectator)
            {
                Require(Get<bool>("spectatorMode") && MovieStartMinute.HasValue, "public spectator weather recording");
                yield return RecordAtmosphereMovies(profile, new NavPoint(0,0), MovieStartMinute.Value);
                yield break;
            }
            var home=View.Buildings.Single(b=>b.Owner==View.Owner&&b.Kind==PlayableBuildingKind.Headquarters);
            if (Environment.GetCommandLineArgs().Contains("-crossingsRainTiming"))
            {
                yield return MeasureRainFrameCost(home.Position);
                yield break;
            }
            if (MovieStartMinute.HasValue)
            {
                yield return RecordAtmosphereMovies(profile, home.Position, MovieStartMinute.Value);
                yield break;
            }
            if (Environment.GetCommandLineArgs().Contains("-crossingsAtmosphereReview"))
            {
                var atmosphere = Get<CrossingsAtmosphere>("atmosphere");
                Require(atmosphere != null, "ordinary atmosphere initialized");
                var center = new Vector3((float)home.Position.X,0,(float)home.Position.Z);
                log.WriteLine($"profile={Get<NativeBalanceStore>("balanceStore")?.ActiveIdentity} atmosphere={atmosphere.Profile.id}@{atmosphere.Profile.revision} startMinute={atmosphere.StartMinute}");
                IEnumerator Frame(string name, double seconds)
                {
                    app.ReviewAtmosphereSeconds = seconds;
                    yield return Shot(name, center, 19);
                    var light = Get<Light>("atmosphereSun");
                    log.WriteLine($"sample={name} seconds={seconds} euler={light.transform.eulerAngles} intensity={light.intensity} weather={atmosphere.Weather(seconds)}");
                }
                yield return Frame("start", 0);
                yield return Frame("five-minutes", 300);
                yield return Frame("night", (atmosphere.Profile.cycleMinutes * .78 - atmosphere.StartMinute) * 60);
                double rainy = 0;
                while (rainy < 18000 && atmosphere.Weather(rainy).x < .5f) rainy += 5;
                Require(rainy < 18000, "rain spell found");
                yield return Frame("rain", rainy);
                yield break;
            }
            var scout=View.Entities.Single(e=>e.Owner==View.Owner);var mine=View.Sites.Where(s=>s.Site.Kind==PlayableBuildingKind.Mine).OrderBy(s=>Distance(s.Site.Position,home.Position)).First().Site;
            var origins=View.Participants.Where(p=>p.Id!="player-1").Select(p=>new {p.Id,Position=runtime.ParticipantView(p.Id).Entities.First(e=>e.Owner==runtime.ParticipantView(p.Id).Owner).Position}).ToArray();
            log.WriteLine("seed=7 map="+profile.AuthoredMap.Id+"@"+profile.AuthoredMap.Revision+" home="+home.SiteId+" mine="+mine.Id+" target="+mine.Position.X+","+mine.Position.Z);
            yield return Shot("gameplay-start",new Vector3((float)home.Position.X,0,(float)home.Position.Z),(float)profile.CameraOrthoSize);
            yield return Shot("gameplay-start-close",new Vector3((float)(home.Position.X+mine.Position.X)*.5f,0,(float)home.Position.Z),(float)profile.CameraMinZoom);
            if(VisualOnly)
            {
                reveal=true;
                yield return Shot("gameplay-yard-revealed",new Vector3(-40,0,44),22);
                yield return Shot("gameplay-curb-revealed",new Vector3(-29,0,44),9);
                yield return Shot("gameplay-mine-revealed",new Vector3((float)mine.Position.X,0,(float)mine.Position.Z),8);
                yield return Shot("gameplay-tractor-revealed",new Vector3(-54,0,26),8);
                yield return Shot("gameplay-tractor-normal",new Vector3(-54,0,26),22);
                yield return Shot("gameplay-tractor-far",new Vector3(-54,0,26),44);
                foreach(var kind in CrossingIndustrialFleet.Kinds)
                {
                    var machine=UnityEngine.Object.FindObjectsByType<CrossingSceneryDetail>(FindObjectsSortMode.None).Where(o=>o.name=="Yard — "+kind).OrderBy(o=>Vector3.Dot(o.transform.forward,new Vector3((float)profile.CameraOffsetX,0,(float)profile.CameraOffsetZ).normalized)).Last();
                    var point=machine.transform.position;
                    foreach(var size in new[]{(float)profile.CameraMinZoom,(float)profile.CameraOrthoSize,32f,52f})
                    {
                        yield return Shot("fleet-"+kind+"-zoom"+size,point,size);
                        var lod=machine.GetComponent<ModelDetailLod>();log.WriteLine("FLEET "+kind+" position="+point+" zoom="+size+" LOD="+lod.Level+" triangles="+machine.GetComponent<MeshFilter>().sharedMesh.triangles.Length/3);
                    }
                }
                yield break;
            }
            var target=new NavPoint(mine.Position.X,mine.Position.Z-Math.Sign(mine.Position.Z)*(profile.MineFootprintRadius+profile.Navigation.ArrivalSlotSpacing));
            Require(runtime.TrySubmit(new PlayableCommand(runtime.Generation,runtime.HumanSequenceWatermark+1,"player-1",PlayableCommandKind.Move,new[]{scout.Id},target).AsHuman()).Accepted,"human move accepted");
            long initialTick=View.Tick;double deadline=Time.realtimeSinceStartupAsDouble+110;bool arrived=false,aiMoved=false;
            while(View.Tick-initialTick<1800&&Time.realtimeSinceStartupAsDouble<deadline)
            {
                var v=View;Require(string.IsNullOrEmpty(v.Failure),"runtime failure: "+v.Failure);Require(!v.Paused,"unexpected pause");
                var unit=v.Entities.Single(e=>e.Id==scout.Id);arrived|=unit.NavigationOutcome==NavigationOutcome.Arrived&&Distance(unit.Position,target)<1.4;
                aiMoved|=origins.Any(o=>runtime.ParticipantView(o.Id).Entities.Any(e=>e.Owner==runtime.ParticipantView(o.Id).Owner&&Distance(e.Position,o.Position)>2));
                if(Time.realtimeSinceStartupAsDouble-lastLog>1){lastLog=Time.realtimeSinceStartupAsDouble;log.WriteLine("tick="+v.Tick+" scout="+unit.Position.X+","+unit.Position.Z+" outcome="+unit.NavigationOutcome+" aiMoved="+aiMoved);}
                if(arrived&&aiMoved)break;yield return null;
            }
            yield return Shot("gameplay-mine",new Vector3((float)mine.Position.X,0,(float)mine.Position.Z),(float)profile.CameraMinZoom);
            Require(arrived,"scout arrival at relocated mine within 1800 ticks/110 seconds");Require(aiMoved,"native AI leaves home");
        }
        static double Distance(NavPoint a,NavPoint b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));
    }
}
#endif
