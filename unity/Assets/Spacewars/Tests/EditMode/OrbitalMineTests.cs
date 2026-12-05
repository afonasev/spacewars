using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class OrbitalMineTests
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
        PlayableDomain domain;PlayableProfile profile;long sequence;
        object Call(string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(domain,args);
        PlayableSnapshot View(PlayableOwner owner=PlayableOwner.Player)=>domain.PlayerSnapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7,owner);
        int Spawn(NavPoint p,PlayableOwner owner=PlayableOwner.Player,PlayableEntityKind kind=PlayableEntityKind.Tank)=>(int)Call("SpawnUnit",p,owner,kind);
        PlayableCommandStatus Send(PlayableCommandKind kind,NavPoint point=default,int target=2)=>domain.Apply(new PlayableCommand(1,++sequence,"player-1",kind,null,point,targetId:target),out _);
        void Ready(){Call("AdvanceOrbital",30d);}
        [SetUp] public void Setup(){profile=PlayableProfile.Create(PlayableProfile.Default.CopyData(),new AiTestMap());domain=new PlayableDomain(profile,1,false);Call("CreditOrbital",(PlayableOwner?)PlayableOwner.Player,PlayableOwner.Enemy,250d);Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.ChooseOrbital));}
        [TearDown] public void Cleanup(){domain?.DestroyOwnedNavigation();}
        [TestCase("bridge/0","ice")]
        [TestCase("ice","bridge/0")]
        public void NereidaMineKeepsItsFloorThroughSaveContactAndExplosion(string chosen,string other)
        {
            domain.DestroyOwnedNavigation();
            domain=null;
            var map=new NereidaMap(new NereidaProfileData());
            profile=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            const int seed = 7;
            var lobby = new NativeLobbyConfiguration { Nereida = true, HasExplicitSeed = true, ExplicitSeed = seed };
            lobby.InitializeParticipants();
            var configuration = NativeLobbyMatch.Create(profile, lobby);
            domain = new PlayableDomain(profile, 1, configuration);
            const PlayableOwner hostile = PlayableOwner.Third;
            var point=map.Point(0,0,42);
            int SpawnOn(NavPoint at,PlayableOwner owner,string surface) =>
                (int)Call("SpawnUnitCore",at,owner,PlayableEntityKind.Tank,true,new NavLocation(at,surface));
            SpawnOn(map.Point(0,4,42),PlayableOwner.Player,chosen);
            int below=SpawnOn(point,hostile,other);
            Call("CreditOrbital",(PlayableOwner?)PlayableOwner.Player,hostile,250d);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.ChooseOrbital));
            var cast=new PlayableCommand(1,++sequence,"player-1",PlayableCommandKind.UseOrbital,null,point,targetId:2)
                .WithResolvedLocation(new NavLocation(point,chosen));
            Assert.AreEqual(PlayableCommandStatus.Applied,domain.Apply(cast,out var reason),reason);
            Call("AdvanceMines");
            Assert.AreEqual(chosen,View().Mines.Single().SurfaceId,"Passing on the other floor cannot trigger the mine");
            var bytes=domain.CaptureWorldBytes(seed, configuration.SourceIdentity);
            var restored=PlayableDomain.RestoreConfiguredWorldBytes(bytes, profile, seed, configuration.SourceIdentity, configuration);
            domain.DestroyOwnedNavigation();domain=restored;
            CollectionAssert.AreEqual(bytes,domain.CaptureWorldBytes(seed, configuration.SourceIdentity));
            var hp=View(hostile).Entities.Single(u=>u.Id==below).ExactHealth;
            SpawnOn(point,hostile,chosen);
            Call("AdvanceMines");
            Assert.IsEmpty(View().Mines);
            Assert.AreEqual(chosen,View().MineBlasts.Single().SurfaceId);
            Assert.AreEqual(hp,View(hostile).Entities.Single(u=>u.Id==below).ExactHealth);
        }

        [Test] public void InvalidPointSpendsNothingAndFourthRetiresOldestWithoutExplosion()
        {
            Spawn(new NavPoint(-10,0));Assert.AreEqual(PlayableCommandStatus.InvalidTarget,Send(PlayableCommandKind.UseOrbital,new NavPoint(80,80)));Assert.Zero(View().Orbital.Abilities.Single().Remaining);
            for(int i=0;i<4;i++){Ready();Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.UseOrbital,new NavPoint(-10,i*2)));}
            var view=View();Assert.AreEqual(3,view.Mines.Count);CollectionAssert.AreEqual(new[]{2,3,4},view.Mines.Select(m=>m.Id));Assert.Zero(view.MineBlasts.Count);Assert.AreEqual(30,view.Orbital.Abilities.Single().Remaining);
            Ready();Call("AdvanceOrbital",3600d);Assert.AreEqual(3,View().Mines.Count,"no lifetime expiry");
            Assert.AreEqual(view.Entities.Count,PlayableMapView.Marks(view).Count(mark=>mark.State==MapMarkState.Unit),"only units enter minimap marks");
        }
        [Test] public void VisionExtendsOwnerOnlyAndEnemyDoesNotReceiveHiddenMines()
        {
            var p=new NavPoint(-10,0);int scout=Spawn(p);Call("RefreshVision");var minePoint=new NavPoint(-20,0);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.UseOrbital,minePoint));
            Call("DamageWithOwner",scout,10000d,0,(PlayableOwner?)null);Call("RefreshVision");
            Assert.True(View().Vision.IsVisible(new NavPoint(-24.9,0)));Assert.False(View().Vision.IsVisible(new NavPoint(-25.1,0)));Assert.AreEqual(1,View().Mines.Count);Assert.Zero(View(PlayableOwner.Enemy).Mines.Count);
            var spectator=(PlayableSpectatorFrame)Call("SpectatorSnapshot",1L,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7);
            var own=spectator.Perspective(PlayableOwner.Player);var enemy=spectator.Perspective(PlayableOwner.Enemy);
            Assert.True(own.Vision.IsVisible(new NavPoint(-24.9,0)));
            Assert.AreEqual(minePoint,PlayableMapView.Marks(own,true).Single(m=>m.State==MapMarkState.OrbitalMine).Position);
            Assert.False(PlayableMapView.Marks(enemy,true).Any(m=>m.State==MapMarkState.OrbitalMine));
            Assert.False(PlayableMapView.Marks(own).Any(m=>m.State==MapMarkState.OrbitalMine));
            Spawn(new NavPoint(-20,3),PlayableOwner.Enemy);Call("RefreshVision");Assert.AreEqual(1,View(PlayableOwner.Enemy).Mines.Count);
        }
        [TestCase(PlayableEntityKind.Tank,20)][TestCase(PlayableEntityKind.Explorer,0)][TestCase(PlayableEntityKind.Shkval,0)]
        public void ContactDealsOnlyEightyToPrimaryAndFiftyToFriendlySplash(PlayableEntityKind kind,int remaining)
        {
            int friendly=Spawn(new NavPoint(-10,0));
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.UseOrbital,new NavPoint(-8,0)));
            int enemy=Spawn(new NavPoint(-8,0),PlayableOwner.Enemy,kind);Call("AdvanceMines");Call("RefreshVision");var view=View();
            Assert.Zero(view.Mines.Count);Assert.AreEqual(1,view.MineBlasts.Count);Assert.AreEqual(1.4,view.MineBlasts[0].Radius);
            Assert.AreEqual(remaining,view.Entities.SingleOrDefault(e=>e.Id==enemy)?.Health??0);Assert.AreEqual(50,view.Entities.Single(e=>e.Id==friendly).Health);
        }
        private void LoadMineBalance(NereidaMap map = null)
        {
            var path = Path.Combine(Path.GetTempPath(), "spacewars-mine-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new NativeBalanceStore(PlayableProfile.Default, Path.Combine(path, "profiles.json"),
                    authoring: false, startOnRelease: true);
                Assert.IsTrue(store.HasActive, store.Problem);
                store.Select(NativeBalanceStore.DefaultId, 31);
                domain.DestroyOwnedNavigation();
                domain = null;
                var data = store.Selected.CopyData();
                var hostile = PlayableOwner.Enemy;
                if (map == null)
                {
                    profile = PlayableProfile.Create(data, new AiTestMap());
                    domain = new PlayableDomain(profile, 1, false);
                }
                else
                {
                    profile = PlayableProfile.Create(data, map);
                    var lobby = new NativeLobbyConfiguration { Nereida = true, HasExplicitSeed = true, ExplicitSeed = 7 };
                    lobby.InitializeParticipants();
                    domain = new PlayableDomain(profile, 1, NativeLobbyMatch.Create(profile, lobby));
                    hostile = PlayableOwner.Third;
                }
                Call("CreditOrbital", (PlayableOwner?)PlayableOwner.Player, hostile, data.orbitalThreshold1);
                Assert.AreEqual(PlayableCommandStatus.Applied, Send(PlayableCommandKind.ChooseOrbital));
            }
            finally
            {
                if (Directory.Exists(path)) Directory.Delete(path, true);
            }
        }

        [Test]
        public void MineBalanceLeavesFullVeprAliveAndDeals65ToAdjacentGroundUnit()
        {
            LoadMineBalance();
            var point = new NavPoint(-8, 0);
            int nearby = Spawn(new NavPoint(-8, 2));
            Assert.AreEqual(PlayableCommandStatus.Applied, Send(PlayableCommandKind.UseOrbital, point));
            Assert.AreEqual(1.9, View().Mines.Single().BlastRadius);
            int vepr = Spawn(point, PlayableOwner.Enemy);
            Assert.AreEqual(110, View(PlayableOwner.Enemy).Entities.Single(u => u.Id == vepr).ExactHealth);

            Call("AdvanceMines");

            Assert.IsEmpty(View().Mines);
            Assert.AreEqual(1.9, View().MineBlasts.Single().Radius);
            Assert.AreEqual(5, View(PlayableOwner.Enemy).Entities.Single(u => u.Id == vepr).ExactHealth);
            Assert.AreEqual(45, View().Entities.Single(u => u.Id == nearby).ExactHealth);
        }

        [Test]
        public void MineBalanceChainsFromOneContactOnNereidaBridgeExactlyOnce()
        {
            var map = new NereidaMap(new NereidaProfileData());
            LoadMineBalance(map);
            var first = map.Point(0, 0, 42);
            var second = new NavPoint(first.X + 2.1, first.Z);
            const string surface = "bridge/0";
            int SpawnOnBridge(NavPoint point, PlayableOwner owner) =>
                (int)Call("SpawnUnitCore", point, owner, PlayableEntityKind.Tank, true, new NavLocation(point, surface));
            void PlaceOnBridge(NavPoint point)
            {
                var command = new PlayableCommand(1, ++sequence, "player-1", PlayableCommandKind.UseOrbital,
                    null, point, targetId: 2).WithResolvedLocation(new NavLocation(point, surface));
                Assert.AreEqual(PlayableCommandStatus.Applied, domain.Apply(command, out var reason), reason);
            }
            SpawnOnBridge(map.Point(0, 0, 46), PlayableOwner.Player);
            PlaceOnBridge(first);
            Call("AdvanceOrbital", View().Orbital.Abilities.Single().Remaining);
            PlaceOnBridge(second);
            CollectionAssert.AreEqual(new[] { first, second }, View().Mines.Select(m => m.Point));
            SpawnOnBridge(first, PlayableOwner.Third);

            Call("AdvanceMines");
            Assert.IsEmpty(View().Mines);
            CollectionAssert.AreEqual(new[] { first, second }, View().MineBlasts.Select(b => b.Point));
            Call("AdvanceMines");
            Assert.AreEqual(2, View().MineBlasts.Count);
        }

        [TestCase(PlayableEntityKind.Hawk, PlayableOwner.Enemy)]
        [TestCase(PlayableEntityKind.Skat, PlayableOwner.Player)]
        [TestCase(PlayableEntityKind.Leviathan, PlayableOwner.Enemy)]
        public void MineSplashSparesAircraftEvenInsideTheBlast(PlayableEntityKind kind, PlayableOwner owner)
        {
            LoadMineBalance();
            var point = new NavPoint(-8, 0);
            Spawn(new NavPoint(-12, 0));
            Assert.AreEqual(PlayableCommandStatus.Applied, Send(PlayableCommandKind.UseOrbital, point));
            int aircraft = Spawn(point, owner, kind);
            var units = (IDictionary)typeof(PlayableDomain).GetField("units", F).GetValue(domain);
            var unit = units[aircraft];
            var air = unit.GetType().GetField("Air", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(unit);
            air.GetType().GetField("Height").SetValue(air, 0.1d);
            double? before = View(owner).Entities.Single(u => u.Id == aircraft).ExactHealth;
            var bodies = (BallisticBody[])Call("BallisticBodies", null, 0d);
            var target = bodies.Single(b => b.Id == aircraft);
            Assert.IsTrue(PlayableBallistics.BlastHits(new BallisticPoint(point.X, 0.07, point.Z), 1.9, target,
                Array.Empty<NavObstacle>(), 0, bodies), "The aircraft must be within the ordinary blast geometry.");

            Call("AdvanceMines");
            Assert.AreEqual(1, View().Mines.Count);
            Spawn(point, PlayableOwner.Enemy);
            Call("AdvanceMines");

            Assert.AreEqual(1, View().MineBlasts.Count);
            Assert.AreEqual(before, View(owner).Entities.Single(u => u.Id == aircraft).ExactHealth);
        }

        [Test] public void LethalBlastNotifiesVictimAndMineOwnerWithoutGrantingVisionOrLeakingTargets()
        {
            Spawn(new NavPoint(-10,0));
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.UseOrbital,new NavPoint(-8,0)));
            int enemy=Spawn(new NavPoint(-8,0),PlayableOwner.Enemy,PlayableEntityKind.Explorer);
            Call("AdvanceMines");Call("RefreshVision");
            var own=View();var victim=View(PlayableOwner.Enemy);
            Assert.False(victim.Entities.Any(u=>u.Id==enemy));
            var hit=victim.MatchEvents.Single(e=>e.Kind==MatchEventKind.MineHit);var trigger=own.MatchEvents.Single(e=>e.Kind==MatchEventKind.MineTriggered);
            Assert.Greater(hit.CauseId,0);Assert.AreEqual(trigger.CauseId,hit.CauseId);Assert.AreEqual(trigger.Point,hit.Point);
            Assert.AreEqual(PlayableOwner.Enemy,hit.Owner);Assert.False(own.MatchEvents.Any(e=>e.Owner!=PlayableOwner.Player));
            // main now includes the separately approved lingering-vision feature.
            // The notification itself must preserve whichever visibility that feature supplies.
            bool visible=victim.Vision.IsVisible(new NavPoint(-8,0));
            new Spacewars.Presentation.NativeMatchNotifications().Update(victim,false,0,profile);
            Assert.AreEqual(visible,victim.Vision.IsVisible(new NavPoint(-8,0)),"Notifications cannot alter existing vision");
        }
        [Test] public void FriendlyContactDoesNotTriggerAndAreaDamageChainsEachMineOnce()
        {
            int friendly=Spawn(new NavPoint(-10,0));
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.UseOrbital,new NavPoint(-10,0)));Call("AdvanceMines");Assert.AreEqual(1,View().Mines.Count);
            Ready();Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.UseOrbital,new NavPoint(-9,0)));
            Call("MarkMinesForAreaDamage",new BallisticPoint(-10,.1,0),.1d);Call("AdvanceMines");Call("RefreshVision");
            Assert.Zero(View().Mines.Count);Assert.AreEqual(2,domain.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7).MineBlasts.Count);Assert.False(View().Entities.Any(e=>e.Id==friendly));
            Call("AdvanceMines");Assert.AreEqual(2,domain.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7).MineBlasts.Count,"no repeat damage/effects");
        }
        [Test] public void CurrentSavePreservesOrderVisionAndEveryContinuationTick()
        {
            Spawn(new NavPoint(-10,0));Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.UseOrbital,new NavPoint(-10,0)));
            var bytes=domain.CaptureWorldBytes(7,"mine-current");var restored=PlayableDomain.RestoreWorldBytes(bytes,profile,7,"mine-current");
            try{CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"mine-current"));for(int i=0;i<3;i++){domain.Step(1d/30);restored.Step(1d/30);CollectionAssert.AreEqual(domain.CaptureWorldBytes(7,"mine-current"),restored.CaptureWorldBytes(7,"mine-current"),"continuation "+i);}}
            finally{restored.DestroyOwnedNavigation();}
        }
        [Test] public void RefusedChainPreservesHealthEffectsAndMineStateThenRetries()
        {
            Spawn(new NavPoint(-10,0));Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.UseOrbital,new NavPoint(-10,0)));Ready();Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.UseOrbital,new NavPoint(-9,0)));
            Call("MarkMinesForAreaDamage",new BallisticPoint(-10,.1,0),.1d);var before=domain.CaptureWorldBytes(7,"mine-refusal");var budget=domain.Navigation.PhysicalHostBudget;int denied=0;
            try{budget.AllocationAdmission=bytes=>{denied++;return false;};Call("AdvanceMines");Assert.Greater(denied,0);}
            finally{budget.AllocationAdmission=null;}
            CollectionAssert.AreEqual(before,domain.CaptureWorldBytes(7,"mine-refusal"));
            Call("AdvanceMines");Assert.Zero(View().Mines.Count);Assert.AreEqual(2,domain.Snapshot(1,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7).MineBlasts.Count);
            var bytes=domain.CaptureWorldBytes(7,"mine-refusal");var restored=PlayableDomain.RestoreWorldBytes(bytes,profile,7,"mine-refusal");try{CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"mine-refusal"));}finally{restored.DestroyOwnedNavigation();}
        }
        [Test] public void EnemyClearanceRejectsPlacementWithoutSpendingCooldown()
        {
            var enemy = new NavPoint(-8,0);
            Spawn(new NavPoint(-10,0));
            Spawn(enemy,PlayableOwner.Enemy);
            foreach(var point in new[]{enemy,new NavPoint(-12,0)})
                Assert.AreEqual(PlayableCommandStatus.InvalidTarget,Send(PlayableCommandKind.UseOrbital,point));
            Assert.Zero(View().Orbital.Abilities.Single().Remaining);
            Assert.Zero(View().Orbital.CommonRemaining);
            Assert.IsEmpty(View().Mines);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(PlayableCommandKind.UseOrbital,new NavPoint(-16,0)));

            var origin = new NavPoint(0,0);
            var radius = profile.MineEnemyClearanceRadius;
            Assert.AreEqual(7.2,radius,1e-9);
            Assert.True(OrbitalMinePlacement.Blocks(profile,new NavPoint(0,radius),origin,null));
            Assert.False(OrbitalMinePlacement.Blocks(profile,new NavPoint(0,radius+.01),origin,null));
        }

        [Test] public void CustomEnemyClearanceSurvivesWorldRestore()
        {
            var data=profile.CopyData();
            data.orbitalMineEnemyClearanceTankBodies=6;
            var custom=PlayableProfile.Create(data,profile.AuthoredMap);
            var source=new PlayableDomain(custom,1,false);
            PlayableDomain restored=null;
            try
            {
                var bytes=source.CaptureWorldBytes(7,"mine-clearance");
                restored=PlayableDomain.RestoreWorldBytes(bytes,custom,7,"mine-clearance");
                CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"mine-clearance"));
                Assert.Throws<ArgumentException>(()=>PlayableDomain.RestoreWorldBytes(bytes,profile,7,"mine-clearance"));
            }
            finally
            {
                restored?.DestroyOwnedNavigation();
                source.DestroyOwnedNavigation();
            }
        }

        [Test] public void FractionalCapacityRejectedAndMineRadiusIsIndependent()
        {
            var data=profile.CopyData();data.orbitalMineCapacity=2.5;Assert.Throws<ArgumentException>(()=>PlayableProfile.Create(data));data.orbitalMineCapacity=3;data.shkvalBlastRadius=.7;
            var edited=PlayableProfile.Create(data);Assert.AreEqual(1.4,edited.CopyData().orbitalMineBlastRadius);Assert.AreEqual(.7,edited.ShkvalBlastRadius);
        }
    }
}
