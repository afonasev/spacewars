using System;
using System.Collections.Generic;
using System.Linq;

namespace Spacewars.Simulation
{
    [Flags]
    public enum ThermalRearYards { None=0, West=1, East=2, Both=West|East }

    public sealed class ThermalRiftMap : IBoundedSupportTerrain, INavArrivalPointTerrain
    {
        public const string DisplayName = "Термальный разлом (4)";
        public const double Summit = 8;
        public const double ValleyEdge = 100d/3;
        public const double RampLength = 20;
        public const double RampFootZ = ValleyEdge-10;
        public const double PlateauEdge = RampFootZ+RampLength;
        // Widths measured across the former 40 m entrance and its flared foot.
        const double RampAxis = 65, WidthScale = .8;
        public const double RampInner = RampAxis-20*WidthScale, RampOuter = RampAxis+20*WidthScale;
        const double RampToeInner = RampAxis+(PassMouth-RampAxis)*WidthScale;
        const double RampToeOuter = RampAxis+(100-RampAxis)*WidthScale;
        const double RampBendInner = RampAxis+((36+PassMouth)/2-RampAxis)*WidthScale;
        const double RampBendZ = RampFootZ+RampLength/2;
        public const double StationInnerX = 37, StationWidth = 13, StationZ = -82, StationDepth = 14;
        public const double PassFloor = -1.5;
        const double PassCenterZ = 17, PocketEnd = 8;
        const double PocketHalfWidth = 8, ThroatHalfWidth = 4, MouthHalfWidth = 6;
        public const double PassFoot = 16, PassMouth = 33;
        const double YardRimX = 29, YardRimZ = 4, PassLowerCutZ = 8;
        const double RearStartZ = 83;
        const double NorthOutpostX = 43, NorthOutpostZ = 10.5;
        // Centreline of the transverse hall, mirrored across the southern road.
        public static IReadOnlyList<NavPoint> HallSpine { get; } = Array.AsReadOnly(new[]{
            new NavPoint(-25,-67),new NavPoint(-14,-62),new NavPoint(0,-60),
            new NavPoint(14,-62),new NavPoint(25,-67)});
        public const double HallHalfDepth = 3, HallEaves = 3.5, HallRoofRise = .65;
        public string Id => "thermal-rift-v1";
        public const int PreviousHeadquartersRevision = 11;
        public int Revision { get; }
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

        static NavObstacle RoundedShoulder(int side,params (double x,double z)[] corners)
        {
            var outline=new List<NavPoint>();
            for(int i=0;i<corners.Length;i++)
            {
                var corner=corners[i];
                (double x,double z) Tangent((double x,double z) neighbour)
                {
                    double dx=neighbour.x-corner.x, dz=neighbour.z-corner.z;
                    double distance=Math.Sqrt(dx*dx+dz*dz);
                    double t=Math.Min(.44,3.8/distance);
                    return (corner.x+dx*t,corner.z+dz*t);
                }
                var start=Tangent(corners[(i+corners.Length-1)%corners.Length]);
                var end=Tangent(corners[(i+1)%corners.Length]);
                for(int sample=0;sample<=5;sample++)
                {
                    double t=sample/5d, u=1-t;
                    outline.Add(new NavPoint(side*(u*u*start.x+2*u*t*corner.x+t*t*end.x),
                        u*u*start.z+2*u*t*corner.z+t*t*end.z));
                }
            }
            return new NavObstacle(new NavPolygon(outline));
        }

        // Sections are shared by the rendered terrain, the ground solver and the void boundaries.
        static (double x,double south,double north,double height) PassSection(double x)
        {
            const double throatStart=18, throatEnd=26;
            double pocketBlend=Math.Max(0,(throatStart-x)/(throatStart-PocketEnd));
            double mouthBlend=Math.Max(0,(x-throatEnd)/(PassMouth-throatEnd));
            double halfWidth=ThroatHalfWidth+(PocketHalfWidth-ThroatHalfWidth)*pocketBlend
                +(MouthHalfWidth-ThroatHalfWidth)*mouthBlend;
            double t=Math.Max(0,(x-PassFoot)/(PassMouth-PassFoot));
            double blend=t*t*(3-2*t);
            return (x,PassCenterZ-halfWidth,PassCenterZ+halfWidth,PassFloor*(1-blend));
        }

        static readonly (double x,double south,double north,double height)[] PassSections =
            new[]{PocketEnd,PassFoot,18,24.5,26,30,PassMouth}.Select(PassSection).ToArray();

        public ThermalRearYards RearYards {get; private set;}=ThermalRearYards.Both;

        // Only presentation depends on the occupied rear starts. All layouts share terrain and navigation.
        public ThermalRiftMap WithRearYards(ThermalRearYards yards)
        {
            if(yards==RearYards)return this;
            var copy=(ThermalRiftMap)MemberwiseClone();
            copy.RearYards=yards;
            return copy;
        }

        public bool HasRearYard(double x)=>(RearYards & (x<0 ? ThermalRearYards.West : ThermalRearYards.East))!=0;

        public IEnumerable<TerritorySite> PavedSites(PlayableProfile profile)=>Sites(profile).Where(site=>
            site.Kind!=PlayableBuildingKind.Headquarters || site.Position.Z!=RearStartZ ||
            HasRearYard(site.Position.X));

        static (int bank,int row) DrawBanks(int seed)
        {
            var random=new Random(seed);
            return (random.Next(2),random.Next(2));
        }

        public static ThermalRearYards RearYardsForTeams(IEnumerable<int> teams,int seed)
        {
            var sizes=teams.GroupBy(t=>t).Select(g=>g.Count()).ToArray();
            if(sizes.Length!=2 || sizes.Any(n=>n>2))return ThermalRearYards.Both;
            var first=DrawBanks(seed).bank;
            var result=ThermalRearYards.None;
            for(int t=0;t<sizes.Length;t++)
                if(sizes[t]==2)result|=(first^t)==0 ? ThermalRearYards.West : ThermalRearYards.East;
            return result;
        }

        public ThermalRiftMap(bool previousHeadquarters = false)
        {
            Revision = previousHeadquarters ? PreviousHeadquartersRevision : PreviousHeadquartersRevision + 1;
            var land = new List<MapSupport>();
            var links = new List<NavSurfaceTransition>();
            void Join(string a,string b) => links.Add(new NavSurfaceTransition(a+"~"+b,a,b));
            var solids = new List<NavObstacle>();
            foreach(int side in new[]{-1,1})
            {
                string bank = side < 0 ? "west" : "east";
                var upper = Polygon(side,(28,100),(35,90),(31,78),(38,66),(32,55),(36,PlateauEdge),(100,PlateauEdge),(100,100));
                var lower = Polygon(side,(PassMouth,ValleyEdge),(36,RampFootZ),(100,RampFootZ),(100,-100),(0,-100),
                    (0,-30),(25,0),(YardRimX,1.5),(YardRimX,YardRimZ),(PassMouth,PassLowerCutZ));
                land.Add(new MapSupport("station",lower,false,surfaceId:bank+"-station"));
                void Shoulder(string name,NavObstacle footprint)
                {
                    const double cap=Summit+1;
                    land.Add(new MapSupport("shoulder",footprint,false,cap,surfaceId:bank+"-"+name));
                    solids.Add(new NavObstacle(footprint.Footprint,-28,cap));
                }
                Shoulder("inner-bluff",RoundedShoulder(side,(36,PlateauEdge+4),(PassMouth,ValleyEdge),(36,RampFootZ),
                    (36+(RampToeInner-36)/.56,RampFootZ),(RampBendInner,RampBendZ),(RampInner,PlateauEdge-4),(RampInner,PlateauEdge+4)));
                Shoulder("outer-bluff",RoundedShoulder(side,(RampOuter,PlateauEdge+4),(RampOuter,PlateauEdge-4),(RampToeOuter,RampBendZ),
                    (RampToeOuter-3.8,RampFootZ),(100,RampFootZ),(100,PlateauEdge+4)));
                land.Add(new MapSupport("plateau",upper,false,Summit,surfaceId:bank+"-plateau"));

                var sections=new (double z,double inner,double height)[]{
                    (RampFootZ,36,0),(RampFootZ+2,35.4,.4),(RampBendZ,PassMouth,Summit/2),
                    (PlateauEdge-2,35.4,Summit-.4),(PlateauEdge,36,Summit)};
                string previous=bank+"-station";
                for(int i=1;i<sections.Length;i++)
                {
                    var a=sections[i-1];var b=sections[i];
                    var strip=Polygon(side,(a.inner,a.z),(100,a.z),(100,b.z),(b.inner,b.z));
                    string id=bank+"-descent-"+i;
                    land.Add(new MapSupport("descent",strip,false,a.height,new NavPoint(0,(b.height-a.height)/(b.z-a.z)),
                        new NavPoint(0,a.z),id));
                    Join(previous,id);
                    previous=id;
                }
                Join(previous,bank+"-plateau");

                previous="relay-pass";
                for(int i=1;i<PassSections.Length;i++)
                {
                    var a=PassSections[i-1];var b=PassSections[i];
                    var strip=Polygon(side,(a.x,a.north),(b.x,b.north),(b.x,b.south),(a.x,a.south));
                    string id=bank+"-pass-ramp-"+i;
                    land.Add(new MapSupport("pass-ramp",strip,false,a.height,new NavPoint(side*(b.height-a.height)/(b.x-a.x),0),
                        new NavPoint(side*a.x,0),id));
                    Join(previous,id);
                    previous=id;
                }
                Join(previous,bank+"-station");
            }
            land.Add(new MapSupport("pass",Polygon(1,(-PocketEnd,PassCenterZ-PocketHalfWidth),(PocketEnd,PassCenterZ-PocketHalfWidth),
                (PocketEnd,PassCenterZ+PocketHalfWidth),(-PocketEnd,PassCenterZ+PocketHalfWidth)),false,PassFloor,surfaceId:"relay-pass"));
            Join("west-station","east-station");
            Supports = land.AsReadOnly();
            // The halls occupy the same foundation as their visible architecture.
            foreach(int side in new[]{-1,1})
            {
                double outer=StationInnerX+StationWidth;
                double north=StationZ+StationDepth/2, south=StationZ-StationDepth/2;
                var pad=Polygon(side,(StationInnerX,north),(outer,north),(outer,south),(StationInnerX,south));
                solids.Add(new NavObstacle(pad.Footprint,0,5.5));
            }
            for(int i=1;i<HallSpine.Count;i++)
            {
                var a=HallSpine[i-1];
                var b=HallSpine[i];
                var footprint=Polygon(1,(a.X,a.Z-HallHalfDepth),(b.X,b.Z-HallHalfDepth),
                    (b.X,b.Z+HallHalfDepth),(a.X,a.Z+HallHalfDepth));
                solids.Add(new NavObstacle(footprint.Footprint,0,HallEaves+HallRoofRise));
            }
            SlateOutcrops=CreateSlateOutcrops();
            foreach(var group in SlateOutcrops) solids.AddRange(group);
            Solids=solids.AsReadOnly();
            var cuts=new List<NavObstacle>(solids);
            var rim = new (double,double)[]{(28,100),(35,90),(31,78),(38,66),(32,55),(36,PlateauEdge),(PassMouth,ValleyEdge)};
            for(int i=1;i<rim.Length;i++)
            {
                var (a,z) = rim[i-1];
                var (b,v) = rim[i];
                cuts.Add(Polygon(1,(-a,z),(a,z),(b,v),(-b,v)));
            }
            // Cut the void beside each strip. Across-width cuts would seal a throat
            // when the contour turns back out towards the relay or the bank.
            void CutPassEdges(int side,double x0,double south0,double north0,double x1,double south1,double north1)
            {
                cuts.Add(Polygon(side,(x0,north0),(x1,north1),(x1,ValleyEdge),(x0,ValleyEdge)));
                cuts.Add(Polygon(side,(x0,PassLowerCutZ),(x1,PassLowerCutZ),(x1,south1),(x0,south0)));
            }
            var pocket=PassSections[0];
            CutPassEdges(1,-pocket.x,pocket.south,pocket.north,pocket.x,pocket.south,pocket.north);
            foreach(int side in new[]{-1,1})
                for(int i=1;i<PassSections.Length;i++)
                {
                    var a=PassSections[i-1];var b=PassSections[i];
                    CutPassEdges(side,a.x,a.south,a.north,b.x,b.south,b.north);
                }
            cuts.Add(Polygon(1,(-PassMouth,PassLowerCutZ),(PassMouth,PassLowerCutZ),(YardRimX,YardRimZ),(-YardRimX,YardRimZ)));
            cuts.Add(Polygon(1,(-YardRimX,YardRimZ),(YardRimX,YardRimZ),(YardRimX,1.5),(-YardRimX,1.5)));
            cuts.Add(Polygon(1,(-YardRimX,1.5),(YardRimX,1.5),(25,0),(-25,0)));
            cuts.Add(Polygon(1,(-25,0),(25,0),(0,-30)));
            MovementBlockers = cuts.AsReadOnly();
            locations = new TerrainLocations(new NavGeometry(HalfExtent,cuts.ToArray(),Revision),Supports,links);
        }

        // A group shares one LOD. Each plate has its own solid and leaves the snow between groups open.
        public IReadOnlyList<IReadOnlyList<NavObstacle>> SlateOutcrops {get;}

        enum SlabEnd { Chisel, Notch, Shoulder, Wedge }

        static IReadOnlyList<IReadOnlyList<NavObstacle>> CreateSlateOutcrops()
        {
            // Endpoints follow each individual plate's long axis in map metres.
            // Overlapping footprints expose steps while keeping their collision at all LODs.
            NavObstacle Slab(double x0,double z0,double x1,double z1,double width,double rise,SlabEnd end)
            {
                double dx=x1-x0,dz=z1-z0;
                double halfWidth=width/(2*Math.Sqrt(dx*dx+dz*dz));
                NavPoint P(double along,double across)=>new NavPoint(
                    x0+dx*along-dz*halfWidth*across,z0+dz*along+dx*halfWidth*across);
                NavPoint[] outline;
                switch(end)
                {
                    case SlabEnd.Notch:
                        outline=new[]{P(0,-.52),P(.18,-.96),P(.62,-1),P(.63,-.44),P(.94,-.38),
                            P(1,.12),P(.91,.70),P(.40,.98),P(.35,.68),P(.04,.75)};
                        break;
                    case SlabEnd.Shoulder:
                        outline=new[]{P(0,-.14),P(.16,-.86),P(.36,-.97),P(.42,-.50),P(.87,-.59),
                            P(1,.03),P(.89,.76),P(.67,.70),P(.58,1),P(.12,.80)};
                        break;
                    case SlabEnd.Wedge:
                        outline=new[]{P(0,-.68),P(.30,-.91),P(.73,-.60),P(1,-.28),P(.88,.16),
                            P(.65,.23),P(.58,.68),P(.14,1),P(.03,.61)};
                        break;
                    default:
                        outline=new[]{P(0,-.48),P(.09,-.91),P(.71,-.79),P(.80,-.48),P(.96,-.45),
                            P(1,.51),P(.77,.94),P(.27,.81),P(.24,.51),P(.02,.46)};
                        break;
                }
                double ground=(z0+z1)*.5>PlateauEdge?Summit:0;
                return new NavObstacle(new NavPolygon(outline),ground-.12,ground+rise);
            }

            var groups=new List<IReadOnlyList<NavObstacle>>();
            void Group(params NavObstacle[] plates)=>groups.Add(Array.AsReadOnly(plates));
            const SlabEnd chisel=SlabEnd.Chisel, notch=SlabEnd.Notch, shoulder=SlabEnd.Shoulder, wedge=SlabEnd.Wedge;

            // West bank. The two outcrops beside the bases open in opposite directions.
            Group(Slab(-96,-95,-91,-77,8,.82,notch),Slab(-91,-87,-98,-81,7,1.58,wedge),
                Slab(-94,-86,-92,-73,6,2.52,shoulder));
            Group(Slab(-97,-62,-95,-37,9,1.42,chisel),Slab(-98,-54,-90,-39,8,2.94,notch),
                Slab(-96,-49,-100,-33,5,.75,wedge));
            Group(Slab(-98,-21,-90,-9,9,1.13,shoulder),Slab(-96,-23,-95,-12,6,2.30,chisel),
                Slab(-94,-11,-91,-2,7,.64,notch));
            Group(Slab(-99,5,-96,15,7,.69,chisel),Slab(-95,8,-99,16,5.5,1.72,wedge));
            Group(Slab(-96,45,-87,53,8,.85,shoulder),Slab(-97,46,-94,60,8.5,2.64,notch),
                Slab(-94,56,-89,64,6,1.55,chisel));
            Group(Slab(-97,73,-91,89,9,.83,chisel),Slab(-89,77,-98,88,9,1.79,shoulder),
                Slab(-97,84,-91,95,8,3.04,notch));

            // East bank. Broad shelves alternate with short crosswise noses.
            Group(Slab(98,-92,95,-72,8,1.36,shoulder),Slab(97,-84,90,-71,7,2.78,wedge),
                Slab(95,-77,98,-65,6,.86,notch));
            Group(Slab(95,-51,92,-35,7,.71,chisel),Slab(90,-46,98,-38,7.5,2.20,notch),
                Slab(95,-39,94,-29,6,1.34,wedge));
            Group(Slab(98,-19,94,4,8,1.38,notch),Slab(90,-11,98,1,8.5,2.90,chisel),
                Slab(97,-2,95,12,6,.80,shoulder));
            Group(Slab(96,46,91,62,8,1.03,wedge),Slab(89,52,98,58,8,2.42,shoulder));
            Group(Slab(94,74,98,92,9,.79,notch),Slab(97,77,89,86,8,1.75,chisel),
                Slab(91,83,94,96,7.5,2.86,wedge));

            // North rims run behind the bases, clear of the road and construction pads.
            Group(Slab(-89,100,-69,99,5.5,.72,wedge),Slab(-80,98,-67,102,5.8,2.11,shoulder),
                Slab(-84,101,-78,97,5,1.34,chisel));
            Group(Slab(-51,99,-36,101,5.5,1.77,notch),Slab(-44,101,-32,98,5.6,.68,chisel));
            Group(Slab(34,99,51,100,6,.75,chisel),Slab(42,101,55,98,5.5,1.98,wedge),
                Slab(38,101,44,97,5.5,1.29,shoulder));
            Group(Slab(67,100,84,98,6,.82,shoulder),Slab(71,98,82,102,6,2.28,notch),
                Slab(81,100,92,99,5.5,1.43,chisel));

            // South rim. Long runs of exposed bedding link the oblique snow-capped blocks.
            Group(Slab(-86,-98,-65,-96,8,1.25,shoulder),Slab(-77,-100,-64,-92,8,2.85,chisel),
                Slab(-69,-96,-57,-99,6,.73,wedge));
            Group(Slab(-41,-97,-26,-99,7,1.97,wedge),Slab(-32,-100,-20,-93,7,1.21,notch),
                Slab(-27,-97,-17,-98,6,.62,chisel));
            Group(Slab(-3,-96,18,-98,9,.79,notch),Slab(8,-100,20,-92,8,1.86,chisel),
                Slab(12,-96,28,-98,7,3.02,shoulder));
            Group(Slab(42,-98,63,-96,7,1.60,chisel),Slab(58,-93,69,-100,8,2.72,notch),
                Slab(62,-98,77,-96,7,.74,wedge));
            return groups.AsReadOnly();
        }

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
            return new NavPoint(seat<2?-65:65,seat%2==0?RearStartZ:62);
        }

        public TerritorySite[] Sites(PlayableProfile profile)
        {
            var sites=new List<TerritorySite>();
            void Add(PlayableBuildingKind kind,NavPoint p,double phase=0) => sites.Add(new TerritorySite(sites.Count+1,kind,p,profile,phase));
            for(int i=0;i<4;i++)
                Add(PlayableBuildingKind.Headquarters,Headquarters((PlayableOwner)i),
                    Revision > PreviousHeadquartersRevision && i >= 2 ? Math.PI/5 : 0);
            foreach(int side in new[]{-1,1})
            {
                Add(PlayableBuildingKind.Mine,new NavPoint(side*45,85));
                Add(PlayableBuildingKind.Mine,new NavPoint(side*75,5));
                Add(PlayableBuildingKind.Outpost,new NavPoint(side*54,-47));
            }
            Add(PlayableBuildingKind.Mine,new NavPoint(0,-49));
            Add(PlayableBuildingKind.RelayTower,new NavPoint(0,17));
            Add(PlayableBuildingKind.RelayTower,new NavPoint(0,-76));
            // Append to keep existing capture-site IDs stable.
            foreach(int side in new[]{-1,1})
            {
                var yard=new NavPoint(side*NorthOutpostX,NorthOutpostZ);
                double heading=side<0 ? Math.PI/6 : 5*Math.PI/6;
                sites.Add(new TerritorySite(sites.Count+1,PlayableBuildingKind.Outpost,yard,profile,heading));
            }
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
                var (firstBank,firstRow)=DrawBanks(seed);
                for(int t=0;t<2;t++)
                {
                    // The second row is the lower start, next to the descent.
                    int row=teams[t].Count()==1 ? 1 : firstRow;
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
