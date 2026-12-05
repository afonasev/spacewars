using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        private int wreckRouteRevision=-1;
        private int wreckScanCursor,wreckScanRemaining,wreckActiveId,wreckActiveGeometry;
        private long wreckActiveOrder,wreckActiveSince,wreckScanSince;
        private long wreckServiceTick=-1;

        private bool WaitingForWreck(int id)=>units.TryGetValue(id,out var u)&&u.WreckWaiting&&u.CurrentOrder!=null&&u.LastOrder!=null&&u.CurrentOrder.CommandSequence==u.LastOrder.Sequence;
        private PlayableTacticalOrderSnapshot WreckWaitingOrder(Unit u)=>u.CurrentOrder;
        // Legacy scheduling fields occupy this checkpoint section. Ordinary matches no longer schedule wreck routes.
        private sealed class WreckConnectorFailure
        {
            internal readonly long Request,Mobility;
            internal readonly int GeometryRevision,ProfileRevision;
            internal readonly NavLocation Origin;
            internal readonly string HoldBinding;

            internal WreckConnectorFailure(long request,long mobility,int geometryRevision,int profileRevision,NavLocation origin,string holdBinding)
            {
                Request=request;Mobility=mobility;GeometryRevision=geometryRevision;ProfileRevision=profileRevision;
                Origin=origin;HoldBinding=holdBinding;
            }
        }

        private void WriteWreckScheduling(BinaryWriter w)
        {
            w.Write(0x57515331);w.Write(3);w.Write(wreckScanSince);w.Write(wreckRouteRevision);w.Write(wreckScanCursor);w.Write(wreckScanRemaining);w.Write(wreckActiveId);w.Write(wreckActiveGeometry);w.Write(wreckActiveOrder);w.Write(wreckActiveSince);w.Write(wreckServiceTick);
            WorldWire.Array(w,units.Values.ToArray(),u=>{
                w.Write(u.Id);w.Write(u.WreckObservedRevision);w.Write(u.WreckFailureGeometry);
                var rejected=u.WreckConnector;
                w.Write(rejected!=null);
                if(rejected==null)return;
                w.Write(rejected.Request);w.Write(rejected.Mobility);w.Write(rejected.GeometryRevision);w.Write(rejected.ProfileRevision);
                GroupOrderWire.WriteLocation(w,rejected.Origin);WorldWire.String(w,rejected.HoldBinding);
            });
        }
        private void ReadWreckScheduling(BinaryReader r)
        {
            if(r.ReadInt32()!=0x57515331)throw new ArgumentException("Invalid wreck scheduling tag.");
            int version=r.ReadInt32();
            if(version!=2&&version!=3)throw new ArgumentException("Invalid wreck scheduling version.");
            wreckScanSince=r.ReadInt64();wreckRouteRevision=r.ReadInt32();wreckScanCursor=r.ReadInt32();wreckScanRemaining=r.ReadInt32();wreckActiveId=r.ReadInt32();wreckActiveGeometry=r.ReadInt32();wreckActiveOrder=r.ReadInt64();wreckActiveSince=r.ReadInt64();wreckServiceTick=r.ReadInt64();
            if(wreckScanSince<0||wreckScanSince>Tick||wreckRouteRevision< -1||wreckRouteRevision>Geometry.Revision||wreckScanCursor<0||wreckScanCursor>units.SlotCount||wreckScanRemaining<0||wreckScanRemaining>units.SlotCount||wreckActiveId<0||wreckActiveGeometry<0||wreckActiveGeometry>Geometry.Revision||wreckActiveSince<0||wreckActiveSince>Tick||wreckServiceTick< -1||wreckServiceTick>Tick)throw new ArgumentException("Invalid wreck scheduling state.");
            var seen=new HashSet<int>();
            WorldWire.Array(r,()=>{
                int id=r.ReadInt32(),observed=r.ReadInt32(),failureGeometry=r.ReadInt32();
                if(!seen.Add(id)||!units.TryGetValue(id,out var unit)||observed< -1||observed>Geometry.Revision||
                    failureGeometry< -1||failureGeometry>Geometry.Revision)throw new ArgumentException("Invalid wreck scheduling member.");
                unit.WreckObservedRevision=observed;unit.WreckFailureGeometry=failureGeometry;
                if(version>=3&&WorldWire.Boolean(r)){
                    long request=r.ReadInt64(),mobility=r.ReadInt64();
                    int geometry=r.ReadInt32(),routingProfile=r.ReadInt32();
                    var origin=GroupOrderWire.ReadLocation(r);string hold=WorldWire.String(r);
                    if(request<=0||request>navigation.Admission.PublishedThroughRequestSequence||mobility<0||
                        geometry<0||geometry>Geometry.Revision||routingProfile<0||!origin.HasValue||hold==null)
                        throw new ArgumentException("Invalid wreck connector observation.");
                    unit.WreckConnector=new WreckConnectorFailure(request,mobility,geometry,routingProfile,origin.Value,hold);
                }
                return id;
            });
            if(seen.Count!=units.Count)throw new ArgumentException("Missing wreck scheduling members.");
        }
    }
}
