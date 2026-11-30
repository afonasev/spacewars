using System;
using System.Linq;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    public sealed partial class NavigationSession
    {
        private void ValidatePhysicalRestoredRoutes(bool currentRecastSaved){
            if(!(terrain is IRecastPhysicalTerrain)&&!(terrain==null&&UsesRecastGroundRoutes)){if(currentRecastSaved)ValidateAuthoredRecastRestoredRoutes();return;}
            var physical=(INavLayerSweepAuthority)Crowd;
            if(!physicalHostBudget.TryOpenScope(NavigationPreparationKind.Decode,Generation,0,out var scope))throw new InvalidOperationException("Physical route restore qualification refused.");
            using(scope){var r=scope.OwnedReservation();foreach(var actor in Crowd.Units){
                if(!actor.Moving)continue;
                if(!installedExecutions.TryGetValue(actor.Id,out var installed)||installed.StorageOwner?.Corridor?.TypedRoute==null||!actor.GoalLocation.HasValue)throw new ArgumentException("Moving physical actor lost its accepted typed route.");
                var corridor=installed.StorageOwner.Corridor;
                var route=corridor.TypedRoute;
                if(route.RecastPlan==null){
                    ValidateIndependentMotorSuffix(actor,corridor.Corridor.ExecutionEndpoint);
                    continue;
                }
                int cursor=0;
                if(memberGroups.TryGetValue(actor.Id,out var groupId)){var member=groups[groupId].Members.Single(m=>m.Entity==actor.Id);if(member.Recast.Request>0)cursor=member.Recast.Cursor;}
                if(cursor<0||cursor>=route.Legs.Count||route.Legs[cursor].From.SurfaceId!=actor.Location.SurfaceId)throw new ArgumentException("Physical actor/cursor surface mismatch.");
                var at=actor.Location;var provider=route.Legs[0].RecastAuthorityProvider;
                using(var scratch=NavStorageScratch.Reserve(r,8192))foreach(var point in actor.localRoute.Skip(actor.localIndex).Concat(actor.route.Skip(actor.routeIndex))){
                    if(!geometry.SegmentFree(at.Position,point,actor.Radius)||!physical.TraceLayerSweep(provider,at,point,actor.Radius,route,cursor,r,out var end,out var trace))throw new ArgumentException($"Invalid current physical route continuation actor={actor.Id} cursor={cursor} from={at.SurfaceId}:{at.Position.X},{at.Position.Z} to={point.X},{point.Z}.");
                    try{foreach(var leg in trace)if(leg.Kind==NavTypedLegKind.Portal&&!RecastLayerTrace.MatchPortal(route,ref cursor,leg.PortalId,leg.From.SurfaceId,leg.To.SurfaceId))throw new ArgumentException("Physical route portal continuation changed.");}finally{(trace as NavOwnedStorage)?.ReleaseOwner();}at=end;
                }
                // A target at a zero-XZ portal can leave only its source-side
                // XZ waypoint in the remaining motor suffix. Qualify the same
                // accepted semantic step the motor will take on its next frame,
                // without changing any loaded actor or saved cursor.
                if(!at.Equals(actor.GoalLocation.Value)&&at.Position.Equals(actor.GoalLocation.Value.Position)){
                    using(var scratch=NavStorageScratch.Reserve(r,8192)){
                        if(!geometry.SegmentFree(at.Position,actor.GoalLocation.Value.Position,actor.Radius)||!physical.TraceLayerSweep(provider,at,actor.GoalLocation.Value.Position,actor.Radius,route,cursor,r,out var end,out var trace))throw new ArgumentException("Invalid terminal physical route continuation.");
                        try{int crossed=0;foreach(var leg in trace)if(leg.Kind==NavTypedLegKind.Portal){if(!RecastLayerTrace.MatchPortal(route,ref cursor,leg.PortalId,leg.From.SurfaceId,leg.To.SurfaceId))throw new ArgumentException("Physical route terminal portal changed.");crossed++;}if(crossed>0)at=end;}finally{(trace as NavOwnedStorage)?.ReleaseOwner();}
                    }
                }
                if(!at.Equals(actor.GoalLocation.Value))throw new ArgumentException("Current physical route endpoint changed.");
            }}
        }
        private void ValidateAuthoredRecastRestoredRoutes(){
            if(!UsesRecastGroundRoutes||!Crowd.Units.Any(a=>a.Moving&&a.InstalledRequest>0))return;
            if(!physicalHostBudget.TryOpenScope(NavigationPreparationKind.Decode,Generation,0,out var scope))throw new InvalidOperationException("Authored Recast restore qualification refused.");
            using(scope){var r=scope.OwnedReservation();foreach(var actor in Crowd.Units){
                if(!actor.Moving||actor.InstalledRequest==0)continue;
                if(!installedExecutions.TryGetValue(actor.Id,out var installed)||installed.StorageOwner?.Corridor?.TypedRoute==null||!actor.GoalLocation.HasValue)throw new ArgumentException("Moving authored Recast actor lost its accepted typed route.");
                var corridor=installed.StorageOwner.Corridor;
                if(corridor.TypedRoute.RecastPlan==null){
                    ValidateIndependentMotorSuffix(actor,corridor.Corridor.ExecutionEndpoint);
                    continue;
                }
                if(installedExecutions.IsDetached(actor.Id)){
                    // A replacement command can own membership before its route is Ready.
                    // The old motor then follows its saved waypoints without group pacing or cursor.
                    ValidateAuthoredMotorSuffix(actor.Location,actor.GoalLocation,actor.Radius,
                        actor.localRoute.Skip(actor.localIndex).Concat(actor.route.Skip(actor.routeIndex)));
                    continue;
                }
                var route=installed.StorageOwner.Corridor.TypedRoute;var state=NavRecastIntervals.Initial(route);
                if(memberGroups.TryGetValue(actor.Id,out var groupId)){
                    var member=groups[groupId].Members.Single(m=>m.Entity==actor.Id);
                    if(member.Recast.Request!=actor.InstalledRequest)throw new ArgumentException("Authored Recast member/request mismatch.");
                    state=new NavRecastStepState((int)member.Recast.Phase,member.Recast.Cursor,member.Recast.Station,member.Recast.HighWater);
                }
                if(state.Cursor<0||state.Cursor>=route.Legs.Count||route.Legs[state.Cursor].From.SurfaceId!=actor.Location.SurfaceId||
                    !NavRecastIntervals.TryContinuationRejoin(route,state,actor.Location,actor.localRoute,actor.localIndex,actor.route,actor.routeIndex,actor.GoalLocation.Value,r,out _,Crowd,actor.Id))
                    throw new ArgumentException($"Invalid current authored Recast continuation actor={actor.Id} cursor={state.Cursor} routeIndex={actor.routeIndex}.");
            }}
        }
        private void ValidateIndependentMotorSuffix(NavUnit actor,NavLocation endpoint)
        {
            var at=actor.Location;
            foreach(var point in actor.localRoute.Skip(actor.localIndex).Concat(actor.route.Skip(actor.routeIndex)))
                if(!geometry.SegmentFree(at.Position,point,actor.Radius,Crowd.PhysicalLayer(at))||
                   !Crowd.Traverse(at,point,actor.Radius,out at))throw new ArgumentException("Invalid saved independent route.");
            if(!at.Equals(endpoint))throw new ArgumentException("Saved independent route endpoint changed.");
        }
        private void ValidateAuthoredMotorSuffix(NavLocation location,NavLocation? goal,double radius,System.Collections.Generic.IEnumerable<NavPoint> remaining)
        {
            foreach(var point in remaining)
                if(!Crowd.Traverse(location,point,radius,out location))throw new ArgumentException("Invalid saved surface route.");
            if(!goal.HasValue||!Crowd.CompatibleArrival(location,goal.Value,radius))throw new ArgumentException("Saved surface route endpoint mismatch.");
        }
        private void ValidateSurfaceState(NavigationSessionState state)
        {
            if(state.Crowd?.Units==null||state.Crowd.Units.Any(u=>u==null)||state.Requests.Any(r=>r==null)||state.Groups!=null&&state.Groups.Any(g=>g==null||g.Members==null||g.Members.Any(m=>m==null)))throw new ArgumentException("Invalid surface checkpoint collections.");
            var actorById=state.Crowd.Units.ToDictionary(u=>u.Id);
            var pendingByEntity=new System.Collections.Generic.Dictionary<int,NavigationRequestState>();
            foreach(int index in state.PendingRequestIndices.Concat(state.AllocationRequestIndices??Array.Empty<int>())){if(index<0||index>=state.Requests.Length||!pendingByEntity.TryAdd(state.Requests[index].Entity,state.Requests[index]))throw new ArgumentException("Invalid pending surface request indices.");}
            bool legacy=state.SurfaceSemanticsVersion==0;
            if(!legacy&&(state.SurfaceSemanticsVersion!=(terrain?.SurfaceSemanticsVersion??1)||state.SurfaceProviderId!=(terrain?.Id??NavLocation.FlatSurface)))throw new ArgumentException("Terrain surface semantics mismatch.");
            // Explicit legacy codec: the two currently supported authored providers
            // declare single-valued canonical partitions. No generic first-overlap
            // decoder is offered for future layered providers.
            if(legacy&&terrain!=null&&!(terrain is ThreeCrossingsMap)&&!(terrain is FoundryMap))throw new ArgumentException("No legacy location codec for this terrain.");
            NavLocation Bind(NavPoint point,double radius){if(!Crowd.Locate(point,radius,out var bound))throw new ArgumentException("Invalid legacy terrain location.");return bound;}
            void Check(NavLocation? location,NavPoint point,double radius,bool required){
                if(!location.HasValue){if(required)throw new ArgumentException("Missing surface reference.");return;}
                if(!location.Value.Position.Equals(point)||!Crowd.ValidLocation(location.Value,radius))throw new ArgumentException("Invalid surface/XZ reference.");
            }
            foreach(var unit in state.Crowd.Units){
                if(legacy){unit.Location=Bind(unit.Position,unit.Radius);if(unit.Moving)unit.GoalLocation=Bind(unit.Goal,0);}
                Check(unit.Location,unit.Position,unit.Radius,true);Check(unit.GoalLocation,unit.Goal,0,unit.Moving);
                // Physical layered routes are checked after their paid typed BODY
                // and current member cursor have been restored, below.
                // Current authored Recast motors are reselected from the actual
                // typed interval before execution. A saved raw preference can
                // therefore need another accepted index. Defer ONLY declared
                // current installed bodies to the mandatory post-BODY owned
                // continuation guard; retain all pose/goal checks above.
                bool deferOwnedRecast=UsesRecastGroundRoutes&&state.RecastCoordinationVersion==2&&unit.InstalledRequest>0&&state.InstalledExecutions!=null&&state.InstalledExecutions.Any(row=>row.Entity==unit.Id);
                if(terrain!=null&&!(terrain is IRecastPhysicalTerrain)&&unit.Moving&&!deferOwnedRecast)
                    ValidateAuthoredMotorSuffix(unit.Location.Value,unit.GoalLocation,unit.Radius,
                        unit.LocalRoute.Skip(unit.LocalIndex).Concat(unit.Route.Skip(unit.RouteIndex)));
            }
            foreach(var request in state.Requests){
                if(request.Entity<0){
                    // A producer probe can be submitted even when an endpoint cannot be located.
                    Check(request.StartLocation,request.Start,0,false);Check(request.GoalLocation,request.Goal,0,false);
                    continue;
                }
                if(legacy){request.StartLocation=Bind(request.Start,0);request.GoalLocation=Bind(request.Goal,0);}
                Check(request.StartLocation,request.Start,0,true);Check(request.GoalLocation,request.Goal,0,true);
            }
            foreach(var group in state.Groups??Array.Empty<GroupOrderState>()){
                bool spatial=group.Kind==PlayableCommandKind.Move||group.Kind==PlayableCommandKind.AttackMove;
                if(legacy&&spatial)group.OriginalLocation=Bind(group.OriginalGoal,0);
                Check(group.OriginalLocation,group.OriginalGoal,0,spatial&&group.OwnerId!=null);
                foreach(var member in group.Members){if(legacy&&member.HasGoal)member.GoalLocation=Bind(member.Goal,0);Check(member.GoalLocation,member.Goal,0,member.HasGoal);}
            }
            if(!legacy)foreach(var group in state.Groups??Array.Empty<GroupOrderState>())foreach(var member in group.Members){
                if(pendingByEntity.TryGetValue(member.Entity,out var request)){
                    if(!member.HasGoal||!member.Goal.Equals(request.Goal)||!member.GoalLocation.Equals(request.GoalLocation))throw new ArgumentException("Pending group surface assignment mismatch.");
                }else{if(!actorById.TryGetValue(member.Entity,out var actor))throw new ArgumentException("Missing surface group actor.");if(actor.Moving&&(!member.HasGoal||!member.Goal.Equals(actor.Goal)||!member.GoalLocation.Equals(actor.GoalLocation))&&!(actor.InstalledRequest>0&&actor.FailedRequest>actor.InstalledRequest&&actor.FailedGroupId==group.GroupId&&actor.FailedRevision==member.OrderRevision&&actor.FailedGoal.Equals(member.GoalLocation)&&state.Orders.Any(o=>o.Entity==actor.Id&&o.Order==actor.FailedOrder)))throw new ArgumentException("Installed group surface assignment mismatch.");}
            }
            foreach(var row in state.Reservations.Concat(state.RetainedGoals)){
                var member=state.Groups?.SelectMany(g=>g.Members).FirstOrDefault(m=>m.Entity==row.Entity);
                if(!legacy){
                    if(member==null||!member.HasGoal||!member.Goal.Equals(row.Point)||!member.GoalLocation.HasValue)throw new ArgumentException("Unbound reservation/retained goal.");
                    if(pendingByEntity.TryGetValue(row.Entity,out var request)&&(!request.Goal.Equals(row.Point)||!request.GoalLocation.Equals(member.GoalLocation)))throw new ArgumentException("Reservation/pending surface mismatch.");
                }
            }
        }
    }
}
