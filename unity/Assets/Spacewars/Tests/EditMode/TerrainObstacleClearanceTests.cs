using NUnit.Framework;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class TerrainObstacleClearanceTests
    {
        [Test]
        public void SuspendedSolidBlocksTravelBelowItAndKeepsGapAroundItsProjection()
        {
            var footprint = new NavObstacle(-2, -2, 2, 2).Footprint;
            var suspended = new NavObstacle(footprint, bottom: 4, top: 6);
            var obstacles = TerrainObstacleClearance.MovementSolids(new[] { suspended }, 16);
            var geometry = new NavGeometry(16, obstacles.ToArray(), 1);
            const double radius = .6;
            double gap = TerrainObstacleClearance.Gap;

            Assert.False(geometry.IsFree(new NavPoint(0, 0), radius));
            Assert.False(geometry.SegmentFree(new NavPoint(-4, 0), new NavPoint(4, 0), radius));
            Assert.False(geometry.IsFree(new NavPoint(2 + radius + gap / 2, 0), radius));
            Assert.True(geometry.IsFree(new NavPoint(2 + radius + gap + .01, 0), radius));
            Assert.True(PlayableBallistics.TerrainLineClear(new BallisticPoint(-4, 1, 0), new BallisticPoint(4, 1, 0),
                0, new[] { suspended }, 1, _ => 0), "The movement reservation is not ballistic cover.");
        }
    }
}
