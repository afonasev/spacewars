using System;
using System.Collections.Generic;
using System.Linq;

namespace Spacewars.Simulation
{
    public sealed class ThermalRiftMap : IBoundedSupportTerrain, INavArrivalPointTerrain
    {
        public const string DisplayName = "Термальный разлом (4)";
        public const double Summit = 9;
        public const double ValleyEdge = 100d/3;
        public const double RampLength = 17;
        public const double PlateauEdge = ValleyEdge+RampLength;
        public string Id => "thermal-rift-v1";
        public int Revision => 2;
        public double HalfExtent => 100;
        public double DirectFireHeight => 1;
        public int SurfaceSemanticsVersion => 1;
        public IReadOnlyList<MapSupport> Supports { get; }
        public IReadOnlyList<NavObstacle> Solids { get; }
        public IReadOnlyList<NavObstacle> MovementBlockers { get; }
        public IReadOnlyList<NavSurfaceTransition> SurfaceTransitions => locations.Transitions;
        readonly TerrainLocations locations;
        TerrainLocations INavArrivalPointTerrain.ArrivalLocations => locations;

        static NavObstacle Polygon(int side, params (double x,double z)[] corners)
            => new NavObstacle(new NavPolygon(corners.Select(p => new NavPoint(side*p.x,p.z))));

        public ThermalRiftMap()
        {
            var land = new List<MapSupport>();
            var links = new List<NavSurfaceTransition>();
            void Join(string a,string b) => links.Add(new NavSurfaceTransition(a+"~"+b,a,b));
            foreach(int side in new[]{-1,1})
            {
                string bank = side < 0 ? "west" : "east";
                var upper = Polygon(side,(28,100),(35,90),(31,78),(38,66),(32,55),(36,PlateauEdge),(100,PlateauEdge),(100,100));
                var ramp = Polygon(side,(36,PlateauEdge),(31,42),(25,ValleyEdge),(100,ValleyEdge),(100,PlateauEdge));
                var lower = Polygon(side,(0,ValleyEdge),(100,ValleyEdge),(100,-100),(0,-100),(0,-30),(17,0),(0,0));
                land.Add(new MapSupport("plateau",upper,false,Summit,surfaceId:bank+"-plateau"));
                land.Add(new MapSupport("descent",ramp,false,0,new NavPoint(0,Summit/RampLength),new NavPoint(0,ValleyEdge),bank+"-descent"));
                land.Add(new MapSupport("station",lower,false,surfaceId:bank+"-station"));
                Join(bank+"-plateau",bank+"-descent");
                Join(bank+"-descent",bank+"-station");
            }
            Join("west-station","east-station");
            Supports = land.AsReadOnly();
            // The halls occupy the same foundation as their visible architecture.
            var solids = new List<NavObstacle>{new NavObstacle(new NavPolygon(new[]{
                new NavPoint(-44,-89),new NavPoint(-23,-89),new NavPoint(-23,-75),new NavPoint(-44,-75)}),0,5.5)};
            var peaks=new List<Ridge>();
            foreach(int side in new[]{-1,1})
            {
                for(int i=0;i<11;i++)
                {
                    double z=-99+i*19;
                    peaks.Add(new Ridge(side*(99+2*Math.Sin(i*2.7)),z,12+2*Math.Sin(i*1.6),
                        14+10*Math.Abs(Math.Cos(i*2.4+side)),Math.Min(1,Math.Max(0,(z-ValleyEdge)/RampLength))*Summit));
                }
                for(int i=0;i<3;i++) peaks.Add(new Ridge(side*(48+i*18),103,11,15+i*3,Summit));
                for(int i=0;i<5;i++) peaks.Add(new Ridge(side*(10+i*20),-103,12,12+8*Math.Abs(Math.Sin(i*5+side)),0));
            }
            Peaks=peaks.AsReadOnly();
            foreach(var peak in peaks)
                solids.Add(new NavObstacle(new NavPolygon(Enumerable.Range(0,Ridge.Faces).Select(peak.Foot)),peak.Base-1,peak.Base+peak.Height));
            Solids=solids.AsReadOnly();
            var cuts = new List<NavObstacle>(solids);
            var rim = new (double,double)[]{(28,100),(35,90),(31,78),(38,66),(32,55),(36,PlateauEdge),(31,42),(25,ValleyEdge)};
            for(int i=1;i<rim.Length;i++)
            {
                var (a,z) = rim[i-1];
                var (b,v) = rim[i];
                cuts.Add(Polygon(1,(-a,z),(a,z),(b,v),(-b,v)));
            }
            cuts.Add(Polygon(1,(-17,0),(17,0),(0,-30)));
            MovementBlockers = cuts.AsReadOnly();
            locations = new TerrainLocations(new NavGeometry(HalfExtent,cuts.ToArray(),Revision),Supports,links);
        }

        public sealed class Ridge
        {
            public const int Faces=13;
            public readonly double X,Z,Radius,Height,Base;
            internal Ridge(double x,double z,double radius,double height,double elevation)
            { X=x; Z=z; Radius=radius; Height=height; Base=elevation; }
            public NavPoint Foot(int face)
            {
                double angle=2*Math.PI*(face%Faces)/Faces;
                double reach=Radius*(.92+.13*Math.Sin(angle*3+X)+.08*Math.Cos(angle*5+Z));
                return new NavPoint(X+Math.Cos(angle)*reach,Z+Math.Sin(angle)*reach);
            }
        }
        public IReadOnlyList<Ridge> Peaks {get;}

        public MapSupport SupportAt(NavPoint p) => locations.Owner(p);
        public double SurfaceHeight(NavPoint p) => SupportAt(p)?.HeightAt(p) ?? -20;
        public NavPoint SurfaceGradient(NavPoint p) => SupportAt(p)?.Gradient ?? default;
        public bool SupportsFootprint(NavPoint p,double r) => locations.TryLocate(p,r,out _);
        public bool SupportsSweep(NavPoint a,NavPoint b,double r) => locations.TryLocate(a,r,out var start) && locations.Traverse(start,b,r,out _);
        public bool TryLocate(NavPoint p,double r,out NavLocation l) => locations.TryLocate(p,r,out l);
        public bool IsValidLocation(NavLocation l,double r) => locations.Valid(l,r);
        public bool TryTraverse(NavLocation l,NavPoint p,double r,out NavLocation end) => locations.Traverse(l,p,r,out end);
        public bool CompatibleCombatSurface(NavLocation a,NavLocation b) => locations.Combat(a,b);

        public NavPoint Headquarters(PlayableOwner owner)
        {
            int seat=(int)owner;
            if(seat<0 || seat>=4) throw new ArgumentOutOfRangeException(nameof(owner));
            return new NavPoint(seat<2?-65:65,seat%2==0?83:62);
        }

        public TerritorySite[] Sites(PlayableProfile profile)
        {
            var sites=new List<TerritorySite>();
            void Add(PlayableBuildingKind kind,NavPoint p) => sites.Add(new TerritorySite(sites.Count+1,kind,p,profile));
            for(int i=0;i<4;i++) Add(PlayableBuildingKind.Headquarters,Headquarters((PlayableOwner)i));
            foreach(int side in new[]{-1,1})
            {
                Add(PlayableBuildingKind.Mine,new NavPoint(side*45,85));
                Add(PlayableBuildingKind.Mine,new NavPoint(side*75,14));
                Add(PlayableBuildingKind.Outpost,new NavPoint(side*49,-59));
            }
            Add(PlayableBuildingKind.Mine,new NavPoint(0,-76));
            Add(PlayableBuildingKind.RelayTower,new NavPoint(0,17));
            Add(PlayableBuildingKind.RelayTower,new NavPoint(0,-49));
            return sites.ToArray();
        }

        internal OfflineMatchConfiguration Configuration(PlayableProfile profile,int seed,OfflineParticipant[] roster,bool domination)
        {
            var starts=Enumerable.Range(0,4).Select(i=>{
                var home=Headquarters((PlayableOwner)i);
                return new OfflineStart("thermal-"+i,i+1,home,new NavPoint(home.X-Math.Sign(home.X)*12,home.Z),home.X<0?0:Math.PI);
            }).ToArray();
            var teams=roster.GroupBy(p=>p.Team).ToArray();
            var slots=OfflineStartAssignment.ResolveLobby(starts,roster,seed);
            if(teams.Length==2 && teams.All(t=>t.Count()<=2))
            {
                var random=new Random(seed);
                int firstBank=random.Next(2), firstRow=random.Next(2);
                for(int t=0;t<2;t++)
                {
                    int row=firstRow;
                    foreach(var player in teams[t])
                    {
                        slots[Array.IndexOf(roster,player)]=2*(firstBank^t)+row;
                        row^=1;
                    }
                }
            }
            var active=roster.Select((player,i)=>{
                var s=starts[slots[i]];
                return new OfflineStart(s.Id,s.SiteId,s.Position,s.ExplorerAnchor,s.Heading,player.LogicalPlayer);
            }).ToArray();
            var occupied=active.Select(s=>s.SiteId).ToHashSet();
            var sites=Sites(profile).Where(s=>s.Kind!=PlayableBuildingKind.Headquarters || occupied.Contains(s.Id)).ToArray();
            return new OfflineMatchConfiguration(profile,"native-thermal-rift-v1",Id,"thermal-banks-v1",seed,roster,
                active,sites,MovementBlockers.ToArray(),new double[active.Length,active.Length],terrain:Id,domination:domination);
        }
    }
}
