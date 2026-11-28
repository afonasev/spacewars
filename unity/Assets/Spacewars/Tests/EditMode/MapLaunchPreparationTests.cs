using System;
using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
namespace Spacewars.Tests.EditMode
{
    public sealed class MapLaunchPreparationTests
    {
        [Test]
        public void DetachedMapLookupUsesExactObservedSolidsAndCurrentVariant()
        {
            var budget = new NavigationRetentionBudget();
            var otherBudget = new NavigationRetentionBudget();
            var nativeBytes = RecastNative.sw_recast_allocation_bytes();
            var profile = PlayableProfile.Default.Navigation;
            var obstacle = new NavObstacle(0d, -3, 2, 3);
            var polygon = new NavObstacle(new NavObstacle(-8, 4, -6, 7).Footprint);
            var source = new NavGeometry(24, new[] { obstacle, polygon }, 7);
            Assert.True(budget.TryOpenScope(NavigationPreparationKind.Admission, 1, 0, out var scope));
            Assert.True(otherBudget.TryOpenScope(NavigationPreparationKind.Admission, 1, 0, out var foreignScope));
            using (scope)
            using (foreignScope)
            using (var cache = new RecastMapCache())
            {
                var reservation = scope.OwnedReservation();
                using var foundation = cache.Acquire(null, new NavGeometry(24, null, 1), profile, null, reservation);
                var first = NavGeometry.CopyOwned(source, reservation);
                var copy = NavGeometry.CopyOwned(source, reservation);
                var foreign = NavGeometry.CopyOwned(source, foreignScope.OwnedReservation());
                try
                {
                    using var original = cache.Acquire(null, first, profile, "held", reservation);
                    using var repeated = cache.Acquire(null, copy, profile, "held", reservation);
                    Assert.AreSame(original.Map, repeated.Map);
                    Assert.AreEqual(2, cache.ColdBuilds);
                    Assert.Throws<ArgumentException>(() => cache.Acquire(null, foreign, profile, "held", reservation));
                    void Miss(NavGeometry input, NavigationProfile terms, string hold)
                    {
                        using var result = cache.Acquire(null, input, terms, hold, reservation);
                        Assert.AreNotSame(original.Map, result.Map);
                    }
                    var negativeZero = BitConverter.Int64BitsToDouble(long.MinValue);
                    Miss(new NavGeometry(24, new[] { new NavObstacle(negativeZero, -3, 2, 3), polygon }, 7), profile, "held");
                    Miss(new NavGeometry(24, new[] { polygon, obstacle }, 7), profile, "held");
                    Miss(new NavGeometry(24, new[] { obstacle }, 7), profile, "held");
                    Miss(new NavGeometry(24, new[] { obstacle, new NavObstacle(polygon.Polygon, 0, 2) }, 7), profile, "held");
                    Miss(new NavGeometry(24, new[] { obstacle, polygon }, 8), profile, "held");
                    Miss(copy, profile, "other holder");
                    Miss(copy, profile.ForUnit(profile.Radius + .1, 4, 4.5), "held");
                }
                finally
                {
                    first.StorageRoot.ReleaseOwner();
                    copy.StorageRoot.ReleaseOwner();
                    foreign.StorageRoot.ReleaseOwner();
                }
            }
            Assert.AreEqual(nativeBytes, RecastNative.sw_recast_allocation_bytes());
            foreach (var ledger in new[] { budget, otherBudget })
            {
                Assert.Zero(ledger.PhysicalBytes);
                Assert.Zero(ledger.HeldBytes);
                Assert.Zero(ledger.ActiveScopes);
            }
        }

        [Test]
        public void PublicMapBindingPrecedesDetachedLookupForSavedGeometry()
        {
            var budget = new NavigationRetentionBudget();
            var other = new NavigationRetentionBudget();
            Assert.True(budget.TryOpenScope(NavigationPreparationKind.Admission, 1, 0, out var localScope));
            Assert.True(other.TryOpenScope(NavigationPreparationKind.Admission, 1, 0, out var foreignScope));
            using (localScope)
            using (foreignScope)
            using (var cache = new RecastMapCache())
            {
                var profile = PlayableProfile.Default.Navigation;
                var source = new NavGeometry(24, new[] { new NavObstacle(0, -3, 2, 3) }, 1);
                var reservation = localScope.OwnedReservation();
                using var original = cache.Acquire(null, source, profile, null, reservation);
                var negativeZero = BitConverter.Int64BitsToDouble(long.MinValue);
                var saved = new NavGeometry(24, new[] { new NavObstacle(negativeZero, -3, 2, 3) }, 1);
                var detached = NavGeometry.CopyOwned(saved, foreignScope.OwnedReservation());
                try
                {
                    // Existing public-map checkpoints use the canonical source binding.
                    // The public lookup does not retain the request's geometry.
                    using var restored = cache.Acquire(null, detached, profile, "held", reservation);
                    Assert.AreSame(original.Map, restored.Map);
                    Assert.AreEqual(1, cache.ColdBuilds);
                }
                finally { detached.StorageRoot.ReleaseOwner(); }
            }
            Assert.Zero(budget.PhysicalBytes);
            Assert.Zero(other.PhysicalBytes);
        }

        [TestCase(.00001)][TestCase(.000005)]
        public void ThinCliffFootprintIsValidInBothPolygonConstructionPaths(double halfWidth)
        {
            var bounds=new NavObstacle(-halfWidth,-1,halfWidth,1);
            var publicPolygon=bounds.Footprint;
            var budget=new NavigationRetentionBudget();
            Assert.True(budget.TryOpenScope(NavigationPreparationKind.Admission,1,1,out var scope));
            using(scope){
                var owned=NavPolygon.CreateOwned(publicPolygon.Vertices,scope.OwnedReservation());
                try{
                    CollectionAssert.AreEqual(publicPolygon.Vertices,owned.Vertices);
                    CollectionAssert.AreEqual(publicPolygon.Triangles,owned.Triangles);
                    Assert.True(owned.Contains(new NavPoint(0,0)));
                    Assert.False(owned.Contains(new NavPoint(halfWidth*2,0)));
                }finally{owned.StorageRoot.ReleaseOwner();scope.Discard();}
            }
            Assert.Zero(budget.PhysicalBytes);Assert.Zero(budget.HeldBytes);Assert.Zero(budget.ActiveScopes);
            Assert.Throws<ArgumentException>(()=>new NavPolygon(new[]{new NavPoint(0,0),new NavPoint(0,0),new NavPoint(1,1)}));
        }
        [Test] public void FarOutsideNullAreaWallsDoNotExpandBakeOrRemoveInteriorBlocker()
        {
            ulong maps=RecastNative.sw_recast_allocation_count();
            var geometry=new NavGeometry(16,new[]{new NavObstacle(1000,1000,1100,1100),new NavObstacle(-1,-3,1,3)},1);
            var input=RecastAuthorityGeometry.Prepare(null,geometry,new NavigationProfile());
            using(var map=new RecastNavigationMap(input))
            using(var query=map.Query(new NavLocation(new NavPoint(-6,0),NavLocation.FlatSurface),new NavLocation(new NavPoint(6,0),NavLocation.FlatSurface))){
                for(int i=0;i<1000&&query.Status==RecastQueryStatus.Pending;i++)query.Step(256);
                Assert.AreEqual(RecastQueryStatus.Full,query.Status);
                var points=query.CopyTypedRoute();Assert.Greater(points.Length,2,"The interior null-area prism must still cut the direct route");
                Assert.True(points.Any(p=>Math.Abs(p.Location.Position.Z)>3));
            }
            Assert.AreEqual(maps,RecastNative.sw_recast_allocation_count());
        }
        [Test] public void OwnedClippingRetainsExactGeometryAndReturnsCreditAfterRefusal()
        {
            var terrain=new CrimsonGroveMap();var empty=new NavGeometry(terrain.HalfExtent,null,terrain.Revision);var profile=new NavigationProfile();
            var expected=RecastAuthorityGeometry.Prepare(terrain,empty,profile);
            for(int refused=0;refused<=8;refused++){
                var budget=new NavigationRetentionBudget();int calls=0;int rejectAt=refused;
                Assert.True(budget.TryOpenScope(NavigationPreparationKind.Admission,1,1,out var scope));
                budget.AllocationAdmission=bytes=>++calls!=rejectAt;
                bool completed=false;
                using(scope){
                    try{
                        var r=scope.OwnedReservation();
                        using(NavStorageScratch.Reserve(r,RecastAuthorityGeometry.ScratchBound(terrain,empty,true))){
                            var actual=RecastAuthorityGeometry.PrepareOwned(terrain,empty,profile,null,r);
                            Assert.AreEqual(expected.Binding,actual.Binding);completed=true;
                        }
                    }catch(InvalidOperationException){Assert.Greater(refused,0);Assert.AreEqual(refused,calls);}
                    finally{scope.Discard();}
                }
                Assert.AreEqual(refused==0,completed);
                Assert.Zero(budget.PhysicalBytes);Assert.Zero(budget.HeldBytes);Assert.Zero(budget.ActiveScopes);
                Assert.LessOrEqual(budget.PeakRetainedBytes,LayeredNavigationScheduler.MaxRetainedBytes);
            }
        }
    }
}
