using System;
using System.Collections.Generic;
using System.Linq;

namespace Spacewars.Simulation
{
    // The backend link joins rasterized landings. Its executable path is a
    // sweep on the connector support between two coincident surface changes.
    internal sealed class RecastPhysicalConnector
    {
        internal readonly NavLayerPortal Backend, Entry, Exit;
        internal string Surface => Backend.Id;
        internal IEnumerable<NavLayerPortal> Portals => new[] { Backend, Entry, Exit };

        internal RecastPhysicalConnector(string id, NavLocation from, NavLocation to, NavTraversalArea corridor)
        {
            var connectorFrom = new NavLocation(from.Position, id);
            var connectorTo = new NavLocation(to.Position, id);
            Backend = Portal(id, from, to, LayeredNavigationProvider.Distance(from.Position, to.Position));
            Entry = Portal(id + "-entry", from, connectorFrom, 1);
            Exit = Portal(id + "-exit", connectorTo, to, 1);

            NavLayerPortal Portal(string name, NavLocation a, NavLocation b, double cost)
                => new NavLayerPortal(name, a, b, NavPortalDirection.Both, true, cost, corridor, new[] { "ground" });
        }

        internal NavPoint Axis => new NavPoint(Backend.Exit.Position.X - Backend.Entry.Position.X,
            Backend.Exit.Position.Z - Backend.Entry.Position.Z);

        internal IReadOnlyList<NavTypedLeg> Expand(bool forward)
        {
            var start = forward ? Entry : Exit;
            var end = forward ? Exit : Entry;
            var from = forward ? start.Exit : start.Entry;
            var to = forward ? end.Entry : end.Exit;
            return new[] {
                new NavTypedLeg(forward ? start.Entry : start.Exit, from, start.TraversalCost, NavTypedLegKind.Portal, start.Id),
                new NavTypedLeg(from, to, Backend.TraversalCost, NavTypedLegKind.Surface, null),
                new NavTypedLeg(to, forward ? end.Exit : end.Entry, end.TraversalCost, NavTypedLegKind.Portal, end.Id)
            };
        }
    }

    internal sealed class RecastPhysicalConnectors
    {
        private readonly LayeredNavigationProvider provider;
        private readonly Dictionary<string, MapSupport[]> supports;
        private readonly Dictionary<string, RecastPhysicalConnector> connectors;
        private readonly Dictionary<string, (NavLayerPortal Portal, NavPoint Axis)> seams;

        internal RecastPhysicalConnectors(IPlayableTerrain terrain, LayeredNavigationProvider provider,
            IEnumerable<RecastPhysicalConnector> connectors)
        {
            this.provider = provider;
            supports = terrain.Supports.GroupBy(piece => piece.SurfaceId).ToDictionary(group => group.Key, group => group.ToArray());
            this.connectors = connectors.ToDictionary(link => link.Surface);
            seams = new Dictionary<string, (NavLayerPortal, NavPoint)>();
            foreach (var connector in this.connectors.Values)
            {
                seams.Add(connector.Entry.Id, (connector.Entry, connector.Axis));
                seams.Add(connector.Exit.Id, (connector.Exit, connector.Axis));
                foreach (var seam in new[] { connector.Entry, connector.Exit })
                    if (!SameHeight(seam.Entry, seam.Exit)) throw new ArgumentException("A physical connector seam must have continuous support.");
            }
        }

        internal bool NativePortal(string id) => connectors.ContainsKey(id);
        internal bool ConnectorSurface(string surface) => connectors.ContainsKey(surface);
        internal IReadOnlyList<NavTypedLeg> ExpandPortal(string id, bool forward) => connectors[id].Expand(forward);
        internal MapSupport SupportAt(NavLocation location)
        {
            if (location.SurfaceId == null || !supports.TryGetValue(location.SurfaceId, out var pieces)) return null;
            foreach (var piece in pieces)
                if (piece.Contains(location.Position)) return piece;
            return null;
        }

        internal NavLocation NativeEndpoint(NavLocation location, NavLocation other)
        {
            if (!connectors.TryGetValue(location.SurfaceId, out var connector)) return location;
            var a = connector.Backend.Entry;
            var b = connector.Backend.Exit;
            if (other.SurfaceId == a.SurfaceId) return a;
            if (other.SurfaceId == b.SurfaceId) return b;
            return LayeredNavigationProvider.Distance(location.Position, a.Position) <=
                LayeredNavigationProvider.Distance(location.Position, b.Position) ? a : b;
        }

        internal IReadOnlyList<NavTypedLeg> NativeAttachment(NavLocation from, NavLocation to)
        {
            if (from.Equals(to)) return Array.Empty<NavTypedLeg>();
            if (RecastLayerTrace.Try(provider, from, to, Clearance(0), out var legs)) return legs;
            throw new ArgumentException("No continuous physical support to the native attachment.");
        }

        private static NavClearanceProfile Clearance(double radius) => new NavClearanceProfile("ground", 1, "ground", 0, radius);
        private bool SameHeight(NavLocation a, NavLocation b)
        {
            var from = SupportAt(a);
            var to = SupportAt(b);
            return from != null && to != null && Math.Abs(from.HeightAt(a.Position) - to.HeightAt(b.Position)) <= 1e-9;
        }

        internal bool Traverse(NavLocation from, NavPoint to, double radius, NavTypedRoute route, int cursor,
            Action<NavTypedLeg> emit, out NavLocation reached)
        {
            reached = default;
            var at = from;
            var clearance = Clearance(radius);
            if (route != null)
            {
                for (int i = cursor; i < route.Legs.Count; i++)
                {
                    var leg = route.Legs[i];
                    if (leg.Kind != NavTypedLegKind.Portal) continue;
                    // A clearance probe can start at the prospective location
                    // returned by the first sweep, using the published cursor
                    // before its portal is consumed. The owned replay still
                    // emits and validates the actual ordered crossings.
                    if (emit == null && at.Equals(from) && leg.To.SurfaceId == at.SurfaceId) continue;
                    if (leg.From.SurfaceId != at.SurfaceId || !TryCross(at, to, clearance, leg, out var edge, out var next)) break;
                    EmitSurface(at, edge);
                    emit?.Invoke(new NavTypedLeg(edge, next, leg.Cost, NavTypedLegKind.Portal, leg.PortalId));
                    at = next;
                }
            }
            var end = new NavLocation(to, at.SurfaceId);
            if (!provider.CanSweep(at, end, clearance)) return false;
            EmitSurface(at, end);
            reached = end;
            return true;

            void EmitSurface(NavLocation a, NavLocation b)
                => emit?.Invoke(new NavTypedLeg(a, b, LayeredNavigationProvider.Distance(a.Position, b.Position) *
                    provider.SurfaceCost(a.SurfaceId), NavTypedLegKind.Surface, null));
        }

        private bool TryCross(NavLocation from, NavPoint to, NavClearanceProfile clearance, NavTypedLeg leg,
            out NavLocation edge, out NavLocation landing)
        {
            edge = landing = default;
            if (!seams.TryGetValue(leg.PortalId, out var seam)) return false;
            bool forward = leg.From.Equals(seam.Portal.Entry) && leg.To.Equals(seam.Portal.Exit);
            if (!forward && (!leg.From.Equals(seam.Portal.Exit) || !leg.To.Equals(seam.Portal.Entry))) return false;
            var anchor = leg.From.Position;
            var axis = seam.Axis;
            double a = Station(from.Position), b = Station(to);
            // A completed motor chord can end a few ulps short of the authored
            // plane. Keep the real XZ and prove both supports at that point.
            if (Math.Abs(a) <= 1e-9) a=0;
            if (Math.Abs(b) <= 1e-9) b=0;
            if (b < Math.Max(0,a) || a > 0 && a == b) return false;
            // A local motor may already be inside the shared landing. It can
            // finish the accepted crossing there if both floors still coincide.
            double fraction = a >= 0 ? 0 : -a / (b - a);
            var point = new NavPoint(from.Position.X + (to.X - from.Position.X)*fraction,
                from.Position.Z + (to.Z - from.Position.Z)*fraction);
            edge = new NavLocation(point, from.SurfaceId);
            landing = new NavLocation(point, leg.To.SurfaceId);
            return seam.Portal.Corridor.Contains(point, clearance.Radius) && SameHeight(edge, landing) &&
                provider.CanSweep(from, edge, clearance) && provider.IsValid(landing, clearance);

            double Station(NavPoint p)
                => ((p.X - anchor.X)*axis.X + (p.Z - anchor.Z)*axis.Z) * (forward ? 1 : -1);
        }

        internal bool TraceOwned(NavLocation from, NavPoint to, double radius, ILayeredNavigationProvider canonical,
            NavTypedRoute route, int cursor, INavStorageReservation reservation, out NavLocation reached,
            out IReadOnlyList<NavTypedLeg> trace)
        {
            trace = null;
            var list = NavPagedList<NavTypedLeg>.Create(reservation.TryReserve, pageSize: NavTypedLeg.TracePageSlots);
            try
            {
                if (!Traverse(from, to, radius, route, cursor, Add, out reached)) return false;
                list.Seal();
                trace = list;
                list = null;
                return true;
            }
            finally { list?.Release(); }

            void Add(NavTypedLeg leg)
            {
                var owned = NavTypedLeg.CreateOwned(leg.From, leg.To, leg.Cost, leg.Kind, leg.PortalId, reservation, canonical);
                try { list.Add(owned); }
                finally { owned.ReleaseStorage(); }
            }
        }

        internal static LayeredNavigationProvider WithGeometry(LayeredNavigationProvider provider, NavGeometry geometry, string hold)
        {
            double extent = provider.Surfaces[0].Area.HalfExtent;
            if (geometry == null || geometry.HalfExtent != extent) throw new ArgumentException("Physical provider geometry mismatch.");
            if (geometry.Obstacles.Count == 0 && hold == null && geometry.Revision == provider.TopologyRevision) return provider;
            string binding = NavContract.Digest(w => {
                w.Write(provider.Binding);w.Write(geometry.Revision);w.Write(hold??"");w.Write(geometry.Obstacles.Count);
                foreach (var o in geometry.Obstacles) {
                    w.Write(o.MinX);w.Write(o.MinZ);w.Write(o.MaxX);w.Write(o.MaxZ);w.Write(o.CircleRadius);w.Write(o.PhysicalLayer);
                    w.Write(o.Bottom);w.Write(o.Top);w.Write(o.Polygon!=null);if(o.Polygon!=null)NavContract.Polygon(w,o.Polygon);
                }
            });
            bool Applies(NavObstacle obstacle, string surface) => obstacle.PhysicalLayer < 0 ||
                obstacle.PhysicalLayer < provider.Surfaces.Count && provider.Surfaces[obstacle.PhysicalLayer].Id == surface;
            var surfaces = provider.Surfaces.Select(s => new NavLayerSurface(s.Id, s.CombatFamily, s.Height, s.DistanceCost,
                new NavTraversalArea(s.Area.Boundary, extent, s.Area.Blockers.Concat(geometry.Obstacles.Where(o => Applies(o,s.Id))))));
            var portals = provider.Portals.Select(p => new NavLayerPortal(p.Id, p.Entry, p.Exit, p.Direction, p.Open, p.TraversalCost,
                new NavTraversalArea(p.Corridor.Boundary, extent, p.Corridor.Blockers.Concat(geometry.Obstacles.Where(o =>
                    Applies(o,p.Entry.SurfaceId) || Applies(o,p.Exit.SurfaceId)))), p.MobilityClasses));
            return new LayeredNavigationProvider(provider.Id, provider.Revision, provider.SemanticsVersion,
                geometry.Revision, binding, surfaces, portals);
        }
    }
}
