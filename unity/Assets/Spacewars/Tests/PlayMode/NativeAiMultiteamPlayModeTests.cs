using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;
using Spacewars.Presentation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
public sealed class NativeAiMultiteamPlayModeTests
{
    private const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    [UnityTest,Timeout(240000)] public IEnumerator OrdinaryFourVersusFourAllowsTwoAlliedAirStarts()
    {
        string history = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"balance.json");
        var store = new NativeBalanceStore(PlayableProfile.ThreeCrossingsDefault,history,authoring:false,startOnRelease:true);
        Assert.True(store.HasActive,store.Problem);
        var ai = store.ActiveAiProfile;
        var map = new CrimsonGroveMap(JsonUtility.FromJson<CrimsonGroveProfileData>(Resources.Load<TextAsset>("CrimsonGroveProfile").text));
        var profile = PlayableProfile.Create(store.Active.CopyData(),map);
        var setup = new NativeLobbyConfiguration
        {
            CrimsonGrove=true, HasExplicitSeed=true,
            Participants=Enumerable.Range(0,8).Select(i=>new NativeLobbyParticipant
                {Name="Bot "+(i+1),Team=i/4+1,Color=i,Difficulty=AiDifficulty.Expert}).ToList()
        };
        var roster = NativeLobbyMatch.Create(profile,setup).Roster;
        PlayableAiOpeningCompositionState[] Openings(int seed)=>roster.Select(bot=>
            PlayableAiOpeningComposition.Initialize(seed,bot.Id,aiProfile:ai,difficulty:AiDifficulty.Expert)).ToArray();
        bool StartsWithHangar(PlayableAiOpeningCompositionState opening)=>ai.Value("plans.version")>=1
            ? AiRandom.Key(opening.MatchSeed,opening.OwnerId,opening.ProfileIdentity,"first-hangar",0)/4294967296d<ai.Value("plans.hangarShare")
            : opening.Opening==PlayableAiOpening.Air;
        setup.ExplicitSeed=Enumerable.Range(1,256).First(seed=>
        {
            var allied = Openings(seed).Take(4).ToArray();
            return allied.Count(StartsWithHangar)==2 &&
                allied.Select(x=>x.Opening).Distinct().Count()>=2;
        });
        var openings = Openings(setup.ExplicitSeed);
        var producers = new Dictionary<PlayableOwner,PlayableBuildingKind>();
        var startingPositions = new Dictionary<int,NavPoint>();
        bool firstOrderMoved=false;
        using var runtime=PlayableRuntime.CreateLobbyMatch(profile,71,setup,startPaused:true,aiProfile:ai);
        using var routes=new UnityHostRouteService();
        try
        {
            double deadline=Time.realtimeSinceStartupAsDouble+200;
            while(!runtime.IsPrepared&&Time.realtimeSinceStartupAsDouble<deadline)
            {
                routes.Service(runtime,profile.NavigationRequestsPerFrame);
                Assert.IsNull(runtime.Latest.Failure);
                yield return null;
            }
            Assert.True(runtime.IsPrepared);
            foreach(var unit in runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId).Overview.Entities)
                startingPositions.Add(unit.Id,unit.Position);
            runtime.SetSpectatorSpeed(PlayableRuntime.LocalSpectatorId,4);
            runtime.RequestPause(false);
            while(Time.realtimeSinceStartupAsDouble<deadline&&runtime.Latest.Tick<9000)
            {
                routes.Service(runtime,profile.NavigationRequestsPerFrame);
                Assert.IsNull(runtime.Latest.Failure);
                var frame=runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId);
                foreach(var building in frame.Overview.Buildings.Where(b=>b.Kind is PlayableBuildingKind.Factory or PlayableBuildingKind.Hangar).OrderBy(b=>b.Id))
                    producers.TryAdd(building.Owner,building.Kind);
                firstOrderMoved|=frame.Overview.Entities.Any(u=>startingPositions.TryGetValue(u.Id,out var start)&&
                    u.OrderStamp?.Origin==PlayableOrderOrigin.Ai&&AiOpponentSelector.Distance(start,u.Position)>1);
                if(firstOrderMoved&&Enumerable.Range(0,4).All(i=>producers.ContainsKey((PlayableOwner)i)))break;
                yield return null;
            }
            TestContext.WriteLine($"4v4 seed={setup.ExplicitSeed} profile={ai.Id}@{ai.Revision} map={map.Id}@{map.Revision} tick={runtime.Latest.Tick}");
            Assert.True(firstOrderMoved,"An AI-issued order moved a starting unit.");
            for(int i=0;i<4;i++)
            {
                var expected=StartsWithHangar(openings[i])?PlayableBuildingKind.Hangar:PlayableBuildingKind.Factory;
                Assert.True(producers.TryGetValue((PlayableOwner)i,out var actual),$"{roster[i].Id} did not start a producer");
                Assert.AreEqual(expected,actual,$"{roster[i].Id} {openings[i].Opening}");
            }
            Assert.IsNull(routes.LastProjectionFailure);
        }
        finally {runtime.RequestStop();}
    }

    [UnityTest] public IEnumerator OrdinaryThreeTeamLobbyMatchFinishAndRestart()
    {
        var host=new GameObject("S5 ordinary three team game");var app=host.AddComponent<PlayableBootstrap>();app.enabled=false;
        T Get<T>(string key)=>(T)typeof(PlayableBootstrap).GetField(key,F).GetValue(app);
        void Set(string key,object value)=>typeof(PlayableBootstrap).GetField(key,F).SetValue(app,value);
        void Call(string name)=>typeof(PlayableBootstrap).GetMethod(name,F).Invoke(app,null);
        IEnumerator Wait(Func<bool> predicate){float deadline=Time.realtimeSinceStartup+12;while(!predicate()&&Time.realtimeSinceStartup<deadline)yield return null;Assert.True(predicate(),"ordinary S5 lifecycle deadline");}
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();var mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        try
        {
            Set("profile",PlayableProfile.ThreeCrossingsDefault);Call("CreateWorld");Call("CreateHud");Call("CreateSpectatorHud");Set("input",host.AddComponent<Spacewars.Input.PlayableInput>());Call("CreateLobby");Call("BindLobbyDevices");Call("ShowLobby");
            var lobby=Get<VisualElement>("lobbyScreen");lobby.Q<DropdownField>("lobby-map-choice").value="Полигон (8)";
            var setup=Get<NativeLobbyConfiguration>("lobbySetup");setup.HasExplicitSeed=true;setup.ExplicitSeed=7108;
            setup.Participants.RemoveRange(6,2);for(int i=0;i<6;i++)setup.Participants[i].Team=i/2+1;
            setup.Participants[0].Human=true;setup.Participants[0].DeviceId=0;setup.Participants[0].Name="Игрок S5";
            Call("RebuildRoster");Call("RefreshLobbyValidation");Assert.True(Get<Button>("launchButton").enabledSelf);
            Get<Button>("launchButton").Focus();Get<NativeMenuNavigation>("menuNavigation").Activate();
            yield return Wait(()=>Get<PlayableRuntime>("runtime")!=null&&!Get<bool>("preparing"));
            var runtime=Get<PlayableRuntime>("runtime");yield return Wait(()=>runtime.Latest.Tick>=90);Call("UpdateFrame");
            Assert.AreEqual(6,runtime.Latest.Participants.Count);Assert.AreEqual(3,runtime.Latest.Participants.Select(p=>p.Team).Distinct().Count());Assert.AreEqual(1,runtime.Latest.Participants.Count(p=>p.Control==OfflineControl.Human));Assert.IsNull(runtime.Latest.Failure);
            Assert.False((bool)typeof(PlayableBootstrap).GetMethod("IsOpponent",F).Invoke(app,new object[]{(PlayableOwner)1}));Assert.True((bool)typeof(PlayableBootstrap).GetMethod("IsOpponent",F).Invoke(app,new object[]{(PlayableOwner)2}));
            // Manual finish is labelled separately from authority victory; EditMode covers elimination/victory.
            runtime.RequestFinish();yield return Wait(()=>runtime.Result!=null);Call("UpdateFrame");Assert.True(runtime.Result.Manual);Assert.AreEqual(6,runtime.Result.Players.Count);Assert.AreEqual(3,runtime.Result.Players.Select(p=>p.Team).Distinct().Count());
            long old=runtime.Generation;Call("Restart");yield return Wait(()=>runtime.IsStopped);Call("UpdateFrame");
            var next=Get<PlayableRuntime>("runtime");Assert.Greater(next.Generation,old);Assert.AreEqual(6,next.Latest.Participants.Count);Assert.AreEqual(PlayableMatchOutcome.Playing,next.Latest.Outcome);Assert.True(next.Latest.ActiveProfile.AuthoredMap is AiTestMap);
            Call("ReturnToLobby");yield return Wait(()=>next.IsStopped);Call("UpdateFrame");Assert.True(Get<bool>("inLobby"));
            TestContext.WriteLine("M5 ordinary lobby: human+5AI, 3 teams, seed7108, actual match90ticks/manual result/restart");
        }
        finally
        {
            var runtime=Get<PlayableRuntime>("runtime");if(runtime!=null){runtime.RequestStop();System.Threading.SpinWait.SpinUntil(()=>runtime.IsStopped,3000);}
            UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);
            UnityEngine.Object.DestroyImmediate(host);
        }
    }
}
