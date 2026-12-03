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

        [Test, Timeout(65000)]
        public void DestroyingDistantWreckKeepsIndependentRouteThroughThreadedHost()
        {
            var profile = PlayableProfile.Default;
            var domain = new PlayableDomain(profile, 81, false);
            var authority = new PlayableAuthorityTick(domain,
                new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()), 7, asynchronousRoutes: true);
            object Call(string name, params object[] args) =>
                typeof(PlayableDomain).GetMethod(name, F).Invoke(domain, args);
            CertifiedRouteWorker worker = null;
            try
            {
                int victim = (int)Call("SpawnUnit", default(NavPoint), PlayableOwner.Player, PlayableEntityKind.Tank);
                Call("Damage", victim, int.MaxValue);
                Assert.False(domain.Geometry.IsFree(default, 0));
                var origin = new NavPoint(-18, -14);
                int mover = (int)Call("SpawnUnit", origin, PlayableOwner.Player, PlayableEntityKind.Tank);
                Assert.True(domain.Navigation.Crowd.TryGet(mover, out var actor));
                Assert.True(domain.Navigation.Move(mover, new NavPoint(-8, -14)));
                worker = new CertifiedRouteWorker(authority.NavigationBinding, profile.NavigationRequestsPerFrame);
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
                AdvanceUntil(() => actor.Moving && actor.Position.X > origin.X + .3 &&
                    domain.Snapshot(1, RuntimeStatus.Running, false, new PlayableRuntimeMetrics(0, 0, 0, 0, 0), null, 7)
                        .Wrecks.Single(w => w.Id == victim).Damageable(domain.Tick));
                long installed = actor.InstalledRequest;
                var position = actor.Position;

                Assert.True((bool)Call("DestroyWreck", victim, PlayableEntityKind.Shkval));
                Assert.True(domain.Geometry.IsFree(default, 0));
                Assert.True(actor.Moving, "Removing a distant wreck must keep the existing motor active.");
                Assert.False(domain.Navigation.IsPending(mover));
                Assert.AreEqual(installed, actor.InstalledRequest);
                Assert.AreEqual(position, actor.Position);
                Assert.True(authority.TryAdvance());
                Assert.Greater(actor.Position.X, position.X);
                AdvanceUntil(() => actor.Outcome == NavigationOutcome.Arrived);
                Assert.AreEqual(installed, actor.InstalledRequest);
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

        [Test,Timeout(65000)] public void DisablingWrecksDuringOrdinaryMoveRemovesObstacleAndStillArrives()
        {
            var p=PlayableProfile.Default;var d=new PlayableDomain(p,81,false);CertifiedRouteWorker worker=null;
            object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
            PlayableSnapshot View()=>d.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
            try{
                int dead=(int)Call("SpawnUnit",default(NavPoint),PlayableOwner.Enemy,PlayableEntityKind.Tank);Call("Damage",dead,int.MaxValue);
                Assert.False(d.Geometry.IsFree(default,0));
                var start=new NavPoint(-10,0);int mover=(int)Call("SpawnUnit",start,PlayableOwner.Player,PlayableEntityKind.Tank);
                var authority=new PlayableAuthorityTick(d,new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()),7);
                worker=new CertifiedRouteWorker(authority.NavigationBinding,p.NavigationRequestsPerFrame);
                Assert.True(SpinWait.SpinUntil(()=>worker.IsWaiting||worker.Publication.Failure!=null,5000));Assert.IsNull(worker.Publication.Failure);
                Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(81,1,"player-1",PlayableCommandKind.Move,new[]{mover},new NavPoint(10,0))).Status);
                bool motion=false,disabled=false,arrived=false;var clock=Stopwatch.StartNew();
                while(d.Tick<900&&clock.Elapsed.TotalSeconds<55){
                    if(!authority.TryAdvance()){Thread.Sleep(1);continue;}Assert.IsNull(worker.Publication.Failure);
                    var actor=View().Entities.Single(e=>e.Id==mover);motion|=!actor.Position.Equals(start);
                    if(motion&&!disabled&&!authority.AwaitingRoutes)disabled=d.TrySetUnitWrecksEnabled(false);
                    if(disabled){Assert.True(d.Geometry.IsFree(default,0));Assert.IsEmpty(View().Wrecks);}
                    arrived=actor.NavigationOutcome==NavigationOutcome.Arrived;if(disabled&&arrived)break;Thread.Sleep(1);
                }
                TestContext.WriteLine($"WRECK_SWITCH seed=7 tick={d.Tick} firstMotion={motion} disabled={disabled} arrived={arrived} pumps={worker.Publication.Pumps}");
                Assert.True(motion&&disabled&&arrived,"Original command must continue through atomic wreck removal and arrive");Assert.Greater(worker.Publication.Pumps,0);Assert.IsNull(worker.Publication.Failure);
            }finally{worker?.Dispose();if(worker!=null)Assert.True(SpinWait.SpinUntil(()=>worker.IsStopped,5000));d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);Assert.Zero(d.Navigation.PhysicalHostBudget.HeldBytes);}
        }
        [TestCase(false),TestCase(true),Timeout(15000)] public void RuntimeAppliesAndCoalescesRuleWhilePausedWithoutAdvancingTick(bool parkedBarrier)
        {
            using var runtime=new PlayableRuntime(PlayableProfile.Default,82,7,autonomousOwnerAi:false,startPaused:true);
            Assert.True(SpinWait.SpinUntil(()=>runtime.IsPrepared&&runtime.Latest.Paused||runtime.IsStopped,5000));Assert.False(runtime.IsStopped);long tick=runtime.Latest.Tick;
            if(parkedBarrier){
                // Branch-level paused-barrier setup, separate from the real threaded
                // movement witness above. No route answer or tick is fabricated.
                var authority=(PlayableAuthorityTick)typeof(PlayableRuntime).GetField("authorityTick",F).GetValue(runtime);
                var phase=typeof(PlayableAuthorityTick).GetField("barrierPhase",F);phase.SetValue(authority,Enum.Parse(phase.FieldType,"MaintenancePending"));Assert.True(authority.AwaitingRoutes);
            }
            runtime.RequestUnitWrecksEnabled(false);Assert.True(SpinWait.SpinUntil(()=>!runtime.UnitWrecksEnabled||runtime.IsStopped,5000));Assert.False(runtime.IsStopped);Assert.AreEqual(tick,runtime.Latest.Tick);
            runtime.RequestUnitWrecksEnabled(true);runtime.RequestUnitWrecksEnabled(false);runtime.RequestUnitWrecksEnabled(true);
            Assert.True(SpinWait.SpinUntil(()=>runtime.UnitWrecksEnabled||runtime.IsStopped,5000));Assert.False(runtime.IsStopped);Assert.AreEqual(tick,runtime.Latest.Tick);Assert.IsNull(runtime.Latest.Failure);
        }
        [Test,Timeout(120000)] public void NaturalExpiryDuringActiveMovePublishesGeometryAndStillArrives()
        {
            var data=PlayableProfile.Default.CopyData();data.unitWreckLifetimeSeconds=1;data.wreckSinkSeconds=.2;
            var p=PlayableProfile.Create(data);var d=new PlayableDomain(p,81,false);CertifiedRouteWorker worker=null;
            object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
            PlayableSnapshot View()=>d.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
            try{
                int dead=(int)Call("SpawnUnit",default(NavPoint),PlayableOwner.Player,PlayableEntityKind.Tank);
                var start=new NavPoint(-10,0);int mover=(int)Call("SpawnUnit",start,PlayableOwner.Player,PlayableEntityKind.Tank);
                var authority=new PlayableAuthorityTick(d,new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()),7);
                worker=new CertifiedRouteWorker(authority.NavigationBinding,p.NavigationRequestsPerFrame);
                Assert.True(SpinWait.SpinUntil(()=>worker.IsWaiting||worker.Publication.Failure!=null,5000),"Threaded host startup must reach its idle admission point.");Assert.IsNull(worker.Publication.Failure);
                Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(81,1,"player-1",PlayableCommandKind.Move,new[]{mover},new NavPoint(10,0))).Status);
                bool motion=false,created=false,expired=false,arrived=false;long expiry=-1;var clock=Stopwatch.StartNew();
                while(d.Tick<1200&&clock.Elapsed.TotalSeconds<110){
                    if(!authority.TryAdvance()){Thread.Sleep(1);continue;}Assert.IsNull(worker.Publication.Failure);
                    var actor=View().Entities.Single(e=>e.Id==mover);motion|=!actor.Position.Equals(start);
                    if(motion&&!created){created=(bool)Call("TryDamageWithOwner",dead,(double)int.MaxValue,0,(PlayableOwner?)PlayableOwner.Enemy,null,default(NavPoint),null,default(NavPoint));if(created){expiry=View().Wrecks.Single(w=>w.Id==dead).ExpireTick;Assert.False(d.Geometry.IsFree(default,0));}}
                    if(created){expired=!View().Wrecks.Any(w=>w.Id==dead);if(expired){Assert.GreaterOrEqual(d.Tick,expiry);Assert.True(d.Geometry.IsFree(default,0));}else if(d.Tick<expiry)Assert.Greater(Math.Sqrt(actor.Position.X*actor.Position.X+actor.Position.Z*actor.Position.Z),p.TankCollisionRadius+View().Wrecks.Single(w=>w.Id==dead).Radius);}
                    arrived=actor.NavigationOutcome==NavigationOutcome.Arrived;if(expired&&arrived)break;Thread.Sleep(1);
                }
                TestContext.WriteLine($"EXPIRY_WRECK seed=7 tick={d.Tick} motion={motion} created={created} expiry={expiry} cleared={expired} arrived={arrived} pumps={worker.Publication.Pumps}");
                Assert.True(motion&&created&&expired&&arrived,"The same ordinary threaded command must move, survive natural wreck expiry, and arrive without reissue");Assert.Greater(worker.Publication.Pumps,0);Assert.IsNull(worker.Publication.Failure);
            }finally{worker?.Dispose();if(worker!=null)Assert.True(SpinWait.SpinUntil(()=>worker.IsStopped,5000));d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);Assert.Zero(d.Navigation.PhysicalHostBudget.HeldBytes);}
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
        [Test,Timeout(120000)] public void ActiveMoveDetoursAroundNewWreckAndArrivesThroughOrdinaryHost()=>RunWreckMove(false);
        [Test,Timeout(120000)] public void DestroyingWreckDuringActiveMovePublishesGeometryAndStillArrives()=>RunWreckMove(true);
        private void RunWreckMove(bool destroyWreck)
        {
            var p=PlayableProfile.Default;var d=new PlayableDomain(p,81,false);CertifiedRouteWorker worker=null;
            object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
            PlayableSnapshot View()=>d.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
            try{
                int dead=(int)Call("SpawnUnit",new NavPoint(0,0),PlayableOwner.Player,PlayableEntityKind.Tank);
                var start=new NavPoint(-10,0);int mover=(int)Call("SpawnUnit",start,PlayableOwner.Player,PlayableEntityKind.Tank);
                int gun=destroyWreck?(int)Call("SpawnUnit",new NavPoint(-6,0),PlayableOwner.Player,PlayableEntityKind.Tank):0;
                var authority=new PlayableAuthorityTick(d,new AiAuthorityScheduler(Array.Empty<PlayableAiOwnerLoop>()),7);
                worker=new CertifiedRouteWorker(new PlayableRouteBinding(d.Geometry,p,d.Navigation.Admission,d.Navigation.RoutePort),p.NavigationRequestsPerFrame);
                Assert.True(SpinWait.SpinUntil(()=>worker.IsWaiting||worker.Publication.Failure!=null,5000),"Threaded host startup must reach its idle admission point.");Assert.IsNull(worker.Publication.Failure);
                Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(81,1,"player-1",PlayableCommandKind.Move,new[]{mover},new NavPoint(10,0))).Status);
                var clock=Stopwatch.StartNew();bool motion=false,created=false,arrived=false,detoured=false,destroyed=false,attack=false;
                while(d.Tick<1200&&clock.Elapsed.TotalSeconds<110){
                    authority.TryAdvance();Assert.IsNull(worker.Publication.Failure);
                    var view=View();var actor=view.Entities.Single(e=>e.Id==mover);motion|=!actor.Position.Equals(start);
                    if(motion&&!created){Call("Damage",dead,int.MaxValue);created=true;var wreck=View().Wrecks.Single(w=>w.Id==dead);Assert.True(wreck.Blocks(d.Tick));Assert.False(d.Geometry.IsFree(wreck.Position,0));}
                    if(created){var wreck=View().Wrecks.FirstOrDefault(w=>w.Id==dead);if(wreck!=null&&wreck.Blocks(d.Tick))Assert.Greater(Math.Sqrt(actor.Position.X*actor.Position.X+actor.Position.Z*actor.Position.Z),p.TankCollisionRadius+wreck.Radius);detoured|=Math.Abs(actor.Position.Z)>p.TankCollisionRadius;}
                    if(destroyWreck&&detoured&&!attack){Assert.AreEqual(PlayableCommandStatus.Applied,authority.Apply(new PlayableCommand(81,2,"player-1",PlayableCommandKind.Attack,new[]{gun},targetId:dead)).Status);attack=true;}
                    if(attack&&!destroyed){var wreck=View().Wrecks.FirstOrDefault(w=>w.Id==dead);destroyed=wreck==null||wreck.DestroyedTick>=0;if(destroyed)Assert.True(d.Geometry.IsFree(default,0));}
                    arrived=actor.NavigationOutcome==NavigationOutcome.Arrived;if(arrived&&(!destroyWreck||destroyed))break;Thread.Sleep(1);
                }
                TestContext.WriteLine($"tick={d.Tick} seconds={clock.Elapsed.TotalSeconds:R} firstMotion={motion} wreck={created} detour={detoured} arrived={arrived}");
                Assert.True(motion&&created&&detoured&&arrived,"The ordinary threaded command must detour around a death obstacle and arrive.");
                Assert.AreEqual(destroyWreck,destroyed);
                Assert.True(d.Navigation.HasCertifiedHost);Assert.Greater(worker.Publication.Pumps,0);
            }finally{worker?.Dispose();if(worker!=null)Assert.True(SpinWait.SpinUntil(()=>worker.IsStopped,5000));d.Navigation.ReleaseCommittedHostRoot();d.DestroyOwnedNavigation();Assert.Zero(d.Navigation.PhysicalHostBudget.PhysicalBytes);Assert.Zero(d.Navigation.PhysicalHostBudget.HeldBytes);}
        }
    }
}
