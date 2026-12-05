using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Presentation;
using Spacewars.Simulation;
namespace Spacewars.Tests.EditMode
{
    public sealed class WreckMechanicTests
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
        PlayableDomain domain;PlayableProfile profile;long sequence;UnityHostRouteService routeHost;
        object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(domain,args);
        PlayableSnapshot View()=>domain.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
        int Spawn(NavPoint p,PlayableEntityKind kind=PlayableEntityKind.Tank,PlayableOwner owner=PlayableOwner.Player)=>(int)Call("SpawnUnit",p,owner,kind);
        [SetUp] public void Setup(){profile=PlayableProfile.Default;domain=new PlayableDomain(profile,1,false);sequence=0;}
        [TearDown] public void Cleanup(){routeHost?.Dispose();domain?.DestroyOwnedNavigation();}
        void Recreate(PlayableProfileData data){domain.DestroyOwnedNavigation();profile=PlayableProfile.Create(data);domain=new PlayableDomain(profile,1,false);}
        PlayableCommandStatus Send(int id,PlayableCommandKind kind,NavPoint goal=default,int target=0)=>domain.Apply(new PlayableCommand(1,++sequence,"player-1",kind,new[]{id},goal,targetId:target),out _);
        void Deliver(){var nav=domain.Navigation;if(routeHost!=null){for(int i=0;i<20000&&nav.PendingCount>0;i++){routeHost.Service(new PlayableRouteBinding(domain.Geometry,profile,nav.Admission,nav.RoutePort),4);nav.ApplyResults();}Assert.Zero(nav.PendingCount,"Actual route service must finish the component request: "+routeHost.LastProjectionFailure);return;}while(nav.Requests.TryDequeue(out var request))nav.Answers.TryEnqueue(new NavigationAnswer(request,new SharedFlowRouter(request.Geometry,request.Profile).FindPath(request.Start,request.Goal)));nav.ApplyResults();}
        void Steps(int count){for(int i=0;i<count;i++){Deliver();domain.Step(1d/30d);}}
        [TestCase("lower",true)]
        [TestCase("upper",false)]
        public void WreckContactFollowsThePhysicalSurface(string moverSurface,bool crushed)
        {
            domain.DestroyOwnedNavigation();
            profile=PlayableProfile.Create(profile.CopyData(),new StackedRampQualificationMap());
            domain=new PlayableDomain(profile,1,false);
            var wreckPoint=new NavPoint(0,4);
            var start=new NavPoint(-3,4);
            var end=new NavPoint(3,4);
            int moverId=(int)Call("SpawnUnitCore",start,PlayableOwner.Player,PlayableEntityKind.Tank,
                true,(NavLocation?)new NavLocation(start,moverSurface));
            // The test map requires an explicit surface. Use an already-landed
            // wreck to exercise contact independently of the death-mark renderer.
            var wrecks=(System.Collections.Generic.Dictionary<int,PlayableWreckSnapshot>)
                typeof(PlayableDomain).GetField("wrecks",F).GetValue(domain);
            const int wreckId=1000;
            wrecks.Add(wreckId,new PlayableWreckSnapshot(wreckId,PlayableOwner.Player,PlayableEntityKind.Tank,
                wreckPoint,0,profile.TankCollisionRadius,0,0,1,0,0,0,60,90,physicalLayer:0));

            Assert.True(domain.Navigation.Crowd.TryGet(moverId,out var mover));
            typeof(NavUnit).GetProperty("Location").SetValue(mover,new NavLocation(end,moverSurface));
            typeof(NavUnit).GetProperty("Position").SetValue(mover,end);
            var units=(System.Collections.IDictionary)typeof(PlayableDomain).GetField("units",F).GetValue(domain);
            object unit=units[moverId];
            unit.GetType().GetField("PreviousPosition").SetValue(unit,start);
            unit.GetType().GetField("PreviousGroundLayer").SetValue(unit,moverSurface=="lower"?0:1);

            Call("CrushContactedWrecks");

            Assert.That(View().Wrecks.Single().DestroyedTick>=0,Is.EqualTo(crushed));
            Assert.That(mover.Position,Is.EqualTo(end));
        }

        [Test] public void GroundProjectileFindsLiveTargetBehindAnIntactWreck()
        {
            int dead=Spawn(default);
            Call("Damage",dead,int.MaxValue);
            int enemy=Spawn(new NavPoint(4,0),PlayableEntityKind.Tank,PlayableOwner.Enemy);
            int hit=(int)Call("FirstHitAtHeight",PlayableOwner.Player,new NavPoint(-4,0),new NavPoint(7,0),.05d,.5d,.5d);
            Assert.That(hit,Is.EqualTo(enemy));
            Assert.That(View().Wrecks.Single().DestroyedTick,Is.EqualTo(-1));
        }

        [Test] public void ReverseIdDeathsPublishCanonicalWreckOrderAndExactRestore()
        {
            int lower=Spawn(new NavPoint(-8,0)),higher=Spawn(new NavPoint(8,0));
            Assert.Less(lower,higher);
            Call("Damage",higher,int.MaxValue);Call("Damage",lower,int.MaxValue);
            var wrecks=View().Wrecks.Where(w=>w.Blocks(domain.Tick)).OrderBy(w=>w.Id).ToArray();
            Assert.AreEqual(2,wrecks.Length);
            Assert.That(domain.Geometry.Obstacles.Count(o=>o.CircleRadius>0),Is.Zero);
            AssertLifecycleRoundtrip();
        }

        [Test] public void RefusedLethalUnitHitPreservesWorldAndRetries()
        {
            int victim=Spawn(default);int mover=Spawn(new NavPoint(-10,0));Assert.AreEqual(PlayableCommandStatus.Applied,Send(mover,PlayableCommandKind.Move,new NavPoint(10,0)));
            var before=domain.CaptureWorldBytes(7,"lethal-refusal");var geometry=domain.Geometry;var budget=domain.Navigation.PhysicalHostBudget;
            long physical=budget.PhysicalBytes;int denied=0;
            bool Hit()=>(bool)Call("TryDamageWithOwner",victim,(double)int.MaxValue,0,(PlayableOwner?)PlayableOwner.Enemy,null,default(NavPoint),null,default(NavPoint));
            try
            {
                budget.AllocationAdmission=bytes=>{denied++;return false;};
                Assert.False(Hit(),"Refused live actor retirement must defer the lethal hit.");
            }
            finally{budget.AllocationAdmission=null;}
            Assert.Greater(denied,0);
            Assert.AreSame(geometry,domain.Geometry);Assert.AreEqual(physical,budget.PhysicalBytes);Assert.Zero(budget.HeldBytes);Assert.Zero(budget.ActiveScopes);
            CollectionAssert.AreEqual(before,domain.CaptureWorldBytes(7,"lethal-refusal"),"No health, kill, sound, intent or wreck fact changes on refusal");
            Assert.True(Hit());Assert.False(View().Entities.Any(e=>e.Id==victim));Assert.True(View().Wrecks.Single().Blocks(domain.Tick));Assert.True(domain.Geometry.IsFree(default,0));
            var saved=domain.CaptureWorldBytes(7,"lethal-refusal");var restored=PlayableDomain.RestoreWorldBytes(saved,profile,7,"lethal-refusal");try{CollectionAssert.AreEqual(saved,restored.CaptureWorldBytes(7,"lethal-refusal"));}finally{restored.DestroyOwnedNavigation();}
        }

        [Test] public void LethalProjectileRetainsItsHitOnRefusalAndConsumesItOnceOnRetry()
        {
            int victim=Spawn(default,PlayableEntityKind.Tank,PlayableOwner.Enemy);
            Call("Damage",victim,(int)View().Entities.Single(e=>e.Id==victim).Health-1);
            int gun=Spawn(new NavPoint(-6,0));
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(gun,PlayableCommandKind.Attack,target:victim));
            int refused=0;var budget=domain.Navigation.PhysicalHostBudget;
            try{
                budget.AllocationAdmission=bytes=>{
                    if(new System.Diagnostics.StackTrace(false).GetFrames().Any(f=>f.GetMethod().Name is "TryRemoveActor" or "TryRebuildGeometry")){refused++;return false;}return true;
                };
                for(int i=0;i<600&&refused==0;i++)Steps(1);
                Assert.Greater(refused,0,"An ordinary lethal projectile must reach wreck publication admission");
                Assert.AreEqual(1,View().Entities.Single(e=>e.Id==victim).Health);
                Assert.IsEmpty(View().Wrecks);Assert.True(View().Projectiles.Any(p=>p.OwnerId==gun&&p.TargetId==victim));
            }finally{budget.AllocationAdmission=null;}
            // Advance the retained impact itself, without allowing another shot or time step.
            Call("AdvanceProjectiles",1d/30d);
            Assert.False(View().Entities.Any(e=>e.Id==victim));Assert.AreEqual(1,View().Wrecks.Count(w=>w.Id==victim));
            Assert.False(View().Projectiles.Any(p=>p.OwnerId==gun&&p.TargetId==victim));
            var committed=domain.CaptureWorldBytes(7,"projectile-retry");Call("AdvanceProjectiles",0d);
            CollectionAssert.AreEqual(committed,domain.CaptureWorldBytes(7,"projectile-retry"),"Consumed impact cannot apply damage or destruction events twice");
            Assert.Zero(budget.HeldBytes);Assert.Zero(budget.ActiveScopes);
        }

        [Test] public void ShkvalBlastRefusalPreservesEveryVictimAndRetriesTheWholeImpactOnce()
        {
            var data=profile.CopyData();data.shkvalBlastRadius=3;data.shkvalMarkerStartRadius=3;Recreate(data);
            int neighbor=Spawn(new NavPoint(0,1.6),PlayableEntityKind.Explorer,PlayableOwner.Enemy);
            int victim=Spawn(default,PlayableEntityKind.Tank,PlayableOwner.Enemy);
            Call("Damage",victim,(int)View().Entities.Single(e=>e.Id==victim).Health-1);
            int gun=Spawn(new NavPoint(-6,0),PlayableEntityKind.Shkval);
            // An older wreck with a higher ID must not precede later lower-ID
            // prospective deaths when the whole blast publishes atomically.
            int older=Spawn(new NavPoint(12,12));Call("Damage",older,int.MaxValue);
            Assert.Greater(older,victim);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(gun,PlayableCommandKind.Attack,target:victim));
            for(int i=0;i<600&&!View().Projectiles.Any(p=>p.Kind==PlayableEntityKind.Shkval);i++)Steps(1);
            Assert.True(View().Projectiles.Any(p=>p.Kind==PlayableEntityKind.Shkval),"Actual weapon must launch the impact under test");
            int denied=0;byte[] before=null;var budget=domain.Navigation.PhysicalHostBudget;
            double health=View().Entities.Single(e=>e.Id==neighbor).ExactHealth.Value;
            try{
                budget.AllocationAdmission=bytes=>{
                    if(new System.Diagnostics.StackTrace(false).GetFrames().Any(f=>f.GetMethod().Name is "TryRemoveActor" or "TryRebuildGeometry")){denied++;return false;}return true;
                };
                for(int i=0;i<600&&denied==0;i++){
                    before=domain.CaptureWorldBytes(7,"blast-refusal");
                    Assert.DoesNotThrow(()=>Call("AdvanceProjectiles",1d/30d),"A refused blast must retain its entire impact rather than throwing after partial damage");
                }
                Assert.Greater(denied,0);CollectionAssert.AreEqual(before,domain.CaptureWorldBytes(7,"blast-refusal"),"Refusal cannot consume flight, health, kill, sound, impact or wreck facts");
                Assert.AreEqual(health,View().Entities.Single(e=>e.Id==neighbor).ExactHealth);Assert.AreEqual(1,View().Entities.Single(e=>e.Id==victim).Health);
                Assert.IsFalse(View().Sounds.Any(s=>s.ShkvalDamagedUnits.HasValue));
            }finally{budget.AllocationAdmission=null;}
            Call("AdvanceProjectiles",1d/30d);
            Assert.False(View().Entities.Any(e=>e.Id==victim));Assert.AreEqual(1,View().Wrecks.Count(w=>w.Id==victim));
            Assert.Less(View().Entities.Single(e=>e.Id==neighbor).ExactHealth,health,"The same physical blast must also hit the non-target neighbor");
            Assert.AreEqual(2,View().Sounds.Single(s=>s.ShkvalDamagedUnits.HasValue).ShkvalDamagedUnits);
            var observer=domain.PlayerSnapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
            Assert.AreEqual(2,observer.Sounds.Single(s=>s.ShkvalDamagedUnits.HasValue).ShkvalDamagedUnits,
                "The visible direct victim counts even after its navigation actor is removed.");
            Assert.False(View().Projectiles.Any(p=>p.OwnerId==gun));var committed=domain.CaptureWorldBytes(7,"blast-refusal");
            Call("AdvanceProjectiles",0d);CollectionAssert.AreEqual(committed,domain.CaptureWorldBytes(7,"blast-refusal"));
            var restored=PlayableDomain.RestoreWorldBytes(committed,profile,7,"blast-refusal");
            try{CollectionAssert.AreEqual(committed,restored.CaptureWorldBytes(7,"blast-refusal"));}finally{restored.DestroyOwnedNavigation();}
            Assert.Zero(budget.HeldBytes);Assert.Zero(budget.ActiveScopes);
        }

        private void AssertLifecycleRoundtrip()
        {
            var bytes=domain.CaptureWorldBytes(7,"wreck-lifecycle");var restored=PlayableDomain.RestoreWorldBytes(bytes,profile,7,"wreck-lifecycle");
            try{CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"wreck-lifecycle"));}finally{restored.DestroyOwnedNavigation();}
        }
        [Test] public void GroundWreckRemainsDecorativeDuringFlashAndExpiresOnCapturedTicks()
        {
            var data=profile.CopyData();data.unitWreckLifetimeSeconds=.2;data.wreckSinkSeconds=.2;Recreate(data);
            int id=Spawn(default);Call("Damage",id,int.MaxValue);var w=View().Wrecks.Single();
            Assert.True(w.Blocks(0));Assert.True(domain.Geometry.IsFree(default,0));Assert.Greater(w.RevealTick,w.DeathTick);
            Steps((int)w.SinkTick);Assert.True(View().Wrecks.Single().Blocks(domain.Tick));
            Steps((int)(w.ExpireTick-domain.Tick));Assert.IsEmpty(View().Wrecks);Assert.True(domain.Geometry.IsFree(default,0));
        }
        [TestCase(PlayableEntityKind.Tank)] [TestCase(PlayableEntityKind.Explorer)] [TestCase(PlayableEntityKind.Shkval)] [TestCase(PlayableEntityKind.Hawk)]
        public void WreckIsNeitherAnAutomaticNorAnExplicitAttackTarget(PlayableEntityKind weapon)
        {
            int dead=Spawn(default);Call("Damage",dead,int.MaxValue);int attacker=Spawn(new NavPoint(-6,0),weapon);
            Steps(20);Assert.True(View().Wrecks.Single().Blocks(domain.Tick));Assert.Zero(View().Entities.Single(e=>e.Id==attacker).TargetId);
            Assert.AreNotEqual(PlayableCommandStatus.Applied,Send(attacker,PlayableCommandKind.Attack,target:dead));
            Assert.Less(View().Wrecks.Single().DestroyedTick,0);
            Assert.True(domain.Geometry.IsFree(default,0));
        }
        [Test] public void FogHidesTheDecorativeWreckProjection()
        {
            var data=profile.CopyData();data.headquartersVisionRange=1;data.explorerVision=1;Recreate(data);
            int id=Spawn(default,PlayableEntityKind.Tank,PlayableOwner.Enemy);Call("Damage",id,int.MaxValue);
            var hidden=domain.PlayerSnapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7,PlayableOwner.Player);Assert.IsEmpty(hidden.Wrecks);Assert.True(domain.Geometry.IsFree(default,0));
            Spawn(new NavPoint(-6,0));var seen=domain.PlayerSnapshot(2,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7,PlayableOwner.Player);Assert.AreEqual(id,seen.Wrecks.Single().Id);
        }
        [Test] public void CurrentFormatRestorePreservesWreckChoicesAndRemainingLifecycleExactly()
        {
            int dead=Spawn(default);Call("Damage",dead,int.MaxValue);Steps(7);
            var bytes=domain.CaptureWorldBytes(7,"wreck-mechanic");var restored=PlayableDomain.RestoreWorldBytes(bytes,profile,7,"wreck-mechanic");
            try{CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"wreck-mechanic"));var a=View().Wrecks.Single();var b=restored.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7).Wrecks.Single();Assert.AreEqual(a.Variant,b.Variant);Assert.AreEqual(a.Burial,b.Burial);Assert.AreEqual(a.ExpireTick,b.ExpireTick);Assert.True(restored.Geometry.IsFree(a.Position,0));}finally{restored.DestroyOwnedNavigation();}
        }
        [Test] public void WreckAndActiveShkvalLaunchRestoreTogetherExactly()
        {
            int dead=Spawn(default);Call("Damage",dead,int.MaxValue);int gun=Spawn(new NavPoint(-6,0),PlayableEntityKind.Shkval);int enemy=Spawn(new NavPoint(5,4),PlayableEntityKind.Tank,PlayableOwner.Enemy);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(gun,PlayableCommandKind.Attack,target:enemy));
            for(int i=0;i<180&&!View().Projectiles.Any(p=>p.Kind==PlayableEntityKind.Shkval);i++)Steps(1);
            Assert.True(View().Projectiles.Any(p=>p.Kind==PlayableEntityKind.Shkval));Assert.NotNull(View().Entities.Single(e=>e.Id==gun).ShkvalCells);
            var bytes=domain.CaptureWorldBytes(7,"wreck-shkval");var restored=PlayableDomain.RestoreWorldBytes(bytes,profile,7,"wreck-shkval");
            try{CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"wreck-shkval"));var snapshot=restored.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);Assert.True(snapshot.Wrecks.Any(w=>w.Id==dead));Assert.NotNull(snapshot.Projectiles.First(p=>p.Kind==PlayableEntityKind.Shkval).Launch);}finally{restored.DestroyOwnedNavigation();}
        }
        [TestCase(PlayableEntityKind.Hawk)] [TestCase(PlayableEntityKind.Skat)] public void HawkChanceAndLandingOccupancyAreAuthoritative(PlayableEntityKind kind)
        {
            var data=profile.CopyData();data.hawkWreckChancePercent=100;data.skatWreckChancePercent=100;Recreate(data);int hawk=Spawn(default,kind);Call("Damage",hawk,int.MaxValue);var w=View().Wrecks.Single();Assert.True(w.HasGround);Assert.False(w.Blocks(domain.Tick));Steps((int)w.LandTick);Assert.True(View().Wrecks.Single().Blocks(domain.Tick));
            int second=Spawn(new NavPoint(5,0),kind);Spawn(new NavPoint(5,0));Call("Damage",second,int.MaxValue);Assert.False(View().Wrecks.Single(x=>x.Id==second).HasGround);
        }
        [TestCase(PlayableEntityKind.Hawk)] [TestCase(PlayableEntityKind.Skat)] public void OccupyingAHawkLandingSiteDuringFallAbortsToAnAirBurst(PlayableEntityKind kind)
        {
            var data=profile.CopyData();data.hawkWreckChancePercent=100;data.skatWreckChancePercent=100;Recreate(data);int hawk=Spawn(default,kind);Call("Damage",hawk,int.MaxValue);long landing=View().Wrecks.Single().LandTick;int neighbor=Spawn(default);
            Steps((int)landing);var w=View().Wrecks.Single();Assert.False(w.HasGround);Assert.False(w.Blocks(domain.Tick));Assert.AreEqual(landing,w.RevealTick);Assert.Greater(w.ExpireTick,landing);Assert.True(View().Entities.Any(e=>e.Id==neighbor));
        }
        [TestCase(0,100)] [TestCase(100,0)]
        public void RepairDroneChanceIsIndependentAndCurrentSaveRestoresFallExactly(int skatChance,int hawkChance)
        {
            var data=profile.CopyData();data.skatWreckChancePercent=skatChance;data.hawkWreckChancePercent=hawkChance;Recreate(data);
            int skat=Spawn(default,PlayableEntityKind.Skat),hawk=Spawn(new NavPoint(8,0),PlayableEntityKind.Hawk);
            Call("Damage",skat,int.MaxValue);Call("Damage",hawk,int.MaxValue);
            Assert.AreEqual(skatChance==100,View().Wrecks.Single(w=>w.Id==skat).HasGround);
            Assert.AreEqual(hawkChance==100,View().Wrecks.Single(w=>w.Id==hawk).HasGround);
            var bytes=domain.CaptureWorldBytes(7,"new-air-wrecks");var restored=PlayableDomain.RestoreWorldBytes(bytes,profile,7,"new-air-wrecks");
            try{CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"new-air-wrecks"));}finally{restored.DestroyOwnedNavigation();}
        }
        [TestCase(PlayableEntityKind.Cerberus)] [TestCase(PlayableEntityKind.Igla)]
        public void NewGroundVehiclesLeaveTheirOwnDecorativeWreck(PlayableEntityKind kind)
        {int id=Spawn(default,kind);Call("Damage",id,int.MaxValue);var w=View().Wrecks.Single();Assert.AreEqual(kind,w.Kind);Assert.True(w.Blocks(domain.Tick));Assert.True(domain.Geometry.IsFree(default,0));}
        [TestCase(false)]
        [TestCase(true)]
        public void MovingSkatUsesActualVelocityAndRechecksTheContactPoint(bool occupiedAtLanding)
        {
            var data=profile.CopyData();data.skatWreckChancePercent=100;Recreate(data);
            int id=Spawn(default,PlayableEntityKind.Skat);
            Send(id,PlayableCommandKind.Move,new NavPoint(25,12));
            Steps(45);
            var before=View().Entities.Single(e=>e.Id==id).Position;
            Steps(1);
            var origin=View().Entities.Single(e=>e.Id==id).Position;
            Call("Damage",id,int.MaxValue);
            var w=View().Wrecks.Single();
            Assert.True(w.HasGround);Assert.AreEqual(origin,w.DeathPosition);
            long ticks=w.LandTick-w.DeathTick;
            Assert.That(w.Position.X,Is.EqualTo(origin.X+(origin.X-before.X)*ticks).Within(1e-8));
            Assert.That(w.Position.Z,Is.EqualTo(origin.Z+(origin.Z-before.Z)*ticks).Within(1e-8));
            Assert.Greater(Math.Abs(w.Position.X-origin.X),w.Radius);
            Assert.AreEqual(origin,w.PositionAt(w.DeathTick));
            Steps((int)ticks/2);
            var packet=LanPacket.Encode(LanMessage.Frame,new LanOwnerFrame{Wrecks=new[]{w}});
            var remote=LanPacket.Decode<LanOwnerFrame>(packet).Wrecks.Single();
            Assert.AreEqual(w.DeathPosition,remote.DeathPosition);
            Assert.AreEqual(w.Position,remote.Position);
            Assert.AreEqual(w.PositionAt(domain.Tick),remote.PositionAt(domain.Tick));
            var bytes=domain.CaptureWorldBytes(7,"skat-mid-fall");
            var restored=PlayableDomain.RestoreWorldBytes(bytes,profile,7,"skat-mid-fall");
            try{
                CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"skat-mid-fall"));
                var mid=restored.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7).Wrecks.Single();
                Assert.AreEqual(w.DeathPosition,mid.DeathPosition);Assert.AreEqual(w.PositionAt(domain.Tick),mid.PositionAt(domain.Tick));
            }finally{restored.DestroyOwnedNavigation();}
            if(occupiedAtLanding)Spawn(w.Position);
            Steps((int)(w.LandTick-domain.Tick));
            var landed=View().Wrecks.Single();Assert.AreEqual(!occupiedAtLanding,landed.HasGround);
            Assert.AreEqual(w.Position,landed.Position);
            if(!occupiedAtLanding){Assert.True(domain.Geometry.IsFree(w.Position,0));Assert.True(domain.Geometry.IsFree(origin,0));}
        }
        [Test] public void LabControlsHaveMetadataAndValidateBurialRange()
        {
            Assert.AreEqual(1,profile.WreckSpawnProtectionSeconds);Assert.AreEqual(30,profile.UnitWreckLifetimeSeconds);Assert.AreEqual(2,profile.UnitDeathSmokeSeconds);Assert.AreEqual(30,profile.HawkWreckChancePercent);
            foreach(var field in PlayableProfileMetadata.WreckFields){Assert.True(NativeBalanceFields.Editable(field));Assert.IsNotEmpty(field.Label);Assert.IsNotEmpty(field.Description);Assert.IsNotEmpty(field.Unit);Assert.Greater(field.Step,0);var d=profile.CopyData();Assert.Throws<ArgumentOutOfRangeException>(()=>field.Write(d,field.Maximum+field.Step));}
            var data=profile.CopyData();data.wreckBurialMin=.5;data.wreckBurialMax=.1;Assert.Throws<ArgumentException>(()=>PlayableProfile.Create(data));
        }
    }
}
