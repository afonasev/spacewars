using System;
using System.Collections.Generic;
using System.Linq;

namespace Spacewars.Simulation
{
    internal static class TerrainObstacleClearance
    {
        // Navigation reserve around static terrain. Unit radius is applied by the caller.
        internal const double Gap = .25;

        internal static List<NavObstacle> MovementSolids(IEnumerable<NavObstacle> solids, double halfExtent, bool implicitSolidHeight = false)
        {
            var result = new List<NavObstacle>();
            foreach (var solid in solids)
            {
                // Coastline cuts, deck voids and wrapped arena boundaries already
                // delimit support. Only raised solid volumes receive a hull gap.
                bool raised = double.IsNaN(solid.Top) ? implicitSolidHeight : solid.Top > Math.Max(0, solid.Bottom);
                if (!raised)
                {
                    result.Add(solid);
                    continue;
                }

                var footprint = solid.Footprint;
                if (TryOffset(footprint, halfExtent, out var expanded))
                {
                    result.Add(new NavObstacle(expanded, solid.Bottom, solid.Top));
                    continue;
                }

                // A narrow concave pocket can close under expansion. Cover the
                // original polygon and its boundary separately in that case.
                result.Add(solid);
                var vertices = footprint.Vertices;
                for (int i = 0; i < vertices.Count; i++)
                {
                    var a = vertices[i];
                    var b = vertices[(i + 1) % vertices.Count];
                    AddPart(new[]
                    {
                        new NavPoint(a.X - Gap, a.Z - Gap), new NavPoint(a.X + Gap, a.Z - Gap),
                        new NavPoint(a.X + Gap, a.Z + Gap), new NavPoint(a.X - Gap, a.Z + Gap)
                    });
                    var shift = Outward(a, b);
                    AddPart(new[] { a, new NavPoint(a.X + Gap * shift.X, a.Z + Gap * shift.Z),
                        new NavPoint(b.X + Gap * shift.X, b.Z + Gap * shift.Z), b });
                }

                void AddPart(IEnumerable<NavPoint> part)
                {
                    var points = part.Select(p => Clamp(p, halfExtent)).Distinct().ToArray();
                    if (points.Length < 3 || Math.Abs(AreaTwice(points)) < 1e-8) return;
                    result.Add(new NavObstacle(new NavPolygon(points), solid.Bottom, solid.Top));
                }
            }
            return result;
        }

        private static bool TryOffset(NavPolygon polygon, double halfExtent, out NavPolygon result)
        {
            var vertices = polygon.Vertices;
            var ring = new List<NavPoint>();
            for (int i = 0; i < vertices.Count; i++)
            {
                var point = vertices[i];
                var incoming = Outward(vertices[(i + vertices.Count - 1) % vertices.Count], point);
                var outgoing = Outward(point, vertices[(i + 1) % vertices.Count]);
                double dot = incoming.X * outgoing.X + incoming.Z * outgoing.Z;
                if (dot <= -1 + 1e-8)
                {
                    result = null;
                    return false;
                }

                double turn = incoming.X * outgoing.Z - incoming.Z * outgoing.X;
                if (turn > 0 && dot < -.5)
                {
                    // An extra tangent caps acute convex corners without cutting
                    // inside the required clearance or adding a long miter spike.
                    double length = Math.Sqrt(2 + 2 * dot);
                    var middle = new NavPoint((incoming.X + outgoing.X) / length, (incoming.Z + outgoing.Z) / length);
                    AddCorner(point, incoming, middle);
                    AddCorner(point, middle, outgoing);
                }
                else AddCorner(point, incoming, outgoing);
            }

            void AddCorner(NavPoint point, NavPoint a, NavPoint b)
            {
                double scale = Gap / (1 + a.X * b.X + a.Z * b.Z);
                var corner = Clamp(new NavPoint(point.X + (a.X + b.X) * scale, point.Z + (a.Z + b.Z) * scale), halfExtent);
                if (ring.Count == 0 || !ring[ring.Count - 1].Equals(corner)) ring.Add(corner);
            }
            if (ring.Count > 1 && ring[ring.Count - 1].Equals(ring[0])) ring.RemoveAt(ring.Count - 1);
            try
            {
                var expanded = new NavPolygon(ring);
                result = expanded;
                return vertices.All(p => expanded.Contains(Clamp(p, halfExtent)));
            }
            catch (ArgumentException)
            {
                result = null;
                return false;
            }
        }

        private static NavPoint Outward(NavPoint a, NavPoint b)
        {
            double x = b.X - a.X, z = b.Z - a.Z;
            double length = Math.Sqrt(x * x + z * z);
            return new NavPoint(z / length, -x / length);
        }

        private static NavPoint Clamp(NavPoint p, double half) =>
            new NavPoint(Math.Max(-half, Math.Min(half, p.X)), Math.Max(-half, Math.Min(half, p.Z)));

        private static double AreaTwice(IReadOnlyList<NavPoint> points)
        {
            double sum = 0;
            for (int i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                sum += a.X * b.Z - b.X * a.Z;
            }
            return sum;
        }
    }
}
