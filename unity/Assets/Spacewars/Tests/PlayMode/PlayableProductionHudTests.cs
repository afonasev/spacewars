using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

public sealed class PlayableProductionHudTests
{
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    private GameObject host;
    private PlayableBootstrap hud;
    private VisualElement root;
    private void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,Flags).SetValue(hud,value);
    private object Get(string name)=>typeof(PlayableBootstrap).GetField(name,Flags).GetValue(hud);
    private void Call(string name,params object[] args)=>typeof(PlayableBootstrap).GetMethod(name,Flags).Invoke(hud,args);
    [SetUp] public void Setup()
    {
        host=new GameObject("production HUD test");hud=host.AddComponent<PlayableBootstrap>();hud.enabled=false;
        root=new VisualElement();Set("root",root);Set("profile",PlayableProfile.Default);
        Set("hawkButton",new Button());Set("skatButton",new Button());Set("shkvalButton",new Button());Set("explorerButton",new Button());Set("tankButton",new Button());Set("queueLabel",new Label());Set("selectionLabel",new Label());Set("progress",new ProgressBar());
        Set("iglaButton",new Button());Set("leviathanButton",new Button());Set("cerberusButton",new Button());
        Call("CreateProductionHud",root);
    }
    [TearDown] public void Cleanup()=>UnityEngine.Object.DestroyImmediate(host);
    private void Show(long[] ids,bool paused=false,PlayableEntityKind kind=PlayableEntityKind.Tank,bool hangar=false,int phase=0,bool repeat=false,bool science=true,bool disabled=false)
    {
        var orders=ids.Select((id,i)=>new PlayableProductionOrderSnapshot(id,kind,150,3,15,i==0?7.5:15,i==0)).ToArray();
        var factory=new PlayableBuildingSnapshot(5,PlayableOwner.Player,hangar?PlayableBuildingKind.Hangar:PlayableBuildingKind.Factory,default,250,1,ids.Length,0.5,default,orders:orders,launchPhase:phase,repeat:repeat,repeatKind:kind,systemFailureRemaining:disabled?20:0);
        var view=new PlayableSnapshot(PlayableProfile.RequiredProfileId,1,1,7,1,1,RuntimeStatus.Running,paused,PlayableMatchOutcome.Playing,900,null,Array.Empty<PlayableEntitySnapshot>(),science?new[]{factory,new PlayableBuildingSnapshot(6,PlayableOwner.Player,PlayableBuildingKind.ScientificCenter,default,250,1,0,0,default)}:new[]{factory},Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,population:new PlayablePopulationSnapshot(9,ids.Length>0?3:0,100));
        Set("view",view);Set("paused",paused);((Label)Get("selectionLabel")).text="ФАБРИКА";Call("UpdateProductionHud",factory);
    }
    [Test] public void DisabledFactoryQueueRetainsProgressAndHasNoActions()
    {
        Show(new long[]{20,21},disabled:true);var slots=root.Query<Button>().ToList();
        Assert.AreEqual("50%\n8с",slots[0].text);Assert.AreEqual("Ждёт",slots[1].text);Assert.True(slots.All(s=>!s.enabledSelf));
        Assert.False(((Button)Get("tankButton")).enabledSelf);Assert.IsEmpty(OfflinePadWorldActions.Building((PlayableSnapshot)Get("view"),PlayableProfile.Default,5));
        Assert.That(slots[0].tooltip,Does.Not.Contain("отменить"));
    }
    [Test] public void HiddenQueueClearsOrdersAndReopensWithCurrentFactoryData()
    {
        Show(new long[]{20,21});
        var slot=root.Query<Button>().First();
        var label=(Label)Get("selectionLabel");
        Assert.That(slot.tooltip,Does.Contain("№20"));
        Assert.That(slot.tooltip,Does.StartWith("Вепрь\nОсновной танк корпоративных армий в войнах за ресурсы."));
        Assert.That(slot.tooltip,Does.Contain("Вепрь · отменить заказ"));
        Assert.That(((Button)Get("tankButton")).text,Does.StartWith("Вепрь ·"));
        Assert.That(((Button)Get("tankButton")).tooltip,Does.StartWith("Вепрь\nОсновной танк корпоративных армий в войнах за ресурсы."));
        Assert.That(((ProgressBar)Get("progress")).title,Does.StartWith("Вепрь ·"));
        Call("UpdateProductionHud",new object[]{null});
        Assert.AreEqual(0,Get("productionFactory"));
        Assert.False(slot.enabledSelf);
        Assert.AreEqual(DisplayStyle.None,slot.parent.style.display.value);
        Assert.AreEqual("Свободный слот",slot.tooltip);

        label.text="АРМИЯ";
        Call("UpdateProductionHud",new object[]{null});
        Assert.That(label.text,Does.Contain("9 (+3) / 100"));
        Assert.False(slot.enabledSelf);

        Show(new long[]{22});
        Assert.AreSame(slot,root.Query<Button>().First());
        Assert.True(slot.enabledSelf);
        Assert.AreEqual(DisplayStyle.Flex,slot.parent.style.display.value);
        Assert.That(slot.tooltip,Does.Contain("№22"));
    }
    [Test] public void HangarShowsHawkIconAndActualReleasePhase()
    {
        Show(new long[]{20,21},kind:PlayableEntityKind.Hawk,hangar:true,phase:2);var slot=root.Query<Button>().First();Assert.AreEqual("hawk",slot.Q<OrbitalGlyph>().Kind);Assert.AreEqual("Подъём платформы",((ProgressBar)Get("progress")).title);Assert.That(((Label)Get("queueLabel")).text,Does.Not.Contain("места в армии"));Assert.AreEqual(DisplayStyle.None,((Button)Get("tankButton")).style.display.value);Assert.AreEqual(DisplayStyle.Flex,((Button)Get("hawkButton")).style.display.value);
    }
    [Test] public void HangarQueueRetainsSixSlotsOrderIdentityRepeatAndPausedCancellation()
    {
        Show(new long[]{20,21,22},kind:PlayableEntityKind.Hawk,hangar:true,repeat:true);
        var slots=root.Query<Button>().ToList();Assert.AreEqual(6,slots.Count);
        Assert.AreEqual("50%\n8с",slots[0].text);Assert.AreEqual("Ждёт",slots[1].text);
        Assert.True(slots.All(s=>s.Q<OrbitalGlyph>().Kind=="hawk"));
        Assert.That(((Button)Get("hawkButton")).text,Does.Contain("Повтор ВКЛ"));
        Show(new long[]{21,22},kind:PlayableEntityKind.Hawk,hangar:true,repeat:false);
        Assert.AreSame(slots[0],root.Query<Button>().First());Assert.That(slots[0].tooltip,Does.Contain("№21"));
        Assert.That(((Button)Get("hawkButton")).text,Does.Not.Contain("Повтор ВКЛ"));
        Show(new long[]{21,22},paused:true,kind:PlayableEntityKind.Hawk,hangar:true);
        Assert.True(slots.All(s=>!s.enabledSelf));Assert.False(((Button)Get("hawkButton")).enabledSelf);
    }
    [Test] public void RepeatRemainsInsidePortraitAndLocksLeavePortraitVisible()
    {
        Show(new long[]{20},repeat:true,science:false);
        var snapshot=(PlayableSnapshot)Get("view");
        var actions=OfflinePadWorldActions.Building(snapshot,PlayableProfile.Default,5);
        var ring=new OrbitalBattleRing();
        ring.Set(actions,"Фабрика","5:tank");
        var repeat=ring.Query<Label>("radial-sector-repeat").ToList()
            .Single(badge=>badge.style.display.value==DisplayStyle.Flex);
        var art=repeat.parent.Q<RadialArtwork>();
        Assert.AreEqual("∞",repeat.text);
        Assert.AreEqual(art.style.left,repeat.style.left);
        Assert.AreEqual(art.style.top,repeat.style.top);
        Assert.AreEqual(art.style.width,repeat.style.width);
        Assert.AreEqual(art.style.height,repeat.style.height);
        var lockIcon=ring.Query<VisualElement>("radial-sector-lock").ToList()
            .First(icon=>icon.style.display.value==DisplayStyle.Flex);
        var lockedPortrait=lockIcon.parent.Q<RadialArtwork>();
        Assert.Less(lockIcon.style.width.value.value,lockedPortrait.style.width.value.value/2);

        var orderCard=new Button();
        OrbitalPrecision.QueueCard(orderCard,"tank",.5,true,repeat:true);
        var orderPortrait=orderCard.Q("order-artwork");
        var orderBadge=orderCard.Q<Label>("repeat-badge");
        Assert.AreSame(orderCard,orderBadge.parent);
        Assert.AreEqual(orderPortrait.style.left,orderBadge.style.left);
        Assert.AreEqual(orderPortrait.style.width,orderBadge.style.width);
        Assert.AreEqual(orderPortrait.style.height,orderBadge.style.height);
    }

    [Test] public void ShkvalQueueShowsActualKindAndPause()
    {
        Show(new long[]{20,21},kind:PlayableEntityKind.Shkval);var slots=root.Query<Button>().ToList();Assert.AreEqual("50%\n8с",slots[0].text);Assert.AreEqual("Ждёт",slots[1].text);Assert.AreEqual("shkval",slots[0].Q<OrbitalGlyph>().Kind);Assert.That(slots[0].tooltip,Does.Contain("Шквал"));Assert.True(((Button)Get("shkvalButton")).enabledSelf);
        Show(new long[]{20,21},true,PlayableEntityKind.Shkval);Assert.False(((Button)Get("shkvalButton")).enabledSelf);
    }
    [Test] public void MissingCenterDisablesNewShkvalButRetainsPaidQueueAndRepeatCancellation()
    {
        Show(new long[]{20,21},kind:PlayableEntityKind.Shkval,science:false);Assert.False(((Button)Get("shkvalButton")).enabledSelf);Assert.That(((Button)Get("shkvalButton")).tooltip,Does.Contain("Научный центр"));Assert.True(root.Query<Button>().First().enabledSelf);var view=(PlayableSnapshot)Get("view");var action=OfflinePadWorldActions.Building(view,PlayableProfile.Default,5).Single(a=>a.Sector.Id=="5:shkval");Assert.False(action.Sector.Enabled);Assert.Null(action.Command);Assert.Null(action.HoldCommand);
        Show(Array.Empty<long>(),kind:PlayableEntityKind.Shkval,repeat:true,science:false);Assert.True(((Button)Get("shkvalButton")).enabledSelf);
    }
    [Test] public void ExplorerQueueShowsKindProgressAndPausedControl()
    {
        Show(new long[]{20,21},kind:PlayableEntityKind.Explorer);var slots=root.Query<Button>().ToList();
        Assert.AreEqual("50%\n8с",slots[0].text);Assert.AreEqual("Ждёт",slots[1].text);
        Assert.AreEqual("explorer",slots[0].Q<OrbitalGlyph>().Kind);Assert.That(slots[0].tooltip,Does.Contain("Исследователь"));Assert.That(((ProgressBar)Get("progress")).title,Does.Contain("Исследователь"));Assert.True(((Button)Get("explorerButton")).enabledSelf);
        Show(new long[]{20,21},true,PlayableEntityKind.Explorer);Assert.False(((Button)Get("explorerButton")).enabledSelf);
    }
    [Test] public void SixControlsKeepIdentityWhileOrdersShiftAndPauseDisablesActions()
    {
        Show(new long[]{10,11,12});var before=root.Query<Button>().ToList();Assert.AreEqual(6,before.Count);
        Assert.That(((ProgressBar)Get("progress")).title,Does.Contain("8 с"));
        Assert.AreEqual("50%\n8с",before[0].text);Assert.AreEqual("Ждёт",before[1].text);
        Assert.True(before[2].enabledSelf);Assert.False(before[3].enabledSelf);
        Assert.That(((Label)Get("selectionLabel")).text,Does.Contain("9 (+3) / 100"));
        Show(new long[]{11,12});var after=root.Query<Button>().ToList();
        for(int i=0;i<6;i++)Assert.AreSame(before[i],after[i],"Snapshot publication must not replace clickable controls.");
        Assert.That(after[0].tooltip,Does.Contain("№11"));Assert.That(after[1].tooltip,Does.Contain("№12"));
        Show(new long[]{11,12},true);Assert.True(after.All(b=>!b.enabledSelf));
        Show(Array.Empty<long>());Assert.True(after.All(b=>!b.enabledSelf&&b.text=="—"));
    }
}
