using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    // The authority binds a proposal to one admitted request. Presentation and
    // the route worker deal in detached locations, never in navigation owners.
    internal sealed class LanRouteOffer
    {
        internal readonly LanRouteBinding Binding;
        internal readonly LanRouteProgress Progress;
        internal LanRoutePartReceipt DeferredReceipt;
        internal readonly long Group, Mobility;
        internal readonly int GeometryRevision;
        internal readonly string HeldIdentity;
        private readonly double radius, speed;

        internal LanRouteOffer(NavigationAdmissionGroup group, NavigationRequest request, int seat)
        {
            Binding = new LanRouteBinding
            {
                Generation = request.Session, Command = group.CommandSequence, Revision = request.MemberIdentity.OrderRevision,
                Incarnation = request.MemberIdentity.Incarnation, Request = request.Request, Seat = seat, Unit = request.Entity,
                Origin = request.StartLocation.Value.Detached(), Destination = request.GoalLocation.Value.Detached()
            };
            Progress = new LanRouteProgress(Binding);
            Group = group.GroupId;
            Mobility = request.MemberIdentity.MobilityRevision;
            GeometryRevision = request.BaseGeometry.Revision;
            HeldIdentity = request.HeldIdentity;
            radius = request.Profile.Radius;
            speed = request.Profile.TankSpeed;
        }

        internal bool IsCurrent(NavigationAdmission admission)
        {
            if (admission.Generation != Binding.Generation) return false;
            var group = admission.Groups.FirstOrDefault(item => item.GroupId == Group && item.CommandSequence == Binding.Command);
            return group != null && group.Members.Any(member => member.Entity == Binding.Unit &&
                member.Incarnation == Binding.Incarnation && member.ActivationRevision == Binding.Revision &&
                member.MobilityRevision == Mobility && member.AssignedEndpoint.HasValue && member.AssignedEndpoint.Value.Equals(Binding.Destination) &&
                (member.Phase is GroupMemberPhase.PendingRoute or GroupMemberPhase.March ||
                    member.Phase == GroupMemberPhase.Combat || member.Phase == GroupMemberPhase.Stopped));
        }

        internal LanRoutePartReceipt Receive(LanRoutePart part, NavigationAdmission admission, Func<LanRoutePart, bool> publish)
        {
            using var measured = PerformanceProfile.Measure(ProfileStage.LanRouteValidation);
            if (!IsCurrent(admission) || admission.Geometry.Revision != GeometryRevision)
                return LanRoutePartReceipt.Stale(part);
            var request = admission.Requests.FirstOrDefault(item => item.Request == Binding.Request);
            var geometry = request?.Geometry ?? admission.Geometry;
            var clearance = new NavClearanceProfile("ground", 1, "ground", (int)Mobility, radius);
            ILayeredNavigationProvider provider = null;
            bool Sweep(NavLocation from, NavLocation to)
            {
                provider ??= admission.AuthoredTerrain switch
                {
                    IRecastPhysicalTerrain physical => physical.ForGeometry(geometry, HeldIdentity),
                    IPlayableTerrain terrain => new PartitionNavigationProvider(terrain, geometry, HeldIdentity),
                    _ => NavigationAdmission.CertifiedFlatProvider(geometry)
                };
                if (provider is PartitionNavigationProvider partition)
                    return partition.TryTrace(from, to.Position, clearance, out var reached, out _) && reached.Equals(to);
                return RecastLayerTrace.Try(provider, from, to, clearance, out _);
            }

            var receipt = Progress.TryAccept(part, geometry.HalfExtent, speed, Sweep);
            return receipt.Status != LanRoutePartStatus.Accepted || publish(part)
                ? receipt : LanRoutePartReceipt.Stale(part);
        }
    }

    internal sealed class LanGuestRoutePlanning : IDisposable
    {
        private const int Capacity = 16;

        private sealed class Work
        {
            internal LanRouteBinding Binding;
            internal LanRoutePart[] Parts;
            internal int Acknowledged, Sent;
        }

        private readonly Queue<LanRouteBinding> offers = new();
        private readonly Dictionary<long, Work> ready = new();
        private Work calculating;
        private CancellationTokenSource cancel;
        private Task<LanRoutePart[]> calculation;

        internal void Offer(LanRouteBinding binding)
        {
            if (offers.Count + ready.Count >= Capacity || ready.ContainsKey(binding.Request) ||
                calculating?.Binding.Request == binding.Request || offers.Any(old => old.Request == binding.Request)) return;
            offers.Enqueue(binding);
        }

        internal void Pump(Func<int, PlayableSnapshot> observe, Func<LanRoutePart, bool> send)
        {
            if (calculation?.IsCompleted == true)
            {
                if (calculation.Status == TaskStatus.RanToCompletion && calculation.Result.Length > 0 && !cancel.IsCancellationRequested)
                {
                    calculating.Parts = calculation.Result;
                    ready.Add(calculating.Binding.Request, calculating);
                }
                else if (calculation.IsFaulted) _ = calculation.Exception;
                ClearCalculation();
            }
            if (calculation == null && offers.Count > 0)
            {
                var binding = offers.Dequeue();
                var observation = observe(binding.Seat);
                if (observation != null)
                {
                    calculating = new Work { Binding = binding };
                    cancel = new CancellationTokenSource();
                    var token = cancel.Token;
                    calculation = Task.Run(() => LanObservedRoutePlanner.Build(binding, observation, () => token.IsCancellationRequested), token);
                }
            }
            foreach (var work in ready.Values)
            {
                if (work.Sent >= work.Parts.Length || work.Sent > work.Acknowledged) continue;
                if (send(work.Parts[work.Sent])) work.Sent++;
            }
        }

        internal void Acknowledge(LanRoutePartReceipt receipt)
        {
            if (receipt.Part < 1 || !ready.TryGetValue(receipt.Request, out var work)) return;
            var binding = work.Binding;
            if (receipt.Generation != binding.Generation || receipt.Command != binding.Command || receipt.Revision != binding.Revision ||
                receipt.Seat != binding.Seat || receipt.Unit != binding.Unit || receipt.Part != work.Sent) return;
            if (receipt.Status is LanRoutePartStatus.Accepted or LanRoutePartStatus.Duplicate &&
                receipt.NextPart == receipt.Part + 1 && work.Parts[receipt.Part - 1].Points.Last().Equals(receipt.ContinueFrom))
            {
                work.Acknowledged = receipt.Part;
                if (work.Acknowledged < work.Parts.Length) return;
            }
            ready.Remove(receipt.Request);
        }

        internal void Supersede(int seat, IReadOnlyList<int> recipients)
        {
            bool Obsolete(LanRouteBinding binding) => binding.Seat == seat && recipients.Contains(binding.Unit);
            int count = offers.Count;
            for (int i = 0; i < count; i++)
            {
                var binding = offers.Dequeue();
                if (!Obsolete(binding)) offers.Enqueue(binding);
            }
            if (calculating != null && Obsolete(calculating.Binding)) cancel.Cancel();
            foreach (var pair in ready.Where(pair => Obsolete(pair.Value.Binding)).ToArray()) ready.Remove(pair.Key);
        }

        private void ClearCalculation()
        {
            cancel.Dispose();
            cancel = null;
            calculation = null;
            calculating = null;
        }

        internal void Reset()
        {
            cancel?.Cancel();
            offers.Clear();
            ready.Clear();
        }

        public void Dispose()
        {
            Reset();
            if (calculation == null) return;
            var tokenSource = cancel;
            _ = calculation.ContinueWith(task => { _ = task.Exception; tokenSource.Dispose(); }, TaskScheduler.Default);
        }
    }
    // Network ingress and the certified worker exchange detached waypoint
    // arrays. The worker must requalify them under the current authority pin.
    internal sealed class LanHostRouteInbox
    {
        private const int Requests = 32, BufferedParts = 2;
        private const double OfferDeadlineSeconds = .6;

        private sealed class Stream
        {
            internal LanRouteOffer Offer;
            internal readonly Queue<LanRoutePart> Parts = new();
            internal long InstalledOrder;
            internal NavLocation Boundary;
        }

        internal readonly struct Section
        {
            internal readonly long Stream;
            internal readonly LanRoutePart Part;
            internal readonly NavLocation[] Points;
            internal Section(long stream, LanRoutePart part, NavLocation[] points)
            {
                Stream = stream;
                Part = part;
                Points = points;
            }
        }

        private readonly object gate = new();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly HashSet<string> remoteOwners;
        private readonly Dictionary<long, double> deadlines = new();
        private readonly Dictionary<long, Stream> streams = new();
        // Short-lived leases prevent an expired or already consumed request
        // from reopening while the next room publication is assembled.
        private readonly HashSet<long> retired = new();
        private int registered, fallbacks;
        internal int RegisteredCount => Volatile.Read(ref registered);
        internal int FallbackCount => Volatile.Read(ref fallbacks);

        internal LanHostRouteInbox(IEnumerable<string> remoteOwners)
        {
            this.remoteOwners = remoteOwners.ToHashSet();
        }

        private bool RemoteMove(NavigationRequest request, NavigationAdmission admission)
        {
            var identity = request.MemberIdentity;
            if (identity == null || !request.StartLocation.HasValue || !request.GoalLocation.HasValue) return false;
            var group = admission.Groups.FirstOrDefault(item => item.GroupId == identity.GroupId);
            return group != null && group.Origin == PlayableOrderOrigin.Human && remoteOwners.Contains(group.OwnerId) &&
                group.Kind is PlayableCommandKind.Move or PlayableCommandKind.AttackMove;
        }

        private Stream FindContinuation(NavigationRequest request)
        {
            if (request.MemberIdentity == null || !request.GoalLocation.HasValue) return null;
            foreach (var stream in streams.Values)
            {
                var offer = stream.Offer;
                if (stream.InstalledOrder != 0 && request.Order == stream.InstalledOrder + 1 &&
                    request.Entity == offer.Binding.Unit && request.MemberIdentity.GroupId == offer.Group &&
                    request.MemberIdentity.OrderRevision == offer.Binding.Revision &&
                    request.MemberIdentity.Incarnation == offer.Binding.Incarnation &&
                    request.MemberIdentity.MobilityRevision == offer.Mobility &&
                    request.GoalLocation.Value.Equals(offer.Binding.Destination))
                    return stream;
            }
            return null;
        }

        internal bool CanOffer(NavigationRequest request)
        {
            lock (gate) return !retired.Contains(request.Request) && FindContinuation(request) == null;
        }

        internal bool WaitForGuest(NavigationRequest request, NavigationAdmission admission)
        {
            if (!RemoteMove(request, admission)) return false;
            lock (gate)
            {
                if (FindContinuation(request) != null || retired.Contains(request.Request) ||
                    streams.TryGetValue(request.Request, out var stream) && stream.Parts.Count != 0) return false;
                double now = clock.Elapsed.TotalSeconds;
                if (!deadlines.TryGetValue(request.Request, out double deadline))
                {
                    if (deadlines.Count >= Requests) return false;
                    deadlines.Add(request.Request, deadline = now + OfferDeadlineSeconds);
                }
                return now < deadline;
            }
        }

        internal bool IsWaiting(long request)
        {
            lock (gate) return deadlines.TryGetValue(request, out double deadline) &&
                clock.Elapsed.TotalSeconds < deadline &&
                (!streams.TryGetValue(request, out var stream) || stream.Parts.Count == 0);
        }

        internal bool Accept(LanRouteOffer offer, LanRoutePart part)
        {
            lock (gate)
            {
                long request = offer.Binding.Request;
                if (retired.Contains(request)) return false;
                if (!streams.TryGetValue(request, out var stream))
                {
                    if (part.Number != 1 || streams.Count >= Requests ||
                        deadlines.TryGetValue(request, out double deadline) && clock.Elapsed.TotalSeconds >= deadline)
                        return false;
                    streams.Add(request, stream = new Stream { Offer = offer });
                }
                if (stream.Parts.Count >= BufferedParts) return false;
                stream.Parts.Enqueue(part);
                return true;
            }
        }

        internal bool CanSendCredit(long request)
        {
            lock (gate) return !streams.TryGetValue(request, out var stream) || stream.Parts.Count < BufferedParts;
        }

        internal bool HasStream(long request)
        {
            lock (gate) return streams.ContainsKey(request);
        }

        internal Section Read(NavigationRequest request)
        {
            if (request.MemberIdentity == null || !request.StartLocation.HasValue || !request.GoalLocation.HasValue)
                return default;
            lock (gate)
            {
                if (streams.TryGetValue(request.Request, out var initial) && initial.Parts.Count != 0)
                {
                    var part = initial.Parts.Peek();
                    return new Section(request.Request, part, part.Points);
                }
                var stream = FindContinuation(request);
                if (stream == null) return default;
                long id = stream.Offer.Binding.Request;
                if (stream.Offer.GeometryRevision != request.BaseGeometry.Revision ||
                    stream.Offer.HeldIdentity != request.HeldIdentity || stream.Parts.Count == 0)
                    return new Section(id, null, null);

                var next = stream.Parts.Peek();
                if (!next.Start.Equals(stream.Boundary) ||
                    LayeredNavigationProvider.Distance(request.Start, next.Start.Position) > request.Profile.ArrivalTolerance)
                    return new Section(id, null, null);

                var points = new NavLocation[next.Points.Length + 1];
                points[0] = next.Start;
                Array.Copy(next.Points, 0, points, 1, next.Points.Length);
                return new Section(id, next, points);
            }
        }

        internal void FinishRegistration(NavigationRequest request, NavigationAdmission admission, Section section, bool accepted)
        {
            if (!RemoteMove(request, admission)) return;
            lock (gate)
            {
                deadlines.Remove(request.Request);
                if (section.Stream != 0 && streams.TryGetValue(section.Stream, out var stream))
                {
                    if (accepted && ReferenceEquals(stream.Parts.Peek(), section.Part) && !section.Part.Last)
                    {
                        stream.Parts.Dequeue();
                        stream.InstalledOrder = request.Order;
                        stream.Boundary = section.Part.Points.Last();
                    }
                    else
                    {
                        streams.Remove(section.Stream);
                        retired.Add(section.Stream);
                    }
                }
                if (accepted)
                {
                    if (request.Request != section.Stream) retired.Add(request.Request);
                    Interlocked.Increment(ref registered);
                }
                else
                {
                    streams.Remove(request.Request);
                    retired.Add(request.Request);
                    Interlocked.Increment(ref fallbacks);
                }
            }
        }

        internal void PruneRequests(HashSet<long> live)
        {
            lock (gate)
            {
                retired.RemoveWhere(request => !live.Contains(request));
                foreach (long stale in deadlines.Keys.Where(request => !live.Contains(request)).ToArray())
                    deadlines.Remove(stale);
            }
        }

        internal void Retire(long request)
        {
            lock (gate)
            {
                streams.Remove(request);
                deadlines.Remove(request);
                retired.Remove(request);
            }
        }
    }
}
