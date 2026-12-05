using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class CerberusThreadedTests
{
    [UnityTest] public IEnumerator SingleCerberusLeadsMixedGroundGroup() => MarchToPoint(1);
    [UnityTest] public IEnumerator TwoCerberusShareFrontRank() => MarchToPoint(2);

    [UnityTest]
    public IEnumerator TankDrivesAroundHeldCerberus()
    {
        var setup = new ProvingGroundSetup(ReleaseProfile());
        var obstacle = new NavPoint(-7, -9);
        var goal = new NavPoint(-3, -9);
        Assert.IsNull(setup.PlaceUnit(0, PlayableEntityKind.Cerberus, obstacle));
        Assert.IsNull(setup.PlaceUnit(0, PlayableEntityKind.Tank, new NavPoint(-12, -9)));
        using var routes = new UnityHostRouteService();
        using var runtime = new PlayableRuntime(setup.Configuration(), 92, startPaused: false);
        float deadline = Time.realtimeSinceStartup + 45;
        while (!runtime.IsPrepared && Time.realtimeSinceStartup < deadline)
        {
            routes.Service(runtime, setup.Profile.NavigationRequestsPerFrame);
            yield return null;
        }
        Assert.True(runtime.IsPrepared, runtime.Latest.Failure);

        int cerberusId = runtime.Latest.Entities.Single(e => e.Kind == PlayableEntityKind.Cerberus).Id;
        int tankId = runtime.Latest.Entities.Single(e => e.Kind == PlayableEntityKind.Tank).Id;
        double clearance = PlayableUnitRules.Radius(setup.Profile, PlayableEntityKind.Cerberus)
            + PlayableUnitRules.Radius(setup.Profile, PlayableEntityKind.Tank);
        Assert.True(runtime.TrySubmit(new PlayableCommand(92, 1, "player-1", PlayableCommandKind.Hold,
            new[] { cerberusId }).AsHuman()).Accepted);
        Assert.True(runtime.TrySubmit(new PlayableCommand(92, 2, "player-1", PlayableCommandKind.Move,
            new[] { tankId }, goal).AsHuman()).Accepted);

        var lastPosition = default(NavPoint);
        var lastOutcome = NavigationOutcome.Idle;
        while (Time.realtimeSinceStartup < deadline)
        {
            routes.Service(runtime, setup.Profile.NavigationRequestsPerFrame);
            var view = runtime.Latest;
            Assert.False(runtime.IsStopped, view.Failure);
            Assert.AreEqual(obstacle, view.Entities.Single(e => e.Id == cerberusId).Position);
            var tank = view.Entities.Single(e => e.Id == tankId);
            lastPosition = tank.Position;
            lastOutcome = tank.NavigationOutcome;
            double x = tank.Position.X - obstacle.X;
            double z = tank.Position.Z - obstacle.Z;
            Assert.GreaterOrEqual(System.Math.Sqrt(x * x + z * z), clearance - .001, $"Tick {view.Tick}");
            if (tank.NavigationOutcome == NavigationOutcome.Arrived)
            {
                Assert.AreEqual(goal.X, tank.Position.X, setup.Profile.Navigation.ArrivalTolerance);
                Assert.AreEqual(goal.Z, tank.Position.Z, setup.Profile.Navigation.ArrivalTolerance);
                yield break;
            }
            if (view.Tick > 360) break;
            yield return null;
        }
        Assert.Fail($"The tank did not pass the held Cerberus. {lastOutcome} at {lastPosition.X}, {lastPosition.Z}");
    }

    private static IEnumerator MarchToPoint(int count)
    {
        var setup = new ProvingGroundSetup(ReleaseProfile());
        void Place(PlayableEntityKind kind, int x, int z) =>
            Assert.IsNull(setup.PlaceUnit(0, kind, new NavPoint(x, z)));
        Place(PlayableEntityKind.Cerberus, -8, count == 1 ? -9 : -12);
        if (count == 2) Place(PlayableEntityKind.Cerberus, -8, -6);
        Place(PlayableEntityKind.Explorer, -12, -12);
        Place(PlayableEntityKind.Explorer, -12, -6);
        Place(PlayableEntityKind.Tank, -16, -9);
        using var routes = new UnityHostRouteService();
        using var runtime = new PlayableRuntime(setup.Configuration(), 90, startPaused: false);
        float deadline = Time.realtimeSinceStartup + 60;
        while (!runtime.IsPrepared && Time.realtimeSinceStartup < deadline)
        {
            routes.Service(runtime, setup.Profile.NavigationRequestsPerFrame);
            yield return null;
        }
        Assert.True(runtime.IsPrepared, runtime.Latest.Failure);
        var ids = runtime.Latest.Entities.Select(e => e.Id).ToArray();
        var order = new PlayableCommand(90, 1, "player-1", PlayableCommandKind.Move, ids, new NavPoint(9, -9));
        Assert.True(runtime.TrySubmit(order.AsHuman()).Accepted);
        while (Time.realtimeSinceStartup < deadline)
        {
            routes.Service(runtime, setup.Profile.NavigationRequestsPerFrame);
            var view = runtime.Latest;
            Assert.False(runtime.IsStopped, view.Failure);
            var front = view.Entities.Where(e => e.Kind == PlayableEntityKind.Cerberus).ToArray();
            double following = view.Entities.Where(e => e.Kind != PlayableEntityKind.Cerberus).Max(e => e.Position.X);
            Assert.Greater(front.Min(e => e.Position.X), following, $"March tick {view.Tick}");
            if (view.Entities.All(e => e.NavigationOutcome == NavigationOutcome.Arrived))
            {
                Assert.Greater(following, 0, "The group crossed the center of the proving ground.");
                Assert.AreEqual(-9, front.Average(e => e.Position.Z), setup.Profile.Navigation.ArrivalTolerance);
                if (count == 2)
                {
                    Assert.AreEqual(front[0].Position.X, front[1].Position.X, setup.Profile.Navigation.ArrivalTolerance);
                    double pitch = 2 * PlayableUnitRules.Radius(setup.Profile, PlayableEntityKind.Cerberus)
                        + 2 * setup.Profile.Navigation.ArrivalTolerance;
                    Assert.AreEqual(2 * pitch, System.Math.Abs(front[0].Position.Z - front[1].Position.Z),
                        2 * setup.Profile.Navigation.ArrivalTolerance);
                }
                yield break;
            }
            yield return null;
        }
        Assert.Fail("The group did not arrive before the deadline.");
    }

    [UnityTest]
    public IEnumerator ProvingGroundCerberusFiresWithoutCrawlingThroughTheLastMetre()
    {
        var setup = new ProvingGroundSetup(ReleaseProfile(), ProvingGroundLandscape.Medium);
        var leadStart = new NavPoint(-9.35905647277832, -.07088032364845276);
        foreach (var point in new[]
        {
            new NavPoint(4.507138252258301, 8.226637840270996),
            new NavPoint(4.405679702758789, 5.991384029388428),
            new NavPoint(4.405679702758789, 3.9325754642486572),
            new NavPoint(4.2027587890625, 2.3149466514587402),
            new NavPoint(4.2027587890625, .4031996726989746),
            new NavPoint(4.2027587890625, -1.567372441291809)
        })
            Assert.IsNull(setup.PlaceUnit(1, PlayableEntityKind.Explorer, point));
        Assert.IsNull(setup.PlaceUnit(0, PlayableEntityKind.Cerberus, leadStart));
        Assert.IsNull(setup.PlaceUnit(0, PlayableEntityKind.Cerberus, new NavPoint(-8.479737281799316, 8.605515480041504)));
        Assert.IsNull(setup.PlaceUnit(1, PlayableEntityKind.Explorer, new NavPoint(4.862248420715332, 9.987852096557617)));
        Assert.IsNull(setup.PlaceUnit(1, PlayableEntityKind.Explorer, new NavPoint(4.5747785568237305, -3.6002562046051025)));

        using var routes = new UnityHostRouteService();
        using var runtime = new PlayableRuntime(setup.Configuration(), 24, startPaused: true);
        float deadline = Time.realtimeSinceStartup + 60;
        while (!runtime.IsPrepared && Time.realtimeSinceStartup < deadline)
        {
            routes.Service(runtime, setup.Profile.NavigationRequestsPerFrame);
            Assert.False(runtime.IsStopped, runtime.Latest?.Failure);
            yield return null;
        }
        Assert.True(runtime.IsPrepared, runtime.Latest?.Failure);
        int lead = runtime.Latest.Entities.Single(e => e.Kind == PlayableEntityKind.Cerberus && e.Position.Equals(leadStart)).Id;
        Assert.True(runtime.StartProvingGroundBattle());

        long firstMove = -1;
        const int fireBudgetTicks = 180;
        while (Time.realtimeSinceStartup < deadline)
        {
            routes.Service(runtime, setup.Profile.NavigationRequestsPerFrame);
            var view = runtime.Latest;
            Assert.False(runtime.IsStopped, view.Failure);
            var actor = view.Entities.FirstOrDefault(e => e.Id == lead);
            Assert.NotNull(actor, "The leading Cerberus was destroyed before firing.");
            if (firstMove < 0 && !actor.Position.Equals(leadStart)) firstMove = view.Tick;
            if (firstMove >= 0)
            {
                Assert.LessOrEqual(view.Tick - firstMove, fireBudgetTicks,
                    $"Lead Cerberus still had not fired at ({actor.Position.X:F2}, {actor.Position.Z:F2}), hull {actor.HullHeading:F2}, tick {view.Tick}.");
                if (actor.Flames?.LeftLength > 0 && actor.Flames?.RightLength > 0)
                {
                    TestContext.WriteLine($"Lead Cerberus fired both mounts {view.Tick - firstMove} ticks after moving.");
                    yield break;
                }
            }
            yield return null;
        }
        Assert.Fail("The leading Cerberus never completed the threaded approach and fired both mounts.");
    }

    [UnityTest] public IEnumerator HumanAttackMovesIntoDualStreamRange()
    {
        return RunOrder(PlayableCommandKind.Attack);
    }

    [UnityTest] public IEnumerator HumanAttackMoveEngagesWithBothMounts()
    {
        return RunOrder(PlayableCommandKind.AttackMove);
    }

    [UnityTest] public IEnumerator IdleCerberusClosesOnVisibleArtillery() => RunArtilleryEncounter(false);

    [UnityTest] public IEnumerator IdleCerberusClosesWhenArtilleryFiresAtAnAlly() => RunArtilleryEncounter(false, protectAlly:true);

    [UnityTest] public IEnumerator IdleCerberusDoesNotApproachAnEnemyThatHasNotFired() => RunArtilleryEncounter(false, passiveEnemy:true);

    [UnityTest] public IEnumerator HoldInterruptsAutomaticApproachUnderArtilleryFire() => RunArtilleryEncounter(true);

    private static IEnumerator RunArtilleryEncounter(bool hold, bool protectAlly=false, bool passiveEnemy=false)
    {
        var setup=new ProvingGroundSetup(ReleaseProfile());
        Assert.IsNull(setup.PlaceUnit(0,PlayableEntityKind.Cerberus,new NavPoint(-8,-9)));
        if(protectAlly)
            Assert.IsNull(setup.PlaceUnit(0,PlayableEntityKind.Tank,new NavPoint(-2,-9)));
        var enemyKind=passiveEnemy?PlayableEntityKind.Cerberus:PlayableEntityKind.Shkval;
        Assert.IsNull(setup.PlaceUnit(1,enemyKind,new NavPoint(2,-9)));
        using var routes=new UnityHostRouteService();
        using var runtime=new PlayableRuntime(setup.Configuration(),92,startPaused:false);
        float end=Time.realtimeSinceStartup+45;
        while(!runtime.IsPrepared&&Time.realtimeSinceStartup<end)
        {
            routes.Service(runtime,setup.Profile.NavigationRequestsPerFrame);
            yield return null;
        }
        Assert.True(runtime.IsPrepared,runtime.Latest.Failure);
        var defender=runtime.Latest.Entities.Single(u=>u.Owner==PlayableOwner.Player&&u.Kind==PlayableEntityKind.Cerberus);
        var artillery=runtime.Latest.Entities.Single(u=>u.Owner==PlayableOwner.Enemy&&u.Kind==enemyKind);
        var ally=runtime.Latest.Entities.FirstOrDefault(u=>u.Owner==PlayableOwner.Player&&u.Kind==PlayableEntityKind.Tank);
        bool allyUnderFire=false;
        bool moved=false,hit=false,returnedFire=false,holdSent=false;
        NavPoint? heldPosition=null;
        while(Time.realtimeSinceStartup<end)
        {
            routes.Service(runtime,setup.Profile.NavigationRequestsPerFrame);
            var view=runtime.Latest;
            Assert.False(runtime.IsStopped,view.Failure);
            var tank=view.Entities.Single(u=>u.Id==defender.Id);
            moved|=tank.Position.X>defender.Position.X+.2;
            var gun=view.Entities.FirstOrDefault(u=>u.Id==artillery.Id);
            returnedFire|=gun==null||gun.Health<artillery.Health;
            if(passiveEnemy)
                Assert.AreEqual(defender.Position,tank.Position,"A visible enemy that has not fired must not trigger a chase.");
            if(protectAlly)
            {
                allyUnderFire|=view.Projectiles.Any(p=>p.OwnerId==artillery.Id&&p.TargetId==ally.Id);
                if(moved&&allyUnderFire)
                {
                    Assert.AreEqual(defender.Health,tank.Health,"The artillery must provoke the chase by firing at the ally.");
                    yield break;
                }
            }
            if(hold&&moved&&!holdSent)
            {
                Assert.True(runtime.TrySubmit(new PlayableCommand(92,1,"player-1",PlayableCommandKind.Hold,new[]{defender.Id})).Accepted);
                holdSent=true;
            }
            if(tank.Held)
            {
                heldPosition ??= tank.Position;
                Assert.AreEqual(heldPosition.Value,tank.Position);
                hit|=tank.Health<defender.Health;
            }
            if((!hold&&!protectAlly&&moved&&returnedFire)||view.Tick>=(passiveEnemy?90:240))break;
            yield return null;
        }
        if(passiveEnemy)
            Assert.GreaterOrEqual(runtime.Latest.Tick,90);
        else if(protectAlly)
            Assert.Fail("The Cerberus must move after observing artillery fire at its ally.");
        else if(hold)
        {
            Assert.True(heldPosition.HasValue,"Hold must interrupt the autonomous route.");
            Assert.True(hit,"The artillery must land a hit while Hold is active.");
            Assert.False(returnedFire,"The artillery should stay outside flame range.");
        }
        else
        {
            Assert.True(moved,"The idle Cerberus must approach through the threaded host.");
            Assert.True(returnedFire,"The Cerberus must close to flame range and damage the artillery.");
        }
    }

    [UnityTest] public IEnumerator RangedArtilleryAndAircraftCanHitAHeldCerberus()
    {
        var setup=new ProvingGroundSetup(ReleaseProfile());
        Assert.IsNull(setup.PlaceUnit(0,PlayableEntityKind.Cerberus,new NavPoint(-3,-9)));
        Assert.IsNull(setup.PlaceUnit(1,PlayableEntityKind.Shkval,new NavPoint(7,-9)));
        Assert.IsNull(setup.PlaceUnit(1,PlayableEntityKind.Hawk,new NavPoint(3,-7)));
        using var routes=new UnityHostRouteService();
        using var runtime=new PlayableRuntime(setup.Configuration(),91,startPaused:false);
        float end=Time.realtimeSinceStartup+45;
        while(!runtime.IsPrepared && Time.realtimeSinceStartup<end)
        {
            routes.Service(runtime,setup.Profile.NavigationRequestsPerFrame);
            yield return null;
        }
        Assert.True(runtime.IsPrepared,runtime.Latest.Failure);
        var defender=runtime.Latest.Entities.Single(u=>u.Kind==PlayableEntityKind.Cerberus);
        var gun=runtime.Latest.Entities.Single(u=>u.Kind==PlayableEntityKind.Shkval);
        var aircraft=runtime.Latest.Entities.Single(u=>u.Kind==PlayableEntityKind.Hawk);
        Assert.True(runtime.TrySubmit(new PlayableCommand(91,1,"player-1",PlayableCommandKind.Hold,new[]{defender.Id})).Accepted);
        bool artilleryShot=false,airShot=false,hit=false;
        while(Time.realtimeSinceStartup<end && !(artilleryShot && airShot && hit))
        {
            routes.Service(runtime,setup.Profile.NavigationRequestsPerFrame);
            var view=runtime.Latest;
            Assert.False(runtime.IsStopped,view.Failure);
            artilleryShot|=view.Projectiles.Any(p=>p.OwnerId==gun.Id);
            airShot|=view.Projectiles.Any(p=>p.OwnerId==aircraft.Id);
            hit|=view.Entities.Single(u=>u.Id==defender.Id).Health<defender.Health;
            Assert.AreEqual(aircraft.Health,view.Entities.Single(u=>u.Id==aircraft.Id).Health);
            Assert.AreEqual(gun.Health,view.Entities.Single(u=>u.Id==gun.Id).Health);
            if(view.Tick>=450)break;
            yield return null;
        }
        Assert.True(artilleryShot && airShot && hit,$"Artillery {artilleryShot}, aircraft {airShot}, damage {hit}");
    }

    private static IEnumerator RunOrder(PlayableCommandKind order)
    {
        var setup=new ProvingGroundSetup(ReleaseProfile());
        return RunOrder(setup,order);
    }

    private static PlayableProfile ReleaseProfile()
    {
        var normal=(PlayableProfile)typeof(PlayableBootstrap).GetMethod("LoadNormalProfile",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
        var store=NativeBalanceStore.ForApplication(normal,Path.GetFullPath("../.local/cerberus/lab.json"));
        store.ResetRelease();
        Debug.Log($"Cerberus threaded profile {store.SelectedId} v{store.SelectedVersion}");
        return store.Active;
    }

    private static IEnumerator RunOrder(ProvingGroundSetup setup,PlayableCommandKind order)
    {
        Assert.IsNull(setup.PlaceUnit(0,PlayableEntityKind.Cerberus,new NavPoint(-8,-9)));
        Assert.IsNull(setup.PlaceUnit(1,PlayableEntityKind.Cerberus,new NavPoint(2,-9)));
        using var routes=new UnityHostRouteService();
        var runtime=new PlayableRuntime(setup.Configuration(),90,startPaused:false);
        float end=Time.realtimeSinceStartup+50;
        try
        {
            while(!runtime.IsPrepared&&Time.realtimeSinceStartup<end){routes.Service(runtime,setup.Profile.NavigationRequestsPerFrame);yield return null;}
            Assert.True(runtime.IsPrepared,runtime.Latest.Failure);
            var actor=runtime.Latest.Entities.Single(e=>e.Owner==PlayableOwner.Player);
            var victim=runtime.Latest.Entities.Single(e=>e.Owner==PlayableOwner.Enemy);
            Assert.True(runtime.TrySubmit(new PlayableCommand(90,1,"player-1",order,new[]{actor.Id},new NavPoint(7,-9),targetId:order==PlayableCommandKind.Attack?victim.Id:0)).Accepted);
            bool dual = false;
            long firstMoveTick = -1;
            long firstDualTick = -1;
            // Eight simulated seconds allow the approach and hull alignment on this open lane.
            const int fireBudgetTicks = 240;
            while (Time.realtimeSinceStartup < end && !dual)
            {
                routes.Service(runtime, setup.Profile.NavigationRequestsPerFrame);
                var view = runtime.Latest;
                Assert.False(runtime.IsStopped, view.Failure);
                var unit = view.Entities.FirstOrDefault(e => e.Id == actor.Id);
                if (unit != null)
                {
                    if (firstMoveTick < 0 && unit.Position.X > actor.Position.X + .2) firstMoveTick = view.Tick;
                    dual = unit.Flames?.LeftLength > 0 && unit.Flames?.RightLength > 0;
                    if (dual) firstDualTick = view.Tick;
                }
                if (firstMoveTick >= 0)
                    Assert.LessOrEqual(view.Tick - firstMoveTick, fireBudgetTicks,
                        $"The Cerberus must reach dual-stream fire from the first observed movement. Tick {view.Tick}, " +
                        $"position ({unit?.Position.X}, {unit?.Position.Z}), heading {unit?.HullHeading}.");
                yield return null;
            }
            Assert.GreaterOrEqual(firstMoveTick, 0, "The human attack order must move through the threaded navigation host.");
            var terminal=runtime.Latest.Entities.FirstOrDefault(e=>e.Id==actor.Id);
            Assert.True(dual,$"Both plasma streams must acquire the target. Tick {runtime.Latest.Tick}, "+
                $"position ({terminal?.Position.X}, {terminal?.Position.Z}), heading {terminal?.HullHeading}, "+
                $"target {terminal?.TargetId}, movement {terminal?.NavigationOutcome}, "+
                $"streams {terminal?.Flames?.LeftLength}/{terminal?.Flames?.RightLength}.");
            TestContext.WriteLine($"{order}: both mounts fired {firstDualTick - firstMoveTick} ticks after moving.");
            runtime.RequestPause(true);
            while(!runtime.Latest.Paused && Time.realtimeSinceStartup<end)yield return null;
            Assert.True(runtime.Latest.Paused);
            var paused=runtime.Latest;
            yield return null;
            yield return null;
            Assert.AreEqual(paused.Tick,runtime.Latest.Tick);
            var pausedMounts=paused.Entities.Single(e=>e.Id==actor.Id).Flames.Value;
            Assert.AreEqual(pausedMounts,runtime.Latest.Entities.Single(e=>e.Id==actor.Id).Flames.Value);
        }
        finally{runtime.RequestStop();}
    }
}
