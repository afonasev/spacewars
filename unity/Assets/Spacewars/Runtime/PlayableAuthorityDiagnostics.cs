using System;
using System.Linq;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    public sealed partial class PlayableAuthorityTick
    {
        // Trusted local diagnostic host only; private AI checkpoints must never enter network projection.
        public string[] CaptureDiagnosticOwnerIds()=>domain.DiagnosticOwnerIds;
        public PlayableAiOwnerCheckpoint[] CaptureDiagnosticCheckpoints()=>scheduler.Owners.Select(o=>o.Checkpoint).ToArray();
        public PlayableRepairCancellation[] DrainDiagnosticRepairCancellations()=>domain.DrainRepairCancellations();
        public PlayableSnapshot ParticipantView(string id)=>domain.PlayerSnapshot(sequence,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,seed,domain.OwnerFor(id));

        internal PlayableSnapshot[] CaptureJournalViews()
        {
            var ids = domain.DiagnosticOwnerIds;
            var views = new PlayableSnapshot[ids.Length];
            var metrics = new PlayableRuntimeMetrics(0, 0, 0, 0, 0);
            // A journal state row only uses owner-visible entity, building,
            // economy and discovery fields. Share one fog refresh for the batch.
            using (domain.BeginProjectionBatch(includesOverview:false))
                for (int i = 0; i < ids.Length; i++)
                    views[i] = domain.CapturePresentationView(sequence, RuntimeStatus.Running, false,
                        metrics, null, seed, domain.OwnerFor(ids[i]), visionPrepared:i>0);
            return views;
        }
        // Detached live ledger, not the older policy-observation checkpoint. Read-only diagnostics.
        public AiBudgetState[] CaptureDiagnosticBudgets()=>scheduler.Owners.Select(o=>o.Budget.Capture()).ToArray();
        public AiBudgetState CaptureDiagnosticBudget(string ownerId)
        {
            if(string.IsNullOrWhiteSpace(ownerId))throw new ArgumentException("A diagnostic budget owner is required.",nameof(ownerId));
            var owner=scheduler.Owners.SingleOrDefault(o=>o.OwnerId==ownerId);
            if(owner==null)throw new ArgumentException("Unknown diagnostic budget owner.",nameof(ownerId));
            return owner.Budget.Capture();
        }
        public bool DiagnosticFactoryExitUsable(int id,PlayableEntityKind kind)=>domain.DiagnosticFactoryExitUsable(id,kind);
        public int? WinnerTeam=>domain.WinnerTeam;
    }
    internal sealed partial class PlayableDomain
    {
        internal string[] DiagnosticOwnerIds=>Owners.Select(OwnerName).ToArray();
        internal int DiagnosticUnitCount=>units.Count;
        internal int DiagnosticBuildingCount=>buildings.Count;
        internal bool DiagnosticFactoryExitUsable(int id,PlayableEntityKind kind)=>buildings.TryGetValue(id,out var b)&&b.Kind==PlayableBuildingKind.Factory&&PlayableUnitRules.Supported(kind)&&TryFactoryExit(b,kind,out _);
    }
}
