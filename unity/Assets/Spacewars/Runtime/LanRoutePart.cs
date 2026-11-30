using System;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed class LanRouteBinding
    {
        public long Generation, Command, Revision, Incarnation, Request;
        public int Seat, Unit;
        public NavLocation Origin, Destination;

        internal bool Matches(LanRouteBinding other) => other != null &&
            other.Generation == Generation && other.Command == Command && other.Revision == Revision &&
            other.Incarnation == Incarnation && other.Request == Request && other.Seat == Seat && other.Unit == Unit &&
            other.Origin.Equals(Origin) && other.Destination.Equals(Destination);
    }

    internal sealed class LanRoutePart
    {
        public LanRouteBinding Binding;
        public int Number;
        public NavLocation Start;
        public NavLocation[] Points;
        public bool Last;
    }

    internal enum LanRoutePartStatus { Accepted, Duplicate, Missing, Stale, Invalid }

    internal sealed class LanRoutePartReceipt
    {
        public long Generation, Command, Revision, Request;
        public int Seat, Unit, Part, NextPart;
        public NavLocation ContinueFrom;
        public LanRoutePartStatus Status;

        internal static LanRoutePartReceipt Stale(LanRoutePart part) => new LanRoutePartReceipt
        {
            Generation = part.Binding.Generation, Command = part.Binding.Command, Revision = part.Binding.Revision,
            Request = part.Binding.Request, Seat = part.Binding.Seat, Unit = part.Binding.Unit,
            Part = part.Number, ContinueFrom = part.Start, Status = LanRoutePartStatus.Stale
        };
    }

    // One unit and one ordinary-order revision. A part's end is a buffering
    // boundary. Only a physical arrival at the assigned destination can retire
    // the original order and activate the next entry in the tactical queue.
    internal sealed class LanRouteProgress
    {
        internal const int MaximumPoints = 48;
        internal const double HorizonSeconds = 2;
        private readonly LanRouteBinding binding;
        private int nextPart = 1;
        private NavLocation expectedStart;
        private bool lastAccepted;

        internal LanRouteProgress(LanRouteBinding binding)
        {
            this.binding = binding ?? throw new ArgumentNullException(nameof(binding));
            expectedStart = binding.Origin;
        }

        internal LanRoutePartReceipt TryAccept(LanRoutePart part, double halfExtent, double speed,
            Func<NavLocation, NavLocation, bool> validateSweep)
        {
            LanRoutePartReceipt Reply(LanRoutePartStatus status) => new LanRoutePartReceipt
            {
                Generation = binding.Generation, Command = binding.Command, Revision = binding.Revision, Request = binding.Request,
                Seat = binding.Seat, Unit = binding.Unit, Part = part?.Number ?? 0, NextPart = nextPart,
                ContinueFrom = expectedStart, Status = status
            };
            if (part == null || !binding.Matches(part.Binding)) return Reply(LanRoutePartStatus.Stale);
            if (part.Number < 1) return Reply(LanRoutePartStatus.Invalid);
            if (part.Number < nextPart) return Reply(LanRoutePartStatus.Duplicate);
            if (part.Number != nextPart) return Reply(LanRoutePartStatus.Missing);
            if (lastAccepted || !part.Start.Equals(expectedStart) || part.Points == null ||
                part.Points.Length == 0 || part.Points.Length > MaximumPoints ||
                !Bounded(part.Start, halfExtent) || !(speed > 0 && speed < double.PositiveInfinity))
                return Reply(LanRoutePartStatus.Invalid);

            var at = part.Start;
            double distance = 0;
            foreach (var point in part.Points)
            {
                if (!Bounded(point, halfExtent) || point.Equals(at)) return Reply(LanRoutePartStatus.Invalid);
                double x = point.Position.X - at.Position.X, z = point.Position.Z - at.Position.Z;
                distance += Math.Sqrt(x * x + z * z);
                if (distance > speed * HorizonSeconds + 1e-6) return Reply(LanRoutePartStatus.Invalid);
                at = point;
            }
            if (at.Equals(binding.Destination) != part.Last) return Reply(LanRoutePartStatus.Invalid);

            at = part.Start;
            foreach (var point in part.Points)
            {
                if (!validateSweep(at, point)) return Reply(LanRoutePartStatus.Invalid);
                at = point;
            }

            nextPart++;
            expectedStart = at;
            lastAccepted = part.Last;
            return Reply(LanRoutePartStatus.Accepted);
        }

        internal bool ConfirmsOrderArrival(NavLocation location, bool physicallyArrived) =>
            lastAccepted && physicallyArrived && location.Equals(binding.Destination);

        private static bool Bounded(NavLocation point, double halfExtent) =>
            point.SurfaceId != null && point.SurfaceId.Length <= 96 &&
            Math.Abs(point.Position.X) <= halfExtent && Math.Abs(point.Position.Z) <= halfExtent;
    }
}
