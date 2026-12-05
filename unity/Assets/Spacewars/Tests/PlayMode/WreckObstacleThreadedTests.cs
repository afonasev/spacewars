using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
namespace Spacewars.Tests.PlayMode
{
    public sealed class WreckObstacleThreadedTests
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
        [Test, Timeout(65000)]
        public void OrdinaryMoveCrushesWreckAndKeepsItsInstalledRoute()
        {
            const int seed = 7;
            const int generation = 81;
            var profile = PlayableProfile.Default;
            var domain = new PlayableDomain(profile, generation, false);
            var authority = new PlayableAuthorityTick(domain,
                new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()), seed, asynchronousRoutes: true);
            CertifiedRouteWorker worker = null;
            object Call(string name, params object[] args) =>
                typeof(PlayableDomain).GetMethod(name, F).Invoke(domain, args);
            PlayableSnapshot View() => domain.Snapshot(1, RuntimeStatus.Running, false,
                new PlayableRuntimeMetrics(0, 0, 0, 0, 0), null, seed);
            try
            {
                var start = new NavPoint(-8, 0);
                var goal = new NavPoint(8, 0);
                int victim = (int)Call("SpawnUnit", default(NavPoint), PlayableOwner.Player, PlayableEntityKind.Tank);
                int mover = (int)Call("SpawnUnit", start, PlayableOwner.Player, PlayableEntityKind.Tank);
                var geometry = domain.Geometry;
                Call("Damage", victim, int.MaxValue);
                Assert.That(View().Wrecks.Single().Id, Is.EqualTo(victim));
                Assert.That(domain.Geometry, Is.SameAs(geometry));
                Assert.True(domain.Geometry.IsFree(default, profile.TankCollisionRadius));
                Assert.True(domain.Navigation.Crowd.TryGet(mover, out var actor));

                worker = new CertifiedRouteWorker(authority.NavigationBinding, profile.NavigationRequestsPerFrame);
                Assert.True(SpinWait.SpinUntil(() => worker.IsWaiting || worker.Publication.Failure != null, 5000));
                Assert.IsNull(worker.Publication.Failure);
                Assert.AreEqual(PlayableCommandStatus.Applied,
                    authority.Apply(new PlayableCommand(generation, 1, "player-1", PlayableCommandKind.Move,
                        new[] { mover }, goal)).Status);

                var clock = Stopwatch.StartNew();
                void AdvanceUntil(Func<bool> done)
                {
                    while (!done() && clock.Elapsed.TotalSeconds < 35)
                    {
                        authority.TryAdvance();
                        Assert.IsNull(worker.Publication.Failure);
                        Thread.Sleep(1);
                    }
                    Assert.True(done(), $"Movement condition timed out at tick {domain.Tick}.");
                }
                AdvanceUntil(() => actor.Moving && actor.Position.X > start.X + .3);
                long request = actor.InstalledRequest;
                AdvanceUntil(() => View().Wrecks.Any(w => w.Id == victim && w.DestroyedTick >= 0));
                Assert.True(actor.Moving, "Contact must not stop the vehicle.");
                Assert.That(domain.Geometry, Is.SameAs(geometry));
                Assert.That(actor.InstalledRequest, Is.EqualTo(request));
                AdvanceUntil(() => actor.Outcome == NavigationOutcome.Arrived);
                Assert.That(actor.InstalledRequest, Is.EqualTo(request));
                Assert.Greater(worker.Publication.Pumps, 0);
            }
            finally
            {
                worker?.Dispose();
                if (worker != null) Assert.True(SpinWait.SpinUntil(() => worker.IsStopped, 5000));
                domain.Navigation.ReleaseCommittedHostRoot();
                domain.DestroyOwnedNavigation();
                Assert.Zero(domain.Navigation.PhysicalHostBudget.PhysicalBytes);
            }
        }

        [Test, Timeout(65000)]
        public void RemovingDistantBuildingKeepsTheInstalledMove()
        {
            const int seed = 7;
            const int generation = 81;
            var profile = PlayableProfile.Default;
            var domain = new PlayableDomain(profile, generation, false);
            var authority = new PlayableAuthorityTick(domain,
                new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()), seed, asynchronousRoutes: true);
            CertifiedRouteWorker worker = null;
            object Call(string name, params object[] args) =>
                typeof(PlayableDomain).GetMethod(name, F).Invoke(domain, args);
            PlayableSnapshot View() => domain.Snapshot(1, RuntimeStatus.Running, false,
                new PlayableRuntimeMetrics(0, 0, 0, 0, 0), null, seed);
            try
            {
                Call("AddCredits", PlayableOwner.Enemy, 10000d);
                Assert.AreEqual(PlayableCommandStatus.Applied,
                    Call("BuildAt", 2, 1, PlayableBuildingKind.Refinery, 2, PlayableOwner.Enemy, null));
                Call("AdvanceFoundations");
                Call("AdvanceBuildings", profile.FactoryBuildSeconds + 1d);
                var refinery = View().Buildings.Single(b => b.Kind == PlayableBuildingKind.Refinery);
                var start = new NavPoint(-18, -14);
                var goal = new NavPoint(-8, -14);
                int mover = (int)Call("SpawnUnit", start, PlayableOwner.Player, PlayableEntityKind.Tank);
                Assert.True(domain.Navigation.Crowd.TryGet(mover, out var actor));
                worker = new CertifiedRouteWorker(authority.NavigationBinding, profile.NavigationRequestsPerFrame);
                Assert.True(SpinWait.SpinUntil(() => worker.IsWaiting || worker.Publication.Failure != null, 5000));
                Assert.IsNull(worker.Publication.Failure);
                Assert.AreEqual(PlayableCommandStatus.Applied,
                    authority.Apply(new PlayableCommand(generation, 1, "player-1", PlayableCommandKind.Move,
                        new[] { mover }, goal)).Status);
                var clock = Stopwatch.StartNew();
                void AdvanceUntil(Func<bool> done)
                {
                    while (!done() && clock.Elapsed.TotalSeconds < 35)
                    {
                        authority.TryAdvance();
                        Assert.IsNull(worker.Publication.Failure);
                        Thread.Sleep(1);
                    }
                    Assert.True(done(), $"Movement condition timed out at tick {domain.Tick}.");
                }
                AdvanceUntil(() => actor.Moving && actor.Position.X > start.X + .3);
                long request = actor.InstalledRequest;
                int geometry = domain.Geometry.Revision;
                var position = actor.Position;

                Call("Damage", refinery.Id, int.MaxValue);

                Assert.Greater(domain.Geometry.Revision, geometry);
                Assert.False(View().Buildings.Any(b => b.Id == refinery.Id));
                Assert.True(actor.Moving, "Removing a distant building must not brake an installed route.");
                Assert.False(domain.Navigation.IsPending(mover));
                Assert.AreEqual(request, actor.InstalledRequest);
                Assert.AreEqual(position, actor.Position, "Publishing geometry must not move the unit.");
                Assert.True(authority.TryAdvance());
                Assert.Greater(actor.Position.X, position.X, "The next tick must use the installed route.");
                AdvanceUntil(() => actor.Outcome == NavigationOutcome.Arrived);
                Assert.AreEqual(request, actor.InstalledRequest);
                Assert.Greater(worker.Publication.Pumps, 0);
            }
            finally
            {
                worker?.Dispose();
                if (worker != null) Assert.True(SpinWait.SpinUntil(() => worker.IsStopped, 5000));
                domain.Navigation.ReleaseCommittedHostRoot();
                domain.DestroyOwnedNavigation();
                Assert.Zero(domain.Navigation.PhysicalHostBudget.PhysicalBytes);
            }
        }

        [Test,Timeout(65000)] public void OrdinaryCombatDeathPublishesWreckWhileCommandedUnitMovesAndArrives()
        {
            const int seed=7;const long generation=81;var p=PlayableProfile.Default;
            var d=new PlayableDomain(p,generation,false);CertifiedRouteWorker worker=null;
            object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
            PlayableSnapshot View()=>d.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,seed);
            try{
                int victim=(int)Call("SpawnUnit",default(NavPoint),PlayableOwner.Enemy,PlayableEntityKind.Tank);
                Call("Damage",victim,(int)View().Entities.Single(e=>e.Id==victim).Health-1);
                int gun=(int)Call("SpawnUnit",new NavPoint(-6,-4),PlayableOwner.Player,PlayableEntityKind.Tank);
                var start=new NavPoint(-10,3);int mover=(int)Call("SpawnUnit",start,PlayableOwner.Player,PlayableEntityKind.Tank);
                var authority=new PlayableAuthorityTick(d,new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()),seed);
                worker=new CertifiedRouteWorker(authority.NavigationBinding,p.NavigationRequestsPerFrame);
                Assert.True(SpinWait.SpinUntil(()=>worker.IsWaiting||worker.Publication.Failure!=null,5000),"Threaded host startup must reach its idle admission point.");Assert.IsNull(worker.Publication.Failure);
                Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(generation,1,"player-1",PlayableCommandKind.Move,new[]{mover},new NavPoint(10,3))).Status);
                Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(generation,2,"player-1",PlayableCommandKind.Attack,new[]{gun},targetId:victim)).Status);
                bool motion=false,shot=false,dead=false,arrived=false;var clock=Stopwatch.StartNew();
                while(d.Tick<900&&clock.Elapsed.TotalSeconds<55){
                    if(!authority.TryAdvance()){Thread.Sleep(1);continue;}Assert.IsNull(worker.Publication.Failure);
                    var v=View();var actor=v.Entities.Single(e=>e.Id==mover);motion|=!actor.Position.Equals(start);
                    shot|=v.Projectiles.Any(x=>x.OwnerId==gun&&x.TargetId==victim);
                    dead|=v.Wrecks.Any(x=>x.Id==victim&&x.Blocks(d.Tick));
                    arrived=actor.NavigationOutcome==NavigationOutcome.Arrived;
                    if(motion&&shot&&dead&&arrived)break;Thread.Sleep(1);
                }
                TestContext.WriteLine($"COMBAT_WRECK seed={seed} tick={d.Tick} motion={motion} shot={shot} death={dead} arrived={arrived} pumps={worker.Publication.Pumps}");
                Assert.True(motion&&shot&&dead&&arrived,"Real command, threaded route service, projectile death and physical arrival must all occur");
                Assert.Greater(worker.Publication.Pumps,0);Assert.IsNull(worker.Publication.Failure);
            }finally{worker?.Dispose();if(worker!=null)Assert.True(SpinWait.SpinUntil(()=>worker.IsStopped,5000));d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);Assert.Zero(d.Navigation.PhysicalHostBudget.HeldBytes);}
        }
    }
}
