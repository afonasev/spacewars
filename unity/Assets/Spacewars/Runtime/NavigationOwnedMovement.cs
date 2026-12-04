using System;
using System.Text;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    public sealed partial class NavigationSession
    {
        internal int OwnedMovementPublications{get;private set;}
        // Non-authoritative diagnostics: not checkpoint/solver state and never
        // consulted by admission, publication or motion decisions.
        internal int LastNavigationStepPath{get;private set;}
        [NonSerialized] private Action<NavigationSession> movementDiagnosticObserver;
        internal Action<NavigationSession> MovementDiagnosticObserver{get=>movementDiagnosticObserver;set=>movementDiagnosticObserver=value;}
        // 0=not reached, positive codes identify the first no-op cause.
        internal int LastOwnedMovementNullReason{get;private set;}
        internal string LastOwnedMovementNullDetail{get;private set;}
        internal int LastOwnedMovementNullActor{get;private set;}
        internal long LastOwnedMovementNullGroup{get;private set;}
        internal string LastOwnedMovementComputation{get;private set;}
        internal int LastTrafficDispatchStage{get;private set;}
        internal string LastAnswerNamesFailure{get;private set;}
        internal string LastResultBatchFailure{get;private set;}
        internal long OwnedMovementRefusals{get;private set;}
        internal int LastOwnedMovementRefusal{get;private set;}
        internal string LastOwnedMovementRefusalMessage{get;private set;}
        private bool RefuseOwnedMovement(int stage,Exception error=null){OwnedMovementRefusals++;LastOwnedMovementRefusal=stage;LastOwnedMovementRefusalMessage=error?.Message;return false;}
        internal long LastOwnedMovementPublicationAllocatedBytes{get;private set;}=-1;
#if UNITY_EDITOR
        internal Action OwnedMovementPreparationBoundary;
#endif
        private sealed class PreparedMovement:NavOwnedStorage,IDisposable
        {
            private static readonly long HeaderBytes=NavStorageLayout.ObjectBytesBound(typeof(PreparedMovement)),ObservationBytes=NavStorageLayout.ValueBytes(typeof(NavigationLiveGroupObservation)),GroupBytes=NavStorageLayout.ValueBytes(typeof(RebindGroup)),AttemptBytes=NavStorageLayout.ValueBytes(typeof(RebindAttempt)),LeaseBytes=NavStorageLayout.ValueBytes(typeof(RebindLease));
            private static long Align(long n)=>checked((n+7)/8*8);
            private static long Layout(int actors,int groups,int attempts,int leases)=>checked(HeaderBytes+7*32L+8L*actors+Align(actors)+Align(groups*ObservationBytes)+Align(groups*GroupBytes)+Align(attempts*AttemptBytes)+Align(leases*LeaseBytes)+Align(9*4L));
            internal readonly NavigationInstalledExecutionOwner[] Installed;internal readonly bool[] Detached;
            internal readonly NavigationLiveGroupObservation[] GroupSources;internal readonly RebindGroup[] Changes;internal readonly RebindAttempt[] Attempts;internal readonly int[] Revisions;
            internal NavigationTrafficAuthority SourceTraffic,Traffic,RetiredTraffic;
            internal NavPreparedCrowdStep Frame;internal NavigationCommandAuthority Backing;internal NavigationHostRoot Host;internal NavigationAdmissionStorage SourceAdmission,Admission;
            internal NavigationCommandSlots<long,GroupOrderState> Groups;internal NavigationCommandSlots<int,long> Members;
            internal NavigationCommandSlots<int,NavigationRequest> Pending,Allocating,Probes;
            internal NavigationCommandSlots<long,NavigationArrivalReservation> Ledger;
            internal NavigationCommandSlots<int,NavPoint> Goals,Reservations;internal NavigationCommandSlots<int,string> Identities;
            internal NavigationLiveArrivalTables Arrival;internal NavigationLiveArrivalLeaseTable LeaseTable;internal readonly RebindLease[] Leases;internal int LeaseRevision,LeaseTokenRevision;
            internal CertifiedRouteKernel Worker;internal long Operation,Publication,Sequence,Attachment,RequestsRevision,AnswersRevision,BarrierRevision,Retirement;
            internal int RequestsCount,AnswersCount,BarrierCount,ProbeCount,ChangeCount,InstalledCount,IngressCount;internal bool SuspendPending,MarchConfigured,Published,Destinations,AdmissionChanged,PrefixNoOpValidated;internal double MarchStretch;internal int MarchRevision;
            private bool disposed;
            private PreparedMovement(int actors,int groups,int attempts,int leases):base(Layout(actors,groups,attempts,leases))
            {Leases=new RebindLease[leases];Installed=new NavigationInstalledExecutionOwner[actors];Detached=new bool[actors];GroupSources=new NavigationLiveGroupObservation[groups];Changes=new RebindGroup[groups];Attempts=new RebindAttempt[attempts];Revisions=new int[9];Retain();}
            internal static PreparedMovement Create(int actors,int groups,int attempts,int leases,INavStorageReservation r){using(var a=new NavStorageAllocation(r.TryReserve)){a.Reserve(Layout(actors,groups,attempts,leases));return a.Register(new PreparedMovement(actors,groups,attempts,leases));}}
            public void Dispose(){if(disposed)return;disposed=true;Release();}
            internal override void ReleaseOwner()=>Dispose();
            protected override void ReleaseEdges()
            {
                SourceTraffic?.Release();Traffic?.Release();RetiredTraffic?.Release();Frame?.Release();LeaseTable?.Release();foreach(var row in Leases)row.Owner?.Release();foreach(var v in Installed)v?.Release();foreach(var v in GroupSources)v.ReleasePins();foreach(var v in Attempts)v.Owner?.Release();
                for(int i=0;i<ChangeCount;i++){if(Destinations)Changes[i].Next?.Release();Changes[i].Next?.ReleaseStorage();Changes[i].Retired?.Release();}
                Backing?.Release();Host?.Release();SourceAdmission?.Release();Admission?.Release();Groups?.Release();Members?.Release();Pending?.Release();Allocating?.Release();Probes?.Release();Ledger?.Release();Goals?.Release();Reservations?.Release();Identities?.Release();Arrival?.Release();
            }
        }
        private bool MovementHostCompatible(PreparedMovement c)
        {
            // Movement neither reads nor overwrites solver grants/frontiers. A
            // worker may consume or issue another quantum while this frame is
            // prepared; retaining its old quantum identity would starve motion.
            // Geometry, execution mode/generation and every actual authority
            // input below remain guarded. The latest Host root is left intact.
            var now=committedHostRoot;if(ReferenceEquals(now,c.Host))return true;
            return now!=null&&c.Host!=null&&ReferenceEquals(now.AuthorityGeometry,c.Host.AuthorityGeometry)&&now.TickQuantum==c.Host.TickQuantum&&now.QuantumGeneration==c.Host.QuantumGeneration;
        }
        private bool MovementAnswersCurrent(PreparedMovement c)
            =>barrierAnswers.Count==c.BarrierCount&&barrierPayloadRevision==c.BarrierRevision&&
              Answers.Count==c.AnswersCount&&Answers.Revision==c.AnswersRevision;

        private bool MovementMayLeaveAnswersPending(bool deferProducerAnswer)
        {
            if(barrierAnswers.Count==0&&Answers.Count==0)return true;
            return deferProducerAnswer&&FirstAnswerForMovement() is NavigationAnswer first&&first.Request.Entity<0;
        }

        // The worker can replace a pending request with its owned registration
        // without changing what the already computed crowd frame reads. Rebase
        // those exact aliases before preparing admission, then run all guards.
        private bool TryRebaseRegisteredMovement(PreparedMovement c)
        {
            long ingress=OwnedIngressPublications-c.IngressCount;
            if(ingress<=0||authorityOperationIdentity-c.Operation!=ingress||admissionPublicationIdentity-c.Publication!=ingress||
                Requests.Revision-c.RequestsRevision!=ingress||c.RequestsCount-Requests.Count!=ingress||!MovementAnswersCurrent(c)||
                !(pending is NavigationCommandSlots<int,NavigationRequest> current)||current.Count!=c.Pending.Count)return false;

            for(int i=0;i<c.Pending.SlotLimit;i++)if(c.Pending.TryReadSlot(i,out int id,out var before)&&
                (!current.TryGetValue(id,out var after)||!SamePendingMovementRequest(before,after)))return false;

            var nextPending=NavPhysicalMacro.Acquire(c,current);
            var nextAdmission=NavPhysicalMacro.Acquire(c,admissionOwner);
            c.Pending.Release();c.Pending=nextPending;c.Revisions[2]=nextPending.Revision;
            c.SourceAdmission?.Release();c.SourceAdmission=nextAdmission;
            c.Operation=authorityOperationIdentity;c.Publication=admissionPublicationIdentity;
            c.RequestsRevision=Requests.Revision;c.RequestsCount=Requests.Count;
            if(!MovementSourceCurrent(c))return false;
            return true;
        }

        private static bool SamePendingMovementRequest(NavigationRequest before,NavigationRequest after)
            =>ReferenceEquals(before,after)||before.Session==after.Session&&before.Request==after.Request&&before.Entity==after.Entity&&before.Order==after.Order&&
                ReferenceEquals(before.Geometry,after.Geometry)&&ReferenceEquals(before.BaseGeometry,after.BaseGeometry)&&
                SameBodyMember(before.MemberIdentity,after.MemberIdentity)&&before.HeldIdentity==after.HeldIdentity&&
                NavigationAdmissionMemberStorage.SamePoint(before.Start,after.Start)&&NavigationAdmissionMemberStorage.SamePoint(before.Goal,after.Goal)&&
                SamePendingMovementLocation(before.StartLocation,after.StartLocation)&&SamePendingMovementLocation(before.GoalLocation,after.GoalLocation);

        private static bool SamePendingMovementLocation(NavLocation? before,NavLocation? after)
            =>before.HasValue==after.HasValue&&(!before.HasValue||before.Value.SurfaceId==after.Value.SurfaceId&&NavigationAdmissionMemberStorage.SamePoint(before.Value.Position,after.Value.Position));

        private bool MovementSourceCurrent(PreparedMovement c)
        {
            bool compatibleHost=MovementHostCompatible(c);
            if(MovementDelayActor!=0)try{CaptureMovementDelaySources(c,compatibleHost);}catch{MovementDelaySourceMismatch=-1;}
            if(!compatibleHost&&MovementDiagnosticObserver!=null){
                var now=committedHostRoot;LastOwnedMovementNullDetail=string.Concat("host-quantum|pinnedSerial=",c.Host?.QuantumSerial,"|currentSerial=",now?.QuantumSerial,"|pinnedTick=",c.Host?.QuantumTick,"|currentTick=",now?.QuantumTick,"|pinnedB=",c.Host?.QuantumBudget,"|currentB=",now?.QuantumBudget,"|pinnedGeneration=",c.Host?.QuantumGeneration,"|currentGeneration=",now?.QuantumGeneration,"|bankPromoted=",creditBank==null?(long?)null:creditBank[NavigationAccruedCredits.Promoted],"|bankQueued=",creditBank==null?(long?)null:creditBank[NavigationAccruedCredits.Count]);
            }
            if(!ReferenceEquals(c.SourceTraffic,trafficAuthority)||c.SuspendPending!=SuspendPendingMovement||!physicalArrivalEnabled||admissionBatchDepth!=0||commandGroup!=null||!compatibleHost||!ReferenceEquals(groupCommandBacking,c.Backing)||!ReferenceEquals(admissionOwner,c.SourceAdmission)||authorityOperationIdentity!=c.Operation||admissionPublicationIdentity!=c.Publication||requestSequence!=c.Sequence||!ReferenceEquals(certifiedHost,c.Worker)||certifiedHostAttachmentIdentity!=c.Attachment||!ReferenceEquals(Crowd,c.Frame.SourceCrowd)||!c.Frame.SourceCurrent()||marchConfigured!=c.MarchConfigured||marchStretch!=c.MarchStretch||marchProfileRevision!=c.MarchRevision||!MovementAnswersCurrent(c)||Requests.Count!=c.RequestsCount||Requests.Revision!=c.RequestsRevision||!ReferenceEquals(groups,c.Groups)||c.Groups.Revision!=c.Revisions[0]||!ReferenceEquals(memberGroups,c.Members)||c.Members.Revision!=c.Revisions[1]||!ReferenceEquals(pending,c.Pending)||c.Pending.Revision!=c.Revisions[2]||!ReferenceEquals(allocating,c.Allocating)||c.Allocating.Revision!=c.Revisions[3]||!ReferenceEquals(arrivalLedger,c.Ledger)||c.Ledger.Revision!=c.Revisions[4]||!ReferenceEquals(retainedGoals,c.Goals)||c.Goals.Revision!=c.Revisions[5]||!ReferenceEquals(reservations,c.Reservations)||c.Reservations.Revision!=c.Revisions[6]||!ReferenceEquals(movementIdentities,c.Identities)||c.Identities.Revision!=c.Revisions[7]||(c.Probes==null?probes.Count!=0:!ReferenceEquals(probes,c.Probes)||c.Probes.Revision!=c.Revisions[8])||probes.Count!=c.ProbeCount||!ReferenceEquals(liveArrivalTables,c.Arrival)||c.Arrival.Count!=c.Attempts.Length||arrivalRetirementSequence!=c.Retirement||!ReferenceEquals(liveArrivalLeaseTable,c.LeaseTable)||(c.LeaseTable?.Revision??0)!=c.LeaseRevision||(c.LeaseTable?.Tokens.Revision??0)!=c.LeaseTokenRevision||arrivalProjectionLeases.Count!=c.Leases.Length||(liveArrivalLeaseTable?.Count??0)!=c.Leases.Length||installedExecutions.Count!=c.InstalledCount)return false;
            for(int i=0;i<c.GroupSources.Length;i++)if(!c.GroupSources[i].Owner.MatchesObservation(c.GroupSources[i]))return false;
            // This carrier does not read/write Work, History, epoch or the worker's
            // transient Working flag. Their revision may advance independently.
            // Keep owner/lifetime transitions guarded, and recheck the authority
            // prefix after its initial no-op proof so a newly ready result is not
            // skipped. Before that proof, let the ordinary prefix select fallback.
            for(int i=0;i<c.Attempts.Length;i++){var f=c.Attempts[i];var a=f.Owner.Record;if(!ReferenceEquals(c.Arrival.Attempts.OwnerFor(c.Arrival.SortedId(i)),f.Owner)||!MovementArrivalSourceCurrent(f,c.PrefixNoOpValidated))return false;}
            for(int i=0;i<c.Leases.Length;i++){var row=c.Leases[i];var lease=row.Owner.Record;if(!ReferenceEquals(c.LeaseTable.Tokens.OwnerFor(c.LeaseTable.AcquisitionToken(i)),row.Owner)||row.Owner.Revision!=row.Revision||!row.Values.Same(NavigationArrivalLeaseValues.Read(lease))||lease.Attached!=row.Attached||lease.StagingBytes!=row.Staging||!ReferenceEquals(lease.Provider,row.Provider)||!ReferenceEquals(lease.Projection,row.Projection)||!ReferenceEquals(row.Owner.RetirementPrevious,row.Previous)||!ReferenceEquals(row.Owner.RetirementNext,row.Next))return false;}
            for(int i=0;i<c.Installed.Length;i++)if(!ReferenceEquals(installedExecutions.OwnerFor(c.Frame.Source[i].Id),c.Installed[i])||c.Installed[i]!=null&&installedExecutions.IsDetached(c.Frame.Source[i].Id)!=c.Detached[i])return false;
            return true;
        }
        private static bool MovementArrivalSourceCurrent(RebindAttempt f,bool prefixProved)
        {var a=f.Owner.Record;return a.Reconstructing==f.Reconstructing&&a.Retiring==f.Retiring&&a.RestoredRetiringCompute==f.Restored&&a.Retirement==f.Retirement&&(!prefixProved||!ArrivalNeedsAuthorityPrefix(a));}
        private static bool ArrivalNeedsAuthorityPrefix(ArrivalAttempt a)
            =>!a.Retiring&&!a.Working&&!a.Reconstructing&&!a.Published&&a.SnapshotStatus!=NavArrivalStatus.Pending&&a.SnapshotStatus!=NavArrivalStatus.BudgetExhausted;
        private bool MovementPrefixNoOp(PreparedMovement c)
        {
            for(int i=0;i<c.Attempts.Length;i++){
                var a=c.Attempts[i].Owner.Record;
                if(ArrivalNeedsAuthorityPrefix(a)){RecordMovementNoOp(21,0,a.Group,"attempt-state");return false;}
                bool present=false;foreach(var intent in a.Intents)if(ReadyContainsRequest(c.Ledger,c.Allocating,intent.Request)){present=true;break;}if(!present){RecordMovementNoOp(22,0,a.Group,"ready-intent");return false;}
            }
            bool hasHeld=HasHeldActor();
            for(int i=0;i<c.Goals.SlotLimit;i++)
                if(c.Goals.TryReadSlot(i,out int id,out _)&&!c.Allocating.ContainsKey(id)&&Crowd.TryGet(id,out _)&&
                    c.Identities.TryGetValue(id,out var held)&&(hasHeld?!CurrentHeldBinding(held,id):held!=""))
                {
                    RecordMovementNoOp(23,id,0,"held-binding");return false;
                }
            return true;
        }
        private bool MovementCleanupNoOp(PreparedMovement c)
        {
            int ledgerLimit=c.Ledger.Count==0?0:c.Ledger.SlotLimit;
            foreach(var actor in c.Frame.After)if(MovementGoalCanBeReleased(actor)&&!c.Pending.ContainsKey(actor.Id)&&!c.Allocating.ContainsKey(actor.Id)){
                if(c.Goals.ContainsKey(actor.Id)){RecordMovementNoOp(31,actor.Id,0,"retained-goal",1,0);return false;}
                if(c.Reservations.ContainsKey(actor.Id)){RecordMovementNoOp(32,actor.Id,0,"reservation",1,0);return false;}
                for(int i=0;i<ledgerLimit;i++)if(c.Ledger.TryReadSlot(i,out _,out var row)&&row.Entity==actor.Id){RecordMovementNoOp(33,actor.Id,0,"arrival-ledger",row.Entity,0);return false;}
            }
            foreach(var group in c.GroupSources)for(int i=0;i<group.Version.Members.Count;i++){
                var member=((NavigationAuthorityMember)group.Version.Members[i]).Data;int at=c.Frame.Find(member.Entity);if(at<0){RecordMovementNoOp(34,member.Entity,group.Version.Data.GroupId,"member-actor-missing");return false;}var actor=c.Frame.After[at];
                if(actor.Incarnation!=member.Incarnation){RecordMovementNoOp(35,actor.Id,group.Version.Data.GroupId,"incarnation",actor.Incarnation,member.Incarnation);return false;}
                if(actor.MobilityRevision!=member.MobilityRevision){RecordMovementNoOp(36,actor.Id,group.Version.Data.GroupId,"mobility-revision",actor.MobilityRevision,member.MobilityRevision);return false;}
                int reservation=c.Reservations.ContainsKey(actor.Id)?actor.Id:0;if(member.Reservation!=reservation){RecordMovementNoOp(37,actor.Id,group.Version.Data.GroupId,"member-reservation",member.Reservation,reservation);return false;}
                var phase=c.Allocating.ContainsKey(actor.Id)?GroupMemberPhase.Allocating:member.FormationReleased?GroupMemberPhase.Combat:actor.Held?GroupMemberPhase.Held:c.Pending.ContainsKey(actor.Id)?GroupMemberPhase.PendingRoute:actor.Moving?GroupMemberPhase.March:actor.Outcome==NavigationOutcome.Arrived?GroupMemberPhase.Arrived:actor.Outcome==NavigationOutcome.Unreachable?GroupMemberPhase.Unreachable:actor.Outcome==NavigationOutcome.Blocked||actor.Outcome==NavigationOutcome.Rejected?GroupMemberPhase.Blocked:GroupMemberPhase.Stopped;
                if(member.Phase!=phase){RecordMovementNoOp(38,actor.Id,group.Version.Data.GroupId,"member-phase",(int)member.Phase,(int)phase);return false;}
            }
            return true;
        }
        private void RecordMovementNoOp(int reason,int actor,long group,string field,long actual=0,long expected=0)
        {
            LastOwnedMovementNullReason=reason;LastOwnedMovementNullActor=actor;LastOwnedMovementNullGroup=group;
            if(MovementDiagnosticObserver==null)return;
            LastOwnedMovementNullDetail=string.Concat(field,"|actor=",actor,"|group=",group,"|actual=",actual.ToString(System.Globalization.CultureInfo.InvariantCulture),"|expected=",expected.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        private bool PrepareMovementMarch(PreparedMovement c,double dt,NavigationRetentionBudget.Scope scope)
        {
            if(!c.MarchConfigured)return true;
            if(c.GroupSources.Length>0)c.Frame.AllowRepairCertificateReuse=physicalHostBudget.AllocationAdmission==null;
            using(EnterTransport()){
                if(!MovementSourceCurrent(c))return false;
                foreach(var observation in c.GroupSources)
                    if(!MarchRecordMatches(c.Groups[observation.Version.Data.GroupId],observation.Version))return false;
            }
            using var heldQueries = c.Frame.Working.ObserveHeldForQueries(c.GroupSources.Length > 0 && physicalHostBudget.AllocationAdmission == null);
            foreach(var observation in c.GroupSources){
                var next=GroupMarch.PrepareOwned(c.Frame,observation.Version,c.Installed,c.Detached,c.Members,c.MarchStretch,c.MarchRevision,dt,scope.OwnedReservation(),UsesRecastGroundRoutes,physicalHostBudget);
                if(next!=null)c.Changes[c.ChangeCount++]=new RebindGroup{Source=observation,Next=next};
            }return true;
        }
        // Host computation reads pinned immutable inputs. Pure Host frontier changes
        // commute with this paid movement frame; authority maps, actor headers,
        // attachment and arrival/order observations must still match exactly.
        private bool? TryPublishOwnedMovement(double dt,bool deferProducerAnswer,out bool needsCleanup)
        {
            needsCleanup=false;
            using var phaseTiming=Spacewars.Simulation.PerformanceProfile.Measure(Spacewars.Simulation.ProfileStage.NavOwnedMotion);
            int actors,groupCount,attemptCount,leaseCount;long publication,operation;NavCrowd sourceCrowd;
            using(EnterTransport()){
                bool answersAllowed=MovementMayLeaveAnswersPending(deferProducerAnswer);
                if(!physicalArrivalEnabled||admissionBatchDepth!=0||commandGroup!=null||Crowd.HasPreferredMotion||!answersAllowed||arrivalProjectionLeases.Count>0&&liveArrivalLeaseTable==null||probes.Count>0&&!(probes is NavigationCommandSlots<int,NavigationRequest>)||groupCommandBacking==null||!(groups is NavigationCommandSlots<long,GroupOrderState>)||!(memberGroups is NavigationCommandSlots<int,long>)||!(pending is NavigationCommandSlots<int,NavigationRequest>)||!(allocating is NavigationCommandSlots<int,NavigationRequest>)||!(arrivalLedger is NavigationCommandSlots<long,NavigationArrivalReservation>)||!(retainedGoals is NavigationCommandSlots<int,NavPoint>)||!(reservations is NavigationCommandSlots<int,NavPoint>)||!(movementIdentities is NavigationCommandSlots<int,string>)||liveArrivalTables==null){RecordMovementNoOp(11,0,0,"eligibility",!physicalArrivalEnabled?1:admissionBatchDepth!=0?2:commandGroup!=null?3:Crowd.HasPreferredMotion?4:!answersAllowed?(barrierAnswers.Count!=0?5:6):arrivalProjectionLeases.Count>0&&liveArrivalLeaseTable==null?7:probes.Count>0&&!(probes is NavigationCommandSlots<int,NavigationRequest>)?8:groupCommandBacking==null?9:!(groups is NavigationCommandSlots<long,GroupOrderState>)?10:!(memberGroups is NavigationCommandSlots<int,long>)?11:!(pending is NavigationCommandSlots<int,NavigationRequest>)?12:!(allocating is NavigationCommandSlots<int,NavigationRequest>)?13:!(arrivalLedger is NavigationCommandSlots<long,NavigationArrivalReservation>)?14:!(retainedGoals is NavigationCommandSlots<int,NavPoint>)?15:!(reservations is NavigationCommandSlots<int,NavPoint>)?16:!(movementIdentities is NavigationCommandSlots<int,string>)?17:18);return null;}
                if(!CanOwnAdmissionProjection()){RecordMovementNoOp(11,0,0,"raw-ingress");return null;}
                actors=Crowd.Units.Count;groupCount=groups.Count;attemptCount=liveArrivalTables.Count;leaseCount=liveArrivalLeaseTable?.Count??0;publication=admissionPublicationIdentity;operation=authorityOperationIdentity;sourceCrowd=Crowd;
            }
            if(!TryOpenMotionScope(publication,out var scope))return RefuseOwnedMovement(1);
            using(scope){PreparedMovement c=null;MotionPublication publicationRecord=null;NavigationMotionAdoption adoption=null;try{
                c=PreparedMovement.Create(actors,groupCount,attemptCount,leaseCount,scope.OwnedReservation());c.Frame=NavPreparedCrowdStep.Create(sourceCrowd,actors,scope.OwnedReservation());
                using(EnterTransport()){
                    if(operation!=authorityOperationIdentity||!ReferenceEquals(sourceCrowd,Crowd)||publication!=admissionPublicationIdentity||actors!=Crowd.Units.Count||groupCount!=groups.Count||attemptCount!=liveArrivalTables.Count||leaseCount!=(liveArrivalLeaseTable?.Count??0)||!MovementMayLeaveAnswersPending(deferProducerAnswer)){MotionSourceContended=true;return RefuseOwnedMovement(2);}
                    c.SourceTraffic=NavPhysicalMacro.Acquire(c,trafficAuthority);c.SuspendPending=SuspendPendingMovement;c.Operation=authorityOperationIdentity;c.Publication=publication;c.Sequence=requestSequence;c.Attachment=certifiedHostAttachmentIdentity;c.Worker=certifiedHost;c.RequestsRevision=Requests.Revision;c.RequestsCount=Requests.Count;c.IngressCount=OwnedIngressPublications;Answers.ObserveState(out c.AnswersRevision,out c.AnswersCount);c.BarrierCount=barrierAnswers.Count;c.BarrierRevision=barrierPayloadRevision;c.InstalledCount=installedExecutions.Count;c.ProbeCount=probes.Count;c.MarchConfigured=marchConfigured;c.MarchStretch=marchStretch;c.MarchRevision=marchProfileRevision;c.Retirement=arrivalRetirementSequence;
                    c.Backing=NavPhysicalMacro.Acquire(c,groupCommandBacking);c.Host=NavPhysicalMacro.Acquire(c,committedHostRoot);c.SourceAdmission=NavPhysicalMacro.Acquire(c,admissionOwner);c.Arrival=NavPhysicalMacro.Acquire(c,liveArrivalTables);c.LeaseTable=NavPhysicalMacro.Acquire(c,liveArrivalLeaseTable);c.LeaseRevision=c.LeaseTable?.Revision??0;c.LeaseTokenRevision=c.LeaseTable?.Tokens.Revision??0;
                    c.Groups=NavPhysicalMacro.Acquire(c,(NavigationCommandSlots<long,GroupOrderState>)groups);c.Revisions[0]=c.Groups.Revision;c.Members=NavPhysicalMacro.Acquire(c,(NavigationCommandSlots<int,long>)memberGroups);c.Revisions[1]=c.Members.Revision;
                    c.Pending=NavPhysicalMacro.Acquire(c,(NavigationCommandSlots<int,NavigationRequest>)pending);c.Revisions[2]=c.Pending.Revision;c.Allocating=NavPhysicalMacro.Acquire(c,(NavigationCommandSlots<int,NavigationRequest>)allocating);c.Revisions[3]=c.Allocating.Revision;
                    c.Ledger=NavPhysicalMacro.Acquire(c,(NavigationCommandSlots<long,NavigationArrivalReservation>)arrivalLedger);c.Revisions[4]=c.Ledger.Revision;c.Goals=NavPhysicalMacro.Acquire(c,(NavigationCommandSlots<int,NavPoint>)retainedGoals);c.Revisions[5]=c.Goals.Revision;c.Reservations=NavPhysicalMacro.Acquire(c,(NavigationCommandSlots<int,NavPoint>)reservations);c.Revisions[6]=c.Reservations.Revision;c.Identities=NavPhysicalMacro.Acquire(c,(NavigationCommandSlots<int,string>)movementIdentities);c.Revisions[7]=c.Identities.Revision;
                    c.Probes=NavPhysicalMacro.Acquire(c,probes as NavigationCommandSlots<int,NavigationRequest>);c.Revisions[8]=c.Probes?.Revision??0;c.Frame.Observe();
                    for(int i=0;i<actors;i++){c.Installed[i]=NavPhysicalMacro.Acquire(c,installedExecutions.OwnerFor(c.Frame.Source[i].Id));c.Detached[i]=c.Installed[i]!=null&&installedExecutions.IsDetached(c.Frame.Source[i].Id);}
                    int at=0;for(int i=0;i<c.Groups.SlotLimit;i++)if(c.Groups.TryReadSlot(i,out long id,out _)){if(!(c.Groups.OwnerFor(id)is NavigationLiveGroup owner))return null;c.GroupSources[at++]=owner.ObserveForCopy(ObserveLiveWriteToken());}
                    for(int i=1;i<c.GroupSources.Length;i++){var value=c.GroupSources[i];int j=i;while(j>0&&c.GroupSources[j-1].Version.Data.GroupId>value.Version.Data.GroupId){c.GroupSources[j]=c.GroupSources[j-1];j--;}c.GroupSources[j]=value;}
                    for(int i=0;i<attemptCount;i++){var a=c.Arrival.Attempts[c.Arrival.SortedId(i)];if(a.StorageOwner==null)return null;c.Attempts[i]=new RebindAttempt{Owner=NavPhysicalMacro.Acquire(c,a.StorageOwner),Revision=a.StorageOwner.Revision,Working=a.Working,Reconstructing=a.Reconstructing,Retiring=a.Retiring,Restored=a.RestoredRetiringCompute,Retirement=a.Retirement};}
                    for(int i=0;i<leaseCount;i++){var lease=c.LeaseTable.Tokens[c.LeaseTable.AcquisitionToken(i)];if(lease.StorageOwner==null)return null;ref var row=ref c.Leases[i];row.Owner=NavPhysicalMacro.Acquire(c,lease.StorageOwner);row.Values=NavigationArrivalLeaseValues.Read(lease);row.Revision=row.Owner.Revision;row.Attached=lease.Attached;row.Staging=lease.StagingBytes;row.Provider=lease.Provider;row.Projection=lease.Projection;row.Previous=row.Owner.RetirementPrevious;row.Next=row.Owner.RetirementNext;}
                }
                using(NavStorageScratch.Reserve(scope.OwnedReservation(),RebindStagingScratchBound(actors,0,navigationGeometry.Obstacles.Count)))using(EnterTransport()){if(!MovementSourceCurrent(c)){MotionSourceContended=true;return RefuseOwnedMovement(3);}if(!MovementPrefixNoOp(c))return null;c.PrefixNoOpValidated=true;}
                if (c.SuspendPending) ApplyPendingDirections(c.Frame.After, c.Pending, c.Allocating);
                if(!PrepareMovementMarch(c,dt,scope)){MotionSourceContended=true;return RefuseOwnedMovement(4);}
                c.Traffic=NavigationTrafficAuthority.Prepare(c.SourceTraffic,c.Frame,c.Installed,c.Detached,c.Members,terrain,scope.OwnedReservation());
                using(NavStorageScratch.Reserve(scope.OwnedReservation(),RebindStagingScratchBound(actors,0,navigationGeometry.Obstacles.Count))){MarkTerminalContactComponents(c.Frame,c.GroupSources,c.GroupSources.Length,c.Installed,c.Detached,c.Pending,c.Allocating);c.Frame.Compute(dt,stationaryGroundReceiver,additionalStationaryGroundReceivers,additionalStationaryGroundCount);
                    if(c.SuspendPending)FacePendingGroupOrders(c.Frame,c.Pending,c.Groups,dt);
                    if(UsesRecastGroundRoutes)foreach(var observation in c.GroupSources){int index=-1;for(int j=0;j<c.ChangeCount;j++)if(ReferenceEquals(c.Changes[j].Source.Owner,observation.Owner)){index=j;break;}var current=index<0?observation.Version:c.Changes[index].Next;var completed=GroupMarch.CompleteRecastOwned(c.Frame,current,scope.OwnedReservation());if(completed!=null){if(index<0){index=c.ChangeCount++;c.Changes[index]=new RebindGroup{Source=observation,Next=completed};}else{c.Changes[index].Next.ReleaseStorage();c.Changes[index].Next=completed;}}}
                    CaptureMovementDelay(1,c.Frame.Motion,c.Frame.Proposals,c.Frame.Preferred);}
#if UNITY_EDITOR
                OwnedMovementPreparationBoundary?.Invoke();
#endif
                if(MovementDiagnosticObserver!=null){var trace=new StringBuilder();for(int i=0;i<c.Frame.After.Length;i++){var before=c.Frame.Before[i];var after=c.Frame.After[i];if(i>0)trace.Append(';');trace.Append(after.Id).Append(':').Append(before.Position.X.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(before.Position.Z.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append('/').Append(before.Heading.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append('/').Append(before.Moving).Append("->").Append(after.Position.X.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(after.Position.Z.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append('/').Append(after.Heading.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append('/').Append(after.Moving).Append(" cap=").Append(c.Frame.Preferred[i].ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append(" yield=").Append(c.Frame.Motion[i].Yielding);}LastOwnedMovementComputation=trace.ToString();}
                using(EnterTransport()){
                    if(!MovementSourceCurrent(c)&&!TryRebaseRegisteredMovement(c)){MotionSourceContended=true;return RefuseOwnedMovement(5);}
                    if(!MovementCleanupNoOp(c)){needsCleanup=true;return null;}
                }
                c.Admission=PrepareAdmissionProjection(c.Groups,c.Pending,c.Sequence,checked(c.Publication+1),c.Operation,scope,c.SourceAdmission,rebindGroups:c.Changes,rebindGroupCount:c.ChangeCount);
                for(int i=0;i<c.ChangeCount;i++)c.Changes[i].Next.Retain();c.Destinations=true;publicationRecord=PrepareMotionPublication(c,c.Frame,c.Operation,false,scope,out adoption);scope.Attach(c);
                Action<object> publish=_=>{
                    EnterMotionPublication(publicationRecord,adoption);
                    bool current=MovementSourceCurrent(c);
                    MotionSourceContended|=!current;
                    if(!current||scope.IsCancelled||c.Operation>long.MaxValue-3||OwnedMovementPublications==int.MaxValue)throw new InvalidOperationException("Prepared movement lost final source.");
                    var token=ObserveLiveWriteToken();for(int i=0;i<c.ChangeCount;i++)c.Changes[i].Source.Owner.ValidateMarchWrite(c.Changes[i].Source,token);
                    long before=GC.GetAllocatedBytesForCurrentThread();BeginMotionWrite(publicationRecord);
                    for(int i=0;i<c.ChangeCount;i++){ref var change=ref c.Changes[i];change.Retired=change.Source.Version;change.Source.Owner.ApplyMarchNoThrow(change.Next);}
                    c.RetiredTraffic=trafficAuthority;trafficAuthority=c.Traffic;c.Traffic=null;c.Frame.ApplyNoThrow();if(PublishAdmissionOwnerNoThrow(c.Admission)){c.Admission=null;c.AdmissionChanged=true;}authorityOperationIdentity=c.Operation+3;OwnedMovementPublications++;c.Destinations=false;c.Published=true;CompleteMotionPublication(publicationRecord,adoption);LastOwnedMovementPublicationAllocatedBytes=GC.GetAllocatedBytesForCurrentThread()-before;
                };
                using(EnterTransport())scope.Publish(c,publish);scope.ResolveCommitted();ThrowMotionPublicationFailure();CaptureRecastMovementReceipt(c.Frame);if(c.AdmissionChanged)SignalHost();return true;
            }catch(InvalidOperationException error){
                if(c?.Published==true)throw;
                if(error.InnerException is GroundMotionRefusal receiver)refusedGroundReceiver=receiver.Entity;
                if(error is StaleAdmissionProjection)MotionSourceContended=true;
                return RefuseOwnedMovement(6,error);
            }finally{try{EndMotionPreparation(publicationRecord,adoption);}finally{c?.Dispose();}}}
        }
        private static bool TerminalMemberMatches(NavUnit actor,NavigationAuthorityMember.Values member,NavigationAuthorityGroup.Values order,NavigationInstalledExecutionOwner installed,bool detached)
        {
            var request=installed?.Request.Request;var identity=request?.MemberIdentity;
            return !actor.Held&&!detached&&actor.Incarnation==member.Incarnation&&actor.MobilityRevision==member.MobilityRevision&&member.OrderRevision==order.OrderRevision&&
                actor.InstalledGroupId==order.GroupId&&actor.InstalledRevision==order.OrderRevision&&request!=null&&request.Entity==actor.Id&&request.Request==actor.InstalledRequest&&request.Order==actor.InstalledOrder&&
                identity!=null&&identity.Incarnation==member.Incarnation&&identity.MobilityRevision==member.MobilityRevision&&identity.GroupId==order.GroupId&&identity.OrderRevision==order.OrderRevision;
        }
        private void MarkTerminalContactComponents(NavPreparedCrowdStep frame,NavigationLiveGroupObservation[] groups,int groupCount,NavigationInstalledExecutionOwner[] installed,bool[] detached,NavigationCommandSlots<int,NavigationRequest> pending,NavigationCommandSlots<int,NavigationRequest> allocating)
        {
            Array.Clear(frame.TerminalSeeds,0,frame.TerminalSeeds.Length);
            // Exact slot completion remains available. A compact human Move
            // may also settle as a group once every moving member is nearby.
            if(UsesRecastGroundRoutes){
                for(int g=0;g<groupCount;g++){
                    var group=groups[g].Version;var order=group.Data;
                    if(order.Kind!=PlayableCommandKind.Move&&order.Kind!=PlayableCommandKind.AttackMove)continue;
                    MarkCompactGroupArrival(frame, group, installed, detached, pending, allocating);
                    for(int m=0;m<group.Members.Count;m++){
                        var member=(NavigationAuthorityMember)group.Members[m];int row=frame.Find(member.Data.Entity);
                        if(row<0||pending.ContainsKey(member.Data.Entity)||allocating.ContainsKey(member.Data.Entity))continue;
                        var actor=frame.After[row];var owner=installed[row];
                        if(!TerminalMemberMatches(actor,member.Data,order,owner,detached[row])||!member.Data.HasGoal||!member.GoalLocation.HasValue)continue;
                        var corridor=owner.Corridor.Corridor;
                        if(corridor.Request!=actor.InstalledRequest||corridor.Order!=actor.InstalledOrder||corridor.Group!=order.GroupId||corridor.RootRevision!=order.OrderRevision||corridor.ActivationRevision!=member.Data.OrderRevision||corridor.Incarnation!=actor.Incarnation||corridor.Mobility!=actor.MobilityRevision)continue;
                        var endpoint=corridor.Endpoint;
                        if(!endpoint.Equals(member.GoalLocation.Value)||!endpoint.Position.Equals(member.Data.Goal)||!RecastAssignedTerminal(actor,endpoint,Crowd.Geometry,terrain,profile.ArrivalTolerance))continue;
                        frame.TerminalSeeds[row]=true;
                    }
                }
                CompleteTerminalSeeds(frame);return;
            }
            for(int groupIndex=0;groupIndex<groupCount;groupIndex++){var observation=groups[groupIndex];
                var order=observation.Version.Data;var originalLocation=observation.Version.OriginalLocation;if(order.Kind!=PlayableCommandKind.Move&&order.Kind!=PlayableCommandKind.AttackMove||!originalLocation.HasValue)continue;
                // Assigned-slot Arrived is deliberately not a seed: the original
                // typed common point must lie inside this actor's legal footprint.
                int seed=-1;
                for(int memberIndex=0;memberIndex<observation.Version.Members.Count;memberIndex++){var member=((NavigationAuthorityMember)observation.Version.Members[memberIndex]).Data;int row=frame.Find(member.Entity);if(row<0||pending.ContainsKey(member.Entity)||allocating.ContainsKey(member.Entity))continue;var actor=frame.After[row];
                    if(!TerminalMemberMatches(actor,member,order,installed[row],detached[row]))continue;
                    double dx=actor.Position.X-order.OriginalGoal.X,dz=actor.Position.Z-order.OriginalGoal.Z;if(dx*dx+dz*dz>actor.Radius*actor.Radius)continue;
                    var goal=originalLocation.Value;if(!goal.Position.Equals(order.OriginalGoal)||!Crowd.Geometry.IsFree(actor.Position,actor.Radius)||!Crowd.Geometry.IsFree(goal.Position,0))continue;
                    if(terrain==null){if(goal.SurfaceId!=NavLocation.FlatSurface||actor.Location.SurfaceId!=NavLocation.FlatSurface)continue;}
                    else {var support=terrain.SupportAt(actor.Position);if(support==null||!ReferenceEquals(support,terrain.SupportAt(goal.Position))||!terrain.IsValidLocation(goal,0)||!terrain.TryLocate(actor.Position,actor.Radius,out var here)||!here.Equals(actor.Location)||!terrain.SupportsFootprint(actor.Position,actor.Radius)||!terrain.TryLocate(goal.Position,0,out var covered)||!covered.Equals(goal))continue;}
                    seed=row;break;
                }
                if(seed<0)continue;
                int head=0,tail=0;frame.TerminalSeeds[seed]=true;frame.YieldQueue[tail++]=seed;
                while(head<tail){int at=frame.YieldQueue[head++];var a=frame.After[at];for(int memberIndex=0;memberIndex<observation.Version.Members.Count;memberIndex++){var member=((NavigationAuthorityMember)observation.Version.Members[memberIndex]).Data;int row=frame.Find(member.Entity);if(row<0||frame.TerminalSeeds[row]||pending.ContainsKey(member.Entity)||allocating.ContainsKey(member.Entity))continue;var b=frame.After[row];if(!TerminalMemberMatches(b,member,order,installed[row],detached[row])||b.Team!=a.Team||!HasPhysicalContactCertificate(a,b))continue;frame.TerminalSeeds[row]=true;frame.YieldQueue[tail++]=row;}}
            }
            CompleteTerminalSeeds(frame);
        }
        private void MarkCompactGroupArrival(NavPreparedCrowdStep frame, NavigationAuthorityGroup group,
            NavigationInstalledExecutionOwner[] installed, bool[] detached,
            NavigationCommandSlots<int, NavigationRequest> pending, NavigationCommandSlots<int, NavigationRequest> allocating)
        {
            var order = group.Data;
            if (order.Kind != PlayableCommandKind.Move || order.Origin != PlayableOrderOrigin.Human ||
                group.Members.Count < 2 || !group.OriginalLocation.HasValue) return;

            // The original layout sizes the parking area. Each unit can stop
            // anywhere inside it, without claiming another member's exact place.
            double reach = 0, largestRadius = 0;
            var center = order.OriginalGoal;
            for (int i = 0; i < group.Members.Count; i++)
            {
                var member = (NavigationAuthorityMember)group.Members[i];
                if (!member.Data.HasGoal) continue;
                var point = member.Data.Goal;
                double dx = point.X - center.X, dz = point.Z - center.Z;
                reach = Math.Max(reach, dx * dx + dz * dz);
                int row = frame.Find(member.Data.Entity);
                if (row >= 0) largestRadius = Math.Max(largestRadius, frame.After[row].Radius);
            }
            reach = Math.Sqrt(reach) + 2 * largestRadius;
            double reachSquared = reach * reach;
            int count = 0;
            for (int i = 0; i < group.Members.Count; i++)
            {
                var member = (NavigationAuthorityMember)group.Members[i];
                int row = frame.Find(member.Data.Entity);
                if (row < 0) continue;
                var actor = frame.After[row];
                if (pending.ContainsKey(actor.Id) || allocating.ContainsKey(actor.Id)) return;
                if (!actor.Moving && actor.Outcome == NavigationOutcome.Arrived) continue;
                if (!actor.Moving || !member.GoalLocation.HasValue ||
                    !TerminalMemberMatches(actor, member.Data, order, installed[row], detached[row])) return;

                var goal = member.GoalLocation.Value;
                double dx = actor.Position.X - center.X, dz = actor.Position.Z - center.Z;
                var corridor = installed[row].Corridor;
                // A nearby slot across a wall or an untraversed portal cannot
                // authorize completion. Use the currently bound motor route.
                if (!corridor.Corridor.Endpoint.Equals(goal) || frame.RecastRoutes[row] == null ||
                    dx * dx + dz * dz > reachSquared ||
                    actor.Location.SurfaceId != group.OriginalLocation.Value.SurfaceId ||
                    (frame.Formation[row].Flags & NavFormationFrameHint.Directional) != 0 ||
                    NavRecastIntervals.NextPortal(frame.RecastRoutes[row], frame.RecastStates[row].Cursor) < frame.RecastRoutes[row].Legs.Count ||
                    !actor.GoalLocation.Equals(goal) || !frame.Working.ValidLocation(actor.Location, actor.Radius) ||
                    !frame.Working.ClearTerminalTerrain(actor, goal.Position)) return;
                frame.YieldQueue[count++] = row;
            }

            for (int i = 0; i < count; i++) frame.TerminalSeeds[frame.YieldQueue[i]] = true;
        }

        internal static bool RecastAssignedTerminal(NavUnit actor,NavLocation goal,NavGeometry geometry,IPlayableTerrain terrain,double tolerance)
        {
            if(actor.Held||!actor.GoalLocation.HasValue||!actor.GoalLocation.Value.Equals(goal)||!actor.Goal.Equals(goal.Position)||actor.Location.SurfaceId!=goal.SurfaceId)return false;
            double dx=actor.Position.X-goal.Position.X,dz=actor.Position.Z-goal.Position.Z;
            if(dx*dx+dz*dz>tolerance*tolerance||!geometry.IsFree(actor.Position,actor.Radius)||!geometry.IsFree(goal.Position,actor.Radius))return false;
            if(terrain==null)return actor.Location.SurfaceId==NavLocation.FlatSurface;
            return terrain.IsValidLocation(actor.Location,actor.Radius)&&terrain.IsValidLocation(goal,actor.Radius)&&terrain.TryLocate(actor.Position,actor.Radius,out var here)&&here.Equals(actor.Location);
        }
        private static void CompleteTerminalSeeds(NavPreparedCrowdStep frame)
        {
            for(int row=0;row<frame.After.Length;row++)if(frame.TerminalSeeds[row]){
                var actor=frame.After[row];actor.Moving=false;actor.Outcome=NavigationOutcome.Arrived;actor.blockedSeconds=0;actor.noProgressTicks=0;actor.routeIndex=actor.route.Length;actor.localIndex=actor.localRoute.Length;
            }
        }
        private bool HasPhysicalContactCertificate(NavUnit a,NavUnit b)=>Crowd.PhysicalSupportContact(a,b);
    }
}
