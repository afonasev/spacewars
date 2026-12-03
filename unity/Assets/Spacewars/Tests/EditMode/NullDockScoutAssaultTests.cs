using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Tests.EditMode
{
    public sealed class NullDockScoutAssaultTests
    {
        [Test, Timeout(150000)]
        public void FirstGroundAttackTakesTheRelayScout()
        {
            const int seed = 1808611500;
            const string owner = "foundry-2";
            var map = new NullDockMap(JsonConvert.DeserializeObject<NullDockProfileData>(
                File.ReadAllText("Assets/Spacewars/Resources/NullDockProfile.json")));
            var balance = new NativeBalanceStore(PlayableProfile.ThreeCrossingsDefault,
                Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "balance.json"),
                authoring:false, startOnRelease:true);
            Assert.True(balance.HasActive, balance.Problem);
            var profile = PlayableProfile.Create(balance.Active.CopyData(), map);
            var ai = balance.ActiveAiProfile;
            var setup = new NativeLobbyConfiguration {
                NullDock=true, HasExplicitSeed=true, ExplicitSeed=seed,
                Participants=new List<NativeLobbyParticipant> {
                    new NativeLobbyParticipant {Name="ИИ",Team=2,Color=0,Difficulty=AiDifficulty.Fighter},
                    new NativeLobbyParticipant {Name="ИИ",Team=1,Color=1,Difficulty=AiDifficulty.Expert}
                }
            };
            using var host = new UnityHostRouteService();
            using var runtime = PlayableRuntime.CreateLobbyMatch(profile,1,setup,startPaused:true,aiProfile:ai);
            var clock = Stopwatch.StartNew();
            while (!runtime.IsPrepared && clock.Elapsed.TotalSeconds < 45)
            {
                host.Service(runtime,profile.NavigationRequestsPerFrame);
                Assert.IsNull(runtime.Latest.Failure);
                Thread.Sleep(1);
            }
            Assert.True(runtime.IsPrepared);
            var initial = runtime.ParticipantView(owner);
            var starter = initial.Entities.Single(u=>u.Owner==initial.Owner && u.Kind==PlayableEntityKind.Explorer);
            var home = initial.Buildings.Single(b=>b.Owner==initial.Owner && b.Kind==PlayableBuildingKind.Headquarters);
            runtime.SetSpectatorSpeed(PlayableRuntime.LocalSpectatorId,4);
            runtime.RequestPause(false);
            long orderTick = -1;
            NavPoint scoutAtOrder = default;
            bool scouted = false, scoutMoved = false;
            double sharedScoutTravel = 0;
            int tankId = 0;
            long lastMotion = 0, longestStill = 0;
            NavPoint tankPosition = default;
            while (runtime.Latest.Tick < 3400 && clock.Elapsed.TotalSeconds < 130)
            {
                host.Service(runtime,profile.NavigationRequestsPerFrame);
                var view = runtime.ParticipantView(owner);
                Assert.IsNull(view.Failure);
                var units = view.Entities.Where(u=>u.Owner==view.Owner).ToArray();
                var scout = units.FirstOrDefault(u=>u.Id==starter.Id);
                Assert.NotNull(scout,"The starting scout must survive its assignment.");
                scouted |= scout.OrderStamp?.Kind==PlayableCommandKind.Move && scout.Moving;
                if (orderTick < 0)
                {
                    var column = units.Where(u=>u.Id!=starter.Id && u.OrderStamp?.Origin==PlayableOrderOrigin.Ai &&
                        (u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack ||
                         u.CurrentOrder?.Kind==PlayableTacticalOrderKind.AttackMove &&
                         u.CurrentOrder.Destination.X * home.Position.X < 0))
                        .GroupBy(u=>u.OrderStamp.Sequence).FirstOrDefault(group=>group.Count()>=2);
                    if (column!=null)
                    {
                        Assert.True(scouted,"The starter must first work as a scout.");
                        Assert.AreEqual(column.Key,scout.OrderStamp?.Sequence,"The first offensive command must include the starting scout.");
                        var escort=column.Single(u=>u.Kind==PlayableEntityKind.Tank);
                        tankId=escort.Id;
                        tankPosition=escort.Position;
                        lastMotion=view.Tick;
                        orderTick=scout.OrderStamp.Tick;
                        scoutAtOrder=scout.Position;
                        TestContext.WriteLine($"seed={seed} {profile.ProfileId}@{profile.Revision} AI={ai.Id}@{ai.Revision} tick={orderTick} scout={scout.Id} column={string.Join(",",column.Select(u=>u.Id))}");
                    }
                }
                else
                {
                    if(scout.OrderStamp?.Tick==orderTick)
                        sharedScoutTravel=Math.Max(sharedScoutTravel,AiOpponentSelector.Distance(scout.Position,scoutAtOrder));
                    scoutMoved |= sharedScoutTravel>PlayableUnitRules.Radius(profile,scout.Kind);
                    var tank=units.Single(u=>u.Id==tankId);
                    if(!tank.Position.Equals(tankPosition))
                    {
                        longestStill=Math.Max(longestStill,view.Tick-lastMotion);
                        lastMotion=view.Tick;
                        tankPosition=tank.Position;
                    }
                    // Measured tank stop in the original west-to-east attack, x=7.33817.
                    if(tank.Position.X>7.33817+PlayableUnitRules.Radius(profile,tank.Kind))
                    {
                        Assert.True(scoutMoved,$"The starter must move under the shared attack order. Travel {sharedScoutTravel:F2}, last order {scout.OrderStamp?.Kind} at {scout.OrderStamp?.Tick}, tank crossing {view.Tick}.");
                        Assert.Less(longestStill,150L,
                            "The tank must pass the recorded stop without spending five game seconds stationary.");
                        TestContext.WriteLine($"Tank {tankId} passed the recorded stop at tick {view.Tick}, x={tank.Position.X:F2}, longest stationary interval <= {longestStill} ticks. Scout {scout.Id} HP {scout.Health}.");
                        return;
                    }
                }
                Thread.Sleep(1);
            }
            Assert.Fail($"No completed three-unit sortie by tick {runtime.Latest.Tick}. First shared order tick {orderTick}, tank x={tankPosition.X:F2}, last motion {lastMotion}.");
        }
    }
}
