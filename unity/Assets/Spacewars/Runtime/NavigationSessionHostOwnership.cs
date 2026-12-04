using System;
using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    public sealed partial class NavigationSession
    {
        private sealed class PhysicalAnswerBackpressure : Exception {}
        internal sealed class PhysicalIngressRefused : InvalidOperationException {internal PhysicalIngressRefused(string message):base(message){}}
        // Initialized only when the physical host path claims this session.
        // A single ledger then owns both the committed root and all candidates.
        private NavigationRetentionBudget physicalHostBudget;
        private NavigationHostRoot committedHostRoot;
        // Derived only from the published owners read under the transport gate.
        // The memo must not keep retired navigation graphs alive.
        private readonly WeakReference<NavigationAdmissionStorage> boundedAdmission = new(null);
        private long admissionPublicationBytes;
        private readonly ReadyAnswerBound rowAnswerBound = new();
        private readonly ReadyAnswerBound deliveredAnswerBound = new();

        internal bool HasPhysicalHostRoot {get{using(EnterTransport())return committedHostRoot!=null;}}
        internal bool UseLegacyHost {get{using(EnterTransport())return !physicalArrivalEnabled&&committedHostRoot==null;}}
        internal NavigationRetentionBudget PhysicalHostBudget
        {
            get{using(EnterTransport())return physicalHostBudget;}
        }
        // Bound the authority destination from the same concrete layouts used
        // by single Ready publication. Map/route history is borrowed. Include a
        // concurrent birth, both supported publication carriers, staging scratch,
        // whole mutable map copies and conservative complete COW-page rewrites.
        private long LivePublicationBound()
        {
            int actors=checked(Crowd.Units.Count+1),attempts=arrivalAttempts.Count,leases=arrivalProjectionLeases.Count,groupCount=groups.Count;
            long bytes=checked(NavStorageLayout.Charge(NavigationPreparedReady.Layout(actors,attempts,leases))+NavStorageLayout.Charge(PreparedResultBatch.Layout(1,actors,attempts,1,groupCount))+
                NavStorageScratch.LeaseBytes+Math.Max(RebindStagingScratchBound(actors,Math.Max(1,retainedGoals.Count),navigationGeometry.Obstacles.Count),8192L+4096L*actors+1024L*attempts+512L*leases));
            if(motionAuthority!=null){
                // Composed preparation keeps the crowd and its receiver proof
                // live alongside the result carrier. The terrain trace uses a
                // separate scratch lease while it emits the physical suffix.
                long traceScratch=Crowd.ParallelSelectScratchBound;
                foreach(var execution in installedExecutions.Values)
                    if(execution.StorageOwner?.Corridor.ProviderOwner.Provider is PartitionNavigationProvider provider)
                        traceScratch=Math.Max(traceScratch,provider.TraceScratchBound);
                // One sequential detour lattice can be needed before any poses
                // are published, even when the result FIFO is empty.
                bytes=checked(bytes+NavPreparedCrowdStep.StorageBytesForFrame(actors)+NavMotionTranscript.ReceiverHeadroom(actors)+
                    NavStorageScratch.LeaseBytes+traceScratch+NavLocalRepairWorkspace.StorageBytesFor(profile));
            }
            long Root(object value)=>(value as NavOwnedStorage)?.StorageBytes??0;
            long Pages(NavPagedList<NavOwnedStorage> values)=>values==null?0:checked(values.ForkReserveBytes+values.AppendGrowthBytes(8,Math.Max(1,values.Count)));
            if(groupCommandBacking!=null)bytes=checked(bytes+Root(groupCommandBacking.Pending)+Root(groupCommandBacking.Ledger)+Root(groupCommandBacking.Failures));
            if(liveArrivalTables!=null)bytes=checked(bytes+Root(liveArrivalTables)+Root(liveArrivalTables.Attempts)+Root(liveArrivalTables.References)+Root(liveArrivalTables.Ids));
            if(admissionOwner!=null){
                if(!boundedAdmission.TryGetTarget(out var prior)||!ReferenceEquals(prior,admissionOwner)){
                    long immutableBytes=checked(Root(admissionOwner)+Pages(admissionOwner.Groups)+Pages(admissionOwner.Requests));
                    for(int g=0;g<admissionOwner.Groups.Count;g++){
                        var group=(NavigationAdmissionGroupStorage)admissionOwner.Groups[g];
                        immutableBytes=checked(immutableBytes+Root(group)+Pages(group.Members)+group.Members.Count*NavigationAdmissionMemberStorage.MemberCharge);
                    }
                    admissionPublicationBytes=immutableBytes;
                    boundedAdmission.SetTarget(admissionOwner);
                }
                bytes=checked(bytes+admissionPublicationBytes+NavStorageScratch.LeaseBytes+64L+8L*(groupCount+pending.Count+probes.Count)+NavStorageLayout.Charge(96L+8L*groupCount)+NavStorageLayout.Charge(96L+8L*(pending.Count+probes.Count)));
            }
            if(groupCommandBacking!=null)for(int slot=0;slot<groupCommandBacking.Groups.SlotLimit;slot++){
                if(!groupCommandBacking.Groups.TryReadSlot(slot,out long key,out _))continue;
                var version=((NavigationLiveGroup)groupCommandBacking.Groups.OwnerFor(key)).ImmutableVersion;
                bytes=checked(bytes+version.StorageBytes+NavStorageLayout.Charge(NavStorageLayout.ObjectBytesBound(typeof(NavigationPreparedGroupWrite)))+NavStorageScratch.LeaseBytes+NavStorageLayout.ObjectBytesBound(typeof(GroupOrderState))+NavStorageLayout.ObjectBytesBound(typeof(GroupMemberState)));
                if(version.Members is NavPagedList<NavOwnedStorage> pages)bytes=checked(bytes+Pages(pages));else bytes=checked(bytes+NavPagedList<NavOwnedStorage>.InitialStorageBytes+((NavOwnedStorage)version.Members).StorageBytes);
                bytes=checked(bytes+version.Members.Count*NavigationAuthorityMember.MemberCharge);
            }
            return bytes;
        }
        internal bool TryOpenPhysicalHostScope(NavigationPreparationKind kind,long owner,long publication,
            out NavigationRetentionBudget.Scope scope)
            =>TryOpenPhysicalHostScope(kind,owner,publication,out scope,out _);
        internal bool TryOpenPhysicalHostScope(NavigationPreparationKind kind,long owner,long publication,
            out NavigationRetentionBudget.Scope scope,out bool resolvingRefusal)
        {
            NavigationRetentionBudget budget;Action resume;
            using(EnterTransport()){
                if(physicalHostBudget==null)physicalHostBudget=new NavigationRetentionBudget();
                budget=physicalHostBudget;resume=HostChanged;
                long publicationBound=LivePublicationBound();
                budget.ObservePublicationBound(publicationBound);
                int actors=Crowd.Units.Count;
                long install=checked(BirthHeadroom(actors)+publicationBound);
                if(!budget.TryProtectLive(install,actors)){scope=null;resolvingRefusal=false;return false;}
                int barriers=checked(barrierAnswers.Count+Answers.InstanceCapacity);
                budget.ObserveLiveShape(actors,barriers);

                long answerBytes=0;
                if(committedHostRoot!=null)
                    answerBytes=Math.Max(rowAnswerBound.Read(committedHostRoot.Rows),deliveredAnswerBound.Read(committedHostRoot.Delivered));
                Answers.ObserveState(out var answerRevision,out var answerCount);
                for(int i=0;i<answerCount;i++)
                    answerBytes=MaxReadyBytes(answerBytes,Answers.ReadPreparedAt(answerRevision,i));
                foreach(var answer in barrierAnswers)
                    answerBytes=MaxReadyBytes(answerBytes,answer);
                if(answerBytes>0)install=checked(install+ReadyInstallationCommonBytes(barriers)+answerBytes);
                if(!budget.TryProtectLive(install)){scope=null;resolvingRefusal=false;return false;}
            }
            return budget.TryOpenScope(kind,owner,publication,out scope,resume,out resolvingRefusal);
        }
        private static readonly Func<long,NavOwnedStorage,long> MaxReadyRowBytes =
            (bytes,row)=>MaxReadyBytes(bytes,((NavigationHostRow)row).Answer);

        private sealed class ReadyAnswerBound
        {
            private readonly WeakReference<NavCowDictionary<NavNameKey,NavOwnedStorage>.Node> root = new(null);
            private long bytes;

            internal long Read(NavCowDictionary<NavNameKey,NavOwnedStorage> rows)
            {
                if(rows.Count==0)return 0;
                var current=rows.SealedValueRoot;
                if(current==null)return rows.FoldValues(0L,MaxReadyRowBytes);
                if(root.TryGetTarget(out var previous)&&ReferenceEquals(previous,current))return bytes;
                bytes=rows.FoldValues(0L,MaxReadyRowBytes);
                root.SetTarget(current);
                return bytes;
            }
        }

        private static long MaxReadyBytes(long bytes,NavigationAnswer answer)
            =>answer?.Status==NavSolveStatus.Ready?Math.Max(bytes,ReadyInstallationAnswerBytes(answer)):bytes;

        // The caller releases its pin after traversal or after preparing a fork.
        // Capture never follows mutable in-flight dictionaries under the gate.
        internal NavigationHostRoot PinCommittedHostRoot()
        {
            using(EnterTransport()){
                var root=committedHostRoot;
                root?.Retain();return root;
            }
        }
        internal bool TryObservePhysicalIngress(out NavigationRequest request,out NavigationAdmissionPin observed)
        {
            using(EnterTransport()){
                RejectTransferCallbackReentry();
                if(commandGroup!=null||admissionBatchDepth!=0||
                    !Requests.TryPeek(out request)||!QuantumIngressAllowed(request)||!Admission.Contains(request)||IsArrivalRequest(request)){
                    request=null;observed=default;return false;
                }
                observed=new NavigationAdmissionPin(admissionOwner,admission);return true;
            }
        }
        // Called inside the host-root publication. The request retains its authority
        // and mailbox owner while other requests take their turn at ingress.
        private void DeferPhysicalRecastIngress(NavigationRequest request)
        {
            if((accruedCreditsEnabled||RoutePort.LanRoutes?.IsWaiting(request.Request)==true)&&
                commandGroup==null&&admissionBatchDepth==0&&UsesRecastGroundRoutes&&
                QuantumIngressAllowed(request)&&Admission.Contains(request))
                Requests.TryRotateOwnedHead(request);
        }
        internal bool RotateRecordedGroundIngress(NavigationRequest expected)
        {
            using (EnterTransport())
                return !TickQuantaEnabled && commandGroup == null && admissionBatchDepth == 0 &&
                    Admission.Contains(expected) && Requests.TryRotateOwnedHead(expected);
        }
        internal void PrioritizePhysicalRecastIngress()
        {
            using (EnterTransport())
            {
                if (!UsesRecastGroundRoutes || !accruedCreditsEnabled || commandGroup != null ||
                    admissionBatchDepth != 0 || committedHostRoot?.QuantumRunnable != true) return;
                // Each alternate grant starts with the oldest eligible request. The
                // intervening grants can advance an urgent request past moving units.
                bool oldestFirst = (committedHostRoot.QuantumSerial & 1) == 0;
                PrioritizeGroundIngressLocked(oldestFirst, committedHostRoot.AdmissionPrefix);
            }
        }

        internal void PrioritizeGroundIngressLocked(bool oldestFirst, long admittedThrough)
        {
            Requests.ObserveState(out var revision, out int count);
            if (count < 2) return;
            var first = Requests.ReadPreparedAt(revision, 0);
            if (first.Request > admittedThrough || !Admission.Contains(first) || IsArrivalRequest(first)) return;
            int selected = 0;
            long oldest = first.Request;
            if (!oldestFirst && IsUrgentGroundRequest(first)) return;
            for (int i = 1; i < count; i++)
            {
                var other = Requests.ReadPreparedAt(revision, i);
                if (other.Request > admittedThrough || !Admission.Contains(other) || IsArrivalRequest(other)) continue;
                if (oldestFirst ? other.Request >= oldest : !IsUrgentGroundRequest(other)) continue;
                selected = i;
                oldest = other.Request;
                if (!oldestFirst) break;
            }
            if (selected != 0) Requests.TryPromoteOwned(revision, selected);
        }

        private bool IsUrgentGroundRequest(NavigationRequest request) =>
            Crowd.TryGet(request.Entity, out var actor) &&
            (!actor.Moving || actor.blockedSeconds > 0 || PendingRouteRequiresBraking(actor, request));
        // Scope.Attach and all preparation happen before entering transportGate.
        // The callback is a short, validated authority transition: ingress
        // removal/registration and root installation become capture-visible at
        // the same boundary. The old root and births release after the gate.
        internal void PublishPhysicalHostRoot(NavigationRetentionBudget.Scope scope,
            NavigationHostRoot expected,NavigationHostRoot candidate,Action publishAuthority,NavigationRequest deferred=null)
        {
            using var measured=PerformanceProfile.Measure(ProfileStage.HostPublish);
            if(scope==null||candidate==null||publishAuthority==null||!candidate.IsImmutableCaptureRoot)
                throw new ArgumentException("Missing sealed physical host publication.");
            NavigationHostRoot retired=null;
            scope.Publish(candidate,_=>{
                using(EnterTransport()){
                    RejectTransferCallbackReentry();
                    if(!ReferenceEquals(physicalHostBudget,scope.Identity)||
                       !ReferenceEquals(committedHostRoot,expected))
                        throw new PhysicalIngressRefused("Physical host publication lost its source root.");
                    publishAuthority();
                    if(deferred!=null)DeferPhysicalRecastIngress(deferred);
                    candidate.Retain();retired=committedHostRoot;
                    committedHostRoot=candidate;
                }
            });
            try{scope.ResolveCommitted();}
            finally{retired?.Release();}
        }
        // The caller has already prepared and sealed scheduler Submit, provider,
        // row and FIFO outside transportGate. Only the exact mailbox handoff
        // and root replacement are performed at the authority boundary.
        internal void PublishRegisteredPhysicalHost(NavigationRetentionBudget.Scope scope,
            NavigationHostRoot expected,NavigationHostRoot candidate,NavigationAdmission observed,
            NavigationRequest ingress,NavNameKey key)
        {
            if(observed==null||ingress==null||candidate==null||
                !candidate.Rows.TryGetValue(key,out var entry)||!(entry is NavigationHostRow row)||
                !candidate.Requests.TryGetValue(key,out var requestOwner)||
                !(requestOwner is NavigationHostRequest physicalRequest)||
                !ReferenceEquals(physicalRequest.Request,row.Request)||
                row.Request.Session!=ingress.Session||row.Request.Request!=ingress.Request)
                throw new ArgumentException("Prepared physical host row differs from ingress.");
            var owned=PublishOwnedPhysicalIngress(scope,expected,candidate,observed,ingress,key,0);if(owned.HasValue){if(!owned.Value)throw new PhysicalIngressRefused("Owned physical ingress refused.");return;}
            using(EnterTransport())UseLegacyRegistrations();if(scope.Prepared==null)scope.Attach(candidate);
            ValidateScheduledRoute(ingress,row.Scheduled,observed);
            PublishPhysicalHostRoot(scope,expected,candidate,()=>{
                if(commandGroup!=null||admissionBatchDepth!=0||
                    Admission.Generation!=observed.Generation||
                    Admission.PublicationIdentity!=observed.PublicationIdentity||
                    !Admission.Contains(ingress)||registeredGraphKeys.ContainsKey(ingress))
                    throw new InvalidOperationException("Physical host ingress changed before publication.");
                if(!Requests.TryTransfer(head=>{
                    if(!ReferenceEquals(head,ingress))return false;
                    var canonical=physicalRequest.Request;
                    bool pendingOwner=pending.TryGetValue(ingress.Entity,out var pendingRequest)&&
                        ReferenceEquals(pendingRequest,ingress);
                    bool probeOwner=probes.TryGetValue(ingress.Entity,out var probeRequest)&&
                        ReferenceEquals(probeRequest,ingress);
                    if(!pendingOwner&&!probeOwner)return false;
                    registeredRoutes.Add(canonical);
                    try{
                        if(pendingOwner)pending[ingress.Entity]=canonical;
                        if(probeOwner)probes[ingress.Entity]=canonical;
                        registeredGraphKeys.Add(canonical,row.Scheduled.GraphKey);
                        PublishAdmission();
                        transportOwner.Transfer(canonical);return true;
                    }catch{
                        registeredGraphKeys.Remove(canonical);
                        if(pendingOwner)pending[ingress.Entity]=ingress;
                        if(probeOwner)probes[ingress.Entity]=ingress;
                        registeredRoutes.Remove(canonical);
                        PublishAdmission();
                        throw;
                    }
                },out var transferred)||!ReferenceEquals(transferred,ingress))
                    throw new InvalidOperationException("Physical host mailbox head changed before publication.");
            });
        }
        // Delivered retains the answer's owned route and corridor after its
        // active row is removed. The mailbox borrows that exact facade until
        // the host retires Delivered after authority consumption.
        internal bool PublishCompletedPhysicalHost(NavigationRetentionBudget.Scope scope,
            NavigationHostRoot expected,NavigationHostRoot candidate,NavNameKey key)
        {
            if(expected==null||candidate==null||
                !expected.Rows.TryGetValue(key,out var sourceEntry)||
                !(sourceEntry is NavigationHostRow sourceRow)||sourceRow.Answer==null||
                !candidate.Delivered.TryGetValue(key,out var deliveredEntry)||
                !ReferenceEquals(sourceEntry,deliveredEntry)||
                candidate.Rows.ContainsKey(key))
                throw new ArgumentException("Physical completion changed before publication.");
            var owned=PublishOwnedPhysicalCompletion(scope,expected,candidate,sourceRow);if(owned.HasValue)return owned.Value;
            if(scope.Prepared==null)scope.Attach(candidate);
            var answer=sourceRow.Answer;NavigationHostRequest retiredRegistrationRequest=null;NavDeclarationStorage retiredRegistrationRecipe=null;
            try{
                PublishPhysicalHostRoot(scope,expected,candidate,()=>{
                    RejectTransferCallbackReentry();
                    if(hostAllocationThread!=0)throw new PhysicalAnswerBackpressure();
                    int index=RegistrationIndex(answer.Request);
                    if(index<0||answer.Status==NavSolveStatus.Ready&&answer.Corridor==null||
                        answer.Corridor!=null&&
                        (!RegistrationGraphKey(answer.Request,out var graphKey)||
                         answer.Corridor.GraphKey!=graphKey||
                         answer.Corridor.ProviderBinding!=answer.Request.CertifiedProviderBinding))
                        throw new InvalidOperationException("Physical completion lost its registered authority.");
                    if(!Answers.TryEnqueue(answer))throw new PhysicalAnswerBackpressure();
                    // Match ordinary completion and cold mailbox/FIFO hydration.
                    // This compatibility publication still needs paid tracking
                    // preparation before it can claim a no-allocation final gate.
                    TrackCorridorAnswer(answer);
                    if(liveRegistrations!=null)liveRegistrations.ExtractNoThrow(index,out retiredRegistrationRequest,out retiredRegistrationRecipe);
                    else{registeredGraphKeys.Remove(answer.Request);registeredRoutes.RemoveAt(index);}
                    if(sourceRow.ArrivalToken!=0){
                        if(!arrivalProjectionLeases.TryGetValue(sourceRow.ArrivalToken,out var lease))throw new InvalidOperationException("Missing physical arrival owner at completion.");
                        ReleaseArrivalProjection(lease,"completion");
                    }
                });
                return true;
            }catch(PhysicalAnswerBackpressure){return false;}finally{retiredRegistrationRequest?.Release();retiredRegistrationRecipe?.Release();}
        }
        internal bool CanRetireDeliveredPhysicalAnswer(NavigationAnswer answer)
        {
            if(answer==null)throw new ArgumentNullException(nameof(answer));
            using(EnterTransport()){
                return !Answers.CopyItems().Contains(answer)&&
                    !(liveProbeAnswers!=null?liveProbeAnswers.Contains(answer):probeAnswers.Contains(answer))&&!barrierAnswers.Contains(answer)&&
                    !installedExecutions.Values.Any(state=>
                        ReferenceEquals(state.Corridor,answer.Corridor)||
                        ReferenceEquals(state.Profile,answer.Request.Profile)||
                        ReferenceEquals(state.MovementGeometry,answer.Request.Geometry)||
                        ReferenceEquals(state.BaseGeometry,answer.Request.BaseGeometry));
            }
        }
        private bool IsCurrentPhysicalAuthorityGeometry(NavigationRequest request)
        {
            if(request==null||committedHostRoot==null)return false;
            bool owned=false;
            foreach(var entry in committedHostRoot.Delivered)
                if(entry.Value is NavigationHostRow row&&ReferenceEquals(row.Request,request)){
                    owned=true;break;
                }
            if(!owned)return false;
            var candidate=request.BaseGeometry;
            if(candidate==null||candidate.HalfExtent!=navigationGeometry.HalfExtent||
                candidate.Revision!=navigationGeometry.Revision||
                candidate.Obstacles.Count!=navigationGeometry.Obstacles.Count)return false;
            for(int i=0;i<candidate.Obstacles.Count;i++)
                if(!candidate.Obstacles[i].GeometryEquals(navigationGeometry.Obstacles[i]))return false;
            return true;
        }
        internal void ReleaseCommittedHostRoot()
        {
            NavigationHostRoot retired;NavPagedList<long> retiredBank;
            using(EnterTransport()){
                if(hostAllocationThread!=0)throw new InvalidOperationException("Cannot release allocating physical host.");
                retired=committedHostRoot;committedHostRoot=null;retiredBank=creditBank;creditBank=null;
            }
            retired?.Release();retiredBank?.Release();
        }
    }
}
