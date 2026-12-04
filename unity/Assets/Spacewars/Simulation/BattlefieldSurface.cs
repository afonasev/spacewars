using System;

namespace Spacewars.Simulation
{
    public static class BattlefieldSurface
    {
        public static NavLocation? Overhead(IPlayableTerrain map, NavPoint point)
        {
            if (!(map is ILayeredPlayableTerrain)) return null;
            var pieces = map is NereidaMap ice ? ice.VisibleSupports : map.Supports;
            double height = double.NegativeInfinity;
            NavLocation? result = null;
            foreach (var piece in pieces)
            {
                if (!piece.Contains(point) || piece.HeightAt(point) <= height) continue;
                var location = new NavLocation(point, piece.SurfaceId);
                if (!map.IsValidLocation(location, 0)) continue;
                height = piece.HeightAt(point);
                result = location;
            }
            return result;
        }

        public static int Layer(IPlayableTerrain map, string surface)
        {
            if (surface != null && map is ILayeredPlayableTerrain layered)
            {
                var surfaces = layered.LayeredNavigation.Surfaces;
                for (int i = 0; i < surfaces.Count; i++)
                    if (surfaces[i].Id == surface) return i;
            }
            return -1;
        }

        public static bool Free(PlayableProfile profile, NavGeometry geometry, NavPoint point,
            double radius, NavLocation? location)
        {
            var map = profile.AuthoredMap;
            if (location.HasValue && !location.Value.Position.Equals(point)) return false;
            if (map != null && !(location.HasValue ? map.IsValidLocation(location.Value,radius) : map.SupportsFootprint(point,radius)))
                return false;
            return geometry == null || geometry.IsFree(point,radius,Layer(map,location?.SurfaceId));
        }
    }
}
