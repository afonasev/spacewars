using System;
using System.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation.Ai;
using System.Collections;
using UnityEngine.TestTools;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

public sealed class NativeLobbyUiTests
{
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    private GameObject host;
    private PlayableBootstrap app;
    private T Get<T>(string name)=>(T)typeof(PlayableBootstrap).GetField(name,Flags).GetValue(app);
    private void Call(string name)=>typeof(PlayableBootstrap).GetMethod(name,Flags).Invoke(app,null);
    [SetUp] public void Setup()
    {
        host=new GameObject("Lobby test");app=host.AddComponent<PlayableBootstrap>();app.enabled=false;
        typeof(PlayableBootstrap).GetField("profile",Flags).SetValue(app,PlayableProfile.ThreeCrossingsDefault);
        Call("CreateWorld");Call("CreateHud");Call("CreateSpectatorHud");
        typeof(PlayableBootstrap).GetField("input",Flags).SetValue(app,host.AddComponent<Spacewars.Input.PlayableInput>());
        Call("CreateLobby");
    }
    [TearDown] public void Teardown(){UnityEngine.Object.DestroyImmediate(host);}
    [UnityTest] public IEnumerator RenderedUnitPoseUsesSubstepsAndSnapsPauseAndNewVisibility()
    {
        var profile=PlayableProfile.ThreeCrossingsDefault;var world=Get<PlayableWorld>("world");world.InspectionReveal();
        void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,Flags).SetValue(app,value);
        PlayableEntitySnapshot Unit(double x)=>new PlayableEntitySnapshot(3,PlayableOwner.Player,PlayableEntityKind.Explorer,new NavPoint(x,-46),100,true,0,0,0);
        PlayableSnapshot Frame(PlayableEntitySnapshot e,long tick,bool pause=false)=>new PlayableSnapshot(profile.ProfileId,profile.Revision,71,7,tick+1,tick,
            RuntimeStatus.Running,pause,PlayableMatchOutcome.Playing,0,new NavGeometry(profile.ArenaHalfExtent,Array.Empty<NavObstacle>(),1),
            e==null?Array.Empty<PlayableEntitySnapshot>():new[]{e},Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null);
        Set("inLobby",false);Set("preparing",false);Set("paused",false);
        var before=Unit(-36);Set("view",Frame(before,0));Call("Render");
        var target=Unit(-35);var received=Frame(target,1);Set("view",received);
        var motion=Get<PlayableUnitMotion>("unitMotion");motion.BeginFrame(received);motion.Sample(target,Time.realtimeSinceStartup-1d/60d);
        Call("Render");var actual=world.Actors[3].Root.position;
        Assert.Greater(actual.x,-36);Assert.Less(actual.x,-35);Assert.AreEqual(-35,target.Position.X,"Render must not mutate authority position");
        string evidence=Environment.GetEnvironmentVariable("SPACEWARS_MOTION_EVIDENCE");
        if(!string.IsNullOrEmpty(evidence)){
            var camera=Get<Camera>("cameraView");camera.transform.position=actual+new Vector3(0,9,-10);camera.transform.LookAt(actual);camera.orthographic=true;camera.orthographicSize=5;Call("Render");
            var previous=camera.targetTexture;var active=RenderTexture.active;var texture=RenderTexture.GetTemporary(640,360,24);Texture2D png=null;
            try{camera.targetTexture=texture;camera.Render();RenderTexture.active=texture;png=new Texture2D(640,360,TextureFormat.RGB24,false);
                png.ReadPixels(new Rect(0,0,640,360),0,0);png.Apply();System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(evidence));System.IO.File.WriteAllBytes(evidence,png.EncodeToPNG());}
            finally{camera.targetTexture=previous;RenderTexture.active=active;RenderTexture.ReleaseTemporary(texture);if(png)UnityEngine.Object.DestroyImmediate(png);}
        }
        Set("view",Frame(target,1,true));Call("Render");Assert.AreEqual(-35,world.Actors[3].Root.position.x);
        yield return null;Call("Render");Assert.AreEqual(-35,world.Actors[3].Root.position.x);
        Set("view",Frame(null,2));Call("Render");Assert.False(world.Actors.ContainsKey(3));
        var appeared=Unit(-33);Set("view",Frame(appeared,2));Call("Render");Assert.AreEqual(-33,world.Actors[3].Root.position.x);
    }
    [UnityTest] public IEnumerator QuietStartupFlagSuppressesSourcesBeforePlaybackWithoutChangingSavedGain()
    {
        CollectionAssert.Contains(Environment.GetCommandLineArgs(),"-noaudio","Quiet QA must disable the audio module before Unity initializes.");
        CollectionAssert.Contains(Environment.GetCommandLineArgs(),"-muted","Application quiet startup switch must reach Unity.");
        Assert.True(NativeQuietStartup.IsQuietArguments(new[]{"game","-muted"}));
        Assert.True(NativeQuietStartup.IsQuietArguments(new[]{"game","-noaudio"}));
        Assert.False(NativeQuietStartup.IsQuietArguments(new[]{"game","-muted-extra","/path/-muted"}));
        const string key="spacewars.ui.volume";bool present=PlayerPrefs.HasKey(key);float saved=PlayerPrefs.GetFloat(key,-17);
        Assert.True(NativeQuietStartup.Enabled);
        var isolated=new GameObject("Quiet pre-clip source");var early=NativeQuietStartup.AddSource(isolated);
        Assert.IsNull(early.clip);Assert.True(early.mute);Assert.False(early.playOnAwake);UnityEngine.Object.DestroyImmediate(isolated);
        Call("InitializeMusic");Call("InitializeGameplayAudio");
        Assert.AreEqual(0,host.GetComponentsInChildren<AudioSource>(true).Length,"Silent startup must avoid creating project audio sources.");
        for(int frame=0;frame<8;frame++){Call("UpdateMusic");Call("UpdateGameplayAudio");yield return null;
            Assert.AreEqual(0,host.GetComponentsInChildren<AudioSource>(true).Length,"Silent updates must not create delayed audio sources.");}
        Assert.AreEqual(present,PlayerPrefs.HasKey(key));Assert.AreEqual(saved,PlayerPrefs.GetFloat(key,-17));
    }
    [UnityTest] public IEnumerator MapAtmosphereMatchesTerrainAndFitsBelowPreview()
    {
        Call("ShowLobby");var root=Get<VisualElement>("root");var lobby=Get<VisualElement>("lobbyScreen");
        var choice=lobby.Q<DropdownField>("lobby-map-choice");
        var maps=new[]{
            ("Переправа (2)",typeof(ThreeCrossingsMap),2,"crossings",
                "После первого пиратского налёта паромщик с сыном условились о сигнале. Два коротких гудка означали «выходи встречать», один долгий — «уводи людей от воды». Через неделю пираты взяли паром и велели хозяину созвать посёлок к причалу. Он потянул за шнур. На берегу сын обернулся лишь однажды — после громкого выстрела одинокий гудок всё ещё надрывно тянулся над рекой."),
            (NullDockMap.DisplayName,typeof(NullDockMap),2,"null-dock",
                "Первый пуск опытного магнитного двигателя в Нулевом доке назначили на шесть утра. Без пяти шесть стальная ложка в кружке у механика повернулась ручкой к переборке. Его двигатель стоял обесточенный. По ту сторону переборки, в соседнем ангаре, инженеры конкурирующей корпорации уже испытывали второй — собранный по украденным чертежам его изобретения."),
            (BasaltCrownMap.DisplayName,typeof(BasaltCrownMap),2,"basalt",
                "Первую зиму колонисты пережили в кольце чёрных скал. На площади до сих пор лежат плиты с именами семей, деливших тогда одну печь. В короткое затишье молодой наёмник нашёл на камне фамилию деда. Ещё полчаса назад площадь занимал отряд противника. Кто-то из них почему-то смахнул пепел именно с этой фамилии."),
            (MossHighlandMap.DisplayName,typeof(MossHighlandMap),4,"moss",
                "Старый землемер дважды провёл границу по нагорью. На карте для посёлка родник остался у пастухов, на карте для рудной компании оказался за её оградой. За вторую работу ему заплатили столько, что он смог улететь на Землю. Следующей весной пастухи подняли стада и увидели у воды чужой караул."),
            (WhiteMeridianMap.DisplayName,typeof(WhiteMeridianMap),4,"meridian",
                "Имя корабля на борту давно съела соль. На открытой частоте всё ещё звучит голос женщины, успевшей перед крушением передать координаты и попросить о помощи. Спасатели прилетели много лет назад и никого не нашли. Теперь пилоты, пересекая эту часть сектора, настраиваются на её голос и по нему сверяют курс."),
            ("Нереида (4)",typeof(NereidaMap),4,"nereida",
                "У пилотов, летающих на Нереиду, есть обычай. В свой первый рейс новичок везёт для зимовщиков что-нибудь свежее, хоть одно яблоко. Когда за посадочные вышки начались бои, снабжение колонии взяла на себя частная военная компания. Первый её пилот спустился на лёд в бронежилете. Из кармана у него торчала веточка винограда."),
            (ThermalRiftMap.DisplayName,typeof(ThermalRiftMap),4,"thermal-rift",
                "На картах снабжения здесь числилась одна метеобудка. Дежурная по станции первой поняла, что их нашли. Пилот грузового рейса попросил посадку у второй турбины. С воздуха сквозь пар её не разглядеть."),
            ("Огненный разлом (6)",typeof(FoundryMap),6,"foundry",
                "В ту ночь пол литейного цеха треснул от печи до самых ворот. Мастер вывел смену, пересчитал людей под дождём из пепла и только тогда заметил, что всё ещё держит в руке мелок. Теперь у разлома снова льют металл. На первом ковше рабочие выбили фамилии семей, которые отстроили завод. Покупателю из столицы колонии пришлось трижды повышать цену, прежде чем он понял, что ковш ему не продадут. В следующий раз он прислал охрану."),
            (AntennaCityMap.DisplayName,typeof(AntennaCityMap),6,"nova-city",
                "В Нова-Сити можно продать руду, купить буксир и набрать команду, ни разу не перейдя улицу. В сезон дождей это особенно удобно. Под навесом закусочной у биржи капитаны пьют кофе и слушают портовую частоту. За причалы бьются наёмники двух корпораций. С утра плату за разгрузку объявляли уже трижды, и каждый раз у диспетчера был другой голос."),
            (DeafMirrorMap.DisplayName,typeof(DeafMirrorMap),8,"deaf-mirror",
                "Раз в год обсерватория отдавала колонистам час связи с Землёй. К антеннам приходили с новорождёнными на руках, чтобы родные когда-нибудь услышали их первый крик. В тот год час выкупила корпорация. Пока на западном берегу её связисты зачитывали приказы флоту, с восточного успели передать короткую запись. На далекой земле маленькая девочка впервые услышала голос отца, который сразу после ее рождения отправился на фронтир, чтобы прокормить семью."),
            (CrimsonGroveMap.DisplayName,typeof(CrimsonGroveMap),8,"crimson-grove",
                "Геологи прозвали багряные заросли на склонах котловины певчим лесом. Стоило ударить молотком по одной хрустальной ветви, и соседние тихо отзывались ей до самого дна. В ночь обстрела старый шахтёр долго слушал этот перезвон у входа в штольню. Потом вернулся к своим и велел разбудить смену. Он узнал голос гряды прямо над ними."),
            ("Полигон (8)",typeof(AiTestMap),8,"polygon",
                "Здесь испытывали автономные боевые соединения для войны, которая тогда казалась далёкой. Приказ о завершении испытаний так и не поступил.")};
        CollectionAssert.AreEqual(maps.Select(map=>map.Item1).ToArray(),choice.choices);
        var panel=host.GetComponent<UIDocument>().panelSettings;
        var layoutFailures=new System.Collections.Generic.List<string>();
        foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(1600,1000),new Vector2Int(1280,720),new Vector2Int(800,620),new Vector2Int(760,900)})
        {
            var image=new RenderTexture(size.x,size.y,24);image.Create();panel.targetTexture=image;
            bool narrow=size.x<1000;
            float uiScale=OrbitalTheme.ReadableScale(size.x,size.y);
            root.style.width=size.x/uiScale;root.style.height=size.y/uiScale;
            try
            {
                foreach(var (name,terrain,capacity,slug,story) in maps)
                {
                    choice.value=name;for(int frame=0;frame<8;frame++)yield return null;
                    Assert.AreEqual(terrain==typeof(FoundryMap),Get<NativeLobbyConfiguration>("lobbySetup").Foundry);
                    var profile = Get<PlayableProfile>("profile");
                    Assert.AreEqual(terrain, profile.AuthoredMap.GetType());
                    if (terrain == typeof(ThermalRiftMap))
                    {
                        Assert.True(Get<NativeLobbyConfiguration>("lobbySetup").ThermalRift);
                        Assert.AreEqual("thermal-rift-v1", profile.AuthoredMap.Id);
                        Assert.AreEqual(ThermalRiftMap.PreviousHeadquartersRevision + 1, profile.AuthoredMap.Revision);
                    }
                    string key = PreparedMapCache.MapKey(profile.AuthoredMap);
                    var packaged = PreparedMapCache.ReadPackaged(PlayableTacticalMapTerrain.OverheadGroup(key));
                    Assert.IsNotNull(packaged, key);
                    Assert.IsNull(Resources.Load<TextAsset>("PreparedMaps/Minimap-" + key), key);
                    Assert.IsNull(Resources.Load<TextAsset>("PreparedMaps/TacticalMinimap-" + key), key);
                    var texture = Get<Texture2D>("lobbyTerrain");
                    Assert.IsNotNull(texture, key);
                    Assert.AreSame(texture, typeof(PlayableMapSurface).GetField("terrain", Flags).GetValue(Get<PlayableMapSurface>("lobbyPreview")));
                    var expected = new Texture2D(2, 2, TextureFormat.RGB24, false, true);
                    try
                    {
                        Assert.IsTrue(expected.LoadImage(packaged), key);
                        Assert.AreEqual(expected.width, texture.width, key);
                        Assert.AreEqual(PreparedMapCache.Hash(expected.GetRawTextureData()),
                            PreparedMapCache.Hash(texture.GetRawTextureData()), key + " exact overhead pixels");
                    }
                    finally { UnityEngine.Object.Destroy(expected); }
                    Assert.AreEqual(capacity,Get<NativeLobbyConfiguration>("lobbySetup").LobbyCapacity(Get<PlayableProfile>("profile")));
                    StringAssert.EndsWith(" ("+capacity+")",choice.value);
                    Assert.IsNull(lobby.Q("lobby-map-capacity"));
                    var description=lobby.Q<Label>("lobby-map-description");
                    Assert.AreEqual(story,description.text);
                    bool storyVisible=!narrow||terrain!=typeof(AiTestMap);
                    Assert.AreEqual(storyVisible?DisplayStyle.Flex:DisplayStyle.None,description.resolvedStyle.display);
                    var previewBounds=Get<PlayableMapSurface>("lobbyPreview").worldBound;
                    string output=Environment.GetEnvironmentVariable("MAP_COPY_EVIDENCE");
                    if(!string.IsNullOrEmpty(output))
                    {
                        var prior=RenderTexture.active;RenderTexture.active=image;var png=new Texture2D(size.x,size.y,TextureFormat.RGB24,false);png.ReadPixels(new Rect(0,0,size.x,size.y),0,0);png.Apply();
                        System.IO.Directory.CreateDirectory(output);System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,slug+"-"+size.x+"x"+size.y+".png"),png.EncodeToPNG());RenderTexture.active=prior;UnityEngine.Object.Destroy(png);
                    }
                    try
                    {
                        float minPreviewSide=narrow?(size.y<740?(storyVisible?136:100):150):160;
                        Assert.That(previewBounds.height, Is.GreaterThanOrEqualTo(minPreviewSide-.5f), key);
                        if (size == new Vector2Int(1280,800))
                            Assert.That(previewBounds.height, Is.EqualTo(389).Within(2f), key + " enlarged preview");
                        Assert.That(previewBounds.height, Is.LessThanOrEqualTo(389.5f), key + " preview cap");
                        Assert.That(previewBounds.width, Is.EqualTo(previewBounds.height).Within(1f), key);
                        var card=Get<VisualElement>("mapPanel").worldBound;
                        Assert.GreaterOrEqual(card.yMin, root.worldBound.yMin-.5f, key + " map panel fits viewport");
                        Assert.LessOrEqual(card.yMax, root.worldBound.yMax+.5f, key + " map panel fits viewport");
                        if(narrow)
                            Assert.GreaterOrEqual(previewBounds.xMin,choice.worldBound.xMax-.5f,key);
                        else
                            Assert.GreaterOrEqual(previewBounds.yMin,choice.worldBound.yMax,key);
                        if(storyVisible)
                        {
                            if(narrow)
                            {
                                Assert.LessOrEqual(description.worldBound.xMax,previewBounds.xMin,key);
                                Assert.GreaterOrEqual(description.worldBound.yMin,choice.worldBound.yMax,key);
                            }
                            else Assert.GreaterOrEqual(description.worldBound.yMin,previewBounds.yMax,key);
                            Assert.GreaterOrEqual(description.worldBound.yMin,card.yMin,key);
                            Assert.LessOrEqual(description.worldBound.yMax,card.yMax,key);
                            Assert.LessOrEqual(description.worldBound.xMax,card.xMax,key);
                            float textHeight=description.MeasureTextSize(story,description.contentRect.width,VisualElement.MeasureMode.Exactly,0,VisualElement.MeasureMode.Undefined).y;
                            Assert.GreaterOrEqual(description.contentRect.height+.5f,textHeight,key);
                        }
                        Assert.LessOrEqual(Get<VisualElement>("mapPanel").worldBound.xMax,root.worldBound.xMax);
                    }
                    catch(AssertionException error){layoutFailures.Add($"{name} {size.x}×{size.y}: {error.Message}");}
                }
            }
            finally{panel.targetTexture=null;image.Release();UnityEngine.Object.Destroy(image);}
        }
        Assert.IsEmpty(layoutFailures,string.Join("\n",layoutFailures));
    }
    [UnityTest] public IEnumerator CaptureCurrentMinimapGallery()
    {
        string output=Environment.GetEnvironmentVariable("MINIMAP_GALLERY_EVIDENCE");
        if(string.IsNullOrWhiteSpace(output))Assert.Ignore("Set MINIMAP_GALLERY_EVIDENCE for an explicit visual capture.");
        Call("ShowLobby");var root=Get<VisualElement>("root");var lobby=Get<VisualElement>("lobbyScreen");
        var choice=lobby.Q<DropdownField>("lobby-map-choice");var preview=Get<PlayableMapSurface>("lobbyPreview");
        var panel=host.GetComponent<UIDocument>().panelSettings;
        var image=new RenderTexture(1280,800,24);image.Create();panel.targetTexture=image;root.style.width=1280;root.style.height=800;
        var captures=new[]{
            ("Переправа (2)","three-crossings"),
            (NullDockMap.DisplayName,"null-dock"),
            (BasaltCrownMap.DisplayName,"basalt-crown"),
            (MossHighlandMap.DisplayName,"moss-highland"),
            (WhiteMeridianMap.DisplayName,"white-meridian"),
            ("Огненный разлом (6)","foundry"),
            (AntennaCityMap.DisplayName,"nova-city"),
            (DeafMirrorMap.DisplayName,"deaf-mirror"),
            (CrimsonGroveMap.DisplayName,"crimson-grove"),
            ("Полигон (8)","ai-test")};
        try
        {
            foreach(var (mapName,fileName) in captures)
            {
                Assert.Contains(mapName,choice.choices);choice.value=mapName;
                preview.style.width=180;preview.style.height=180;preview.style.minHeight=180;preview.style.maxHeight=180;preview.style.flexGrow=0;preview.style.flexShrink=0;
                for(int frame=0;frame<8;frame++)yield return null;
                var bounds=preview.worldBound;int x=Mathf.RoundToInt(bounds.xMin),y=Mathf.RoundToInt(800-bounds.yMax);
                if(bounds.width<179||bounds.height<179||x<0||y<0||x+180>1280||y+180>800)throw new InvalidOperationException("Minimap capture bounds: "+bounds);
                var prior=RenderTexture.active;RenderTexture.active=image;
                var png=new Texture2D(180,180,TextureFormat.RGB24,false);
                try{png.ReadPixels(new Rect(x,y,180,180),0,0);png.Apply();System.IO.Directory.CreateDirectory(output);System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,fileName+".png"),png.EncodeToPNG());}
                finally{RenderTexture.active=prior;UnityEngine.Object.Destroy(png);}
            }
            choice.value=WhiteMeridianMap.DisplayName;
            for(int frame=0;frame<8;frame++)yield return null;
            var profile=Get<PlayableProfile>("profile");var sites=profile.AuthoredMap.Sites(profile);
            var outposts=sites.Where(s=>s.Kind==PlayableBuildingKind.Outpost).ToArray();
            var marks=sites.Select(s=>new PlayableMapMark(s.Id,s.Position,s.Kind,MapMarkState.Ready,
                s.Kind==PlayableBuildingKind.Headquarters&&s.Id<=4?(PlayableOwner?)(s.Id-1):
                s.Id==outposts[0].Id?PlayableOwner.Player:s.Id==outposts[1].Id?PlayableOwner.Enemy:null)).ToList();
            foreach(var pair in new[]{(site:sites.First(s=>s.Kind==PlayableBuildingKind.Headquarters),owner:PlayableOwner.Player),
                                      (site:outposts[0],owner:PlayableOwner.Player),(site:outposts[1],owner:PlayableOwner.Enemy)})
                foreach(var slot in pair.site.Slots.Take(2))marks.Add(new PlayableMapMark(1000+marks.Count,slot.Position,
                    slot.Id==1?PlayableBuildingKind.Factory:PlayableBuildingKind.Refinery,MapMarkState.Ready,pair.owner));
            preview.SetPublic(marks,profile.ArenaHalfExtent);
            for(int frame=0;frame<4;frame++)yield return null;
            var sample=preview.worldBound;var old=RenderTexture.active;RenderTexture.active=image;
            var occupied=new Texture2D(180,180,TextureFormat.RGB24,false);
            try{occupied.ReadPixels(new Rect(Mathf.RoundToInt(sample.xMin),Mathf.RoundToInt(800-sample.yMax),180,180),0,0);occupied.Apply();System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,"white-meridian-occupied.png"),occupied.EncodeToPNG());}
            finally{RenderTexture.active=old;UnityEngine.Object.Destroy(occupied);}
        }
        finally{panel.targetTexture=null;image.Release();UnityEngine.Object.Destroy(image);}
    }
    [UnityTest] public IEnumerator BasaltCrownSelectsTwoDiagonalSeatsAndPublicPreview()
    {
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        var mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        try{
        Call("BindLobbyDevices");Call("ShowLobby");var lobby=Get<VisualElement>("lobbyScreen");
        lobby.Q<DropdownField>("lobby-map-choice").value=BasaltCrownMap.DisplayName;
        for(int frame=0;frame<8;frame++)yield return null;
        var setup=Get<NativeLobbyConfiguration>("lobbySetup");var p=Get<PlayableProfile>("profile");
        Assert.True(setup.BasaltCrown);Assert.False(setup.Foundry);Assert.False(setup.AiTestMap);
        Assert.AreEqual(2,setup.Capacity(p));Assert.AreEqual(2,setup.Participants.Count);Assert.IsNull(Get<PlayableRuntime>("runtime"));
        Assert.True(p.AuthoredMap is BasaltCrownMap);Assert.AreEqual(new NavPoint(-40,-32),p.Headquarters(PlayableOwner.Player));
        StringAssert.EndsWith(" (2)",lobby.Q<DropdownField>("lobby-map-choice").value);
        StringAssert.Contains("в кольце чёрных скал",lobby.Q<Label>("lobby-map-description").text);
        Assert.Greater(Get<Texture2D>("lobbyTerrain").GetPixels32().Distinct().Count(),2);
        Assert.True(Get<Button>("launchButton").enabledSelf);
        Call("LaunchLobbyMatch");
        float deadline=Time.realtimeSinceStartup+12;
        while(Get<PlayableRuntime>("runtime")==null&&Time.realtimeSinceStartup<deadline)yield return null;
        var runtime=Get<PlayableRuntime>("runtime");Assert.NotNull(runtime);Assert.True(runtime.Latest.ActiveProfile.AuthoredMap is BasaltCrownMap);
        Assert.AreEqual(2,runtime.Latest.Participants.Count);Assert.IsNull(runtime.Latest.Failure);
        runtime.RequestStop();float stopDeadline=Time.realtimeSinceStartup+3;
        while(!runtime.IsStopped&&Time.realtimeSinceStartup<stopDeadline)yield return null;
        Assert.True(runtime.IsStopped);
        }finally{UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);}
    }
    [UnityTest] public IEnumerator MossHighlandSelectsFourSeatsAndLaunchesNativeAuthority()
    {
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        var mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        try{
        Call("BindLobbyDevices");Call("ShowLobby");var lobby=Get<VisualElement>("lobbyScreen");
        lobby.Q<DropdownField>("lobby-map-choice").value=MossHighlandMap.DisplayName;
        for(int frame=0;frame<8;frame++)yield return null;
        var setup=Get<NativeLobbyConfiguration>("lobbySetup");var p=Get<PlayableProfile>("profile");
        Assert.True(setup.MossHighland);Assert.False(setup.Foundry);Assert.False(setup.AiTestMap);
        Assert.AreEqual(4,setup.Capacity(p));Assert.AreEqual(4,setup.Participants.Count);Assert.IsNull(Get<PlayableRuntime>("runtime"));
        Assert.True(p.AuthoredMap is MossHighlandMap);Assert.AreEqual(new NavPoint(-38,-38),p.Headquarters(PlayableOwner.Player));
        StringAssert.EndsWith(" (4)",lobby.Q<DropdownField>("lobby-map-choice").value);
        StringAssert.Contains("Старый землемер",lobby.Q<Label>("lobby-map-description").text);
        Assert.Greater(Get<Texture2D>("lobbyTerrain").GetPixels32().Distinct().Count(),2);
        Assert.True(Get<Button>("launchButton").enabledSelf);
        Call("LaunchLobbyMatch");
        float deadline=Time.realtimeSinceStartup+12;
        while(Get<PlayableRuntime>("runtime")==null&&Time.realtimeSinceStartup<deadline)yield return null;
        var runtime=Get<PlayableRuntime>("runtime");Assert.NotNull(runtime);Assert.True(runtime.Latest.ActiveProfile.AuthoredMap is MossHighlandMap);
        Assert.AreEqual(4,runtime.Latest.Participants.Count);Assert.IsNull(runtime.Latest.Failure);
        runtime.RequestStop();float stopDeadline=Time.realtimeSinceStartup+3;
        while(!runtime.IsStopped&&Time.realtimeSinceStartup<stopDeadline)yield return null;
        Assert.True(runtime.IsStopped);
        }finally{UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);}
    }
    [Test] public void LobbyIsRealSetupAndHasNoAuthority()
    {
        Call("ShowLobby");
        Assert.IsNull(Get<Spacewars.Runtime.PlayableRuntime>("runtime"));
        Assert.False(Get<Spacewars.Input.PlayableInput>("input").WorldInputEnabled);
        var lobby=Get<VisualElement>("lobbyScreen");
        Assert.AreEqual(1,lobby.Query<TextField>().ToList().Count);
        Assert.IsNull(lobby.Q<TextField>("lobby-ai-name"));
        Assert.AreEqual("ИИ",lobby.Q<Label>("lobby-ai-label-1").text);
        CollectionAssert.AreEqual(new[]{"Кадет","Боец","Ветеран","Эксперт","Читер"},lobby.Q<DropdownField>("lobby-ai-difficulty").choices);
        CollectionAssert.AreEquivalent(new[]{"lobby-map-choice","lobby-team-0","lobby-team-1",
            "lobby-device-0","lobby-ai-difficulty","lobby-health-bonus-0","lobby-health-bonus-1"},
            lobby.Query<DropdownField>().ToList().Select(field=>field.name));
        Assert.AreEqual(2,lobby.Query<LobbyColorField>().ToList().Count);
        var launch=lobby.Q<Button>("lobby-launch");Assert.IsNotNull(launch);Assert.AreEqual("Start",launch.Q<Label>("controller-glyph-symbol").text);
        Assert.AreEqual(2,launch.style.borderLeftWidth.value);Assert.AreEqual(FontStyle.Bold,launch.style.unityFontStyleAndWeight.value);
        Assert.Zero(lobby.Query<Label>().ToList().Count(label=>label.text=="Настройки"));
        Assert.IsNull(lobby.Q<Label>("lobby-title"));
        Assert.Zero(lobby.Query<Label>().ToList().Count(label=>label.text=="SPACEWARS\nЛОКАЛЬНАЯ ИГРА"||label.text=="Выберите участников и карту"));
        var remove=lobby.Q<Button>("lobby-remove-0");Assert.AreEqual(Color.clear,remove.style.backgroundColor.value);Assert.AreEqual(0,remove.style.borderLeftWidth.value);
        var difficulty=lobby.Q<DropdownField>("lobby-ai-difficulty");Assert.IsNotNull(difficulty);
        difficulty.value="Ветеран";
        Assert.AreEqual(Spacewars.Simulation.Ai.AiDifficulty.Veteran,Get<NativeLobbyConfiguration>("lobbySetup").Difficulty);
        Assert.AreEqual("ИИ",Get<NativeLobbyConfiguration>("lobbySetup").MatchAiName);
        Call("RebuildRoster");Assert.AreEqual("Ветеран",lobby.Q<DropdownField>("lobby-ai-difficulty").value);
        Assert.Greater(Get<Texture2D>("lobbyTerrain").GetPixels32().Distinct().Count(),2,"Public terrain must be uploaded before first lobby frame");
        lobby.Q<TextField>("lobby-human-name").value=" ";
        Assert.False(lobby.Q<Button>("lobby-launch").enabledSelf);
        StringAssert.Contains("имена",Get<Label>("lobbyStatus").text);
        Assert.AreEqual(DisplayStyle.None,Get<VisualElement>("top").style.display.value);
    }
    [UnityTest] public IEnumerator MapChangeTrimsBottomBotsBeforeHumansAndClearsFooterWhenReady()
    {
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        var mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        var pads=new UnityEngine.InputSystem.Gamepad[3];
        try
        {
            Call("BindLobbyDevices");Call("ShowLobby");
            var lobby=Get<VisualElement>("lobbyScreen");
            var map=lobby.Q<DropdownField>("lobby-map-choice");
            var setup=Get<NativeLobbyConfiguration>("lobbySetup");
            var status=Get<Label>("lobbyStatus");
            var launch=Get<Button>("launchButton");

            map.value="Огненный разлом (6)";
            var defaults=setup.Participants.Take(2).ToArray();
            map.value="Переправа (2)";
            CollectionAssert.AreEqual(defaults,setup.Participants);
            Assert.True(launch.enabledSelf,"The default roster must get the selected map's teams");

            map.value=CrimsonGroveMap.DisplayName;
            var original=setup.Participants.ToArray();
            Assert.AreEqual(8,original.Length);
            var extraHumanSeats=new[]{2,4,7};
            for(int i=0;i<pads.Length;i++)
            {
                pads[i]=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>();
                var participant=original[extraHumanSeats[i]];
                participant.Human=true;participant.DeviceId=pads[i].deviceId;participant.Name="Игрок "+(i+2);
            }
            Call("RebuildRoster");
            lobby.Q<TextField>("lobby-human-name").value="Командир";
            lobby.Q<DropdownField>("lobby-health-bonus-2").index=2;
            Get<NativeMenuNavigation>("menuNavigation").ActivateElement(lobby.Q<Button>("lobby-add-bot"));
            StringAssert.Contains("Все места заняты",status.text);
            bool capture=Environment.GetEnvironmentVariable("SPACEWARS_LOBBY_CAPACITY_EVIDENCE")=="1";
            if(capture)yield return CaptureViewerFrame("lobby-large-map",false);

            map.value="Огненный разлом (6)";
            CollectionAssert.AreEqual(new[]{original[0],original[1],original[2],original[3],original[4],original[7]},setup.Participants);
            Assert.IsEmpty(status.text,"Changing the map must clear the old add error");

            map.value="Переправа (2)";
            CollectionAssert.AreEqual(new[]{original[0],original[2]},setup.Participants);
            Assert.AreEqual("Командир",setup.Participants[0].Name);
            Assert.AreEqual(25,setup.Participants[1].HealthBonusPercent);
            Assert.AreEqual(pads[0].deviceId,setup.Participants[1].DeviceId);
            Assert.AreEqual(2,lobby.Query<VisualElement>(className:"premium-participant").ToList().Count);
            Assert.IsEmpty(status.text);
            Assert.True(launch.enabledSelf);
            Assert.False(lobby.Query<Label>().ToList().Any(label=>label.text=="УЧАСТНИКИ"||label.text=="КАРТА МАТЧА"));
            Assert.IsNull(lobby.Q("lobby-mode-reason"),"Local multiplayer device assignments are already shown in the rows");
            Assert.IsNull(lobby.Q("lobby-title"));
            Assert.IsNull(lobby.Q("menu-copyright"));
            Assert.IsEmpty(map.label??"");
            if(capture)yield return CaptureViewerFrame("lobby-after-smaller-map",false);

            lobby.Q<TextField>("lobby-human-name").value=" ";
            StringAssert.Contains("имена",status.text);
            Assert.False(launch.enabledSelf);
        }
        finally
        {
            foreach(var pad in pads)if(pad!=null)UnityEngine.InputSystem.InputSystem.RemoveDevice(pad);
            UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);
            UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);
        }
    }

    [UnityTest] public IEnumerator LobbyRowsAlignWithoutRoleCaptionsAndUseSquareColourSamples()
    {
        Call("ShowLobby");var root=Get<VisualElement>("root");root.style.width=1280;root.style.height=800;
        yield return null;yield return null;
        var lobby=Get<VisualElement>("lobbyScreen");
        Assert.False(lobby.Query<Label>().ToList().Any(l=>l.text=="Человек"||l.text=="Бот"));
        Assert.IsNull(lobby.Q("lobby-roster-summary"));
        var human=lobby.Q<TextField>("lobby-human-name");var bot=lobby.Q<Label>("lobby-ai-label-1");
        Assert.AreEqual(human.worldBound.height,bot.worldBound.height,.5f);
        foreach(var row in lobby.Query<VisualElement>(className:"premium-participant").ToList())
        {
            var color=row.Q<LobbyColorField>();var swatch=color.Q("lobby-color-swatch");
            Assert.AreEqual(swatch.worldBound.width,swatch.worldBound.height,.5f);
            Assert.Less(color.worldBound.width,color.worldBound.height*2);
            Assert.AreEqual(row[0].worldBound.center.y,color.worldBound.center.y,.5f);
            Assert.LessOrEqual(row[0].worldBound.yMax,row.worldBound.yMax+.5f);
            Assert.AreEqual(row.worldBound.center.y,row.Q<Button>("lobby-remove-"+row.name.Substring("lobby-participant-".Length)).worldBound.center.y,.5f);
            var handicap=row.Q<DropdownField>(className:NativeMenuNavigation.CompactDropdownClass);
            Assert.AreEqual("+0%",handicap.Q<TextElement>(className:DropdownField.textUssClassName).text);
        }
        var field=lobby.Q<DropdownField>("lobby-health-bonus-0");
        var caption=field.Q<TextElement>(className:DropdownField.textUssClassName);
        float captionWidth=caption.MeasureTextSize("+50%",0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined).x;
        Assert.GreaterOrEqual(caption.contentRect.width,captionWidth,"The closed field must fit the longest bonus");
        var navigation=Get<NativeMenuNavigation>("menuNavigation");
        bool capture=Environment.GetEnvironmentVariable("SPACEWARS_LOBBY_EVIDENCE")=="1";
        if(capture)yield return CaptureViewerFrame("lobby-roster-closed",false);
        navigation.ActivateElement(field);
        yield return null;
        var popup=root.Q(className:"unity-base-dropdown");
        var options=popup.Query<Label>(className:"unity-base-dropdown__label").ToList();
        CollectionAssert.AreEqual(new[]{"HP +0%","HP +10%","HP +25%","HP +50%"},options.Select(option=>option.text).ToArray());
        Assert.Less(popup.worldBound.width,240);
        if(capture)yield return CaptureViewerFrame("lobby-handicap-open",false);
        navigation.ActivateElement(popup.Q<Button>("menu-dropdown-option-2"));
        Assert.AreEqual("+25%",caption.text);
        Assert.AreEqual(25,Get<NativeLobbyConfiguration>("lobbySetup").Participants[0].HealthBonusPercent);
    }
    [UnityTest] public IEnumerator LobbyColorSwatchesChooseCancelAndBlockTakenColors()
    {
        Call("ShowLobby");var lobby=Get<VisualElement>("lobbyScreen");var root=Get<VisualElement>("root");
        var navigation=Get<NativeMenuNavigation>("menuNavigation");var field=lobby.Q<LobbyColorField>("lobby-color-0");
        Assert.NotNull(field);Assert.AreEqual(0,field.value);
        Assert.False(field.Query<Label>().ToList().Any(l=>NativeLobbyConfiguration.ColorNames.Contains(l.text)));
        ColorUtility.TryParseHtmlString(NativeLobbyConfiguration.ColorHex[0],out var initial);
        Assert.AreEqual(initial,field.Q("lobby-color-swatch").style.backgroundColor.value);
        yield return CaptureViewerFrame("color-swatches-closed",false);
        navigation.ActivateElement(field.Trigger);yield return null;yield return null;
        var palette=root.Q<VisualElement>("lobby-color-palette");Assert.NotNull(palette);
        Assert.AreEqual(8,palette.Query<Button>().ToList().Count);
        Assert.False(palette.Q<Button>("lobby-color-option-1").enabledSelf);
        Assert.True(palette.Q<Button>("lobby-color-option-4").enabledSelf);
        for(int i=0;i<8;i++)
        {
            var option=palette.Q<Button>("lobby-color-option-"+i);ColorUtility.TryParseHtmlString(NativeLobbyConfiguration.ColorHex[i],out var paint);
            Assert.AreEqual(paint,option.Q("lobby-color-option-swatch").style.backgroundColor.value);
            StringAssert.Contains(NativeLobbyConfiguration.ColorNames[i],option.tooltip);
        }
        Assert.False(palette.Query<Label>().ToList().Any(l=>NativeLobbyConfiguration.ColorNames.Contains(l.text)));
        yield return CaptureViewerFrame("color-swatches-open",false);
        Assert.True((bool)typeof(PlayableBootstrap).GetMethod("StartLobbyMatchFromGamepad",Flags).Invoke(app,new object[]{null}));
        Assert.IsNull(Get<PlayableRuntime>("runtime"));Assert.NotNull(root.Q("lobby-color-overlay"));
        navigation.Back();Assert.IsNull(root.Q("lobby-color-overlay"));Assert.AreEqual(0,field.value);
        Assert.AreSame(lobby,navigation.Scope);Assert.AreSame(field,root.focusController.focusedElement);
        navigation.Activate();Assert.NotNull(root.Q("lobby-color-overlay"));navigation.ActivateElement(root.Q<Button>("lobby-color-option-4"));
        Assert.IsNull(root.Q("lobby-color-overlay"));Assert.AreEqual(4,field.value);
        Assert.AreEqual(4,Get<NativeLobbyConfiguration>("lobbySetup").Participants[0].Color);
        ColorUtility.TryParseHtmlString(NativeLobbyConfiguration.ColorHex[4],out var chosen);
        Assert.AreEqual(chosen,field.Q("lobby-color-swatch").style.backgroundColor.value);
        Assert.AreEqual(chosen,lobby.Q("lobby-participant-0").style.borderLeftColor.value);
        yield return CaptureViewerFrame("color-swatches-selected",false);
        var other=lobby.Q<LobbyColorField>("lobby-color-1");navigation.ActivateElement(other.Trigger);
        Assert.False(root.Q<Button>("lobby-color-option-4").enabledSelf);
        Assert.True(root.Q<Button>("lobby-color-option-0").enabledSelf);navigation.Back();
        foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(800,620),new Vector2Int(760,900)})
        {
            root.style.width=size.x;root.style.height=size.y;yield return null;yield return null;
            navigation.ActivateElement(field.Trigger);yield return null;yield return null;
            palette=root.Q("lobby-color-palette");Assert.NotNull(palette);
            Assert.GreaterOrEqual(palette.worldBound.xMin,root.worldBound.xMin-.5f);
            Assert.GreaterOrEqual(palette.worldBound.yMin,root.worldBound.yMin-.5f);
            Assert.LessOrEqual(palette.worldBound.xMax,root.worldBound.xMax+.5f);
            Assert.LessOrEqual(palette.worldBound.yMax,root.worldBound.yMax+.5f);navigation.Back();
        }
    }
    [UnityTest] public IEnumerator BotNamesFlowFromLobbyThroughMatchAndResults()
    {
        void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,Flags).SetValue(app,value);
        IEnumerator Wait(Func<bool> ready)
        {float deadline=Time.realtimeSinceStartup+12;while(!ready()&&Time.realtimeSinceStartup<deadline)yield return null;Assert.True(ready(),"bot identity flow deadline");}
        Call("ShowLobby");var lobby=Get<VisualElement>("lobbyScreen");
        lobby.Q<DropdownField>("lobby-map-choice").value="Полигон (8)";
        var draft=Get<NativeLobbyConfiguration>("lobbySetup");
        for(int i=0;i<8;i++)draft.Participants[i].Difficulty=(AiDifficulty)(i%3);
        Call("RebuildRoster");
        Assert.Zero(lobby.Query<TextField>().ToList().Count);
        Assert.AreEqual(8,lobby.Query<Label>().ToList().Count(l=>l.text=="ИИ"));
        yield return CaptureViewerFrame("bot-names-lobby",false);
        try
        {
            Call("LaunchLobbyMatch");yield return Wait(()=>Get<PlayableRuntime>("runtime")!=null&&!Get<bool>("preparing"));
            var runtime=Get<PlayableRuntime>("runtime");Call("UpdateFrame");
            var match=Get<NativeLobbyConfiguration>("matchSetup");
            var names=Enumerable.Range(0,8).Select(match.ParticipantName).ToArray();
            Assert.AreEqual(8,names.Select(n=>n.Split('(')[0]).Distinct().Count());
            for(int i=0;i<8;i++)StringAssert.EndsWith(" ("+NativeLobbyConfiguration.DifficultyNames[i%3]+")",names[i]);
            var playerButtons=Get<VisualElement>("spectatorRows").Query<Button>().ToList().Where(button=>button.name.StartsWith("spectator-player-",StringComparison.Ordinal)).ToArray();
            CollectionAssert.AreEquivalent(names,playerButtons.Select(b=>b.text));
            yield return null;yield return null;
            foreach(var name in playerButtons)
            {
                var row=name.parent;Assert.AreEqual(WhiteSpace.NoWrap,name.resolvedStyle.whiteSpace);
                float text=name.MeasureTextSize(name.text,0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined).x;
                Assert.LessOrEqual(text,name.contentRect.width+.5f,name.text+" fits without clipping");
                Assert.LessOrEqual(name.worldBound.xMax,row[1].worldBound.xMin+.5f,name.text+" does not overlap credits");
                Assert.AreEqual(Get<VisualElement>("spectatorHead")[0].worldBound.width,name.worldBound.width,.5f);
            }
            CollectionAssert.AreEqual(names,Enumerable.Range(0,8).Select(runtime.LobbyConfiguration.ParticipantName));
            yield return CaptureViewerFrame("bot-names-match",true);
            runtime.RequestFinish();yield return Wait(()=>runtime.Result!=null);Call("UpdateFrame");
            var result=Get<PostMatchResultsView>("postMatch").Root;
            foreach(var name in names)Assert.True(result.Query<Label>().ToList().Any(l=>l.text==name),name);
            yield return CaptureViewerFrame("bot-names-results",true);
            Call("ReturnToLobby");yield return Wait(()=>runtime.IsStopped);Call("UpdateFrame");
            Assert.True(Get<bool>("inLobby"));Assert.True(draft.Participants.All(p=>p.Name=="ИИ"));
            Assert.Zero(lobby.Query<TextField>().ToList().Count);
        }
        finally{Get<PlayableRuntime>("runtime")?.RequestStop();Set("runtime",null);}
    }
    [Test] public void MouseJoinAddsKeyboardMouseSeatOnlyOnce()
    {
        Call("ShowLobby");
        var setup=Get<NativeLobbyConfiguration>("lobbySetup");
        setup.Participants.RemoveAt(1);setup.Participants[0].Human=false;
        Call("RebuildRoster");

        Call("JoinLobbyWithKeyboardMouse");
        Assert.AreEqual(2,setup.Participants.Count);
        var keyboardMouse=setup.Participants.Last();
        Assert.True(keyboardMouse.Human);Assert.AreEqual(0,keyboardMouse.DeviceId);

        Call("JoinLobbyWithKeyboardMouse");
        Assert.AreEqual(1,setup.Participants.Count(participant=>participant.Human&&participant.DeviceId==0));
    }
    [UnityTest] public IEnumerator ControllerGlyphsCentreLettersAndStartLaunchesOnlyReadyLobby()
    {
        Call("ShowLobby");var root=Get<VisualElement>("root");root.style.width=1280;root.style.height=800;
        yield return null;yield return null;
        var lobby=Get<VisualElement>("lobbyScreen");
        foreach(var glyph in lobby.Query<NativeControllerGlyph>().ToList())
        {
            glyph.SetMenuVisibility(true,null);
            var label=glyph.Q<Label>("controller-glyph-symbol");Assert.IsNotNull(label);
            Assert.LessOrEqual(Vector2.Distance(label.worldBound.center,glyph.worldBound.center),.5f,glyph.name);
        }
        var navigation=Get<NativeMenuNavigation>("menuNavigation");
        var name=lobby.Q<TextField>("lobby-human-name");
        name.Focus();
        DropdownPointer(name,EventType.MouseDown,name.worldBound.center);
        DropdownPointer(name,EventType.MouseUp,name.worldBound.center);
        Assert.True(navigation.Start(null));Assert.False(Get<bool>("preparing"),"Start must not launch while a participant name is being edited.");
        name.value=" ";lobby.Q<Button>("lobby-launch").Focus();Assert.True(navigation.Start(null));Assert.False(Get<bool>("preparing"),"Start must not launch an invalid roster.");
        name.value="Игрок 1";
        lobby.Q<Button>("lobby-launch").Focus();Assert.True(navigation.Start(null));Assert.True(Get<bool>("preparing"),"Start launches a ready lobby without requiring button focus state.");
    }
    [UnityTest] public IEnumerator LobbyDropdownsFitTheirViewportWithoutScrollbarControls()
    {
        Call("ShowLobby");var navigation=Get<NativeMenuNavigation>("menuNavigation");navigation.Focused=()=>true;
        var idlePad=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>();
        try
        {
        var root=Get<VisualElement>("root");var panel=host.GetComponent<UIDocument>().panelSettings;
        foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(800,620),new Vector2Int(760,900)})
        {
            var image=new RenderTexture(size.x,size.y,24);image.Create();panel.targetTexture=image;root.style.width=size.x;root.style.height=size.y;
            try
            {
                for(int i=0;i<5;i++)yield return null;
                var lobby=Get<VisualElement>("lobbyScreen");
                var roster=lobby.Q<ScrollView>();Assert.AreEqual(ScrollerVisibility.Hidden,roster.horizontalScrollerVisibility);Assert.AreEqual(ScrollerVisibility.Hidden,roster.verticalScrollerVisibility);
                string output=Environment.GetEnvironmentVariable("LOBBY_LAYOUT_EVIDENCE");
                if(size.x==1280&&!string.IsNullOrEmpty(output))
                {
                    var prior=RenderTexture.active;RenderTexture.active=image;var png=new Texture2D(size.x,size.y,TextureFormat.RGB24,false);
                    png.ReadPixels(new Rect(0,0,size.x,size.y),0,0);png.Apply();System.IO.Directory.CreateDirectory(output);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,"start-launch-"+size.x+"x"+size.y+".png"),png.EncodeToPNG());RenderTexture.active=prior;UnityEngine.Object.Destroy(png);
                }
                foreach(var field in lobby.Query<DropdownField>().ToList())
                {
                    field.Focus();
                    DropdownPointer(field,EventType.MouseDown,field.worldBound.center);
                    for(int i=0;i<5;i++){navigation.Tick();yield return null;}
                    var popup=root.panel.visualTree.Q(className:"unity-base-dropdown");Assert.IsNotNull(popup,field.name);
                    var scroll=popup.Q<ScrollView>();Assert.IsNotNull(scroll);
                    Assert.LessOrEqual(scroll.horizontalScroller.worldBound.height,.5f,field.name);
                    Assert.LessOrEqual(scroll.verticalScroller.worldBound.width,.5f,field.name);
                    foreach(var label in popup.Query<Label>(className:"unity-base-dropdown__label").ToList())
                    {
                        Assert.Greater(label.worldBound.height,0,field.name);
                        Assert.LessOrEqual(label.worldBound.xMax,scroll.contentViewport.worldBound.xMax+.5f,field.name+" "+label.text);
                        Assert.GreaterOrEqual(label.worldBound.xMin,scroll.contentViewport.worldBound.xMin-.5f,field.name);
                    }
                    if(field.name=="lobby-map-choice")
                    {
                        if(!string.IsNullOrEmpty(output))
                        {
                            var prior=RenderTexture.active;RenderTexture.active=image;var png=new Texture2D(size.x,size.y,TextureFormat.RGB24,false);
                            png.ReadPixels(new Rect(0,0,size.x,size.y),0,0);png.Apply();System.IO.Directory.CreateDirectory(output);
                            System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,"map-dropdown-"+size.x+"x"+size.y+".png"),png.EncodeToPNG());RenderTexture.active=prior;UnityEngine.Object.Destroy(png);
                        }
                    }
                    var item=popup.Query<VisualElement>(className:"unity-base-dropdown__item").ToList().Last();
                    scroll.ScrollTo(item);yield return null;
                    DropdownPointer(item,EventType.MouseMove,item.worldBound.center);
                    navigation.Tick();yield return null;
                    Assert.IsNotNull(root.panel.visualTree.Q(className:"unity-base-dropdown"),field.name+" survives pointer movement");
                    var before=field.value;
                    DropdownPointer(item,EventType.MouseUp,item.worldBound.center);
                    Assert.AreEqual(before,field.value,field.name+" opening press cannot select on release");
                    Assert.IsNotNull(popup.panel,field.name+" stays open after opening press is released");
                    DropdownPointer(item,EventType.MouseDown,item.worldBound.center);
                    DropdownPointer(item,EventType.MouseUp,item.worldBound.center);
                    Assert.AreEqual(field.choices.Last(),field.value,field.name+" selection");
                    yield return null;Assert.IsNull(root.panel.visualTree.Q(className:"unity-base-dropdown"));
                }
            }
            finally{panel.targetTexture=null;image.Release();UnityEngine.Object.Destroy(image);}
        }
        }finally{UnityEngine.InputSystem.InputSystem.RemoveDevice(idlePad);}
    }
    [UnityTest] public IEnumerator SettingsDropdownsKeepAnchorAndOptionsOpenUntilClicked()
    {
        var root=Get<VisualElement>("root");
        root.style.width=1280;root.style.height=800;
        var panel=host.GetComponent<UIDocument>().panelSettings;
        var image=new RenderTexture(1280,800,24);
        image.Create();
        panel.targetTexture=image;
        try
        {
            var navigation=Get<NativeMenuNavigation>("menuNavigation");
            var settings=NativeSettingsView.Open(root,navigation,()=>{});
            for(int i=0;i<5;i++)yield return null;
            var fields=settings.Query<DropdownField>().ToList();
            CollectionAssert.AreEquivalent(new[]{"settings-resolution","settings-fps-limit","settings-graphics-aa","settings-keyboard-layout"},fields.Select(field=>field.name));
            foreach(var field in fields)
            {
                if (field.name == "settings-keyboard-layout")
                {
                    navigation.ActivateElement(settings.Q<Button>("settings-tab-Управление"));
                    yield return null;
                }
                field.GetFirstAncestorOfType<ScrollView>().ScrollTo(field);
                yield return null;
                var anchor=field.worldBound.center;
                DropdownPointer(field,EventType.MouseDown,anchor);
                yield return null;
                var overlay=root.Q("menu-dropdown-overlay");
                Assert.NotNull(overlay,field.name);
                DropdownPointer(overlay,EventType.MouseUp,anchor);
                DropdownPointer(overlay,EventType.MouseMove,anchor);
                DropdownPointer(overlay,EventType.MouseDown,anchor);
                DropdownPointer(overlay,EventType.MouseUp,anchor);
                Assert.IsNotNull(overlay.panel,field.name+" stays open over its anchor");

                var option=overlay.Q<Button>("menu-dropdown-option-"+field.index);
                overlay.Q<ScrollView>().ScrollTo(option);
                yield return null;
                var position=option.worldBound.center;
                Assert.AreSame(option,root.panel.Pick(position),field.name+" option must be clickable at its centre");
                DropdownPointer(option,EventType.MouseMove,position);
                navigation.Tick();
                yield return null;
                Assert.IsNotNull(overlay.panel,field.name+" stays open over an option");
                DropdownPointer(option,EventType.MouseDown,position);
                DropdownPointer(option,EventType.MouseUp,position);
                Assert.IsNull(overlay.panel,field.name+" closes after a click on an option");
            }
        }
        finally
        {
            panel.targetTexture=null;
            image.Release();
            UnityEngine.Object.Destroy(image);
        }
    }
    private static void DropdownPointer(VisualElement target,EventType type,Vector2 position)
    {
        var mouse=new Event{type=type,mousePosition=position,button=0,clickCount=1};
        using(EventBase pointer=type switch
        {
            EventType.MouseDown=>PointerDownEvent.GetPooled(mouse),
            EventType.MouseUp=>PointerUpEvent.GetPooled(mouse),
            _=>PointerMoveEvent.GetPooled(mouse)
        })
        {
            pointer.target=target;
            target.SendEvent(pointer);
        }
    }
    [UnityTest] public IEnumerator NarrowLobbyKeepsLaunchAndFieldsInsideViewport()
    {
        Call("ShowLobby");var root=Get<VisualElement>("root");root.style.width=760;root.style.height=900;
        yield return null;yield return null;
        var lobby=Get<VisualElement>("lobbyScreen");var bounds=root.worldBound;
        var map=Get<VisualElement>("mapPanel").worldBound;var preview=Get<PlayableMapSurface>("lobbyPreview").worldBound;
        Assert.LessOrEqual(preview.yMax,map.yMax+.5f,"Preview overflows map card");
        Assert.LessOrEqual(map.yMax,Get<Button>("launchButton").parent.worldBound.yMin+.5f,"Map overlaps launch status");
        Assert.Less(Mathf.Abs(preview.width-preview.height),1,"Narrow preview must remain square");
        foreach(var control in lobby.Query<VisualElement>().ToList().Where(e=>e is Button||e is TextField||e is DropdownField))
        {
            Assert.Greater(control.worldBound.width,0,control.name);
            Assert.GreaterOrEqual(control.worldBound.xMin,bounds.xMin-.5f,control.name);
            Assert.LessOrEqual(control.worldBound.xMax,bounds.xMax+.5f,control.name);
            Assert.GreaterOrEqual(control.worldBound.yMin,bounds.yMin-.5f,control.name);
            Assert.LessOrEqual(control.worldBound.yMax,bounds.yMax+.5f,control.name);
        }
    }
    [UnityTest] public IEnumerator ParticipantInputsShareOneBaseline()
    {
        Call("ShowLobby");var root=Get<VisualElement>("root");root.style.width=1280;root.style.height=800;
        yield return null;yield return null;
        var lobby=Get<VisualElement>("lobbyScreen");
        foreach(var row in new[]{lobby.Q<VisualElement>("lobby-participant-0"),lobby.Q<VisualElement>("lobby-participant-1")})
        {
            var fields=row.Query<VisualElement>(className:"unity-base-field").ToList();Assert.GreaterOrEqual(fields.Count,3);
            float y=fields[0].Q(className:"unity-base-field__input").worldBound.yMin;
            foreach(var field in fields)Assert.AreEqual(y,field.Q(className:"unity-base-field__input").worldBound.yMin,.5f,row.name);
        }
    }
    [UnityTest] public IEnumerator StandardAndCompactWindowSettingsDoNotOverlapDeviceAssignment()
    {
        Call("ShowLobby");var root=Get<VisualElement>("root");foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(800,620)})
        {root.style.width=size.x;root.style.height=size.y;
        yield return null;yield return null;
        var lobby=Get<VisualElement>("lobbyScreen");var bind=lobby.Q<Button>("lobby-join");
        foreach(var field in lobby.Query<DropdownField>().ToList().Take(2))
            Assert.LessOrEqual(field.worldBound.yMax,bind.worldBound.yMin+.5f,"Settings overlap device assignment");
        Assert.LessOrEqual(Get<VisualElement>("rosterPanel").worldBound.yMax,Get<Button>("launchButton").parent.worldBound.yMin+.5f);
        Assert.IsNull(lobby.Q("lobby-mode-reason"), "An ordinary lobby needs no device-count explanation");
        Assert.That(bind.parent.layout.yMax, Is.EqualTo(Get<VisualElement>("rosterPanel").contentRect.yMax).Within(1),
            "Roster actions sit at the bottom of the panel at both window sizes");
        }
    }
    [UnityTest] public IEnumerator InstalledMenuOpensLobbyWithoutUpdaterOnReturn()
    {
        typeof(PlayableBootstrap).GetField("nativeMainMenuEnabled",Flags).SetValue(app,true);
        Call("ShowMainMenu");yield return null;
        var menu=Get<NativeMainMenu>("nativeMainMenu");
        try
        {
            Assert.IsNull(Get<Spacewars.Runtime.PlayableRuntime>("runtime"));
            Assert.IsNull(menu.ScreenRoot.Q("main-update-panel"));Assert.False(menu.ScreenRoot.Query<Button>().ToList().Any(b=>b.text=="Обновить"));
            menu.Navigation.ActivateElement(menu.ScreenRoot.Q<Button>("main-play"));
            yield return null;
            Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>("lobbyScreen").style.display.value);
            Assert.IsNull(Get<Spacewars.Runtime.PlayableRuntime>("runtime"));
            Call("ShowMainMenu");yield return null;
            menu=Get<NativeMainMenu>("nativeMainMenu");
            Assert.IsNull(menu.ScreenRoot.Q("main-update-panel"));Assert.False(menu.ScreenRoot.Query<Button>().ToList().Any(b=>b.text=="Обновить"));
        }
        finally{if(menu!=null)UnityEngine.Object.DestroyImmediate(menu.gameObject);}
    }
    [UnityTest] public IEnumerator NetworkLaunchKeepsRoomChatVisibleThroughCountdown()
    {
        typeof(PlayableBootstrap).GetField("nativeMainMenuEnabled", Flags).SetValue(app, true);
        Call("ShowMainMenu");
        yield return null;
        Call("OpenLanGames");
        typeof(PlayableBootstrap).GetField("lanRoomName", Flags).SetValue(app, new TextField { value = "Countdown QA" });
        typeof(PlayableBootstrap).GetMethod("CreateLanRoom", Flags).Invoke(app, new object[] { "Host" });
        var room = Get<LanRoomHost>("lanHost");
        Assert.That(room, Is.Not.Null);
        Assert.That(room.AddBot(), Is.True);
        Call("PumpLan");
        var start = Get<Button>("lanStart");
        Assert.That(start.enabledInHierarchy, Is.True);

        Call("BeginLanHostMatch");
        var chat = Get<Label>("lanRoomChat");
        double deadline = Time.realtimeSinceStartupAsDouble + 12;
        var digits = new[] { "5", "4", "3", "2", "1" };
        for (int count = 1; count <= digits.Length; count++)
        {
            string expected = string.Join("\n", digits.Take(count));
            while (chat.text != expected)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline));
                yield return null;
                Call("PumpLan");
            }
            Assert.That(start.enabledInHierarchy, Is.False);
            Assert.That(Get<VisualElement>("lanScreen"), Is.Not.Null);
            Assert.That(Get<bool>("preparing"), Is.False);
            Assert.That(Get<PlayableRuntime>("runtime"), Is.Null);
        }

        while (!Get<bool>("preparing"))
        {
            Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline));
            yield return null;
            Call("PumpLan");
        }
        Assert.That(Get<VisualElement>("lanScreen"), Is.Null);
    }

    [UnityTest] public IEnumerator InstalledMenuSkipsCampaignAndOpensNetworkCatalog()
    {
        typeof(PlayableBootstrap).GetField("nativeMainMenuEnabled",Flags).SetValue(app,true);
        Call("ShowMainMenu");
        yield return null;
        var menu=Get<NativeMainMenu>("nativeMainMenu");
        try
        {
            var root=Get<VisualElement>("root");
            var network=menu.ScreenRoot.Q<Button>("main-network");
            Assert.IsTrue(network.enabledInHierarchy);
            Assert.IsFalse(NativeMenuNavigation.Visible(menu.ScreenRoot.Q<Button>("main-campaign")));
            menu.RestoreFocus();
            menu.Navigation.Move(Vector2.down);
            Assert.AreSame(network,root.focusController.focusedElement);
            menu.Navigation.Activate();
            yield return null;
            var catalog=root.Q("native-lan-screen");
            Assert.NotNull(catalog);
            Assert.NotNull(catalog.Q<Button>("lan-mode-local"));
            Assert.NotNull(catalog.Q<Button>("lan-mode-internet"));
            Assert.IsNull(Get<Spacewars.Runtime.PlayableRuntime>("runtime"));

            menu.Navigation.Back();
            yield return null;
            Assert.IsNull(root.Q("native-lan-screen"));
            Assert.AreSame(network,root.focusController.focusedElement);
        }
        finally{if(menu!=null)UnityEngine.Object.DestroyImmediate(menu.gameObject);}
    }

    [UnityTest] public IEnumerator DominationWinnerHearsOneLosingCommanderBeforeResults()
    {
        void Set(string field,object value)=>typeof(PlayableBootstrap).GetField(field,Flags).SetValue(app,value);
        IEnumerator Until(Func<bool> ready)
        {
            double deadline=Time.realtimeSinceStartupAsDouble+12;
            while(!ready()&&Time.realtimeSinceStartupAsDouble<deadline)yield return null;
            Assert.IsTrue(ready());
        }
        Set("preparing",true);Set("inLobby",true);
        var draft=Get<NativeLobbyConfiguration>("lobbySetup").Copy();
        draft.HasExplicitSeed=true;draft.ExplicitSeed=31106;draft.Domination=true;
        Set("matchSetup",draft);Call("StartSession");
        var runtime=Get<PlayableRuntime>("runtime");
        yield return Until(()=>runtime.Latest.Paused);
        // At the acknowledged pause, give the human one relay and advance to the last tick.
        var domain=typeof(PlayableRuntime).GetField("domain",Flags).GetValue(runtime);
        var type=domain.GetType();
        var profile=(PlayableProfile)type.GetField("profile",Flags).GetValue(domain);
        var sites=(IDictionary)type.GetField("sites",Flags).GetValue(domain);
        var config=(OfflineMatchConfiguration)type.GetField("offline",Flags).GetValue(domain);
        int relay=config.Sites.First(s=>s.Kind==PlayableBuildingKind.RelayTower).Id;
        type.GetMethod("ChangeTeamRelay",Flags).Invoke(domain,new object[]{sites[relay],config.Roster[0].Team});
        type.GetMethod("UpdateDominationLead",Flags).Invoke(domain,null);
        type.GetMethod("AdvanceDomination",Flags).Invoke(domain,new object[]{(profile.DominationTarget-.001)/profile.DominationGain});
        Set("preparing",false);Set("inLobby",false);runtime.RequestPause(false);
        yield return Until(()=>runtime.Result!=null);
        Assert.AreEqual(MatchVictoryReason.Domination,runtime.Result.VictoryReason);
        Call("UpdateFrame");Call("UpdateFrame");
        var defeat=runtime.AiDefeats.Single();
        Assert.AreEqual(1,defeat.Slot);Assert.True(defeat.Domination.Value.Duel);
        var eligible=AiDefeatLines.Eligible(defeat).Select(line=>line.Text).ToArray();
        var chat=Get<NativeMatchChat>("matchChat");
        var message=chat.Visible(0,false,Time.unscaledTimeAsDouble).Single(m=>m.IsAi&&eligible.Contains(m.Text));
        Assert.AreEqual(NativeMatchChat.Public,message.Team);
        Assert.AreEqual(runtime.LobbyConfiguration.ParticipantName(1),message.Name);
        Assert.IsNull(Get<PostMatchResultsView>("postMatch"));
        yield return Until(()=>{Call("UpdateFrame");return Get<PostMatchResultsView>("postMatch")!=null;});
        Assert.GreaterOrEqual(Time.unscaledTimeAsDouble-message.Created,AiDefeatLines.ReadingSeconds);
    }

    // Diagnostic terminal trigger is explicit; this tests the real session/result/restart
    // pipeline in PlayMode, not Player combat/visual/device acceptance.
    [UnityTest] public IEnumerator OrdinarySessionBindsDifficultySeedGenesisResultAndRestart()
    {
        void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,Flags).SetValue(app,value);
        IEnumerator Wait(Func<bool> ready,string stage)
        {float deadline=Time.realtimeSinceStartup+8;while(!ready()&&Time.realtimeSinceStartup<deadline)yield return null;Assert.True(ready(),"ordinary runtime deadline: "+stage);}
        var domainType=typeof(PlayableRuntime).Assembly.GetType("Spacewars.Runtime.PlayableDomain",true);
        Set("preparing",true);Set("inLobby",true);
        foreach(var difficulty in new[]{AiDifficulty.Recruit,AiDifficulty.Fighter,AiDifficulty.Veteran})
        {
            Set("preparing",true);Set("inLobby",true);
            var draft=Get<NativeLobbyConfiguration>("lobbySetup");draft.HasExplicitSeed=true;draft.ExplicitSeed=31007+(int)difficulty;
            Get<VisualElement>("lobbyScreen").Q<DropdownField>("lobby-ai-difficulty").value=NativeLobbyConfiguration.DifficultyNames[(int)difficulty];
            Assert.AreEqual(difficulty,draft.Difficulty);Set("matchSetup",draft.Copy());Call("StartSession");
            var runtime=Get<PlayableRuntime>("runtime");yield return Wait(()=>runtime.Latest.Paused,"paused "+difficulty+" generation="+runtime.Generation);
            void Genesis(PlayableRuntime r)
            {
                Assert.AreEqual(draft.ExplicitSeed,r.Latest.Seed);Assert.AreEqual(difficulty,r.EnemyAiConfig.Difficulty);Assert.AreEqual(0,r.Latest.Tick);
                var domain=typeof(PlayableRuntime).GetField("domain",Flags).GetValue(r);
                foreach(var owner in new[]{PlayableOwner.Player,PlayableOwner.Enemy})
                {
                    var view=(PlayableSnapshot)domainType.GetMethod("PlayerSnapshot",Flags).Invoke(domain,new object[]{0L,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,draft.ExplicitSeed,owner});
                    Assert.AreEqual(1,view.Entities.Count(e=>e.Owner==owner));Assert.AreEqual(PlayableEntityKind.Explorer,view.Entities.Single(e=>e.Owner==owner).Kind);
                    Assert.AreEqual(PlayableBuildingKind.Headquarters,view.Buildings.Single(b=>b.Owner==owner).Kind);Assert.AreEqual(1,view.Buildings.Count(b=>b.Owner==owner));
                    Assert.AreEqual(PlayableProfile.ThreeCrossingsDefault.StartingCredits,view.Credits);
                }
            }
            Genesis(runtime);var generation=runtime.Generation;
            Set("preparing",false);Set("inLobby",false);
            runtime.RequestPause(false);yield return Wait(()=>runtime.Latest.Tick>=5,"first ticks "+difficulty);Call("UpdateFrame");
            Assert.AreEqual(PlayableMatchOutcome.Playing,runtime.Latest.Outcome);Assert.AreEqual(0,runtime.Latest.Metrics.Errors);
            runtime.RequestPause(true);yield return Wait(()=>runtime.Latest.Paused,"paused "+difficulty+" generation="+runtime.Generation);
            // Mutate only at the acknowledged pause barrier. Actual CheckOutcome and
            // bootstrap result UI are used; no synthetic result snapshot is supplied.
            var live=typeof(PlayableRuntime).GetField("domain",Flags).GetValue(runtime);
            var enemy=(PlayableSnapshot)domainType.GetMethod("PlayerSnapshot",Flags).Invoke(live,new object[]{0L,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,draft.ExplicitSeed,PlayableOwner.Enemy});
            var hq=enemy.Buildings.Single(b=>b.Owner==PlayableOwner.Enemy&&b.Kind==PlayableBuildingKind.Headquarters);
            domainType.GetMethod("Damage",Flags).Invoke(live,new object[]{hq.Id,100000});runtime.RequestPause(false);
            yield return Wait(()=>runtime.Latest.Outcome==PlayableMatchOutcome.TeamWon,"result "+difficulty);Call("UpdateFrame");
            Assert.AreEqual("ПОБЕДА",Get<Label>("modalTitle").text);
            var defeat=runtime.AiDefeats.Single();
            TestContext.WriteLine("Farewell profile "+runtime.Result.Profile);
            Assert.AreEqual(runtime.Result.Tick,defeat.Tick,"The outcome freezes on the elimination tick");
            Assert.AreEqual(1,defeat.Slot);
            Assert.True(defeat.LostHeadquarters);
            Assert.IsNull(Get<PostMatchResultsView>("postMatch"),"The results wait while the farewell is readable");
            var chat=Get<NativeMatchChat>("matchChat");
            var defeatTexts=AiDefeatLines.Eligible(defeat).Select(line=>line.Text).ToArray();
            bool Farewell(NativeMatchChat.Message message)=>message.IsAi&&message.Team==NativeMatchChat.Public&&defeatTexts.Contains(message.Text);
            var farewell=chat.Visible(0,false,Time.unscaledTimeAsDouble).Single(Farewell);
            Assert.AreEqual(runtime.LobbyConfiguration.ParticipantName(1),farewell.Name);
            Assert.Contains(farewell,chat.Visible(-1,true,Time.unscaledTimeAsDouble));
            Call("UpdateFrame");
            Assert.AreEqual(1,chat.Visible(0,false,Time.unscaledTimeAsDouble).Count(Farewell));
            Assert.IsNull(Get<PostMatchResultsView>("postMatch"));
            var frozen=runtime.Result;
            yield return Wait(()=>{Call("UpdateFrame");return Get<PostMatchResultsView>("postMatch")!=null;},"farewell and results");
            var quote = AiDefeatLines.Eligible(defeat).Single(line => line.Text == farewell.Text);
            var clip = Resources.Load<AudioClip>("Sfx/Voice/" + quote.Key);
            Assert.That(clip, Is.Not.Null);
            Assert.That(Get<double>("defeatSpeechUntil"), Is.EqualTo(farewell.Created + clip.length));
            Assert.GreaterOrEqual(Time.unscaledTimeAsDouble - farewell.Created, Math.Max(2, clip.length));
            Assert.AreSame(frozen,runtime.Result);
            Assert.AreEqual(DisplayStyle.Flex,Get<PostMatchResultsView>("postMatch").Root.style.display.value);
            Set("preparing",true);
            Call("Restart");yield return Wait(()=>runtime.IsStopped,"restart stop "+difficulty);Call("UpdateFrame");
            var next=Get<PlayableRuntime>("runtime");Assert.AreNotSame(runtime,next);yield return Wait(()=>next.Latest.Paused,"restart paused "+difficulty);
            Assert.Greater(next.Generation,generation);Genesis(next);Assert.AreEqual(PlayableMatchOutcome.Playing,next.Latest.Outcome);
            next.RequestStop();yield return Wait(()=>next.IsStopped,"next stop "+difficulty);Set("runtime",null);
        }
    }
    [Test] public void GreetingsSelectAtMostTwoTeamsAndVarySpeakerOrderAndTone()
    {
        NativeLobbyParticipant Bot(int team)=>new NativeLobbyParticipant{Team=team};
        var human=new NativeLobbyParticipant{Team=99,Human=true};
        var random=new System.Random(7);
        Assert.IsEmpty(AiGreetingLines.Select(new[]{human},random));
        var singleTeam=new[]{human,Bot(1),Bot(1)};
        Assert.That(AiGreetingLines.Select(singleTeam,random).Single().Slot,Is.InRange(1,2));
        var twoTeams=new[]{human,Bot(1),Bot(1),Bot(2)};
        CollectionAssert.AreEquivalent(new[]{1,2},
            AiGreetingLines.Select(twoTeams,random).Select(line=>twoTeams[line.Slot].Team));
        var manyTeams=new[]{human,Bot(1),Bot(1),Bot(2),Bot(3)};
        var heardSlots=new System.Collections.Generic.HashSet<int>();
        var heardFirstTeams=new System.Collections.Generic.HashSet<int>();
        for(int i=0;i<100;i++)
        {
            var selected=AiGreetingLines.Select(manyTeams,random);
            Assert.AreEqual(2,selected.Length);
            var first=selected[0];
            var second=selected[1];
            Assert.AreNotEqual(manyTeams[first.Slot].Team,manyTeams[second.Slot].Team);
            Assert.AreNotEqual(first.Phrase.Mood,second.Phrase.Mood);
            heardSlots.Add(first.Slot);heardSlots.Add(second.Slot);
            heardFirstTeams.Add(manyTeams[first.Slot].Team);
        }
        CollectionAssert.AreEquivalent(new[]{1,2,3,4},heardSlots);
        CollectionAssert.AreEquivalent(new[]{1,2,3},heardFirstTeams);
    }

    [UnityTest] public IEnumerator OrdinarySpectatorMatchShowsTwoPublicGreetingsInSequenceWithoutSound()
    {
        void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,Flags).SetValue(app,value);
        Call("ShowLobby");SetFirstSeatAi();
        var draft=Get<NativeLobbyConfiguration>("lobbySetup");
        draft.HasExplicitSeed=true;draft.ExplicitSeed=31021;
        Set("preparing",true);Set("matchSetup",draft.Copy());Call("StartSession");
        var runtime=Get<PlayableRuntime>("runtime");
        var chat=Get<NativeMatchChat>("matchChat");
        var catalog=AiGreetingLines.All.ToDictionary(line=>line.Text);
        var received=new System.Collections.Generic.List<NativeMatchChat.Message>();
        try
        {
            Assert.True(NativeSilentStartup.IsSilent);
            Assert.True(Get<bool>("spectatorMode"));
            Call("UpdateFrame");
            Assert.False(chat.Visible(-1,true,Time.unscaledTimeAsDouble).Any(m=>catalog.ContainsKey(m.Text)));
            Set("inLobby",false);Set("preparing",false);
            Get<VisualElement>("lobbyScreen").style.display=DisplayStyle.None;
            typeof(PlayableBootstrap).GetMethod("SetMatchUi",Flags).Invoke(app,new object[]{true});
            double start=Time.unscaledTimeAsDouble;
            runtime.RequestPause(false);
            double deadline=start+15;
            while(received.Count<2&&Time.unscaledTimeAsDouble<deadline)
            {
                Call("UpdateFrame");
                foreach(var message in chat.Visible(-1,true,Time.unscaledTimeAsDouble))
                    if(message.IsAi&&message.Team==NativeMatchChat.Public&&catalog.ContainsKey(message.Text)&&!received.Contains(message))
                        received.Add(message);
                yield return null;
            }
            Assert.AreEqual(2,received.Count);
            TestContext.WriteLine("Greeting profile "+runtime.Latest.ProfileId+"@"+runtime.Latest.ProfileRevision);
            Assert.AreNotEqual(received[0].Author,received[1].Author);
            var roster=runtime.LobbyConfiguration;
            foreach(var message in received)Assert.AreEqual(roster.ParticipantName(message.Author),message.Name);
            Assert.AreNotEqual(roster.Participants[received[0].Author].Team,roster.Participants[received[1].Author].Team);
            Assert.AreNotEqual(catalog[received[0].Text].Mood,catalog[received[1].Text].Mood);
            var firstClip=Resources.Load<AudioClip>("Sfx/Voice/"+catalog[received[0].Text].Key);
            Assert.IsNotNull(firstClip);
            Assert.GreaterOrEqual(received[0].Created-start,AiGreetingLines.StartDelaySeconds);
            Assert.GreaterOrEqual(received[1].Created-received[0].Created,firstClip.length+AiGreetingLines.GapSeconds);
            Assert.Less(received[1].Created-received[0].Created,firstClip.length+AiGreetingLines.GapSeconds+.75);
            Assert.Greater(runtime.Latest.Tick,0);
            Assert.AreEqual(PlayableMatchOutcome.Playing,runtime.Latest.Outcome);
            Assert.IsTrue(Get<VisualElement>("chatFeed").Query<Label>("chat-message").ToList()
                .Any(row=>row.text.StartsWith("[All]")&&row.text.Contains(received[1].Text)));
            Assert.AreEqual(2,Get<int>("nextAiGreeting"));
        }
        finally { runtime.RequestStop(); }
        while(!runtime.IsStopped)yield return null;
        Set("runtime",null);
    }

    private void SetFirstSeatAi()
    {
        var lobby=Get<VisualElement>("lobbyScreen");
        Get<NativeMenuNavigation>("menuNavigation").ActivateElement(lobby.Q<Button>("lobby-remove-0"));
        typeof(PlayableBootstrap).GetMethod("AddLobbyParticipant",Flags).Invoke(app,new object[]{false,null});
        var draft=Get<NativeLobbyConfiguration>("lobbySetup");draft.Participants[0].Team=1;draft.Participants[0].Difficulty=AiDifficulty.Veteran;draft.Participants[0].Name="ИИ Ветеран 1";draft.Participants[1].Team=2;draft.Participants[1].Name="ИИ Боец 2";
        Call("RebuildRoster");Call("RefreshLobbyValidation");
    }
    [UnityTest] public IEnumerator AllAiLobbyStartsViewerAndResetsOnHumanSession()
    {
        void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,Flags).SetValue(app,value);
        IEnumerator Wait(Func<bool> ready,string phase)=>
            WaitForDrivenLobbyState(ready,10,"viewer: "+phase);
        Call("ShowLobby");var lobby=Get<VisualElement>("lobbyScreen");
        SetFirstSeatAi();
        var draft=Get<NativeLobbyConfiguration>("lobbySetup");Assert.True(draft.Spectator);
        Assert.IsNull(lobby.Q<Button>("lobby-bind-devices"));
        Assert.AreEqual("ИИ",draft.ParticipantName(0));Assert.AreEqual("ИИ",draft.ParticipantName(1));
        yield return CaptureViewerFrame("all-ai-lobby",false);
        Set("preparing",true);Set("matchSetup",draft.Copy());Call("StartSession");
        var runtime=Get<PlayableRuntime>("runtime");yield return Wait(()=>runtime.Latest.Paused,"paused");
        Assert.True(Get<bool>("spectatorMode"));Assert.False(Get<Spacewars.Input.PlayableInput>("input").CommandInputEnabled);
        var scheduler=typeof(PlayableRuntime).GetField("aiScheduler",Flags).GetValue(runtime);var owners=(System.Collections.IEnumerable)scheduler.GetType().GetField("owners",Flags).GetValue(scheduler);var first=owners.Cast<object>().Single(o=>(string)o.GetType().GetProperty("OwnerId",Flags).GetValue(o)=="player-1");var checkpoint=(PlayableAiOwnerCheckpoint)first.GetType().GetProperty("Checkpoint",Flags).GetValue(first);Assert.AreEqual(AiDifficulty.Veteran,checkpoint.Difficulty);
        Assert.AreEqual(2,runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId).Players.Count);
        Call("ReadPresentationFrame");Assert.AreEqual(2,Get<PlayableSnapshot>("view").Buildings.Count(b=>b.Kind==PlayableBuildingKind.Headquarters));
        Set("inLobby",false);Set("preparing",false);lobby.style.display=DisplayStyle.None;typeof(PlayableBootstrap).GetMethod("SetMatchUi",Flags).Invoke(app,new object[]{true});Call("UpdateFrame");
        yield return CaptureViewerFrame("all-ai-authored-match",true);
        Set("spectatorPerspective",(PlayableOwner?)PlayableOwner.Enemy);Set("spectatorTableMode",PlayableBootstrap.SpectatorTableMode.Collapsed);
        Call("ReadPresentationFrame");Assert.AreEqual(PlayableOwner.Enemy,Get<PlayableSnapshot>("view").Owner);
        runtime.RequestPause(false);yield return Wait(()=>runtime.Latest.Tick>=3,"simulation advances");Call("UpdateFrame");
        Assert.AreEqual(0,runtime.Latest.Metrics.Errors);
        runtime.RequestPause(true);yield return Wait(()=>runtime.Latest.Paused,"paused");
        var domain=typeof(PlayableRuntime).GetField("domain",Flags).GetValue(runtime);
        var enemyHq=runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId).Overview.Buildings.Single(b=>b.Owner==PlayableOwner.Enemy&&b.Kind==PlayableBuildingKind.Headquarters);
        domain.GetType().GetMethod("Damage",Flags).Invoke(domain,new object[]{enemyHq.Id,100000});runtime.RequestPause(false);
        yield return Wait(()=>runtime.Latest.Outcome==PlayableMatchOutcome.TeamWon,"victory");Call("UpdateFrame");
        Assert.NotNull(runtime.Result);Assert.AreEqual(1,runtime.Result.WinnerTeam);
        Assert.IsNull(Get<PostMatchResultsView>("postMatch"));
        Set("spectatorPerspective",null);Call("UpdateFrame");
        Assert.IsTrue(Get<VisualElement>("chatFeed").Query<Label>("chat-message").ToList().Any(row=>row.text.StartsWith("[All]")));
        yield return Wait(()=>{Call("UpdateFrame");return Get<PostMatchResultsView>("postMatch")!=null;},"results");
        Assert.AreEqual(DisplayStyle.Flex,Get<PostMatchResultsView>("postMatch").Root.style.display.value);
        Set("preparing",true);Call("Restart");yield return Wait(()=>runtime.IsStopped,"runtime stopped");Call("UpdateFrame");
        runtime=Get<PlayableRuntime>("runtime");yield return Wait(()=>runtime.Latest.Paused,"paused");
        Assert.True(Get<bool>("spectatorMode"));Assert.IsNull(Get<PlayableOwner?>("spectatorPerspective"));Assert.AreEqual(PlayableBootstrap.SpectatorTableMode.Players,Get<PlayableBootstrap.SpectatorTableMode>("spectatorTableMode"));
        runtime.RequestStop();yield return Wait(()=>runtime.IsStopped,"runtime stopped");Set("runtime",null);
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        var mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        try
        {
            // The paused restart above used a synthetic preparation flag.
            Set("preparing",false);
            Call("ShowLobby");Call("BindLobbyDevices");
            draft.Participants[0].Human=true;draft.Participants[0].DeviceId=0;Call("RebuildRoster");Call("RefreshLobbyValidation");
            Assert.True(Get<Button>("launchButton").enabledSelf);
            Call("LaunchLobbyMatch");
            Assert.True(Get<bool>("preparing"),"Human launch must enter normal preparation");
            yield return Wait(()=>{Call("UpdateFrame");return !Get<bool>("preparing")&&!Get<bool>("inLobby");},"human lobby launch");
            runtime=Get<PlayableRuntime>("runtime");Call("UpdateFrame");
            Assert.False(Get<bool>("spectatorMode"));Assert.True(Get<Spacewars.Input.PlayableInput>("input").CommandInputEnabled);
            runtime.RequestStop();yield return Wait(()=>runtime.IsStopped,"runtime stopped");Set("runtime",null);
        }
        finally
        {
            Get<PlayableRuntime>("runtime")?.RequestStop();
            UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);
            UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);
        }
    }
    [UnityTest] public IEnumerator EightPlayerTestMapSelectsAndRendersOneOpenTexturedGround()
    {
        void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,Flags).SetValue(app,value);
        Call("ShowLobby");var lobby=Get<VisualElement>("lobbyScreen");
        lobby.Q<DropdownField>("lobby-map-choice").value="Полигон (8)";
        var setup=Get<NativeLobbyConfiguration>("lobbySetup");var profile=Get<PlayableProfile>("profile");
        Assert.True(setup.AiTestMap);Assert.False(setup.Foundry);Assert.True(setup.Spectator);
        Assert.AreEqual(8,setup.Participants.Count);StringAssert.EndsWith(" (8)",lobby.Q<DropdownField>("lobby-map-choice").value);
        Assert.True(lobby.Q<Button>("lobby-launch").enabledSelf);Assert.True(profile.AuthoredMap is AiTestMap);
        Assert.Greater(Get<Texture2D>("lobbyTerrain").GetPixels32().Distinct().Count(),2,"Even an open map uses the textured overhead image");
        setup.HasExplicitSeed=true;setup.ExplicitSeed=7108;
        yield return CaptureViewerFrame("ai-eight-player-lobby",false);
        Set("preparing",true);Set("matchSetup",setup.Copy());
        yield return (IEnumerator)typeof(PlayableBootstrap).GetMethod("PrepareMapPresentation",Flags).Invoke(app,null);
        Call("StartSession");
        var runtime=Get<PlayableRuntime>("runtime");
        try
        {
            float deadline=Time.realtimeSinceStartup+8;
            while(!runtime.Latest.Paused&&Time.realtimeSinceStartup<deadline)yield return null;
            Assert.True(runtime.Latest.Paused);Assert.True(Get<bool>("spectatorMode"));
            Assert.AreEqual(8,runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId).Players.Count);
            var ground=host.GetComponentsInChildren<Renderer>().Single(r=>r.name=="AI test open ground");
            var block=new MaterialPropertyBlock();ground.GetPropertyBlock(block);Assert.AreEqual(-1,block.GetFloat("_SurfaceRole"));
            Assert.AreSame(Resources.Load<Texture2D>("Environment/NaturalFrontier/Earth"),ground.sharedMaterial.GetTexture("_EarthTex"));
            Assert.Zero(host.GetComponentsInChildren<Transform>().Count(t=>t.name=="Boundary"||t.name=="Paving joint"||t.name=="Fortification"));
            Call("ReadPresentationFrame");Set("inLobby",false);Set("preparing",false);lobby.style.display=DisplayStyle.None;
            typeof(PlayableBootstrap).GetMethod("SetMatchUi",Flags).Invoke(app,new object[]{true});Call("UpdateFrame");
            var camera=Get<Camera>("cameraView");camera.orthographicSize=170;camera.transform.position=new Vector3(0,250,-100);camera.transform.LookAt(Vector3.zero);
            yield return CaptureViewerFrame("ai-eight-player-map",true);
            // Use the ordinary main-thread route host; the authority waits for its answers.
            runtime.RequestPause(false);deadline=Time.realtimeSinceStartup+8;
            while(runtime.Latest.Tick<90&&runtime.Latest.Failure==null&&Time.realtimeSinceStartup<deadline)
            {Call("ServiceRoutes");Call("UpdateFrame");yield return null;}
            Assert.GreaterOrEqual(runtime.Latest.Tick,90,runtime.Latest.Failure);
            runtime.RequestPause(true);deadline=Time.realtimeSinceStartup+3;
            while(!runtime.Latest.Paused&&Time.realtimeSinceStartup<deadline){Call("ServiceRoutes");yield return null;}
            Assert.True(runtime.Latest.Paused);Assert.IsNull(runtime.Latest.Failure);Assert.AreEqual(0,runtime.Latest.Metrics.Errors);
            var scheduler=typeof(PlayableRuntime).GetField("aiScheduler",Flags).GetValue(runtime);
            var owners=((IEnumerable)scheduler.GetType().GetProperty("Owners",Flags).GetValue(scheduler)).Cast<object>().ToArray();
            Assert.AreEqual(8,owners.Length);
            foreach(var owner in owners)
            {
                var checkpoint=(PlayableAiOwnerCheckpoint)owner.GetType().GetProperty("Checkpoint",Flags).GetValue(owner);
                Assert.Greater(checkpoint.DecisionTick,0,checkpoint.OwnerId);
            }
            runtime.RequestStop();deadline=Time.realtimeSinceStartup+8;while(!runtime.IsStopped&&Time.realtimeSinceStartup<deadline)yield return null;
            Assert.True(runtime.IsStopped);Set("runtime",null);
        }
        finally{runtime.RequestStop();}
    }
    private IEnumerator CaptureViewerFrame(string name,bool sceneVisible)
    {
        var root=Get<VisualElement>("root");var panel=host.GetComponent<UIDocument>().panelSettings;
        var texture=new RenderTexture(1600,900,24);texture.Create();panel.targetTexture=texture;
        float scale=OrbitalTheme.ReadableScale(1600,900);root.style.width=1600/scale;root.style.height=900/scale;
        var camera=Get<Camera>("cameraView");var backdrop=new RenderTexture(1600,900,24);backdrop.Create();camera.targetTexture=backdrop;
        var scene=new VisualElement{pickingMode=PickingMode.Ignore};scene.style.position=Position.Absolute;scene.style.left=scene.style.right=scene.style.top=scene.style.bottom=0;
        scene.style.backgroundImage=new StyleBackground(Background.FromRenderTexture(backdrop));root.Insert(0,scene);
        try
        {
            if(sceneVisible)Call("UpdateFrame");
            yield return null;yield return null;yield return null;
            var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/spectator-native"));System.IO.Directory.CreateDirectory(folder);
            var old=RenderTexture.active;RenderTexture.active=texture;var pixels=new Texture2D(1600,900,TextureFormat.RGB24,false);
            pixels.ReadPixels(new Rect(0,0,1600,900),0,0);pixels.Apply();RenderTexture.active=old;
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,name+".png"),pixels.EncodeToPNG());UnityEngine.Object.DestroyImmediate(pixels);
        }
        finally{scene.RemoveFromHierarchy();panel.targetTexture=null;camera.targetTexture=null;texture.Release();backdrop.Release();UnityEngine.Object.DestroyImmediate(texture);UnityEngine.Object.DestroyImmediate(backdrop);}
    }
    [UnityTest] public IEnumerator AllAiControlsFitCompactLobby()
    {
        Call("ShowLobby");var root=Get<VisualElement>("root");var lobby=Get<VisualElement>("lobbyScreen");SetFirstSeatAi();
        foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(800,620),new Vector2Int(760,900)})
        {
            root.style.width=size.x;root.style.height=size.y;yield return null;yield return null;
            foreach(var control in lobby.Query<VisualElement>().ToList().Where(e=>e is Button||e is TextField||e is DropdownField))
            {Assert.Greater(control.worldBound.width,0,control.name);Assert.LessOrEqual(control.worldBound.xMax,root.worldBound.xMax+.5f,control.name);Assert.LessOrEqual(control.worldBound.yMax,root.worldBound.yMax+.5f,control.name);}
            foreach(var label in lobby.Query<Label>().ToList().Where(l=>l.name!=null&&l.name.StartsWith("lobby-ai-label-")))
                Assert.LessOrEqual(label.parent.worldBound.yMax,label.parent.parent.worldBound.yMax+.5f,"Bot identity must fit its row");
            Assert.LessOrEqual(Get<VisualElement>("rosterPanel").worldBound.yMax,Get<Button>("launchButton").parent.worldBound.yMin+.5f);
        }
    }
    [Test] public void BackPreservesDraftAndOnlySwitchesMenu()
    {
        Call("ShowLobby");var lobby=Get<VisualElement>("lobbyScreen");
        lobby.Q<TextField>("lobby-human-name").value="Командир";
        Call("ShowMainMenu");Call("ShowLobby");
        Assert.AreEqual("Командир",lobby.Q<TextField>("lobby-human-name").value);
        Assert.IsNull(Get<Spacewars.Runtime.PlayableRuntime>("runtime"));
        Assert.AreEqual(DisplayStyle.None,Get<VisualElement>("menuScreen").style.display.value);
    }
    [UnityTest] public IEnumerator FoundryStartsThroughLobbyAndRestartsAllSixOwners()
    {
        IEnumerator Wait(Func<bool> ready,string phase)=>WaitForDrivenLobbyState(ready,12,"Foundry: "+phase);
        void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,Flags).SetValue(app,value);
        string output=Environment.GetEnvironmentVariable("FOUNDRY_EVIDENCE");
        var panel=host.GetComponent<UIDocument>().panelSettings;var image=new RenderTexture(1600,1000,24);image.Create();panel.targetTexture=image;var backdrop=new RenderTexture(1600,1000,24);backdrop.Create();
        var root=Get<VisualElement>("root");panel.scale=OrbitalTheme.ReadableScale(1600,1000);root.style.width=1600/panel.scale;root.style.height=1000/panel.scale;var scene=new VisualElement{pickingMode=PickingMode.Ignore};scene.style.position=Position.Absolute;scene.style.left=scene.style.right=scene.style.top=scene.style.bottom=0;root.Insert(0,scene);
        IEnumerator Shot(string name){if(!string.IsNullOrEmpty(output)){Get<Camera>("cameraView").targetTexture=backdrop;Get<Camera>("cameraView").Render();scene.style.backgroundImage=new StyleBackground(Background.FromRenderTexture(backdrop));for(int i=0;i<6;i++)yield return null;System.IO.Directory.CreateDirectory(output);var prior=RenderTexture.active;RenderTexture.active=image;var png=new Texture2D(1600,1000,TextureFormat.RGB24,false);png.ReadPixels(new Rect(0,0,1600,1000),0,0);png.Apply();Assert.Greater(png.GetPixels32().Where((_,i)=>i%173==0).Select(c=>(int)c.r<<16|(int)c.g<<8|c.b).Distinct().Count(),8);System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,name+".png"),png.EncodeToPNG());RenderTexture.active=prior;UnityEngine.Object.Destroy(png);}}
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();var mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        try
        {
            Call("BindLobbyDevices");Call("ShowLobby");var lobby=Get<VisualElement>("lobbyScreen");lobby.Q<DropdownField>("lobby-map-choice").value="Огненный разлом (6)";
            var setup=Get<NativeLobbyConfiguration>("lobbySetup");setup.HasExplicitSeed=true;setup.ExplicitSeed=19092026;Call("RefreshLobbyValidation");
            Assert.True(Get<Button>("launchButton").enabledSelf);Assert.True(Get<PlayableProfile>("profile").AuthoredMap is FoundryMap);
            yield return Shot("lobby-foundry");
            Get<Button>("launchButton").Focus();Get<NativeMenuNavigation>("menuNavigation").Activate();
            yield return Wait(()=>Get<PlayableRuntime>("runtime")!=null&&!Get<bool>("preparing"),"lobby launch");
            var runtime=Get<PlayableRuntime>("runtime");Assert.AreEqual(6,runtime.Latest.Participants.Count);Assert.True(runtime.Latest.ActiveProfile.AuthoredMap is FoundryMap);
            yield return Wait(()=>runtime.Latest.Tick>=10,"simulation advances");Call("UpdateFrame");yield return Shot("lobby-active-match");
            var ally=runtime.ParticipantView("foundry-2");Assert.AreEqual(runtime.Latest.Team,ally.Team);
            Assert.False((bool)typeof(PlayableBootstrap).GetMethod("IsOpponent",Flags).Invoke(app,new object[]{(PlayableOwner)1}));Assert.True((bool)typeof(PlayableBootstrap).GetMethod("IsOpponent",Flags).Invoke(app,new object[]{(PlayableOwner)3}));
            // Use normal command ingress through the actual build HUD and production UI.
            var home=runtime.Latest.Buildings.Single(b=>b.Owner==PlayableOwner.Player&&b.Kind==PlayableBuildingKind.Headquarters);
            var slot=runtime.Latest.ActiveProfile.AuthoredMap.Sites(runtime.Latest.ActiveProfile).Single(site=>site.Id==home.SiteId).Slots[0];var cursor=(Vector2)Get<Camera>("cameraView").WorldToScreenPoint(Get<PlayableWorld>("world").Point(slot.Position));
            typeof(PlayableBootstrap).GetMethod("Select",Flags).Invoke(app,new object[]{cursor,cursor,false});Assert.AreEqual(home.SiteId,Get<int>("selectedSite"));Assert.AreEqual(slot.Id,Get<int>("selectedSlot"));
            typeof(PlayableBootstrap).GetMethod("BuildSelected",Flags).Invoke(app,new object[]{PlayableBuildingKind.Factory});
            yield return Wait(()=>runtime.Latest.Buildings.Any(b=>b.Owner==PlayableOwner.Player&&b.Kind==PlayableBuildingKind.Factory),"factory command");
            Assert.IsNull(runtime.Latest.Failure);
            runtime.RequestFinish();yield return Wait(()=>runtime.Result!=null,"results");Call("UpdateFrame");
            Assert.AreEqual(6,runtime.Result.Players.Count);Assert.AreEqual(6,runtime.Result.Players.Select(p=>runtime.LobbyConfiguration.ParticipantName(p.Slot)).Distinct().Count());
            yield return Shot("foundry-results");var generation=runtime.Generation;Call("Restart");yield return Wait(()=>runtime.IsStopped,"restart stops old runtime");Call("UpdateFrame");
            var next=Get<PlayableRuntime>("runtime");Assert.Greater(next.Generation,generation);Assert.AreEqual(6,next.Latest.Participants.Count);Assert.True(next.Latest.ActiveProfile.AuthoredMap is FoundryMap);
            Call("ReturnToLobby");yield return Wait(()=>next.IsStopped,"return stops old runtime");Call("UpdateFrame");Assert.True(Get<bool>("inLobby"));
            lobby.Q<DropdownField>("lobby-map-choice").value="Переправа (2)";Assert.AreEqual(2,Get<NativeLobbyConfiguration>("lobbySetup").LobbyCapacity(Get<PlayableProfile>("profile")));
            Get<Button>("launchButton").Focus();Get<NativeMenuNavigation>("menuNavigation").Activate();yield return Wait(()=>Get<PlayableRuntime>("runtime")!=null&&!Get<bool>("preparing"),"lobby launch");
            var crossings=Get<PlayableRuntime>("runtime");Assert.True(crossings.Latest.ActiveProfile.AuthoredMap is ThreeCrossingsMap);Assert.AreEqual(4,crossings.LobbyConfiguration.Capacity(crossings.Latest.ActiveProfile));Assert.False(crossings.LobbyConfiguration.Foundry);crossings.RequestStop();yield return Wait(()=>crossings.IsStopped,"crossings stopped");Set("runtime",null);
        }
        finally{Get<PlayableRuntime>("runtime")?.RequestStop();panel.targetTexture=null;Get<Camera>("cameraView").targetTexture=null;scene.RemoveFromHierarchy();image.Release();backdrop.Release();UnityEngine.Object.Destroy(image);UnityEngine.Object.Destroy(backdrop);UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);}
    }
    private IEnumerator WaitForDrivenLobbyState(Func<bool> ready,float timeout,string message)
    {
        // The fixture disables automatic Bootstrap updates. Drive the route
        // service while the production loading coroutine handles preparation.
        float deadline=Time.realtimeSinceStartup+timeout;
        while(!ready()&&Time.realtimeSinceStartup<deadline)
        {
            var runtime=Get<PlayableRuntime>("runtime");
            if(runtime!=null&&!runtime.IsStopRequested)Call("ServiceRoutes");
            yield return null;
        }
        var last=Get<PlayableRuntime>("runtime");
        var loading=Get<VisualElement>("loadingScreen").Q<Label>("loading-status").text;
        Assert.True(ready(),$"{message} (tick {last?.Latest.Tick}, prepared={last?.IsPrepared}, loading={loading}, failure={last?.Latest.Failure})");
    }

    private IEnumerator WaitForLobbyPreparation(float deadline)
    {
        // Setup disables the MonoBehaviour, so drive its normal per-frame route service here.
        while(Get<bool>("preparing")&&Time.realtimeSinceStartup<deadline){
            if(Get<PlayableRuntime>("runtime")!=null)Call("UpdateFrame");
            yield return null;
        }
    }

    [UnityTest] public IEnumerator SpectatorMatchAppliesLobbyHandicapsAndBotsMove()
    {
        Call("ShowLobby");
        var lobby=Get<VisualElement>("lobbyScreen");
        lobby.Q<DropdownField>("lobby-map-choice").value="Огненный разлом (6)";
        var setup=Get<NativeLobbyConfiguration>("lobbySetup");
        setup.HasExplicitSeed=true;
        setup.ExplicitSeed=37;
        foreach(var seat in setup.Participants){seat.Human=false;seat.ScreenSlot=-1;}
        Call("RebuildRoster");
        lobby.Q<DropdownField>("lobby-health-bonus-0").index=2;
        lobby.Q<DropdownField>("lobby-health-bonus-1").index=3;
        Call("LaunchLobbyMatch");
        try
        {
            // This witness measures health and ordinary AI movement after terrain preparation.
            float deadline=Time.realtimeSinceStartup+90;
            yield return WaitForLobbyPreparation(deadline);
            Assert.False(Get<bool>("preparing"),Get<VisualElement>("loadingScreen").Q<Label>("loading-status").text);
            var runtime=Get<PlayableRuntime>("runtime");
            var frame=runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId);
            var profile=runtime.Latest.ActiveProfile;
            CollectionAssert.AreEqual(new[]{25,50,0,0,0,0},frame.Overview.Participants.Select(p=>p.HealthBonusPercent));
            foreach(var v in frame.Players){
                var hq=v.Buildings.First(b=>b.Owner==v.Owner&&b.Kind==PlayableBuildingKind.Headquarters);
                Assert.AreEqual(PlayableMenuDescriptions.PlannedBuildingHealth(profile,hq.Kind,v),hq.MaxHealth);
            }
            var world=runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId);
            var units=world.Players.SelectMany(v=>v.Entities.Where(u=>u.Owner==v.Owner)).ToDictionary(u=>u.Id,u=>u.Position);
            deadline=Time.realtimeSinceStartup+20;
            bool moved=false;
            while(!moved&&runtime.Latest.Failure==null&&Time.realtimeSinceStartup<deadline){
                Call("ServiceRoutes");
                yield return null;
                world=runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId);
                moved=world.Players.Any(v=>v.Entities.Any(u=>u.Owner==v.Owner&&units.TryGetValue(u.Id,out var start)&&!start.Equals(u.Position)));
            }
            Assert.True(moved,runtime.Latest.Failure??"No starting AI unit moved");
            TestContext.WriteLine("Moving AI with handicaps, profile "+profile.ProfileId+"@"+profile.Revision);
        }
        finally{Get<PlayableRuntime>("runtime")?.RequestStop();}
    }
    [UnityTest] public IEnumerator EditableRosterUsesPressedDeviceAndCapturesApprovedStates()
    {
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        var mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        var pressedPad=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>();
        var otherPad=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>();
        var panel=host.GetComponent<UIDocument>().panelSettings;var image=new RenderTexture(1600,1000,24);image.Create();panel.targetTexture=image;var backdrop=new RenderTexture(1600,1000,24);backdrop.Create();
        var root=Get<VisualElement>("root");root.style.width=1280;root.style.height=800;var scene=new VisualElement{pickingMode=PickingMode.Ignore};scene.style.position=Position.Absolute;scene.style.left=scene.style.right=scene.style.top=scene.style.bottom=0;root.Insert(0,scene);
        IEnumerator Shot(string name)
        {
            string output=Environment.GetEnvironmentVariable("FOUNDRY_EVIDENCE");
            for(int i=0;i<5;i++)yield return null;
            if(string.IsNullOrEmpty(output))yield break;
            var camera=Get<Camera>("cameraView");camera.targetTexture=backdrop;camera.Render();scene.style.backgroundImage=new StyleBackground(Background.FromRenderTexture(backdrop));
            var prior=RenderTexture.active;RenderTexture.active=image;var png=new Texture2D(1600,1000,TextureFormat.RGB24,false);png.ReadPixels(new Rect(0,0,1600,1000),0,0);png.Apply();
            System.IO.Directory.CreateDirectory(output);System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,name+".png"),png.EncodeToPNG());RenderTexture.active=prior;UnityEngine.Object.Destroy(png);
        }
        try
        {
            Call("BindLobbyDevices");Call("ShowLobby");var lobby=Get<VisualElement>("lobbyScreen");lobby.Q<DropdownField>("lobby-map-choice").value="Огненный разлом (6)";
            var setup=Get<NativeLobbyConfiguration>("lobbySetup");setup.Participants.RemoveRange(3,3);
            TestContext.WriteLine("Handicap lobby profile "+Get<PlayableProfile>("profile").ProfileId+"@"+Get<PlayableProfile>("profile").Revision);
            otherPad.MakeCurrent();typeof(PlayableBootstrap).GetMethod("AddLobbyParticipant",Flags).Invoke(app,new object[]{true,pressedPad});
            Assert.AreEqual(pressedPad.deviceId,setup.Participants.Last().DeviceId);Assert.AreEqual(4,setup.Participants.Count);
            typeof(PlayableBootstrap).GetMethod("AddLobbyParticipant",Flags).Invoke(app,new object[]{true,pressedPad});Assert.AreEqual(4,setup.Participants.Count,"Duplicate physical device must not create a seat");
            setup.Participants[0].Name="Алексей";setup.Participants[1].Name="Орион";setup.Participants[2].Name="Вега";setup.Participants[2].Team=2;setup.Participants[2].Difficulty=AiDifficulty.Veteran;setup.Participants[3].Name="Мария";
            typeof(PlayableBootstrap).GetField("lobbyActionError",Flags).SetValue(app,null);Call("RebuildRoster");Call("RefreshLobbyPreview");var humanBonus=lobby.Q<DropdownField>("lobby-health-bonus-0");
            var botBonus=lobby.Q<DropdownField>("lobby-health-bonus-2");
            humanBonus.index=2;
            botBonus.index=3;
            Assert.AreEqual(25,setup.Participants[0].HealthBonusPercent);
            Assert.AreEqual(50,setup.Participants[2].HealthBonusPercent);
            Assert.AreEqual(AiDifficulty.Veteran,setup.Participants[2].Difficulty);
            Get<Button>("launchButton").Focus();yield return Shot("premium-lobby-four");
            lobby.Q<DropdownField>("lobby-device-3").Focus();yield return Shot("premium-lobby-device-focus");
            foreach(var participant in setup.Participants){participant.Human=false;participant.ScreenSlot=-1;}
            Call("RebuildRoster");Call("RefreshLobbyValidation");
            Assert.True(setup.Spectator);Assert.True(Get<Button>("launchButton").enabledSelf);StringAssert.Contains("ЗРИТЕЛЯ",lobby.Q<Label>("lobby-mode-reason").text);
            yield return Shot("premium-lobby-spectator");
            Call("LaunchLobbyMatch");float deadline=Time.realtimeSinceStartup+10;yield return WaitForLobbyPreparation(deadline);
            Assert.False(Get<bool>("preparing"),Get<VisualElement>("loadingScreen").Q<Label>("loading-status").text+" · "+Get<PlayableRuntime>("runtime")?.Latest?.Failure);Call("UpdateFrame");var input=Get<Spacewars.Input.PlayableInput>("input");Assert.True(input.WorldInputEnabled);Assert.False(input.CommandInputEnabled);
            Assert.AreEqual("ЗРИТЕЛЬ",Get<Label>("objective").text);Assert.AreEqual(DisplayStyle.None,Get<Label>("noticeLabel").style.display.value);Assert.AreEqual(DisplayStyle.None,Get<Label>("creditsLabel").style.display.value);Assert.Greater(Get<PlayableMapTerrain>("mapTerrain").Uploads,0);
            var camera=Get<Camera>("cameraView");var before=camera.transform.position;typeof(PlayableBootstrap).GetMethod("Pan",Flags).Invoke(app,new object[]{Vector2.right});Assert.Greater(camera.transform.position.x,before.x);
            var runtime=Get<PlayableRuntime>("runtime");Assert.True(runtime.Latest.Participants.All(p=>p.Control==OfflineControl.Ai));
            yield return Shot("premium-spectator-active");runtime.RequestStop();while(!runtime.IsStopped)yield return null;
        }
        finally
        {
            panel.targetTexture=null;Get<Camera>("cameraView").targetTexture=null;scene.RemoveFromHierarchy();image.Release();backdrop.Release();UnityEngine.Object.Destroy(image);UnityEngine.Object.Destroy(backdrop);
            foreach(var device in new UnityEngine.InputSystem.InputDevice[]{keyboard,mouse,pressedPad,otherPad})UnityEngine.InputSystem.InputSystem.RemoveDevice(device);
        }
    }
}
