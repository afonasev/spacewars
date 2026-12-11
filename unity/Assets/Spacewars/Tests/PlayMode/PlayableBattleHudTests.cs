using System;
using System.Linq;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Input;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

public sealed class PlayableBattleHudTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    GameObject host;PlayableBootstrap hud;
    T Get<T>(string name)=>(T)typeof(PlayableBootstrap).GetField(name,Flags).GetValue(hud);
    void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,Flags).SetValue(hud,value);
    void Call(string name,params object[] args)=>typeof(PlayableBootstrap).GetMethods(Flags).Single(m=>m.Name==name&&m.GetParameters().Length==args.Length).Invoke(hud,args);
    [SetUp] public void Setup(){host=new GameObject("battle HUD test");hud=host.AddComponent<PlayableBootstrap>();hud.enabled=false;Set("profile",PlayableProfile.Default);Call("CreateHud");}
    [TearDown] public void Cleanup(){Get<PlayableRuntime>("runtime")?.RequestStop();UnityEngine.Object.DestroyImmediate(host);}
    PlayableSnapshot Snapshot(PlayableEntitySnapshot[] units=null,PlayableBuildingSnapshot[] buildings=null,int credits=1000)=>new PlayableSnapshot(PlayableProfile.RequiredProfileId,1,1,7,1,1,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,credits,null,units??Array.Empty<PlayableEntitySnapshot>(),buildings??Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,population:new PlayablePopulationSnapshot(4,3,100),activeProfile:PlayableProfile.Default);
    [Test] public void ConstructionControlsRefreshWhenAnUnselectedPadReopens()
    {
        var profile=PlayableProfile.Default;
        var site=new TerritorySite(7,PlayableBuildingKind.Headquarters,default,profile);
        var owned=new TerritorySiteSnapshot(site,PlayableOwner.Player,PlayableOwner.Player,1,false,42,true);
        PlayableSnapshot View(int credits)=>new PlayableSnapshot(PlayableProfile.RequiredProfileId,1,1,7,1,1,
            RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,credits,null,
            Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),
            Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,sites:new[]{owned});
        Set("view",View(1000));
        Set("selectedSite",site.Id);
        Set("selectedSlot",site.Slots[0].Id);
        Call("UpdateSiteHud");
        var factory=Get<Button>("buildFactory");
        Assert.AreEqual(DisplayStyle.Flex,factory.style.display.value);
        Assert.True(factory.enabledSelf);

        Set("selectedSite",0);
        Set("selectedSlot",0);
        Set("view",View(0));
        Call("UpdateSiteHud");
        Assert.AreEqual(DisplayStyle.None,factory.style.display.value);
        Assert.False(factory.enabledSelf);

        Set("selectedSite",site.Id);
        Set("selectedSlot",site.Slots[0].Id);
        Call("UpdateSiteHud");
        Assert.AreEqual(DisplayStyle.Flex,factory.style.display.value);
        Assert.False(factory.enabledSelf);
        Assert.That(factory.tooltip,Does.Contain("Недостаточно кредитов"));
    }
    [Test] public void WorkshopConstructionCardShowsPortraitAndEveryMissingRequirement()
    {
        var profile=PlayableProfile.Default;
        var site=new TerritorySite(7,PlayableBuildingKind.Headquarters,default,profile);
        var owned=new TerritorySiteSnapshot(site,PlayableOwner.Player,PlayableOwner.Player,1,false,42,true);
        var headquarters=new PlayableBuildingSnapshot(42,PlayableOwner.Player,PlayableBuildingKind.Headquarters,default,500,1,0,0,default);
        var view=new PlayableSnapshot(profile.ProfileId,profile.Revision,1,7,1,1,RuntimeStatus.Running,false,
            PlayableMatchOutcome.Playing,399,null,Array.Empty<PlayableEntitySnapshot>(),new[]{headquarters},
            Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,sites:new[]{owned});
        var action=OfflinePadWorldActions.Build(view,profile,site.Id,site.Slots[0].Id)
            .Single(option=>option.ConstructionPreview==PlayableBuildingKind.ExperimentalWorkshop);
        Assert.IsNull(action.Command);
        Assert.That(action.Presentation.Note,Does.Contain("Нужен свой готовый улучшенный научный центр").And.Contain("Не хватает 1 кредита"));
        Assert.AreEqual("Экспериментальный цех",action.Presentation.Title);
        Assert.AreEqual("Производит редкие экспериментальные образцы высокотехнологичного вооружения.",action.Presentation.Description);
        Assert.NotNull(DockArtwork.TextureFor(action.Presentation.Artwork));
    }

    [TestCase(false,"Научный центр")]
    [TestCase(true,"Улучшенный научный центр")]
    public void ScientificCenterTooltipNamesTheActualBuilding(bool upgraded,string expected)
    {
        var science=new PlayableBuildingSnapshot(8,PlayableOwner.Player,PlayableBuildingKind.ScientificCenter,
            default,250,1,0,0,default,scientificCenterUpgraded:upgraded);
        Set("view",Snapshot(buildings:new[]{science}));
        Get<HashSet<int>>("selection").Add(science.Id);
        Call("UpdateHud");

        Assert.AreEqual(expected.ToUpperInvariant(),Get<Label>("selectionLabel").text);
        StringAssert.StartsWith(expected+"\n",Get<VisualElement>("dockIdentity").tooltip);
    }

    [UnityTest] public IEnumerator HoldFeedbackDoesNotPaintQuickTapsInEitherRing()
    {
        var root=Get<VisualElement>("root");var panel=host.GetComponent<UIDocument>().panelSettings;
        var factory=new PlayableBuildingSnapshot(7,PlayableOwner.Player,PlayableBuildingKind.Factory,default,250,1,0,0,default);
        Set("view",Snapshot(buildings:new[]{factory}));Get<HashSet<int>>("selection").Add(7);Call("UpdateHud");var actions=Get<OfflinePadAction[]>("battleActions");var action=actions.First(a=>a.Sector.Hold=="repeat"&&a.Sector.Enabled);
        var ring=Get<OrbitalBattleRing>("battleRing");ring.RemoveFromHierarchy();root.Clear();root.style.width=Screen.width;root.style.height=Screen.height;root.style.backgroundColor=OrbitalTheme.Background;root.Add(ring);
        ring.Resize(Mathf.Min(360,Screen.width*.4f));ring.style.left=20;ring.style.top=40;ring.style.display=DisplayStyle.Flex;ring.ConfigureInput(true);
        var classic=new OfflinePadRing();root.Add(classic);
        var profile=JsonUtility.FromJson<NativeLocalInputProfile>(Resources.Load<TextAsset>("NativeLocalInputProfile").text);profile.Validate();
        var gesture=new OfflinePadGestures();gesture.SetMode("buildingWheel");gesture.StepDetailed(0,0,true,true,profile,sector:action.Sector);gesture.StepDetailed(10,1,true,true,profile,sector:action.Sector);
        var texture=new RenderTexture(Screen.width,Screen.height,24);texture.Create();panel.targetTexture=texture;var pixels=new Texture2D(Screen.width,Screen.height,TextureFormat.RGBA32,false);Color32[] idle=null;int changed=0;
        var folder=Environment.GetEnvironmentVariable("SPACEWARS_HOLD_FEEDBACK_EVIDENCE");if(!string.IsNullOrEmpty(folder))System.IO.Directory.CreateDirectory(folder);
        try{
            foreach(string state in new[]{"idle","quick-tap","hold","before-quick-tap"}){
                double feedback=0;
                if(state=="quick-tap"){gesture.StepDetailed(10+profile.RadialHoldFeedbackDelayMs/2,1,true,true,profile,sector:action.Sector);feedback=gesture.Progress;Assert.Zero(feedback);}
                if(state=="hold"){gesture.StepDetailed(10+(profile.RadialHoldFeedbackDelayMs+profile.RadialHoldMs)/2,1,true,true,profile,sector:action.Sector);feedback=gesture.Progress;Assert.AreEqual(.5,feedback,.00001);}
                if(state=="before-quick-tap")feedback=(profile.RadialHoldFeedbackDelayMs/2)/profile.RadialHoldMs;
                // Ordinary HUDs set the ring every frame; do the same until retained
                // layout/artwork positions settle, instead of comparing first-layout pixels.
                for(int frame=0;frame<8;frame++){
                    ring.Set(actions,"Фабрика",action.Sector.Id,feedback,"factory");classic.Set(actions,action.Sector.Id,"buildingWheel",0,1,false,feedback,180);
                    ((VisualElement)typeof(OrbitalBattleRing).GetField("detailFrame",Flags).GetValue(ring)).style.display=DisplayStyle.None;
                    yield return null;
                }
                var previous=RenderTexture.active;RenderTexture.active=texture;pixels.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);pixels.Apply();RenderTexture.active=previous;var sample=pixels.GetPixels32();
                if(!string.IsNullOrEmpty(folder))System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,state+".png"),pixels.EncodeToPNG());
                if(state=="idle")idle=sample;if(state=="quick-tap")CollectionAssert.AreEqual(idle,sample,"Quick tap must paint exactly the same ring pixels as the unpressed highlighted state.");
                if(state=="hold"){changed=sample.Where((c,i)=>!c.Equals(idle[i])).Count();Assert.Greater(changed,100,"Real hold feedback must remain visibly painted.");}
            }
            if(!string.IsNullOrEmpty(folder))System.IO.File.WriteAllText(System.IO.Path.Combine(folder,"result.txt"),"delayMs="+profile.RadialHoldFeedbackDelayMs+" actionMs="+profile.RadialHoldMs+" quickPixelsEqual=true holdChangedPixels="+changed);
        }finally{panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);UnityEngine.Object.DestroyImmediate(pixels);}
    }
    [Test] public void RoutineStatusesStayQuietButErrorsAndDisconnectStayVisible()
    {
        foreach(var status in new[]{PlayableCommandStatus.Accepted,PlayableCommandStatus.Applied,PlayableCommandStatus.Cancelled})
            Assert.AreEqual("",typeof(PlayableBootstrap).GetMethod("Friendly",Flags).Invoke(hud,new object[]{status}));
        Set("view",Snapshot());Set("notice","");Call("UpdateHud");Assert.AreEqual(DisplayStyle.None,Get<Label>("noticeLabel").style.display.value);
        foreach(var text in new[]{"Недостаточно кредитов","Геймпад отключён. Подключите устройство и продолжите матч."})
        {Set("notice",text);Call("UpdateHud");Assert.AreEqual(text,Get<Label>("noticeLabel").text);Assert.AreEqual(DisplayStyle.Flex,Get<Label>("noticeLabel").style.display.value);}
    }
    [Test] public void PaintedMapRetainsTerrainAndVisibilityWithoutMutatingFog()
    {
        using var a=new PlayableFogMask(PlayableProfile.Default);using var b=new PlayableFogMask(PlayableProfile.Default);
        var vision=new PlayableVision(0,64,64,4,PlayableProfile.Default.FogEdgeFeather);vision.Refresh(new[]{new VisionSource(new NavPoint(-20,0),12)},Array.Empty<KnownBuilding>());a.Update(vision.Snapshot(),1);
        var other=new PlayableVision(1,64,64,4,PlayableProfile.Default.FogEdgeFeather);other.Refresh(new[]{new VisionSource(new NavPoint(20,0),12)},Array.Empty<KnownBuilding>());b.Update(other.Snapshot(),1);
        var beforeA=a.Texture.GetPixels32();var beforeB=b.Texture.GetPixels32();using var map=new PlayableMapTerrain(PlayableProfile.Default);
        Assert.True(map.UpdateUnion(new[]{a,b}));Assert.False(map.UpdateUnion(new[]{a,b}),"stable frame does not upload");
        var colors=map.Texture.GetPixels32();Assert.Greater(colors.Distinct().Count(),2);Assert.True(colors.Any(c=>c.r>30||c.g>30||c.b>30),"visible landscape contrast");
        CollectionAssert.AreEqual(beforeA,a.Texture.GetPixels32());CollectionAssert.AreEqual(beforeB,b.Texture.GetPixels32());
    }
    [Test] public void SharedMinimapReusesMarkersWhileFogAndNewPublicationsUpdate()
    {
        var profile=PlayableProfile.Default;
        using var world=new PlayableWorld(host.transform,profile);
        using var terrain=new PlayableMapTerrain(profile);
        var surface=new PlayableMapSurface(profile,terrain.Texture);
        Set("world",world);
        Set("sharedMapTerrain",terrain);
        Set("sharedLocalMap",surface);
        Set("sharedMapFrame",new VisualElement());
        Set("sharedMapClock",new Button());
        var seats=Get<List<PlayableBootstrap>>("localPresentations");
        seats.Add(hud);
        try
        {
            OfflinePresentationFrame Publish(double x)
            {
                var unit=new PlayableEntitySnapshot(41,PlayableOwner.Player,PlayableEntityKind.Tank,
                    new NavPoint(x,0),100,false,0,0,0);
                var view=Snapshot(new[]{unit});
                Set("view",view);
                return new OfflinePresentationFrame(
                    new Dictionary<string,PlayableSnapshot>{{view.OwnerId,view}},Array.Empty<OfflineReceipt>(),0);
            }
            var marksField=typeof(PlayableMapSurface).GetField("marks",Flags);
            var first=Publish(-6);
            Call("UpdateSharedLocalMap",first);
            var marks=(IReadOnlyList<PlayableMapMark>)marksField.GetValue(surface);
            Assert.AreEqual(new NavPoint(-6,0),marks.Single().Position);
            long uploads=terrain.Uploads;

            world.Fog.ShowPublic();
            Call("UpdateSharedLocalMap",first);
            Assert.AreSame(marks,marksField.GetValue(surface));
            Assert.AreEqual(uploads+1,terrain.Uploads);

            var next=Publish(7);
            Assert.AreEqual(first.Tick,next.Tick);
            Call("UpdateSharedLocalMap",next);
            var updated=(IReadOnlyList<PlayableMapMark>)marksField.GetValue(surface);
            Assert.AreNotSame(marks,updated);
            Assert.AreEqual(new NavPoint(7,0),updated.Single().Position);
        }
        finally
        {
            seats.Clear();
            Set("world",null);
            Set("sharedMapTerrain",null);
        }
    }
    [Test] public void ArmySummaryListsCerberusLastWithItsOwnCount()
    {
        Set("view",Snapshot(new[]{
            new PlayableEntitySnapshot(5,PlayableOwner.Player,PlayableEntityKind.Cerberus,default,100,false,0,0,0),
            new PlayableEntitySnapshot(6,PlayableOwner.Player,PlayableEntityKind.Igla,default,100,false,0,0,0),
            new PlayableEntitySnapshot(7,PlayableOwner.Player,PlayableEntityKind.Igla,default,100,false,0,0,0)}));
        Call("UpdateArmyCompositionCounts");
        var visible=Get<Label[]>("armyCounts").Where(label=>label.style.display.value==DisplayStyle.Flex).ToArray();
        CollectionAssert.AreEqual(new[]{"igla","cerberus"},visible.Select(label=>label.Q<OrbitalGlyph>().Kind));
        CollectionAssert.AreEqual(new[]{"2","1"},visible.Select(label=>label.text));
    }

    [Test] public void ArmyPopoverUsesWholeOwnLivingArmyAndFocus()
    {
        var units=new[]{new PlayableEntitySnapshot(1,PlayableOwner.Player,PlayableEntityKind.Explorer,default,100,false,0,0,0),new PlayableEntitySnapshot(2,PlayableOwner.Player,PlayableEntityKind.Tank,default,100,false,0,0,0),new PlayableEntitySnapshot(3,PlayableOwner.Enemy,PlayableEntityKind.Shkval,default,100,false,0,0,0)};
        Get<HashSet<int>>("selection").Add(1);Set("view",Snapshot(units));Call("UpdateHud");
        var button=Get<Button>("hudFocusButton");button.Focus();
        Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>("armyComposition").style.display.value);
        var counts=Get<Label[]>("armyCounts");Assert.AreEqual("1",counts[0].text);Assert.AreEqual("1",counts[1].text);Assert.AreEqual(DisplayStyle.None,counts[2].style.display.value);
        Assert.AreEqual("4 / 100",button.text);
        Assert.AreEqual(1,Get<PlayableEntitySnapshot[]>("selectionDockUnits").Single().Id);
        Assert.AreEqual(DisplayStyle.None,Get<VisualElement>("selectionRoster").style.display.value);
        Set("view",Snapshot(new[]{new PlayableEntitySnapshot(4,PlayableOwner.Player,PlayableEntityKind.Hawk,default,100,false,0,0,0)}));Call("UpdateHud");
        var visible=counts.Where(label=>label.style.display.value==DisplayStyle.Flex).ToArray();
        CollectionAssert.AreEqual(new[]{"hawk"},visible.Select(label=>label.Q<OrbitalGlyph>().Kind));
        CollectionAssert.AreEqual(new[]{"1"},visible.Select(label=>label.text));
        Set("view",Snapshot(Array.Empty<PlayableEntitySnapshot>()));Call("UpdateHud");Assert.True(counts.All(label=>label.style.display.value==DisplayStyle.None),"No army leaves no icon slots.");
        Get<VisualElement>("root").Focus();Assert.AreEqual(DisplayStyle.None,Get<VisualElement>("armyComposition").style.display.value);
    }
    [Test]
    public void ClearedPrecisionDockReopensWithNewSelection()
    {
        var units = new[]
        {
            new PlayableEntitySnapshot(1, PlayableOwner.Player, PlayableEntityKind.Explorer, default, 100, false, 0, 0, 0),
            new PlayableEntitySnapshot(2, PlayableOwner.Player, PlayableEntityKind.Tank, default, 100, false, 0, 0, 0),
        };
        var selection = Get<HashSet<int>>("selection");
        var roster = Get<VisualElement>("selectionRoster");
        var dock = Get<VisualElement>("armyRegion");
        selection.UnionWith(new[] { 1, 2 });
        Set("view", Snapshot(units));
        Call("UpdateHud");
        Assert.AreEqual(2, roster.childCount);
        selection.Clear();
        Call("UpdateHud");
        Call("UpdateHud");
        Assert.Zero(roster.childCount);
        Assert.AreEqual(DisplayStyle.None, dock.style.display.value);
        selection.Add(2);
        Call("UpdateHud");
        Assert.AreEqual(DisplayStyle.Flex, dock.style.display.value);
        Assert.AreEqual(2, Get<PlayableEntitySnapshot[]>("selectionDockUnits").Single().Id);
    }
    [Test] public void TacticalCompositionStaysVisibleWithoutHoverThenRestoresPopover()
    {
        Set("view",Snapshot(new[]{new PlayableEntitySnapshot(1,PlayableOwner.Player,PlayableEntityKind.Tank,default,100,false,0,0,0),new PlayableEntitySnapshot(2,PlayableOwner.Enemy,PlayableEntityKind.Explorer,default,100,false,0,0,0)}));
        var layerOrder=Get<VisualElement>("root").Children().ToArray();
        Call("ToggleMap");Call("ShowArmyComposition",false);Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>("armyComposition").style.display.value);
        var counts=Get<Label[]>("armyCounts");
        var visible=counts.Where(label=>label.style.display.value==DisplayStyle.Flex).ToArray();
        CollectionAssert.AreEqual(new[]{"tankHybrid"},visible.Select(label=>label.Q<OrbitalGlyph>().Kind));
        CollectionAssert.AreEqual(new[]{"1"},visible.Select(label=>label.text));
        Call("CloseMap");CollectionAssert.AreEqual(layerOrder,Get<VisualElement>("root").Children().ToArray(),"Closing restores the ordinary HUD/modal layer order.");Assert.AreEqual(DisplayStyle.None,Get<VisualElement>("armyComposition").style.display.value);Assert.AreEqual(DisplayStyle.None,counts[0].style.display.value);
        Get<Button>("hudFocusButton").Focus();Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>("armyComposition").style.display.value);Get<VisualElement>("root").Focus();Assert.AreEqual(DisplayStyle.None,Get<VisualElement>("armyComposition").style.display.value);
    }
    [TestCase(false)]
    [TestCase(true)]
    public void WorkshopOffersCruiserPurchaseAndRepeatAtTierThree(bool upgraded)
    {
        var workshop=new PlayableBuildingSnapshot(7,PlayableOwner.Player,PlayableBuildingKind.ExperimentalWorkshop,default,400,1,0,0,default);
        var science=new PlayableBuildingSnapshot(8,PlayableOwner.Player,PlayableBuildingKind.ScientificCenter,default,250,1,0,0,default,scientificCenterUpgraded:upgraded);
        Set("view",Snapshot(buildings:new[]{workshop,science}));
        Get<HashSet<int>>("selection").Add(workshop.Id);
        Call("UpdateHud");
        var action=Get<OfflinePadAction[]>("battleActions").Single(a=>a.ProductionUnit==PlayableEntityKind.Leviathan);
        Assert.AreEqual(upgraded, action.Command!=null);
        Assert.AreEqual(upgraded, action.HoldCommand!=null);
        if(!upgraded)StringAssert.Contains(PlayableUnitRules.WorkshopRequirement,action.Presentation.Note);
        if(upgraded)
        {
            Assert.AreEqual(PlayableCommandKind.QueueLeviathan,action.Command.Kind);
            Assert.AreEqual(PlayableEntityKind.Leviathan,action.HoldCommand.Unit);
        }
    }

    [Test] public void ReleasedUnitDescriptionsLabelEveryStatAndShowOneCost()
    {
        var defaults=PlayableProfile.Create(JsonUtility.FromJson<PlayableProfileData>(Resources.Load<TextAsset>("PlayableProfile").text));
        var profile=new NativeBalanceStore(defaults,authoring:false,startOnRelease:true).Active;
        foreach(var kind in Enum.GetValues(typeof(PlayableEntityKind)).Cast<PlayableEntityKind>())
        {
            bool prototype=kind==PlayableEntityKind.Breacher;
            var lines=PlayableMenuDescriptions.Unit(profile,kind).Split('\n').Skip(prototype?1:2).Where(line=>line.Length>0).ToArray();
            Assert.True(lines.All(line=>line.IndexOf(':')>0),kind+" has an unlabelled stat");
            Assert.AreEqual(prototype?0:1,lines.Count(line=>line.StartsWith("Стоимость:")),kind.ToString());
        }
    }
    [UnityTest] public IEnumerator ProductionCardsDistinguishPriceAndBuildingRequirements()
    {
        var defaults=PlayableProfile.Create(JsonUtility.FromJson<PlayableProfileData>(Resources.Load<TextAsset>("PlayableProfile").text));
        var store=new NativeBalanceStore(defaults,authoring:false,startOnRelease:true);
        Set("profile",store.Active);
        Assert.AreEqual(45,store.Active.CerberusDuration);
        Assert.AreEqual(45,store.Active.LeviathanDuration);
        Assert.AreEqual(400,store.Active.CerberusCreditCost);
        Assert.AreEqual(400,store.Active.LeviathanCost);
        Assert.AreEqual(10,store.Active.CerberusPopulation);
        Assert.AreEqual(10,store.Active.LeviathanSupply);
        Assert.AreEqual(500,store.Active.CerberusHealth);
        Assert.AreEqual(400,store.Active.LeviathanHealth);
        Assert.AreEqual(18,store.Active.CerberusDamage);
        Assert.AreEqual(20,store.Active.LeviathanDamage);
        var root=Get<VisualElement>("root");
        var panel=host.GetComponent<UIDocument>().panelSettings;
        const int width=1680,height=1080;
        var target=new RenderTexture(width,height,24);
        target.Create();panel.targetTexture=target;
        root.style.width=1280;root.style.height=860;root.style.backgroundColor=OrbitalTheme.Background;
        var folder=Environment.GetEnvironmentVariable("UNIT_CARD_EVIDENCE");
        try
        {
            foreach(var state in new[]{"available","credits","building","both","queue","cap"})
            {
                bool upgraded=state!="building" && state!="both";
                bool funded=state!="credits" && state!="both";
                bool canOrder=upgraded && funded && state!="queue" && state!="cap";
                var orders=Enumerable.Range(1,state=="queue"?6:state=="cap"?4:0).Select(id=>new PlayableProductionOrderSnapshot(id,PlayableEntityKind.Cerberus,400,10,45,45,false)).ToArray();
                var workshop=new PlayableBuildingSnapshot(7,PlayableOwner.Player,PlayableBuildingKind.ExperimentalWorkshop,default,400,1,orders.Length,0,default,orders:orders);
                var science=new PlayableBuildingSnapshot(8,PlayableOwner.Player,PlayableBuildingKind.ScientificCenter,default,250,1,0,0,default,scientificCenterUpgraded:upgraded);
                Set("view",Snapshot(buildings:new[]{workshop,science},credits:funded?1000:250));
                Get<HashSet<int>>("selection").Add(workshop.Id);
                for(int i=0;i<4;i++){Call("UpdateHud");yield return null;}
                var grid=root.Q("desktop-command-grid");
                var productionCells=grid.Query<Button>().ToList();
                Assert.AreEqual("desktop-7:cerberus",productionCells[0].name,state);
                Assert.AreEqual("desktop-7:leviathan",productionCells[1].name,state);
                var order=Get<OfflinePadAction[]>("battleActions").Single(a=>a.ProductionUnit==PlayableEntityKind.Leviathan);
                Assert.AreEqual(canOrder,order.Command!=null);
                Assert.AreEqual(upgraded,order.HoldCommand!=null);
                if(state=="cap")Assert.AreEqual("Лимит экспериментальной техники 4/4",order.Presentation.Note);
                var button=grid.Q<Button>("desktop-"+order.Sector.Id);
                var padlock=button.Q("desktop-command-lock");
                Assert.AreEqual(!upgraded,padlock.resolvedStyle.display==DisplayStyle.Flex);
                var expectedFill=(Color)(canOrder ? new Color32(23,57,72,255) : new Color32(51,59,64,255));
                Assert.AreEqual(expectedFill,OrbitalBattleRing.SectorFill(order));
                using(var leave=PointerLeaveEvent.GetPooled()){leave.target=button;button.SendEvent(leave);}
                for(int i=0;i<4;i++)yield return null;
                Capture(state+"-idle",grid.worldBound,grid.worldBound);
                using(var evt=PointerEnterEvent.GetPooled()){evt.target=button;button.SendEvent(evt);}
                for(int i=0;i<5;i++)yield return null;
                var card=root.Q("desktop-hover-card");
                Assert.That(card.Query<Label>("radial-stat-label").ToList().Select(l=>l.text),Does.Contain("Производство"));
                Assert.AreEqual(expectedFill,OrbitalBattleRing.SectorFill(order));
                Assert.NotNull(card.Q<Image>("mouse-select")?.image);
                if(upgraded)Assert.NotNull(card.Q<Image>("mouse-right")?.image);
                if(canOrder)Assert.NotNull(card.Q<Image>("mouse-left")?.image);
                Capture(state,grid.worldBound,card.worldBound);
            }
            void Capture(string filename,Rect rect,Rect detail)
            {
                if(string.IsNullOrEmpty(folder))return;
                System.IO.Directory.CreateDirectory(folder);
                float scale=100/(RuntimePanelUtils.ScreenToPanel(root.panel,new Vector2(100,0)).x-RuntimePanelUtils.ScreenToPanel(root.panel,Vector2.zero).x);
                int left=Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(rect.xMin,detail.xMin)*scale)-12);
                int top=Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(rect.yMin,detail.yMin)*scale)-12);
                int right=Mathf.Min(width,Mathf.CeilToInt(Mathf.Max(rect.xMax,detail.xMax)*scale)+12);
                int bottom=Mathf.Min(height,Mathf.CeilToInt(Mathf.Max(rect.yMax,detail.yMax)*scale)+12);
                var prev=RenderTexture.active;RenderTexture.active=target;
                var image=new Texture2D(right-left,bottom-top,TextureFormat.RGB24,false);
                try{image.ReadPixels(new Rect(left,height-bottom,image.width,image.height),0,0);image.Apply();System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,filename+".png"),image.EncodeToPNG());}
                finally{RenderTexture.active=prev;UnityEngine.Object.DestroyImmediate(image);}
            }
            Debug.Log("Unit card profile "+store.ActiveIdentity);
        }
        finally{panel.targetTexture=null;target.Release();UnityEngine.Object.DestroyImmediate(target);}
    }

    [TestCase(false)][TestCase(true)] public void RingKeepsRepeatWhenPurchaseUnavailableAndBlocksStaleAction(bool hangar)
    {
        Set("battleController",true);
        var lifecycle=new PlayableBuildingLifecycleSnapshot(false,0,false,false,0,0,null,null,1,300,false);
        var b=new PlayableBuildingSnapshot(7,PlayableOwner.Player,hangar?PlayableBuildingKind.Hangar:PlayableBuildingKind.Factory,default,250,1,0,0,default,lifecycle:lifecycle);
        Set("view",Snapshot(buildings:new[]{b},credits:0));Get<HashSet<int>>("selection").Add(7);Call("UpdateHud");
        var actions=Get<OfflinePadAction[]>("battleActions");var production=actions.First(a=>a.Sector.Hold=="repeat");Assert.IsNull(production.Command);Assert.NotNull(production.HoldCommand);
        var settings=JsonUtility.FromJson<NativeLocalInputProfile>(Resources.Load<TextAsset>("NativeLocalInputProfile").text);var gestures=new OfflinePadGestures();gestures.SetMode("buildingWheel");
        gestures.StepDetailed(0,0,true,true,settings,false,production.Sector);gestures.StepDetailed(1,1,true,true,settings,false,production.Sector);
        Assert.AreEqual("repeat",gestures.StepDetailed(settings.RadialHoldMs+2,1,true,true,settings,false,production.Sector).Single().Kind);
        Assert.IsEmpty(gestures.StepDetailed(settings.RadialHoldMs+3,0,true,true,settings,false,production.Sector),"Hold release must not emit a tap purchase.");
        gestures.StepDetailed(settings.RadialHoldMs+4,1,true,true,settings,false,null);Assert.IsEmpty(gestures.StepDetailed(settings.RadialHoldMs+5,0,true,true,settings,false,null),"Controller neutral does not execute a sector.");
        var ring=Get<OrbitalBattleRing>("battleRing");Assert.AreEqual(DisplayStyle.Flex,ring.style.display.value);
        int activated=0;ring.InvokeAction=(id,repeat)=>{Assert.AreEqual(production.Sector.Id,id);Assert.False(repeat);activated++;};var control=ring.Q<Button>("radial-"+production.Sector.Id);control.Focus();
        using(var submit=NavigationSubmitEvent.GetPooled()){submit.target=control;control.SendEvent(submit);}Assert.AreEqual(1,activated,"Focused radial button submits exactly one ordinary activation.");
        Set("runtime",new PlayableRuntime(PlayableProfile.Default,1,7));Set("generation",1L);Set("view",Snapshot(buildings:Array.Empty<PlayableBuildingSnapshot>()));Call("ExecuteBattleAction",production.Sector.Id,false,false);
        Assert.AreEqual(0,Get<long>("sequence"),"A vanished building cannot submit its old action.");
    }
    [UnityTest] public IEnumerator CircularActionsStayInsideCompactViewport()
    {
        Set("battleController",true);
        var root=Get<VisualElement>("root");root.style.width=800;root.style.height=620;
        var lifecycle=new PlayableBuildingLifecycleSnapshot(false,0,false,false,0,0,null,null,1,300,false);
        Set("view",Snapshot(buildings:new[]{new PlayableBuildingSnapshot(7,PlayableOwner.Player,PlayableBuildingKind.Factory,default,250,1,0,0,default,lifecycle:lifecycle)}));Get<HashSet<int>>("selection").Add(7);
        Call("UpdateHud");yield return null;yield return null;Call("UpdateHud");yield return null;
        foreach(var button in Get<OrbitalBattleRing>("battleRing").Query<Button>().ToList()){Assert.GreaterOrEqual(button.worldBound.xMin,0);Assert.LessOrEqual(button.worldBound.xMax,800);Assert.GreaterOrEqual(button.worldBound.yMin,0);Assert.LessOrEqual(button.worldBound.yMax,620);}
        Assert.LessOrEqual(Get<OrbitalBattleRing>("battleRing").worldBound.yMax,Get<VisualElement>("armyRegion").worldBound.yMin+1);
    }
    [Test] public void PaintedSectorsHaveExclusivePointerTargets()
    {
        const float size=280;
        for(int count=1;count<=7;count++)
        {
            for(int i=0;i<count;i++)
            {
                double angle=i*Math.PI*2/count;
                var point=new Vector2(size/2+(float)Math.Sin(angle)*size*.33f,size/2-(float)Math.Cos(angle)*size*.33f);
                Assert.True(OrbitalBattleRing.SectorContains(point,size,i,count));
                Assert.AreEqual(1,Enumerable.Range(0,count).Count(n=>OrbitalBattleRing.SectorContains(point,size,n,count)),"Painted target must pick one sector only.");
            }
            Assert.False(OrbitalBattleRing.SectorContains(new Vector2(size/2,size/2),size,0,count),"Centre blocks world input without activating a sector.");
            Assert.False(OrbitalBattleRing.SectorContains(Vector2.zero,size,0,count),"Square corners are outside the disc.");
        }
    }
    [UnityTest] public IEnumerator RoundedRingSeamsAreOpaqueAndKeepConstantPointerGaps()
    {
        var root=Get<VisualElement>("root");root.Clear();root.style.width=800;root.style.height=600;root.style.backgroundColor=Color.magenta;
        var panel=host.GetComponent<UIDocument>().panelSettings;panel.scale=1;var image=new RenderTexture(800,600,24);image.Create();panel.targetTexture=image;
        var ring=new OrbitalBattleRing();root.Add(ring);ring.Resize(280);ring.ConfigureInput(true,null,"groupWheel");ring.style.left=ring.style.top=20;
        ring.Set(Enumerable.Range(1,3).Select(i=>new OfflinePadAction(i.ToString(),"Группа "+i,true){Presentation=new RadialActionPresentation{Title="Группа "+i,Count=i}}).ToArray(),"Группы","1",contextGlyph:"army");ring.style.display=DisplayStyle.Flex;
        try
        {
            yield return null;yield return null;yield return null;
            var art=ring.Q("radial-centre-artwork");var label=ring.Q<Label>("radial-centre-label");Assert.AreEqual(ring.worldBound.center.x,art.worldBound.center.x,.5f);Assert.AreEqual(ring.worldBound.center.y,(art.worldBound.yMin+label.worldBound.yMax)/2,.5f);
            var previous=RenderTexture.active;RenderTexture.active=image;
            var first=new Texture2D(800,600,TextureFormat.RGBA32,false);
            var second=new Texture2D(800,600,TextureFormat.RGBA32,false);
            void AssertOpaque(int x,int y,string subject)=>
                Assert.AreEqual((Color32)first.GetPixel(x,y),(Color32)second.GetPixel(x,y),subject);
            try
            {
                first.ReadPixels(new Rect(0,0,800,600),0,0);first.Apply();
                root.style.backgroundColor=Color.green;
                RenderTexture.active=previous;
                yield return null;yield return null;yield return null;
                RenderTexture.active=image;
                second.ReadPixels(new Rect(0,0,800,600),0,0);second.Apply();
                Assert.AreNotEqual(first.GetPixel(7,7),second.GetPixel(7,7),"The two renders must have different backgrounds.");
                foreach(float radius in new[]{65f,95f,125f})
                {
                    // Boundary between the upper and right petals: bright backdrop must never leak.
                    float angle=-Mathf.PI/6;var point=new Vector2(140+Mathf.Cos(angle)*radius,140+Mathf.Sin(angle)*radius);
                    AssertOpaque(Mathf.RoundToInt(point.x+20),599-Mathf.RoundToInt(point.y+20),"seam at radius "+radius);
                    Assert.False(ring.Q<Button>("radial-1").ContainsPoint(point));Assert.False(ring.Q<Button>("radial-2").ContainsPoint(point));
                    var tangent=new Vector2(-Mathf.Sin(angle),Mathf.Cos(angle));Assert.True(ring.Q<Button>("radial-1").ContainsPoint(point-tangent*4));Assert.True(ring.Q<Button>("radial-2").ContainsPoint(point+tangent*4));
                }
                AssertOpaque(160,599-210,"inner-disc seam");
                string folder=Environment.GetEnvironmentVariable("ORDINARY_PAD_EVIDENCE");if(!string.IsNullOrEmpty(folder)){System.IO.Directory.CreateDirectory(folder);System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,"rounded-ring-seam-proof.png"),first.EncodeToPNG());}
            }
            finally
            {
                RenderTexture.active=previous;
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }
        finally{panel.targetTexture=null;image.Release();UnityEngine.Object.DestroyImmediate(image);}
    }
    [Test] public void ApprovedIconsKeepSemanticMappingsAndQueueStates()
    {
        var names=new[]{"tank","explorer","shkval","headquarters","outpost","mine","factory","refinery","science","rally","repair","sale","upgrade","chassis","assault","guidance","army"};
        foreach(var name in names)Assert.NotNull(OrbitalGlyph.TextureFor(name),name);
        Assert.AreEqual(17,names.Select(OrbitalGlyph.TextureFor).Distinct().Count());
        var credits=OrbitalGlyph.TextureFor("credits");
        Assert.NotNull(credits);
        Assert.AreSame(credits,OrbitalGlyph.TextureFor("income"));
        Assert.AreNotSame(credits,OrbitalGlyph.TextureFor("sale"));
        foreach(PlayableBuildingKind kind in Enum.GetValues(typeof(PlayableBuildingKind)))
        {
            var glyph=OrbitalPrecision.BuildingGlyph(kind);
            Assert.AreNotEqual("building",glyph,kind.ToString());
            Assert.AreEqual(glyph,OrbitalPrecision.Glyph("build:1:2:"+kind));
            var building=new PlayableBuildingSnapshot(7,PlayableOwner.Player,kind,default,250,1,0,0,default);
            Set("view",Snapshot(buildings:new[]{building}));Get<HashSet<int>>("selection").Add(7);Call("UpdateHud");
            Assert.AreEqual(glyph,Get<OrbitalGlyph>("contextIcon").Kind);
            var portrait=Get<VisualElement>("root").Q<Image>("building-dock-portrait");
            Assert.NotNull(portrait.image,kind+" must have its actual model portrait");
            Assert.AreSame(DockArtwork.TextureFor(glyph),portrait.image);
            Assert.That(Get<Label>("contextHealthText").text,Does.StartWith("250 / "));
            Assert.False(string.IsNullOrEmpty(Get<Label>("selectionLabel").text));
            var ring=Get<OrbitalBattleRing>("battleRing");
            ring.Set(Array.Empty<OfflinePadAction>(),"localized title",contextGlyph:glyph);
            Assert.AreSame(DockArtwork.TextureFor(glyph),ring.Q<RadialArtwork>("radial-centre-artwork").Q<Image>("model-portrait").image);
        }
        var actions=new[]{"rally","7:sale","7:repair","7:upgrade","7:tank","7:explorer","7:shkval","7:tank-chassis","7:explorer-assault-guns","7:shkval-guidance"};
        var expected=new[]{"rally","sale","repair","upgrade","tank","explorer","shkval","vepr-chassis","assault","guidance"};
        CollectionAssert.AreEqual(expected,actions.Select(OrbitalPrecision.Glyph).ToArray());
        Assert.AreEqual("assault",OrbitalPrecision.ResearchGlyph(PlayableResearchKind.ExplorerAssaultGuns));
        var card=new Button();OrbitalPrecision.QueueCard(card,"assault",.4,true,true);var icon=card.Q<OrbitalGlyph>();
        Assert.AreEqual("assault",icon.Kind);Assert.AreEqual(.4,icon.Progress);Assert.AreEqual(DisplayStyle.Flex,card.Q<Label>("repeat-badge").style.display.value);
        OrbitalPrecision.QueueCard(card,"guidance",-1,true);Assert.AreSame(icon,card.Q<OrbitalGlyph>());Assert.AreEqual(-1,icon.Progress);Assert.AreEqual(DisplayStyle.None,card.Q<Label>("repeat-badge").style.display.value);
        OrbitalPrecision.QueueCard(card,"science",-1,false);Assert.AreEqual(DisplayStyle.None,icon.style.display.value);
        icon.Set("sale",OrbitalTheme.Cyan);Assert.AreEqual(OrbitalTheme.Cyan,icon.Tint);Assert.AreEqual(ScaleMode.ScaleToFit,icon.Q<Image>().scaleMode);Assert.AreEqual("glyph-progress",icon.Children().Last().name);
        icon.Set("repair",OrbitalTheme.Muted);Assert.Less(icon.Q<Image>().tintColor.r,1);Assert.AreEqual(PickingMode.Ignore,icon.pickingMode);Assert.AreEqual(PickingMode.Ignore,icon.Q<Image>().pickingMode);
    }
    [UnityTest] public IEnumerator RadialHoldFillRendersIndependentlyOfProductionAndClearsOnCancel()
    {
        var root=Get<VisualElement>("root");root.Clear();root.style.width=1600;root.style.height=760;root.style.backgroundColor=OrbitalTheme.Background;
        var panel=host.GetComponent<UIDocument>().panelSettings;panel.scale=1;
        var texture=new RenderTexture(1600,760,24);texture.Create();panel.targetTexture=texture;
        OfflinePadAction[] Actions(bool repeat=false)=>new[]{
            new OfflinePadAction("7:explorer","Исслед.",true){Price=100},
            new OfflinePadAction("7:tank","Вепрь",true,hold:"repeat"){Price=150,Progress=.4,Repeat=repeat,Command=new OfflinePadActionCommand()},
            new OfflinePadAction("7:shkval","Шквал",true){Price=200},
            new OfflinePadAction("7:repair","Ремонт",true),new OfflinePadAction("7:sale","Продать",true,hold:"sell"){Price=300},
            new OfflinePadAction("rally","Сбор",true)};
        var titles=new[]{"Обычный выбор","Удержание 25%","Удержание 75%","Автозаказ включён","Продажа 60%","Добавить в группу 60%","Отмена удержания","Выключение повтора 60%"};
        for(int i=0;i<8;i++)
        {
            int left=20+i%4*315,top=50+i/4*365;
            var label=new Label(titles[i]);label.style.position=Position.Absolute;label.style.left=left;label.style.top=top;label.style.color=OrbitalTheme.Ink;label.style.fontSize=16;root.Add(label);
            var ring=new OrbitalBattleRing();ring.Resize(280);ring.style.left=left;ring.style.top=top+28;ring.style.display=DisplayStyle.Flex;root.Add(ring);
            var actions=i==5?Enumerable.Range(1,6).Select(n=>new OfflinePadAction(n.ToString(),n.ToString(),true)).ToArray():Actions(i==3||i==7);
            string selected=i==4||i==7?"7:sale":i==5?"2":"7:tank";
            double hold=i==1?.25:i==2?.75:i==4||i==5?.6:0;
            if(i==6)ring.Set(actions,"Фабрика",selected,.8);
            var repeatCancel=i==7?new OfflinePadBuildingX
            {
                RepeatSector="7:tank",
                Hold=new OfflinePadActionCommand{Kind=PlayableCommandKind.StopRepeatProduction},
                Hint="Удерживать X — выключить ∞"
            }:null;
            ring.ConfigureInput(i==7);
            ring.Set(actions,i==5?"Группы":"Фабрика",selected,hold,i==5?"army":"factory",repeatCancel,i==7?.6:0);
            if(i==7)ring.PositionDetail(false,355,760,top+28);
        }
        try
        {
            yield return null;yield return null;yield return null;
            var previous=RenderTexture.active;RenderTexture.active=texture;
            var pixels=new Texture2D(1600,760,TextureFormat.RGBA32,false);
            try
            {
                pixels.ReadPixels(new Rect(0,0,1600,760),0,0);pixels.Apply();
                Color Sample(int index,float radius)
                {
                    // Sample off the text/icon at the lower edge of the tank sector.
                    float angle=-.15f;
                    int x=Mathf.RoundToInt(20+index%4*315+140+Mathf.Cos(angle)*radius);
                    int y=Mathf.RoundToInt(50+index/4*365+28+140+Mathf.Sin(angle)*radius);
                    return pixels.GetPixel(x,759-y);
                }
                Assert.Greater(Sample(2,100).r,Sample(1,100).r+.08f,"Hold fill must grow outward even while production already has progress.");
                Assert.Less(Mathf.Abs(Sample(0,100).r-Sample(6,100).r),.02f,"Cancellation clears the old fill on the same petal.");
                Assert.Greater(Sample(3,100).r,Sample(0,100).r+.08f,"Auto-order retains amber without a hold.");
                Assert.Greater(Sample(7,70).r,Sample(7,100).r+.08f,"Reverse fill stays on the inner part of the repeat petal.");
                Assert.Less(Sample(7,100).r,Sample(3,100).r-.08f,"The repeat petal drains even when another petal is selected.");
                var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/radial-hold"));System.IO.Directory.CreateDirectory(folder);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,"native-hold-states.png"),pixels.EncodeToPNG());
            }
            finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(pixels);}
            root.Clear();
            var localRing=new OfflinePadRing();root.Add(localRing);
            localRing.Set(Actions(true),"7:sale","buildingWheel",0,1,false,0,200,
                new OfflinePadBuildingX{RepeatSector="7:tank",Hint="Удерживать X — выключить ∞"},.6);localRing.style.left=0;
            yield return null;yield return null;yield return null;
            previous=RenderTexture.active;RenderTexture.active=texture;pixels=new Texture2D(1600,760,TextureFormat.RGBA32,false);
            try
            {
                pixels.ReadPixels(new Rect(0,0,1600,760),0,0);pixels.Apply();
                var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/radial-hold"));
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,"native-local-ring.png"),pixels.EncodeToPNG());
            }
            finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(pixels);}
        }
        finally{panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);}
    }
    [UnityTest] public IEnumerator ApprovedIconsRenderAtHudSizes()
    {
        var root=Get<VisualElement>("root");root.Clear();root.style.width=1200;root.style.height=1130;root.style.backgroundColor=OrbitalTheme.Background;
        var panel=host.GetComponent<UIDocument>().panelSettings;
        var texture=new RenderTexture(1200,1130,24);texture.Create();panel.targetTexture=texture;
        var names=new[]{"tank","explorer","shkval","headquarters","outpost","mine","factory","refinery","science","rally","repair","sale","upgrade","chassis","assault","guidance","army"};
        var title=new Label("APPROVED PNG  /  UNITY GLYPH  /  40 px  /  28 px  /  MUTED + PROGRESS");title.style.color=OrbitalTheme.Ink;title.style.fontSize=20;title.style.marginLeft=20;title.style.marginTop=10;root.Add(title);
        for(int i=0;i<names.Length;i++)
        {
            string name=names[i];var row=new VisualElement();row.style.position=Position.Absolute;row.style.left=20+(i%2)*590;row.style.top=55+(i/2)*118;row.style.width=570;row.style.height=110;row.style.backgroundColor=OrbitalTheme.Panel;root.Add(row);
            var label=new Label(name);label.style.color=OrbitalTheme.Ink;label.style.fontSize=15;row.Add(label);
            var approved=new Image{image=OrbitalGlyph.TextureFor(name),scaleMode=ScaleMode.ScaleToFit,pickingMode=PickingMode.Ignore};approved.style.position=Position.Absolute;approved.style.left=8;approved.style.top=23;approved.style.width=100;approved.style.height=80;row.Add(approved);
            foreach(var layout in new[]{new Vector3(140,100,80),new Vector3(290,40,32),new Vector3(370,28,23),new Vector3(445,40,32)})
            {
                var glyph=new OrbitalGlyph(name);glyph.style.position=Position.Absolute;glyph.style.left=layout.x;glyph.style.top=23+(80-layout.z)/2;glyph.style.width=layout.y;glyph.style.height=layout.z;
                if(layout.x==445)glyph.Set(name,OrbitalTheme.Muted,.4);row.Add(glyph);
            }
        }
        yield return null;yield return null;yield return null;
        var previous=RenderTexture.active;RenderTexture.active=texture;var pixels=new Texture2D(1200,1130,TextureFormat.RGBA32,false);pixels.ReadPixels(new Rect(0,0,1200,1130),0,0);pixels.Apply();RenderTexture.active=previous;
        var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/precision-hud"));System.IO.Directory.CreateDirectory(folder);System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,"approved-vs-unity.png"),pixels.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(pixels);panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);
    }
    [UnityTest] public IEnumerator StartingCameraAndZoomKeepUnitsClose()
    {
        var profile=PlayableProfile.Create(JsonUtility.FromJson<PlayableProfileData>(Resources.Load<TextAsset>("PlayableProfile").text),
            new ThreeCrossingsMap(JsonUtility.FromJson<ThreeCrossingsProfileData>(Resources.Load<TextAsset>("ThreeCrossingsProfile").text)));
        Assert.AreEqual(PlayableProfile.Default.CameraOrthoSize,profile.CameraOrthoSize);
        Assert.AreEqual(PlayableProfile.Default.CameraHeight,profile.CameraHeight);
        Assert.AreEqual(PlayableProfile.Default.CameraOffsetX,profile.CameraOffsetX);
        Assert.AreEqual(PlayableProfile.Default.CameraOffsetZ,profile.CameraOffsetZ);
        Assert.AreEqual(PlayableProfile.Default.CameraMinZoom,profile.CameraMinZoom);
        Assert.AreEqual(PlayableProfile.Default.CameraMaxZoom,profile.CameraMaxZoom);
        Set("profile",profile);
        var priorLights=UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Select(x=>x.GetInstanceID()).ToArray();
        Call("CreateWorld");var camera=Get<Camera>("cameraView");var start=profile.Headquarters(PlayableOwner.Player);
        var origin=new Vector3((float)start.X,0,(float)start.Z);var initialPosition=camera.transform.position;var initialRotation=camera.transform.rotation;
        Assert.True(camera.orthographic);Assert.That(camera.orthographicSize,Is.EqualTo(9.6).Within(.001));
        Assert.AreEqual(origin+new Vector3(0,26,-37),initialPosition);
        Assert.That(camera.transform.eulerAngles.x,Is.EqualTo(Mathf.Atan(26f/37f)*Mathf.Rad2Deg).Within(.01));
        Assert.That(camera.transform.eulerAngles.y,Is.EqualTo(0).Within(.01));
        var world=Get<PlayableWorld>("world");world.Building(7,"Headquarters",true).Root.position=world.Point(start);
        var buildings=new List<PlayableBuildingSnapshot>{new PlayableBuildingSnapshot(7,PlayableOwner.Player,PlayableBuildingKind.Headquarters,start,250,1,0,0,default,heading:.7)};
        int buildingId=20;
        Vector3 Front(PlayableBuildingKind kind)=>kind==PlayableBuildingKind.Mine
            ?Quaternion.Euler(0,ArmoredMineProfile.Load().facingYawDegrees,0)*Vector3.back:Vector3.back;
        foreach(var kind in new[]{"Factory","Refinery","ScientificCenter","Outpost","Mine"})
        {
            var building=world.Building(buildingId,kind,true);building.Root.position=world.Point(new NavPoint(start.X+(buildingId-22)*5,start.Z+8));buildingId++;
            buildings.Add(new PlayableBuildingSnapshot(buildingId-1,PlayableOwner.Player,(PlayableBuildingKind)Enum.Parse(typeof(PlayableBuildingKind),kind),new NavPoint(start.X+(buildingId-23)*5,start.Z+8),250,1,0,0,default,heading:1.3));
            Assert.That(Vector3.Dot(building.Hull.forward,Front(buildings.Last().Kind)),Is.GreaterThan(.999));
        }
        var tank=world.Tank(10,true,PlayableEntityKind.Tank);tank.Root.position=world.Point(new NavPoint(start.X-4,start.Z+4));
        world.Tank(11,true,PlayableEntityKind.Explorer).Root.position=world.Point(new NavPoint(start.X+4,start.Z+4));
        var vision=new PlayableVision(0,profile.ArenaHalfExtent,profile.ArenaHalfExtent,4,profile.FogEdgeFeather);
        vision.Refresh(new[]{new VisionSource(start,22)},Array.Empty<KnownBuilding>());world.Fog.Update(vision.Snapshot(),1);
        var units=new[]{new PlayableEntitySnapshot(10,PlayableOwner.Player,PlayableEntityKind.Tank,new NavPoint(start.X-4,start.Z+4),100,false,0,0,0),new PlayableEntitySnapshot(11,PlayableOwner.Player,PlayableEntityKind.Explorer,new NavPoint(start.X+4,start.Z+4),70,false,0,0,0)};
        Set("view",new PlayableSnapshot(profile.ProfileId,profile.Revision,1,7,1,1,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,1000,null,units,buildings.ToArray(),Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,vision:vision.Snapshot()));
        Call("Render");
        foreach(var building in buildings)Assert.That(Vector3.Dot(world.Actors[building.Id].Hull.forward,Front(building.Kind)),Is.GreaterThan(.999),"Snapshot domain headings must not turn fronts away from the camera.");
        var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/isometric-camera"));System.IO.Directory.CreateDirectory(folder);
        var texture=new RenderTexture(1280,800,24);texture.Create();camera.targetTexture=texture;
        // Use the actual startup camera and Zoom path; the former default is only a scale reference.
        yield return null;
        Call("Pan",Vector2.right);var displacement=camera.transform.position-initialPosition;
        Assert.Greater(displacement.magnitude,0);Assert.That(Vector3.Dot(displacement.normalized,camera.transform.right),Is.GreaterThan(.999));
        camera.transform.position=initialPosition;Call("Pan",Vector2.up);displacement=camera.transform.position-initialPosition;
        Assert.Greater(displacement.magnitude,0);Assert.That(Vector3.Dot(displacement.normalized,Vector3.ProjectOnPlane(camera.transform.forward,Vector3.up).normalized),Is.GreaterThan(.999));
        camera.transform.position=initialPosition;
        float referenceWidth=0,startWidth=0;
        try
        {
            foreach(var state in new[]{"before","start","near","far"})
            {
                camera.transform.position=initialPosition;
                camera.transform.rotation=initialRotation;
                camera.orthographicSize=state=="before"?11.52f:(float)profile.CameraOrthoSize;
                if(state=="near")Call("Zoom",100000f);
                if(state=="far")Call("Zoom",-100000f);
                if(state=="near")Assert.That(camera.orthographicSize,Is.EqualTo(profile.CameraMinZoom).Within(.001));
                if(state=="far")Assert.That(camera.orthographicSize,Is.EqualTo(profile.CameraMaxZoom).Within(.001));
                yield return null;yield return null;
                var point=tank.Root.position;float width=(camera.WorldToScreenPoint(point+camera.transform.right)-camera.WorldToScreenPoint(point)).magnitude;
                if(state=="before")referenceWidth=width;
                if(state=="start"){startWidth=width;Assert.That(width/referenceWidth,Is.EqualTo(1.2).Within(.01));}
                if(state=="near")Assert.Greater(width,startWidth*2);
                if(state=="far")Assert.That(width/startWidth,Is.EqualTo(profile.CameraOrthoSize/profile.CameraMaxZoom).Within(.01));
                var previous=RenderTexture.active;RenderTexture.active=texture;var pixels=new Texture2D(1280,800,TextureFormat.RGBA32,false);
                pixels.ReadPixels(new Rect(0,0,1280,800),0,0);pixels.Apply();RenderTexture.active=previous;
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,state+".png"),pixels.EncodeToPNG());UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
        finally
        {
            camera.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);Set("cameraView",null);UnityEngine.Object.DestroyImmediate(camera.gameObject);
            foreach(var light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Where(x=>!priorLights.Contains(x.GetInstanceID())))UnityEngine.Object.DestroyImmediate(light.gameObject);
        }
    }
    [Test]
    public void RepairQuoteRefreshesFromTheOwnerSnapshot()
    {
        var root=Get<VisualElement>("root");
        Get<HashSet<int>>("selection").Add(7);
        void Show(int health,double quote,bool repairing=false,string blocked=null,bool waiting=false)
        {
            var life=new PlayableBuildingLifecycleSnapshot(false,0,repairing,waiting,0,10,null,blocked,1,100,false,quote,1);
            var building=new PlayableBuildingSnapshot(7,PlayableOwner.Player,PlayableBuildingKind.Factory,default,health,1,0,0,default,lifecycle:life);
            Set("view",Snapshot(buildings:new[]{building}));
            Call("UpdateHud");
        }
        Show(127,73.75);
        var button=root.Q<Button>("desktop-7:repair");
        using(var hover=PointerEnterEvent.GetPooled()){hover.target=button;button.SendEvent(hover);}
        var price=button.Q<Label>(className:"desktop-command-price");
        var card=root.Q("desktop-hover-card");
        var detail=card.Q<Label>("radial-price");
        Assert.AreEqual(73.75.ToString("0.##"),price.text);
        Assert.AreEqual(price.text,detail.text);
        Show(151,59.25,blocked:"Здание в бою");
        Assert.AreEqual(59.25.ToString("0.##"),price.text);
        Assert.AreEqual(price.text,detail.text);
        Assert.That(card.Q<Label>("radial-note").text,Does.Contain("в бою"));
        Show(184,20.5,repairing:true,waiting:true);
        Assert.IsEmpty(price.text);
        Assert.That(card.Query<Label>().ToList().Select(l=>l.text),Does.Contain("Осталось оплатить"));
        Assert.That(card.Query<Label>().ToList().Select(l=>l.text),Does.Contain(20.5.ToString("0.##")+" кр."));
        Show(250,0,blocked:"Здание не повреждено");
        Assert.IsEmpty(price.text);
        Assert.IsEmpty(detail.text);

        Set("battleController",true);
        Show(127,73.75);
        var wheelPrice=root.Q<Button>("radial-7:repair").Q<Label>("radial-sector-count");
        Assert.AreEqual(73.75.ToString("0.##"),wheelPrice.text);
        var freeRepair=OfflinePadWorldActions.Building(Get<PlayableSnapshot>("view"),Get<PlayableProfile>("profile"),7,freeEconomy:true)
            .Single(a=>a.Sector.Id=="7:repair");
        Assert.IsNull(freeRepair.Price);
    }

    [UnityTest]
    public IEnumerator DesktopConsoleKeepsTwelveSlotsAndSwitchesWithTheLocalDevice()
    {
        var root=Get<VisualElement>("root");
        var panel=host.GetComponent<UIDocument>().panelSettings;
        var target=new RenderTexture(1280,800,24);
        target.Create();
        panel.targetTexture=target;
        panel.scaleMode=PanelScaleMode.ConstantPixelSize;
        panel.scale=1;
        root.style.width=1280;
        root.style.height=800;
        root.style.backgroundColor=OrbitalTheme.Background;
        var release=new NativeBalanceStore(PlayableProfile.Default,authoring:false,startOnRelease:true);
        Set("profile",release.Active);
        TestContext.WriteLine("Desktop console profile "+release.ActiveIdentity);
        var selected=Get<HashSet<int>>("selection");
        var folder=Environment.GetEnvironmentVariable("DESKTOP_CONSOLE_EVIDENCE");
        var ring=Get<OrbitalBattleRing>("battleRing");
        var units=new[]{new PlayableEntitySnapshot(1,PlayableOwner.Player,PlayableEntityKind.Tank,default,100,false,0,0,0),
            new PlayableEntitySnapshot(2,PlayableOwner.Player,PlayableEntityKind.Explorer,default,70,false,0,0,0)};
        try
        {
            foreach(var kind in new PlayableBuildingKind?[]{null,PlayableBuildingKind.Factory,PlayableBuildingKind.Hangar,PlayableBuildingKind.Refinery,PlayableBuildingKind.ScientificCenter})
            {
                var unit=kind==PlayableBuildingKind.Hangar?PlayableEntityKind.Hawk:PlayableEntityKind.Tank;
                var orders=Enumerable.Range(1,6).Select(i=>new PlayableProductionOrderSnapshot(i,unit,100,2,20,i==1?12:20,i==1)).ToArray();
                var research=new[]{new PlayableResearchOrderSnapshot(1,PlayableResearchKind.TankChassis,7,300,12,30,true,false)};
                bool producer=kind==PlayableBuildingKind.Hangar||kind==PlayableBuildingKind.Factory;
                double quote=kind.HasValue?TerritoryRules.Cost(release.Active,kind.Value)*release.Active.BuildingRepairCostRatio*
                    (1-150.0/TerritoryRules.Health(release.Active,kind.Value)):0;
                var upkeep=new PlayableBuildingLifecycleSnapshot(false,0,false,false,0,0,null,null,1,225,false,quote,release.Active.Revision);
                var buildings=kind.HasValue?new[]{new PlayableBuildingSnapshot(7,PlayableOwner.Player,kind.Value,default,150,1,producer?6:0,.4,default,
                    orders:producer?orders:null,lifecycle:upkeep,research:kind==PlayableBuildingKind.ScientificCenter?research:null)}:Array.Empty<PlayableBuildingSnapshot>();
                var view=new PlayableSnapshot(release.Active.ProfileId,release.Active.Revision,1,7,1,100,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,
                    1500,null,units,buildings,Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,activeProfile:release.Active,
                    researchAvailability:Enum.GetValues(typeof(PlayableResearchKind)).Cast<PlayableResearchKind>()
                        .Select(k=>new PlayableResearchAvailabilitySnapshot(k,PlayableResearchRules.Cost(release.Active,k),true)).ToArray());
                Set("view",view);
                selected.Clear();
                if(kind.HasValue)selected.Add(7);else selected.UnionWith(new[]{1,2});
                for(int frame=0;frame<4;frame++){Call("UpdateHud");yield return null;}
                var grid=root.Q("desktop-command-grid");
                var dock=Get<VisualElement>("armyRegion");
                Assert.NotNull(grid,kind.ToString());
                Assert.AreEqual(DisplayStyle.None,ring.style.display.value);
                Assert.AreEqual(3,grid.childCount);
                Assert.True(grid.Children().All(row=>row.childCount==4));
                var buttons=grid.Query<Button>().ToList();
                Assert.That(buttons.All(button=>dock.worldBound.Contains(button.worldBound.center)));
                Assert.Greater(dock.worldBound.xMin-root.Q("tactical-minimap-frame").worldBound.xMax,100);
                if(kind.HasValue)
                {
                    var actions=Get<OfflinePadAction[]>("battleActions");
                    CollectionAssert.AreEquivalent(actions.Select(a=>"desktop-"+a.Sector.Id),buttons.Where(b=>b.name!="desktop-empty").Select(b=>b.name));
                    if(kind==PlayableBuildingKind.ScientificCenter)Assert.Greater(actions.Count(a=>a.Presentation?.IsResearch==true),2);
                    if(producer)Assert.LessOrEqual(root.Q<Button>("production-slot-5").worldBound.xMax,grid.worldBound.xMin);
                }
                else Assert.AreEqual(5,buttons.Count(b=>b.name.StartsWith("desktop-order:")));
                if(!string.IsNullOrEmpty(folder))
                {
                    System.IO.Directory.CreateDirectory(folder);
                    var rect=dock.worldBound;
                    int x=Mathf.Max(0,Mathf.FloorToInt(rect.xMin)-4),top=Mathf.Max(0,Mathf.FloorToInt(rect.yMin)-4);
                    var image=new Texture2D(Mathf.Min(target.width-x,Mathf.CeilToInt(rect.width)+8),Mathf.Min(target.height-top,Mathf.CeilToInt(rect.height)+8),TextureFormat.RGB24,false);
                    var previous=RenderTexture.active;
                    try{RenderTexture.active=target;image.ReadPixels(new Rect(x,target.height-top-image.height,image.width,image.height),0,0);image.Apply();
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,(kind?.ToString()??"Units")+".png"),image.EncodeToPNG());}
                    finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(image);}
                }
            }
            using(var enter=PointerEnterEvent.GetPooled())
            {
                var cell=root.Q("desktop-command-grid").Query<Button>().ToList().First(b=>b.name!="desktop-empty");
                enter.target=cell;cell.SendEvent(enter);
            }
            Assert.AreEqual(DisplayStyle.Flex,root.Q("desktop-hover-card").style.display.value);
            Set("battleController",true);Call("UpdateHud");yield return null;
            Assert.AreEqual(DisplayStyle.None,root.Q("desktop-hover-card").style.display.value);
            Assert.IsNull(root.Q("desktop-command-grid"));
            Assert.AreEqual(DisplayStyle.Flex,ring.style.display.value);
            Set("battleController",false);Call("UpdateHud");yield return null;
            Assert.AreEqual(DisplayStyle.Flex,root.Q("desktop-command-grid").style.display.value);
        }
        finally{panel.targetTexture=null;target.Release();UnityEngine.Object.DestroyImmediate(target);}
    }

    [UnityTest] public IEnumerator SoftDockKeepsSixFullOrdersInsideNarrowLocalViewport()
    {
        Set("battleController",true);
        var root=Get<VisualElement>("root");var panel=host.GetComponent<UIDocument>().panelSettings;
        root.style.width=400;root.style.height=400;root.style.backgroundColor=new Color(.055f,.08f,.10f);
        Set("localHumanCount",4);Set("localViewportIndex",0);Set("notice","");
        // Local coordinator supplies the shared map outside this seat's HUD.
        root.Q("tactical-minimap-frame").style.display=DisplayStyle.None;
        var orders=Enumerable.Range(0,6).Select(i=>new PlayableProductionOrderSnapshot(i+1,(PlayableEntityKind)(i%3),150,3,20,i==0?12:20,i==0)).ToArray();
        var building=new PlayableBuildingSnapshot(7,PlayableOwner.Player,PlayableBuildingKind.Factory,default,125,1,6,.4,default,orders:orders);
        Set("view",Snapshot(buildings:new[]{building}));Get<HashSet<int>>("selection").Add(7);Set("battleDismissed",true);
        var texture=new RenderTexture(400,400,24);texture.Create();panel.targetTexture=texture;
        try
        {
            Call("ApplyResponsiveHud",400f);Call("UpdateHud");yield return null;yield return null;Call("UpdateHud");yield return null;yield return null;
            var context=Get<VisualElement>("armyRegion");Assert.GreaterOrEqual(context.worldBound.xMin,0);Assert.LessOrEqual(context.worldBound.xMax,400);Assert.LessOrEqual(context.worldBound.yMax,400);
            Assert.AreEqual("125 / 250",Get<Label>("contextHealthText").text);
            Assert.LessOrEqual(Get<OrbitalBattleRing>("battleRing").worldBound.yMax,context.worldBound.yMin+1,"Wrapped queue and radial actions must remain separate in a short local viewport.");
            foreach(var button in root.Q("production-slots").Children().OfType<Button>())
            {Assert.GreaterOrEqual(button.worldBound.xMin,context.worldBound.xMin);Assert.LessOrEqual(button.worldBound.xMax,context.worldBound.xMax);Assert.LessOrEqual(button.worldBound.yMax,context.worldBound.yMax);Assert.True(button.enabledSelf);
                if(button.name!="production-slot-0"){Assert.That(button.worldBound.width,Is.EqualTo(button.worldBound.height).Within(.1f));Assert.AreEqual(DisplayStyle.None,button.Q<Label>("order-status").style.display.value);Assert.That(button.Q<VisualElement>("order-artwork").worldBound.width,Is.EqualTo(RadialCardProfile.Load().dockOrderHeight).Within(.1f));}}
            Assert.Greater(root.Q<Button>("production-slot-5").worldBound.yMin,root.Q<Button>("production-slot-0").worldBound.yMin,"Full narrow queues wrap readable circles instead of squeezing them.");
            var previous=RenderTexture.active;RenderTexture.active=texture;var pixels=new Texture2D(400,400,TextureFormat.RGBA32,false);pixels.ReadPixels(new Rect(0,0,400,400),0,0);pixels.Apply();RenderTexture.active=previous;
            var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/precision-hud"));System.IO.Directory.CreateDirectory(folder);System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,"full-queue-local400.png"),pixels.EncodeToPNG());UnityEngine.Object.DestroyImmediate(pixels);
        }
        finally{panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);}
    }

    [UnityTest] public IEnumerator HangarUsesFactoryQueueCardsAndPreservesLaunchProgress()
    {
        var root=Get<VisualElement>("root");var panel=host.GetComponent<UIDocument>().panelSettings;
        root.style.width=1200;root.style.height=700;root.style.backgroundColor=OrbitalTheme.Background;
        var texture=new RenderTexture(1200,700,24);texture.Create();panel.targetTexture=texture;
        Set("notice","");Set("battleDismissed",true);Get<PlayableMapSurface>("compactMap").SetPublic(Array.Empty<PlayableMapMark>(),64);
        var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/hawk-queue"));System.IO.Directory.CreateDirectory(folder);
        try
        {
            foreach(int phase in new[]{-1,0,2})
            {
                bool hangar=phase>=0;var kind=hangar?PlayableEntityKind.Hawk:PlayableEntityKind.Tank;
                var orders=Enumerable.Range(1,3).Select(i=>new PlayableProductionOrderSnapshot(i,kind,225,3,20,i==1?12:20,i==1)).ToArray();
                var b=new PlayableBuildingSnapshot(7,PlayableOwner.Player,hangar?PlayableBuildingKind.Hangar:PlayableBuildingKind.Factory,default,250,1,3,.4,default,orders:orders,repeat:true,repeatKind:kind,launchPhase:Math.Max(0,phase),launchTime:.3);
                Set("view",Snapshot(buildings:new[]{b}));Get<HashSet<int>>("selection").Clear();Get<HashSet<int>>("selection").Add(7);Call("UpdateHud");
                for(int frame=0;frame<8;frame++)yield return null;
                Assert.AreEqual(phase==2?DisplayStyle.Flex:DisplayStyle.None,Get<ProgressBar>("progress").style.display.value);
                Assert.AreEqual(6,root.Q("production-slots").childCount);
                Assert.True(root.Q<Button>("production-slot-0").enabledSelf);Assert.True(root.Q<Button>("production-slot-1").enabledSelf);
                Assert.AreEqual(hangar?"hawk":"tankHybrid",root.Q<Button>("production-slot-0").Q<OrbitalGlyph>().Kind);
                Assert.AreSame(DockArtwork.TextureFor((hangar?"hawk":"tankHybrid")+"-outline"),root.Q<Button>("production-slot-0").Q<Image>("portrait-outline").image);
                Assert.NotNull(root.Q<Button>("production-slot-0").Q<Image>("order-portrait").image);
                Assert.AreEqual(DisplayStyle.Flex,root.Q<Button>("production-slot-1").Q<Image>("order-portrait").style.display.value);
                if(phase==2)Assert.AreEqual("Подъём платформы",Get<ProgressBar>("progress").title);
                var previous=RenderTexture.active;RenderTexture.active=texture;var pixels=new Texture2D(1200,700,TextureFormat.RGBA32,false);pixels.ReadPixels(new Rect(0,0,1200,700),0,0);pixels.Apply();RenderTexture.active=previous;
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,phase<0?"factory-queue.png":phase==0?"hangar-queue.png":"hangar-launch.png"),pixels.EncodeToPNG());UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
        finally{panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);}
    }
    [UnityTest] public IEnumerator PrecisionPanelsRenderPopulatedQueuesAtBothViewports()
    {
        Set("battleController",true);
        var root=Get<VisualElement>("root");var panel=host.GetComponent<UIDocument>().panelSettings;
        Set("notice","");Get<Button>("mapClock").text="03:42";Get<PlayableMapSurface>("compactMap").SetPublic(Array.Empty<PlayableMapMark>(),64);
        var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../../.local/precision-hud"));System.IO.Directory.CreateDirectory(folder);
        root.style.backgroundColor=new Color(.055f,.08f,.10f);
        // Real runtime world artwork is rendered by an Editor camera, never a Player build.
        var priorLights=UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Select(x=>x.GetInstanceID()).ToArray();
        Call("CreateWorld");var camera=Get<Camera>("cameraView");camera.orthographicSize=18;camera.transform.position=new Vector3(0,28,-22);camera.transform.LookAt(Vector3.zero);
        var world=Get<PlayableWorld>("world");var vision=new PlayableVision(0,64,64,4,PlayableProfile.Default.FogEdgeFeather);vision.Refresh(new[]{new VisionSource(default,22)},Array.Empty<KnownBuilding>());world.Fog.Update(vision.Snapshot(),1);Get<PlayableMapTerrain>("mapTerrain").ShowPublicTerrain();Get<PlayableMapSurface>("compactMap").SetPublic(new[]{new PlayableMapMark(7,default,PlayableBuildingKind.Factory,MapMarkState.Ready,PlayableOwner.Player),new PlayableMapMark(10,new NavPoint(-4,1),default,MapMarkState.Unit,PlayableOwner.Player)},64);world.Building(7,"Factory",true).Root.position=Vector3.zero;
        world.Tank(10,true,PlayableEntityKind.Tank).Root.position=new Vector3(-4,0,1);world.Tank(11,true,PlayableEntityKind.Explorer).Root.position=new Vector3(4,0,2);
        var scene=new VisualElement{pickingMode=PickingMode.Ignore};scene.style.position=Position.Absolute;scene.style.left=0;scene.style.right=0;scene.style.top=0;scene.style.bottom=0;root.Insert(0,scene);
        var lifecycle=new PlayableBuildingLifecycleSnapshot(false,0,false,false,0,0,null,null,1,225,false);
        var units=new[]{new PlayableEntitySnapshot(10,PlayableOwner.Player,PlayableEntityKind.Tank,default,100,false,0,0,0),new PlayableEntitySnapshot(11,PlayableOwner.Player,PlayableEntityKind.Explorer,default,PlayableUnitRules.Health(PlayableProfile.Default,PlayableEntityKind.Explorer),false,0,0,0)};
        try
        {
            foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(800,620)})
            {
                var texture=new RenderTexture(size.x,size.y,24);var backdrop=new RenderTexture(size.x,size.y,24);texture.Create();backdrop.Create();camera.targetTexture=backdrop;panel.targetTexture=texture;scene.style.backgroundImage=new StyleBackground(Background.FromRenderTexture(backdrop));root.style.width=size.x;root.style.height=size.y;
                Set("cameraView",null); // Stable screen-centre menu anchor for this UI fixture.
                foreach(bool science in new[]{false,true})
                {
                    var orders=new[]{new PlayableProductionOrderSnapshot(1,PlayableEntityKind.Tank,150,3,20,12,true),new PlayableProductionOrderSnapshot(2,PlayableEntityKind.Shkval,200,4,20,20,false),new PlayableProductionOrderSnapshot(3,PlayableEntityKind.Explorer,100,2,15,15,false)};
                    var research=new[]{new PlayableResearchOrderSnapshot(1,PlayableResearchKind.TankChassis,7,300,12,30,true,false),new PlayableResearchOrderSnapshot(2,PlayableResearchKind.ExplorerAssaultGuns,7,0,0,30,false,false),new PlayableResearchOrderSnapshot(3,PlayableResearchKind.ShkvalGuidance,7,0,0,30,false,false)};
                    var building=new PlayableBuildingSnapshot(7,PlayableOwner.Player,science?PlayableBuildingKind.ScientificCenter:PlayableBuildingKind.Factory,default,250,1,science?0:3,.4,default,orders:science?null:orders,repeat:!science,lifecycle:lifecycle,research:science?research:null);
                    Set("view",Snapshot(units,new[]{building},9286));Get<HashSet<int>>("selection").Clear();Get<HashSet<int>>("selection").Add(7);Set("battleDismissed",false);
                    Call("ApplyResponsiveHud",(float)size.x);Call("UpdateHud");yield return null;yield return null;Call("UpdateHud");
                    Get<Button>("hudFocusButton").Focus();yield return null;yield return null;
                    var ring=Get<OrbitalBattleRing>("battleRing");var context=Get<VisualElement>("armyRegion");
                    var header=Get<VisualElement>("top");Assert.That(header.worldBound.width,Is.InRange(120f,230f));Assert.LessOrEqual(header.worldBound.height,32);Assert.LessOrEqual(Get<Button>("hudFocusButton").worldBound.xMax,header.worldBound.xMax);Assert.That(Get<Button>("hudFocusButton").worldBound.width,Is.InRange(50f,95f));
                    Assert.That(Get<Label>("creditsLabel").worldBound.center.y,Is.EqualTo(Get<Button>("hudFocusButton").worldBound.center.y).Within(1));
                    Assert.That(root.Q("credits-icon").worldBound.center.y,Is.EqualTo(root.Q("army-icon").worldBound.center.y).Within(1));
                    Assert.LessOrEqual(ring.worldBound.width,science?212:282);Assert.LessOrEqual(ring.worldBound.yMax,context.worldBound.yMin+1);
                    Assert.GreaterOrEqual(context.worldBound.xMin,root.Q("tactical-minimap-frame").worldBound.xMax);
                    Assert.LessOrEqual(context.worldBound.xMax,size.x);Assert.LessOrEqual(context.worldBound.yMax,size.y);
                    var activeCard=root.Q<Button>(science?"research-slot-0":"production-slot-0");
                    var portrait=activeCard.Q<VisualElement>("order-artwork").worldBound;
                    Assert.That(portrait.height,Is.EqualTo(RadialCardProfile.Load().dockOrderHeight).Within(.1f));
                    Assert.That(root.Q<VisualElement>("building-dock-artwork").worldBound.width,
                        Is.EqualTo(RadialCardProfile.Load().dockPortraitSize).Within(.1f));
                    Assert.True(context.worldBound.Contains(Get<Label>("contextHealthText").worldBound.center));
                    var slots=root.Q(science?"research-slots":"production-slots");
                    Assert.LessOrEqual(slots.worldBound.xMax,context.worldBound.xMax);
                    Assert.GreaterOrEqual(slots.worldBound.xMin,context.worldBound.xMin);
                    var queueHeading=root.Q<Label>("building-dock-queue-count");
                    if(science)Assert.That(queueHeading.text,Does.Contain("3"));
                    else{Assert.AreEqual("",queueHeading.text);Assert.AreEqual(DisplayStyle.None,queueHeading.style.display.value,"Production has no caption or reserved heading row.");}
                    var railBounds=activeCard.Q("order-progress-rail").worldBound;
                    Assert.GreaterOrEqual(railBounds.yMin,portrait.yMax);
                    Assert.LessOrEqual(railBounds.yMax,activeCard.worldBound.yMax-1);
                    Assert.GreaterOrEqual(railBounds.xMin,activeCard.worldBound.xMin+1);
                    Assert.LessOrEqual(railBounds.xMax,activeCard.worldBound.xMax-1);
                    if(!science)
                    {
                        var repeat=activeCard.Q<Label>("repeat-badge");
                        Assert.AreEqual(DisplayStyle.Flex,repeat.style.display.value);
                        Assert.That(repeat.worldBound.center.x,Is.EqualTo(portrait.center.x).Within(1));
                        Assert.That(repeat.worldBound.center.y,Is.EqualTo(portrait.center.y).Within(1));
                    }
                    var old=RenderTexture.active;RenderTexture.active=texture;var pixels=new Texture2D(size.x,size.y,TextureFormat.RGBA32,false);pixels.ReadPixels(new Rect(0,0,size.x,size.y),0,0);pixels.Apply();RenderTexture.active=old;
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,(science?"research-":"production-")+size.x+".png"),pixels.EncodeToPNG());UnityEngine.Object.DestroyImmediate(pixels);
                }
                Set("view",Snapshot(units));Get<HashSet<int>>("selection").Clear();Get<HashSet<int>>("selection").Add(11);Get<VisualElement>("root").Focus();Call("UpdateHud");yield return null;yield return null;
                Assert.AreEqual("Исследователь",Get<Label>("selectionLabel").text);Assert.Less(Get<Label>("contextStats").resolvedStyle.fontSize,Get<Label>("selectionLabel").resolvedStyle.fontSize);
                foreach(bool pause in new[]{false,true})
                {
                    Set("paused",pause);Call("UpdateHud");yield return null;yield return null;
                    if(pause)CollectionAssert.AreEqual(new[]{"Продолжить","Начать заново","Настройки","Завершить матч"},Get<VisualElement>("modalCard").Query<Button>().ToList().Where(b=>b.style.display.value!=DisplayStyle.None).Select(b=>b.text).ToArray());
                    var previous=RenderTexture.active;RenderTexture.active=texture;var pixels=new Texture2D(size.x,size.y,TextureFormat.RGBA32,false);pixels.ReadPixels(new Rect(0,0,size.x,size.y),0,0);pixels.Apply();RenderTexture.active=previous;
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,(pause?"pause-":"unit-")+size.x+".png"),pixels.EncodeToPNG());UnityEngine.Object.DestroyImmediate(pixels);
                }
                Set("paused",false);Call("UpdateHud");
                scene.style.backgroundImage=StyleKeyword.None;panel.targetTexture=null;camera.targetTexture=null;texture.Release();backdrop.Release();UnityEngine.Object.DestroyImmediate(texture);UnityEngine.Object.DestroyImmediate(backdrop);
            }
        }
        finally
        {
            Set("cameraView",null);UnityEngine.Object.DestroyImmediate(camera.gameObject);
            foreach(var light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Where(x=>!priorLights.Contains(x.GetInstanceID())))UnityEngine.Object.DestroyImmediate(light.gameObject);
            panel.targetTexture=null;
        }
    }

}
