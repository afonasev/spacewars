using System;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    // A short move can straddle a slit lost to Recast erosion. Try one local turn
    // around the first obstruction. Project still certifies and installs the whole spine.
    internal struct RecastGapConnector
    {
        private enum Phase { None, Direct, Approach, Exit, Found }
        private Phase phase;
        private int blocker, nextCorner;
        internal NavPoint Turn { get; private set; }
        internal bool HasTurn => nextCorner > 0;
        internal bool Pending => phase == Phase.Direct || phase == Phase.Approach || phase == Phase.Exit;
        internal bool Found => phase == Phase.Found;

        internal static RecastGapConnector Begin(NavigationRequest request)
        {
            var start = request.StartLocation.Value;
            var goal = request.GoalLocation.Value;
            // Only requests whose two local detour neighborhoods overlap are eligible.
            if (start.SurfaceId != goal.SurfaceId || start.Equals(goal) ||
                Distance(start.Position, goal.Position) > 2 * request.Profile.LocalDetourDistance)
                return default;
            return new RecastGapConnector { phase = Phase.Direct };
        }

        internal int Step(NavigationRequest request, IPlayableTerrain terrain, int budget, Func<bool> cancelled)
        {
            var start = request.StartLocation.Value;
            var goal = request.GoalLocation.Value;
            var geometry = request.Geometry;
            double radius = request.Profile.Radius;
            int used = 0;
            while (Pending && used < budget)
            {
                if (cancelled?.Invoke() == true) throw new OperationCanceledException();
                used++;
                if (phase == Phase.Direct)
                {
                    if (geometry.SegmentFree(start.Position, goal.Position, radius, out blocker))
                        phase = Traverses(terrain, start, goal, radius) ? Phase.Found : Phase.None;
                    else
                        phase = blocker >= 0 ? Phase.Approach : Phase.None;
                    continue;
                }

                if (phase == Phase.Approach)
                {
                    var obstacle = geometry.Obstacles[blocker];
                    // Half a raster cell provides clearance from a corner exactly at tangency.
                    double offset = radius + request.Profile.LocalGridCell / 2;
                    Turn = new NavPoint((nextCorner & 2) == 0 ? obstacle.MinX - offset : obstacle.MaxX + offset,
                        (nextCorner & 1) == 0 ? obstacle.MinZ - offset : obstacle.MaxZ + offset);
                    nextCorner++;
                    double excess = Distance(start.Position, Turn) + Distance(Turn, goal.Position) - Distance(start.Position, goal.Position);
                    if (excess <= request.Profile.LocalDetourDistance && geometry.SegmentFree(start.Position, Turn, radius) &&
                        Traverses(terrain, start, new NavLocation(Turn, start.SurfaceId), radius))
                    {
                        phase = Phase.Exit;
                        continue;
                    }
                }
                else
                {
                    var corner = new NavLocation(Turn, start.SurfaceId);
                    if (geometry.SegmentFree(Turn, goal.Position, radius) && Traverses(terrain, corner, goal, radius))
                    {
                        phase = Phase.Found;
                        continue;
                    }
                }
                phase = nextCorner == 4 ? Phase.None : Phase.Approach;
            }
            return used;
        }

        private static bool Traverses(IPlayableTerrain terrain, NavLocation from, NavLocation to, double radius)
            => terrain.TryTraverse(from, to.Position, radius, out var reached) && reached.Equals(to);

        private static double Distance(NavPoint a, NavPoint b)
        {
            double dx = b.X-a.X, dz = b.Z-a.Z;
            return Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
