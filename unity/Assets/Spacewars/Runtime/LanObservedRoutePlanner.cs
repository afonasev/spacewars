using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal static class LanObservedRoutePlanner
    {
        internal const int MaximumParts = 512;

        internal static LanRoutePart[] Build(LanRouteBinding binding, PlayableSnapshot observation, Func<bool> cancelled)
        {
            if (cancelled?.Invoke() == true) throw new OperationCanceledException();
            if (binding.Generation != observation.Generation || binding.Seat != (int)observation.Owner ||
                observation.ActiveProfile is not PlayableProfile profile) return Array.Empty<LanRoutePart>();
            var unit = observation.Entities.FirstOrDefault(actor => actor.Id == binding.Unit &&
                actor.Owner == observation.Owner && actor.Health > 0);
            if (unit == null) return Array.Empty<LanRoutePart>();

            double speed = PlayableUnitRules.Speed(profile, unit);
            double radius = PlayableUnitRules.Radius(profile, unit.Kind);
            var terrain = profile.AuthoredMap;
            bool partition = PartitionNavigationProvider.SupportsTerrain(terrain) && terrain is not IRecastPhysicalTerrain;
            NavLocation? LocatePartition(NavPoint point) =>
                terrain.TryLocate(point, radius, out var location) ? location : (NavLocation?)null;
            bool aircraft = PlayableUnitRules.Aircraft(unit.Kind);
            IEnumerable<NavLocation> route = new[]{binding.Destination};
            if (!aircraft)
            {
                var obstacles = new List<NavObstacle>(PlayableMap.StaticObstacles(profile));
                foreach (var building in observation.Buildings.Where(row => row.Health > 0 && row.Phase != ConstructionPhase.Pending))
                {
                    double buildingRadius = TerritoryRules.Radius(profile, building.Kind);
                    obstacles.Add(new NavObstacle(building.Position.X - buildingRadius, building.Position.Z - buildingRadius,
                        building.Position.X + buildingRadius, building.Position.Z + buildingRadius));
                }
                obstacles.AddRange(observation.Wrecks.Where(wreck => wreck.Blocks(observation.Tick))
                    .Select(wreck => new NavObstacle(wreck.Position, wreck.Radius, wreck.PhysicalLayer)));
                var geometry = new NavGeometry(profile.ArenaHalfExtent, obstacles.ToArray(), 1);
                var mobility = profile.Navigation.ForUnit(radius, speed,
                    PlayableUnitRules.Turn(profile, unit.Kind));
                using var map = new RecastNavigationMap(RecastAuthorityGeometry.Prepare(profile.AuthoredMap, geometry, mobility, cancelled), cancelled);
                using var query = map.Query(binding.Origin, binding.Destination);
                while (query.Status == RecastQueryStatus.Pending)
                {
                    if (cancelled?.Invoke() == true) throw new OperationCanceledException();
                    query.Step(256);
                }
                if (query.Status != RecastQueryStatus.Full) return Array.Empty<LanRoutePart>();
                // Recast emits both sides of a seam at the same XZ. A partition
                // motor chooses a unique support at that point. Keep the XZ path
                // and name its canonical supports before applying the horizon.
                route = query.CopyTypedRoute().Select(point => partition
                    ? LocatePartition(point.Location.Position) ?? point.Location : point.Location)
                    .Append(binding.Destination).ToArray();
            }
            return Slice(binding, route, speed * LanRouteProgress.HorizonSeconds, cancelled,
                partition && !aircraft ? LocatePartition : null);
        }

        private static LanRoutePart[] Slice(LanRouteBinding binding, IEnumerable<NavLocation> route, double maximumLength, Func<bool> cancelled, Func<NavPoint, NavLocation?> locateCut)
        {
            var result = new List<LanRoutePart>();
            var piece = new List<NavLocation>();
            var start = binding.Origin;
            var cursor = start;
            double distance = 0;
            void Complete(bool final)
            {
                result.Add(new LanRoutePart { Binding = binding, Number = result.Count + 1, Start = start,
                    Points = piece.ToArray(), Last = final });
                start = cursor;
                piece.Clear();
                distance = 0;
            }

            foreach (var target in route)
            {
                if (cancelled?.Invoke() == true) throw new OperationCanceledException();
                if (result.Count >= MaximumParts) return Array.Empty<LanRoutePart>();
                if (cursor.Equals(target)) continue;
                double gap = LayeredNavigationProvider.Distance(cursor.Position, target.Position);
                while (gap + distance > maximumLength + 1e-7)
                {
                    if (result.Count >= MaximumParts || locateCut == null && cursor.SurfaceId != target.SurfaceId)
                        return Array.Empty<LanRoutePart>();
                    double ratio = (maximumLength - distance) / gap;
                    if (ratio > 1e-8)
                    {
                        var point = new NavPoint(cursor.Position.X + (target.Position.X - cursor.Position.X) * ratio,
                            cursor.Position.Z + (target.Position.Z - cursor.Position.Z) * ratio);
                        var cut = locateCut == null ? new NavLocation(point, cursor.SurfaceId) : locateCut(point);
                        if (!cut.HasValue) return Array.Empty<LanRoutePart>();
                        cursor = cut.Value;
                        piece.Add(cursor);
                    }
                    Complete(false);
                    gap = LayeredNavigationProvider.Distance(cursor.Position, target.Position);
                }
                if (piece.Count == LanRouteProgress.MaximumPoints) Complete(false);
                piece.Add(target);
                cursor = target;
                distance += gap;
                if (cursor.Equals(binding.Destination))
                {
                    Complete(true);
                    return result.ToArray();
                }
            }
            return Array.Empty<LanRoutePart>();
        }
    }
}
