using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal readonly struct LanAirSection
    {
        internal readonly long Revision;
        internal readonly int Geometry, Part;
        internal readonly NavPoint End;
        internal readonly bool Last;

        internal LanAirSection(long revision, int geometry, int part, NavPoint end, bool last)
        {
            Revision = revision;
            Geometry = geometry;
            Part = part;
            End = end;
            Last = last;
        }
    }

    internal sealed class LanAirRouteInbox
    {
        private const int Capacity = 32, Buffered = 2;
        private const double WaitSeconds = .6;
        private const string Surface = "air";

        private sealed class Stream
        {
            internal LanRouteBinding Binding;
            internal LanRouteProgress Progress;
            internal readonly Queue<LanAirSection> Pending = new();
            internal int Geometry;
            internal double Speed, Deadline;
            internal int WaitingFor;
            internal bool Retired, Offered;
            internal LanRoutePartReceipt Deferred;
        }

        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly object gate = new();
        private readonly HashSet<int> owners;
        private readonly Dictionary<int, Stream> streams = new();
        private readonly List<LanRoutePartReceipt> staleReceipts = new();
        private readonly double extent;
        private int installed, fallbacks;
        internal int Installed => System.Threading.Volatile.Read(ref installed);
        internal int Fallbacks => System.Threading.Volatile.Read(ref fallbacks);

        internal LanAirRouteInbox(IEnumerable<int> owners, double extent)
        {
            this.owners = owners.ToHashSet();
            this.extent = extent;
        }

        private bool Owns(int seat) => owners.Contains(seat);

        internal void Prune(Func<int, long, bool> liveOrder, int geometry)
        {
            lock (gate)
            {
                foreach (var pair in streams.ToArray())
                {
                    var stream = pair.Value;
                    if (!liveOrder(pair.Key, stream.Binding.Revision))
                    {
                        if (stream.Deferred != null && staleReceipts.Count < Capacity)
                        {
                            stream.Deferred.Status = LanRoutePartStatus.Stale;
                            staleReceipts.Add(stream.Deferred);
                        }
                        streams.Remove(pair.Key);
                    }
                    else if (stream.Geometry != geometry)
                        Retire(stream);
                }
            }
        }

        private void Retire(Stream stream)
        {
            if (stream.Retired) return;
            stream.Retired = true;
            stream.Pending.Clear();
            System.Threading.Interlocked.Increment(ref fallbacks);
        }

        internal (LanAirSection? Section, bool Wait) Plan(PlayableOrderStamp stamp, NavPoint position,
            NavPoint goal, double speed, int geometry, LanAirSection? active, bool reached, bool eligible)
        {
            lock (gate)
            {
                if (stamp == null || !Owns((int)stamp.Owner)) return default;
                if (streams.TryGetValue(stamp.UnitId, out var stream) && stream.Binding.Revision != stamp.Revision)
                {
                    streams.Remove(stamp.UnitId);
                    stream = null;
                }
                if (!eligible)
                {
                    if (stream != null) Retire(stream);
                    return default;
                }
                if (stream == null)
                {
                    if (active.HasValue || position.Equals(goal) || streams.Count >= Capacity) return default;
                    var binding = new LanRouteBinding
                    {
                        Generation = stamp.Generation, Command = stamp.Sequence, Revision = stamp.Revision,
                        // Air entity IDs are assigned once per generation.
                        Incarnation = stamp.UnitId, Request = -stamp.Revision, Seat = (int)stamp.Owner, Unit = stamp.UnitId,
                        Origin = new NavLocation(position, Surface), Destination = new NavLocation(goal, Surface)
                    };
                    stream = new Stream { Binding = binding, Progress = new LanRouteProgress(binding), Geometry = geometry, Speed = speed };
                    streams.Add(stamp.UnitId, stream);
                }
                if (stream.Retired || stream.Geometry != geometry || !stream.Binding.Destination.Position.Equals(goal))
                {
                    Retire(stream);
                    return default;
                }
                if (active.HasValue)
                {
                    while (stream.Pending.Count > 0 && stream.Pending.Peek().Part <= active.Value.Part)
                    {
                        stream.Pending.Dequeue();
                        System.Threading.Interlocked.Increment(ref installed);
                    }
                    if (active.Value.Last || !reached) return (active, false);
                }
                int next = (active?.Part ?? 0) + 1;
                if (stream.Pending.Count > 0 && stream.Pending.Peek().Part == next)
                    return (stream.Pending.Peek(), false);
                if (stream.WaitingFor != next)
                {
                    stream.WaitingFor = next;
                    stream.Deadline = clock.Elapsed.TotalSeconds + WaitSeconds;
                }
                if (clock.Elapsed.TotalSeconds < stream.Deadline) return (active, true);
                Retire(stream);
                return default;
            }
        }

        internal void RejectGeometry(int unit, long revision)
        {
            lock (gate)
            {
                if (streams.TryGetValue(unit, out var stream) && stream.Binding.Revision == revision)
                    Retire(stream);
            }
        }

        internal void Collect(int[] seats, List<LanRouteBinding> offers, List<LanRoutePartReceipt> receipts)
        {
            lock (gate)
            {
                for (int i = staleReceipts.Count - 1; i >= 0; i--)
                {
                    var receipt = staleReceipts[i];
                    if (!seats.Contains(receipt.Seat)) continue;
                    receipts.Add(receipt);
                    staleReceipts.RemoveAt(i);
                }
                foreach (var stream in streams.Values)
                {
                    if (!seats.Contains(stream.Binding.Seat)) continue;
                    if (!stream.Retired && !stream.Offered)
                    {
                        stream.Offered = true;
                        offers.Add(stream.Binding);
                    }
                    if (stream.Deferred == null || stream.Pending.Count >= Buffered) continue;
                    if (stream.Retired) stream.Deferred.Status = LanRoutePartStatus.Stale;
                    receipts.Add(stream.Deferred);
                    stream.Deferred = null;
                }
            }
        }

        // The detached air planner only supplies straight horizontal chords.
        // Altitude, clearance, steering around traffic and physical sweeps belong to the motor.
        private static bool AlongOffer(LanRouteBinding binding, NavLocation from, NavLocation to)
        {
            if (!to.Equals(new NavLocation(to.Position, Surface))) return false;
            var origin = binding.Origin.Position;
            var goal = binding.Destination.Position;
            double dx = goal.X - origin.X, dz = goal.Z - origin.Z;
            double x = to.Position.X - origin.X, z = to.Position.Z - origin.Z;
            double length = dx * dx + dz * dz;
            double progress = x * dx + z * dz;
            double previous = (from.Position.X - origin.X) * dx + (from.Position.Z - origin.Z) * dz;
            return Math.Abs(x * dz - z * dx) <= 1e-8 * Math.Sqrt(length) &&
                progress > previous && progress <= length + 1e-8;
        }

        internal LanRoutePartReceipt Receive(LanRoutePart part, int geometry)
        {
            lock (gate)
            {
                var binding = part.Binding;
                if (!streams.TryGetValue(binding.Unit, out var stream) || stream.Retired ||
                    stream.Geometry != geometry || !stream.Offered || stream.Pending.Count >= Buffered ||
                    part.Number > LanObservedRoutePlanner.MaximumParts)
                    return LanRoutePartReceipt.Stale(part);
                var receipt = stream.Progress.TryAccept(part, extent, stream.Speed,
                    (from, to) => AlongOffer(stream.Binding, from, to));
                if (receipt.Status != LanRoutePartStatus.Accepted) return receipt;
                stream.Pending.Enqueue(new LanAirSection(binding.Revision, geometry, part.Number, receipt.ContinueFrom.Position, part.Last));
                if (part.Last || stream.Pending.Count < Buffered) return receipt;
                stream.Deferred = receipt;
                return null;
            }
        }
    }
}
