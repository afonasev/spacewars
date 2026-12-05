using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using TableMode = Spacewars.Presentation.PlayableBootstrap.SpectatorTableMode;

public sealed class PlayableSpectatorHudTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    GameObject host;PlayableBootstrap hud;
    T Get<T>(string n)=>(T)typeof(PlayableBootstrap).GetField(n,Flags).GetValue(hud);
    void Set(string n,object v)=>typeof(PlayableBootstrap).GetField(n,Flags).SetValue(hud,v);
    void Call(string n,params object[] args)=>typeof(PlayableBootstrap).GetMethods(Flags).Single(m=>m.Name==n&&m.GetParameters().Length==args.Length).Invoke(hud,args);
    [SetUp] public void Setup(){host=new GameObject("spectator HUD fixture");hud=host.AddComponent<PlayableBootstrap>();hud.enabled=false;Set("profile",PlayableProfile.Default);Call("CreateHud");Call("CreateSpectatorHud");Set("spectatorMode",true);Set("notice","");}
    [TearDown] public void Cleanup(){UnityEngine.Object.DestroyImmediate(host);}
    PlayableSpectatorFrame Fixture(int count,bool armySystems=false,bool allCompleted=false,bool hawks=false,int eliminatedMask=1<<7,long sequence=1,Func<int,double> income=null,int firstTeam=1,int secondTeam=2,bool crowded=false,PlayableDominationSnapshot? domination=null,long[] lossCosts=null)
    {
        int Team(int index)=>index%2==0?firstTeam:secondTeam;
        Set("matchSetup",new NativeLobbyConfiguration{Participants=Enumerable.Range(0,count).Select(i=>new NativeLobbyParticipant{Name="Игрок "+(i+1),Team=Team(i),Color=i,Human=false}).ToList()});
        var players=Enumerable.Range(0,count).Select(i=>{
            var owner=(PlayableOwner)i;var units=new[]{new PlayableEntitySnapshot(100+i,owner,hawks?PlayableEntityKind.Hawk:PlayableEntityKind.Tank,new NavPoint(i*4,0),150,false,0,0,0,weaponSystemsLevel:1)};
            var research=new[]{new PlayableResearchOrderSnapshot(1,PlayableResearchKind.TankChassis,10+i,300,30,30,false,true),new PlayableResearchOrderSnapshot(2,PlayableResearchKind.ExplorerAssaultGuns,10+i,300,12,30,true,false),new PlayableResearchOrderSnapshot(3,PlayableResearchKind.ShkvalGuidance,10+i,0,0,30,false,false)};
            if(i==0)research=new[]{new PlayableResearchOrderSnapshot(1,PlayableResearchKind.TankChassis,70+i,300,12,30,true,false),new PlayableResearchOrderSnapshot(2,PlayableResearchKind.ExplorerAssaultGuns,70+i,0,0,30,false,false),new PlayableResearchOrderSnapshot(3,PlayableResearchKind.ShkvalGuidance,70+i,0,0,30,false,false)};
            if(armySystems)research=i==0?new[]{
                new PlayableResearchOrderSnapshot(11,PlayableResearchKind.ImprovedWeaponSystems,70+i,300,30,30,false,true),
                new PlayableResearchOrderSnapshot(12,PlayableResearchKind.AdvancedWeaponSystems,70+i,500,9,45,true,false)}:new[]{
                new PlayableResearchOrderSnapshot(13,PlayableResearchKind.ImprovedDefensiveSystems,70+i,300,30,30,false,true),
                new PlayableResearchOrderSnapshot(14,PlayableResearchKind.AdvancedDefensiveSystems,70+i,500,45,45,false,true)};
            if(allCompleted)research=Enum.GetValues(typeof(PlayableResearchKind)).Cast<PlayableResearchKind>().Select((k,n)=>new PlayableResearchOrderSnapshot(n+1,k,70+i,PlayableResearchRules.Cost(PlayableProfile.Default,k),PlayableResearchRules.Duration(PlayableProfile.Default,k),PlayableResearchRules.Duration(PlayableProfile.Default,k),false,true)).ToArray();
            var orders=new[]{new PlayableProductionOrderSnapshot(1,hawks?PlayableEntityKind.Hawk:PlayableEntityKind.Tank,150,3,20,10,true),new PlayableProductionOrderSnapshot(2,hawks?PlayableEntityKind.Hawk:PlayableEntityKind.Explorer,100,2,20,20,false)};
            var buildings=new[]{new PlayableBuildingSnapshot(50+i,owner,PlayableBuildingKind.Headquarters,new NavPoint(i*4,12),1000,1,0,0,default),new PlayableBuildingSnapshot(10+i,owner,hawks?PlayableBuildingKind.Hangar:PlayableBuildingKind.Factory,new NavPoint(i*4,4),250,1,2,.5,default,orders:orders,repeat:true,repeatKind:hawks?PlayableEntityKind.Hawk:PlayableEntityKind.Tank),new PlayableBuildingSnapshot(30+i,owner,PlayableBuildingKind.Refinery,new NavPoint(i*4,8),250,.4,0,0,default,phase:ConstructionPhase.Constructing),new PlayableBuildingSnapshot(70+i,owner,PlayableBuildingKind.ScientificCenter,new NavPoint(i*4,16),250,1,0,0,default,research:research)};
            if(crowded&&i==0)
            {
                units=new[]{(PlayableEntityKind.Explorer,2),(PlayableEntityKind.Tank,3),(PlayableEntityKind.Hawk,5)}
                    .SelectMany(pair=>Enumerable.Repeat(pair.Item1,pair.Item2))
                    .Select((kind,n)=>new PlayableEntitySnapshot(100+n,owner,kind,default,150,false,0,0,0)).ToArray();
                var activeUpgrade=new PlayableProductionOrderSnapshot(5,PlayableEntityKind.Hawk,300,0,30,15,true,true);
                var activeUnit=new PlayableProductionOrderSnapshot(6,PlayableEntityKind.Shkval,100,3,30,10,true);
                buildings=buildings.Concat(new[]{
                    new PlayableBuildingSnapshot(80,owner,PlayableBuildingKind.Hangar,default,250,1,1,.5,default,orders:new[]{activeUpgrade}),
                    new PlayableBuildingSnapshot(81,owner,PlayableBuildingKind.Factory,default,250,1,1,.5,default,orders:new[]{activeUnit})
                }).ToArray();
            }
            var vision=new PlayableVision(Team(i),64,64,4,PlayableProfile.Default.FogEdgeFeather);vision.Refresh(new[]{new VisionSource(new NavPoint(i*4,0),12)},Array.Empty<KnownBuilding>());
            return new PlayableSnapshot(PlayableProfile.RequiredProfileId,1,1,7,sequence,15660,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,840+i*100,null,units,buildings,Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,incomePerSecond:income?.Invoke(i)??12,population:new PlayablePopulationSnapshot(3,3,100),ownerResearch:i==1&&!armySystems?Array.Empty<PlayableResearchOrderSnapshot>():research,owner:owner,ownerId:"Игрок "+(i+1),team:Team(i),ownerEliminated:(eliminatedMask & (1<<i))!=0,vision:vision.Snapshot(),activeProfile:PlayableProfile.Default,domination:domination);
        }).ToArray();
        return (PlayableSpectatorFrame)Activator.CreateInstance(typeof(PlayableSpectatorFrame),Flags,null,new object[]{players[0],players,lossCosts},null);
    }
    void Show(PlayableSpectatorFrame frame){Set("spectatorFrame",frame);Set("view",frame.Overview);Call("UpdateHud");Call("UpdateSpectatorHud");Call("RefreshDeviceDiagnostics");}
    [UnityTest] public IEnumerator SpectatorMinimapClockOpensPauseMenu()
    {
        using var runtime = new PlayableRuntime(PlayableProfile.Default, 91, 7,
            autonomousOwnerAi: false, autonomousEnemyAi: false, spectator: true);
        var panel = host.GetComponent<UIDocument>().panelSettings;
        var target = new RenderTexture(1280, 720, 24);
        target.Create();
        panel.targetTexture = target;
        Set("runtime", runtime);
        try
        {
            Show(Fixture(2));
            var root = Get<VisualElement>("root");
            root.style.width = 1280;
            root.style.height = 720;
            Call("ApplyResponsiveHud", 1280f);
            var map = Get<PlayableMapSurface>("compactMap");
            var button = root.Q<Button>("minimap-menu");
            Assert.AreSame(map.parent, button.parent);
            button.text = "08:42";
            yield return null;
            yield return null;

            Assert.That(button.worldBound.yMin, Is.EqualTo(map.worldBound.yMax).Within(.5f));
            Assert.That(button.worldBound.width, Is.EqualTo(map.worldBound.width).Within(.5f));
            Assert.That(button.resolvedStyle.borderTopWidth, Is.EqualTo(1f));
            Assert.IsNull(runtime.Result);
            Assert.False((bool)typeof(PlayableBootstrap).GetProperty("MenuOwnsInput", Flags).GetValue(hud));
            Click(button);
            Call("UpdateHud");
            Assert.True(Get<bool>("menuPaused"), "Clicking the clock must request a match pause.");
            Assert.AreEqual(DisplayStyle.Flex, Get<VisualElement>("modal").style.display.value);
            Assert.AreEqual("Пауза", Get<Label>("modalTitle").text);
            yield return null;
            Click(Get<Button>("resumeButton"));
            Assert.False(Get<bool>("menuPaused"));
        }
        finally
        {
            runtime.RequestStop();
            Set("runtime", null);
            panel.targetTexture = null;
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
        }
    }

    [UnityTest] public IEnumerator SpectatorTeamColorsMatchFlagOnMapsAndKeepPlayerShades()
    {
        var root=Get<VisualElement>("root");
        var panel=host.GetComponent<UIDocument>().panelSettings;
        var target=new RenderTexture(1280,720,24);
        target.Create();
        panel.targetTexture=target;
        root.style.width=1280;
        root.style.height=720;
        root.style.backgroundColor=new Color(.055f,.08f,.1f);
        try
        {
            Show(Fixture(8,firstTeam:3,secondTeam:7,eliminatedMask:1,domination:new PlayableDominationSnapshot(3,3,150,300)));
            var colors=root.Q<Button>("spectator-colors-toggle");
            var viewMode=root.Q<Button>("spectator-table-mode");
            var compact=Get<PlayableMapSurface>("compactMap");
            var tactical=Get<PlayableMapSurface>("tacticalMap");
            Color Paint(int slot)=>(Color)typeof(PlayableBootstrap).GetMethod("MatchPaint",Flags).Invoke(hud,new object[]{(PlayableOwner)slot});
            var original=Enumerable.Range(0,8).Select(Paint).ToArray();
            Assert.AreEqual("Цвета: игроки",colors.text);
            Submit(colors);

            Assert.AreEqual("Цвета: команды",colors.text);
            Assert.AreEqual("Игроки",viewMode.text);
            for(int slot=0;slot<8;slot++)
            {
                var owner=(PlayableOwner)slot;
                var expectedBase=original[slot%2];
                Assert.AreEqual(expectedBase,compact.OwnerPaint(owner));
                Assert.AreEqual(expectedBase,tactical.OwnerPaint(owner));
                var name=root.Q<Button>("spectator-player-Игрок "+(slot+1));
                Assert.AreEqual(Paint(slot),name.style.color.value);
                Assert.AreEqual(Paint(slot),name.style.borderLeftColor.value);
            }
            Assert.AreEqual(original[0],Paint(0),"An eliminated lead slot keeps the base color");
            Assert.AreEqual(original[1],Paint(1));
            Assert.AreEqual(4,Enumerable.Range(0,4).Select(i=>Paint(2*i)).Distinct().Count());
            Assert.AreEqual(4,Enumerable.Range(0,4).Select(i=>Paint(2*i+1)).Distinct().Count());
            Assert.AreEqual(original[0],root.Q<Button>("spectator-team-total-3")[0].style.color.value);
            Call("UpdateDominationFlag");
            var flag=typeof(PlayableBootstrap).GetField("dominationFlag",Flags).GetValue(hud);
            var fill=(Color)flag.GetType().GetField("fill",Flags).GetValue(flag);
            Assert.AreEqual(Color.Lerp(original[0],new Color(.05f,.1f,.13f),.40f),fill);

            var author=(NativeMatchChat.Message)Activator.CreateInstance(typeof(NativeMatchChat.Message),Flags,null,
                new object[]{2,NativeMatchChat.Public,"Игрок 3",2,"Проверка",0d},null);
            var chatText=typeof(PlayableBootstrap).GetMethod("ChatMessageText",Flags);
            Assert.That((string)chatText.Invoke(hud,new object[]{author}),Does.Contain(ColorUtility.ToHtmlStringRGB(Paint(2))));

            yield return null;yield return null;
            var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/spectator-native"));
            System.IO.Directory.CreateDirectory(folder);
            Capture(target,System.IO.Path.Combine(folder,"spectator-team-colors.png"));

            var beforePerspective=Paint(2);
            Call("SetSpectatorPerspective",PlayableOwner.Third);
            Submit(viewMode);
            Assert.AreEqual("Команды",viewMode.text);
            Assert.AreEqual(beforePerspective,Paint(2));
            Submit(viewMode);
            Assert.AreEqual("Свёрнуто",viewMode.text);
            root.style.width=420;
            yield return null;yield return null;
            Call("UpdateSpectatorHud");
            yield return null;yield return null;
            Assert.AreEqual("spectator-secondary-controls",colors.parent.name);
            Assert.AreEqual(DisplayStyle.Flex,colors.parent.resolvedStyle.display);
            Submit(colors);
            CollectionAssert.AreEqual(original,Enumerable.Range(0,8).Select(Paint).ToArray());
            Assert.AreEqual(original[2],compact.OwnerPaint(PlayableOwner.Third));
            Assert.AreEqual(original[2],tactical.OwnerPaint(PlayableOwner.Third));
            Assert.AreEqual("Свёрнуто",viewMode.text);
            Assert.AreEqual(PlayableOwner.Third,Get<PlayableOwner?>("spectatorPerspective"));
            Assert.That((string)chatText.Invoke(hud,new object[]{author}),Does.Contain(ColorUtility.ToHtmlStringRGB(original[2])));
        }
        finally
        {
            panel.targetTexture=null;
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
        }
    }

    [Test] public void SpectatorShadeSetsCoverEveryLobbyColor()
    {
        var shadeTable=(uint[,])typeof(SpectatorTeamPalette).GetField("SpectatorTeamShades",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        Assert.AreEqual(NativeLobbyConfiguration.ColorHex.Length,shadeTable.GetLength(0));
        for(int color=0;color<shadeTable.GetLength(0);color++)
        {
            uint basePaint=Convert.ToUInt32(NativeLobbyConfiguration.ColorHex[color].Substring(1),16);
            var shades=Enumerable.Range(0,shadeTable.GetLength(1)).Select(rank=>shadeTable[color,rank]).ToArray();
            Assert.AreEqual(shades.Length,shades.Distinct().Count());
            Assert.False(shades.Contains(basePaint));
        }
    }

    [Test] public void CollapsedTableDefersHiddenRowsAndReopensAtLatestFrame()
    {
        Set("localHumanCount",4);Call("SetSpectatorTableMode",TableMode.Collapsed);Show(Fixture(8,sequence:1));
        Assert.AreEqual(0,Get<VisualElement>("spectatorRows").childCount);
        Show(Fixture(8,sequence:2,income:i=>50+i));Assert.AreEqual(0,Get<VisualElement>("spectatorRows").childCount);
        Assert.Less(Get<VisualElement>("spectatorPanel").style.width.value.value,Get<VisualElement>("spectatorTable").style.width.value.value,"collapsed controls must leave room for split-view resources");
        Call("SetSpectatorTableMode",TableMode.Players);Call("UpdateSpectatorHud");
        Assert.AreEqual(2,Get<long>("spectatorSequence"));Assert.GreaterOrEqual(Get<VisualElement>("spectatorRows").childCount,8);
        var row=Get<VisualElement>("spectatorRows").Q("spectator-row-Игрок 1");StringAssert.Contains("50",((Label)row[1]).text);
        Assert.AreEqual(1,row.style.opacity.value);
        var eliminated=Get<VisualElement>("spectatorRows").Q("spectator-row-Игрок 8");
        Assert.AreEqual(.5f,eliminated.style.opacity.value);Assert.AreEqual(new Color(.13f,.15f,.16f,.95f),eliminated.style.backgroundColor.value);
    }
    [Test] public void ManualZoomAndPanSuspendAutoViewUntilReentryFromOverview()
    {
        Show(Fixture(2));
        var camera=new GameObject("Observer camera").AddComponent<Camera>();
        camera.transform.SetParent(host.transform);
        camera.orthographic=true;
        camera.orthographicSize=(float)PlayableProfile.Default.CameraMinZoom;
        Set("cameraView",camera);
        Call("SetSpectatorPerspective",PlayableOwner.Player);
        Call("Zoom",1f);
        Assert.False(Get<bool>("spectatorManualCamera"),"A clamped zoom does not interrupt follow");

        Call("Zoom",-1f);
        float zoom=camera.orthographicSize;
        Assert.Greater(zoom,PlayableProfile.Default.CameraMinZoom);
        Assert.True(Get<bool>("spectatorManualCamera"));
        Assert.AreEqual(PlayableOwner.Player,Get<PlayableSnapshot>("view").Owner);
        var position=camera.transform.position;
        Call("UpdateBotCamera");
        Assert.AreEqual(position,camera.transform.position);
        Assert.AreEqual(zoom,camera.orthographicSize);

        Call("SetSpectatorPerspective",PlayableOwner.Enemy);
        Assert.True(Get<bool>("spectatorManualCamera"),"Changing player directly keeps manual control");
        Call("SetSpectatorPerspective",PlayableOwner.Enemy);
        Call("SetSpectatorPerspective",PlayableOwner.Enemy);
        Assert.False(Get<bool>("spectatorManualCamera"),"Entering from overview restores follow");
        Call("PanCameraManually",Vector3.right*3);
        Assert.AreEqual(position+Vector3.right*3,camera.transform.position);
        Assert.True(Get<bool>("spectatorManualCamera"));
        Assert.AreEqual(PlayableOwner.Enemy,Get<PlayableSnapshot>("view").Owner);
    }
    Camera CreateTravelCamera(float zoom, float aspect)
    {
        var camera = new GameObject("Observer travel camera").AddComponent<Camera>();
        camera.transform.SetParent(host.transform);
        camera.orthographic = true;
        camera.orthographicSize = zoom;
        camera.aspect = aspect;
        camera.transform.SetPositionAndRotation(Vector3.up * 20, Quaternion.Euler(90, 0, 0));
        Set("cameraView", camera);
        Set("botCameraProfile", new SplitScreenHudProfile { botCameraSpeed = 8 });
        return camera;
    }

    [Test] public void ActivityPanUsesCurrentMatchRateWithBaseSpeedFloor()
    {
        var camera = CreateTravelCamera(16, 2);
        var target = new NavPoint(96, 0);
        foreach (var step in new[] { (Rate: .5, Position: 1), (Rate: 1d, Position: 2), (Rate: 2d, Position: 4), (Rate: 4d, Position: 8) })
        {
            Set("spectatorRate", step.Rate);
            Call("MoveBotCamera", target, false, .125f);
            Assert.That(camera.transform.position.x, Is.EqualTo(step.Position).Within(.001f));
        }
    }

    [TestCase(8f, 2f, 32f, 0f, false)]
    [TestCase(8f, 2f, 64f, 0f, false)]
    [TestCase(8f, 2f, 64.5f, 0f, true)]
    [TestCase(16f, 2f, 64.5f, 0f, false)]
    [TestCase(8f, 1f, 64f, 0f, true)]
    [TestCase(8f, 2f, 64f, 32f, false)]
    [TestCase(8f, 2f, 64f, 32.5f, true)]
    public void ActivitySnapsOnlyBeyondTwoCurrentViewportSpans(float zoom, float aspect, float x, float z, bool snap)
    {
        var camera = CreateTravelCamera(zoom, aspect);
        var start = camera.transform.position;
        var target = new NavPoint(x, z);
        Set("spectatorRate", .5d);
        Call("MoveBotCamera", target, false, .125f);
        var offset = new Vector3(x, 0, z);
        var expected = start + (snap ? offset : offset.normalized);
        Assert.That(Vector3.Distance(expected, camera.transform.position), Is.LessThan(.001f));
    }

    [Test] public void AssignedBotCameraPansAtBaseSpeedAcrossDistantActivity()
    {
        var camera = CreateTravelCamera(8, 2);
        Set("spectatorMode", false);
        Set("spectatorRate", 4d);
        Call("MoveBotCamera", new NavPoint(96, 0), false, .125f);
        Assert.That(camera.transform.position.x, Is.EqualTo(1).Within(.001f));
    }

    [Test] public void ObserverRendersNeutralPublicMinePadInUndiscoveredGround()
    {
        var p=PlayableProfile.Default;
        var site=new TerritorySite(74,PlayableBuildingKind.Mine,new NavPoint(16,14),p);
        var vision=new PlayableVision(1,64,64,4,p.FogEdgeFeather);
        vision.Refresh(Array.Empty<VisionSource>(),Array.Empty<KnownBuilding>());
        var snapshot=new PlayableSnapshot(p.ProfileId,p.Revision,1,7,1,1,RuntimeStatus.Running,false,
            PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),
            Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
            vision:vision.Snapshot(),publicSites:new[]{site});
        using(var world=new PlayableWorld(host.transform,p,staged:true)){
            world.RenderSites(snapshot);
            var pad=world.GraphicsRoot.Find("Site pad 74:0");
            Assert.NotNull(pad);
            Assert.Greater(pad.Find("Technical apron").GetComponent<MeshFilter>().sharedMesh.vertexCount,0);
            Assert.Zero(pad.Find("Capture").GetComponent<MeshFilter>().sharedMesh.vertexCount);
            var deck=pad.Find("Technical apron").GetComponent<MeshRenderer>();
            Assert.AreSame(world.Fog.Texture,deck.sharedMaterial.GetTexture("_FogMask"));
            Assert.IsFalse(deck.sharedMaterial.HasProperty("_FogLimit"),"Public pads use the full terrain fog mask");
        }
    }
    [Test] public void TeamTotalsUseOriginalRosterAndUpdateFromActivePlayers()
    {
        Show(Fixture(3,firstTeam:3,secondTeam:7,income:i=>i==1?90:4.44));
        var rows=Get<VisualElement>("spectatorRows");
        var total=rows.Q("spectator-team-total-3");
        CollectionAssert.AreEqual(new[]{total.name,"spectator-row-Игрок 1","spectator-row-Игрок 3","spectator-row-Игрок 2"},rows.Children().Select(row=>row.name));
        Assert.AreEqual("▾ Team 3",((Label)total[0]).text);
        Assert.AreEqual("+"+8.88.ToString("0.#")+"/с",((Label)total[1]).text);
        Assert.AreEqual("6/200",((Label)total[2]).text);
        Assert.AreEqual(PickingMode.Position,total.pickingMode);
        Assert.IsTrue(total.focusable);

        Call("SetSpectatorPerspective",PlayableOwner.Enemy);
        Show(Fixture(3,firstTeam:3,secondTeam:7,eliminatedMask:1<<2,sequence:2,income:i=>i==0?7:90));
        Assert.AreSame(total,rows.Q("spectator-team-total-3"));
        Assert.AreEqual("+7/с",((Label)total[1]).text);
        Assert.AreEqual("3/100",((Label)total[2]).text);

        Show(Fixture(3,firstTeam:3,secondTeam:7,eliminatedMask:(1<<2)|1,sequence:3));
        Assert.AreEqual("+0/с",((Label)total[1]).text);
        Assert.AreEqual("0/0",((Label)total[2]).text);
    }
    [Test] public void SplitFlagStaysAboveDividerWhenDiagnosticsReorder()
    {
        var panel=Get<VisualElement>("panelRoot");
        Set("view",Fixture(2,domination:new PlayableDominationSnapshot(1,1,57,143)).Overview);
        Call("UpdateDominationFlag");
        var flag=panel.Q("domination-flag");
        Assert.NotNull(flag);
        panel.AddToClassList("local-split-screen");
        var divider=new SplitScreenDividers();
        panel.Add(divider);
        OrbitalTheme.LayoutDeviceDiagnostics(panel);
        Assert.Greater(panel.IndexOf(flag),panel.IndexOf(divider));
    }

    [UnityTest] public IEnumerator FlagAndSpectatorTableKeepClearanceAcrossViewportWidths()
    {
        var root=Get<VisualElement>("root");
        var panelRoot=Get<VisualElement>("panelRoot");
        var panel=host.GetComponent<UIDocument>().panelSettings;
        var table=root.Q("spectator-summary");
        var scroll=root.Q<ScrollView>("spectator-table-scroll");
        var state=new PlayableDominationSnapshot(1,1,57,143);
        bool savedFps=NativeDevicePreferences.ShowFps;
        float savedScale=NativeDevicePreferences.UiScale;
        RenderTexture target=null;
        var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/spectator-native"));
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            NativeDevicePreferences.ShowFps=true;
            root.style.backgroundColor=new Color(.055f,.08f,.1f);
            var cases=new[]{
                (Width:1920,Height:1080,Scale:1f,Name:"wide"),
                (Width:1920,Height:1080,Scale:1.25f,Name:"large-ui"),
                (Width:1920,Height:1200,Scale:1f,Name:"wide-16-10"),
                (Width:1280,Height:800,Scale:1f,Name:"shifted"),
                (Width:640,Height:620,Scale:1f,Name:"narrow")
            };
            for(int index=0;index<cases.Length;index++)
            {
                var entry=cases[index];
                panel.targetTexture=null;
                if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}
                target=new RenderTexture(entry.Width,entry.Height,24);
                target.Create();
                panel.targetTexture=target;
                NativeDevicePreferences.UiScale=entry.Scale;
                float scale=OrbitalTheme.ReadableScale(entry.Width,entry.Height)*entry.Scale;
                panel.scale=scale;
                root.style.width=entry.Width/scale;
                root.style.height=entry.Height/scale;
                bool narrow=entry.Name=="narrow";
                Set("spectatorPerspective",narrow?(PlayableOwner?)PlayableOwner.Enemy:null);
                Show(Fixture(8,sequence:index+1,crowded:true,domination:state));
                for(int frame=0;frame<5;frame++){Call("UpdateSpectatorHud");yield return null;}

                var flag=panelRoot.Q("domination-flag");
                Assert.NotNull(flag);
                Assert.That(flag.Q<Label>().text,Is.EqualTo("143"));
                Assert.False(table.worldBound.Overlaps(flag.worldBound),entry.Name);
                if(entry.Width>=1600)
                {
                    Assert.Less(table.worldBound.width,root.worldBound.width/2);
                    if(index==0)Assert.That(flag.worldBound.center.x,Is.EqualTo(root.worldBound.center.x).Within(1f));
                    Assert.AreEqual(index==0?ScrollerVisibility.Hidden:ScrollerVisibility.AlwaysVisible,
                        scroll.horizontalScrollerVisibility);
                }
                if(index>0&&!narrow)
                {
                    Assert.Greater(flag.worldBound.center.x,root.worldBound.center.x+1);
                    Assert.That(flag.worldBound.xMin-table.worldBound.xMax,Is.EqualTo(6f).Within(1f));
                    Assert.That(flag.worldBound.center.x-root.worldBound.center.x,Is.LessThanOrEqualTo(76f));
                }
                if(!narrow)Assert.That(table.worldBound.yMin-root.worldBound.yMin,Is.EqualTo(8f).Within(1f));
                else Assert.Greater(table.worldBound.yMin,flag.worldBound.yMax);
                Capture(target,System.IO.Path.Combine(folder,"flag-table-"+entry.Name+".png"));

                if(entry.Name=="shifted")
                {
                    Call("SetSpectatorTableMode",TableMode.Collapsed);
                    yield return null;yield return null;
                    Assert.That(flag.worldBound.center.x,Is.EqualTo(root.worldBound.center.x).Within(1f));
                    Call("SetSpectatorTableMode",TableMode.Players);
                }
            }
            Show(Fixture(8,sequence:6));
            yield return null;yield return null;
            Assert.That(table.worldBound.yMin-root.worldBound.yMin,Is.EqualTo(8f).Within(1f));
        }
        finally
        {
            NativeDevicePreferences.ShowFps=savedFps;
            NativeDevicePreferences.UiScale=savedScale;
            panel.targetTexture=null;
            if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}
        }
    }

    [UnityTest] public IEnumerator ModeSwitchCyclesLatestTeamTotalsAndRestoresPlayerGroups()
    {
        var root=Get<VisualElement>("root");
        var panel=host.GetComponent<UIDocument>().panelSettings;
        var target=new RenderTexture(1280,720,24);
        target.Create();
        panel.targetTexture=target;
        root.style.width=1280;
        root.style.height=720;
        root.style.backgroundColor=new Color(.055f,.08f,.1f);
        var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/spectator-native"));
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            Show(Fixture(3,firstTeam:3,secondTeam:7));
            var button=root.Q<Button>("spectator-table-mode");
            var rows=Get<VisualElement>("spectatorRows");
            var header=Get<VisualElement>("spectatorHead");
            var scroll=Get<ScrollView>("spectatorTableScroll");
            var group=rows.Q<Button>("spectator-team-total-3");
            string[] VisibleRows()=>rows.Children().Where(row=>row.style.display.value!=DisplayStyle.None).Select(row=>row.name).ToArray();

            void AssertActiveDot(int active)
            {
                var dots=button.Q("spectator-mode-indicators");
                Assert.AreEqual(3,dots.childCount);
                for(int i=0;i<dots.childCount;i++)
                {
                    Assert.AreEqual(i==active,dots[i].style.backgroundColor.value==OrbitalTheme.Cyan);
                    Assert.AreEqual(PickingMode.Ignore,dots[i].pickingMode);
                }
            }

            Assert.AreEqual("Игроки",button.text);
            AssertActiveDot(0);
            yield return null;yield return null;
            Capture(target,System.IO.Path.Combine(folder,"table-mode-players.png"));
            Submit(group);
            Call("SetSpectatorPerspective",PlayableOwner.Enemy);
            Set("spectatorRate",2d);

            Submit(button);
            Assert.AreEqual("Команды",button.text);
            AssertActiveDot(1);
            var solo=rows.Q<Button>("spectator-team-total-7");
            CollectionAssert.AreEqual(new[]{group.name,solo.name},VisibleRows());
            Assert.AreEqual("Team 3",((Label)group[0]).text);
            Assert.AreEqual("Team 7",((Label)solo[0]).text);
            Assert.False(group.focusable);
            Assert.False(solo.focusable);
            Assert.AreEqual("КОМАНДА",((Label)header[0]).text);
            Assert.AreEqual(4,header.Children().Count(cell=>cell.style.display.value!=DisplayStyle.None));
            Assert.AreEqual("ПОТЕРИ", ((Label)header[3]).text);
            Assert.AreEqual("—", ((Label)group[3]).text);
            Show(Fixture(3,firstTeam:3,secondTeam:7,sequence:2,eliminatedMask:1<<2,income:i=>i==0?7:90,
                lossCosts:new long[]{350, 0, 740}));
            Assert.AreEqual("1090", ((Label)group[3]).text, "The eliminated player's costs stay in the team total.");
            Assert.AreEqual("0", ((Label)solo[3]).text);
            Assert.AreEqual("+7/с",((Label)group[1]).text);
            Assert.AreEqual("3/100",((Label)group[2]).text);
            Assert.AreEqual("+90/с",((Label)solo[1]).text);
            yield return null;yield return null;
            Assert.AreEqual(ScrollerVisibility.Hidden,scroll.horizontalScrollerVisibility);
            Assert.AreEqual(74,scroll.worldBound.height,1f);
            Capture(target,System.IO.Path.Combine(folder,"table-mode-teams.png"));

            Submit(button);
            Assert.AreEqual("Свёрнуто",button.text);
            AssertActiveDot(2);
            Assert.AreEqual(DisplayStyle.None,scroll.style.display.value);
            yield return null;yield return null;
            Capture(target,System.IO.Path.Combine(folder,"table-mode-collapsed.png"));

            Show(Fixture(3,firstTeam:3,secondTeam:7,sequence:3,income:i=>i==1?40:10,
                lossCosts:new long[]{360, 20, 740}));
            Submit(button);
            Assert.AreEqual("Игроки",button.text);
            AssertActiveDot(0);
            CollectionAssert.AreEqual(new[]{group.name,"spectator-row-Игрок 2"},VisibleRows());
            Assert.AreEqual("▸ Team 3",((Label)group[0]).text);
            Assert.AreEqual("+20/с",((Label)group[1]).text);
            Assert.AreEqual(PlayableOwner.Enemy,Get<PlayableOwner?>("spectatorPerspective"));
            Assert.AreEqual(2d,Get<double>("spectatorRate"));
            Submit(group);
            Assert.AreEqual(4,VisibleRows().Length);
            Assert.AreEqual("360", ((Label)rows.Q("spectator-row-Игрок 1")[3]).text);
            Assert.AreEqual("1100", ((Label)group[3]).text);
            yield return null;
            yield return null;
            Assert.AreEqual(header[3].worldBound.xMin, group[3].worldBound.xMin, .5f);
            Capture(target,System.IO.Path.Combine(folder,"table-mode-losses.png"));
        }
        finally
        {
            panel.targetTexture=null;
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
        }
    }

    [TestCase(false)][TestCase(true)] public void EscalationUsesEachPlayersOwnLevelProgressAndBothCooldowns(bool compact)
    {
        int secondAbility=compact?3:2;
        var source=Fixture(8);var ready=new OrbitalEscalationSnapshot(2,125,250,0,0,new[]{new OrbitalAbilitySnapshot(1,0,30,1)},Array.Empty<int>());
        var cooling=new OrbitalEscalationSnapshot(3,40,200,3,2,new[]{new OrbitalAbilitySnapshot(1,0,30,1),new OrbitalAbilitySnapshot(secondAbility,8.2,30,2)},Array.Empty<int>());
        var maximum=new OrbitalEscalationSnapshot(compact?5:6,0,0,0,0,(compact?new[]{1,3,4,6}:new[]{1,2,3,4,6}).Select(id=>new OrbitalAbilitySnapshot(id,0,30,1)).ToArray(),Array.Empty<int>());
        OrbitalEscalationSnapshot ReadFrame(OrbitalEscalationSnapshot orbital) =>
            LanJson.Read<OrbitalEscalationSnapshot>(LanJson.Write(orbital));
        var players=source.Players.Select((player,i)=>player.WithOrbital(ReadFrame(i==0?ready:i==1?cooling:i==7?maximum:OrbitalEscalationSnapshot.Empty))).ToArray();
        Assert.AreEqual(8.2,players[1].Orbital.Abilities[1].Recovery);
        Assert.AreEqual(4.1,players[1].Orbital.Abilities[1].Remaining);
        var frame=(PlayableSpectatorFrame)Activator.CreateInstance(typeof(PlayableSpectatorFrame),Flags,null,new object[]{players[0],players},null);Show(frame);
        var rows=Get<Dictionary<string,VisualElement>>("spectatorRowCache");var a=rows["Игрок 1"][7];var b=rows["Игрок 2"][7];var max=rows["Игрок 8"][7];
        Assert.AreEqual("2",a.Q<Label>("spectator-escalation-number").text);Assert.AreEqual(.5f,a.Q<OrbitalProgressRing>().Fraction);
        Assert.That(a.Q("spectator-ability-1").tooltip,Does.Contain("готово"));Assert.IsEmpty(a.Q<Label>("seconds").text);Assert.IsEmpty(a.Query<Button>().ToList(),"Read-only observer abilities must never expose commands");
        Assert.AreEqual("2",b.Q("spectator-ability-1").Q<Label>("seconds").text,"Common cooldown also gates an otherwise ready ability");
        Assert.AreEqual("5",b.Q("spectator-ability-"+secondAbility).Q<Label>("seconds").text,"Use speed-adjusted personal remaining time, rounded upward");
        Assert.True(b.Q<OrbitalProgressRing>().Pending);Assert.That(b[0].tooltip,Does.Contain("Ожидается выбор"));
        Assert.AreEqual("MAX",max.Q<Label>("spectator-escalation-number").text);Assert.AreEqual(1,max.Q<OrbitalProgressRing>().Fraction);Assert.AreEqual(compact?4:5,max[1].childCount,"All selected abilities remain visible even for an eliminated player");
        Assert.AreEqual(0,rows["Игрок 3"][7][1].childCount);Call("SetSpectatorPerspective",PlayableOwner.Enemy);Call("UpdateSpectatorHud");
        Assert.AreEqual("2",a.Q<Label>("spectator-escalation-number").text);Assert.AreEqual("5",b.Q("spectator-ability-"+secondAbility).Q<Label>("seconds").text);
        var legacy=new OrbitalEscalationSnapshot(compact?5:6,0,0,0,0,new[]{
            new OrbitalAbilitySnapshot(1,0,30,0),new OrbitalAbilitySnapshot(secondAbility,8.2,30,0)
        },Array.Empty<int>());
        Call("UpdateSpectatorEscalation",b,ReadFrame(legacy));
        Assert.IsEmpty(b.Q("spectator-ability-1").Q<Label>("seconds").text);
        Assert.AreEqual("5",b.Q("spectator-ability-"+secondAbility).Q<Label>("seconds").text);
        Call("UpdateSpectatorEscalation",b,ready);Assert.AreEqual(1,b[1].childCount);Assert.IsEmpty(b.Q<Label>("seconds").text);Assert.AreEqual(DisplayStyle.None,b.Q<OrbitalCooldownSweep>().style.display.value);
    }
    [UnityTest] public IEnumerator EscalationColumnStaysAccessibleInNarrowPerspective()
    {
        var root=Get<VisualElement>("root");root.style.width=640;root.style.height=620;Show(Fixture(8));Call("SetSpectatorPerspective",PlayableOwner.Enemy);Call("UpdateHud");Call("UpdateSpectatorHud");
        yield return null;yield return null;Call("UpdateSpectatorHud");yield return null;yield return null;
        var panel=Get<VisualElement>("spectatorPanel");var scroll=Get<ScrollView>("spectatorTableScroll");var table=Get<VisualElement>("spectatorTable");var cell=Get<Dictionary<string,VisualElement>>("spectatorRowCache")["Игрок 1"][7];
        Assert.False(panel.worldBound.Overlaps(Get<VisualElement>("top").worldBound));Assert.Greater(table.worldBound.width,scroll.contentViewport.worldBound.width);
        scroll.ScrollTo(cell);yield return null;yield return null;Assert.LessOrEqual(cell.worldBound.xMax,scroll.contentViewport.worldBound.xMax+1);Assert.GreaterOrEqual(cell.worldBound.xMin,scroll.contentViewport.worldBound.xMin-1);
        var total=table.Q("spectator-team-total-1");
        Assert.AreEqual(Get<VisualElement>("spectatorHead")[1].worldBound.xMin,total[1].worldBound.xMin,.5f);
        Assert.AreEqual("12/400",((Label)total[2]).text);
        Call("SetSpectatorTableMode",TableMode.Collapsed);Assert.AreEqual(DisplayStyle.None,scroll.style.display.value);Assert.AreEqual(8,Get<Dictionary<string,VisualElement>>("spectatorRowCache").Count);
        Call("SetSpectatorTableMode",TableMode.Players);Assert.AreEqual(DisplayStyle.Flex,scroll.style.display.value);
    }
    [Test] public void ProducerUpgradeQueueUsesBuildingPortraitAndNeverUnitRepeatBadge()
    {
        var players=new[]{PlayableBuildingKind.Factory,PlayableBuildingKind.Hangar}.Select((kind,i)=>{
            var owner=(PlayableOwner)i;var unit=i==0?PlayableEntityKind.Tank:PlayableEntityKind.Hawk;
            var orders=new[]{new PlayableProductionOrderSnapshot(1,unit,300,0,30,15,true,true),new PlayableProductionOrderSnapshot(2,unit,100,3,30,30,false)};
            var buildings=new[]{new PlayableBuildingSnapshot(10+i,owner,PlayableBuildingKind.Headquarters,default,1000,1,0,0,default),new PlayableBuildingSnapshot(20+i,owner,kind,default,250,1,2,.5,default,orders:orders,repeat:true,repeatKind:unit)};
            return new PlayableSnapshot(PlayableProfile.RequiredProfileId,1,1,7,1,1,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,1000,null,Array.Empty<PlayableEntitySnapshot>(),buildings,Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,owner:owner,ownerId:"player-"+i,population:new PlayablePopulationSnapshot(0,0,100),activeProfile:PlayableProfile.Default);
        }).ToArray();
        var frame=(PlayableSpectatorFrame)Activator.CreateInstance(typeof(PlayableSpectatorFrame),Flags,null,new object[]{players[0],players},null);Show(frame);
        var rows=Get<VisualElement>("spectatorRows");
        for(int i=0;i<2;i++){
            var icons=rows[i][5].Query<OrbitalGlyph>().ToList();Assert.AreEqual(i==0?"factoryUpgraded":"hangarUpgraded",icons[0].Kind);
            Assert.False(rows[i][5][0].Query<Label>().ToList().Any(l=>l.text=="∞"));Assert.AreEqual(1,icons.Count,"Queued units wait for the upgrade");
        }
    }
    [Test] public void HangarQueueAndLivingHawksAppearInSpectatorSummary()
    {
        Show(Fixture(2,hawks:true));
        var rows=Get<VisualElement>("spectatorRows");Assert.AreEqual(2,rows.childCount);
        foreach(var row in rows.Children())
        {
            Assert.AreEqual("hawk",row[4].Q<OrbitalGlyph>().Kind);
            var queue=row[5].Query<OrbitalGlyph>().ToList();Assert.AreEqual(2,queue.Count);
            Assert.AreEqual(1,queue.Count(g=>g.Kind=="hawk"));
            Assert.That(row[5].Query<Label>().ToList().Select(x=>x.text),Does.Contain("∞"));
        }
    }
    [Test] public void ArmySystemsShowOnlyHighestActiveOrCompletedLevelForEachPlayer()
    {
        Show(Fixture(2,armySystems:true));
        var rows=Get<Dictionary<string,VisualElement>>("spectatorRowCache");
        var weapons=rows["Игрок 1"][6];var defense=rows["Игрок 2"][6];
        Assert.AreEqual(1,weapons.childCount);Assert.AreEqual(1,defense.childCount);
        Assert.AreEqual("weapon-systems-2",weapons.Q<OrbitalGlyph>().Kind);
        Assert.AreEqual("defensive-systems-2",defense.Q<OrbitalGlyph>().Kind);
        Assert.That(weapons[0].tooltip,Does.Contain("Передовые оружейные системы").And.Contain("30%"));
        Assert.That(defense[0].tooltip,Does.Contain("Передовые защитные системы").And.Contain("30%"));
        Assert.False(weapons[0].Query<Label>().ToList().Any(l=>l.text=="✓"));
        Assert.False(defense[0].Query<Label>().ToList().Any(l=>l.text=="✓"));
        Assert.AreEqual(20,weapons[0].Children().Last().style.width.value.value,.001,"active level 2 has 9 / 45 progress");
        Call("SetSpectatorPerspective",PlayableOwner.Enemy);Call("UpdateHud");Call("UpdateSpectatorHud");
        Assert.AreEqual(1,rows["Игрок 1"][6].childCount);Assert.That(rows["Игрок 1"][6][0].tooltip,Does.Contain("оружейные"));
    }
    [Test] public void CrowdedRowsShowTopUnitsActiveProductionAndHighestLevels()
    {
        Show(Fixture(2,allCompleted:true,crowded:true));
        var row=Get<Dictionary<string,VisualElement>>("spectatorRowCache")["Игрок 1"];
        var units=row[4];var production=row[5];var upgrades=row[6];
        Assert.AreEqual(3,units.childCount);
        Assert.That(units.Query<OrbitalGlyph>().ToList().Select(g=>g.Kind),Is.EqualTo(new[]{"hawk","tank"}));
        Assert.That(units[2].Q<Label>().text,Is.EqualTo("…"));
        Assert.That(units[2].tooltip,Does.Contain("Ястреб ×5").And.Contain("×3").And.Contain("Исследователь ×2"));

        Assert.AreEqual(4,production.childCount);
        Assert.That(production.Query<OrbitalGlyph>().ToList().Select(g=>g.Kind),Is.EqualTo(new[]{"refinery","hangarUpgraded","tank"}));
        Assert.That(production[3].Q<Label>().text,Is.EqualTo("…"));
        foreach(var item in production.Children().Take(3))
            Assert.That(production[3].tooltip,Does.Contain(item.tooltip));
        Assert.That(production[3].tooltip,Does.Contain("Шквал").And.Not.Contain("Исследователь"));

    }

    [Test] public void CrowdedResearchShowsEveryFamilyWithIndividualIconAndTooltip()
    {
        Show(Fixture(2,allCompleted:true,crowded:true));
        var upgrades=Get<Dictionary<string,VisualElement>>("spectatorRowCache")["Игрок 1"][6];
        Assert.Greater(upgrades.childCount,4);
        var researchIcons=upgrades.Query<OrbitalGlyph>().ToList();
        Assert.AreEqual(upgrades.childCount,researchIcons.Count,"Every displayed upgrade has its own artwork.");
        Assert.That(researchIcons.Take(3).Select(g=>g.Kind),
            Is.EqualTo(new[]{"weapon-systems-3","defensive-systems-3","reinforced-concrete-2"}));
        Assert.That(upgrades.Children().Select(tile=>tile.tooltip.Split('\n')[0]),
            Does.Contain(PlayableResearchRules.Name(PlayableResearchKind.ExplorerRocketLauncher))
                .And.Not.Contain(PlayableResearchRules.Name(PlayableResearchKind.ImprovedWeaponSystems)));
        Assert.AreEqual(Wrap.Wrap,upgrades.style.flexWrap.value);
        Assert.That(researchIcons.Take(3).All(icon=>icon.Q<PortraitUpgradeMark>()==null));
        var rockets=researchIcons.Single(icon=>icon.Kind=="explorerRocket");
        Assert.AreEqual(3,rockets.Q<PortraitUpgradeMark>().ChevronCount);
        Assert.AreEqual(DisplayStyle.Flex,rockets.Q<PortraitUpgradeMark>().style.display.value);

        Show(Fixture(3,sequence:2));
        var assault=Get<Dictionary<string,VisualElement>>("spectatorRowCache")["Игрок 3"][6]
            .Query<OrbitalGlyph>().ToList().Single(icon=>icon.Kind=="assault");
        Assert.AreEqual(2,assault.Q<PortraitUpgradeMark>().ChevronCount);
        Assert.AreEqual(DisplayStyle.Flex,assault.Q<PortraitUpgradeMark>().style.display.value);
        Assert.False(assault.parent.Query<Label>().ToList().Any(label=>label.text=="✓"));
    }
    [Test] public void RepeatedPublicationsReuseArtworkAndRefreshUnitAndQueueKinds()
    {
        Show(Fixture(2));
        var row=Get<Dictionary<string,VisualElement>>("spectatorRowCache")["Игрок 1"];
        var unit=row[4].Q<OrbitalGlyph>();var queued=row[5][1].Q<OrbitalGlyph>();
        Show(Fixture(2,hawks:true,sequence:2));
        Assert.AreSame(unit,row[4].Q<OrbitalGlyph>());Assert.AreEqual("hawk",unit.Kind);
        Assert.AreSame(queued,row[5][1].Q<OrbitalGlyph>());Assert.AreEqual("hawk",queued.Kind);
        Assert.AreEqual("1",((Label)row[4][0][1]).text);
        Show(Fixture(2,sequence:3));
        Assert.AreSame(unit,row[4].Q<OrbitalGlyph>());Assert.AreEqual("tank",unit.Kind);
        Assert.AreSame(queued,row[5][1].Q<OrbitalGlyph>());Assert.AreEqual("tank",queued.Kind);
    }
    [Test] public void ReusedIconRefreshesProgressAndClearsRemovedOverflowTooltip()
    {
        Show(Fixture(2,crowded:true));
        var production=Get<Dictionary<string,VisualElement>>("spectatorRowCache")["Игрок 1"][5];
        var upgrade=production[1];var glyph=upgrade.Q<OrbitalGlyph>();var bar=upgrade[1];
        Assert.AreEqual(50,bar.style.width.value.value,.001);
        Call("ShowSpectatorTooltip",production[3]);
        Assert.That(Get<Label>("spectatorTooltip").text,Does.Contain("Шквал"));
        Show(Fixture(2,hawks:true,sequence:2));
        Assert.AreSame(glyph,upgrade.Q<OrbitalGlyph>());
        Assert.AreSame(bar,upgrade[1]);
        Assert.AreEqual("hawk",glyph.Kind);
        Assert.That(upgrade.Children().OfType<Label>().Single().text,Is.EqualTo("∞"));
        Assert.AreEqual(2,production.childCount);
        Assert.AreEqual(DisplayStyle.None,Get<Label>("spectatorTooltip").style.display.value);
    }
    [Test] public void AllRowsSurvivePerspectiveCollapseAndInspectionIsReadOnly()
    {
        var priorLights=UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Select(x=>x.GetInstanceID()).ToArray();Call("CreateWorld");
        try{
        var frame=Fixture(8);Show(frame);var root=Get<VisualElement>("root");Assert.AreEqual(8,Get<Dictionary<string,VisualElement>>("spectatorRowCache").Count);
        Call("SetSpectatorPerspective",PlayableOwner.Enemy);Call("UpdateHud");Call("UpdateSpectatorHud");Assert.AreEqual(PlayableOwner.Enemy,Get<PlayableOwner?>("spectatorPerspective"));Assert.AreEqual(8,Get<Dictionary<string,VisualElement>>("spectatorRowCache").Count);
        Call("SetSpectatorTableMode",TableMode.Collapsed);Assert.AreEqual(DisplayStyle.None,Get<VisualElement>("spectatorRows").style.display.value);Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>("top").style.display.value);
        Call("ToggleMap");Assert.True(Get<bool>("mapOpen"));Call("ToggleMap");Assert.False(Get<bool>("mapOpen"));
        Set("inspectionEntityId",10);Call("ValidateInspection");Assert.AreEqual(0,Get<int>("inspectionEntityId"));
        Set("inspectionEntityId",11);Call("UpdateHud");Assert.False(root.Q<Button>("production-slot-0").enabledSelf);Assert.False(root.Q<Button>("production-slot-0").tooltip.Contains("отмен"));Assert.AreEqual(DisplayStyle.None,Get<OrbitalBattleRing>("battleRing").style.display.value);
        Call("ResearchClick",PlayableResearchKind.TankChassis);Call("ExecuteBattleAction","tank",false,false);Assert.AreEqual(0,Get<long>("sequence"));
        Call("SetSpectatorPerspective",PlayableOwner.Enemy);Assert.IsNull(Get<PlayableOwner?>("spectatorPerspective"));
        Assert.AreEqual(0,Get<System.Collections.Generic.HashSet<int>>("selection").Count);
        Call("InspectAsSpectator",100);Call("UpdateHud");
        Assert.AreEqual(DisplayStyle.Flex,root.Q("selection-stats").style.display.value);
        Assert.Greater(root.Q("applied-upgrades").childCount,0);
        Assert.AreEqual(0,Get<System.Collections.Generic.HashSet<int>>("selection").Count);
        }finally{
            var camera=Get<Camera>("cameraView");if(camera!=null)UnityEngine.Object.DestroyImmediate(camera.gameObject);Set("cameraView",null);
            foreach(var light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Where(x=>!priorLights.Contains(x.GetInstanceID())))UnityEngine.Object.DestroyImmediate(light.gameObject);
        }
    }
    [UnityTest] public IEnumerator SpeedButtonsDriveActualRuntimeAndKeepPlayerPaint()
    {
        using(var runtime=new PlayableRuntime(PlayableProfile.Default,91,7,autonomousOwnerAi:false,autonomousEnemyAi:false,spectator:true))
        {
            Set("runtime",runtime);var root=Get<VisualElement>("root");Show(Fixture(2));root.style.width=1280;root.style.height=720;Call("ApplyResponsiveHud",1280f);
            try
            {
                yield return null;yield return null;
                long slow=0,fast=0;
                foreach(double rate in new[]{.5,4d,1d,2d})
                {
                    var button=root.Query<Button>().ToList().Single(b=>b.userData is double value&&value==rate);button.Focus();
                    if(rate==4)
                    {
                        var point=button.worldBound.center;Assert.AreSame(button,root.panel.Pick(point),"Speed button must receive pointer input at its visible centre");
                        using(var down=PointerDownEvent.GetPooled(new Event{type=EventType.MouseDown,button=0,mousePosition=point})){down.target=button;button.SendEvent(down);}
                        using(var up=PointerUpEvent.GetPooled(new Event{type=EventType.MouseUp,button=0,mousePosition=point})){up.target=button;button.SendEvent(up);}
                    }
                    else using(var submit=NavigationSubmitEvent.GetPooled()){submit.target=button;button.SendEvent(submit);}
                    Assert.AreEqual(rate,Get<double>("spectatorRate"));
                    long start=runtime.Latest.Tick;double deadline=Time.realtimeSinceStartupAsDouble+.5;
                    while(Time.realtimeSinceStartupAsDouble<deadline)yield return null;
                    long ticks=runtime.Latest.Tick-start;TestContext.WriteLine(rate+"x: "+ticks+" ticks");if(rate==.5)slow=ticks;if(rate==4)fast=ticks;
                }
                Assert.Greater(slow,0);Assert.Greater(fast,slow*3,"Speed buttons must change actual fixed-tick progress, not just button colour");
                Call("SetSpectatorPerspective",PlayableOwner.Enemy);Call("UpdateHud");yield return null;yield return null;
                var credits=Get<Label>("creditsLabel");Assert.True(credits.text.StartsWith("940"));Assert.AreEqual(DisplayStyle.None,Get<Label>("objective").style.display.value);Assert.LessOrEqual(credits.worldBound.xMax,root.worldBound.xMax);Assert.GreaterOrEqual(credits.worldBound.xMin,0);
                Call("ApplyResponsiveHud",800f);root.style.width=800;yield return null;yield return null;Call("UpdateHud");yield return null;
                Assert.False(Get<VisualElement>("spectatorPanel").worldBound.Overlaps(Get<VisualElement>("top").worldBound),"Perspective resources must remain clear of the table on narrow screens");
                foreach(var row in Get<VisualElement>("spectatorRows").Children())
                {var name=(Button)row[0];Assert.AreEqual(name.style.borderLeftColor.value,name.style.color.value);}
            }
            finally{runtime.RequestStop();Assert.True(System.Threading.SpinWait.SpinUntil(()=>runtime.IsStopped,5000));Set("runtime",null);}
        }
    }
    // Wall-clock diagnostic: run this exact method through tools/unity.sh exclusive.
    // Shared-host workload can mask the target cadence; retain failures as evidence.
    [UnityTest] public IEnumerator LobbySpectatorSpeedAdvancesTheAuthoredMatchWithBots()
    {
        var profile=PlayableProfile.ThreeCrossingsDefault;var setup=new NativeLobbyConfiguration{HasExplicitSeed=true,ExplicitSeed=7};setup.InitializeParticipants();foreach(var player in setup.Participants)player.Human=false;
        using(var runtime=PlayableRuntime.CreateLobbyMatch(profile,92,setup))using(var routes=new UnityHostRouteService())
        {
            Set("runtime",runtime);Set("matchSetup",setup);var root=Get<VisualElement>("root");
            try
            {
                double ready=Time.realtimeSinceStartupAsDouble+45;
                while(runtime.Latest.Tick<3&&Time.realtimeSinceStartupAsDouble<ready){routes.Service(runtime,profile.NavigationRequestsPerFrame);yield return null;}
                Assert.IsNull(runtime.Latest.Failure);Assert.GreaterOrEqual(runtime.Latest.Tick,3,"Actual lobby must finish startup and run");
                long slow=0,fast=0;
                foreach(double rate in new[]{.5,4d,1d,2d})
                {
                    var button=root.Query<Button>().ToList().Single(b=>b.userData is double value&&value==rate);button.Focus();
                    using(var submit=NavigationSubmitEvent.GetPooled()){submit.target=button;button.SendEvent(submit);}
                    double warm=Time.realtimeSinceStartupAsDouble+.25;
                    while(Time.realtimeSinceStartupAsDouble<warm){routes.Service(runtime,profile.NavigationRequestsPerFrame);yield return null;}
                    long start=runtime.Latest.Tick;double deadline=Time.realtimeSinceStartupAsDouble+1;
                    while(Time.realtimeSinceStartupAsDouble<deadline){routes.Service(runtime,profile.NavigationRequestsPerFrame);yield return null;}
                    long ticks=runtime.Latest.Tick-start;TestContext.WriteLine("lobby "+rate+"x: "+ticks+" ticks; cpu="+runtime.Latest.Metrics.TickCpuMilliseconds+"ms; interval="+runtime.Latest.Metrics.TickIntervalMilliseconds+"ms; tick="+runtime.Latest.Tick+"; status="+runtime.Latest.Status+"; outcome="+runtime.Latest.Outcome+"; paused="+runtime.Latest.Paused+"; stopped="+runtime.IsStopped);
                    Assert.IsNull(runtime.Latest.Failure);Assert.AreEqual(PlayableMatchOutcome.Playing,runtime.Latest.Outcome);Assert.Greater(ticks,0,"Every speed switch must keep the actual match ticking");if(rate==.5)slow=ticks;if(rate==4)fast=ticks;
                }
                Assert.Greater(slow,0);Assert.Greater(fast,slow*3,"Actual bot match must respond to spectator speed");
            }
            finally{runtime.RequestStop();Assert.True(System.Threading.SpinWait.SpinUntil(()=>runtime.IsStopped,5000));Set("runtime",null);}
        }
    }
    [Test] public void FogPerspectiveRefreshesEvenWhenTeamsShareRevisionNumber()
    {
        var a=new PlayableVision(1,64,64,4,PlayableProfile.Default.FogEdgeFeather);var b=new PlayableVision(2,64,64,4,PlayableProfile.Default.FogEdgeFeather);
        a.Refresh(new[]{new VisionSource(new NavPoint(-20,0),8)},Array.Empty<KnownBuilding>());b.Refresh(new[]{new VisionSource(new NavPoint(20,0),8)},Array.Empty<KnownBuilding>());
        Assert.AreEqual(a.Snapshot().FogRevision,b.Snapshot().FogRevision);
        using(var fog=new PlayableFogMask(PlayableProfile.Default))using(var terrain=new PlayableMapTerrain(PlayableProfile.Default))
        {
            var overview=new PlayableVision(-1,64,64,4,PlayableProfile.Default.FogEdgeFeather);overview.Refresh(new[]{new VisionSource(default,192)},Array.Empty<KnownBuilding>());
            fog.Update(overview.Snapshot(),1);terrain.Update(fog);var publicPixels=terrain.Texture.GetPixels32();
            fog.Update(a.Snapshot(),1);terrain.Update(fog);long builds=fog.TargetBuilds;
            fog.Update(b.Snapshot(),1);Assert.AreEqual(builds+1,fog.TargetBuilds);terrain.Update(fog);var ownerPixels=terrain.Texture.GetPixels32();Assert.False(publicPixels.SequenceEqual(ownerPixels));
            fog.Update(b.Snapshot(),1);Assert.AreEqual(builds+1,fog.TargetBuilds);Assert.False(terrain.Update(fog));
            fog.Update(overview.Snapshot(),1);terrain.Update(fog);CollectionAssert.AreEqual(publicPixels,terrain.Texture.GetPixels32(),"Returning from an owner perspective must restore full overview terrain");
        }
    }
    [UnityTest] public IEnumerator NativeR7FramesAndTooltip()
    {
        var root=Get<VisualElement>("root");var panel=host.GetComponent<UIDocument>().panelSettings;var texture=new RenderTexture(1600,900,24);texture.Create();panel.targetTexture=texture;float scale=OrbitalTheme.ReadableScale(1600,900);root.style.width=1600/scale;root.style.height=900/scale;root.style.backgroundColor=new Color(.055f,.08f,.1f);
        var priorLights=UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Select(x=>x.GetInstanceID()).ToArray();Call("CreateWorld");var camera=Get<Camera>("cameraView");camera.orthographicSize=18;camera.transform.position=new Vector3(0,28,-22);camera.transform.LookAt(Vector3.zero);
        var world=Get<PlayableWorld>("world");world.Building(10,"Factory",true).Root.position=new Vector3(0,0,4);world.Tank(100,true,PlayableEntityKind.Tank).Root.position=Vector3.zero;var vision=new PlayableVision(-1,64,64,4,PlayableProfile.Default.FogEdgeFeather);vision.Refresh(new[]{new VisionSource(default,192)},Array.Empty<KnownBuilding>());world.Fog.Update(vision.Snapshot(),1);
        var backdrop=new RenderTexture(1600,900,24);backdrop.Create();camera.targetTexture=backdrop;var scene=new VisualElement{pickingMode=PickingMode.Ignore};scene.style.position=Position.Absolute;scene.style.left=0;scene.style.right=0;scene.style.top=0;scene.style.bottom=0;scene.style.backgroundImage=new StyleBackground(Background.FromRenderTexture(backdrop));root.Insert(0,scene);
        Get<PlayableMapTerrain>("mapTerrain").ShowPublicTerrain();Get<PlayableMapSurface>("compactMap").SetPublic(new[]{new PlayableMapMark(1,default,PlayableBuildingKind.Headquarters,MapMarkState.Ready,PlayableOwner.Player)},64);Get<Button>("mapClock").text="08:42";
        var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/spectator-native"));System.IO.Directory.CreateDirectory(folder);
        try
        {
            foreach(int count in new[]{2,8})
            {
                var raw=Fixture(count);var seeded=raw.Players.Select((player,i)=>player.WithOrbital(new OrbitalEscalationSnapshot(i==0?3:6,i==0?125:0,i==0?250:0,0,0,Enumerable.Range(1,i==0?3:5).Select(id=>new OrbitalAbilitySnapshot(id,id==2?17:id==3?42:0,60,1)).ToArray(),Array.Empty<int>()))).ToArray();var frame=(PlayableSpectatorFrame)Activator.CreateInstance(typeof(PlayableSpectatorFrame),Flags,null,new object[]{seeded[0],seeded},null);Get<System.Collections.Generic.Dictionary<string,VisualElement>>("spectatorRowCache").Clear();Get<VisualElement>("spectatorRows").Clear();Set("spectatorSequence",-1L);Show(frame);Call("SetSpectatorPerspective",PlayableOwner.Player);Set("inspectionEntityId",10);Call("ApplyResponsiveHud",1600/scale);Call("UpdateHud");Call("UpdateSpectatorHud");yield return null;yield return null;
                Assert.AreEqual(count,Get<Dictionary<string,VisualElement>>("spectatorRowCache").Count);var rows=Get<VisualElement>("spectatorRows");Assert.LessOrEqual(rows.worldBound.xMax,root.worldBound.xMax);var firstPlayer=Get<Dictionary<string,VisualElement>>("spectatorRowCache")["Игрок 1"];Assert.AreEqual(8,firstPlayer.childCount);Assert.Less(rows.worldBound.yMax,500);
                Assert.Greater(firstPlayer.resolvedStyle.backgroundColor.a,0,"The player row supplies the background.");
                foreach(int column in new[]{4,5,6})
                {
                    Assert.Greater(firstPlayer[column].childCount,0);
                    foreach(var tile in firstPlayer[column].Children())
                        Assert.Zero(tile.resolvedStyle.backgroundColor.a,$"Icon background in column {column}");
                }
                Capture(texture,System.IO.Path.Combine(folder,"r7-"+count+"-players.png"));
                if(count==8)
                {
                    var scroll=Get<ScrollView>("spectatorTableScroll");
                    var table=Get<VisualElement>("spectatorTable");
                    var blue=rows.Q<Button>("spectator-team-total-1");
                    var purple=rows.Q<Button>("spectator-team-total-2");
                    Assert.AreEqual(ScrollerVisibility.Hidden,scroll.horizontalScrollerVisibility);
                    Assert.AreEqual(table.worldBound.yMax,scroll.worldBound.yMax,1f,"No empty strip under the expanded table");
                    float expandedHeight=scroll.worldBound.height;
                    Submit(blue);yield return null;yield return null;
                    Assert.AreEqual("▸ Team 1",((Label)blue[0]).text);
                    Assert.AreEqual("▾ Team 2",((Label)purple[0]).text);
                    Assert.AreEqual("+48/с",((Label)blue[1]).text);
                    Assert.AreEqual(DisplayStyle.None,firstPlayer.resolvedStyle.display);
                    Assert.AreEqual(DisplayStyle.Flex,Get<Dictionary<string,VisualElement>>("spectatorRowCache")["Игрок 2"].resolvedStyle.display);
                    Assert.AreEqual(expandedHeight-4*firstPlayer.style.height.value.value,scroll.worldBound.height,1f);
                    Assert.AreEqual(table.worldBound.yMax,scroll.worldBound.yMax,1f,"No empty strip under a collapsed team");
                    Capture(texture,System.IO.Path.Combine(folder,"r7-team-collapsed.png"));
                    Call("SetSpectatorPerspective",PlayableOwner.Enemy);Call("UpdateSpectatorHud");
                    Assert.AreEqual(DisplayStyle.None,firstPlayer.style.display.value);
                    Call("SetSpectatorTableMode",TableMode.Collapsed);
                    Call("SetSpectatorTableMode",TableMode.Players);
                    Assert.AreEqual(DisplayStyle.None,firstPlayer.style.display.value);
                    Submit(purple);Assert.AreEqual("▸ Team 2",((Label)purple[0]).text);
                    Submit(blue);Assert.AreEqual(DisplayStyle.Flex,firstPlayer.style.display.value);
                    Assert.AreEqual("▸ Team 2",((Label)purple[0]).text);
                    Submit(purple);Call("SetSpectatorPerspective",PlayableOwner.Player);Set("inspectionEntityId",10);Call("UpdateHud");Call("UpdateSpectatorHud");
                    Assert.AreEqual(PlayableOwner.Player,Get<PlayableOwner?>("spectatorPerspective"));
                    yield return null;yield return null;
                }
                var upgrade=firstPlayer[6][0];upgrade.Focus();yield return null;Assert.AreEqual(DisplayStyle.Flex,Get<Label>("spectatorTooltip").style.display.value);StringAssert.Contains("Улучшенное шасси",Get<Label>("spectatorTooltip").text);StringAssert.Contains("Скорость:",Get<Label>("spectatorTooltip").text);StringAssert.Contains(" → ",Get<Label>("spectatorTooltip").text);Capture(texture,System.IO.Path.Combine(folder,"r7-"+count+"-tooltip.png"));root.Focus();
                Set("inspectionEntityId",70);Call("UpdateHud");Call("UpdateSpectatorHud");yield return null;yield return null;Assert.AreEqual(3,root.Q("research-slots").Children().Count(e=>e.tooltip!="Свободный слот"));Capture(texture,System.IO.Path.Combine(folder,"r7-"+count+"-research.png"));
                Call("SetSpectatorTableMode",TableMode.Collapsed);yield return null;Capture(texture,System.IO.Path.Combine(folder,"r7-"+count+"-collapsed.png"));Call("SetSpectatorTableMode",TableMode.Players);Set("spectatorPerspective",null);
                if(count==8)
                {
                    Show(Fixture(count,allCompleted:true,sequence:2,crowded:true));
                    yield return null;yield return null;
                    Capture(texture,System.IO.Path.Combine(folder,"compact-columns.png"));
                    foreach(var (column,tile,file) in new[]{
                        (4,2,"units-overflow.png"),(5,3,"production-overflow.png"),(6,3,"upgrade-icon-tooltip.png")})
                    {
                        firstPlayer[column][tile].Focus();
                        yield return null;yield return null;
                        Assert.AreEqual(DisplayStyle.Flex,Get<Label>("spectatorTooltip").style.display.value);
                        Capture(texture,System.IO.Path.Combine(folder,file));
                    }
                    root.Focus();
                }

            }
        }
        finally{panel.targetTexture=null;camera.targetTexture=null;texture.Release();backdrop.Release();UnityEngine.Object.DestroyImmediate(texture);UnityEngine.Object.DestroyImmediate(backdrop);UnityEngine.Object.DestroyImmediate(camera.gameObject);Set("cameraView",null);foreach(var light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Where(x=>!priorLights.Contains(x.GetInstanceID())))UnityEngine.Object.DestroyImmediate(light.gameObject);}
    }
    [Test]
    public void MatchDiagnosticsHideTogetherWhenMenusOrStatisticsCoverTheField()
    {
        bool fpsEnabled = NativeDevicePreferences.ShowFps;
        bool tpsEnabled = NativeDevicePreferences.ShowTps;
        bool pingEnabled = NativeDevicePreferences.ShowPing;
        try
        {
            NativeDevicePreferences.ShowFps = NativeDevicePreferences.ShowTps = NativeDevicePreferences.ShowPing = true;
            var panel = Get<VisualElement>("panelRoot");
            var counters = new[] { panel.Q<Label>("device-fps"), panel.Q<Label>("device-tps"), panel.Q<Label>("device-ping") };
            void AssertDisplay(DisplayStyle expected)
            {
                foreach (var counter in counters)
                    Assert.AreEqual(expected, counter.style.display.value, counter.name);
            }

            AssertDisplay(DisplayStyle.None);
            Show(Fixture(2));
            counters[1].text = "30 TPS";
            counters[2].text = "42 PING";
            OrbitalTheme.LayoutDeviceDiagnostics(panel);
            AssertDisplay(DisplayStyle.Flex);

            foreach (string screen in new[] { "inLobby", "preparing", "menuPaused", "resultOverview" })
            {
                Set(screen, true);
                Call("RefreshDeviceDiagnostics");
                OrbitalTheme.LayoutDeviceDiagnostics(panel);
                AssertDisplay(DisplayStyle.None);

                Set(screen, false);
                Call("RefreshDeviceDiagnostics");
                AssertDisplay(DisplayStyle.Flex);
            }
        }
        finally
        {
            NativeDevicePreferences.ShowFps = fpsEnabled;
            NativeDevicePreferences.ShowTps = tpsEnabled;
            NativeDevicePreferences.ShowPing = pingEnabled;
        }
    }

    [UnityTest] public IEnumerator FpsPlacementInSpectatorOverviewAndPerspective()
    {
        bool saved=NativeDevicePreferences.ShowFps;NativeDevicePreferences.ShowFps=true;
        var root=Get<VisualElement>("root");var panel=host.GetComponent<UIDocument>().panelSettings;
        var texture=new RenderTexture(1280,800,24);texture.Create();panel.targetTexture=texture;
        var folder=Environment.GetEnvironmentVariable("SPACEWARS_FPS_EVIDENCE");
        try
        {
            root.style.backgroundColor=new Color(.055f,.08f,.1f);
            foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(800,620),new Vector2Int(640,620)})
            {
                panel.targetTexture=null;texture.Release();texture.width=size.x;texture.height=size.y;texture.Create();panel.targetTexture=texture;
                root.style.width=size.x;root.style.height=size.y;Set("spectatorMode",true);Show(Fixture(8));Call("ApplyResponsiveHud",(float)size.x);
                foreach(bool perspective in new[]{false,true})foreach(bool collapsed in new[]{false,true})
                {
                    Set("spectatorPerspective",perspective?(PlayableOwner?)PlayableOwner.Player:null);
                    Set("spectatorSequence",-1L);Call("UpdateHud");Call("UpdateSpectatorHud");
                    var table=root.Q("spectator-summary");var fold=table.Q<Button>("spectator-table-mode");
                    var expected=collapsed?TableMode.Collapsed:TableMode.Players;
                    for(int attempt=0;attempt<3&&Get<TableMode>("spectatorTableMode")!=expected;attempt++)Submit(fold);
                    yield return new WaitForSecondsRealtime(.6f);yield return null;
                    Assert.AreEqual(expected,Get<TableMode>("spectatorTableMode"));
                    var fps=root.panel.visualTree.Q<Label>("device-fps");Assert.NotNull(fps);
                    Assert.AreEqual(DisplayStyle.Flex,fps.resolvedStyle.display);StringAssert.EndsWith(" FPS",fps.text);
                    Assert.AreEqual(Color.white,fps.resolvedStyle.color);Assert.AreEqual(Color.black,fps.style.textShadow.value.color);
                    Assert.Greater(fps.style.textShadow.value.blurRadius,0);Assert.AreEqual(PickingMode.Ignore,fps.pickingMode);
                    Assert.AreEqual(table.worldBound.xMin+8,fps.worldBound.xMin,.5f,"FPS keeps its inner panel gutter when expanded or collapsed");
                    Assert.GreaterOrEqual(fps.worldBound.yMin,root.worldBound.yMin+8);
                    Assert.AreEqual(root.worldBound.xMin+8,table.worldBound.xMin,.5f,"Table keeps its outer gutter");
                    Assert.LessOrEqual(table.worldBound.xMax,root.worldBound.xMax-7.5f);
                    Assert.AreEqual(root.worldBound.yMin+8,table.worldBound.yMin,.5f,"FPS never pushes the table down");
                    var header=root.Q("match-header");if(perspective)
                    {

                        Assert.AreEqual(root.worldBound.yMin+8,header.worldBound.yMin,.5f);Assert.AreEqual(root.worldBound.xMax-8,header.worldBound.xMax,.5f);
                    }
                    var controls=table.Q("spectator-controls");var buttons=controls.Query<Button>().ToList();
                    var speedPositions=buttons.Select(button=>button.worldBound.position).ToArray();
                    foreach(var reading in new[]{"9 FPS","99 FPS","999 FPS","9999 FPS"})
                    {
                        fps.text=reading;OrbitalTheme.LayoutDeviceDiagnostics(root);yield return null;yield return null;
                        Assert.AreEqual(64,fps.resolvedStyle.width,.5f,"FPS owns a fixed-width column");
                        for(int i=0;i<buttons.Count;i++)Assert.AreEqual(speedPositions[i],buttons[i].worldBound.position,"Changing FPS digits must not move controls");
                    }
                    Assert.AreEqual(fps.worldBound.xMax+8,buttons[0].worldBound.xMin,1f);
                    Assert.AreEqual(buttons[0].worldBound.center.y,fps.worldBound.center.y,.5f,"FPS and speeds share one row");
                    Assert.AreEqual(controls.worldBound.xMax-controls.resolvedStyle.paddingRight,fold.worldBound.xMax,.5f);
                    Assert.AreEqual(controls.worldBound.yMin+8,buttons[0].worldBound.yMin,.5f);Assert.AreEqual(controls.worldBound.yMax-8,buttons[0].worldBound.yMax,.5f);
                    foreach(var button in buttons)
                    {
                        Assert.GreaterOrEqual(button.worldBound.xMin,table.worldBound.xMin+7.5f);Assert.LessOrEqual(button.worldBound.xMax,table.worldBound.xMax-7.5f);
                        Assert.AreEqual(buttons[0].worldBound.yMin,button.worldBound.yMin,.5f,"All speed/fold buttons share their vertical alignment");
                        Assert.False(fps.worldBound.Overlaps(button.worldBound));
                        if(perspective)Assert.False(header.worldBound.Overlaps(button.worldBound));
                        Assert.AreSame(button,root.panel.Pick(button.worldBound.center),"FPS must not intercept a spectator button");
                    }
                    Assert.AreEqual(collapsed?DisplayStyle.None:DisplayStyle.Flex,Get<VisualElement>("spectatorRows").resolvedStyle.display);
                    if(!string.IsNullOrEmpty(folder)){System.IO.Directory.CreateDirectory(folder);Capture(texture,System.IO.Path.Combine(folder,"spectator-"+(perspective?"perspective":"overview")+"-"+(collapsed?"collapsed":"expanded")+"-"+size.x+"x"+size.y+".png"));}
                }
                Set("spectatorMode",false);Call("UpdateSpectatorHud");yield return new WaitForSecondsRealtime(.6f);yield return null;
                var overlay=root.panel.visualTree.Q<Label>("device-fps");Assert.AreEqual(DisplayStyle.None,root.Q("spectator-summary").resolvedStyle.display);
                Assert.AreEqual(root.worldBound.xMin+8,overlay.worldBound.xMin,.5f);Assert.AreEqual(root.worldBound.yMin+8,overlay.worldBound.yMin,.5f);
                Assert.Zero(overlay.resolvedStyle.backgroundColor.a,"Without the table FPS remains a transparent field overlay");Assert.AreEqual(PickingMode.Ignore,overlay.pickingMode);
                if(!string.IsNullOrEmpty(folder))Capture(texture,System.IO.Path.Combine(folder,"fps-without-table-"+size.x+"x"+size.y+".png"));
            }
            Set("spectatorMode",true);Set("spectatorPerspective",null);Call("UpdateSpectatorHud");NativeDevicePreferences.ShowFps=false;
            yield return new WaitForSecondsRealtime(.6f);yield return null;
            Assert.AreEqual(DisplayStyle.None,root.panel.visualTree.Q("device-fps").resolvedStyle.display);
            Assert.AreEqual(root.worldBound.yMin+8,root.Q("spectator-summary").worldBound.yMin,.5f,"Disabling FPS releases the diagnostic row");
        }
        finally{NativeDevicePreferences.ShowFps=saved;panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);}
    }
    [Test] public void SettingsKeepFpsAndTpsIndependent()
    {
        bool savedFps=NativeDevicePreferences.ShowFps,savedTps=NativeDevicePreferences.ShowTps;
        NativeSettingsPage settings=null;
        try
        {
            NativeDevicePreferences.ShowFps=false;
            NativeDevicePreferences.ShowTps=false;
            settings=new NativeSettingsPage(Get<VisualElement>("root"),Get<NativeMenuNavigation>("menuNavigation"),
                ()=>{},new NativeLocalControlSettings());
            var fps=settings.Page.Q<Toggle>("settings-show-fps");
            var tps=settings.Page.Q<Toggle>("settings-show-tps");
            Assert.IsFalse(fps.value);Assert.IsFalse(tps.value);
            tps.value=true;
            Assert.IsTrue(NativeDevicePreferences.ShowTps);Assert.IsFalse(NativeDevicePreferences.ShowFps);
            fps.value=true;
            Assert.IsTrue(NativeDevicePreferences.ShowTps);Assert.IsTrue(NativeDevicePreferences.ShowFps);
            tps.value=false;
            Assert.IsFalse(NativeDevicePreferences.ShowTps);Assert.IsTrue(NativeDevicePreferences.ShowFps);
        }
        finally
        {
            settings?.Page.RemoveFromHierarchy();
            NativeDevicePreferences.ShowFps=savedFps;NativeDevicePreferences.ShowTps=savedTps;
        }
    }
    [UnityTest] public IEnumerator TickCounterTracksWallTimePauseAndTargetIndependently()
    {
        bool savedFps=NativeDevicePreferences.ShowFps,savedTps=NativeDevicePreferences.ShowTps;
        var overlayHost=new GameObject("tick counter fixture");
        var panel=ScriptableObject.CreateInstance<PanelSettings>();
        panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");
        var document=overlayHost.AddComponent<UIDocument>();
        document.panelSettings=panel;
        var overlay=document.rootVisualElement;
        PlayableSnapshot Frame(long generation,long tick,bool paused=false)
            =>new PlayableSnapshot(PlayableProfile.RequiredProfileId,1,generation,7,tick,tick,
                paused?RuntimeStatus.Paused:RuntimeStatus.Running,paused,PlayableMatchOutcome.Playing,0,null,
                Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),
                Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null);
        PlayableSnapshot snapshot=null;
        double target=30;
        OrbitalTheme.ConfigurePanel(panel,overlay,()=> (snapshot,target));
        var fps=overlay.Q<Label>("device-fps");
        var tps=overlay.Q<Label>("device-tps");
        IEnumerator Wait(Func<bool> ready)
        {
            double deadline=Time.realtimeSinceStartupAsDouble+6;
            while(!ready()&&Time.realtimeSinceStartupAsDouble<deadline)yield return null;
            Assert.True(ready(),$"counter did not reach expected state, actual {tps.text}");
        }
        try
        {
            NativeDevicePreferences.ShowFps=false;
            NativeDevicePreferences.ShowTps=true;
            Assert.AreEqual(DisplayStyle.None,tps.style.display.value,"No active match");
            snapshot=Frame(1,100);
            yield return Wait(()=>tps.text=="— TPS");
            snapshot=Frame(1,120);
            yield return Wait(()=>int.TryParse(tps.text.Replace(" TPS",""),out _));
            StringAssert.IsMatch(@"^\d+ TPS$",tps.text);
            int measured=int.Parse(tps.text.Split(' ')[0]);
            Assert.That(measured,Is.GreaterThan(0).And.LessThan(30));
            Assert.AreEqual(DisplayStyle.None,fps.style.display.value);
            Assert.AreEqual(8,tps.style.left.value.value);
            Assert.AreEqual(PickingMode.Ignore,tps.pickingMode);
            yield return Wait(()=>tps.text=="0 TPS");

            NativeDevicePreferences.ShowFps=true;
            yield return Wait(()=>fps.style.display.value==DisplayStyle.Flex);
            Assert.AreEqual(72,tps.style.left.value.value);
            Assert.AreEqual(DisplayStyle.Flex,tps.style.display.value);
            target=60;
            yield return Wait(()=>tps.text=="— TPS");
            snapshot=Frame(1,120,true);
            yield return Wait(()=>tps.text=="TPS: пауза");
            snapshot=Frame(2,0);
            yield return Wait(()=>tps.text=="— TPS");
            NativeDevicePreferences.ShowTps=false;
            yield return Wait(()=>tps.style.display.value==DisplayStyle.None);
            Assert.AreEqual(DisplayStyle.Flex,fps.style.display.value);
        }
        finally
        {
            NativeDevicePreferences.ShowFps=savedFps;
            NativeDevicePreferences.ShowTps=savedTps;
            UnityEngine.Object.DestroyImmediate(overlayHost);
            UnityEngine.Object.DestroyImmediate(panel);
        }
    }
    [UnityTest] public IEnumerator LiveSpectatorShowsBothCountersBesideSpeedControls()
    {
        bool savedFps=NativeDevicePreferences.ShowFps,savedTps=NativeDevicePreferences.ShowTps;
        var root=Get<VisualElement>("root");
        var panel=host.GetComponent<UIDocument>().panelSettings;
        var texture=new RenderTexture(1280,800,24);
        texture.Create();panel.targetTexture=texture;
        using var runtime=new PlayableRuntime(PlayableProfile.Default,91,7,autonomousOwnerAi:false,autonomousEnemyAi:false,spectator:true);
        try
        {
            NativeDevicePreferences.ShowFps=true;NativeDevicePreferences.ShowTps=true;
            Set("runtime",runtime);
            root.style.width=1280;root.style.height=800;root.style.backgroundColor=new Color(.055f,.08f,.1f);
            Show(Fixture(8));
            var fps=root.panel.visualTree.Q<Label>("device-fps");
            var tps=root.panel.visualTree.Q<Label>("device-tps");
            double deadline=Time.realtimeSinceStartupAsDouble+15;
            while((string.IsNullOrEmpty(tps.text)||tps.text.StartsWith("—"))&&Time.realtimeSinceStartupAsDouble<deadline)yield return null;
            StringAssert.IsMatch(@"^\d+ TPS$",tps.text);
            Assert.False(tps.text.StartsWith("—"),"Actual match counter must have sampled the tick stream");
            yield return null;yield return null;
            var controls=root.Q("spectator-controls");
            var speed=controls.Query<Button>().First();
            Assert.AreEqual(DisplayStyle.Flex,tps.resolvedStyle.display);
            Assert.AreEqual(fps.worldBound.xMax,tps.worldBound.xMin,.5f);
            Assert.AreEqual(tps.worldBound.xMax+8,speed.worldBound.xMin,.5f);
            Assert.AreEqual(speed.worldBound.center.y,tps.worldBound.center.y,.5f);
            var folder=Environment.GetEnvironmentVariable("SPACEWARS_TPS_EVIDENCE");
            if(!string.IsNullOrEmpty(folder))
            {
                System.IO.Directory.CreateDirectory(folder);
                Capture(texture,System.IO.Path.Combine(folder,"spectator-fps-tps.png"));
            }
            runtime.SetSpectatorSpeed(PlayableRuntime.LocalSpectatorId,4);
            deadline=Time.realtimeSinceStartupAsDouble+5;
            while(tps.text!="— TPS"&&Time.realtimeSinceStartupAsDouble<deadline)yield return null;
            Assert.AreEqual("— TPS",tps.text,"Changing speed starts a new measurement");
            Assert.LessOrEqual(tps.MeasureTextSize("120 TPS",0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined).x,tps.contentRect.width);
            root.style.width=640;
            Call("SetSpectatorPerspective",PlayableOwner.Player);Call("UpdateHud");Call("UpdateSpectatorHud");
            yield return null;yield return null;Call("UpdateSpectatorHud");yield return null;yield return null;
            var header=root.Q("match-header");
            Assert.False(tps.worldBound.Overlaps(fps.worldBound));
            foreach(var button in controls.Query<Button>().ToList())
            {
                Assert.False(tps.worldBound.Overlaps(button.worldBound));
                Assert.False(header.worldBound.Overlaps(button.worldBound));
            }
        }
        finally
        {
            Set("runtime",null);
            runtime.RequestStop();
            NativeDevicePreferences.ShowFps=savedFps;NativeDevicePreferences.ShowTps=savedTps;
            panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);
        }
    }
    static void Click(Button button)
    {
        var point = button.worldBound.center;
        Assert.True(button.panel.visualTree.worldBound.Contains(point), "The button must lie within the panel viewport.");
        Assert.AreSame(button, button.panel.Pick(point));
        var clicked = false;
        void OnClick() => clicked = true;
        button.clicked += OnClick;
        using (var move = PointerMoveEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = point }))
            button.panel.visualTree.SendEvent(move);
        using (var down = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = point }))
        {
            down.target = button;
            button.SendEvent(down);
        }
        Assert.True(button.HasPointerCapture(PointerId.mousePointerId), "The visible button must receive the press.");
        using var up = PointerUpEvent.GetPooled(new Event { type = EventType.MouseUp, button = 0, clickCount = 1, mousePosition = point });
        up.target = button;
        button.SendEvent(up);
        button.clicked -= OnClick;
        Assert.True(clicked, "Releasing the mouse over the button must dispatch a click.");
    }

    static void Submit(Button button)
    {
        button.Focus();
        using var submit=NavigationSubmitEvent.GetPooled();
        submit.target=button;
        button.SendEvent(submit);
    }
    static void Capture(RenderTexture texture,string path){var old=RenderTexture.active;RenderTexture.active=texture;var pixels=new Texture2D(texture.width,texture.height,TextureFormat.RGB24,false);pixels.ReadPixels(new Rect(0,0,texture.width,texture.height),0,0);pixels.Apply();RenderTexture.active=old;System.IO.File.WriteAllBytes(path,pixels.EncodeToPNG());UnityEngine.Object.DestroyImmediate(pixels);}
}
