using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Simulation;
using static Spacewars.Runtime.WorldWire;
namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
#if UNITY_EDITOR || UNITY_INCLUDE_TESTS
        internal Action<int,PlayableTacticalCompletion> TacticalCompletionForQa;
#endif
        private sealed class QueueIssuance
        {
            internal long Id,Revision,Tick,GroupId; internal PlayableCommand Command;
        }
        private sealed class QueueExecution
        {
            internal QueueIssuance Issuance; internal PlayableOrderStamp Stamp;
            internal NavLocation? Assigned; internal long Incarnation,ActivationTick=-1,RouteRequest,RouteOrder;
            internal bool Arrived,Suspended,Failed,Interrupted;internal NavLocation? OverrideLocation,AttemptLocation; internal long AttemptRequest,AttemptOrder;internal TerminalRouteFailure TerminalFailure;
        }
        private sealed class TerminalRouteFailure
        {
            internal long Request,Order,GroupId,Revision,Incarnation,Tick;internal NavLocation? Location;internal NavigationOutcome Outcome;
        }
        private sealed class TacticalQueue
        {
            internal QueueExecution Active,Pending; internal readonly List<QueueIssuance> Deferred=new List<QueueIssuance>();
            internal PlayableTacticalCompletion Completion; internal bool OldMotionSuspended;
        }
        private sealed class TacticalBehavior
        {
            internal DefaultCombatState Default;internal DefaultCombatPhase DefaultPhase;internal NavPoint DefaultAnchor,DefaultWithdrawalGoal;internal double DefaultDeadline;internal int DefaultEngaged;internal bool DefaultMovementRequested;
            internal PlayableTacticalOrderSnapshot Order; internal int Target; internal bool Explicit,AttackMove,WreckWaiting;
            internal NavPoint Anchor; internal double Repath,Stopped,Reload;internal int BurstRemaining,BurstTarget,BurstSequence,BurstSize;internal double BurstSpread,BurstDelay;
            internal static TacticalBehavior Capture(Unit u)=>new TacticalBehavior{Default=u.DefaultCombat,DefaultPhase=u.DefaultCombat?.Phase??DefaultCombatPhase.Idle,DefaultAnchor=u.DefaultCombat?.Anchor??default,DefaultWithdrawalGoal=u.DefaultCombat?.WithdrawalGoal??default,DefaultDeadline=u.DefaultCombat?.Deadline??0,DefaultEngaged=u.DefaultCombat?.Engaged??0,DefaultMovementRequested=u.DefaultCombat?.MovementRequested??false,WreckWaiting=u.WreckWaiting,Order=u.CurrentOrder,Target=u.Target,Explicit=u.ExplicitTarget,AttackMove=u.HasAttackMove,Anchor=u.AttackMove,Repath=u.Repath,Stopped=u.StoppedSeconds,Reload=u.Reload,BurstRemaining=u.BurstRemaining,BurstTarget=u.BurstTarget,BurstSequence=u.BurstSequence,BurstSize=u.BurstSize,BurstSpread=u.BurstSpread,BurstDelay=u.BurstDelay};
            internal void Install(Unit u){u.DefaultCombat=Default;if(Default!=null){Default.Phase=DefaultPhase;Default.Anchor=DefaultAnchor;Default.WithdrawalGoal=DefaultWithdrawalGoal;Default.Deadline=DefaultDeadline;Default.Engaged=DefaultEngaged;Default.MovementRequested=DefaultMovementRequested;}u.WreckWaiting=WreckWaiting;u.CurrentOrder=Order;u.Target=Target;u.ExplicitTarget=Explicit;u.HasAttackMove=AttackMove;u.AttackMove=Anchor;u.Repath=Repath;u.StoppedSeconds=Stopped;u.Reload=Reload;u.BurstRemaining=BurstRemaining;u.BurstTarget=BurstTarget;u.BurstSequence=BurstSequence;u.BurstSize=BurstSize;u.BurstSpread=BurstSpread;u.BurstDelay=BurstDelay;}
        }
        // Persistent domain metadata carries values, never borrowed physical name edges.
        // Call only after the owning navigation/source path has accepted the location.
        private static NavLocation? DomainLocation(NavLocation? source)
        {
            if(!source.HasValue)return null;
            var value=source.Value;
            if(string.IsNullOrWhiteSpace(value.SurfaceId)||double.IsNaN(value.Position.X)||double.IsInfinity(value.Position.X)||double.IsNaN(value.Position.Z)||double.IsInfinity(value.Position.Z))throw new InvalidOperationException("Invalid domain location value.");
            return value.Detached();
        }
        private static PlayableCommand DomainCommand(PlayableCommand command)=>command.TargetLocation.HasValue?command.WithResolvedLocation(DomainLocation(command.TargetLocation).Value):command;
        private static void RequireDomainLocation(NavLocation? value)
        {
            if(!value.HasValue)return;
            var name=value.Value.NameReference;
            if(name.Owner!=null||name.Role!=NavNameRole.None||name.Index!=0)throw new InvalidOperationException("Persistent domain location contains a physical name selector.");
            // Validate presence and exact value, without rewriting the source.
            if(string.IsNullOrWhiteSpace(value.Value.SurfaceId)||double.IsNaN(value.Value.Position.X)||double.IsInfinity(value.Value.Position.X)||double.IsNaN(value.Value.Position.Z)||double.IsInfinity(value.Value.Position.Z))throw new InvalidOperationException("Invalid domain location value.");
        }
        private void ValidateDomainLocationValues()
        {
            void Issuance(QueueIssuance i){if(i!=null)RequireDomainLocation(i.Command.TargetLocation);}
            void Execution(QueueExecution e){if(e==null)return;Issuance(e.Issuance);RequireDomainLocation(e.Assigned);RequireDomainLocation(e.AttemptLocation);RequireDomainLocation(e.OverrideLocation);if(e.TerminalFailure!=null)RequireDomainLocation(e.TerminalFailure.Location);}
            void Receipt(PlayableSpatialCompletion c){if(c==null)return;RequireDomainLocation(c.OriginalLocation);RequireDomainLocation(c.AssignedLocation);}
            foreach(var u in units.Values)if(u.CurrentOrder!=null)RequireDomainLocation(u.CurrentOrder.DestinationLocation);
            foreach(var q in tacticalQueues.Values){Execution(q.Active);Execution(q.Pending);foreach(var i in q.Deferred)Issuance(i);if(q.Completion!=null){RequireDomainLocation(q.Completion.OriginalLocation);RequireDomainLocation(q.Completion.AssignedLocation);Receipt(q.Completion.SpatialReceipt);}}
            foreach(var e in spatialExecutions.Values){RequireDomainLocation(e.OriginalLocation);RequireDomainLocation(e.AssignedLocation);}
            foreach(var c in spatialCompletions.Values)Receipt(c);
        }
        private long queueSequence;
        // Sole-authority synchronous scope; false at every capture/tick boundary.
        private bool combatRequestScope;
        private AuthoritySlotMap<int,TacticalQueue> tacticalQueues=new AuthoritySlotMap<int,TacticalQueue>();
        private QueueIssuance NewIssuance(PlayableCommand command,long revision)=>new QueueIssuance{Id=++queueSequence,Revision=revision,Tick=Tick,Command=DomainCommand(command)};
        private TacticalQueue QueueFor(int id){if(!tacticalQueues.TryGetValue(id,out var q)){q=new TacticalQueue();tacticalQueues.Add(id,q);}return q;}
        private static bool QueueKind(PlayableCommandKind k)=>k==PlayableCommandKind.Move||k==PlayableCommandKind.AttackMove||k==PlayableCommandKind.Attack;
        private PlayableOrderStamp Stamp(Unit u,QueueIssuance i,long revision)=>new PlayableOrderStamp(u.Id,u.Owner,navigation.Generation,revision,i.Command.Sequence,i.Tick,i.Command.Origin,i.Command.Kind,i.Command.Source,i.Command.JobId,i.Command.ActionId);
        private PlayableTacticalOrderSnapshot Order(Unit u,QueueIssuance i)=>new PlayableTacticalOrderSnapshot(u.Id,u.Owner,navigation.Generation,i.Command.Sequence,i.Tick,
            i.Command.Kind==PlayableCommandKind.Move?PlayableTacticalOrderKind.Move:i.Command.Kind==PlayableCommandKind.AttackMove?PlayableTacticalOrderKind.AttackMove:PlayableTacticalOrderKind.Attack,i.Command.Target,i.Command.TargetId,i.Command.TargetLocation);
        private void InstallExecution(Unit u,QueueExecution e)
        {
            var previous = u.CurrentOrder;
            InterruptBurst(u);u.CurrentOrder=Order(u,e.Issuance);
            if (previous?.Kind == PlayableTacticalOrderKind.Attack && u.CurrentOrder.Kind == previous.Kind &&
                previous.CommandSequence == u.CurrentOrder.CommandSequence && previous.DestinationLocation.HasValue)
                RememberDirectAttack(u, previous.DestinationLocation.Value);
            u.Target=e.Issuance.Command.Kind==PlayableCommandKind.Attack?e.Issuance.Command.TargetId:0;
            u.ExplicitTarget=e.Issuance.Command.Kind==PlayableCommandKind.Attack;u.HasAttackMove=e.Issuance.Command.Kind==PlayableCommandKind.AttackMove;
            u.AttackMove=e.Assigned?.Position??e.Issuance.Command.Target;u.Repath=0;u.StoppedSeconds=0;
        }
        private void RegisterAcceptedQueue(PlayableCommand command,long revision,Dictionary<int,TacticalBehavior> previous,IEnumerable<int> recipients,NavigationGroupCommand prepared=null)
        {
            QueueIssuance issuance=QueueKind(command.Kind)?NewIssuance(command,revision):null;
            foreach(int id in recipients){
                ResetDefaultCombat(units[id]);units[id].WreckObservedRevision=-1;
                if(wrecks.Count>0)ScheduleWreckScan();
                if(!QueueKind(command.Kind)){units[id].WreckWaiting=false;tacticalQueues.Remove(id);StageOriginalQueue(command,id,null);continue;}
                var u=units[id];var q=QueueFor(id);q.Deferred.Clear();q.Completion=null;
                var group=prepared==null?navigation.GroupFor(id):prepared.Groups[prepared.MemberGroups[id]];issuance.GroupId=group.GroupId;
                var e=new QueueExecution{Issuance=issuance,Stamp=u.LastOrder,Incarnation=group.Members.Single(m=>m.Entity==id).Incarnation,Assigned=DomainLocation(group.Members.Single(m=>m.Entity==id).GoalLocation)};
                if(u.WreckWaiting&&u.CurrentOrder?.CommandSequence==command.Sequence){e.Assigned=DomainLocation(command.TargetLocation);e.ActivationTick=Tick;q.Active=e;q.Pending=null;StageOriginalQueue(command,id,q);continue;}
                if(command.Kind!=PlayableCommandKind.Attack){var request=prepared==null?navigation.PendingRequestFor(id):prepared.Pending.TryGetValue(id,out var pendingRequest)?pendingRequest:prepared.Allocating[id];e.AttemptRequest=request.Request;e.AttemptOrder=request.Order;e.AttemptLocation=DomainLocation(request.GoalLocation);}
                if(command.Kind==PlayableCommandKind.Attack){e.ActivationTick=Tick;q.Active=e;q.Pending=null;}
                else {q.Pending=e;if(previous.TryGetValue(id,out var old))old.Install(u);}
                StageOriginalQueue(command,id,q);
            }
        }
        private PlayableCommandStatus AppendTactical(PlayableCommand c,out string message)
        {
            message=null;
            if(c.Kind==PlayableCommandKind.Follow)return PlayableCommandStatus.Applied; // Prescribed silent no-op.
            if(!QueueKind(c.Kind))return PlayableCommandStatus.Rejected;
            var failure=MoveRecipientFailure(c.CopyEntityIds(),OwnerFor(c.PlayerId));if(failure.HasValue)return failure.Value;
            if(c.Kind==PlayableCommandKind.Attack){RefreshVision();if(!VisibleTarget(OwnerFor(c.PlayerId),c.TargetId))return PlayableCommandStatus.InvalidTarget;}
            else if(c.EntityIds.Any(id=>!Geometry.IsFree(c.Target,PlayableUnitRules.Radius(profile,units[id].Kind))))return PlayableCommandStatus.InvalidTarget;
            var accepted=c.EntityIds.Where(id=>!tacticalQueues.TryGetValue(id,out var q)||q.Deferred.Count<profile.UnitOrderQueueLimit).ToArray();
            if(accepted.Length==0)return PlayableCommandStatus.Applied;
            return AcceptPreparedAppend(c,accepted);
        }
        private void ActivateDeferredOrders()
        {
            // Each loop consumes at least one dead-target element. No routing/reservation work for a deferred tail.
            while(true){
                var eligible=tacticalQueues.Where(x=>units.TryGetValue(x.Key,out var unit)&&!Frozen(unit)&&x.Value.Active==null&&x.Value.Pending==null&&x.Value.Deferred.Count>0&&
                    !navigation.IsPending(x.Key)&&(!TryActor(x.Key,out var n)||!n.Moving)&&units[x.Key].CurrentOrder==null).OrderBy(x=>x.Key).ToArray();
                if(eligible.Length==0)return;bool skipped=false;
                foreach(var cohort in eligible.GroupBy(x=>x.Value.Deferred[0].Id)){
                    var i=cohort.First().Value.Deferred[0];var ids=cohort.Select(x=>x.Key).ToArray();
                    if(i.Command.Kind==PlayableCommandKind.Attack&&
                        (!TargetAlive(i.Command.TargetId)||!VisibleTarget(OwnerFor(i.Command.PlayerId),i.Command.TargetId))){
                        if(CommitInternalTactical(i,ids,InternalTacticalKind.Skipped))skipped=true;
                        continue;
                    }
                    CommitInternalTactical(i,ids,InternalTacticalKind.Deferred);
                }
                if(!skipped)return;
            }
        }
        private static PlayableCommand RecipientCommand(PlayableCommand c,int[] ids)
        {var copy=new PlayableCommand(c.Generation,c.Sequence,c.PlayerId,c.Kind,ids,c.Target,siteId:c.SiteId,slotId:c.SlotId,targetId:c.TargetId,origin:c.Origin,source:c.Source,jobId:c.JobId,actionId:c.ActionId);return c.TargetLocation.HasValue?copy.WithResolvedLocation(c.TargetLocation.Value):copy;}
        private void InstallActivatedExecution(Unit u,QueueExecution e)
        {
            InstallExecution(u,e);
            // Native installation starts motion. A late result for the same
            // execution must still respect its current combat suspension.
            if(e.Suspended)navigation.Crowd.Suspend(u.Id);
        }
        private void ActivateTacticalRoute(NavigationRequest r)
        {
            if(!tacticalQueues.TryGetValue(r.Entity,out var q))return;var e=Matches(q.Active,r)?q.Active:Matches(q.Pending,r)?q.Pending:null;if(e==null)return;
            if(e.Interrupted)
            {
                e.OverrideLocation=DomainLocation(r.GoalLocation);e.AttemptLocation=e.OverrideLocation;
                e.AttemptRequest=r.Request;e.AttemptOrder=r.Order;
                if(ReferenceEquals(e,q.Pending)){q.Pending.Failed=true;q.Active=null;units[r.Entity].CurrentOrder=null;units[r.Entity].HasAttackMove=false;units[r.Entity].Target=0;}
                // A replacement route can finish while combat has paused the active head.
                else if(e.Suspended)navigation.Crowd.Suspend(r.Entity);
                return;
            }
            if(e.Issuance.Command.Kind==PlayableCommandKind.Attack&&ReferenceEquals(e,q.Active)){e.AttemptLocation=DomainLocation(r.GoalLocation);e.RouteRequest=r.Request;e.RouteOrder=r.Order;InstallActivatedExecution(units[r.Entity],e);return;}
            if(ReferenceEquals(e,q.Active)&&e.Issuance.Command.Kind==PlayableCommandKind.AttackMove&&
                e.AttemptRequest==r.Request&&e.AttemptOrder==r.Order&&e.AttemptLocation.Equals(r.GoalLocation))
            {
                e.RouteRequest=r.Request;e.RouteOrder=r.Order;
                if(e.Suspended)navigation.Crowd.Suspend(r.Entity);
                return;
            }
            if(!e.Assigned.Equals(r.GoalLocation))return;
            e.Failed=false;if(e.ActivationTick<0)e.ActivationTick=Tick;e.AttemptLocation=DomainLocation(r.GoalLocation);e.RouteRequest=r.Request;e.RouteOrder=r.Order;q.Active=e;q.Pending=null;q.OldMotionSuspended=false;InstallActivatedExecution(units[r.Entity],e);
        }
        private void ObserveTacticalRequest(NavigationRequest r,bool combat=false)
        {
            if(!tacticalQueues.TryGetValue(r.Entity,out var q))return;var e=Matches(q.Active,r)?q.Active:Matches(q.Pending,r)?q.Pending:null;if(e==null)return;
            bool sameEndpoint=e.AttemptLocation.HasValue&&e.AttemptLocation.Value.Equals(r.GoalLocation);
            bool sameAttackChase=e.Issuance.Command.Kind==PlayableCommandKind.Attack&&sameEndpoint;
            bool sameAttackMoveLeg=ReferenceEquals(e,q.Active)&&e.Issuance.Command.Kind==PlayableCommandKind.AttackMove&&
                !e.Interrupted&&sameEndpoint;
            e.TerminalFailure=null;e.AttemptRequest=r.Request;e.AttemptOrder=r.Order;e.AttemptLocation=DomainLocation(r.GoalLocation);e.Failed=false;
            if(e.Issuance.Command.Kind==PlayableCommandKind.Attack&&(combat||combatRequestScope||sameAttackChase))return;
            if(e.Issuance.Command.Kind==PlayableCommandKind.AttackMove&&e.Assigned.Equals(r.GoalLocation))
            {
                // Rebinding the original endpoint ends a temporary override.
                e.Interrupted=false;e.OverrideLocation=null;
            }
            if(ReferenceEquals(e,q.Active)&&e.Issuance.Command.Kind==PlayableCommandKind.AttackMove&&(combat||combatRequestScope))
            {
                e.Interrupted=false;e.OverrideLocation=null;e.Arrived=false;e.Suspended=false;return;
            }
            // A geometry reissue of a live combat leg still belongs to the
            // AttackMove. Its installed route must update that active execution.
            if(sameAttackMoveLeg)return;
            if(!e.Assigned.Equals(r.GoalLocation)){e.Interrupted=true;e.Arrived=false;e.Suspended=false;e.OverrideLocation=DomainLocation(r.GoalLocation);}
        }
        private static bool Matches(QueueExecution e,NavigationRequest r)=>e!=null&&r.MemberIdentity!=null&&r.MemberIdentity.GroupId==e.Issuance.GroupId&&r.MemberIdentity.OrderRevision==e.Stamp.Revision&&r.MemberIdentity.Incarnation==e.Incarnation;
        private bool RetainedAttackGroupAfterFailedReplacement(Unit unit,GroupOrderState group,GroupMemberState member,NavUnit actor,TacticalQueue queue)
        {
            var replacement=queue.Pending;
            if(group?.Kind!=PlayableCommandKind.Attack||member==null||replacement==null||!replacement.Failed||
                !SameSpatialOrder(unit.LastOrder,replacement.Stamp)||!TerminalProofMatches(replacement,actor))
                return false;

            var active=queue.Active;
            if(active!=null)
                return active.Issuance.Command.Kind==PlayableCommandKind.Attack&&group.GroupId==active.Issuance.GroupId&&
                    group.CommandSequence==active.Issuance.Command.Sequence&&member.OrderRevision==active.Stamp.Revision;

            // Losing sight retires the AI Attack in the domain. Its chase group
            // can still own motion while the newer replacement retains its failure.
            if(group.Origin!=PlayableOrderOrigin.Ai||unit.CurrentOrder!=null||unit.ExplicitTarget||unit.HasAttackMove||
                group.GroupId>=replacement.Issuance.GroupId||group.IssuedTick>replacement.Stamp.Tick||
                member.OrderRevision>=replacement.Stamp.Revision||member.Incarnation!=actor.Incarnation||
                !member.HasGoal||!member.GoalLocation.HasValue)
                return false;

            var request=navigation.PendingRequestFor(unit.Id);
            if(request!=null)
            {
                var identity=request.MemberIdentity;
                return identity!=null&&identity.GroupId==group.GroupId&&identity.OrderRevision==member.OrderRevision&&
                    identity.Incarnation==member.Incarnation&&request.Request!=replacement.AttemptRequest&&
                    request.GoalLocation.Equals(member.GoalLocation.Value);
            }

            if(actor.InstalledGroupId!=group.GroupId||actor.InstalledRevision!=member.OrderRevision||
                actor.InstalledRequest<=0||actor.InstalledRequest==replacement.AttemptRequest||actor.InstalledOrder<=0||
                !actor.GoalLocation.Equals(member.GoalLocation))
                return false;

            // Arrival releases the installed corridor. The BODY-authenticated
            // member and the arrived actor still agree on the chase endpoint.
            return navigation.HasAttachedInstalledExecution(unit.Id)||
                member.Phase==GroupMemberPhase.Arrived&&actor.Outcome==NavigationOutcome.Arrived&&!actor.Moving&&
                navigation.Crowd.CompatibleArrival(actor.Location,member.GoalLocation.Value,actor.Radius);
        }
        private void RecordTacticalRouteFailure(NavigationRequest r,NavigationOutcome outcome)
        {
            if(!tacticalQueues.TryGetValue(r.Entity,out var q))return;var e=Matches(q.Pending,r)?q.Pending:Matches(q.Active,r)?q.Active:null;if(e==null)return;
            e.AttemptRequest=r.Request;e.AttemptOrder=r.Order;e.AttemptLocation=DomainLocation(r.GoalLocation);e.TerminalFailure=new TerminalRouteFailure{Request=r.Request,Order=r.Order,GroupId=r.MemberIdentity.GroupId,Revision=r.MemberIdentity.OrderRevision,Incarnation=r.MemberIdentity.Incarnation,Location=DomainLocation(r.GoalLocation),Outcome=outcome,Tick=Tick};
            RevisitWreckFailure(r,q.Active==e?e:null);
            if(ReferenceEquals(e,q.Pending))e.Failed=true;TraceOriginalQueue(r,OriginalGroupEvent.Terminal,(int)outcome);
        }
        private bool RetainsInstalledExecution(int id)=>tacticalQueues.TryGetValue(id,out var q)&&(q.Active!=null||units.TryGetValue(id,out var u)&&u.CurrentOrder!=null);
        private void QueueMovementCancelled(int id,bool pending){if(!tacticalQueues.TryGetValue(id,out var q)||pending)return;if(q.Pending!=null)q.Pending.Failed=true;else if(q.Active?.Interrupted==true)q.Active.Failed=true;}
        private bool CanResumeCombat(int id)=>!WaitingForWreck(id)&&(!navigation.IsPending(id)||tacticalQueues.TryGetValue(id,out var q)&&(q.Active?.Suspended==true||q.OldMotionSuspended));
        private bool HasQueueExecution(int id)=>tacticalQueues.TryGetValue(id,out var q)&&(q.Active!=null&&!q.Active.Interrupted||q.Pending!=null);
        private bool TargetAlive(int id)=>wrecks.TryGetValue(id,out var wreck)&&wreck.Blocks(Tick)||units.TryGetValue(id,out var u)&&u.Health>0||buildings.TryGetValue(id,out var b)&&b.Health>0;
        private bool AnchorOccupied(Unit u,QueueExecution e)
        {
            var anchor=e.Issuance.Command.TargetLocation;if(!anchor.HasValue)return false;
            double radius=PlayableUnitRules.Vision(profile,u.Kind);
            foreach(int id in units.Keys.Concat(buildings.Keys)){
                if(!VisibleTarget(u.Owner,id))continue; // Never read a hidden live position.
                if(!Target(id,out var p,out _)||Distance(anchor.Value.Position,p)>radius)continue;
                NavLocation other;if(units.ContainsKey(id)){if(!TryActor(id,out var visibleActor))continue;other=visibleActor.Location;}else if(!navigation.Crowd.Locate(p,0,out other))continue;
                if(profile.AuthoredMap==null||profile.AuthoredMap.CompatibleCombatSurface(anchor.Value,other))return true;
            }
            return false;
        }
        private void ParkFailedReplacement(Unit u,TacticalQueue q)
        {
            var e=q.Pending;CommitInternalTactical(e.Issuance,new[]{u.Id},InternalTacticalKind.Park,activationRevision:e.Stamp.Revision);
        }
        private void InvalidateTacticalArrivalAfterGeometryChange()
        {
            foreach(var row in tacticalQueues)
                if(row.Value.Active is QueueExecution e&&e.Arrived&&TryActor(row.Key,out var actor)&&actor.Outcome!=NavigationOutcome.Arrived)e.Arrived=false;
        }
        private bool AtAssignedTacticalEndpoint(QueueExecution execution,NavUnit actor)
            =>execution.ActivationTick>=0&&actor.Outcome==NavigationOutcome.Arrived&&execution.Assigned.HasValue&&
                actor.GoalLocation.Equals(execution.Assigned)&&navigation.Crowd.CompatibleArrival(actor.Location,execution.Assigned.Value,actor.Radius);
        private void ClearActiveTacticalOrder(Unit unit,TacticalQueue queue)
        {
            queue.Active=null;unit.CurrentOrder=null;unit.HasAttackMove=false;unit.Target=0;unit.ExplicitTarget=false;InterruptBurst(unit);
        }
        internal void RetireTacticalMoveForClosedFoundation(NavigationRequest route)
        {
            if(!tacticalQueues.TryGetValue(route.Entity,out var queue)||queue.Active is not QueueExecution active||
                !Matches(active,route)||active.Interrupted||
                (active.Issuance.Command.Kind!=PlayableCommandKind.Move&&active.Issuance.Command.Kind!=PlayableCommandKind.AttackMove)||
                active.RouteRequest!=route.Request||active.RouteOrder!=route.Order||
                !units.TryGetValue(route.Entity,out var unit)||WaitingForWreck(unit.Id)||navigation.IsPending(unit.Id))return;
            ClearActiveTacticalOrder(unit,queue);
        }
        private void RetireExhaustedTacticalMove(Unit unit,NavUnit actor)
        {
            // Consume the terminal result at the motion boundary. Combat or
            // geometry maintenance later in the tick can replace that outcome.
            if(actor.Outcome!=NavigationOutcome.Blocked||actor.Moving||actor.Held||
                !tacticalQueues.TryGetValue(unit.Id,out var queue)||queue.Active is not QueueExecution active||
                active.Issuance.Command.Kind==PlayableCommandKind.Attack||active.Interrupted||
                active.RouteRequest==0||active.Incarnation!=actor.Incarnation||
                actor.InstalledGroupId!=active.Issuance.GroupId||actor.InstalledRevision!=active.Stamp.Revision||
                actor.InstalledRequest!=active.RouteRequest||actor.InstalledOrder!=active.RouteOrder||
                WaitingForWreck(unit.Id)||navigation.IsPending(unit.Id))return;

            if (active.Issuance.Command.EntityIds.Count > 1 && active.Assigned.HasValue &&
                navigation.TryFindBlockedFormationSlot(actor, active.Assigned.Value, out var replacement,
                    RelayArrivalArea(active.Issuance.Command)))
            {
                var location = GroundReplay == null ? replacement : GroundReplay.NextSlot(FinancialOwnerId(unit.Owner), unit.Id);
                if (location.HasValue)
                    CommitInternalTactical(active.Issuance, new[] { unit.Id }, InternalTacticalKind.RelocateArrival,
                        location.Value.Position, active.Stamp.Revision);
                return;
            }

            // Release the queue head without issuing a completion receipt.
            ClearActiveTacticalOrder(unit,queue);
        }
        private bool TryObserveDirectAttack(PlayableOwner owner, int target, out NavLocation location)
        {
            location = default;
            if (wrecks.ContainsKey(target) || !VisibleTarget(owner, target) ||
                !Target(target, out var point, out int health) || health <= 0) return false;
            if (units.TryGetValue(target, out var unit) && unit.Air == null && TryActor(target, out var actor))
            {
                location = actor.Location.Detached();
                return true;
            }
            if (!navigation.Crowd.Locate(point, 0, out location))
                location = new NavLocation(point, NavLocation.FlatSurface);
            location = location.Detached();
            return true;
        }

        private static void RememberDirectAttack(Unit unit, NavLocation location)
        {
            var order = unit.CurrentOrder;
            if (order.DestinationLocation.Equals(location)) return;
            unit.CurrentOrder = new PlayableTacticalOrderSnapshot(order.UnitId, order.Owner, order.Generation,
                order.CommandSequence, order.IssuedTick, order.Kind, location.Position, order.TargetId, location);
        }

        // Internal slot value persists with the ordinary AttackMove issuance.
        private const int DirectAttackContinuationSlot = -1;

        private void ContinueDirectAttacks()
        {
            var attacks = units.Values.Where(u => !Frozen(u) &&
                u.CurrentOrder?.Kind == PlayableTacticalOrderKind.Attack && u.LastOrder?.Kind == PlayableCommandKind.Attack);
            foreach (var group in attacks.GroupBy(u => (u.Owner, u.LastOrder.Generation, u.LastOrder.Sequence,
                u.LastOrder.Origin, u.LastOrder.Source, u.LastOrder.JobId, u.LastOrder.ActionId, u.CurrentOrder.TargetId)))
            {
                if (TryObserveDirectAttack(group.Key.Owner, group.Key.TargetId, out var visible))
                {
                    foreach (var unit in group) RememberDirectAttack(unit, visible);
                    continue;
                }

                var members = group.Where(u => u.CurrentOrder.DestinationLocation.HasValue &&
                    (!tacticalQueues.TryGetValue(u.Id, out var q) || q.Pending == null)).OrderBy(u => u.Id).ToArray();
                if (members.Length == 0) continue;
                var destination = members[0].CurrentOrder.DestinationLocation.Value;
                var stamp = members[0].LastOrder;
                var ground = members.Where(u => u.Air == null && tacticalQueues.TryGetValue(u.Id, out var q) &&
                    q.Active?.Issuance.Command.Kind == PlayableCommandKind.Attack).Select(u => u.Id).ToArray();
                var air = members.Where(u => u.Air != null).Select(u => u.Id).ToArray();
                var command = new PlayableCommand(stamp.Generation, stamp.Sequence, FinancialOwnerId(stamp.Owner),
                    PlayableCommandKind.AttackMove, members.Select(u => u.Id).ToArray(), destination.Position,
                    slotId: DirectAttackContinuationSlot, origin: stamp.Origin, source: stamp.Source, jobId: stamp.JobId, actionId: stamp.ActionId);
                var airSlots = air.Length == 0 || !AirInside(destination.Position) ? null :
                    ResolveAirOrderDestinations(command, ground, air);
                if (ground.Length != 0)
                {
                    bool invalid = !navigation.Crowd.ValidLocation(destination, 0);
                    if (!invalid)
                    {
                        var issuance = tacticalQueues[ground[0]].Active.Issuance;
                        if (CommitInternalTactical(issuance, ground, InternalTacticalKind.ContinueAttack,
                            default, 0, null, RecipientCommand(command, ground).WithResolvedLocation(destination), out invalid))
                            foreach (int id in ground)
                                if (navigation.IsPending(id)) navigation.Crowd.Suspend(id);
                    }
                    if (invalid)
                        foreach (int id in ground)
                            ClearLostAttackLocation(units[id]);
                }
                if (airSlots == null) continue;
                for (int i = 0; i < air.Length; i++)
                {
                    var unit = units[air[i]];
                    unit.Target = 0;
                    SetAirOrder(unit, command, airSlots[i]);
                }
            }
        }

        private static void ClearLostAttackLocation(Unit unit)
        {
            var order = unit.CurrentOrder;
            unit.CurrentOrder = new PlayableTacticalOrderSnapshot(order.UnitId, order.Owner, order.Generation,
                order.CommandSequence, order.IssuedTick, order.Kind, order.Destination, order.TargetId);
        }

        private bool WaitingForAttackContinuation(Unit unit, TacticalQueue queue)
            => unit.Air == null && unit.LastOrder?.Kind == PlayableCommandKind.Attack &&
                unit.CurrentOrder?.DestinationLocation.HasValue == true && queue?.Pending == null &&
                queue?.Active?.Issuance.Command.Kind == PlayableCommandKind.Attack;

        private bool RetireLostTargetOrder(Unit unit)
        {
            var order = unit.CurrentOrder;
            if (order == null) return false;

            tacticalQueues.TryGetValue(unit.Id, out var queue);
            bool activeQueueOrder = queue?.Active?.Issuance.Command.Sequence == order.CommandSequence;
            switch (order.Kind)
            {
                case PlayableTacticalOrderKind.Attack:
                    if (VisibleTarget(unit.Owner, order.TargetId) &&
                        (!order.DestinationLocation.HasValue || !wrecks.ContainsKey(order.TargetId))) return false;
                    if (activeQueueOrder && WaitingForAttackContinuation(unit, queue))
                    {
                        // A busy route host can refuse admission. Hold the old head
                        // without pursuing an unseen target until it can be replaced.
                        InterruptBurst(unit);
                        if (TryActor(unit.Id, out var actor) && (actor.Moving || navigation.IsPending(unit.Id)))
                            CombatStop(unit.Id);
                        return true;
                    }
                    if (activeQueueOrder && !TargetAlive(order.TargetId)) return true;
                    break;
                case PlayableTacticalOrderKind.Follow:
                    if (units.TryGetValue(order.TargetId, out var leader) && leader.Health > 0 &&
                        !Hostile(unit.Owner, leader.Owner)) return false;
                    break;
                case PlayableTacticalOrderKind.Repair:
                    if (RepairTarget(unit.Owner, unit.Id, order.TargetId, out var point, out _) &&
                        Vision(unit.Owner).IsVisible(point)) return false;
                    break;
                default:
                    return false;
            }

            if (activeQueueOrder)
                ClearActiveTacticalOrder(unit, queue);
            else
            {
                unit.CurrentOrder = null;
                unit.Target = 0;
                unit.ExplicitTarget = false;
                InterruptBurst(unit);
            }

            if (unit.Air is { } air)
            {
                air.Actor.Goal = air.Actor.Position;
                air.Actor.Moving = false;
                air.Actor.Outcome = NavigationOutcome.Stopped;
                air.Velocity = default;
                air.Yielding = false;
                air.Short = false;
                air.Escape = false;
                unit.DroneRepair = default;
            }
            else if (queue?.Pending != null)
            {
                // The unavailable target belongs to the old execution.
                // Preserve the independent request for the replacement.
                queue.OldMotionSuspended = false;
                navigation.Crowd.Suspend(unit.Id);
            }
            else navigation.Stop(unit.Id, false);
            return true;
        }

        private void RefreshTacticalQueues()
        {
            foreach(var row in tacticalQueues.ToArray()){
                if(!units.TryGetValue(row.Key,out var u)||eliminated.Contains(u.Owner)){tacticalQueues.Remove(row.Key);continue;}
                if(Frozen(u))continue;
                var q = row.Value;
                if (!TryActor(u.Id, out var actor)) continue;
                var e = q.Active;
                if (e == null)
                {
                    if (q.Pending is { Failed: true, TerminalFailure: not null } &&
                        q.Pending.Issuance.Command.Kind == PlayableCommandKind.AttackMove &&
                        q.Pending.Issuance.Command.SlotId == DirectAttackContinuationSlot && !navigation.IsPending(u.Id))
                    {
                        q.Pending = null;
                        q.OldMotionSuspended = false;
                        CancelSpatialExecution(u.Id, false);
                        continue;
                    }
                    // Follow is a live order outside the tactical FIFO. A
                    // terminal replacement must release its pending slot so
                    // the previous follower can request a path again.
                    if (IsFollowing(u) && q.Pending is {Failed:true, TerminalFailure:not null} &&
                        !WaitingForWreck(u.Id) && !navigation.IsPending(u.Id))
                    {
                        q.Pending = null;
                        q.OldMotionSuspended = false;
                        CancelSpatialExecution(u.Id, false);
                    }
                    continue;
                }
                var kind=e.Issuance.Command.Kind;
                if ((kind == PlayableCommandKind.Move || kind == PlayableCommandKind.AttackMove) &&
                    u.Air == null && u.Target == 0 && !actor.Held && !actor.Moving &&
                    actor.routeIndex >= actor.Route.Count && !WaitingForWreck(u.Id) && !navigation.IsPending(u.Id))
                {
                    // A failed replacement can outlive the route it was replacing.
                    // Keep the terminal proof, but release the old order once it
                    // has no route to resume. This must never count as arrival.
                    if (q.Pending?.Failed == true && TerminalProofMatches(q.Pending, actor))
                    {
                        ParkFailedReplacement(u, q);
                        continue;
                    }
                    if (q.Pending == null && !AtAssignedTacticalEndpoint(e, actor) &&
                        e.Assigned.Equals(e.TerminalFailure?.Location) && TerminalProofMatches(e, actor))
                    {
                        ClearActiveTacticalOrder(u, q);
                        continue;
                    }
                }
                if(e.Interrupted&&kind!=PlayableCommandKind.Attack)continue;
                if(kind!=PlayableCommandKind.Attack&&AtAssignedTacticalEndpoint(e,actor))e.Arrived=true;
                // Ground combat already drops attacks on air targets. Retire the
                // same queue execution even while its unsupported target is alive.
                bool complete=kind==PlayableCommandKind.Attack?(!TargetAlive(e.Issuance.Command.TargetId)||u.Kind!=PlayableEntityKind.Explorer&&u.Kind!=PlayableEntityKind.Hawk&&AirTarget(e.Issuance.Command.TargetId)):e.Arrived&&(kind==PlayableCommandKind.Move||!AnchorOccupied(u,e));
                if(!complete || kind == PlayableCommandKind.Attack &&
                    !TargetAlive(e.Issuance.Command.TargetId) && WaitingForAttackContinuation(u, q)) continue;
                if(q.Pending?.Failed==true&&q.Pending.TerminalFailure!=null&&kind==PlayableCommandKind.Attack){ParkFailedReplacement(u,q);continue;}
                if(q.Pending==null){
                    q.Completion=new PlayableTacticalCompletion(e.Stamp,e.Issuance.Id,e.Issuance.GroupId,e.Incarnation,e.ActivationTick,Tick,e.Issuance.Command.TargetLocation,e.Assigned,e.Issuance.Command.TargetId);
#if UNITY_EDITOR || UNITY_INCLUDE_TESTS
                    TacticalCompletionForQa?.Invoke(u.Id,q.Completion);
#endif
                }
                ClearActiveTacticalOrder(u,q);
                if(q.Pending==null&&kind==PlayableCommandKind.Attack)navigation.Stop(u.Id,false);
            }
            ActivateDeferredOrders();
        }
        private void CombatStop(int id)
        {
            if(tacticalQueues.TryGetValue(id,out var q)&&(q.Pending!=null||q.Active?.Issuance.Command.Kind==PlayableCommandKind.AttackMove)){
                if(q.Active!=null)q.Active.Suspended=true;else q.OldMotionSuspended=true;navigation.Crowd.Suspend(id);return;
            }
            if(tacticalQueues.TryGetValue(id,out var current)&&current.Active?.Issuance.Command.Kind==PlayableCommandKind.Attack&&TryActor(id,out var actor)&&!actor.Moving&&!navigation.IsPending(id))return;
            bool cancelledChase=current?.Active?.Issuance.Command.Kind==PlayableCommandKind.Attack&&navigation.IsPending(id);
            navigation.Stop(id,false);
            // Stop removes the pending chase. Its attempt cannot remain the
            // active proof after cancellation; the last installed route (or no
            // route yet) is still the execution's authoritative binding.
            if(cancelledChase&&!navigation.IsPending(id)&&TryActor(id,out var stopped)&&!stopped.Moving){
                var e=current.Active;
                if(e.RouteRequest==0||stopped.InstalledRequest==e.RouteRequest&&stopped.InstalledOrder==e.RouteOrder&&stopped.InstalledGroupId==e.Issuance.GroupId&&stopped.InstalledRevision==e.Stamp.Revision){
                    e.AttemptRequest=e.RouteRequest;e.AttemptOrder=e.RouteOrder;e.AttemptLocation=e.RouteRequest==0?null:DomainLocation(stopped.GoalLocation);e.TerminalFailure=null;
                }
            }
        }
        private bool ResumeSuspendedAttackMove(Unit unit,NavUnit actor)
        {
            if(!tacticalQueues.TryGetValue(unit.Id,out var queue)||queue.Active is not {Suspended:true} active||
                !actor.Goal.Equals(unit.AttackMove)&&!active.AttemptLocation.Equals(active.Assigned))return false;
            return CombatMove(unit.Id,unit.AttackMove);
        }

        private bool CanAdmitAttackMoveApproach(int id,NavPoint goal)
        {
            return (!tacticalQueues.TryGetValue(id,out var queue)||
                    queue.Active?.TerminalFailure?.Location?.Position.Equals(goal)!=true)&&navigation.CanAdmitFollowWaypoint(id,goal);
        }
        private bool CombatMove(int id,NavPoint goal)
        {
            if(!CampaignMoveAllowed(id,goal))return false;
            if(tacticalQueues.TryGetValue(id,out var q)){
                if(q.Active!=null&&q.Active.Suspended&&(q.Active.Assigned.HasValue&&q.Active.Assigned.Value.Position.Equals(goal)&&TryActor(id,out var suspended)&&(suspended.Goal.Equals(goal)||q.Active.AttemptLocation.Equals(q.Active.Assigned))||q.Active.Issuance.Command.Kind==PlayableCommandKind.Attack)){
                    q.Active.Suspended=false;if(navigation.Crowd.Resume(id))return true;
                    if(q.Active.Issuance.Command.Kind==PlayableCommandKind.Attack)return false;
                }
                if(q.OldMotionSuspended){q.OldMotionSuspended=false;return navigation.Crowd.Resume(id);}
                    if(q.Pending!=null){
                    if(q.Pending.Failed&&q.Pending.TerminalFailure!=null&&q.Active?.Issuance.Command.Kind==PlayableCommandKind.Attack&&TargetAlive(q.Active.Issuance.Command.TargetId)){
                        return CommitInternalTactical(q.Active.Issuance,new[]{id},InternalTacticalKind.Combat,goal,q.Active.Stamp.Revision);
                    }
                    return false;
                }
            }
            combatRequestScope=true;try{return navigation.Move(id,goal);}finally{combatRequestScope=false;}
        }
        private bool PendingAiRouteViable(int id,QueueExecution pending)
        {
            if(WaitingForWreck(id))return true;
            var command=pending?.Issuance.Command;
            bool attackMove=command?.Kind==PlayableCommandKind.AttackMove;
            bool move=command?.Kind==PlayableCommandKind.Move&&(command.SiteId==0||command.SiteId>0&&sites.ContainsKey(command.SiteId));
            if(pending==null||pending.Failed||pending.Interrupted||pending.TerminalFailure!=null||pending.ActivationTick>=0||
                (!attackMove&&!move)||command.Origin!=PlayableOrderOrigin.Ai||
                command.Source!=PlayableAiOpeningComposition.SourceIdentity||!pending.Assigned.HasValue)return false;
            var request=navigation.PendingRequestFor(id);
            return request!=null&&Matches(pending,request)&&request.Request==pending.AttemptRequest&&request.Order==pending.AttemptOrder&&
                pending.AttemptLocation.HasValue&&pending.AttemptLocation.Value.Equals(request.GoalLocation)&&pending.Assigned.Value.Equals(request.GoalLocation);
        }
        private bool ActiveAiOrderViable(Unit unit,QueueExecution execution)
        {
            if(execution==null||execution.Failed||execution.Interrupted||
                execution.TerminalFailure!=null||unit.CurrentOrder==null)return false;
            var command=execution.Issuance.Command;
            if(command.Origin!=PlayableOrderOrigin.Ai||command.Source!=PlayableAiOpeningComposition.SourceIdentity||
                unit.CurrentOrder.CommandSequence!=command.Sequence)return false;
            if(command.Kind==PlayableCommandKind.Attack)return TargetAlive(command.TargetId);
            return !execution.Arrived&&(execution.Suspended||WaitingForWreck(unit.Id)||
                TryActor(unit.Id,out var actor)&&(actor.Moving||actor.Outcome is NavigationOutcome.Moving or NavigationOutcome.Waiting));
        }
        private readonly struct QueuedOrderFrame
        {
            private readonly long issuance, group, sequence, revision, action;
            private readonly PlayableCommandKind kind;
            private readonly NavLocation? anchor;
            private readonly int target, objective, site, slot;

            internal QueuedOrderFrame(QueueIssuance order, long revision, int visibleTarget, int publicObjective)
            {
                var command = order.Command;
                issuance = order.Id;
                group = order.GroupId;
                sequence = command.Sequence;
                this.revision = revision;
                kind = command.Kind;
                anchor = command.TargetLocation?.Detached();
                target = visibleTarget;
                objective = publicObjective;
                site = command.SiteId;
                slot = command.SlotId;
                action = command.Origin == PlayableOrderOrigin.Ai && command.Source == PlayableAiOpeningComposition.SourceIdentity
                    ? command.ActionId : 0;
            }

            internal PlayableQueuedOrderSnapshot Build() => new PlayableQueuedOrderSnapshot(
                issuance, group, sequence, revision, kind, anchor, target, objective, action, site, slot);
        }

        private readonly struct UnitQueueFrame
        {
            private readonly QueuedOrderFrame? active, pending;
            private readonly QueuedOrderFrame[] deferred;
            private readonly PlayableTacticalCompletion completion;
            private readonly bool pendingViable, activeViable, pendingFailed;

            internal UnitQueueFrame(QueuedOrderFrame? active, QueuedOrderFrame? pending, QueuedOrderFrame[] deferred,
                PlayableTacticalCompletion completion, bool pendingViable, bool activeViable, bool pendingFailed)
            {
                this.active = active;
                this.pending = pending;
                this.deferred = deferred;
                this.completion = completion;
                this.pendingViable = pendingViable;
                this.activeViable = activeViable;
                this.pendingFailed = pendingFailed;
            }

            internal PlayableUnitQueueSnapshot Build() => deferred == null ? null : new PlayableUnitQueueSnapshot(
                active?.Build(), pending?.Build(), System.Array.ConvertAll(deferred, row => row.Build()),
                completion, pendingViable, activeViable, pendingFailed);
        }

        internal PlayableUnitQueueSnapshot TacticalQueueProjection(int id, PlayableOwner observer)
            => CaptureUnitQueue(id, observer).Build();

        private UnitQueueFrame CaptureUnitQueue(int id, PlayableOwner observer)
        {
            if (!units.TryGetValue(id, out var unit) || unit.Owner != observer || !tacticalQueues.TryGetValue(id, out var queue))
                return default;

            QueuedOrderFrame Capture(QueueIssuance order, long revision)
            {
                var command = order.Command;
                int target = (command.Kind == PlayableCommandKind.Attack || command.Kind==PlayableCommandKind.Move && command.SlotId==AiExplorerRaid.RaidSlot) && VisibleTarget(observer, command.TargetId)
                    ? command.TargetId : 0;
                int objective = command.Kind == PlayableCommandKind.AttackMove ||
                    command.Kind == PlayableCommandKind.Move && command.SiteId > 0 && sites.ContainsKey(command.SiteId)
                    ? command.SiteId : 0;
                return new QueuedOrderFrame(order, revision, target, objective);
            }

            return new UnitQueueFrame(
                queue.Active == null ? (QueuedOrderFrame?)null : Capture(queue.Active.Issuance, queue.Active.Stamp.Revision),
                queue.Pending == null ? (QueuedOrderFrame?)null : Capture(queue.Pending.Issuance, queue.Pending.Stamp.Revision),
                queue.Deferred.Select(order => Capture(order, 0)).ToArray(), queue.Completion,
                PendingAiRouteViable(id, queue.Pending), ActiveAiOrderViable(unit, queue.Active),
                queue.Pending?.TerminalFailure != null && !WaitingForWreck(id));
        }
    }
}
