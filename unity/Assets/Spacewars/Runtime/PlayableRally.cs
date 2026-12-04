using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    // Intent-only checkpoint; it deliberately contains no route worker/job handle.
    [Serializable] public sealed class PlayableRallyIntentState
    {
        public long Generation,Sequence; public int Building; public PlayableOwner Owner;
        public double TargetX,TargetZ; public string SurfaceId;
    }
    internal sealed partial class PlayableDomain
    {
        private static readonly PlayableEntityKind[] RallyKinds={PlayableEntityKind.Tank,PlayableEntityKind.Explorer,PlayableEntityKind.Shkval};
        internal struct RallyLane
        {
            public int Candidate,ProbeKey;
            public long Request;
            public bool Complete;
            internal bool Matches(RallyLane other)=>Candidate==other.Candidate && ProbeKey==other.ProbeKey &&
                Request==other.Request && Complete==other.Complete;
        }
        private sealed class RallyWork
        {
            public PlayableRallyIntentState Intent;
            public NavGeometry Geometry;
            public readonly RallyLane[] Lanes=new RallyLane[RallyKinds.Length];
            public NavLocation? Location=>Intent.SurfaceId==null?null:new NavLocation(Target,Intent.SurfaceId);
            public NavPoint Target=>new NavPoint(Intent.TargetX,Intent.TargetZ);
            public void Reset(){Array.Clear(Lanes,0,Lanes.Length);Geometry=null;}
        }
        private readonly AuthoritySlotMap<int,RallyWork> rallyWork=new AuthoritySlotMap<int,RallyWork>();
        private readonly List<PlayableCommandReceipt> rallyReceipts=new List<PlayableCommandReceipt>();
        private bool rallyPaused;
        private NavPoint? PendingRally(int id)=>rallyWork.TryGetValue(id,out var work)?(NavPoint?)work.Target:null;
        private Building RallyProducer(int id,PlayableOwner owner)
            =>buildings.TryGetValue(id,out var b)&&b.Owner==owner&&b.Ready&&b.Sale==null&&
              (b.Kind==PlayableBuildingKind.Factory||b.Kind==PlayableBuildingKind.Hangar||TerritoryRules.Center(b.Kind))?b:null;
        // SetRally with this slot is an owner-authored cancellation. It shares
        // the normal permission and producer checks and cancels any pending proof.
        internal const int ClearAiRallySlot = -1;
        private PlayableCommandStatus ClearAiRally(int id, PlayableOwner owner, out string message)
        {
            var b = RallyProducer(id, owner);
            if (b == null || b.Health <= 0)
            {
                message = "Select a ready live owned producer.";
                return PlayableCommandStatus.InvalidEntity;
            }
            if (rallyWork.TryGetValue(id, out var pending))
                FinishRally(id, pending, PlayableCommandStatus.Cancelled, "AI rally no longer needed.");
            b.HasRally = false;
            b.Rally = default;
            sites[b.SiteId].Rallies.Remove(b.SlotId);
            sites[b.SiteId].RallySurfaces.Remove(b.SlotId);
            message = "AI rally cleared.";
            return PlayableCommandStatus.Applied;
        }
        private string RallySurface(Building building) =>
            sites.TryGetValue(building.SiteId,out var site) && site.RallySurfaces.TryGetValue(building.SlotId,out var surface) ? surface : null;

        private string PendingRallySurface(int id) => rallyWork.TryGetValue(id,out var work) ? work.Intent.SurfaceId : null;

        private void StorePadRally(Building b,NavPoint target,NavLocation? location)
        {
            b.Rally=target;
            b.HasRally=true;
            var site=sites[b.SiteId];
            site.Rallies[b.SlotId]=target;
            if(location.HasValue)site.RallySurfaces[b.SlotId]=location.Value.SurfaceId;
            else site.RallySurfaces.Remove(b.SlotId);
        }
        private PlayableCommandStatus Rally(int id,NavPoint target,PlayableOwner issuer,long sequence,out string message,NavLocation? location)
        {
            message="Select a ready live owned producer.";
            if(RallyProducer(id,issuer)==null||RallyProducer(id,issuer).Health<=0)return PlayableCommandStatus.InvalidEntity;
            if(location.HasValue && (!location.Value.Position.Equals(target)||!navigation.Crowd.ValidLocation(location.Value,0)))return PlayableCommandStatus.InvalidTarget;
            if(buildings[id].Kind==PlayableBuildingKind.Hangar){if(!AirInside(target))return PlayableCommandStatus.InvalidTarget;StorePadRally(buildings[id],target,location);message="Air rally set.";return PlayableCommandStatus.Applied;}
            if(rallyWork.TryGetValue(id,out var old))FinishRally(id,old,PlayableCommandStatus.Cancelled,"Superseded rally request.");
            rallyWork[id]=new RallyWork{Intent=new PlayableRallyIntentState{Generation=navigation.Generation,Sequence=sequence,Building=id,Owner=issuer,TargetX=target.X,TargetZ=target.Z,SurfaceId=location?.SurfaceId}};
            // Complete route admission is external to the combat authority tick. The
            // previous point remains installed until every compatible type has proof.
            message="Rally validation pending.";return PlayableCommandStatus.Accepted;
        }
        internal PlayableRallyIntentState[] CaptureRallyIntents()=>rallyWork.Values.OrderBy(w=>w.Intent.Building).Select(w=>new PlayableRallyIntentState{
            Generation=w.Intent.Generation,Sequence=w.Intent.Sequence,Building=w.Intent.Building,Owner=w.Intent.Owner,TargetX=w.Intent.TargetX,TargetZ=w.Intent.TargetZ,SurfaceId=w.Intent.SurfaceId}).ToArray();
        internal void RestoreRallyIntents(PlayableRallyIntentState[] intents)
        {
            if(intents==null||rallyWork.Count!=0||intents.Any(i=>i==null||i.Generation!=navigation.Generation||i.Sequence<1||RallyProducer(i.Building,i.Owner)==null)||intents.Select(i=>i.Building).Distinct().Count()!=intents.Length)
                throw new ArgumentException("Invalid rally intents.");
            foreach(var i in intents)rallyWork[i.Building]=new RallyWork{Intent=new PlayableRallyIntentState{Generation=i.Generation,Sequence=i.Sequence,Building=i.Building,Owner=i.Owner,TargetX=i.TargetX,TargetZ=i.TargetZ,SurfaceId=i.SurfaceId}};
        }
        internal PlayableCommandReceipt[] DrainRallyReceipts(){var result=rallyReceipts.ToArray();rallyReceipts.Clear();return result;}
        private void FinishRally(int id,RallyWork work,PlayableCommandStatus status,string message)
        {
            CancelRallyProbes(work);rallyWork.Remove(id);
            rallyReceipts.Add(new PlayableCommandReceipt(work.Intent.Sequence,Tick,status,message,0,OwnerName(work.Intent.Owner)));
        }
        internal void CancelAllRally(){foreach(var row in rallyWork.ToArray())FinishRally(row.Key,row.Value,PlayableCommandStatus.Cancelled,"Runtime stopped.");}
        internal void SetRallyPaused(bool paused)
        {
            if(paused&&!rallyPaused)foreach(var row in rallyWork){CancelRallyProbes(row.Value);row.Value.Reset();}
            rallyPaused=paused;
        }
        private static bool CompleteRallyRoute(NavigationRequest request,NavPoint[] route)
        {
            if(route.Length==0)return false;
            var end=route[route.Length-1];
            // Frozen browser end<0.001 protocol tolerance, not gameplay tuning.
            if(Math.Sqrt(Math.Pow(end.X-request.Goal.X,2)+Math.Pow(end.Z-request.Goal.Z,2))>=.001)return false;
            var previous=request.Start;
            foreach(var point in route){if(!request.Geometry.SegmentFree(previous,point,request.Profile.Radius))return false;previous=point;}
            return request.Geometry.SegmentFree(previous,request.Goal,request.Profile.Radius);
        }
        // Consume owned facades within the existing transport read boundary.
        // Rally progression keeps only values after receipt retirement.
        private readonly struct RallyRouteResult
        {
            internal readonly long Session,Request,Order;internal readonly int Entity;
            internal readonly NavSolveStatus Status;internal readonly bool Complete;
            internal RallyRouteResult(NavigationAnswer answer)
            {var request=answer.Request;Session=request.Session;Request=request.Request;Order=request.Order;Entity=request.Entity;Status=answer.Status;Complete=answer.Status==NavSolveStatus.Ready&&(answer.Corridor!=null ? request.GoalLocation.Equals(answer.Corridor.Endpoint) : CompleteRallyRoute(request,answer.ReadOnlyRouteBacking));}
        }
        private bool TryTakeRallyResult(out RallyRouteResult result)
        {
            RallyRouteResult value=default;bool taken=false;
            navigation.RunHostStep(()=>{if(navigation.TryProbeAnswer(out var answer)){value=new RallyRouteResult(answer);taken=true;}});
            result=value;return taken;
        }
        private void CancelRallyProbes(RallyWork work)
        {
            foreach(var lane in work.Lanes)
                if(lane.Request!=0)navigation.CancelProbe(lane.ProbeKey);
        }

        // Probes have their own negative entity namespace. The request sequence
        // distinguishes generations of work that reuse the same mailbox key.
        private static int RallyProbeKey(int building,int kind)
        {
            long key=1L+((long)building-1)*RallyKinds.Length+kind;
            // Large legacy IDs still make progress one footprint at a time.
            return key<=int.MaxValue?(int)key:building;
        }

        private void AdvanceRally()
        {
            if(rallyPaused)return;
            var answers=new Dictionary<long,RallyRouteResult>();
            while(TryTakeRallyResult(out var answer))answers[answer.Request]=answer;
            if(rallyWork.Count==0)return;
            var occupied=new HashSet<int>();
            foreach(var work in rallyWork.Values)
                foreach(var lane in work.Lanes)if(lane.Request!=0)occupied.Add(lane.ProbeKey);
            foreach(var row in rallyWork.OrderBy(r=>r.Key).ToArray())
            {
                int id=row.Key;var work=row.Value;var b=RallyProducer(id,work.Intent.Owner);
                if(b==null||b.Health<=0||Outcome!=PlayableMatchOutcome.Playing||work.Intent.Generation!=navigation.Generation){FinishRally(id,work,PlayableCommandStatus.Cancelled,"Producer no longer live/ready/owned.");continue;}
                if(!ReferenceEquals(work.Geometry,Geometry)){
                    foreach(var lane in work.Lanes)if(lane.Request!=0)occupied.Remove(lane.ProbeKey);
                    CancelRallyProbes(work);work.Reset();work.Geometry=Geometry;
                }
                bool valid=true;
                for(int index=0;index<RallyKinds.Length;index++){
                    ref var lane=ref work.Lanes[index];
                    if(lane.Complete)continue;
                    if(lane.Request!=0){
                        if(!answers.TryGetValue(lane.Request,out var result)||result.Session!=navigation.Generation||
                            result.Entity!=-lane.ProbeKey||result.Order!=work.Intent.Sequence)continue;
                        occupied.Remove(lane.ProbeKey);lane.Request=0;lane.ProbeKey=0;
                        if(result.Status==NavSolveStatus.CapacityExceeded){FinishRally(id,work,PlayableCommandStatus.Overflow,"Route capacity exceeded.");valid=false;break;}
                        if(result.Status==NavSolveStatus.InvalidEndpoint){FinishRally(id,work,PlayableCommandStatus.InvalidTarget,"Invalid rally route endpoint.");valid=false;break;}
                        if(result.Status==NavSolveStatus.Ready&&result.Complete){lane.Candidate=0;lane.Complete=true;continue;}
                        if(result.Status!=NavSolveStatus.Stale)lane.Candidate++;
                    }
                    var kind=RallyKinds[index];
                    double radius=PlayableUnitRules.Radius(profile,kind);
                    if(!BattlefieldSurface.Free(profile,Geometry,work.Target,radius,work.Location)){FinishRally(id,work,PlayableCommandStatus.InvalidTarget,"Invalid rally footprint.");valid=false;break;}
                    int key=RallyProbeKey(id,index);
                    if(occupied.Contains(key))continue;
                    // Preserve the deterministic connector preference for each footprint.
                    var exits=FactoryExitCandidates(b,kind).Select((point,order)=>new{point,order})
                        .OrderBy(x=>Geometry.SegmentFree(x.point,work.Target,radius)?0:1).ThenBy(x=>x.order).Select(x=>x.point).ToArray();
                    while(lane.Candidate<exits.Length&&!Geometry.IsFree(exits[lane.Candidate],radius))lane.Candidate++;
                    if(lane.Candidate==exits.Length){FinishRally(id,work,PlayableCommandStatus.InvalidTarget,"Unreachable rally point.");valid=false;break;}
                    var request=navigation.Probe(key,work.Intent.Sequence,profile.Navigation.ForUnit(radius,PlayableUnitRules.Speed(profile,kind,false),PlayableUnitRules.Turn(profile,kind)),exits[lane.Candidate],work.Target,work.Location);
                    if(request!=null){lane.Request=request.Request;lane.ProbeKey=key;occupied.Add(key);}
                }
                if(valid&&work.Lanes.All(l=>l.Complete)){StorePadRally(b,work.Target,work.Location);FinishRally(id,work,PlayableCommandStatus.Applied,"Rally updated.");}
            }
        }
    }
}
