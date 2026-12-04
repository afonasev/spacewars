using System;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    public sealed partial class NavigationSession
    {
        private static bool PreservedEntity(PreparedRebind c,long entity){foreach(var a in c.Actors)if(a.Id==entity)return a.Preserve;return false;}
        private bool PrepareInstalledGeometryCarry(PreparedRebind c,NavGeometry basis,bool compatible,INavStorageReservation r)
        {
            using var carryTiming=PerformanceProfile.Measure(ProfileStage.WreckCarry);
            if(!c.GeometryChange||c.GeometryDomain==null||!compatible)return false;
            var oldGeometry=(NavGeometry)c.SourceCore.NavigationGeometry.Facade;
            long bytes=checked(NavStorageLayout.ObjectBytesBound(typeof(InstalledGeometryCertificateV2.RemainingGeometryDelta))+
                NavigationCaptureDtoStorage.ArrayBytes<NavObstacle>(basis.Obstacles.Count));
            if(NavStorageScratch.TryReserve(r,bytes,out var scratch)){
                using(scratch){
                    var delta=new InstalledGeometryCertificateV2.RemainingGeometryDelta(oldGeometry,basis);
                    if(delta.Valid){
                        PrepareRemainingGeometryCarry(c,oldGeometry,basis,r,delta,false);
                        CountGeometryCarry(c);
                        return true;
                    }
                    var removal=new InstalledGeometryCertificateV2.RemainingGeometryDelta(oldGeometry,basis,buildingRemoval:true);
                    if(removal.Valid){
                        PrepareRemainingGeometryCarry(c,oldGeometry,basis,r,removal,true);
                        CountGeometryCarry(c);
                        return true;
                    }
                }
            }else{
                bool wreckChange=InstalledGeometryCertificateV2.WreckDelta(oldGeometry,basis);
                if(wreckChange||InstalledGeometryCertificateV2.BuildingRemovalDelta(oldGeometry,basis)){
                    PrepareRemainingGeometryCarry(c,oldGeometry,basis,r,null,!wreckChange);
                    CountGeometryCarry(c);
                    return true;
                }
            }
            if(c.Foundations.Length==0)return false;
            var before=(NavGeometry)c.SourceCore.NavigationGeometry.Facade;
            if(!InstalledGeometryCertificateV2.AddOnly(before,basis))return false;
            int added=0;foreach(var o in basis.Obstacles){bool old=false;foreach(var b in before.Obstacles)if(b.GeometryEquals(o)){old=true;break;}if(old)continue;bool foundation=false;foreach(var f in c.Foundations)if(o.GeometryEquals(f.Footprint(c.GeometryDomain))){foundation=true;break;}if(!foundation)return false;added++;}if(added!=c.Foundations.Length)return false;
            using(NavStorageScratch.Reserve(r,checked(128L+16L*c.Actors.Length))){
                InstalledGeometryCertificateV2.RemainingGeometryDelta foundationDelta=null;
                IDisposable foundationScratch=null;
                try{
                    for(int a=0;a<c.Actors.Length;a++){
                        var fact=c.Actors[a];if(fact.Group==null||fact.Version.Data.MarchVersion!=2)continue;
                        bool visited=false;for(int j=0;j<a;j++)if(ReferenceEquals(c.Actors[j].Group,fact.Group)){visited=true;break;}if(visited)continue;
                        int count=fact.Version.Members.Count;var rows=new NavOwnedStorage[count];bool eligible=true;
                        for(int m=0;m<count;m++){
                            var member=((NavigationAuthorityMember)fact.Version.Members[m]).Data;int at=-1;for(int j=0;j<c.Actors.Length;j++)if(c.Actors[j].Id==member.Entity)at=j;
                            if(at<0||!CanCarryGeometryExecution(c,c.Actors[at],before)){eligible=false;break;}
                        }
                        if(!eligible){
                            if(c.RemovalIds==null)PrepareFoundationMarch(c,fact,before,basis,r,ref foundationDelta,ref foundationScratch);
                            continue;
                        }
                        NavRetainedArray<NavOwnedStorage> members=null;InstalledGeometryCertificateV2 certificate=null;
                        try{
                            for(int m=0;m<count;m++){
                                int entity=((NavigationAuthorityMember)fact.Version.Members[m]).Data.Entity;int at=0;while(c.Actors[at].Id!=entity)at++;var row=c.Actors[at];var local=row.Local as NavRetainedArray<NavPoint>;NavRetainedArray<NavPoint> empty=null;
                                try{if(local==null)local=empty=NavRetainedArray<NavPoint>.Copy(Array.Empty<NavPoint>(),r.TryReserve);rows[m]=InstalledGeometryMemberV2.Create(row.Installed.Request,row.Installed.Corridor,row.Installed.Route,local,row.Position,r);}finally{empty?.Release();}
                            }
                            members=NavRetainedArray<NavOwnedStorage>.Copy(rows,r.TryReserve);
                            certificate=InstalledGeometryCertificateV2.TryCreate(fact.Version,before,basis,members,r);
                            if(certificate==null)continue;
                            // No publication until every member owner has been prepared.
                            for(int m=0;m<count;m++){int entity=((NavigationAuthorityMember)fact.Version.Members[m]).Data.Entity;int at=0;while(c.Actors[at].Id!=entity)at++;ref var row=ref c.Actors[at];row.NextInstalled=NavigationInstalledExecutionOwner.CarryOwned(row.Installed,certificate,r);row.Preserve=true;}
                        }finally{certificate?.Release();members?.Release();foreach(var row in rows)row?.Release();}
                    }
                }finally{foundationScratch?.Dispose();}
            }
            CountGeometryCarry(c);
            return true;
        }
        private bool CanCarryGeometryExecution(PreparedRebind c,in RebindActor row,NavGeometry before)
        {
            var corridor=row.Installed?.Corridor.Corridor;
            var nextProfile=(NavigationProfile)c.Core.Profile.Facade;
            return corridor!=null&&!corridor.IsVerifiedPrefix&&row.Active&&!row.Detached&&!row.Held&&row.Moving&&row.Installed.CurrentGeometry==before&&
                !c.SourcePending.ContainsKey(row.Id)&&!c.SourceAllocating.ContainsKey(row.Id)&&
                c.SourceGoals.TryGetValue(row.Id,out var goal)&&goal.Equals(corridor.Endpoint.Position)&&
                c.SourceReservations.TryGetValue(row.Id,out var endpoint)&&endpoint.Equals(goal)&&
                CurrentHeldBinding(row.Installed.Request.Request.HeldIdentity,row.Id)&&
                row.Installed.Request.Request.ProfileRevision==nextProfile.Revision&&
                SameNavigationBinding(row.Installed.State.Profile,nextProfile.ForUnit(row.Radius,row.TargetSpeed,row.TargetTurn));
        }

        private void PrepareFoundationMarch(PreparedRebind c,in RebindActor fact,NavGeometry before,NavGeometry basis,
            INavStorageReservation r,ref InstalledGeometryCertificateV2.RemainingGeometryDelta delta,ref IDisposable deltaScratch)
        {
            int count=fact.Version.Members.Count;
            if(count<2||!(r is NavigationRetentionBudget.Scope scope))return;
            var actors=new int[count];
            int marching=0;
            bool inactivePeers=false;
            for(int m=0;m<count;m++){
                var member=((NavigationAuthorityMember)fact.Version.Members[m]).Data;
                int index=-1;
                for(int a=0;a<c.Actors.Length;a++)if(c.Actors[a].Id==member.Entity){index=a;break;}
                if(index<0)return;
                var row=c.Actors[index];
                if(!ReferenceEquals(row.Group,fact.Group)||!ReferenceEquals(row.Version,fact.Version)||
                    row.Incarnation!=member.Incarnation||row.Mobility!=member.MobilityRevision)return;
                if(InstalledGeometryCertificateV2.IsStoppedFoundationPeer(member)){
                    if(row.Active||row.Detached||row.Held||row.Moving||row.Installed!=null||row.SourceOutcome!=NavigationOutcome.Stopped||
                        c.SourcePending.ContainsKey(row.Id)||c.SourceAllocating.ContainsKey(row.Id)||
                        c.SourceGoals.ContainsKey(row.Id)||c.SourceReservations.ContainsKey(row.Id))return;
                    continue;
                }
                // Arrivals contribute no remaining motion. Leave that actor on the normal
                // rebind path, including evacuation if its position is newly obstructed.
                if (InstalledGeometryCertificateV2.IsArrivedFoundationPeer(member) && !row.Active &&
                    !row.Detached && !row.Moving && !row.Held && row.SourceOutcome == NavigationOutcome.Arrived &&
                    !c.SourcePending.ContainsKey(row.Id) && !c.SourceAllocating.ContainsKey(row.Id) &&
                    basis.IsFree(row.Position, row.Radius))
                {
                    inactivePeers = true;
                    continue;
                }
                if (InstalledGeometryCertificateV2.IsPendingFoundationPeer(member) && !row.Held &&
                    (c.SourcePending.TryGetValue(row.Id, out var pendingRoute) ||
                     c.SourceAllocating.TryGetValue(row.Id, out pendingRoute)))
                {
                    // A forward retarget can leave the old motor running while
                    // this group waits for a new route. The rebind still retires
                    // that motor and reissues the pending request for the peer.
                    if (row.Moving && (row.Installed == null || row.InstalledGroup == fact.Version.Data.GroupId ||
                        row.Installed.Corridor.Corridor.Group != row.InstalledGroup ||
                        row.Installed.Request.Request.Request != row.InstalledRequest ||
                        row.InstalledOrder >= pendingRoute.Order)) return;
                    inactivePeers = true;
                    continue;
                }
                if(member.Phase!=GroupMemberPhase.March||member.FormationReleased||
                    !CanCarryGeometryExecution(c,row,before))return;
                actors[marching++]=index;
            }
            if(marching==0||marching==count)return;

            if(delta==null){
                long bytes=checked(NavStorageLayout.ObjectBytesBound(typeof(InstalledGeometryCertificateV2.RemainingGeometryDelta))+
                    NavigationCaptureDtoStorage.ArrayBytes<NavObstacle>(basis.Obstacles.Count));
                if(!NavStorageScratch.TryReserve(r,bytes,out deltaScratch))return;
                delta=new InstalledGeometryCertificateV2.RemainingGeometryDelta(before,basis,foundation:true);
            }
            if(!delta.Valid)return;
            var staged=new NavOwnedStorage[marching];
            try{
                using var localBirths=new NavStorageLocalBirths(scope.CapacityReservationOwned());
                for(int i=0;i<marching;i++){
                    var row=c.Actors[actors[i]];
                    NavRetainedArray<NavPoint> empty=null;
                    try{
                        var local=row.Local as NavRetainedArray<NavPoint> ??
                            (empty=NavRetainedArray<NavPoint>.Copy(Array.Empty<NavPoint>(),localBirths.TryReserve));
                        var member=InstalledGeometryMemberV2.Create(row.Installed.Request,row.Installed.Corridor,
                            row.Installed.Route,local,row.Position,localBirths);
                        member.RemainingIndex=row.RouteIndex;
                        member.RemainingLocalIndex=row.LocalIndex;
                        staged[i]=member;
                    }finally{empty?.Release();}
                }
                var members=NavRetainedArray<NavOwnedStorage>.Copy(staged,localBirths.TryReserve);
                try{
                    var certificate=InstalledGeometryCertificateV2.TryCreateFoundationMarch(fact.Version,before,basis,members,localBirths,delta,inactivePeers);
                    if(certificate==null)return;
                    try{
                        for(int i=0;i<marching;i++){
                            var execution=NavigationInstalledExecutionOwner.CarryOwned(c.Actors[actors[i]].Installed,certificate,localBirths);
                            staged[i].Release();
                            staged[i]=execution;
                        }
                        // Keep the marching cohort intact. A refused owner leaves all retries on the normal path.
                        for(int i=0;i<marching;i++){
                            ref var row=ref c.Actors[actors[i]];
                            row.NextInstalled=(NavigationInstalledExecutionOwner)staged[i];
                            staged[i]=null;
                            row.Preserve=true;
                        }
                    }finally{certificate.Release();}
                }finally{members.Release();}
            }catch(NavigationRetentionBudget.CapacityRefused){
                // Capacity refusal only drops the optional proof; normal rebind still uses its own admissions.
            }finally{foreach(var value in staged)value?.Release();}
        }

        private void CountGeometryCarry(PreparedRebind c)
        {
            for(int i=0;i<c.Actors.Length;i++)if(c.Actors[i].Preserve){var owner=c.Actors[i].Installed;c.CarryCorridorBytes=checked(c.CarryCorridorBytes+owner.Corridor.Corridor.EstimatedRetainedBytes+16L*owner.Route.Count);
                for(int kind=0;kind<2;kind++){var geometry=kind==0?owner.State.MovementGeometry:owner.State.BaseGeometry;bool seen=kind==1&&ReferenceEquals(geometry,owner.State.MovementGeometry);for(int n=0;n<i;n++)if(c.Actors[n].Preserve&&(ReferenceEquals(geometry,c.Actors[n].Installed.State.MovementGeometry)||ReferenceEquals(geometry,c.Actors[n].Installed.State.BaseGeometry)))seen=true;if(!seen)c.CarryGeometryBytes=checked(c.CarryGeometryBytes+GeometryRetention(geometry));}
            }
            for(int i=0;i<c.Retries.Length;i++)c.Retries[i].GeometryCarried=c.Actors[c.Retries[i].ActorIndex].Preserve;
            foreach(var row in c.Actors)if(!c.Removes(row.Id)&&row.Installed!=null)PerformanceProfile.Add(row.Preserve?ProfileWork.WreckCarriedRoutes:ProfileWork.WreckResetRoutes,1);
        }
        private void PrepareRemainingGeometryCarry(PreparedRebind c,NavGeometry before,NavGeometry basis,INavStorageReservation r,
            InstalledGeometryCertificateV2.RemainingGeometryDelta delta,bool buildingRemoval)
        {
            for(int i=0;i<c.Actors.Length;i++){
                ref var row=ref c.Actors[i];var d=row.Installed?.Corridor.Corridor;
                if(c.Removes(row.Id)||d==null||d.IsVerifiedPrefix||!InstalledGeometryCertificateV2.SupportsRemainingRoute(row.Version)||!row.Active||row.Detached||row.Held||!row.Moving||row.Installed.CurrentGeometry!=before||c.SourcePending.ContainsKey(row.Id)||c.SourceAllocating.ContainsKey(row.Id)||!c.SourceGoals.TryGetValue(row.Id,out var goal)||!goal.Equals(d.Endpoint.Position)||!c.SourceReservations.TryGetValue(row.Id,out var endpoint)||!endpoint.Equals(goal)||!CurrentHeldBinding(row.Installed.Request.Request.HeldIdentity,row.Id)||row.Installed.Request.Request.ProfileRevision!=((NavigationProfile)c.Core.Profile.Facade).Revision||!SameNavigationBinding(row.Installed.State.Profile,((NavigationProfile)c.Core.Profile.Facade).ForUnit(row.Radius,row.TargetSpeed,row.TargetTurn)))continue;
                NavRetainedArray<NavPoint> empty=null;InstalledGeometryMemberV2 member=null;NavRetainedArray<NavOwnedStorage> members=null;InstalledGeometryCertificateV2 certificate=null;
                try{
                    var local=row.Local as NavRetainedArray<NavPoint>;
                    if(local==null)local=empty=NavRetainedArray<NavPoint>.Copy(Array.Empty<NavPoint>(),r.TryReserve);
                    member=InstalledGeometryMemberV2.Create(row.Installed.Request,row.Installed.Corridor,row.Installed.Route,local,row.Position,r);
                    member.RemainingIndex=row.Actor.routeIndex;member.RemainingLocalIndex=row.Actor.localIndex;
                    members=NavRetainedArray<NavOwnedStorage>.Copy(new NavOwnedStorage[]{member},r.TryReserve);
                    certificate=buildingRemoval
                        ?InstalledGeometryCertificateV2.TryCreateAfterBuildingRemoval(row.Version,before,basis,members,r,delta)
                        :InstalledGeometryCertificateV2.TryCreate(row.Version,before,basis,members,r,wreckChanges:true,delta:delta);
                    if(certificate==null)continue;
                    row.NextInstalled=NavigationInstalledExecutionOwner.CarryOwned(row.Installed,certificate,r);row.Preserve=true;
                }finally{certificate?.Release();members?.Release();member?.Release();empty?.Release();}
            }
        }
    }
}
