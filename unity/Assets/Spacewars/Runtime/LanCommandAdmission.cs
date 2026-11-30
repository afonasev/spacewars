using System;
using System.Collections.Generic;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    [Serializable]
    internal sealed class LanCommand
    {
        internal const int MaxRecipients = 512;
        internal static bool IsSignal(PlayableCommandKind kind) =>
            kind is PlayableCommandKind.SignalAttack or PlayableCommandKind.SignalDefend or PlayableCommandKind.SignalRecon;
        public long Generation, Sequence, ProductionOrderId;
        public int Seat, Pad, SiteId, SlotId, ParentId, TargetId;
        public PlayableCommandKind Kind;
        public PlayableOrderMode Mode;
        public PlayableBuildingKind BuildingKind;
        public PlayableEntityKind UnitKind;
        public PlayableResearchKind ResearchKind;
        public double X, Z;
        public string Surface;
        public int[] Recipients;

        internal static LanCommand From(PlayableCommand intent, int seat) => new LanCommand
        {
            Generation = intent.Generation, Sequence = intent.Sequence, Seat = seat,
            Kind = intent.Kind, Mode = intent.Mode, Recipients = intent.CopyEntityIds(),
            X = intent.Target.X, Z = intent.Target.Z, Surface = intent.TargetLocation?.SurfaceId,
            Pad = intent.Pad, SiteId = intent.SiteId, SlotId = intent.SlotId, BuildingKind = intent.BuildingKind,
            ParentId = intent.ParentId, TargetId = intent.TargetId, ProductionOrderId = intent.ProductionOrderId,
            UnitKind = intent.UnitKind, ResearchKind = intent.ResearchKind
        };

        internal PlayableCommand Decode(string owner)
        {
            if (Kind == PlayableCommandKind.Restart || !Enum.IsDefined(typeof(PlayableCommandKind), Kind) ||
                !Enum.IsDefined(typeof(PlayableOrderMode), Mode) || !Enum.IsDefined(typeof(PlayableBuildingKind), BuildingKind) ||
                !Enum.IsDefined(typeof(PlayableEntityKind), UnitKind) || !Enum.IsDefined(typeof(PlayableResearchKind), ResearchKind) ||
                Recipients == null || Recipients.Length > MaxRecipients ||
                Surface != null && (Surface.Length > 96 || string.IsNullOrWhiteSpace(Surface)) ||
                double.IsNaN(X) || double.IsInfinity(X) || double.IsNaN(Z) || double.IsInfinity(Z))
                return null;
            var point = new NavPoint(X, Z);
            var command = new PlayableCommand(Generation, Sequence, owner, Kind, Recipients, point, Pad, SiteId, SlotId,
                BuildingKind, ParentId, TargetId, ProductionOrderId, UnitKind, ResearchKind, mode: Mode);
            return string.IsNullOrEmpty(Surface) ? command : command.WithResolvedLocation(new NavLocation(point, Surface));
        }
    }

    [Serializable]
    internal sealed class LanCommandResult
    {
        public long Generation, Sequence, AppliedTick;
        public int Seat;
        public PlayableCommandStatus Status;
    }

    // Lives with the seat in a particular generation, never with a socket.
    internal sealed class LanCommandAdmission
    {
        private const int ReceiptLimit = 256;
        private readonly Dictionary<long, LanCommandResult> results = new Dictionary<long, LanCommandResult>();
        private readonly Queue<long> order = new Queue<long>();
        private readonly long generation;
        private readonly int seat;
        private readonly string owner;
        private long highest;

        internal LanCommandAdmission(long generation, int seat, string owner)
        {
            this.generation = generation;
            this.seat = seat;
            this.owner = owner;
        }

        internal LanCommandResult Submit(LanCommand wire, bool running, Func<PlayableCommand, PlayableCommandSubmitResult> submit)
        {
            if (wire.Generation != generation) return Result(wire.Sequence, PlayableCommandStatus.StaleGeneration);
            if (wire.Seat != seat) return Result(wire.Sequence, PlayableCommandStatus.InvalidOwner);
            // Keep a remote counter clear of authority-side sequence arithmetic.
            if (wire.Sequence <= 0 || wire.Sequence > int.MaxValue) return Result(wire.Sequence, PlayableCommandStatus.InvalidSequence);
            if (results.TryGetValue(wire.Sequence, out var prior)) return prior;
            if (wire.Sequence <= highest) return Result(wire.Sequence, PlayableCommandStatus.InvalidSequence);
            highest = wire.Sequence;

            var command = running ? wire.Decode(owner) : null;
            var result = Result(wire.Sequence, command == null ? PlayableCommandStatus.Rejected : submit(command).Status);
            results.Add(wire.Sequence, result);
            order.Enqueue(wire.Sequence);
            if (order.Count > ReceiptLimit) results.Remove(order.Dequeue());
            return result;
        }

        internal LanCommandResult Complete(PlayableCommandReceipt receipt)
        {
            if (receipt.OwnerId != owner || !results.TryGetValue(receipt.Sequence, out var result) ||
                result.Status != PlayableCommandStatus.Accepted) return null;
            result = Result(receipt.Sequence, receipt.Status, receipt.AppliedTick);
            results[receipt.Sequence] = result;
            return result;
        }

        private LanCommandResult Result(long sequence, PlayableCommandStatus status, long tick = 0) => new LanCommandResult
        {
            Generation = generation, Seat = seat, Sequence = sequence, Status = status, AppliedTick = tick
        };
    }
}
