using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class LeviathanRangeTests
{
    [UnityTest]
    public IEnumerator PlacedCruiserLocksAndLaunchesFourPairsAtGround()
    {
        var defaults=PlayableProfile.Create(JsonUtility.FromJson<PlayableProfileData>(Resources.Load<TextAsset>("PlayableProfile").text));
        var store=new NativeBalanceStore(defaults,authoring:false,startOnRelease:true);
        var setup=new ProvingGroundSetup(store.Active);
        UnityEngine.Debug.Log("Leviathan witness profile "+store.ActiveIdentity+" revision "+store.Active.Revision+" range "+setup.Profile.LeviathanRange+" damage "+setup.Profile.LeviathanDamage+" prep "+setup.Profile.LeviathanPreparation);
        Assert.IsNull(setup.PlaceUnit(1,PlayableEntityKind.Leviathan,new NavPoint(3,0)));
        Assert.IsNull(setup.PlaceUnit(0,PlayableEntityKind.Tank,new NavPoint(-3,0)));
        Assert.IsNull(setup.PlaceUnit(0,PlayableEntityKind.Tank,new NavPoint(-3,2)));
        using var runtime=new PlayableRuntime(setup.Configuration(),117);
        using var routes=new UnityHostRouteService();
        var clock=Stopwatch.StartNew();
        var shots=new Dictionary<long,PlayableSoundEvent>();var impacts=new HashSet<long>();
        bool locked=false,damaged=false;long sampled=-10;var trace=new List<string>();
        try
        {
            while(!runtime.IsPrepared&&clock.Elapsed.TotalSeconds<30){routes.Service(runtime,setup.Profile.NavigationRequestsPerFrame);yield return null;}
            Assert.True(runtime.IsPrepared,runtime.Latest?.Failure);
            var cruiser=runtime.Latest.Entities.Single(e=>e.Kind==PlayableEntityKind.Leviathan);
            Assert.AreEqual(setup.Profile.LeviathanHealth,cruiser.Health);Assert.Greater(cruiser.Altitude,0);
            Assert.True(runtime.StartProvingGroundBattle());
            var tanks=runtime.Latest.Entities.Where(e=>e.Kind==PlayableEntityKind.Tank).Select(e=>e.Id).ToArray();
            while(!runtime.Latest.Entities.Any(e=>e.Kind==PlayableEntityKind.Tank&&e.Moving)&&clock.Elapsed.TotalSeconds<20)
            {
                routes.Service(runtime,setup.Profile.NavigationRequestsPerFrame);
                yield return null;
            }
            Assert.True(runtime.TrySubmit(new PlayableCommand(117,1,"player-1",PlayableCommandKind.Hold,tanks)).Accepted);
            while(clock.Elapsed.TotalSeconds<50&&(shots.Count<8||!damaged||impacts.Count<8))
            {
                routes.Service(runtime,setup.Profile.NavigationRequestsPerFrame);
                var frame=runtime.Latest;Assert.IsNull(frame.Failure);
                if(frame.Tick>=sampled+15&&trace.Count<30)
                {
                    sampled=frame.Tick;trace.Add(frame.Tick+" "+string.Join(" ",frame.Entities.Select(e=>$"{e.Kind}:{e.Position.X:F1},{e.Position.Z:F1}/{e.Health}/t{e.TargetId}/s{e.Sweep?.Phase:F1}"))+" p"+frame.Projectiles.Count+" sounds"+frame.Sounds.Count);
                }
                locked|=frame.Entities.Any(e=>e.Kind==cruiser.Kind&&e.Sweep.HasValue);
                foreach(var sound in frame.Sounds.Where(e=>e.Weapon==cruiser.Kind))
                {
                    if(sound.Kind==PlayableSoundKind.Shot)shots[sound.Id]=sound;
                    if(sound.Kind==PlayableSoundKind.Impact)impacts.Add(sound.Id);
                }
                damaged|=frame.Entities.Any(e=>e.Kind==PlayableEntityKind.Tank&&e.Health<e.MaxHealth);
                yield return null;
            }
            TestContext.WriteLine(string.Join("\n",trace));
            TestContext.WriteLine($"Shots {shots.Count}, impacts {impacts.Count}, tick {runtime.Latest.Tick}, targets {string.Join(",",runtime.Latest.Entities.Select(e=>$"{e.Kind}/{e.Health}/{e.Position}/{e.TargetId}"))}");
            Assert.True(locked,"Fixed sweep");Assert.True(damaged,"Explosion damages ground");
            var pairs=shots.Values.OrderBy(e=>e.Id).Take(8).GroupBy(e=>e.Tick).ToArray();
            Assert.AreEqual(4,pairs.Length);
            foreach(var pair in pairs)CollectionAssert.AreEquivalent(new[]{0,1},pair.Select(e=>e.ShotSide));
            Assert.That(impacts.Count,Is.GreaterThanOrEqualTo(8));
        }
        finally{runtime.RequestStop();}
    }

    [Test]
    public void RuntimeModelHasPairedMountsAtEveryDetailAndBothAudioClips()
    {
        var parent=new GameObject("Leviathan inspection");
        try
        {
            var rig=LeviathanPresentation.Create(parent.transform);
            var nodes=rig.GetComponentsInChildren<Transform>(true);
            foreach(var name in new[]{"gunLeft","gunRight","recoilLeft","recoilRight"})Assert.AreEqual(3,nodes.Count(t=>t.name==name),name);
            foreach(var cue in new[]{"shot","impact"})Assert.Greater(Resources.Load<AudioClip>("Sfx/Hybrid/leviathan-"+cue+"-1").samples,4000);
        }
        finally{UnityEngine.Object.DestroyImmediate(parent);}
    }
}
