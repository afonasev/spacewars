using System;
using System.IO;
using System.Text;
using System.Linq;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    // Version 1 primitive wire: little-endian numbers, length-prefixed arrays/UTF8,
    // explicit optional records. No runtime reflection, object formatter or JsonUtility.
    internal static class WorldWire
    {
        // Technical corruption/allocation limits, not gameplay/profile tuning.
        internal const int MaxBytes=32*1024*1024, MaxItems=262144;
        private static readonly UTF8Encoding StrictUtf8=new UTF8Encoding(false,true);

        internal static bool Boolean(BinaryReader r){byte b=r.ReadByte();
            if(b>1)throw new ArgumentException("Invalid bool tag.");
            return b==1;
            }
        internal static double Number(BinaryReader r){double d=r.ReadDouble();
            if(double.IsNaN(d)||double.IsInfinity(d))throw new ArgumentException("Non-finite wire number.");
            return d;
            }
        internal static void Number(BinaryWriter w,double d){if(double.IsNaN(d)||double.IsInfinity(d))throw new ArgumentException("Non-finite authority number.");
            w.Write(d);
            }
        internal static T EnumValue<T>(BinaryReader r) where T:struct {int n=r.ReadInt32();
            if(!Enum.IsDefined(typeof(T),n))throw new ArgumentException("Unknown wire enum.");
            return (T)Enum.ToObject(typeof(T),n);
            }
        internal static string String(BinaryReader r){int n=r.ReadInt32();
            if(n==-1)return null;
            if(n<0||n>MaxBytes||n>r.BaseStream.Length-r.BaseStream.Position)throw new ArgumentException("Invalid string length.");
            var transaction=(r as NavigationAdmittedReader)?.Transaction;
            // Private review buffers can be decoded in place. Admitted navigation
            // reads retain their transaction and scratch-allocation accounting.
            if(transaction==null&&r.BaseStream is MemoryStream stream&&stream.TryGetBuffer(out var buffer)){
                int offset=checked(buffer.Offset+(int)stream.Position);
                stream.Position+=n;return StrictUtf8.GetString(buffer.Array,offset,n);
            }
            var bytes=PrivateBytes(r,n);
            return transaction==null?StrictUtf8.GetString(bytes):transaction.String(n,()=>StrictUtf8.GetString(bytes));
            }
        internal static void String(BinaryWriter w,string s){if(s==null){w.Write(-1);
            return;
            }
            int length=Encoding.UTF8.GetByteCount(s);
            if(length>MaxBytes)throw new ArgumentException("String too large.");
            var reservation=(w.BaseStream as NavigationCaptureStream)?.Reservation;
            using(reservation==null?null:NavStorageScratch.Reserve(reservation,checked(64L+length))){
                var bytes=Encoding.UTF8.GetBytes(s);w.Write(bytes.Length);w.Write(bytes);
            }
            }
        internal static T[] Array<T>(BinaryReader r,Func<T> read){int n=r.ReadInt32();
            if(n<0||n>MaxItems||n>r.BaseStream.Length-r.BaseStream.Position)throw new ArgumentException("Invalid array length.");
            var transaction=(r as NavigationAdmittedReader)?.Transaction;
            var result=transaction==null?new T[n]:transaction.Array(n,()=>new T[n]);
            for(int i=0;
            i<n;
            i++){
                result[i]=read();
            }
            return result;
            }
        internal static void Array<T>(BinaryWriter w,T[] values,Action<T> write){if(values==null||values.Length>MaxItems)throw new ArgumentException("Invalid array.");
            w.Write(values.Length);
            foreach(var v in values)write(v);
            }
        // Same length-prefixed byte sequence as Array<byte>, without a delegate per byte.
        internal static void ByteArray(BinaryWriter w,byte[] values)
        {
            if(values==null||values.Length>MaxItems)throw new ArgumentException("Invalid array.");
            w.Write(values.Length);w.Write(values);
        }
        internal static byte[] ByteArray(BinaryReader r)
        {
            int n=r.ReadInt32();
            if(n<0||n>MaxItems||n>r.BaseStream.Length-r.BaseStream.Position)throw new ArgumentException("Invalid array length.");
            return PrivateBytes(r,n);
        }
        internal static byte[] PrivateBytes(BinaryReader reader,int length)
        {
            var transaction=(reader as NavigationAdmittedReader)?.Transaction;
            return transaction==null?reader.ReadBytes(length):transaction.Array(length,()=>reader.ReadBytes(length));
        }
        internal static T Record<T>(BinaryReader reader,Func<T> create) where T:class
        {var transaction=(reader as NavigationAdmittedReader)?.Transaction;return transaction==null?create():transaction.Record(create);}
        internal static byte[] Pack(Action<BinaryWriter> write){using(var m=new MemoryStream()){using(var w=new BinaryWriter(m,Encoding.UTF8,true))write(w);
            if(m.Length>MaxBytes)throw new ArgumentException("World exceeds byte limit.");
            return m.ToArray();
            }}
        // Ownership of this private buffer transfers to one detached review input.
        // No pooling or public mutable array crosses the review boundary.
        internal static ArraySegment<byte> PackReviewBuffer(Action<BinaryWriter> write)
        {
            using(var stream=new MemoryStream()){
                using(var writer=new BinaryWriter(stream,Encoding.UTF8,true))write(writer);
                if(stream.Length>MaxBytes)throw new ArgumentException("World exceeds byte limit.");
                if(!stream.TryGetBuffer(out var buffer))throw new InvalidOperationException("Private review buffer is unavailable.");
                return buffer;
            }
        }
        internal static NavigationCaptureBytes PackOwned(Action<BinaryWriter> write,NavigationRetentionBudget budget)
        {
            if(budget==null||!budget.TryOpenScope(NavigationPreparationKind.Capture,0,0,out var scope))throw new InvalidOperationException("Outer capture admission refused.");
            using(scope){
                NavigationCaptureBytes output=null;
                try{output=NavigationCaptureBytes.Write(scope.OwnedReservation(),write);scope.Attach(output);scope.Commit(output,_=>{});return output;}
                catch{output?.Dispose();throw;}
            }
        }
        internal static T Unpack<T>(byte[] bytes,Func<BinaryReader,T> read){if(bytes==null||bytes.Length>MaxBytes)throw new ArgumentException("Invalid world bytes.");
            return UnpackPrivate((byte[])bytes.Clone(),0,bytes.Length,read);
        }
        // The caller has already isolated this input from the public byte array.
        // Keep one private backing store across envelope and section decoding.
        internal static T UnpackPrivate<T>(byte[] privateBytes,int offset,int length,Func<BinaryReader,T> read,NavigationDecodeTransaction transaction=null)
        {
            if(privateBytes==null||offset<0||length<0||length>MaxBytes||offset>privateBytes.Length-length)
                throw new ArgumentException("Invalid private world bytes.");
            try{using(var m=new MemoryStream(privateBytes,offset,length,false))using(var r=transaction==null?new BinaryReader(m,Encoding.UTF8):new NavigationAdmittedReader(m,transaction)){T result=read(r);
            if(m.Position!=m.Length)throw new ArgumentException("Trailing world data.");
            return result;
            }}catch(EndOfStreamException e){throw new ArgumentException("Truncated world bytes.",e);
            }}
        internal static void Write(BinaryWriter w,NavPoint p){Number(w,p.X);
            Number(w,p.Z);
            }
        internal static NavPoint ReadPoint(BinaryReader r)=>new NavPoint(Number(r),Number(r));

        internal static void Write(BinaryWriter w,BallisticPoint p){Number(w,p.X);
            Number(w,p.Y);
            Number(w,p.Z);
            }
        internal static BallisticPoint ReadBallisticPoint(BinaryReader r)=>new BallisticPoint(Number(r),Number(r),Number(r));

        internal static void Write(BinaryWriter w,NavObstacle o){w.Write(o.CircleRadius>0&&o.PhysicalLayer>=0?3:o.CircleRadius>0?1:o.Polygon!=null?2:0);if(o.PhysicalLayer>=0)w.Write(o.PhysicalLayer);
            Number(w,o.MinX);
            Number(w,o.MinZ);
            Number(w,o.MaxX);
            Number(w,o.MaxZ);
            Number(w,o.CircleRadius);
            Number(w,o.Bottom);
            w.Write(double.IsNaN(o.Top));
            if(!double.IsNaN(o.Top))Number(w,o.Top);
            if(o.Polygon!=null){var vertices=o.Polygon.Vertices;w.Write(vertices.Count);for(int i=0;i<vertices.Count;i++)Write(w,vertices[i]);}
            }
        private static void WriteObstacleView(BinaryWriter w,System.Collections.Generic.IReadOnlyList<NavObstacle> values)
        {w.Write(values.Count);for(int i=0;i<values.Count;i++)Write(w,values[i]);}
        internal static NavObstacle ReadObstacle(BinaryReader r){int kind=r.ReadInt32();int layer=kind==3?r.ReadInt32():-1;if(layer< -1)throw new ArgumentException("Invalid obstacle layer.");
            double minX=Number(r),minZ=Number(r),maxX=Number(r),maxZ=Number(r),radius=Number(r),bottom=Number(r),top=Boolean(r)?double.NaN:Number(r);
            if(minX>maxX||minZ>maxZ)throw new ArgumentException("Invalid obstacle.");
            if(kind==0){if(radius!=0||bottom!=0||!double.IsNaN(top))throw new ArgumentException("Invalid box tags.");
            return new NavObstacle(minX,minZ,maxX,maxZ);
            }if(kind==1||kind==3){if(bottom!=0||!double.IsNaN(top))throw new ArgumentException("Invalid circle tags.");
            return NavObstacle.RestoreCircle(minX,minZ,maxX,maxZ,radius,layer);
            }if(kind!=2||radius!=0)throw new ArgumentException("Invalid obstacle tag.");
            var points=Array(r,()=>ReadPoint(r));
            var transaction=(r as NavigationAdmittedReader)?.Transaction;
            var polygon=transaction==null?new NavPolygon(points):transaction.Polygon(points);
            if(polygon.MinX!=minX||polygon.MinZ!=minZ||polygon.MaxX!=maxX||polygon.MaxZ!=maxZ)throw new ArgumentException("Polygon bounds mismatch.");
            return new NavObstacle(polygon,bottom,top);
            }
        internal static void Write(BinaryWriter w,BallisticFlight f){w.Write(f!=null);
            if(f==null)return;
            Write(w,f.Start);
            Write(w,f.End);
            Number(w,f.ArcHeight);
            Number(w,f.Duration);
            }
        internal static BallisticFlight ReadFlight(BinaryReader r)=>Boolean(r)?Record(r,()=>BallisticFlight.Restore(ReadBallisticPoint(r),ReadBallisticPoint(r),Number(r),Number(r))):null;

        internal static void Write(BinaryWriter w,NavigationGeometryState v) {w.Write(v!=null);
            if(v==null)return;
            Number(w,v.HalfExtent);
            w.Write(v.Revision);
            Array(w,v.Obstacles,x=>{WorldWire.Write(w,x);
            });
            }
        internal static NavigationGeometryState ReadNavigationGeometryState(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new NavigationGeometryState{HalfExtent=Number(r),Revision=r.ReadInt32(),Obstacles=Array(r,()=>ReadObstacle(r))});
            }
        internal static void Write(BinaryWriter w,NavigationRequestState v)=>WriteNavigationRequest(w,v,false);
        private static void WriteNavigationRequest(BinaryWriter w,NavigationRequestState v,bool indexedGeometry) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Session);
            w.Write(v.Request);
            w.Write(v.Order);
            w.Write(v.Entity);
            WorldWire.Write(w,v.Start);
            WorldWire.Write(w,v.Goal);
            String(w,v.ProfileId);
            w.Write(v.ProfileRevision);
            Array(w,v.ProfileValues,x=>{Number(w,x);
            });
            WorldWire.Write(w,indexedGeometry?null:v.Geometry);
            WorldWire.Write(w,indexedGeometry?null:v.BaseGeometry);
            String(w,v.HeldIdentity);
            w.Write(v.UsesCurrentGeometry);
            w.Write(v.UsesCurrentBaseGeometry);
            w.Write(v.GeometryIndex);
            w.Write(v.BaseGeometryIndex);
            }
        internal static NavigationRequestState ReadNavigationRequestState(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new NavigationRequestState{Session=r.ReadInt64(),Request=r.ReadInt64(),Order=r.ReadInt64(),Entity=r.ReadInt32(),Start=ReadPoint(r),Goal=ReadPoint(r),ProfileId=String(r),ProfileRevision=r.ReadInt32(),ProfileValues=Array(r,()=>Number(r)),Geometry=ReadNavigationGeometryState(r),BaseGeometry=ReadNavigationGeometryState(r),HeldIdentity=String(r),UsesCurrentGeometry=Boolean(r),UsesCurrentBaseGeometry=Boolean(r),GeometryIndex=r.ReadInt32(),BaseGeometryIndex=r.ReadInt32()});
            }
        internal static void Write(BinaryWriter w,NavigationAnswerState v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.RequestIndex);
            Array(w,v.Route,x=>{WorldWire.Write(w,x);
            });
            }
        internal static NavigationAnswerState ReadNavigationAnswerState(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new NavigationAnswerState{RequestIndex=r.ReadInt32(),Route=Array(r,()=>ReadPoint(r))});
            }
        internal static void Write(BinaryWriter w,NavigationEntityPointState v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Entity);
            WorldWire.Write(w,v.Point);
            }
        internal static NavigationEntityPointState ReadNavigationEntityPointState(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new NavigationEntityPointState{Entity=r.ReadInt32(),Point=ReadPoint(r)});
            }
        internal static void Write(BinaryWriter w,NavigationEntityOrderState v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Entity);
            w.Write(v.Order);
            }
        internal static NavigationEntityOrderState ReadNavigationEntityOrderState(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new NavigationEntityOrderState{Entity=r.ReadInt32(),Order=r.ReadInt64()});
            }
        internal static void Write(BinaryWriter w,NavigationMovementIdentityState v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Entity);
            String(w,v.Identity);
            }
        internal static NavigationMovementIdentityState ReadNavigationMovementIdentityState(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new NavigationMovementIdentityState{Entity=r.ReadInt32(),Identity=String(r)});
            }
        internal static void Write(BinaryWriter w,NavigationSessionState v)=>WriteNavigationSession(w,v,false);
        // GRP15 uses the existing null slots and catalog indices. Only the owned
        // world writer can prove both roles against the exact BODY owners.
        internal static void WriteOwnedWorldNavigation(BinaryWriter w,NavigationSessionState state)
        {
            bool indexedGeometry=state.RecastCoordinationVersion==2&&state.CaptureAuthority?.HasCatalog==true;
            if(indexedGeometry)ValidateOwnedRequestGeometry(state);
            WriteNavigationSession(w,state,indexedGeometry);
        }
        private static void ValidateOwnedRequestGeometry(NavigationSessionState state)
        {
            var authority=state.CaptureAuthority;
            if(authority.RequestCatalog.Count!=state.Requests.Length||authority.GeometryCatalog.Count!=state.GeometryTable.Length)
                throw new ArgumentException("Indexed request geometry catalog size mismatch.");
            for(int i=0;i<state.Requests.Length;i++){
                var row=state.Requests[i];
                ValidateRequestGeometryIndices(state,row);
                if(!(authority.RequestCatalog[i] is NavigationHostRequest request)||
                    !ReferenceEquals(authority.GeometryCatalog[row.GeometryIndex],request.Request.Geometry.StorageRoot)||
                    !ReferenceEquals(authority.GeometryCatalog[row.BaseGeometryIndex],request.Request.BaseGeometry.StorageRoot))
                    throw new ArgumentException("Indexed request geometry owner mismatch.");
            }
        }
        private static void ValidateRequestGeometryIndices(NavigationSessionState state,NavigationRequestState row)
        {
            if(row==null||(uint)row.GeometryIndex>=(uint)state.GeometryTable.Length||
                (uint)row.BaseGeometryIndex>=(uint)state.GeometryTable.Length||
                state.GeometryTable[row.GeometryIndex]?.Obstacles==null||state.GeometryTable[row.BaseGeometryIndex]?.Obstacles==null||
                row.UsesCurrentGeometry!=(row.GeometryIndex==state.NavigationGeometryIndex)||
                row.UsesCurrentBaseGeometry!=(row.BaseGeometryIndex==state.NavigationGeometryIndex))
                throw new ArgumentException("Invalid indexed request geometry.");
        }
        private static void BindIndexedRequestGeometry(NavigationSessionState state)
        {
            if((uint)state.NavigationGeometryIndex>=(uint)state.GeometryTable.Length)
                throw new ArgumentException("Invalid indexed navigation geometry.");
            foreach(var row in state.Requests){
                ValidateRequestGeometryIndices(state,row);
                if(row.Geometry!=null||row.BaseGeometry!=null)
                    throw new ArgumentException("Indexed request geometry must omit both inline values.");
                // These are parsed DTO references. Physical owner identity is
                // still established by BODY role and StorageRoot validation.
                row.Geometry=state.GeometryTable[row.GeometryIndex];
                row.BaseGeometry=state.GeometryTable[row.BaseGeometryIndex];
            }
        }
        private static void WriteNavigationSession(BinaryWriter w,NavigationSessionState v,bool indexedGeometry) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Generation);
            w.Write(v.RequestSequence);
            WorldWire.Write(w,v.Geometry);
            WorldWire.Write(w,v.NavigationGeometry);
            Array(w,v.GeometryTable,x=>{WorldWire.Write(w,x);
            });
            w.Write(v.NavigationGeometryIndex);
            WorldWire.Write(w,v.Crowd);
            Array(w,v.Requests,x=>WriteNavigationRequest(w,x,indexedGeometry));
            Array(w,v.Orders,x=>{WorldWire.Write(w,x);
            });
            Array(w,v.Reservations,x=>{WorldWire.Write(w,x);
            });
            Array(w,v.RetainedGoals,x=>{WorldWire.Write(w,x);
            });
            Array(w,v.PendingRequestIndices,x=>{w.Write(x);
            });
            Array(w,v.RequestMailboxIndices,x=>{w.Write(x);
            });
            Array(w,v.ProbeRequestIndices,x=>{w.Write(x);
            });
            Array(w,v.MovementIdentities,x=>{WorldWire.Write(w,x);
            });
            Array(w,v.ProbeAnswers,x=>{WorldWire.Write(w,x);
            });
            Array(w,v.AnswerMailbox,x=>{WorldWire.Write(w,x);
            });
            w.Write(v.RejectedResults);
            w.Write(v.AppliedResults);
            w.Write(v.UnreachableResults);
            Array(w,v.CollectionLayouts,x=>Array(w,x,i=>w.Write(i)));
            Array(w,v.BarrierAnswers??System.Array.Empty<NavigationAnswerState>(),x=>WorldWire.Write(w,x));
            GroupOrderWire.WriteExtension(w,v,indexedGeometry);
            }
        internal static NavigationSessionState ReadNavigationSessionState(BinaryReader r)=>ReadNavigationSessionState(r,NavigationV8Format.Unspecified);
        internal static NavigationSessionState ReadNavigationSessionState(BinaryReader r,NavigationV8Format legacyFormat) {if(!Boolean(r))return null;
            var state=Record(r,()=>new NavigationSessionState{Generation=r.ReadInt64(),RequestSequence=r.ReadInt64(),Geometry=ReadNavigationGeometryState(r),NavigationGeometry=ReadNavigationGeometryState(r),GeometryTable=Array(r,()=>ReadNavigationGeometryState(r)),NavigationGeometryIndex=r.ReadInt32(),Crowd=ReadNavCrowdSaveState(r),Requests=Array(r,()=>ReadNavigationRequestState(r)),Orders=Array(r,()=>ReadNavigationEntityOrderState(r)),Reservations=Array(r,()=>ReadNavigationEntityPointState(r)),RetainedGoals=Array(r,()=>ReadNavigationEntityPointState(r)),PendingRequestIndices=Array(r,()=>r.ReadInt32()),RequestMailboxIndices=Array(r,()=>r.ReadInt32()),ProbeRequestIndices=Array(r,()=>r.ReadInt32()),MovementIdentities=Array(r,()=>ReadNavigationMovementIdentityState(r)),ProbeAnswers=Array(r,()=>ReadNavigationAnswerState(r)),AnswerMailbox=Array(r,()=>ReadNavigationAnswerState(r)),RejectedResults=r.ReadInt32(),AppliedResults=r.ReadInt32(),UnreachableResults=r.ReadInt32(),CollectionLayouts=Array(r,()=>Array(r,()=>r.ReadInt32())),BarrierAnswers=r.BaseStream.Position<r.BaseStream.Length?Array(r,()=>ReadNavigationAnswerState(r)):System.Array.Empty<NavigationAnswerState>()});
            GroupOrderWire.ReadExtension(r,state,legacyFormat);
            if(state.HasIndexedRequestGeometry)BindIndexedRequestGeometry(state);
            return state;
            }
        internal static void Write(BinaryWriter w,NavCrowdSaveState v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.NextIncarnation);
            Number(w,v.HalfExtent);
            Number(w,v.MaximumRadius);
            w.Write(v.GeometryRevision);
            w.Write(v.ProfileRevision);
            w.Write(v.RepairCount);
            w.Write(v.RepairFailed);
            w.Write(v.MaxNoProgressTicks);
            String(w,v.ProfileId);
            Array(w,v.Obstacles,x=>{WorldWire.Write(w,x);
            });
            Array(w,v.ProfileValues,x=>{Number(w,x);
            });
            Array(w,v.Units,x=>{WorldWire.Write(w,x);
            });
            }
        internal static NavCrowdSaveState ReadNavCrowdSaveState(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new NavCrowdSaveState{NextIncarnation=r.ReadInt64(),HalfExtent=Number(r),MaximumRadius=Number(r),GeometryRevision=r.ReadInt32(),ProfileRevision=r.ReadInt32(),RepairCount=r.ReadInt32(),RepairFailed=r.ReadInt32(),MaxNoProgressTicks=r.ReadInt32(),ProfileId=String(r),Obstacles=Array(r,()=>ReadObstacle(r)),ProfileValues=Array(r,()=>Number(r)),Units=Array(r,()=>ReadNavUnitSaveState(r))});
            }
        internal static void Write(BinaryWriter w,NavUnitSaveState v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Incarnation);
            w.Write(v.MobilityRevision);
            w.Write(v.Team);
            w.Write(v.CanYield);Number(w,v.ReverseDistance);Number(w,v.ReverseSpeedRatio);Number(w,v.ReverseConeRadians);
            w.Write(v.Id);
            w.Write(v.RouteIndex);
            w.Write(v.LocalIndex);
            w.Write(v.NoProgressTicks);
            WorldWire.Write(w,v.Position);
            WorldWire.Write(w,v.Goal);
            Number(w,v.Radius);
            Number(w,v.Speed);
            Number(w,v.TurnSpeed);
            Number(w,v.Heading);
            Number(w,v.BlockedSeconds);
            w.Write(v.Moving);
            w.Write(v.Held);
            w.Write((int)v.Outcome);
            Array(w,v.Route,x=>{WorldWire.Write(w,x);
            });
            Array(w,v.LocalRoute,x=>{WorldWire.Write(w,x);
            });
            }
        internal static NavUnitSaveState ReadNavUnitSaveState(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new NavUnitSaveState{Incarnation=r.ReadInt64(),MobilityRevision=r.ReadInt64(),Team=r.ReadInt32(),CanYield=Boolean(r),ReverseDistance=Number(r),ReverseSpeedRatio=Number(r),ReverseConeRadians=Number(r),Id=r.ReadInt32(),RouteIndex=r.ReadInt32(),LocalIndex=r.ReadInt32(),NoProgressTicks=r.ReadInt32(),Position=ReadPoint(r),Goal=ReadPoint(r),Radius=Number(r),Speed=Number(r),TurnSpeed=Number(r),Heading=Number(r),BlockedSeconds=Number(r),Moving=Boolean(r),Held=Boolean(r),Outcome=EnumValue<NavigationOutcome>(r),Route=Array(r,()=>ReadPoint(r)),LocalRoute=Array(r,()=>ReadPoint(r))});
            }
        internal static void Write(BinaryWriter w,PlayableVisionState v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Version);
            w.Write(v.Team);
            w.Write(v.RasterResolution);
            w.Write(v.Revision);
            w.Write(v.CoverageUpdates);
            Number(w,v.HalfWidth);
            Number(w,v.HalfDepth);
            Number(w,v.CellSize);
            Number(w,v.Feather);
            Array(w,v.Sources,x=>{WorldWire.Write(w,x);
            });
            Array(w,v.DiscoveredCells,x=>{w.Write(x);
            });
            ByteArray(w,v.Coverage);
            Array(w,v.KnownBuildings,x=>{WorldWire.Write(w,x);
            });
            Array(w,v.KnownRelays,x=>{w.Write(x.SiteId);w.Write(x.Owner.HasValue);if(x.Owner.HasValue)w.Write((int)x.Owner.Value);});
            }
        internal static PlayableVisionState ReadPlayableVisionState(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new PlayableVisionState{Version=r.ReadInt32(),Team=r.ReadInt32(),RasterResolution=r.ReadInt32(),Revision=r.ReadInt64(),CoverageUpdates=r.ReadInt64(),HalfWidth=Number(r),HalfDepth=Number(r),CellSize=Number(r),Feather=Number(r),Sources=Array(r,()=>ReadVisionSourceState(r)),DiscoveredCells=Array(r,()=>r.ReadInt64()),Coverage=ByteArray(r),KnownBuildings=Array(r,()=>ReadKnownBuildingState(r)),KnownRelays=Array(r,()=>new KnownRelayState{SiteId=r.ReadInt32(),Owner=Boolean(r)?(PlayableOwner?)EnumValue<PlayableOwner>(r):null})});
            }
        internal static void Write(BinaryWriter w,VisionSourceState v) {w.Write(v!=null);
            if(v==null)return;
            Number(w,v.X);
            Number(w,v.Z);
            Number(w,v.Radius);
            }
        internal static VisionSourceState ReadVisionSourceState(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new VisionSourceState{X=Number(r),Z=Number(r),Radius=Number(r)});
            }
        internal static void Write(BinaryWriter w,KnownBuildingState v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Id);
            w.Write(v.Team);
            w.Write((int)v.Owner);
            w.Write((int)v.Kind);
            Number(w,v.X);
            Number(w,v.Z);
            Number(w,v.Heading);
            w.Write(v.RefineryUpgraded);w.Write(v.ScientificCenterUpgraded);w.Write(v.ProducerUpgraded);
            }
        internal static KnownBuildingState ReadKnownBuildingState(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new KnownBuildingState{Id=r.ReadInt32(),Team=r.ReadInt32(),Owner=EnumValue<PlayableOwner>(r),Kind=EnumValue<PlayableBuildingKind>(r),X=Number(r),Z=Number(r),Heading=Number(r),RefineryUpgraded=Boolean(r),ScientificCenterUpgraded=Boolean(r),ProducerUpgraded=Boolean(r)});
            }
        internal static void Write(BinaryWriter w,PlayableRallyIntentState v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Generation);
            w.Write(v.Sequence);
            w.Write(v.SurfaceId==null?v.Building:~v.Building);
            w.Write((int)v.Owner);
            Number(w,v.TargetX);
            Number(w,v.TargetZ);if(v.SurfaceId!=null)String(w,v.SurfaceId);
            }
        internal static PlayableRallyIntentState ReadPlayableRallyIntentState(BinaryReader r) {if(!Boolean(r))return null;
            var intent=Record(r,()=>new PlayableRallyIntentState{Generation=r.ReadInt64(),Sequence=r.ReadInt64(),Building=r.ReadInt32(),Owner=EnumValue<PlayableOwner>(r),TargetX=Number(r),TargetZ=Number(r)});
            if(intent.Building<0){intent.Building=~intent.Building;intent.SurfaceId=String(r);}
            return intent;
            }
        internal static void Write(BinaryWriter w,PlayableTacticalOrderSnapshot v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.UnitId);
            w.Write((int)v.Owner);
            w.Write(v.Generation);
            w.Write(v.CommandSequence);
            w.Write(v.IssuedTick);
            w.Write((int)v.Kind);
            WorldWire.Write(w,v.Destination);
            w.Write(v.TargetId);
            }
        internal static PlayableTacticalOrderSnapshot ReadPlayableTacticalOrderSnapshot(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new PlayableTacticalOrderSnapshot(r.ReadInt32(),EnumValue<PlayableOwner>(r),r.ReadInt64(),r.ReadInt64(),r.ReadInt64(),EnumValue<PlayableTacticalOrderKind>(r),ReadPoint(r),r.ReadInt32()));
            }
        internal static void Write(BinaryWriter w,PlayableCenterDamageSnapshot v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.CenterId);
            w.Write((int)v.Owner);
            w.Write(v.AttackerId);
            w.Write(v.Generation);
            w.Write(v.Tick);
            w.Write(v.Damage);
            }
        internal static PlayableCenterDamageSnapshot ReadPlayableCenterDamageSnapshot(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new PlayableCenterDamageSnapshot(r.ReadInt32(),EnumValue<PlayableOwner>(r),r.ReadInt32(),r.ReadInt64(),r.ReadInt64(),r.ReadInt32()));
            }
        internal static void Write(BinaryWriter w,PlayableImpactSnapshot v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Id);
            w.Write((int)v.Owner);
            WorldWire.Write(w,v.Point);
            Number(w,v.Radius);
            w.Write(v.Tick);
            w.Write(v.VisibleMask);
            }
        internal static PlayableImpactSnapshot ReadPlayableImpactSnapshot(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new PlayableImpactSnapshot(r.ReadInt32(),EnumValue<PlayableOwner>(r),ReadBallisticPoint(r),Number(r),r.ReadInt64(),r.ReadInt32()));
            }
        internal static void Write(BinaryWriter w,PlayableCommandReceipt v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Sequence);
            w.Write(v.AppliedTick);
            w.Write((int)v.Status);
            String(w,v.Message);
            Number(w,v.LatencyMilliseconds);String(w,v.OwnerId);
            }
        internal static PlayableCommandReceipt ReadPlayableCommandReceipt(BinaryReader r) {if(!Boolean(r))return null;
            return Record(r,()=>new PlayableCommandReceipt(r.ReadInt64(),r.ReadInt64(),EnumValue<PlayableCommandStatus>(r),String(r),Number(r),String(r)));
            }
        internal static void Write(BinaryWriter w,BallisticContact v) {Number(w,v.Progress);
            WorldWire.Write(w,v.Point);
            w.Write(v.BuildingId);
            }
        internal static BallisticContact ReadBallisticContact(BinaryReader r) {return new BallisticContact(Number(r),ReadBallisticPoint(r),r.ReadInt32());
            }
        internal static byte[] Binding(PlayableProfile p,bool legacyQueue=false)=>BindingCore(p,legacyQueue,false);
        internal static byte[] BindingLegacyMarch(PlayableProfile p)=>BindingCore(p,false,true);
        private static byte[] BindingCore(PlayableProfile p,bool legacyQueue,bool legacyMarch)=>Pack(w=>WriteBinding(w,p,legacyQueue,legacyMarch));
        internal static NavigationCaptureBytes BindingOwned(PlayableProfile p,NavigationRetentionBudget budget)=>PackOwned(w=>WriteBinding(w,p,false,false),budget);
        // Air preparation uses its existing paid scope, without a nested
        // capture admission that can race a background host resolution.
        internal static NavigationCaptureBytes AirMotionBindingOwned(PlayableProfile p,INavStorageReservation reservation)
            =>NavigationCaptureBytes.Write(reservation,w=>WriteBinding(w,p,false,false));
        private static void WriteBinding(BinaryWriter w,PlayableProfile p,bool legacyQueue,bool legacyMarch)
        {
            var profileData=p.CopyData();
            w.Write(legacyQueue?9:PlayableCommand.CurrentSchemaVersion);String(w,p.DisplayName);String(w,BuildingCombatGeometry.Version);Number(w,p.DefaultCombatPursuitSeconds);Number(w,p.RepairTowerHealthPerSecond);
            foreach(var f in PlayableProfileMetadata.Fields.Where(f=>f.Path.StartsWith("turret.",StringComparison.Ordinal)||f.Path.StartsWith("gauss.",StringComparison.Ordinal)))Number(w,f.Read(profileData));
            foreach(var f in PlayableProfileMetadata.WreckFields)Number(w,f.Read(profileData));
            Number(w,p.WeaponSystemsLevel3Cost);
            Number(w,p.WeaponSystemsLevel3Seconds);
            Number(w,p.WeaponSystemsLevel3BonusPercent);
            Number(w,p.DefensiveSystemsLevel3Cost);
            Number(w,p.DefensiveSystemsLevel3Seconds);
            Number(w,p.DefensiveSystemsLevel3BonusPercent);
            Number(w,p.ProducerUpgradeCost(PlayableBuildingKind.Factory));Number(w,p.ProducerUpgradeSeconds(PlayableBuildingKind.Factory));
            Number(w,p.ProducerUpgradeCost(PlayableBuildingKind.Hangar));Number(w,p.ProducerUpgradeSeconds(PlayableBuildingKind.Hangar));Number(w,p.UpgradedProducerSpeedMultiplier);
            Number(w,p.ScientificCenterUpgradeCost);
            Number(w,p.ScientificCenterUpgradeSeconds);
            Number(w,p.ReinforcedConcreteCost);
            Number(w,p.ReinforcedConcreteSeconds);
            Number(w,p.ReinforcedConcreteBonusPercent);
            Number(w,p.ReinforcedConcreteLevel2Cost);
            Number(w,p.ReinforcedConcreteLevel2Seconds);
            Number(w,p.ReinforcedConcreteLevel2BonusPercent);
            Number(w,p.WeaponSystemsLevel1Cost);
            Number(w,p.WeaponSystemsLevel1Seconds);
            Number(w,p.WeaponSystemsLevel1BonusPercent);
            Number(w,p.WeaponSystemsLevel2Cost);
            Number(w,p.WeaponSystemsLevel2Seconds);
            Number(w,p.WeaponSystemsLevel2BonusPercent);
            Number(w,p.DefensiveSystemsLevel1Cost);
            Number(w,p.DefensiveSystemsLevel1Seconds);
            Number(w,p.DefensiveSystemsLevel1BonusPercent);
            Number(w,p.DefensiveSystemsLevel2Cost);
            Number(w,p.DefensiveSystemsLevel2Seconds);
            Number(w,p.DefensiveSystemsLevel2BonusPercent);
            Number(w,p.ArmySystemsMinimumUnits);
            Number(w,p.ArmySystemsAiDelaySeconds(Spacewars.Simulation.Ai.AiDifficulty.Recruit));
            Number(w,p.ArmySystemsAiDelaySeconds(Spacewars.Simulation.Ai.AiDifficulty.Recruit,2));
            Number(w,p.ArmySystemsAiUtilityScale(Spacewars.Simulation.Ai.AiDifficulty.Recruit));
            Number(w,p.ArmySystemsAiDelaySeconds(Spacewars.Simulation.Ai.AiDifficulty.Fighter));
            Number(w,p.ArmySystemsAiDelaySeconds(Spacewars.Simulation.Ai.AiDifficulty.Fighter,2));
            Number(w,p.ArmySystemsAiUtilityScale(Spacewars.Simulation.Ai.AiDifficulty.Fighter));
            Number(w,p.ArmySystemsAiDelaySeconds(Spacewars.Simulation.Ai.AiDifficulty.Veteran));
            Number(w,p.ArmySystemsAiDelaySeconds(Spacewars.Simulation.Ai.AiDifficulty.Veteran,2));
            Number(w,p.ArmySystemsAiUtilityScale(Spacewars.Simulation.Ai.AiDifficulty.Veteran));
            Number(w,p.ArmySystemsAiCatchupSeconds(Spacewars.Simulation.Ai.AiDifficulty.Fighter));
            Number(w,p.ArmySystemsAiCatchupSeconds(Spacewars.Simulation.Ai.AiDifficulty.Veteran));
            w.Write(legacyQueue?14:PlayableAiObservation.CurrentSchemaVersion);
            Number(w,p.MinimapCompactSize);
            Number(w,p.MinimapTacticalSize);
            Number(w,p.MinimapTerrainSaturation);
            Number(w,p.MinimapTerrainBrightness);
            Number(w,p.MinimapTerrainTierContrast);
            Number(w,p.MinimapMarkerSize);
            Number(w,p.MinimapMarkerStroke);
            Number(w,p.MinimapTerrainStroke);
            Number(w,p.MinimapCameraStroke);
            Number(w,p.HeadquartersVisionRange);
            Number(w,p.OutpostVisionRange);
            Number(w,p.FactoryVisionRange);
            Number(w,p.RefineryVisionRange);
            Number(w,p.MineVisionRange);
            Number(w,p.ConstructionVisionMultiplier);
            Number(w,p.VisionCellSize);
            Number(w,p.FogRevealMs);
            Number(w,p.FogConcealMs);
            Number(w,p.FogEdgeFeather);
            Number(w,p.FogExploredOpacity);
            Number(w,p.FogUnseenOpacity);
            Number(w,p.MinimapLandmarkSize);
            Number(w,p.MinimapLandmarkOutline);
            Number(w,p.MinimapUnitMarkerSize);
            Number(w,p.FogTintR);
            Number(w,p.FogTintG);
            Number(w,p.FogTintB);
            Number(w,p.FogMemoryBrightness);
            Number(w,p.FogMemoryDesaturation);
            Number(w,p.HangarHealth);
            Number(w,p.HangarBuildSeconds);
            Number(w,p.HangarCreditCost);
            Number(w,p.HangarVisionRange);
            Number(w,p.HangarFootprintRadius);
            Number(w,p.HangarModelHeightMeters);
            Number(w,p.HangarModelScale);foreach(var field in PlayableProfileMetadata.HawkFields)Number(w,field.Read(profileData));
            Number(w,p.ScienceHealth);
            Number(w,p.ScienceBuildSeconds);
            Number(w,p.ScienceVisionRange);
            Number(w,p.ScienceFootprintRadius);
            Number(w,p.ScienceCreditCost);
            Number(w,p.ScienceModelHeightMeters);
            Number(w,p.ScienceModelScale);
            Number(w,p.RefineryUpgradeCost);
            Number(w,p.RefineryUpgradeSeconds);
            Number(w,p.RefineryUpgradedIncome);
            Number(w,p.RefineryTurbineSpeed);
            Number(w,p.TankChassisGlowIntensity);
            Number(w,p.TankChassisCost);
            Number(w,p.TankChassisSeconds);
            Number(w,p.TankChassisSpeed);
            Number(w,p.TankChassisHealthBonusPercent);
            Number(w,p.MaximumHealthRoundingStep);Number(w,p.DamageRoundingStep);
            Number(w,p.ExplorerAssaultCost);
            Number(w,p.ExplorerAssaultSeconds);
            w.Write(p.ExplorerAssaultBurstSize);
            Number(w,p.ExplorerAssaultSpreadDeg);
            Number(w,p.ShkvalGuidanceCost);
            Number(w,p.ShkvalGuidanceSeconds);
            Number(w,p.ShkvalGuidanceRange);
            Number(w,p.ShkvalCollisionRadius);
            Number(w,p.ShkvalModelRadius);
            Number(w,p.ShkvalModelScale);
            Number(w,p.ShkvalSpeed);
            Number(w,p.ShkvalTurnSpeed);
            Number(w,p.ShkvalTurretTurnSpeed);
            Number(w,p.ShkvalAimToleranceRad);
            Number(w,p.ShkvalRange);
            Number(w,p.ShkvalVision);
            w.Write(p.ShkvalHealth);
            Number(w,p.ShkvalStopForMs);
            w.Write(p.ShkvalPopulationCost);
            w.Write(p.ShkvalCreditCost);
            w.Write(p.ShkvalProductionMenuOrder);
            Number(w,p.ShkvalProductionDurationSec);
            w.Write(p.ShkvalDamage);
            Number(w,p.ShkvalFireIntervalMs);
            Number(w,p.ShkvalProjectileSpeed);
            Number(w,p.ShkvalArcHeight);
            Number(w,p.ShkvalBlastRadius);
            Number(w,p.ShkvalMarkerStartRadius);
            Number(w,p.ShkvalMarkerOpacity);
            Number(w,p.ShkvalLeadSpeedThreshold);
            Number(w,p.ShkvalLeadFalloff);
            Number(w,p.ShkvalLaunchHeight);
            Number(w,p.ShkvalProjectileRadius);
            Number(w,p.ShkvalProjectileLength);
            Number(w,p.ShkvalBuildingCollisionHeight);
            Number(w,p.ShkvalMaxLeadTimeSec);
            Number(w,p.ShkvalFriendlyFirePenalty);
            Number(w,p.ShkvalBaseRange);
            Number(w,p.ShkvalExhaustStartupSec);
            Number(w,p.ShkvalExhaustRadius);
            Number(w,p.ShkvalExhaustLength);
            Number(w,p.ShkvalExhaustStartBoost);
            Number(w,p.ShkvalExhaustOpacity);
            Number(w,p.WeaponMuzzleCoreRatio);
            Number(w,p.ImpactEffectSec);
            Number(w,p.BallisticWallHeight);
            Number(w,p.ExplorerCollisionRadius);
            Number(w,p.ExplorerModelRadius);
            Number(w,p.ExplorerModelScale);
            Number(w,p.ExplorerSpeed);
            Number(w,p.ExplorerTurnSpeed);
            Number(w,p.ExplorerTurretTurnSpeed);
            Number(w,p.ExplorerAimToleranceRad);
            Number(w,p.ExplorerRange);
            Number(w,p.ExplorerVision);
            w.Write(p.ExplorerHealth);
            w.Write(p.ExplorerStopForMs);
            w.Write(p.ExplorerPopulationCost);
            w.Write(p.ExplorerCreditCost);
            w.Write(p.ExplorerProductionMenuOrder);
            w.Write(p.ExplorerProductionDurationSec);
            w.Write(p.ExplorerDamage);
            w.Write(p.ExplorerBurstSize);
            w.Write(p.ExplorerBurstShotIntervalMs);
            w.Write(p.ExplorerBurstPauseMs);
            Number(w,p.ExplorerProjectileSpeed);
            Number(w,p.ExplorerSpreadDeg);
            Number(w,p.ExplorerTracerLength);
            Number(w,p.ExplorerTracerThickness);
            Number(w,p.ExplorerMuzzleOffset);
            Number(w,p.BuildingSaleRefundRatio);
            Number(w,p.BuildingSaleCombatLockoutSec);
            Number(w,p.BuildingSaleDemolitionSec);
            Number(w,p.BuildingRepairDurationSec);
            Number(w,p.BuildingRepairCostRatio);
            Number(w,p.BuildingRepairCombatLockoutSec);
            Number(w,p.SaleMarkerScale);
            Number(w,p.LifecycleMarkerPixels);
            Number(w,p.LifecycleMarkerPulseHz);
            Number(w,p.LifecycleMarkerMinOpacity);
            Number(w,p.LifecycleMarkerOffsetMeters);
            Number(w,p.OutpostHealth);
            Number(w,p.OutpostBuildSeconds);
            Number(w,p.OutpostCreditCost);
            Number(w,p.OutpostIncomePerPeriod);
            Number(w,p.OutpostFootprintRadius);
            Number(w,p.OutpostModelHeightMeters);
            Number(w,p.OutpostModelScale);
            Number(w,p.MineHealth);
            Number(w,p.MineBuildSeconds);
            Number(w,p.MineCreditCost);
            Number(w,p.MineIncomePerPeriod);
            Number(w,p.MineFootprintRadius);
            Number(w,p.MineModelHeightMeters);
            Number(w,p.MineModelScale);
            Number(w,p.HeadquartersCaptureRadius);
            Number(w,p.HeadquartersCaptureSeconds);
            Number(w,p.OutpostCaptureRadius);
            Number(w,p.OutpostCaptureSeconds);
            Number(w,p.MineCaptureRadius);
            Number(w,p.MineCaptureSeconds);Number(w,p.RelayIncomePerPeriod);Number(w,p.RelayCaptureRadius);Number(w,p.RelayCaptureSeconds);Number(w,p.RelayFootprintRadius);
            Number(w,p.HeadquartersSlots);
            Number(w,p.OutpostSlots);
            Number(w,p.SlotRingRadius);
            Number(w,p.OrdinaryPadRadius);
            Number(w,p.PadBorderRatio);
            Number(w,p.CapturePulseHz);
            Number(w,p.ConstructionDamageMultiplier);
            Number(w,p.EvacuationClearance);
            Number(w,p.EvacuationRetrySeconds);
            Number(w,p.OutpostX);
            Number(w,p.OutpostZ);
            Number(w,p.MineX);
            Number(w,p.MineZ);
            Number(w,p.DefenderOffsetX);
            Number(w,p.DefenderOffsetZ);
            w.Write(p.SchemaVersion);
            String(w,p.ProfileId);
            w.Write(p.Revision);
            String(w,p.SourceCommit);
            String(w,p.SourceProfileId);
            w.Write(p.SourceProfileRevision);
            String(w,p.SourceManifestSha256);
            Number(w,p.TankCollisionRadius);
            Number(w,p.TankModelRadius);
            Number(w,p.TankModelScale);
            Number(w,p.TankReverseDistance);Number(w,p.TankReverseSpeedRatio);Number(w,p.TankReverseConeRadians);
            Number(w,p.TankSpeed);
            Number(w,p.TankTurnSpeed);
            Number(w,p.TankTurretTurnSpeed);
            Number(w,p.TankAimToleranceRadians);
            Number(w,p.TankRange);
            Number(w,p.TankVisionRange);
            w.Write(p.TankHealth);
            w.Write(p.TankFiresWhileMoving);
            w.Write(p.TankStopForMilliseconds);
            w.Write(p.TankPopulationCost);
            w.Write(p.TankCreditCost);
            w.Write(p.TankProductionMenuOrder);
            w.Write(p.TankProductionSeconds);
            w.Write(p.TankWeaponDamage);
            w.Write(p.TankWeaponReloadMilliseconds);
            String(w,p.TankProjectileType);
            Number(w,p.TankProjectileSpeed);
            Number(w,p.TankProjectileCollisionRadius);
            Number(w,p.ProjectileExtraRangePercent);
            Number(w,p.IdleAutoDefenseMultiplier);
            Number(w,p.FollowDistance);Number(w,p.FollowArrivalTolerance);
            Number(w,p.TankPreparationSeconds);
            Number(w,p.TankWeaponReloadSeconds);
            Number(w,p.TankProjectileMaxTravel);
            w.Write(p.MatchScoreEarnedCreditsDivisor);
            w.Write(p.ArmyCapacity);
            w.Write(p.StartingCredits);
            w.Write(p.IncomePeriodSeconds);
            Number(w,p.BuildingCancellationRefundRatio);
            Number(w,p.UnitCancellationRefundRatio);
            w.Write(p.HeadquartersHealth);
            w.Write(p.HeadquartersBuildSeconds);
            w.Write(p.HeadquartersCreditCost);
            w.Write(p.HeadquartersIncomePerPeriod);
            Number(w,p.HeadquartersFootprintRadius);
            Number(w,p.HeadquartersModelHeightMeters);
            Number(w,p.HeadquartersModelScale);
            w.Write(p.FactoryHealth);
            w.Write(p.FactoryBuildSeconds);
            w.Write(p.FactoryCreditCost);
            Number(w,p.FactoryFootprintRadius);
            Number(w,p.FactoryModelHeightMeters);
            Number(w,p.FactoryModelScale);
            w.Write(p.RefineryHealth);
            w.Write(p.RefineryBuildSeconds);
            w.Write(p.RefineryCreditCost);
            w.Write(p.RefineryIncomePerPeriod);
            Number(w,p.RefineryFootprintRadius);
            Number(w,p.RefineryModelHeightMeters);
            Number(w,p.RefineryModelScale);
            Number(w,p.HeadquartersIncomePerSecond);
            Number(w,p.RefineryIncomePerSecond);
            Number(w,p.ArenaHalfExtent);
            Number(w,p.GroundHalfExtent);
            Number(w,p.PlayerHeadquartersX);
            Number(w,p.EnemyHeadquartersX);
            Number(w,p.HeadquartersZ);
            Number(w,p.PlayerFactoryPadX);
            Number(w,p.PlayerFactoryPadZ);
            Number(w,p.PlayerRefineryPadX);
            Number(w,p.PlayerRefineryPadZ);
            Number(w,p.EnemyFactoryPadX);
            Number(w,p.EnemyFactoryPadZ);
            Number(w,p.EnemyRefineryPadX);
            Number(w,p.EnemyRefineryPadZ);
            Number(w,p.CentralObstacleHalfWidth);
            Number(w,p.CentralObstacleHalfDepth);
            Number(w,p.PassageHalfWidth);
            Number(w,p.EnemyAdvanceDelaySeconds);
            Number(w,p.AttackApproachRangeRatio);
            Number(w,p.AttackRepathSeconds);
            Number(w,p.FactoryExitDistance);
            Number(w,p.FactoryAssemblyGap);
            Number(w,p.DefaultRallyDistance);
            Number(w,p.TargetPickRadiusMultiplier);
            Number(w,p.BuildingPickRadius);
            w.Write(p.NavigationRequestsPerFrame);
            w.Write(p.RenderTargetFramesPerSecond);
            Number(w,p.CameraOrthoSize);
            Number(w,p.CameraHeight);
            Number(w,p.CameraOffsetX);
            Number(w,p.CameraOffsetZ);
            Number(w,p.CameraPanSpeed);
            Number(w,p.CameraMinZoom);
            Number(w,p.CameraMaxZoom);
            Number(w,p.CameraZoomSpeed);
            Number(w,p.SelectionDragPixels);
            w.Write(p.AuthoredMap!=null);
            if(p.AuthoredMap!=null){var m=p.AuthoredMap;
            String(w,m.Id);
            w.Write(m.Revision);
            Number(w,m.HalfExtent);
            if(m is ThreeCrossingsMap crossings){
            Number(w,crossings.RiverHalfWidth);
            Number(w,crossings.CrossingZ);
            Number(w,crossings.SideBridgeWidth);
            Number(w,crossings.CentralBridgeWidth);
            Number(w,crossings.CentralBridgeHalfSpan);
            Number(w,crossings.BaseCoordinate);
            Number(w,crossings.MineX);
            Number(w,crossings.MineZ);
            Number(w,crossings.PocketX);
            Number(w,crossings.RailHeight);
            Number(w,crossings.RailThickness);
            Number(w,crossings.PostHeight);
            Number(w,crossings.PostWidth);
            Number(w,m.DirectFireHeight);
            Number(w,crossings.WaterDepth);
            Number(w,crossings.DeckThickness);
            Number(w,crossings.PlatformInspectionSize);
            Number(w,crossings.OverviewSize);
            Number(w,crossings.OverviewHeight);
            Number(w,crossings.OverviewOffset);
            WriteObstacleView(w,m.MovementBlockers);
            WriteObstacleView(w,m.Solids);
            WriteObstacleView(w,crossings.Water);
            }else if(m is FoundryMap foundry){Number(w,foundry.Scale);Number(w,foundry.UpperHeight);Number(w,m.DirectFireHeight);WriteObstacleView(w,m.MovementBlockers);WriteObstacleView(w,m.Solids);}else if(m is BasaltCrownMap basalt){String(w,basalt.SourceSha256);Number(w,m.DirectFireHeight);WriteObstacleView(w,m.MovementBlockers);WriteObstacleView(w,m.Solids);}else if(m is MossHighlandMap moss){String(w,moss.SourceSha256);Number(w,m.DirectFireHeight);WriteObstacleView(w,m.MovementBlockers);WriteObstacleView(w,m.Solids);}else if(m is WhiteMeridianMap meridian){Number(w,meridian.Scale);Number(w,meridian.TerraceHeight);Number(w,meridian.RidgeHeight);Number(w,m.DirectFireHeight);WriteObstacleView(w,m.MovementBlockers);WriteObstacleView(w,m.Solids);}else if(m is CrimsonGroveMap grove){Number(w,grove.Scale);Number(w,grove.TerraceHeight);Number(w,grove.RidgeHeight);Number(w,m.DirectFireHeight);WriteObstacleView(w,m.MovementBlockers);WriteObstacleView(w,m.Solids);}else if(m is AntennaCityMap city){Number(w,city.Scale);Number(w,city.PlazaHeight);Number(w,city.BlockHeight);Number(w,m.DirectFireHeight);WriteObstacleView(w,m.MovementBlockers);WriteObstacleView(w,m.Solids);}else if(m is NullDockMap dock){Number(w,dock.TerraceHeight);Number(w,dock.ModuleHeight);Number(w,m.DirectFireHeight);WriteObstacleView(w,m.MovementBlockers);WriteObstacleView(w,m.Solids);}else if(m is NereidaMap nereida){Number(w,nereida.WaterDepth);Number(w,nereida.DeckThickness);Number(w,m.DirectFireHeight);}else if(m is ThermalRiftMap||m is DeafMirrorMap||m is StackedRampQualificationMap||m is AiTestMap||m is CampaignOpeningMap||m is ProvingGroundMap){Number(w,m.DirectFireHeight);WriteObstacleView(w,m.MovementBlockers);WriteObstacleView(w,m.Solids);}else throw new ArgumentException("Unsupported native terrain binding.");
            if(m is IRecastPhysicalTerrain physical)String(w,physical.LayeredNavigation.Binding);
            w.Write(m.Supports.Count);
            foreach(var s in m.Supports){String(w,s.Id);
            Write(w,s.Bounds);
            w.Write(s.IsBridge);
            Number(w,s.Height);
            Write(w,s.Gradient);
            Write(w,s.Origin);
            }}if(!legacyQueue){w.Write(p.UnitOrderQueueLimit);Number(w,p.CameraEdgePanSpeed);Number(w,p.CameraEdgePanZonePixels);}
            if(!legacyQueue&&!legacyMarch){Number(w,p.GroupMarchMaximumStretch);Number(w,p.IncomeMarkerFontPixels);Number(w,p.IncomeMarkerRisePixels);Number(w,p.IncomeMarkerDurationSeconds);Number(w,p.RallyFlagHeight);}
            if(legacyQueue||legacyMarch){if(!p.Navigation.HasCrowdV1Defaults)throw new ArgumentException("Legacy binding requires v1 crowd defaults.");}else p.Navigation.WriteCrowdBinding(w);if(p.HasAccruedCreditExtension){w.Write(0x41434331);w.Write(p.MaxAccruedCredits);}if(p.UsesRecastGroundRoutes){w.Write(0x52435331);w.Write(1);}if(!legacyQueue&&!legacyMarch)WriteEffectiveProfileBindingV1(w,p);foreach(var f in OrbitalProfileMetadata.Fields)Number(w,f.Read(profileData));
            if(p.TypedCombat)
            {
                w.Write(0x54595031);
                foreach(var field in PlayableProfileMetadata.TypedCombatFields)Number(w,field.Read(profileData));
            }
            if(p.ShkvalGuidanceFireIntervalMultiplier!=1)
            {
                w.Write(0x53475231); // SGR1
                Number(w,p.ShkvalGuidanceFireIntervalMultiplier);
            }
            if(profileData.orbitalReinforcementCostMultiplier!=1.2||profileData.orbitalReinforcementSeconds!=3||profileData.orbitalReinforcementClearance!=7.2)
            {
                w.Write(0x524E4631);
                foreach(var field in OrbitalProfileMetadata.ReinforcementFields)Number(w,field.Read(profileData));
            }
            if(profileData.orbitalStasisRadius!=PlayableProfileData.DefaultStasisRadius||
                profileData.orbitalStasisSeconds!=PlayableProfileData.DefaultStasisSeconds||
                profileData.orbitalStasisTargets!=PlayableProfileData.DefaultStasisTargets)
            {
                w.Write(0x53544131);
                foreach(var field in OrbitalProfileMetadata.StasisFields)Number(w,field.Read(profileData));
            }
            if(profileData.orbitalNanobotsRadius!=OrbitalRepairNanobots.DefaultRadius||
                profileData.orbitalNanobotsSeconds!=OrbitalRepairNanobots.DefaultSeconds||
                profileData.orbitalNanobotsHealthPerSecond!=OrbitalRepairNanobots.DefaultHealthPerSecond)
            {
                w.Write(0x4e414e31);
                foreach(var field in OrbitalProfileMetadata.RepairFields)Number(w,field.Read(profileData));
            }
            if(profileData.orbitalBoostSeconds!=30||profileData.orbitalBoostIncomeMultiplier!=3||
                profileData.orbitalBoostProductionMultiplier!=2||profileData.orbitalBoostMineHealthPercent!=40||
                profileData.orbitalBoostBuildingHealthPercent!=30)
            {
                w.Write(0x41435031);
                foreach(var field in OrbitalProfileMetadata.BoostFields)Number(w,field.Read(profileData));
            }
            var nuclearDefaults = new PlayableProfileData();
            if(OrbitalProfileMetadata.MatrixFields.Any(field=>field.Read(profileData)!=field.Read(nuclearDefaults)))
            {
                w.Write(0x4d415431);
                foreach(var field in OrbitalProfileMetadata.MatrixFields)Number(w,field.Read(profileData));
            }
            if(OrbitalNuclearRules.Fields.Any(field => field.Read(profileData) != field.Read(nuclearDefaults)))
            {
                w.Write(0x4e554b31);
                foreach(var field in OrbitalNuclearRules.Fields)Number(w,field.Read(profileData));
            }
            // The original default has no binding suffix, preserving older default-profile checkpoints.
            if(p.ShkvalDirectHitDamage!=20){w.Write(0x53484431);w.Write(p.ShkvalDirectHitDamage);}
            if(p.ShkvalBaseBlastRadiusMultiplier!=0.8){w.Write(0x53425231);Number(w,p.ShkvalBaseBlastRadiusMultiplier);}
            if(p.MineEnemyClearanceTankBodies!=OrbitalMinePlacement.DefaultTankBodies){w.Write(0x4D4E4331);Number(w,p.MineEnemyClearanceTankBodies);}
            if(p.UsesCompactOrbitalProgression){w.Write(0x4F525031);w.Write(OrbitalAbilities.CompactProgressionVersion);}
            if(p.UsesIndependentLabStats)
            {
                w.Write(0x4C535431); // LST1
                var data=p.CopyData();
                foreach(var field in PlayableProfileMetadata.IndependentLabFields)Number(w,field.Read(data));
            }
            if(p.CombatResponseHelpRadius!=PlayableProfileData.DefaultCombatResponseHelpRadius||p.CombatResponsePursuitRadius!=PlayableProfileData.DefaultCombatResponsePursuitRadius||
                p.CombatResponseWithdrawDistance!=PlayableProfileData.DefaultCombatResponseWithdrawDistance||p.CombatResponseQuietSeconds!=PlayableProfileData.DefaultCombatResponseQuietSeconds)
            {
                w.Write(0x43525031);
                Number(w,p.CombatResponseHelpRadius);Number(w,p.CombatResponsePursuitRadius);
                Number(w,p.CombatResponseWithdrawDistance);Number(w,p.CombatResponseQuietSeconds);
            }
            if(p.RelayTransferIncomeGap!=PlayableProfile.DefaultRelayTransferIncomeGap)
            {
                w.Write(0x52544731); // RTG1
                Number(w,p.RelayTransferIncomeGap);
            }
            if(p.HasCustomDominationTerms)
            {
                w.Write(0x444F4D31);
                Number(w,p.DominationTarget);Number(w,p.DominationGain);Number(w,p.DominationDisplacement);Number(w,p.DominationDecay);
            }
            if(p.MineReserveCredits!=0||p.MineDepletedIncomePercent!=20)
            {
                w.Write(0x4D525031); // MRP1
                Number(w,p.MineReserveCredits);Number(w,p.MineDepletedIncomePercent);
            }
        }


        // EPB1 is an append-only current-profile identity extension. Keep the old
        // binding prefix and metadata slots unchanged. The fixed list is ordered;
        // changes to its layout require a new extension version.
        private static void WriteEffectiveProfileBindingV1(BinaryWriter w,PlayableProfile p)
        {
            w.Write(0x45504231); // EPB1
            w.Write(1);
            w.Write(116);
            Number(w,p.TurretCreditCost);
            Number(w,p.TurretBuildSeconds);
            Number(w,p.TurretHealthMultiplier);
            Number(w,p.TurretRangeMultiplier);
            Number(w,p.TurretFootprintRadius);
            Number(w,p.TurretPadOffset);
            Number(w,p.TurretPassageWidth);
            Number(w,p.TurretVision);
            Number(w,p.TurretModelScale);
            Number(w,p.TurretYawSpeed);
            Number(w,p.TurretPitchSpeed);
            Number(w,p.TurretDepression);
            Number(w,p.TurretTurningSpread);
            Number(w,p.TurretLaserWidth);
            Number(w,p.TurretLaserIntensity);
            Number(w,p.ConstructionInitialHealthRatio);
            Number(w,p.BuildingDestructionSeconds);
            Number(w,p.BuildingDestructionShake);
            Number(w,p.BuildingDestructionTilt);
            Number(w,p.BuildingDestructionFireScale);
            Number(w,p.BuildingDestructionSmokeOpacity);
            Number(w,p.HawkModelScale);
            Number(w,p.HawkAimTolerance);
            Number(w,p.HawkPreparationYawSpeed);
            Number(w,p.HawkMissileLength);
            Number(w,p.HawkMissileVisualScale);
            Number(w,p.HawkDebrisSeconds);
            Number(w,p.HawkDebrisSpeed);
            Number(w,p.HawkDebrisGravity);
            Number(w,p.HawkDebrisCount);
            if(p.HasIndependentNewUnitTerms)
            {
                w.Write(0x4e554c54);
                var data=p.CopyData();
                foreach(var field in PlayableProfileMetadata.NewUnitTermFields)Number(w,field.Read(data));
            }
            if(p.HasCustomBreacherTerms){w.Write(0x42524541);var terms=p.CopyData();foreach(var field in PlayableProfileMetadata.BreacherFields)Number(w,field.Read(terms));}
            if(p.HasCustomLeviathanTerms){w.Write(0x4C455649);var terms=p.CopyData();foreach(var field in PlayableProfileMetadata.LeviathanFields)Number(w,field.Read(terms));}
            if(p.HasCustomIglaTerms){w.Write(0x49474c41);var igla=p.CopyData();foreach(var field in PlayableProfileMetadata.IglaFields)Number(w,field.Read(igla));}
            if(p.HasCustomCerberusEngagementRange){w.Write(0x43455245);Number(w,p.CopyData().cerberusEngagementRange);}
            if(p.HasCustomCerberusTerms)
            {
                w.Write(0x43455242); var data=p.CopyData();
                foreach(var field in PlayableProfileMetadata.CerberusFields)Number(w,field.Read(data));
            }
            if(p.HasCustomSkatTerms)
            {
                w.Write(0x534b4154);
                var skat = p.CopyData();
                foreach(var field in PlayableProfileMetadata.SkatFields) Number(w,field.Read(skat));
            }
            if(p.HasCustomExplorerRocketTerms)
            {
                w.Write(0x45524f43);
                var rocket=p.CopyData();
                foreach(var field in PlayableProfileMetadata.ExplorerRocketFields)Number(w,field.Read(rocket));
            }
            Number(w,p.HawkHealth);
            Number(w,p.HawkCreditCost);
            Number(w,p.HawkPopulationCost);
            Number(w,p.HawkProductionSeconds);
            Number(w,p.HawkRadius);
            Number(w,p.HawkSpeed);
            Number(w,p.HawkReverseSpeed);
            Number(w,p.HawkStrafeSpeed);
            Number(w,p.HawkAcceleration);
            Number(w,p.HawkBraking);
            Number(w,p.HawkShortSeconds);
            Number(w,p.HawkShortDistance);
            Number(w,p.HawkYawSpeed);
            Number(w,p.HawkYawAcceleration);
            Number(w,p.HawkCruisePitch);
            Number(w,p.HawkAccelerationPitch);
            Number(w,p.HawkBank);
            Number(w,p.HawkAttitudeSpeed);
            Number(w,p.HawkClearance);
            Number(w,p.HawkClimbSpeed);
            Number(w,p.HawkDescentSpeed);
            Number(w,p.HawkLookahead);
            Number(w,p.HawkSeparation);
            Number(w,p.HawkRoofSeconds);
            Number(w,p.HawkPlatformSeconds);
            Number(w,p.HawkSpinSeconds);
            Number(w,p.HawkRotorSpeed);
            Number(w,p.HawkRange);
            Number(w,p.HawkPreparationSeconds);
            Number(w,p.HawkDamage);
            Number(w,p.HawkSalvoDelay);
            Number(w,p.HawkReloadSeconds);
            Number(w,p.HawkSalvoResearchCost);
            Number(w,p.HawkSalvoResearchSeconds);
            Number(w,p.HawkUpgradedPreparationSeconds);
            Number(w,p.HawkUpgradedSalvoDelay);
            Number(w,p.HawkUpgradedReloadSeconds);
            Number(w,p.HawkMissileSpeed);
            Number(w,p.HawkMissileTurn);
            Number(w,p.HawkMissileRadius);
            Number(w,p.DirectImpactSparkWidth);
            Number(w,p.DirectImpactGlow);
            Number(w,p.DirectImpactSmokeOpacity);
            Number(w,p.DirectImpactRadius);
            Number(w,p.DirectImpactSeconds);
            Number(w,p.DirectImpactSparkLength);
            Number(w,p.ExplorerImpactScale);
            Number(w,p.UnitWreckLifetimeSeconds);
            Number(w,p.WreckSinkSeconds);
            Number(w,p.WreckSpawnProtectionSeconds);
            Number(w,p.WreckBurialMin);
            Number(w,p.WreckBurialMax);
            Number(w,p.WreckSinkDepth);
            Number(w,p.HawkWreckChancePercent);
            Number(w,p.HawkWreckFallSeconds);
            Number(w,p.UnitDeathSmokeSeconds);
            Number(w,p.WreckHitSmokeSeconds);
            Number(w,p.WreckSmokeSize);
            Number(w,p.WreckSmokeOpacity);
            Number(w,p.WreckSmokeRise);
            Number(w,p.ImpactEffectRadius);
            Number(w,p.HealthBarWidth);
            Number(w,p.HealthBarHeight);
            Number(w,p.HealthBarModelGap);
            Number(w,p.HealthBarCellGap);
            Number(w,p.HealthBarCells);
            Number(w,p.HealthBarOutlineWidth);
            Number(w,p.BuildingSelectionPadding);
            Number(w,p.BuildingSelectionWidth);
            Number(w,p.GroundTrailLifetimeSeconds);
            Number(w,p.SelectionFrameRed);
            Number(w,p.SelectionFrameGreen);
            Number(w,p.SelectionFrameBlue);
            Number(w,p.SelectionFrameLineWidth);
            Number(w,p.SelectionFrameCornerWidth);
            Number(w,p.SelectionFrameCornerLength);
            Number(w,p.SelectionFrameFillOpacity);
            Number(w,p.SelectionFrameLineOpacity);
            Number(w,p.SelectionRingPadding);
            Number(w,p.SelectionRingWidth);
            Number(w,p.SelectionRingLift);
            Number(w,p.HawkSelectionRadius);
            Number(w,p.IncomeSettlementSeconds);
            Number(w,p.FactoryGateSeconds);
            Number(w,p.FactoryRolloutSpeed);
            Number(w,p.RelayVisionRange);
            Number(w,p.LingeringVisionSeconds);
        }


    }
}
