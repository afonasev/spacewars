using System;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    // A fresh, paid sufficient proof. Historical route proofs remain unchanged.
    // Full path bounds deliberately include consumed prefixes (conservative).
    internal sealed class InstalledGeometryMemberV2 : NavOwnedStorage,INavPhysicalBody
    {
        private static readonly long Layout=NavStorageLayout.ObjectBytesBound(typeof(InstalledGeometryMemberV2));
        internal NavigationHostRequest Request;internal NavigationHostCorridor Corridor;internal NavRetainedArray<NavPoint> Global,Local;
        internal readonly NavPoint Position;
        internal int RemainingIndex=-1,RemainingLocalIndex;
        private InstalledGeometryMemberV2(NavPoint position,bool owned):base(Layout){Position=position;if(owned)Retain();}
        internal override bool IsImmutableCaptureRoot=>Request!=null&&Corridor!=null&&Global!=null&&Local!=null;
        public NavPhysicalTag PhysicalTag=>new NavPhysicalTag(NavPhysicalStorageKind.InstalledExecution,value:RemainingIndex<0?NavPhysicalValueKind.InstalledGeometryMemberV2:NavPhysicalValueKind.WreckGeometryMemberV1);
        internal static InstalledGeometryMemberV2 Create(NavigationHostRequest request,NavigationHostCorridor corridor,NavRetainedArray<NavPoint> global,NavRetainedArray<NavPoint> local,NavPoint position,INavStorageReservation r,bool owned=true)
        {
            if(request==null||corridor==null||global==null||local==null||!ReferenceEquals(corridor.RequestOwner,request)||!Finite(position.X)||!Finite(position.Z))throw new ArgumentException("Invalid geometry certificate member.");
            NavStorageAdmission.RequireOwned(r,request);NavStorageAdmission.RequireOwned(r,corridor);NavStorageAdmission.RequireOwned(r,global);NavStorageAdmission.RequireOwned(r,local);
            using(var a=new NavStorageAllocation(r.TryReserve)){a.Reserve(Layout);var v=a.Register(new InstalledGeometryMemberV2(position,owned));try{v.Request=NavPhysicalMacro.Acquire(v,request);v.Corridor=NavPhysicalMacro.Acquire(v,corridor);v.Global=NavPhysicalMacro.Acquire(v,global);v.Local=NavPhysicalMacro.Acquire(v,local);return v;}catch{if(owned)v.Release();throw;}}
        }
        internal bool RemainingDisjoint(NavObstacle o)
        {
            if (!NavigationSession.ObstacleNearHull(Position,Corridor.Corridor.Radius,o)) return true;
            if(o.PhysicalLayer>=0){
                var surfaces=Corridor.ProviderOwner.Provider.Surfaces;
                if(o.PhysicalLayer>=surfaces.Count)return false;
                string layer=surfaces[o.PhysicalLayer].Id;bool relevant=false;
                foreach(var leg in Corridor.TypedRoute.Legs)if(leg.From.SurfaceId==layer||leg.To.SurfaceId==layer)relevant=true;
                if(!relevant&&Request.Request.StartLocation?.SurfaceId!=layer&&Request.Request.GoalLocation?.SurfaceId!=layer)return true;
            }
            var from=Position;double radius=Corridor.Corridor.Radius;
            bool Segment(NavPoint to){
                double x=o.CircleCenter.X,z=o.CircleCenter.Z,dx=to.X-from.X,dz=to.Z-from.Z;
                double length=dx*dx+dz*dz,t=length==0?0:Math.Max(0,Math.Min(1,((x-from.X)*dx+(z-from.Z)*dz)/length));
                double ex=from.X+t*dx-x,ez=from.Z+t*dz-z;
                double clearance=radius+o.CircleRadius;
                bool safe=ex*ex+ez*ez>clearance*clearance;from=to;return safe;
            }
            if(o.CircleRadius<=0)return Disjoint(o);
            for(int i=RemainingLocalIndex;i<Local.Count;i++)if(!Segment(Local[i]))return false;
            for(int i=RemainingIndex;i<Global.Count;i++)if(!Segment(Global[i]))return false;
            return Segment(Corridor.Corridor.Endpoint.Position);
        }
        internal bool Disjoint(NavObstacle o)
        {
            if (!NavigationSession.ObstacleNearHull(Position,Corridor.Corridor.Radius,o)) return true;
            double minX=Position.X,maxX=Position.X,minZ=Position.Z,maxZ=Position.Z;
            void Include(NavPoint p){minX=Math.Min(minX,p.X);maxX=Math.Max(maxX,p.X);minZ=Math.Min(minZ,p.Z);maxZ=Math.Max(maxZ,p.Z);}
            Include(Corridor.Corridor.Origin.Position);Include(Corridor.Corridor.Endpoint.Position);
            foreach(var leg in Corridor.Corridor.Legs){Include(leg.From.Position);Include(leg.To.Position);}foreach(var p in Global)Include(p);foreach(var p in Local)Include(p);
            double radius=Corridor.Corridor.Radius;minX=Outward(minX-radius,false);minZ=Outward(minZ-radius,false);maxX=Outward(maxX+radius,true);maxZ=Outward(maxZ+radius,true);
            return Finite(minX)&&Finite(minZ)&&Finite(maxX)&&Finite(maxZ)&&(maxX<o.MinX||minX>o.MaxX||maxZ<o.MinZ||minZ>o.MaxZ);
        }
        private static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
        private static double Outward(double x,bool up){if(x==0)return up?double.Epsilon:-double.Epsilon;long b=BitConverter.DoubleToInt64Bits(x);return BitConverter.Int64BitsToDouble(b+((x>0)==up?1:-1));}
        public void WritePhysicalBody(NavPhysicalBodyWriter w){WorldWire.Write(w.Output,Position);NavPhysicalMacro.WriteEdge(w,this,Request);NavPhysicalMacro.WriteEdge(w,this,Corridor);NavPhysicalMacro.WriteEdge(w,this,Global);NavPhysicalMacro.WriteEdge(w,this,Local);if(RemainingIndex>=0){w.Output.Write(RemainingIndex);w.Output.Write(RemainingLocalIndex);}}
        internal static InstalledGeometryMemberV2 Read(NavPhysicalBodyReader r,bool remaining=false){var p=WorldWire.ReadPoint(r.Input);var request=NavPhysicalMacro.ReadEdge<NavigationHostRequest>(r);var corridor=NavPhysicalMacro.ReadEdge<NavigationHostCorridor>(r);var global=NavPhysicalMacro.ReadEdge<NavRetainedArray<NavPoint>>(r);var local=NavPhysicalMacro.ReadEdge<NavRetainedArray<NavPoint>>(r);var result=Create(request,corridor,global,local,p,r.Reservation,false);if(remaining){result.RemainingIndex=r.Input.ReadInt32();result.RemainingLocalIndex=r.Input.ReadInt32();if(result.RemainingIndex<0||result.RemainingIndex>global.Count||result.RemainingLocalIndex<0||result.RemainingLocalIndex>local.Count)throw new ArgumentException("Invalid remaining route proof.");}return result;}
        protected override void ReleaseEdges(){Request?.Release();Corridor?.Release();Global?.Release();Local?.Release();Request=null;Corridor=null;Global=Local=null;}
    }
    internal sealed class InstalledGeometryCertificateV2 : NavOwnedStorage,INavPhysicalBody
    {
        private static readonly long Layout=NavStorageLayout.ObjectBytesBound(typeof(InstalledGeometryCertificateV2));
        private NavPhysicalValueKind proofKind;
        internal bool PreservesFoundationMarch=>proofKind==NavPhysicalValueKind.FoundationMarchCertificateV1||proofKind==NavPhysicalValueKind.MixedFoundationMarchCertificateV1;
        internal NavigationAuthorityGroup Group;internal NavGeometry Before,Current;private NavGeometry.OwnedBuffers beforeOwner,currentOwner;internal NavRetainedArray<NavOwnedStorage> Members;
        private InstalledGeometryCertificateV2(bool owned):base(Layout){if(owned)Retain();}
        internal override bool IsImmutableCaptureRoot=>Group!=null&&Members!=null&&Before!=null&&Current!=null;
        public NavPhysicalTag PhysicalTag=>new NavPhysicalTag(NavPhysicalStorageKind.InstalledExecution,value:proofKind);
        internal static bool AddOnly(NavGeometry before,NavGeometry current)
        {
            if(before==null||current==null||before.HalfExtent!=current.HalfExtent||current.Revision<=before.Revision||current.Obstacles.Count<=before.Obstacles.Count)return false;
            // Exact ordered subsequence, plus uniqueness: no unnoticed replace/remove.
            int at=0;for(int n=0;n<current.Obstacles.Count;n++){var o=current.Obstacles[n];for(int j=0;j<n;j++)if(o.GeometryEquals(current.Obstacles[j]))return false;
                if(at<before.Obstacles.Count&&o.GeometryEquals(before.Obstacles[at]))at++;else if(o.Polygon!=null||o.CircleRadius!=0||o.Bottom!=0||!double.IsNaN(o.Top))return false;
            }return at==before.Obstacles.Count;
        }
        // An exact common prefix is already proved present in both immutable
        // inputs. Skip its quadratic set search; suffixes still use full exact
        // membership so reordered/duplicate obstacles keep the same semantics.
        private static int CommonPrefix(NavGeometry before,NavGeometry current)
        {int at=0;while(at<before.Obstacles.Count&&at<current.Obstacles.Count&&before.Obstacles[at].GeometryEquals(current.Obstacles[at]))at++;return at;}
        // Only transient circular footprints may differ; static topology is identical.
        internal static bool WreckDelta(NavGeometry before,NavGeometry current)
        {
            if(before==null||current==null||before.HalfExtent!=current.HalfExtent||current.Revision<=before.Revision)return false;
            int prefix=CommonPrefix(before,current);
            for(int i=prefix;i<before.Obstacles.Count;i++){var o=before.Obstacles[i];if(o.CircleRadius<=0&&!Contains(current,o))return false;}
            for(int i=prefix;i<current.Obstacles.Count;i++){var o=current.Obstacles[i];if(o.CircleRadius<=0&&!Contains(before,o))return false;}
            return true;
        }
        private static bool IsBuildingFootprint(NavObstacle obstacle)
            =>obstacle.CircleRadius==0&&obstacle.Polygon==null&&obstacle.Bottom==0&&double.IsNaN(obstacle.Top);

        internal static bool BuildingRemovalDelta(NavGeometry before,NavGeometry current)
        {
            if(before==null||current==null||before.HalfExtent!=current.HalfExtent||current.Revision<=before.Revision)return false;
            int prefix=CommonPrefix(before,current);
            bool removed=false;
            for(int i=prefix;i<before.Obstacles.Count;i++){
                var obstacle=before.Obstacles[i];
                if(obstacle.CircleRadius>0||Contains(current,obstacle))continue;
                if(!IsBuildingFootprint(obstacle))return false;
                removed=true;
            }
            if(!removed)return false;
            for(int i=prefix;i<current.Obstacles.Count;i++){
                var obstacle=current.Obstacles[i];
                if(obstacle.CircleRadius<=0&&!Contains(before,obstacle))return false;
            }
            return true;
        }

        // A route can already have survived both foundations and wrecks. Its
        // original request geometry therefore need not differ from current by
        // only the latest kind of publication. Reprove the complete accumulated
        // delta: retain every original static obstacle, allow new foundations
        // and transient circles, then check every added footprint below.
        internal static bool CarryHistoryDelta(NavGeometry original,NavGeometry current,bool allowBuildingRemoval=false)
        {
            if(original==null||current==null||original.HalfExtent!=current.HalfExtent||current.Revision<=original.Revision)return false;
            int prefix=CommonPrefix(original,current);
            for(int i=prefix;i<original.Obstacles.Count;i++){
                var obstacle=original.Obstacles[i];
                if(obstacle.CircleRadius<=0&&!(allowBuildingRemoval&&IsBuildingFootprint(obstacle))&&!Contains(current,obstacle))return false;
            }
            for(int i=prefix;i<current.Obstacles.Count;i++){
                var obstacle=current.Obstacles[i];
                if(obstacle.CircleRadius>0||Contains(original,obstacle))continue;
                if(!IsBuildingFootprint(obstacle))return false;
            }
            return true;
        }
        // Borrowed for one geometry publication. The before/current topology test
        // is shared by all actors; consecutive routes often share their original
        // request geometry as well. Capture and restore verify the inputs fresh.
        internal sealed class RemainingGeometryDelta
        {
            private readonly NavGeometry before,current;
            private readonly NavObstacle[] added;
            private NavGeometry original;
            private int count;
            private bool validHistory;
            internal readonly bool Valid;
            private readonly bool foundation,buildingRemoval;
            internal RemainingGeometryDelta(NavGeometry before,NavGeometry current,bool foundation=false,bool buildingRemoval=false)
            {
                this.before=before;this.current=current;
                this.foundation=foundation;
                this.buildingRemoval=buildingRemoval;
                Valid=foundation?AddOnly(before,current):buildingRemoval?BuildingRemovalDelta(before,current):WreckDelta(before,current);
                if(Valid)added=new NavObstacle[current.Obstacles.Count];
            }
            internal bool Matches(NavGeometry oldGeometry,NavGeometry newGeometry,bool foundationChanges,bool removesBuilding)
                =>Valid&&foundation==foundationChanges&&buildingRemoval==removesBuilding&&ReferenceEquals(before,oldGeometry)&&ReferenceEquals(current,newGeometry);
            internal bool Disjoint(NavGeometry source,InstalledGeometryMemberV2 row)
            {
                if(!ReferenceEquals(original,source)){
                    original=source;
                    count=0;
                    validHistory=CarryHistoryDelta(source,current,allowBuildingRemoval:true);
                    if(validHistory)for(int n=CommonPrefix(source,current);n<current.Obstacles.Count;n++){
                        var obstacle=current.Obstacles[n];
                        if(!Contains(source,obstacle))added[count++]=obstacle;
                    }
                }
                if(!validHistory)return false;
                for(int i=0;i<count;i++)if(!row.RemainingDisjoint(added[i]))return false;
                return true;
            }
        }
        private static bool Contains(NavGeometry geometry,NavObstacle obstacle)
        {
            for(int i=0;i<geometry.Obstacles.Count;i++)if(geometry.Obstacles[i].GeometryEquals(obstacle))return true;
            return false;
        }
        internal static bool SafeWreck(NavigationAuthorityGroup group,NavGeometry before,NavGeometry current,NavRetainedArray<NavOwnedStorage> members)
            =>SafeRemaining(group,before,current,members,null,false);

        // A direct replan can own an independent route without formation progress.
        // Its installed request and member still bind the same physical proof.
        internal static bool SupportsRemainingRoute(NavigationAuthorityGroup group)
            =>group!=null&&(group.Data.MarchVersion==2||group.Data.MarchVersion==0&&group.Members.Count==1);

        private static bool SafeRemaining(NavigationAuthorityGroup group,NavGeometry before,NavGeometry current,
            NavRetainedArray<NavOwnedStorage> members,RemainingGeometryDelta delta,bool foundation,bool buildingRemoval=false,bool allowInactivePeers=false)
        {
            if(!SupportsRemainingRoute(group)||foundation&&group.Data.MarchVersion!=2||members==null||members.Count<1||
                !(delta?.Matches(before,current,foundation,buildingRemoval)??(foundation?AddOnly(before,current):buildingRemoval?BuildingRemovalDelta(before,current):WreckDelta(before,current))))return false;
            if(foundation&&!CoversFoundationMarch(group,members,allowInactivePeers))return false;
            for(int i=0;i<members.Count;i++){
                if(!(members[i] is InstalledGeometryMemberV2 row)||row.RemainingIndex<0||row.RemainingIndex>row.Global.Count||row.RemainingLocalIndex<0||row.RemainingLocalIndex>row.Local.Count)return false;
                var d=row.Corridor.Corridor;var q=row.Request.Request;NavigationAuthorityMember member=null;
                foreach(var value in group.Members)if(((NavigationAuthorityMember)value).Data.Entity==d.Entity)member=(NavigationAuthorityMember)value;
                if(member==null)return false;var m=member.Data;
                if(d.Group!=group.Data.GroupId||d.RootRevision!=group.Data.OrderRevision||d.CommandSequence!=group.Data.CommandSequence||d.IssuedTick!=group.Data.IssuedTick||d.Incarnation!=m.Incarnation||d.Mobility!=m.MobilityRevision||d.ActivationRevision!=m.OrderRevision||group.Data.MarchVersion==2&&q.ProfileRevision!=group.Data.MarchProfileRevision||d.HoldBinding!=q.HeldIdentity||!m.HasGoal||!m.Goal.Equals(d.Endpoint.Position)||!m.HasLocation||!member.GoalLocation.Value.Equals(d.Endpoint))return false;
                if(foundation&&(q.MemberIdentity==null||q.MemberIdentity.GroupId!=group.Data.GroupId||
                    q.MemberIdentity.MembershipRevision!=group.Data.MembershipRevision||q.MemberIdentity.Incarnation!=m.Incarnation||
                    q.MemberIdentity.OrderRevision!=m.OrderRevision||q.MemberIdentity.MobilityRevision!=m.MobilityRevision))return false;
                // Check all additions since the original installation, including
                // obstacles carried across previous publications.
                if(delta!=null){if(!delta.Disjoint(q.BaseGeometry,row))return false;}
                else{
                    if(!CarryHistoryDelta(q.BaseGeometry,current,allowBuildingRemoval:true))return false;
                    for(int n=CommonPrefix(q.BaseGeometry,current);n<current.Obstacles.Count;n++){
                        var obstacle=current.Obstacles[n];
                        if(!Contains(q.BaseGeometry,obstacle)&&!row.RemainingDisjoint(obstacle))return false;
                    }
                }
                for(int j=0;j<i;j++)if(((InstalledGeometryMemberV2)members[j]).Request.Request.Entity==q.Entity)return false;
            }return true;
        }
        internal static bool IsStoppedFoundationPeer(NavigationAuthorityMember.Values member)
            =>member.Phase==GroupMemberPhase.Stopped&&!member.FormationReleased&&member.Reservation==0&&member.ProgressRequest==0;

        internal static bool IsPendingFoundationPeer(NavigationAuthorityMember.Values member)
            => !member.FormationReleased && (member.Phase == GroupMemberPhase.PendingRoute || member.Phase == GroupMemberPhase.Allocating);

        internal static bool IsArrivedFoundationPeer(NavigationAuthorityMember.Values member)
            => !member.FormationReleased && member.Phase == GroupMemberPhase.Arrived;

        private static bool CoversFoundationMarch(NavigationAuthorityGroup group,NavRetainedArray<NavOwnedStorage> members,bool allowInactivePeers)
        {
            // Proof rows bind every marching peer in member order. Pending peers have
            // no installed motion to carry and retry against the new geometry.
            if(members.Count>=group.Members.Count)return false;
            int at=0;
            foreach(var value in group.Members){
                var member=((NavigationAuthorityMember)value).Data;
                if(IsStoppedFoundationPeer(member) || allowInactivePeers && (IsPendingFoundationPeer(member) || IsArrivedFoundationPeer(member)))continue;
                if(member.Phase!=GroupMemberPhase.March||member.FormationReleased||at==members.Count||
                    !(members[at++] is InstalledGeometryMemberV2 row)||row.Request.Request.Entity!=member.Entity)return false;
            }
            return at==members.Count;
        }

        internal static bool Safe(NavigationAuthorityGroup group,NavGeometry before,NavGeometry current,NavRetainedArray<NavOwnedStorage> members)
        {
            if(group==null||group.Data.MarchVersion!=2||members==null||members.Count!=group.Members.Count||!AddOnly(before,current))return false;
            for(int i=0;i<members.Count;i++){
                if(!(members[i] is InstalledGeometryMemberV2 row))return false;var d=row.Corridor.Corridor;var m=((NavigationAuthorityMember)group.Members[i]).Data;var q=row.Request.Request;
                if(d.Group!=group.Data.GroupId||d.RootRevision!=group.Data.OrderRevision||d.CommandSequence!=group.Data.CommandSequence||d.IssuedTick!=group.Data.IssuedTick||d.Entity!=m.Entity||d.Incarnation!=m.Incarnation||d.Mobility!=m.MobilityRevision||d.ActivationRevision!=m.OrderRevision||q.ProfileRevision!=group.Data.MarchProfileRevision||q.MemberIdentity==null||q.MemberIdentity.MembershipRevision!=group.Data.MembershipRevision||d.HoldBinding!=q.HeldIdentity||!m.HasGoal||!m.Goal.Equals(d.Endpoint.Position)||!m.HasLocation||!((NavigationAuthorityMember)group.Members[i]).GoalLocation.Value.Equals(d.Endpoint))return false;
                if(!CarryHistoryDelta(q.BaseGeometry,current,allowBuildingRemoval:true))return false;
                // Prove every footprint added since both original proof and last authority.
                for(int n=0;n<current.Obstacles.Count;n++){var o=current.Obstacles[n];bool old=false;foreach(var b in q.BaseGeometry.Obstacles)if(b.GeometryEquals(o)){old=true;break;}if(!old&&!row.Disjoint(o))return false;}
            }return true;
        }
        internal static InstalledGeometryCertificateV2 Create(NavigationAuthorityGroup group,NavGeometry before,NavGeometry current,NavRetainedArray<NavOwnedStorage> members,INavStorageReservation r,bool owned=true,bool wreckChanges=false)
        {
            var value=TryCreate(group,before,current,members,r,owned,wreckChanges);
            if(value==null)throw new ArgumentException("Insufficient installed geometry certificate.");
            return value;
        }
        // The proof is pure over pinned immutable inputs. Test and allocate in one
        // entry point so ordinary preparation does not compute it twice. Capture
        // and restoration still validate the complete certificate independently.
        internal static InstalledGeometryCertificateV2 TryCreate(NavigationAuthorityGroup group,NavGeometry before,NavGeometry current,NavRetainedArray<NavOwnedStorage> members,INavStorageReservation r,bool owned=true,bool wreckChanges=false,RemainingGeometryDelta delta=null)
        {
            var kind=wreckChanges?NavPhysicalValueKind.WreckGeometryCertificateV1:NavPhysicalValueKind.InstalledGeometryCertificateV2;
            return TryCreateProof(group,before,current,members,r,owned,kind,delta);
        }
        internal static InstalledGeometryCertificateV2 TryCreateAfterBuildingRemoval(NavigationAuthorityGroup group,
            NavGeometry before,NavGeometry current,NavRetainedArray<NavOwnedStorage> members,INavStorageReservation r,RemainingGeometryDelta delta)
            =>TryCreateProof(group,before,current,members,r,true,NavPhysicalValueKind.RemovedObstacleCertificateV1,delta);

        internal static InstalledGeometryCertificateV2 TryCreateFoundationMarch(NavigationAuthorityGroup group,NavGeometry before,
            NavGeometry current,NavRetainedArray<NavOwnedStorage> members,INavStorageReservation r,RemainingGeometryDelta delta,bool inactivePeers=false)
            =>TryCreateProof(group,before,current,members,r,true,inactivePeers ? NavPhysicalValueKind.MixedFoundationMarchCertificateV1 : NavPhysicalValueKind.FoundationMarchCertificateV1,delta);

        private static bool SafeProof(NavigationAuthorityGroup group,NavGeometry before,NavGeometry current,
            NavRetainedArray<NavOwnedStorage> members,NavPhysicalValueKind kind,RemainingGeometryDelta delta=null)
        {
            switch(kind){
                case NavPhysicalValueKind.InstalledGeometryCertificateV2:return Safe(group,before,current,members);
                case NavPhysicalValueKind.WreckGeometryCertificateV1:return SafeRemaining(group,before,current,members,delta,false);
                case NavPhysicalValueKind.MixedFoundationMarchCertificateV1:return SafeRemaining(group,before,current,members,delta,true,allowInactivePeers:true);
                case NavPhysicalValueKind.FoundationMarchCertificateV1:return SafeRemaining(group,before,current,members,delta,true);
                case NavPhysicalValueKind.RemovedObstacleCertificateV1:return SafeRemaining(group,before,current,members,delta,false,buildingRemoval:true);
                default:return false;
            }
        }

        private static InstalledGeometryCertificateV2 TryCreateProof(NavigationAuthorityGroup group,NavGeometry before,NavGeometry current,
            NavRetainedArray<NavOwnedStorage> members,INavStorageReservation r,bool owned,NavPhysicalValueKind kind,RemainingGeometryDelta delta)
        {
            if(!SafeProof(group,before,current,members,kind,delta))return null;
            NavStorageAdmission.RequireOwned(r,group);NavStorageAdmission.RequireOwned(r,before.StorageRoot);NavStorageAdmission.RequireOwned(r,current.StorageRoot);NavStorageAdmission.RequireOwned(r,members);
            using(var a=new NavStorageAllocation(r.TryReserve)){a.Reserve(Layout);var v=a.Register(new InstalledGeometryCertificateV2(owned));try{v.proofKind=kind;v.Group=NavPhysicalMacro.Acquire(v,group);v.beforeOwner=NavPhysicalMacro.Acquire(v,(NavGeometry.OwnedBuffers)before.StorageRoot);v.currentOwner=NavPhysicalMacro.Acquire(v,(NavGeometry.OwnedBuffers)current.StorageRoot);v.Before=(NavGeometry)v.beforeOwner.Facade;v.Current=(NavGeometry)v.currentOwner.Facade;v.Members=NavPhysicalMacro.Acquire(v,members);return v;}catch{if(owned)v.Release();throw;}}
        }
        internal bool Binds(NavigationHostRequest request,NavigationHostCorridor corridor,NavRetainedArray<NavPoint> route)
        {foreach(var value in Members){var row=(InstalledGeometryMemberV2)value;if(ReferenceEquals(row.Request,request)&&ReferenceEquals(row.Corridor,corridor)&&ReferenceEquals(row.Global,route))return true;}return false;}
        public void WritePhysicalBody(NavPhysicalBodyWriter w){if(!SafeProof(Group,Before,Current,Members,proofKind))throw new ArgumentException("Invalid geometry certificate.");NavPhysicalMacro.WriteEdge(w,this,Group);NavPhysicalMacro.WriteEdge(w,this,beforeOwner);NavPhysicalMacro.WriteEdge(w,this,currentOwner);NavPhysicalMacro.WriteEdge(w,this,Members);}
        internal static InstalledGeometryCertificateV2 Read(NavPhysicalBodyReader r,
            NavPhysicalValueKind kind=NavPhysicalValueKind.InstalledGeometryCertificateV2)
        {
            var group=NavPhysicalMacro.ReadEdge<NavigationAuthorityGroup>(r);
            var before=NavPhysicalMacro.ReadEdge<NavGeometry.OwnedBuffers>(r);
            var current=NavPhysicalMacro.ReadEdge<NavGeometry.OwnedBuffers>(r);
            var members=NavPhysicalMacro.ReadEdge<NavRetainedArray<NavOwnedStorage>>(r);
            if(!(before.Facade is NavGeometry b)||!(current.Facade is NavGeometry c))throw new ArgumentException("Invalid geometry certificate domains.");
            return TryCreateProof(group,b,c,members,r.Reservation,false,kind,null) ??
                throw new ArgumentException("Insufficient installed geometry certificate.");
        }
        protected override void ReleaseEdges(){Group?.Release();beforeOwner?.Release();currentOwner?.Release();Members?.Release();Group=null;Before=Current=null;beforeOwner=currentOwner=null;Members=null;}
    }
}
