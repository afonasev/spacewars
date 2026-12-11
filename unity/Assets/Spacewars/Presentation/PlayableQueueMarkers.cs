using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Presentation
{
    [Flags] public enum QueueMarkerPhase { Active=1, Pending=2, Deferred=4 }
    public sealed class PlayableQueueMarker
    {
        public readonly long IssuanceId,CommandSequence;
        public readonly int Number;
        public readonly PlayableCommandKind Kind;
        public readonly NavLocation? Location;
        public readonly QueueMarkerPhase Phase;
        // Negative means selection/map exposure, not a new accepted-order animation.
        public readonly double ConfirmationElapsed;
        public readonly double ChainElapsed;
        public readonly IReadOnlyList<NavLocation> Incoming;
        public bool Attack=>Kind!=PlayableCommandKind.Move;
        public PlayableQueueMarker(long issuance,long sequence,int number,PlayableCommandKind kind,NavLocation? location,QueueMarkerPhase phase,double confirmationElapsed=-1, double chainElapsed=-1, IReadOnlyList<NavLocation> incoming=null)
        {IssuanceId=issuance;CommandSequence=sequence;Number=number;Kind=kind;Location=location;Phase=phase;ConfirmationElapsed=confirmationElapsed;ChainElapsed=chainElapsed;Incoming=incoming??Array.Empty<NavLocation>();}
    }
    // Only typed owner observations enter this derived model. It has no authority or route service.
    public static class PlayableQueueMarkers
    {
        // A pending replacement supersedes the old active head. Edges are built within
        // each recipient's queue before merging shared issuances across the group.
        internal static IEnumerable<PlayableQueueMarker> AppendChain(PlayableSnapshot view,
            HashSet<int> recipients, long tail, double elapsed, IReadOnlyList<PlayableQueueMarker> observed)
        {
            var byId = observed.ToDictionary(marker => marker.IssuanceId);
            var incoming = new Dictionary<long, List<NavLocation>>();
            var edges = new HashSet<(long from, long to)>();
            var numbers = new Dictionary<long, int>();
            foreach (var unit in view.Entities)
            {
                if (unit.Owner != view.Owner || unit.Health <= 0 || !recipients.Contains(unit.Id)) continue;
                var queue = unit.Queue;
                if (queue == null) continue;
                var head = queue.Pending ?? queue.Active;
                var deferred = queue.Deferred;
                if (head?.IssuanceId != tail && !deferred.Any(order => order.IssuanceId == tail)) continue;

                NavLocation? previous = unit.Location ?? new NavLocation(unit.Position, NavLocation.FlatSurface);
                long previousId = 0;
                int number = 0;
                void Visit(PlayableQueuedOrderSnapshot order)
                {
                    if (order == null) return;
                    number++;
                    var marker = byId[order.IssuanceId];
                    if (marker.Location.HasValue)
                    {
                        if (!incoming.TryGetValue(order.IssuanceId, out var starts))
                        {
                            starts = new List<NavLocation>();
                            incoming.Add(order.IssuanceId, starts);
                            numbers.Add(order.IssuanceId, number);
                        }
                        if (previous.HasValue && edges.Add((previousId, order.IssuanceId)))
                            starts.Add(previous.Value);
                    }
                    previous = marker.Location;
                    previousId = order.IssuanceId;
                }
                Visit(head);
                if (head?.IssuanceId == tail) continue;
                foreach (var order in deferred)
                {
                    Visit(order);
                    if (order.IssuanceId == tail) break;
                }
            }
            foreach (var entry in incoming)
            {
                var m = byId[entry.Key];
                yield return new PlayableQueueMarker(m.IssuanceId, m.CommandSequence, numbers[entry.Key],
                    m.Kind, m.Location, m.Phase, entry.Key == tail ? elapsed : -1, elapsed, entry.Value);
            }
        }
        public static IReadOnlyList<PlayableQueueMarker> ForSelection(PlayableSnapshot view,IEnumerable<int> selection,bool activeOnly=false)
        {
            if(view==null)return Array.Empty<PlayableQueueMarker>();
            var selected=new HashSet<int>(selection??Array.Empty<int>());
            var orders=new List<(PlayableQueuedOrderSnapshot order,QueueMarkerPhase phase)>();
            foreach(var unit in view.Entities.Where(u=>u.Owner==view.Owner&&u.Health>0&&selected.Contains(u.Id)))
            {
                var queue=unit.Queue;if(queue==null)continue;
                if(queue.Active!=null)orders.Add((queue.Active,QueueMarkerPhase.Active));
                if(!activeOnly&&queue.Pending!=null)orders.Add((queue.Pending,QueueMarkerPhase.Pending));
                foreach(var order in activeOnly?Array.Empty<PlayableQueuedOrderSnapshot>():queue.Deferred)orders.Add((order,QueueMarkerPhase.Deferred));
            }
            int number=0;
            return Array.AsReadOnly(orders.GroupBy(x=>x.order.IssuanceId).OrderBy(g=>g.First().order.CommandSequence).ThenBy(g=>g.Key).Select(g=>
            {
                var order=g.First().order;NavLocation? location=order.Anchor;
                if(order.Kind==PlayableCommandKind.Attack)
                {
                    // The issuance anchor is never a fallback for a hidden/dead direct target.
                    var entity=view.Entities.FirstOrDefault(e=>e.Id==order.VisibleTargetId&&e.Health>0);
                    var building=view.Buildings.FirstOrDefault(b=>b.Id==order.VisibleTargetId&&b.Health>0);
                    location=entity!=null?new NavLocation(entity.Position,entity.Location?.SurfaceId??NavLocation.FlatSurface):building!=null?new NavLocation(building.Position,NavLocation.FlatSurface):(NavLocation?)null;
                }
                var phases=g.Aggregate((QueueMarkerPhase)0,(phase,x)=>phase|x.phase);
                return new PlayableQueueMarker(order.IssuanceId,order.CommandSequence,++number,order.Kind,location,phases);
            }).ToArray());
        }
    }
}
