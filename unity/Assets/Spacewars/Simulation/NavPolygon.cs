using System;
using System.Collections.Generic;
using System.Linq;
namespace Spacewars.Simulation
{
    // Immutable simple polygon; the triangulation and collision describe the same closed footprint.
    public sealed partial class NavPolygon : INavStorageFacade
    {
        private readonly NavPoint[] vertices; private readonly int[] triangles;
        public IReadOnlyList<NavPoint> Vertices{get;} public IReadOnlyList<int> Triangles{get;}
        public double MinX{get;} public double MaxX{get;} public double MinZ{get;} public double MaxZ{get;}
        private readonly OwnedBuffers owned;
        NavOwnedStorage INavStorageFacade.StorageRoot=>owned;
        internal NavOwnedStorage StorageRoot=>owned;
        internal sealed partial class OwnedBuffers : NavOwnedStorage
        {
            internal NavRetainedArray<NavPoint> Points;internal NavRetainedArray<int> Indices;internal NavPolygon Facade;private bool released;
            internal OwnedBuffers():base(192){}
            internal override void ReleaseOwner(){if(released)return;released=true;Release();}
            protected override void ReleaseEdges(){Facade=null;Points?.ReleaseOwner();Indices?.ReleaseOwner();}
        }
        private NavPolygon(NavPolygon source,OwnedBuffers storage)
        {owned=storage;vertices=storage.Points.ReadOnlyBacking;triangles=storage.Indices.ReadOnlyBacking;Vertices=storage.Points;Triangles=storage.Indices;MinX=source.MinX;MaxX=source.MaxX;MinZ=source.MinZ;MaxZ=source.MaxZ;}
        private NavPolygon(NavPolygon source)
        {
            vertices=(NavPoint[])source.vertices.Clone();
            triangles=(int[])source.triangles.Clone();
            Vertices=Array.AsReadOnly(vertices);Triangles=Array.AsReadOnly(triangles);
            MinX=source.MinX;MaxX=source.MaxX;MinZ=source.MinZ;MaxZ=source.MaxZ;
        }
        internal NavPolygon Detached()=>owned==null?this:new NavPolygon(this);

        internal static NavPolygon CopyOwned(NavPolygon source,INavStorageReservation reservation)
        {
            if(reservation==null)throw new ArgumentNullException(nameof(reservation));
            return CopyOwnedUsing(source,reservation.TryReserve);
        }

        internal static NavPolygon CopyOwnedUsing(NavPolygon source,Func<long,bool> reserve)
        {
            if(source==null||reserve==null)throw new ArgumentNullException();
            using(var allocation = new NavStorageAllocationContext(reserve)){
                allocation.Reserve(192);
                var storage = new OwnedBuffers();
                allocation.Register(storage);
                storage.Points = NavRetainedArray<NavPoint>.Copy(source.vertices, reserve);
                storage.Indices = NavRetainedArray<int>.Copy(source.triangles, reserve);
                storage.Facade=new NavPolygon(source,storage);storage.Retain();return storage.Facade;
            }
        }
        // Admit the construction itself, including triangulation workspace;
        // copying an already allocated polygon cannot cover that allocation.
        internal static NavPolygon CreateOwned(IReadOnlyList<NavPoint> source,INavStorageReservation reservation)
        {
            if(source==null||reservation==null)throw new ArgumentNullException();
            int count=source.Count;if(count<3)throw new ArgumentException("Invalid polygon vertices");
            int indexCount=checked(3*(count-2));
            using(var scratch=NavStorageScratch.Reserve(reservation,checked(64L+4L*count+64L+4L*indexCount)))
            using(var allocation=new NavStorageAllocation(reservation.TryReserve)){
                allocation.Reserve(192);var storage=allocation.Register(new OwnedBuffers());
                storage.Points=NavRetainedArray<NavPoint>.Copy(source,reservation.TryReserve);
                var points=storage.Points.ReadOnlyBacking;
                double area=0,minX=double.PositiveInfinity,maxX=double.NegativeInfinity,minZ=double.PositiveInfinity,maxZ=double.NegativeInfinity;
                for(int i=0;i<count;i++){
                    var a=points[i];var b=points[(i+1)%count];
                    if(double.IsNaN(a.X)||double.IsInfinity(a.X)||double.IsNaN(a.Z)||double.IsInfinity(a.Z))throw new ArgumentException("Invalid polygon vertices");
                    if(Distance(a,b)<Epsilon*Epsilon)throw new ArgumentException("Zero polygon edge");
                    area+=a.X*b.Z-b.X*a.Z;
                    minX=Math.Min(minX,a.X);maxX=Math.Max(maxX,a.X);minZ=Math.Min(minZ,a.Z);maxZ=Math.Max(maxZ,a.Z);
                    for(int j=i+2;j<count;j++){if(i==0&&j==count-1)continue;if(Intersects(a,b,points[j],points[(j+1)%count]))throw new ArgumentException("Self-intersecting polygon");}
                }
                if(Math.Abs(area)<Epsilon)throw new ArgumentException("Zero polygon area");
                // This storage is still private and has no capture/authority edge.
                if(area<0)Array.Reverse(points);
                var remaining=new int[count];for(int i=0;i<count;i++)remaining[i]=i;
                var indices=new int[indexCount];int left=count,used=0;
                while(left>3){bool clipped=false;for(int k=0;k<left;k++){
                    int a=remaining[(k+left-1)%left],b=remaining[k],c=remaining[(k+1)%left];
                    if(Cross(points[a],points[b],points[c])<=Epsilon)continue;
                    bool occupied=false;for(int j=0;j<left;j++){int q=remaining[j];if(q!=a&&q!=b&&q!=c&&InTriangle(points[q],points[a],points[b],points[c])){occupied=true;break;}}
                    if(occupied)continue;indices[used++]=a;indices[used++]=b;indices[used++]=c;
                    Array.Copy(remaining,k+1,remaining,k,left-k-1);left--;clipped=true;break;
                }if(!clipped)throw new ArgumentException("Polygon cannot be triangulated");}
                for(int i=0;i<3;i++)indices[used++]=remaining[i];
                storage.Indices=NavRetainedArray<int>.Copy(indices,reservation.TryReserve);
                storage.Facade=new NavPolygon(storage,minX,maxX,minZ,maxZ);storage.Retain();return storage.Facade;
            }
        }
        private const double Epsilon=1e-9; // Numerical predicate tolerance, not a map parameter.
        public NavPolygon(IEnumerable<NavPoint> source)
        {
            vertices=source.ToArray();if(vertices.Length<3||vertices.Any(p=>double.IsNaN(p.X)||double.IsInfinity(p.X)||double.IsNaN(p.Z)||double.IsInfinity(p.Z)))throw new ArgumentException("Invalid polygon vertices");
            double area=0;for(int i=0;i<vertices.Length;i++){var a=vertices[i];var b=vertices[(i+1)%vertices.Length];if(Distance(a,b)<Epsilon*Epsilon)throw new ArgumentException("Zero polygon edge");area+=a.X*b.Z-b.X*a.Z;
                for(int j=i+2;j<vertices.Length;j++){if(i==0&&j==vertices.Length-1)continue;if(Intersects(a,b,vertices[j],vertices[(j+1)%vertices.Length]))throw new ArgumentException("Self-intersecting polygon");}}
            if(Math.Abs(area)<Epsilon)throw new ArgumentException("Zero polygon area");if(area<0)Array.Reverse(vertices);
            MinX=vertices.Min(p=>p.X);MaxX=vertices.Max(p=>p.X);MinZ=vertices.Min(p=>p.Z);MaxZ=vertices.Max(p=>p.Z);
            var remaining=Enumerable.Range(0,vertices.Length).ToList();var indices=new List<int>();
            while(remaining.Count>3){bool clipped=false;for(int k=0;k<remaining.Count;k++){int a=remaining[(k+remaining.Count-1)%remaining.Count],b=remaining[k],c=remaining[(k+1)%remaining.Count];if(Cross(vertices[a],vertices[b],vertices[c])<=Epsilon)continue;
                    bool occupied=false;foreach(int q in remaining)if(q!=a&&q!=b&&q!=c&&InTriangle(vertices[q],vertices[a],vertices[b],vertices[c])){occupied=true;break;}if(occupied)continue;
                    indices.Add(a);indices.Add(b);indices.Add(c);remaining.RemoveAt(k);clipped=true;break;}
                if(!clipped)throw new ArgumentException("Polygon cannot be triangulated");}
            indices.AddRange(remaining);triangles=indices.ToArray();Vertices=Array.AsReadOnly(vertices);Triangles=Array.AsReadOnly(triangles);
        }
        public bool Contains(NavPoint p)
        {
            if(p.X<MinX||p.X>MaxX||p.Z<MinZ||p.Z>MaxZ)return false;bool inside=false;
            for(int i=0,j=vertices.Length-1;i<vertices.Length;j=i++){var a=vertices[j];var b=vertices[i];if(p.X>=Math.Min(a.X,b.X)-Epsilon&&p.X<=Math.Max(a.X,b.X)+Epsilon&&p.Z>=Math.Min(a.Z,b.Z)-Epsilon&&p.Z<=Math.Max(a.Z,b.Z)+Epsilon&&PointSegmentSquared(p,a,b)<=Epsilon*Epsilon)return true;if((a.Z>p.Z)!=(b.Z>p.Z)&&p.X<(b.X-a.X)*(p.Z-a.Z)/(b.Z-a.Z)+a.X)inside=!inside;}return inside;
        }
        public bool StrictlyContains(NavPolygon other)
        {
            foreach(var p in other.Vertices)if(!Contains(p))return false;
            for(int i=0;i<vertices.Length;i++)for(int j=0;j<other.vertices.Length;j++)if(Intersects(vertices[i],vertices[(i+1)%vertices.Length],other.vertices[j],other.vertices[(j+1)%other.vertices.Length]))return false;
            return true;
        }
        public double BoundaryDistanceSquared(NavPoint p){double best=double.PositiveInfinity;for(int i=0;i<vertices.Length;i++)best=Math.Min(best,PointSegmentSquared(p,vertices[i],vertices[(i+1)%vertices.Length]));return best;}
        public double DistanceSquared(NavPoint p)=>Contains(p)?0:BoundaryDistanceSquared(p);
        public double SegmentDistanceSquared(NavPoint a,NavPoint b)
        {
            if(Contains(a)||Contains(b))return 0;double best=double.PositiveInfinity;
            for(int i=0;i<vertices.Length;i++){var c=vertices[i];var d=vertices[(i+1)%vertices.Length];if(Intersects(a,b,c,d))return 0;best=Math.Min(best,Math.Min(Math.Min(PointSegmentSquared(a,c,d),PointSegmentSquared(b,c,d)),Math.Min(PointSegmentSquared(c,a,b),PointSegmentSquared(d,a,b))));}return best;
        }
        // Threshold queries keep the original narrow predicates and arithmetic.
        // Callers of the sweep have already certified both endpoint footprints.
        internal bool BoundaryWithin(NavPoint p,double radius)
        {
            double r2=radius*radius;
            for(int i=0;i<vertices.Length;i++){
                var a=vertices[i];var b=vertices[(i+1)%vertices.Length];
                if(p.X+radius<Math.Min(a.X,b.X)||p.X-radius>Math.Max(a.X,b.X)||p.Z+radius<Math.Min(a.Z,b.Z)||p.Z-radius>Math.Max(a.Z,b.Z))continue;
                if(PointSegmentSquared(p,a,b)<=r2)return true;
            }
            return false;
        }
        internal bool SweepWithin(NavPoint a,NavPoint b,double radius)
        {
            double reach=Math.Max(radius,Epsilon),r2=radius*radius;
            double minX=Math.Min(a.X,b.X)-reach,maxX=Math.Max(a.X,b.X)+reach,minZ=Math.Min(a.Z,b.Z)-reach,maxZ=Math.Max(a.Z,b.Z)+reach;
            for(int i=0;i<vertices.Length;i++){
                var c=vertices[i];var d=vertices[(i+1)%vertices.Length];
                if(maxX<Math.Min(c.X,d.X)||minX>Math.Max(c.X,d.X)||maxZ<Math.Min(c.Z,d.Z)||minZ>Math.Max(c.Z,d.Z))continue;
                if(Intersects(a,b,c,d)||Math.Min(Math.Min(PointSegmentSquared(a,c,d),PointSegmentSquared(b,c,d)),Math.Min(PointSegmentSquared(c,a,b),PointSegmentSquared(d,a,b)))<=r2)return true;
            }
            return false;
        }
        private static bool InTriangle(NavPoint p,NavPoint a,NavPoint b,NavPoint c)=>Cross(a,b,p)>=-Epsilon&&Cross(b,c,p)>=-Epsilon&&Cross(c,a,p)>=-Epsilon;
        private static double Cross(NavPoint a,NavPoint b,NavPoint c)=>(b.X-a.X)*(c.Z-a.Z)-(b.Z-a.Z)*(c.X-a.X);
        private static double Distance(NavPoint a,NavPoint b)=>(a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z);
        private static bool On(NavPoint a,NavPoint b,NavPoint p)=>p.X>=Math.Min(a.X,b.X)-Epsilon&&p.X<=Math.Max(a.X,b.X)+Epsilon&&p.Z>=Math.Min(a.Z,b.Z)-Epsilon&&p.Z<=Math.Max(a.Z,b.Z)+Epsilon;
        private static bool Intersects(NavPoint a,NavPoint b,NavPoint c,NavPoint d){double x=Cross(a,b,c),y=Cross(a,b,d),z=Cross(c,d,a),w=Cross(c,d,b);return x*y<0&&z*w<0||Math.Abs(x)<=Epsilon&&On(a,b,c)||Math.Abs(y)<=Epsilon&&On(a,b,d)||Math.Abs(z)<=Epsilon&&On(c,d,a)||Math.Abs(w)<=Epsilon&&On(c,d,b);}
        private static double PointSegmentSquared(NavPoint p,NavPoint a,NavPoint b){double x=b.X-a.X,z=b.Z-a.Z,t=Math.Max(0,Math.Min(1,((p.X-a.X)*x+(p.Z-a.Z)*z)/(x*x+z*z)));return Distance(p,new NavPoint(a.X+t*x,a.Z+t*z));}
    }
}
