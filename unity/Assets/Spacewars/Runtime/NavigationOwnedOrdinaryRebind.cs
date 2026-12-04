using System;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    public sealed partial class NavigationSession
    {
        private struct RebindGroup
        {
            internal NavigationLiveGroupObservation Source;
            internal NavigationAuthorityGroup Next,Retired;
            internal int Writes;
            internal bool HasGeometryEdits;
            internal GroupOrderState GeometryInput;
            internal NavigationAuthorityMember[] GeometryEdits;
            internal IDisposable GeometryScratch;

            internal void ReleaseDraft()
            {
                if(GeometryEdits!=null)foreach(var member in GeometryEdits)member?.ReleaseStorage();
                GeometryEdits=null;GeometryInput=null;
                GeometryScratch?.Dispose();GeometryScratch=null;
            }
        }
        private struct RebindDrain
        {
            internal NavigationHostAnswer Payload;
            internal bool Tracked,FirstPayload,External;internal int Slot,TransportCount;
            internal NavOwnedStorage RetiredTracking;internal NavigationHostRequest RetiredTransport;
        }
        private sealed partial class PreparedRebind
        {
            internal NavigationBarrierReceipt SourceBarrier,RetiredBarrier;internal long BarrierRevision;
            internal bool Ordinary;private bool ordinaryDestinations,mailboxDestinations;private int mailboxRetainedPrefix;
            internal readonly RebindGroup[] RebindGroups;internal readonly RebindDrain[] Drains;
            internal readonly NavigationRequest[] QueuedRequests;internal readonly NavigationAnswer[] AnswerRows;
            internal readonly NavOwnedStorage[] RetiredRequests,RetiredAnswers;
            internal readonly int FifoCount,BarrierCount;internal int GroupCount;
            internal NavigationCommandSlots<NavigationAnswer,NavigationHostAnswer> Tracking;
            internal int TrackingRevision,TrackingWrites;internal long SourceAnswerBytes,PostAnswerBytes;
            internal NavigationCommandSlots<int,long> SourceOrders,NextOrders;
            internal NavigationCommandSlots<int,NavPoint> SourceReservations,SourceGoals,NextReservations,NextGoals;
            internal NavigationCommandSlots<int,NavSolveStatus> SourceFailures,NextFailures;
            internal NavigationCommandSlots<int,NavigationRequest> SourceProbes,NextProbes,NextPending;
            internal NavigationLiveProbeAnswers SourceQueue,RetiredQueue;
            internal int OrderRevision,ReservationRevision,GoalRevision,FailureRevision,RegistrationRevision,ProbeRevision,QueueRevision;
            internal NavigationLiveRegistrations Registration;
            internal NavOwnedStorage RetiredPending,RetiredOrders,RetiredReservations,RetiredGoals,RetiredFailures,RetiredProbes;
            internal void SealOrdinaryDestinations(){for(int i=0;i<Actors.Length;i++)if(Actors[i].NextInstalled!=null){Actors[i].NextInstalled.Retain();Actors[i].InstalledDestination=true;}Core.Retain();coreDestination=true;Identities.Retain();identityDestination=true;NextPending.Retain();NextOrders.Retain();NextReservations.Retain();NextGoals.Retain();NextFailures.Retain();NextProbes?.Retain();NextLedger?.Retain();NextArrival?.Retain();if(Allocating!=null){Allocating.Retain();allocatingDestination=true;}if(RemovalIds==null)for(int i=0;i<GroupCount;i++)RebindGroups[i].Next.Retain();SealRemovalDestinations();ordinaryDestinations=true;mailboxDestinations=true;for(int i=0;i<Retries.Length;i++){var row=Retries[i];if(!row.Assigned&&!row.GeometryRejected&&!row.GeometryCarried&&!row.Removed)row.Next.Retain();mailboxRetainedPrefix=i+1;}}
            internal void TransferOrdinaryNoThrow(){TransferRemovalDestinations();ordinaryDestinations=mailboxDestinations=false;}
            internal void ReleaseGeometryDrafts()
            {
                for(int i=0;i<GroupCount;i++)RebindGroups[i].ReleaseDraft();
            }

            internal void ReleaseOrdinaryEdges(){
                ReleaseRemovalEdges();
                SourceBarrier?.Release();RetiredBarrier?.Release();foreach(var edge in RetiredAnswers)edge?.Release();foreach(var edge in RetiredRequests)edge?.Release();foreach(var request in QueuedRequests)request?.StorageOwner?.Release();foreach(var row in Drains){row.Payload?.Release();row.RetiredTracking?.Release();row.RetiredTransport?.Release();}
                Tracking?.Release();Registration?.Release();SourceOrders?.Release();SourceReservations?.Release();SourceGoals?.Release();SourceFailures?.Release();SourceProbes?.Release();SourceQueue?.Release();RetiredQueue?.Release();
                for(int i=0;i<GroupCount;i++){var row=RebindGroups[i];row.Source.ReleasePins();if(ordinaryDestinations&&RemovalIds==null)row.Next?.Release();row.Next?.ReleaseStorage();row.Retired?.Release();}
                if(mailboxDestinations)for(int i=0;i<mailboxRetainedPrefix;i++){var row=Retries[i];if(!row.Assigned&&!row.GeometryRejected&&!row.GeometryCarried&&!row.Removed)row.Next?.Release();}if(ordinaryDestinations){NextPending?.Release();NextOrders?.Release();NextReservations?.Release();NextGoals?.Release();NextFailures?.Release();NextProbes?.Release();NextLedger?.Release();NextArrival?.Release();}
                NextPending?.ReleaseStorage();NextOrders?.ReleaseStorage();NextReservations?.ReleaseStorage();NextGoals?.ReleaseStorage();NextFailures?.ReleaseStorage();NextProbes?.ReleaseStorage();RetiredPending?.Release();RetiredOrders?.Release();RetiredReservations?.Release();RetiredGoals?.Release();RetiredFailures?.Release();RetiredProbes?.Release();
            }
        }
        private bool OrdinaryRebindSourceCurrent(PreparedRebind c)
        {
            if(c.Bootstrap!=null&&(!EmptyCommandStateForProbe()||!Requests.HasInitialPreparedBacking||!ProbeBootstrapNamesCurrent(c.Bootstrap.Committed.CrowdNames)))return false;
            if(!RemovalSourceCurrent(c)||!RebindBalanceSourceCurrent(c)||!RebindHostBoundaryQuiescent()||c.GeometryDomain!=null&&!c.GeometryDomain.PreparedGeometryCurrent(c.GeometryDomainSource,c.Foundations))return false;
            if(!ReferenceEquals(barrierPayloads,c.SourceBarrier)||barrierPayloadRevision!=c.BarrierRevision||!ReferenceEquals(committedHostRoot,c.Host)||!ReferenceEquals(authorityOwners,c.SourceCore)||!ReferenceEquals(groupCommandBacking,c.Backing)||!ReferenceEquals(admissionOwner,c.SourceAdmission)||authorityOperationIdentity!=c.Operation||requestSequence!=c.Sequence||admissionPublicationIdentity!=c.Publication||commandGroup!=null||admissionBatchDepth!=0||hostAllocationThread!=c.AllocationThread||certifiedHostAttachmentIdentity!=c.Attachment||!ReferenceEquals(certifiedHost,c.Worker)||!ReferenceEquals(c.Bootstrap?.Allocating??allocating,c.SourceAllocating)||c.SourceAllocating.Revision!=c.AllocatingRevision||allocating.Count!=c.AllocatingRows||!ReferenceEquals(c.Bootstrap?.Pending??pending,c.SourcePending)||c.SourcePending.Revision!=c.PendingRevision||pending.Count!=c.PendingRows||!ReferenceEquals(ownedProbes,c.SourceProbes)||c.SourceProbes!=null&&(!ReferenceEquals(probes,c.SourceProbes)||c.SourceProbes.Revision!=c.ProbeRevision)||c.SourceProbes==null&&probes.Count!=0||!ReferenceEquals(liveProbeAnswers,c.SourceQueue)||c.SourceQueue!=null&&c.SourceQueue.Revision!=c.QueueRevision||ProbeAnswerCount!=c.FifoCount||barrierAnswers.Count!=c.BarrierCount||Requests.Count!=c.QueuedRequests.Length||Answers.Count!=c.AnswerRows.Length||Requests.Revision!=c.RequestsRevision||Answers.Revision!=c.AnswersRevision||!ReferenceEquals(c.Bootstrap?.Identities??movementIdentities,c.SourceIdentities)||c.SourceIdentities.Revision!=c.IdentityRevision||!ReferenceEquals(c.Bootstrap?.Orders??orders,c.SourceOrders)||c.SourceOrders.Revision!=c.OrderRevision||!ReferenceEquals(c.Bootstrap?.Reservations??reservations,c.SourceReservations)||c.SourceReservations.Revision!=c.ReservationRevision||!ReferenceEquals(c.Bootstrap?.Goals??retainedGoals,c.SourceGoals)||c.SourceGoals.Revision!=c.GoalRevision||!ReferenceEquals(c.Bootstrap?.Failures??technicalFailures,c.SourceFailures)||c.SourceFailures.Revision!=c.FailureRevision||!ReferenceEquals(liveRegistrations,c.Registration)||(c.Registration?.Revision??0)!=c.RegistrationRevision||Crowd.Units.Count!=c.Actors.Length||installedExecutions.Count!=c.InstalledCount||!ReferenceEquals(ownedAnswerTracking,c.Tracking)||(c.Tracking?.Revision??0)!=c.TrackingRevision||c.TrackingRevision>int.MaxValue-c.TrackingWrites||answerCorridorBytes!=c.SourceAnswerBytes||countedCorridorAnswers.Count!=0)return false;
            if(!RebindArrivalsCurrent(c)||c.GeometryChange&&!GeometryActorsCurrent(c))return false;
            if(c.FifoCount>0&&c.SourceQueue.EmptyReset==null)return false;
            for(int i=0;i<c.Actors.Length;i++){var row=c.Actors[i];if(!Crowd.TryGet(row.Id,out var actor)||!row.Matches(actor)||!ReferenceEquals(installedExecutions.OwnerFor(row.Id),row.Installed)||row.Installed!=null&&installedExecutions.IsDetached(row.Id)!=row.Detached||row.Group!=null&&!ReferenceEquals(row.Group.ImmutableVersion,row.Version))return false;}
            for(int i=0;i<c.Retries.Length;i++){var row=c.Retries[i];var request=row.Source?.Request;if(request==null){if(!c.GeometryChange||c.SourcePending.ContainsKey(row.Entity)||c.SourceAllocating.ContainsKey(row.Entity)||!c.SourceGoals.TryGetValue(row.Entity,out var goal)||!goal.Equals(row.Goal))return false;}else if(!(row.WasAllocating?c.SourceAllocating:c.SourcePending).TryGetValue(request.Entity,out var actual)||!ReferenceEquals(actual,request))return false;}
            for(int i=0;i<c.QueuedRequests.Length;i++)if(!ReferenceEquals(Requests.ReadPreparedAt(c.RequestsRevision,i),c.QueuedRequests[i]))return false;
            for(int i=0;i<c.Drains.Length;i++){
                var row=c.Drains[i];var answer=row.Payload.Answer;var actual=i<c.FifoCount?c.SourceQueue.AnswerAt(i):i<c.FifoCount+c.BarrierCount?barrierAnswers[i-c.FifoCount]:Answers.ReadPreparedAt(c.AnswersRevision,i-c.FifoCount-c.BarrierCount);
                if(!ReferenceEquals(actual,answer)||IsCorridorAnswerTracked(answer)!=row.Tracked||OwnedAnswerTrackingSlot(answer)!=row.Slot||!ReferenceEquals(answer.Request.StorageOwner.TransportOwner,transportOwner)||answer.Request.StorageOwner.TransportAnswers!=row.TransportCount||answer.Request.StorageOwner.TransportExternal!=row.External)return false;
            }
            for(int i=0;i<c.GroupCount;i++)if(!c.RebindGroups[i].Source.Owner.MatchesObservation(c.RebindGroups[i].Source))return false;
            return true;
        }
        private NavigationCommandSlots<K,V> CopyOrdinaryRebindMap<K,V>(PreparedRebind c,NavigationCommandSlots<K,V> source,INavStorageReservation r,int minimumCapacity=0)
        {
            int capacity=Math.Max(source.Capacity,minimumCapacity);var next=capacity==0?NavigationCommandSlots<K,V>.CreateEmptyOwned(r,source.UsesReferenceKeys):NavigationCommandSlots<K,V>.CreateOwned(capacity,r,source.UsesReferenceKeys);
            try{using(EnterTransport()){if(!(c.OrdinaryFailure?OrdinaryFailureSourceCurrent(c):c.ArrivalRetry?ArrivalRetrySourceCurrent(c):OrdinaryRebindSourceCurrent(c)))throw new NavigationCommandRefused("Rebind map changed.");next.CopyPreparedFrom(source);}return next;}catch{next.ReleaseStorage();throw;}
        }
        private bool? TryOwnedOrdinaryRebind(NavigationProfile target,PlayableDomain balanceDomain=null,PlayableProfile balanceProfile=null,NavGeometry geometryTarget=null,PlayableDomain geometryDomain=null,int[] removedActors=null)
        {
            int actors,retries,obstacles,fifo,barrier,requests,answers,attempts,leases,allocatingRows,pendingRows,registered;long publication;bool bootstrap;
            using(EnterTransport()){
                if(geometryTarget!=null&&!RebindHostBoundaryQuiescent())LastGeometryPreparationFailure=new InvalidOperationException("Geometry rebind waits for the active navigation host allocation boundary.");
                bootstrap=removedActors!=null&&groupCommandBacking==null&&commandGroup==null&&admissionBatchDepth==0&&RebindHostBoundaryQuiescent()&&EmptyCommandStateForProbe()&&Requests.HasInitialPreparedBacking&&probes.Count==0&&ProbeAnswerCount==0&&barrierAnswers.Count==0&&Answers.Count==0;
                if(!bootstrap&&(groupCommandBacking==null||commandGroup!=null||admissionBatchDepth!=0||!RebindHostBoundaryQuiescent()||!(pending is NavigationCommandSlots<int,NavigationRequest>)||!(allocating is NavigationCommandSlots<int,NavigationRequest>)||!(orders is NavigationCommandSlots<int,long>)||!(reservations is NavigationCommandSlots<int,NavPoint>)||!(retainedGoals is NavigationCommandSlots<int,NavPoint>)||!(movementIdentities is NavigationCommandSlots<int,string>)||!(technicalFailures is NavigationCommandSlots<int,NavSolveStatus>)||countedCorridorAnswers.Count!=0||probeAnswers.Count!=0||probes.Count>0&&ownedProbes==null))return null;
                if(geometryTarget==null&&pending.Count==0&&probes.Count==0&&ProbeAnswerCount==0&&barrierAnswers.Count==0&&Requests.Count==0&&Answers.Count==0)return null;
                var source=pending as NavigationCommandSlots<int,NavigationRequest>;
                for(int i=0;source!=null&&i<source.Capacity;i++)if(source.TryReadSlot(i,out _,out var row)&&(row?.StorageOwner==null||row.MemberIdentity==null||Member(row.Entity)==null))return null;
                var allocated=allocating as NavigationCommandSlots<int,NavigationRequest>;for(int i=0;allocated!=null&&i<allocated.Capacity;i++)if(allocated.TryReadSlot(i,out _,out var row)&&(row?.StorageOwner==null||row.MemberIdentity==null||Member(row.Entity)==null))return null;
                for(int i=0;i<Crowd.Units.Count;i++)if(Crowd.Units[i].StorageOwner==null)return null;
                if(!CanRebind)throw new InvalidOperationException("Navigation still has too many in-flight routes to rebind atomically.");
                registered=RegisteredRouteCount;actors=Crowd.Units.Count;pendingRows=pending.Count;allocatingRows=allocating.Count;retries=geometryTarget==null?checked(pendingRows+allocatingRows):retainedGoals.Count;attempts=liveArrivalTables?.Count??0;leases=liveArrivalLeaseTable?.Count??0;obstacles=Math.Max(navigationGeometry.Obstacles.Count,geometryTarget?.Obstacles.Count??0);fifo=ProbeAnswerCount;barrier=barrierAnswers.Count;requests=Requests.Count;answers=Answers.Count;publication=admissionPublicationIdentity;
            }
            if(target==null)throw new ArgumentNullException(nameof(target));if(!physicalHostBudget.TryOpenScope(NavigationPreparationKind.Admission,Generation,publication,out var scope,null,out bool resolvingRefusal)){
                if(geometryTarget!=null)LastGeometryPreparationFailure=new InvalidOperationException(resolvingRefusal?"Geometry admission waits for navigation scope resolution.":"Geometry admission scope capacity refused.");return false;
            }
            using(scope){PreparedRebind c=null;try{
                var r=scope.OwnedReservation();c=PreparedRebind.Create(actors,retries,r,fifo,barrier,requests,answers,balanceDomain?.PreparedBalanceRallyCount??0,attempts,leases,groupCapacity:geometryTarget==null?retries:Math.Max(retries,actors),foundations:geometryDomain?.PreparedGeometryFoundationCount??0,removals:removedActors?.Length??0);c.PrepareRemovalIds(removedActors,r);if(bootstrap)c.Bootstrap=PrepareEmptyProbeCommandBacking(scope);c.GeometryDomain=geometryDomain;c.GeometryDomainSource=geometryDomain?.Geometry;c.GeometryChange=geometryTarget!=null;c.PendingRows=pendingRows;c.AllocatingRows=allocatingRows;c.Ordinary=true;BindPreparedBalance(c,balanceDomain,balanceProfile);
                using(NavStorageScratch.Reserve(r,checked(RebindStagingScratchBound(actors,retries,obstacles)+retries*(NavStorageLayout.ObjectBytesBound(typeof(GroupOrderState))+NavStorageLayout.ObjectBytesBound(typeof(GroupMemberState)))))){
                    using(EnterTransport()){
                        if(Crowd.Units.Count!=actors||pending.Count!=pendingRows||allocating.Count!=allocatingRows||ProbeAnswerCount!=fifo||barrierAnswers.Count!=barrier||Requests.Count!=requests||Answers.Count!=answers||admissionPublicationIdentity!=publication)return false;
                        c.SourceBarrier=NavPhysicalMacro.Acquire(c,barrierPayloads);c.BarrierRevision=barrierPayloadRevision;c.Host=NavPhysicalMacro.Acquire(c,committedHostRoot);c.SourceCore=NavPhysicalMacro.Acquire(c,authorityOwners);c.Backing=NavPhysicalMacro.Acquire(c,groupCommandBacking);c.SourceAdmission=NavPhysicalMacro.Acquire(c,admissionOwner);c.SourcePending=NavPhysicalMacro.Acquire(c,c.Bootstrap?.Pending??(NavigationCommandSlots<int,NavigationRequest>)pending);c.PendingRevision=c.SourcePending.Revision;c.SourceAllocating=NavPhysicalMacro.Acquire(c,c.Bootstrap?.Allocating??(NavigationCommandSlots<int,NavigationRequest>)allocating);c.AllocatingRevision=c.SourceAllocating.Revision;
                        c.SourceOrders=NavPhysicalMacro.Acquire(c,c.Bootstrap?.Orders??(NavigationCommandSlots<int,long>)orders);c.OrderRevision=c.SourceOrders.Revision;c.SourceReservations=NavPhysicalMacro.Acquire(c,c.Bootstrap?.Reservations??(NavigationCommandSlots<int,NavPoint>)reservations);c.ReservationRevision=c.SourceReservations.Revision;c.SourceGoals=NavPhysicalMacro.Acquire(c,c.Bootstrap?.Goals??(NavigationCommandSlots<int,NavPoint>)retainedGoals);c.GoalRevision=c.SourceGoals.Revision;c.SourceFailures=NavPhysicalMacro.Acquire(c,c.Bootstrap?.Failures??(NavigationCommandSlots<int,NavSolveStatus>)technicalFailures);c.FailureRevision=c.SourceFailures.Revision;c.SourceIdentities=NavPhysicalMacro.Acquire(c,c.Bootstrap?.Identities??(NavigationCommandSlots<int,string>)movementIdentities);c.IdentityRevision=c.SourceIdentities.Revision;c.Registration=NavPhysicalMacro.Acquire(c,liveRegistrations);c.RegistrationRevision=c.Registration?.Revision??0;
                        c.SourceProbes=NavPhysicalMacro.Acquire(c,ownedProbes);c.ProbeRevision=c.SourceProbes?.Revision??0;c.SourceQueue=NavPhysicalMacro.Acquire(c,liveProbeAnswers);c.QueueRevision=c.SourceQueue?.Revision??0;c.Tracking=NavPhysicalMacro.Acquire(c,ownedAnswerTracking);c.TrackingRevision=c.Tracking?.Revision??0;c.SourceAnswerBytes=c.PostAnswerBytes=answerCorridorBytes;
                        c.Operation=authorityOperationIdentity;c.Sequence=c.NextSequence=requestSequence;c.Publication=publication;c.Worker=certifiedHost;c.Attachment=certifiedHostAttachmentIdentity;c.AllocationThread=hostAllocationThread;c.RequestsRevision=Requests.Revision;c.AnswersRevision=Answers.Revision;c.InstalledCount=installedExecutions.Count;ObserveRemovalSource(c);ObserveRebindActors(c);geometryDomain?.ObservePreparedGeometry(c.Foundations);if(!ObserveRebindArrivals(c))return null;
                        for(int i=0;i<requests;i++){var request=Requests.ReadPreparedAt(c.RequestsRevision,i);if(request?.StorageOwner==null)return null;request.StorageOwner.Retain();c.QueuedRequests[i]=request;}
                        for(int i=0;i<c.Drains.Length;i++){
                            var answer=i<fifo?c.SourceQueue.AnswerAt(i):i<fifo+barrier?barrierAnswers[i-fifo]:Answers.ReadPreparedAt(c.AnswersRevision,i-fifo-barrier);if(answer?.StorageOwner==null||!ReferenceEquals(answer.Request.StorageOwner?.TransportOwner,transportOwner)||answer.Request.StorageOwner.TransportAnswers<1)return null;
                            ref var row=ref c.Drains[i];row.Payload=NavPhysicalMacro.Acquire(c,answer.StorageOwner);row.FirstPayload=true;row.TransportCount=answer.Request.StorageOwner.TransportAnswers;row.External=answer.Request.StorageOwner.TransportExternal;for(int n=0;n<i;n++)if(ReferenceEquals(c.Drains[n].Payload,answer.StorageOwner))row.FirstPayload=false;row.Tracked=IsCorridorAnswerTracked(answer);row.Slot=OwnedAnswerTrackingSlot(answer);if(answer.Corridor!=null&&(!row.Tracked||row.Slot<0))return null;if(row.Tracked&&row.FirstPayload){c.TrackingWrites++;c.PostAnswerBytes=checked(c.PostAnswerBytes-answer.Corridor.EstimatedRetainedBytes);}if(i>=fifo+barrier)c.AnswerRows[i-fifo-barrier]=answer;
                        }
                        for(int i=0;i<c.Drains.Length;i++){int count=0;for(int n=0;n<c.Drains.Length;n++)if(ReferenceEquals(c.Drains[n].Payload.Answer.Request,c.Drains[i].Payload.Answer.Request))count++;if(count>c.Drains[i].TransportCount)return null;}
                        int at=0;for(int lane=0;lane<2;lane++){int capacity=lane==0?c.SourceAllocating.Capacity:c.GeometryChange?c.SourceGoals.Capacity:c.SourcePending.Capacity;for(int i=0;i<capacity;i++){
                            int entity;NavigationRequest request;NavPoint goal;
                            if(lane==0){if(!c.SourceAllocating.TryReadSlot(i,out entity,out request))continue;goal=request.Goal;}
                            else if(c.GeometryChange){if(!c.SourceGoals.TryReadSlot(i,out entity,out goal)||c.SourceAllocating.ContainsKey(entity))continue;c.SourcePending.TryGetValue(entity,out request);}
                            else{if(!c.SourcePending.TryReadSlot(i,out entity,out request))continue;goal=request.Goal;}
                            ref var row=ref c.Retries[at++];row.Source=NavPhysicalMacro.Acquire(c,request?.StorageOwner);row.Entity=entity;row.Goal=goal;row.WasAllocating=lane==0;row.Assigned=request!=null&&(row.WasAllocating||RebindAssigned(c,request));row.ActorIndex=-1;for(int n=0;n<actors;n++)if(c.Actors[n].Id==entity)row.ActorIndex=n;if(row.ActorIndex<0)return null;var fact=c.Actors[row.ActorIndex];if(fact.Group==null)return null;
                            row.GroupIndex=-1;row.MemberIndex=-1;for(int m=0;m<fact.Version.Members.Count;m++)if(((NavigationAuthorityMember)fact.Version.Members[m]).Data.Entity==entity)row.MemberIndex=m;if(row.MemberIndex<0)return null;
                            var current=((NavigationAuthorityMember)fact.Version.Members[row.MemberIndex]).Data;if(row.Assigned){if(current.OrderRevision!=request.MemberIdentity.OrderRevision||fact.Incarnation!=request.MemberIdentity.Incarnation||fact.Version.Data.GroupId!=request.MemberIdentity.GroupId)return null;c.AssignedCount++;continue;}
                            c.OrdinaryCount++;for(int g=0;g<c.GroupCount;g++)if(ReferenceEquals(c.RebindGroups[g].Source.Owner,fact.Group))row.GroupIndex=g;
                            if(row.GroupIndex<0){row.GroupIndex=c.GroupCount++;c.RebindGroups[row.GroupIndex].Source=fact.Group.ObserveForCopy(ObserveLiveWriteToken());}c.RebindGroups[row.GroupIndex].Writes++;
                        }}
                        if(c.PostAnswerBytes<0||!OrdinaryRebindSourceCurrent(c))return false;
                    }
                    using(PerformanceProfile.Measure(ProfileStage.WreckCore))c.Core=NavigationAuthorityOwners.CreateOwned(geometryTarget??(NavGeometry)c.SourceCore.Geometry.Facade,geometryTarget??(NavGeometry)c.SourceCore.NavigationGeometry.Facade,target,r);var nextProfile=(NavigationProfile)c.Core.Profile.Facade;var basis=(NavGeometry)c.Core.NavigationGeometry.Facade;bool compatible=SameNavigationBinding((NavigationProfile)c.SourceCore.Profile.Facade,nextProfile);
                    for(int i=0;i<actors;i++){ref var fact=ref c.Actors[i];fact.Preserve=!c.GeometryChange&&fact.Installed!=null&&compatible&&!fact.Detached&&fact.Active&&ReferenceEquals(fact.Installed.State.BaseGeometry,basis)&&fact.Installed.Corridor.Corridor.SurfaceProviderId==(terrain?.Id??NavLocation.FlatSurface)&&SameNavigationBinding(fact.Installed.State.Profile,nextProfile.ForUnit(fact.Radius,fact.TargetSpeed,fact.TargetTurn));}
                    if(c.GeometryChange)PrepareInstalledGeometryCarry(c,basis,compatible,r);
                    if(c.GeometryChange)for(int i=0;i<actors;i++)c.Actors[i].GeometryOutcome=Crowd.PrepareGeometryOutcome(c.Actors[i].Actor,basis);
                    using(PerformanceProfile.Measure(ProfileStage.WreckMaps)){
                    c.NextPending=NavigationCommandSlots<int,NavigationRequest>.CreateOwned(Math.Max(c.SourcePending.Capacity,c.OrdinaryCount),r);c.NextOrders=CopyOrdinaryRebindMap(c,c.SourceOrders,r);c.NextReservations=CopyOrdinaryRebindMap(c,c.SourceReservations,r);c.NextGoals=CopyOrdinaryRebindMap(c,c.SourceGoals,r);c.NextFailures=CopyOrdinaryRebindMap(c,c.SourceFailures,r);c.Identities=CopyOrdinaryRebindMap(c,c.SourceIdentities,r);
                    if(c.GeometryChange||c.AssignedCount>0||c.ArrivalAttempts.Length>0&&!PhysicalCompletionPruneIsNoOp(null)){int added=0;foreach(var retry in c.Retries)if(retry.Assigned&&!retry.WasAllocating&&!c.SourceAllocating.ContainsKey(retry.Entity))added++;c.Allocating=CopyOrdinaryRebindMap(c,c.SourceAllocating,r,checked(c.SourceAllocating.Count+added));c.NextLedger=CopyOrdinaryRebindMap(c,c.SourceLedger,r);}
                    if(c.GeometryChange){c.NextReservations.Clear();foreach(var actor in c.Actors)if(actor.Preserve&&c.SourceReservations.TryGetValue(actor.Id,out var retained))c.NextReservations.SetPreparing(actor.Id,retained);for(int slot=0;slot<c.NextLedger.Capacity;slot++)if(c.NextLedger.TryReadSlot(slot,out long key,out var entry)&&entry.State==NavArrivalReservationKind.InstalledExecution&&!PreservedEntity(c,entry.Entity))c.NextLedger.Remove(key);}
                    if(c.SourceProbes!=null){c.NextProbes=c.SourceProbes.Capacity==0?NavigationCommandSlots<int,NavigationRequest>.CreateEmptyOwned(r):NavigationCommandSlots<int,NavigationRequest>.CreateOwned(c.SourceProbes.Capacity,r);c.NextProbes.Seal();}
                    }
                    int geometryQueued=0;for(int i=0;i<retries;i++){
                        ref var row=ref c.Retries[i];
                        if(c.Removes(row.Entity)){row.Removed=true;if(row.Assigned)c.AssignedCount--;else c.OrdinaryCount--;if(!PrepareRebindCancellation(c,row.Entity,scope))return false;continue;}
                        if(row.GeometryCarried){c.OrdinaryCount--;continue;}
                        if(row.Assigned){var fact=c.Actors[row.ActorIndex];var assignedSource=row.Source.Request;var groupVersion=fact.Version;var memberData=((NavigationAuthorityMember)groupVersion.Members[row.MemberIndex]).Data;
                            if(!row.WasAllocating&&!PrepareRebindCancellation(c,row.Entity,scope))return null;
                            row.Next=NavigationHostRequest.CreateOwned(Generation,checked(++c.NextSequence),row.Entity,assignedSource.Order,nextProfile.ForUnit(fact.Radius,fact.TargetSpeed,fact.TargetTurn),RebindMovementGeometry(c,fact,basis),fact.Position,assignedSource.Goal,basis,RebindHeldIdentity(c,fact),new NavigationMemberIdentity(fact.Incarnation,fact.Mobility,groupVersion.Data.GroupId,memberData.OrderRevision,RemovalMembership(c,groupVersion.Data.GroupId,groupVersion.Data.MembershipRevision)),fact.Location,assignedSource.GoalLocation,null,r);c.Allocating.SetPreparing(row.Entity,row.Next.Request,row.Next);c.Identities.SetPreparing(row.Entity,row.Next.Request.HeldIdentity,row.Next.HeldIdentityOwner);continue;
                        }
                        if(c.NextLedger!=null&&!PrepareRebindCancellation(c,row.Entity,scope))return null;
                        ref var group=ref c.RebindGroups[row.GroupIndex];var actor=c.Actors[row.ActorIndex];var old=row.Source?.Request;GroupOrderState metadata;GroupMemberState member;
                        if(c.GeometryChange || c.RemovalIds!=null){
                            PrepareGeometryDraft(c,ref group,r);
                            metadata=group.GeometryInput;member=metadata.Members[row.MemberIndex].Copy();
                        }else{
                            using(EnterTransport()){
                                if(!OrdinaryRebindSourceCurrent(c))return false;
                                metadata=groups[c.Actors[row.ActorIndex].Version.Data.GroupId].CopyHeader();
                                member=metadata.Members[row.MemberIndex].Copy();
                            }
                        }
                        NavLocation goalLocation;bool goalValid;
                        if(UsesRecastGroundRoutes&&member.GoalLocation.HasValue){
                            goalLocation=member.GoalLocation.Value;
                            // Flat Recast matches own a typed flat endpoint without an authored map.
                            // Validate its saved layer just as strictly when rebuilding after an obstacle change.
                            goalValid=goalLocation.Position.Equals(row.Goal)&&(terrain!=null
                                ? terrain.IsValidLocation(goalLocation,actor.Radius)
                                : goalLocation.SurfaceId==NavLocation.FlatSurface);
                        }else goalValid=Crowd.Locate(row.Goal,actor.Radius,out goalLocation);
                        if(!goalValid||!basis.IsFree(row.Goal,actor.Radius)||c.GeometryChange&&geometryQueued+registered>=RouteRequestCapacity){
                            if(!c.GeometryChange)return null;
                            row.GeometryRejected=true;c.OrdinaryCount--;
                            if(old!=null){
                                c.NextFailures.Remove(row.Entity);
                                int nameIndex=c.PreparedBacking.CrowdNames.Find(row.Entity);
                                if(nameIndex<0)return false;
                                row.ArrivalFailureNames=NavigationPreparedCrowdNameWrite.CreateOwned(c.PreparedBacking.CrowdNames,nameIndex,old,r);
                            }else if(actor.Active&&actor.Installed.Request.Request.Goal.Equals(row.Goal)){
                                foreach(var foundation in c.Foundations){
                                    if(foundation.Footprint(c.GeometryDomain).DistanceSquared(row.Goal)>actor.Radius*actor.Radius)continue;
                                    // A permanent footprint closed the installed endpoint. Drop
                                    // the retained intent before a subsequent rebind can retry it.
                                    row.InstalledGoalClosedByFoundation=true;
                                    c.NextGoals.Remove(row.Entity);
                                    break;
                                }
                            }
                            continue;
                        }
                        row.Next=NavigationHostRequest.CreateOwned(Generation,checked(++c.NextSequence),row.Entity,checked(c.SourceOrders[row.Entity]+1),nextProfile.ForUnit(actor.Radius,actor.TargetSpeed,actor.TargetTurn),RebindMovementGeometry(c,actor,basis),actor.Position,row.Goal,basis,RebindHeldIdentity(c,actor),new NavigationMemberIdentity(actor.Incarnation,actor.Mobility,metadata.GroupId,member.OrderRevision,RemovalMembership(c,metadata.GroupId,metadata.MembershipRevision)),actor.Location,goalLocation,null,r);
                        if(c.GeometryChange)geometryQueued++;member.Goal=row.Goal;member.GoalLocation=goalLocation;member.HasGoal=true;member.MobilityRevision=actor.Mobility;member.Reservation=row.Entity;member.Phase=actor.Held?GroupMemberPhase.Held:member.FormationReleased?GroupMemberPhase.Combat:GroupMemberPhase.PendingRoute;
                        var prior=group.Next??group.Source.Version;var changed=NavigationAuthorityMember.CopyWithValuesOwned((NavigationAuthorityMember)prior.Members[row.MemberIndex],new NavigationAuthorityMember.Values(member),r);
                        if(c.GeometryChange || c.RemovalIds!=null)StageGeometryMember(ref group,row.MemberIndex,changed);
                        else{
                            try{var version=NavigationAuthorityGroup.CopyWithMemberAndMarchOwned(prior,row.MemberIndex,changed,new NavigationAuthorityGroup.Values(metadata),r);group.Next?.ReleaseStorage();group.Next=version;}finally{changed.ReleaseStorage();}
                        }
                        c.NextPending.AddPreparing(row.Entity,row.Next.Request,row.Next);c.NextOrders.SetPreparing(row.Entity,row.Next.Request.Order);c.NextReservations.SetPreparing(row.Entity,row.Goal);c.NextGoals.SetPreparing(row.Entity,row.Goal);c.NextFailures.Remove(row.Entity);c.Identities.SetPreparing(row.Entity,row.Next.Request.HeldIdentity,row.Next.HeldIdentityOwner);
                    }
                    if(c.GeometryChange){if(!PrepareRebindRetainedPrune(c,scope))return false;PrepareGeometryGroupResets(c,r);}
                    if(c.RemovalIds!=null)using(PerformanceProfile.Measure(ProfileStage.WreckRemoval))PrepareGeometryRemovals(c,scope);
                    c.Allocating?.Seal();c.NextLedger?.Seal();c.NextArrival?.SealPrepared();c.NextPending.Seal();c.NextOrders.Seal();c.NextReservations.Seal();c.NextGoals.Seal();c.NextFailures.Seal();c.Identities.Seal();
                    using(PerformanceProfile.Measure(ProfileStage.WreckAdmission))c.Admission=PrepareAdmissionProjection(c.RemovalGroups??groups,c.NextPending,c.NextSequence,checked(publication+1),c.Operation,scope,c.SourceAdmission,targetCore:c.Core,sourceProbes:c.NextProbes??probes,rebindGroups:c.RemovalIds==null?c.RebindGroups:null,rebindGroupCount:c.RemovalIds==null?c.GroupCount:0);
                }
                c.SealDestinations();scope.Attach(c);Action<object> publish=_=>{long before=GC.GetAllocatedBytesForCurrentThread();using(var mailbox=Requests.EnterPreparedWrite())using(var answers=Answers.EnterPreparedWrite()){
                    if(!OrdinaryRebindSourceCurrent(c)||scope.IsCancelled||c.Operation==long.MaxValue||OwnedRebindPublications==int.MaxValue)throw new InvalidOperationException("Prepared ordinary Rebind lost source.");
                    var token=ObserveLiveWriteToken();for(int g=0;g<c.GroupCount;g++)if(c.RebindGroups[g].Source.Generation>long.MaxValue-c.RebindGroups[g].Writes)throw new InvalidOperationException("Rebind group generation exhausted.");
                    if(c.GeometryChange){for(int g=0;g<c.GroupCount;g++)c.RebindGroups[g].Source.Owner.ValidateMarchWrite(c.RebindGroups[g].Source,token);}else foreach(var row in c.Retries)if(!row.Assigned)c.RebindGroups[row.GroupIndex].Source.Owner.ValidateWrite(c.RebindGroups[row.GroupIndex].Source,token,row.MemberIndex);
                    ValidateGeometryRemovals(c,scope);ValidateRebindRetirements(c);if(c.GeometryChange)foreach(var row in c.Retries)if(row.GeometryRejected&&row.ArrivalFailureNames!=null)row.ArrivalFailureNames.Validate(c.RemovalNames??c.PreparedBacking.CrowdNames);
                    answers.ValidateTakeBatch(c.AnswersRevision,c.AnswerRows.Length,c.AnswerRows,0,c.RetiredAnswers);if(c.Bootstrap==null)mailbox.ValidateDiscardAndAppend(c.RequestsRevision,c.QueuedRequests,c.OrdinaryCount,c.PreparedBacking.Mailbox,c.PreparedBacking.MailboxOwners,requestEnqueueValidator,requestTransferHandler,c.RetiredRequests);else mailbox.ValidateInitialAppend(c.RequestsRevision,requestEnqueueValidator,requestTransferHandler);
                    if(c.Bootstrap!=null){InstallProbeCommandBackingNoThrow(c.Bootstrap);mailbox.InstallNoThrow(c.Bootstrap.Mailbox,0,c.Bootstrap.Committed.MailboxOwners);}
                    c.RetiredCore=authorityOwners;authorityOwners=c.Core;geometry=(NavGeometry)c.Core.Geometry.Facade;navigationGeometry=(NavGeometry)c.Core.NavigationGeometry.Facade;profile=(NavigationProfile)c.Core.Profile.Facade;ApplyRebindMobilityNoThrow(c);Crowd.Rebind(profile);if(c.GeometryChange){c.GeometryDomain?.ApplyPreparedGeometryNoThrow(geometry,c.Foundations);Crowd.BindGeometryNoThrow(geometry);for(int i=0;i<c.Actors.Length;i++){ref var fact=ref c.Actors[i];if(fact.Preserve){fact.Actor.StorageOwner.SetInstalledNoThrow(fact.NextInstalled,false,null,out fact.RetiredInstalled);fact.InstalledDestination=false;}else fact.Actor.ApplyPreparedGeometryNoThrow(fact.GeometryOutcome,out fact.RetiredGlobal,out fact.RetiredLocal,out fact.RetiredInstalled);}installedCorridorBytes=c.CarryCorridorBytes;installedGeometryBytes=c.CarryGeometryBytes;}
                    c.RetiredPending=c.PreparedBacking.Pending;c.PreparedBacking.Pending=c.NextPending;pending=c.NextPending;c.RetiredOrders=c.PreparedBacking.Orders;c.PreparedBacking.Orders=c.NextOrders;orders=c.NextOrders;c.RetiredReservations=c.PreparedBacking.Reservations;c.PreparedBacking.Reservations=c.NextReservations;reservations=c.NextReservations;c.RetiredGoals=c.PreparedBacking.Goals;c.PreparedBacking.Goals=c.NextGoals;retainedGoals=c.NextGoals;c.RetiredFailures=c.PreparedBacking.Failures;c.PreparedBacking.Failures=c.NextFailures;technicalFailures=c.NextFailures;c.RetiredIdentities=c.PreparedBacking.Identities;c.PreparedBacking.Identities=c.Identities;movementIdentities=c.Identities;
                    if(c.Allocating!=null){c.RetiredAllocating=c.PreparedBacking.Allocating;c.PreparedBacking.Allocating=c.Allocating;allocating=c.Allocating;c.RetiredLedger=c.PreparedBacking.Ledger;c.PreparedBacking.Ledger=c.NextLedger;arrivalLedger=c.NextLedger;}if(c.NextArrival!=null){c.RetiredArrival=liveArrivalTables;liveArrivalTables=c.NextArrival;arrivalAttempts=c.NextArrival.Ordered;arrivalProviders=c.NextArrival.References;arrivalProviderIds=c.NextArrival.Ids;}ApplyRebindRetirementsNoThrow(c);
                    if(c.NextProbes!=null){c.RetiredProbes=ownedProbes;ownedProbes=c.NextProbes;probes=c.NextProbes;}
                    if(c.GeometryChange){if(c.RemovalIds==null)ApplyGeometryGroupsNoThrow(c);else ApplyGeometryRemovalsNoThrow(c);ApplyGeometryRejectedNoThrow(c);}
                    foreach(var row in c.Retries)if(!row.Assigned&&!row.GeometryRejected&&!row.GeometryCarried&&!row.Removed){ref var group=ref c.RebindGroups[row.GroupIndex];if(!c.GeometryChange){if(group.Retired==null)group.Retired=group.Source.Version;var member=(NavigationAuthorityMember)group.Next.Members[row.MemberIndex];group.Source.Owner.ApplyMemberNoThrow(group.Next,row.MemberIndex,member.Data,member.ContactPhase,member.GoalLocation);}var unit=c.Actors[row.ActorIndex].Actor;unit.FailedRequest=unit.FailedOrder=unit.FailedGroupId=unit.FailedRevision=0;unit.FailedGoal=null;unit.LastFailure=NavigationOutcome.Idle;}
                    for(int i=0;!c.GeometryChange&&i<c.Actors.Length;i++)if(c.Actors[i].Installed!=null)installedExecutions.SetDetachedNoThrow(c.Actors[i].Id,!c.Actors[i].Preserve);
                    for(int i=0;i<c.Drains.Length;i++){ref var row=ref c.Drains[i];if(row.FirstPayload)row.RetiredTracking=ExtractAnswerChargeNoThrow(row.Payload.Answer);row.RetiredTransport=transportOwner.ConsumeCountedPreparedNoThrow(row.Payload.Answer.Request);}
                    if(c.FifoCount>0){c.RetiredQueue=liveProbeAnswers;liveProbeAnswers=c.SourceQueue.TakeResetNoThrow();}c.RetiredBarrier=TakeAllBarrierAnswersNoThrow();if(c.Bootstrap==null)mailbox.TakeBatchNoThrow(c.RetiredRequests);answers.TakeBatchNoThrow(c.RetiredAnswers);answerCorridorBytes=c.PostAnswerBytes;
                    foreach(var row in c.Retries)if(!row.Assigned&&!row.GeometryRejected&&!row.GeometryCarried&&!row.Removed)mailbox.AppendOneNoThrow(row.Next.Request,row.Next);requestSequence=c.NextSequence;if(PublishAdmissionOwnerNoThrow(c.Admission))c.Admission=null;authorityOperationIdentity=c.Operation+(c.BalanceDomain==null?1:2);OwnedRebindPublications++;c.TransferNoThrow();LastOwnedRebindPublicationAllocatedBytes=GC.GetAllocatedBytesForCurrentThread()-before;
                }};
                using(PerformanceProfile.Measure(ProfileStage.WreckPublish)){using(EnterTransport())scope.Publish(c,publish);scope.ResolveCommitted();}NavArrivalDiagnostic.Buffer?.Transition(c.GeometryChange?"geometry-rebind":"profile-rebind",((NavGeometry)c.SourceCore.Geometry.Facade).Revision,geometry.Revision,c.Operation,c.NextSequence,c.AllocatingRows,c.Sequence,((long)((NavigationProfile)c.SourceCore.Profile.Facade).Revision<<32)|(uint)profile.Revision);FinishPreparedBalance(c);
                foreach(var row in c.Retries){
                    if(row.Removed){MovementCancelled?.Invoke(row.Entity);continue;}
                    if(row.GeometryCarried)continue;
                    if(row.GeometryRejected){
                        if(row.Source!=null)RouteFailed?.Invoke(row.Source.Request,NavigationOutcome.Rejected);
                        if(row.InstalledGoalClosedByFoundation)c.GeometryDomain.RetireTacticalMoveForClosedFoundation(c.Actors[row.ActorIndex].Installed.Request.Request);
                        MovementCancelled?.Invoke(row.Entity);
                    }else if(row.Assigned)EndpointAssigned?.Invoke(row.Next.Request);
                    else RouteRequested?.Invoke(row.Next.Request);
                }
                SignalHost();return true;
            }catch(InvalidOperationException error){if(c?.Published==true)throw;if(geometryTarget!=null)LastGeometryPreparationFailure=error;return false;}finally{c?.ReleaseGeometryDrafts();c?.Dispose();}}
        }
    }
}
