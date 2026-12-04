using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableWorld
    {
        static readonly Color RiftSnow = new Color(.95f,.97f,.99f);
        static readonly Color RiftShade = new Color(.73f,.80f,.88f);
        static readonly Color RiftRock = new Color(.28f,.32f,.38f);
        static readonly Color RiftCopper = new Color(.78f,.37f,.19f);
        static readonly Color RiftSteel = new Color(.28f,.34f,.38f);

        static readonly Vector4 ThawedSoil=new Vector4(43.5f,-82,11,12);
        internal static bool OnThawedSoil(NavPoint p)
        {
            double x=(System.Math.Abs(p.X)-ThawedSoil.x)/ThawedSoil.z,z=(p.Z-ThawedSoil.y)/ThawedSoil.w;
            return x*x+z*z<=.84*.84;
        }
        void BindRiftSurface()
        {
            cityMaterial.SetTexture("_RoadMask",riftRoadMask);
            cityMaterial.SetVector("_PolarRoadWidths",new Vector4(RiftRoadHalfWidth,RiftRoadHalfWidth+RiftRoadShoulder,0,0));
            cityMaterial.SetVector("_ThawedSoil",ThawedSoil);
            foreach(string suffix in new[]{"","B","C"}){
                string variant=suffix==""?"":"-"+suffix.ToLowerInvariant();
                cityMaterial.SetTexture("_Earth"+suffix,Resources.Load<Texture2D>("Environment/NaturalFrontier/Earth"+variant));
            }
        }

        void CreateThermalRift(ThermalRiftMap map)
        {
            cityMaterial=new Material(Resources.Load<Shader>("ThermalRiftSurface")){name="Thermal Rift snow, stone and copper"};
            cityMaterial.SetTexture("_FogMask",Fog.Texture);
            riftRoadMask=MakeRiftRoadMask((float)map.HalfExtent);
            BindRiftSurface();
            cityMaterial.SetVector("_FogBounds",new Vector4((float)map.HalfExtent,(float)map.HalfExtent,0,0));
            cityMaterial.SetColor("_FogColor",new Color((float)profile.FogTintR,(float)profile.FogTintG,(float)profile.FogTintB));
            foreach(string suffix in new[]{"","B","C"})
            {
                string variant=suffix.Length==0?"":"-"+suffix.ToLowerInvariant();
                cityMaterial.SetTexture("_Stone"+suffix,Resources.Load<Texture2D>("Environment/NaturalFrontier/Rock"+variant));
            }
            var terrain=new CityMesh();
            terrain.FlatRect(new Vector3(0,-29,0),360,360,new Color(.27f,.42f,.54f),4);
            foreach(var land in map.Supports)
            {
                var surface=land.Id=="shoulder"
                    ? TerrainMesh.ErodedRock(land.Bounds,-28,land.Height,.85f,out _,subdivisions:1)
                    : TerrainMesh.Prism(land.Bounds,-28,land.Height,land.HeightAt);
                terrain.Add(surface,
                    land.Id=="plateau"?RiftSnow:land.Id=="descent"?Color.Lerp(RiftSnow,RiftShade,.5f):RiftShade,0);
            }
            foreach(var land in map.Supports)
            {
                var outline=land.Bounds.Footprint.Vertices;
                for(int edge=0;edge<outline.Count;edge++)
                {
                    var a=outline[edge];var b=outline[(edge+1)%outline.Count];
                    // Deposit ice only on faces exposed to the chasm, below their walkable edge.
                    if(a.X*b.X<=0 || System.Math.Abs(a.X)>40 || System.Math.Abs(b.X)>40 || a.Z<ThermalRiftMap.ValleyEdge || b.Z<ThermalRiftMap.ValleyEdge || a.Z==b.Z)continue;
                    var outside=new NavPoint((a.X+b.X)*.5-System.Math.Sign(a.X)*.05,(a.Z+b.Z)*.5);
                    if(map.SupportAt(outside)==null)RiftCliff(terrain,land,a,b);
                }
            }
            CreateRiftYards(map);
            RiftSnowShelf(terrain,map);
            EmitCityMesh(terrain,"Снежные полки и серпантин");
            foreach(var plates in map.SlateOutcrops) EmitCityDetail("Сланцевый уступ",lod=>RiftSlate(plates,lod));
            EmitCityDetail("Западный турбинный зал",lod=>RiftStation(lod,-1));
            EmitCityDetail("Восточный турбинный зал",lod=>RiftStation(lod,1));
            EmitCityDetail("Теплообменный корпус",RiftHall);
        }

        static void RiftCliff(CityMesh mesh,MapSupport land,NavPoint a,NavPoint b)
        {
            var start=new Vector3((float)a.X,(float)land.HeightAt(a),(float)a.Z);
            var end=new Vector3((float)b.X,(float)land.HeightAt(b),(float)b.Z);
            var outward=Vector3.left*Mathf.Sign(start.x);
            int steps=Mathf.CeilToInt(Vector3.Distance(start,end)/2);
            Vector3 Ledge(int i,int band)
            {
                var lip=Vector3.Lerp(start,end,(float)i/steps);
                float ripple=Mathf.PerlinNoise(lip.x*.43f+band*4,lip.z*.28f);
                return lip+outward*(band==0?.04f:(.5f+ripple*2)*band*.65f)
                    +Vector3.down*(band==0?.08f:band*(1.9f+ripple*2.8f));
            }
            for(int i=0;i<steps;i++)for(int band=0;band<4;band++)
            {
                var p=Ledge(i,band);var q=Ledge(i+1,band);
                var r=Ledge(i+1,band+1);var t=Ledge(i,band+1);
                var color=band==0?RiftSnow:Color.Lerp(new Color(.25f,.40f,.48f),new Color(.44f,.78f,.85f),
                    Mathf.PerlinNoise(p.x*.2f,p.z*.24f)*(.95f-band*.12f));
                var normal=Vector3.Cross(q-p,t-p).normalized;
                if(Vector3.Dot(normal,outward)<0)normal=-normal;
                mesh.Quad(p,q,r,t,normal,color,2);
            }
        }

        // Extend the lip over the void so open snow and staggered shelves break the outer silhouette.
        static void RiftSnowShelf(CityMesh mesh,ThermalRiftMap map)
        {
            var corners=new[]{new Vector2(-28,100),new Vector2(-100,100),new Vector2(-100,-100),
                new Vector2(100,-100),new Vector2(100,100),new Vector2(28,100)};
            Vector3 lastInner=default,lastLip=default,lastBottom=default;
            for(int edge=1;edge<corners.Length;edge++)
            {
                var a=corners[edge-1];var b=corners[edge];var along=(b-a).normalized;
                var outward=new Vector2(along.y,-along.x);
                int spans=Mathf.CeilToInt(Vector2.Distance(a,b)/4);
                for(int i=edge==1?0:1;i<=spans;i++)
                {
                    var q=Vector2.Lerp(a,b,(float)i/spans);
                    var normal=outward;
                    if(i==spans && edge+1<corners.Length)
                    {
                        var next=(corners[edge+1]-b).normalized;
                        normal+=new Vector2(next.y,-next.x);
                    }
                    float wave=Mathf.PerlinNoise(q.x*.072f+15,q.y*.068f+13);
                    float reach=2+6*wave+1.6f*Mathf.Sin(q.x*.21f+q.y*.18f);
                    if(edge==1)reach*=Mathf.Min(1,Vector2.Distance(q,a)/8);
                    if(edge==corners.Length-1)reach*=Mathf.Min(1,Vector2.Distance(q,b)/8);
                    var inside=q-normal*.05f;
                    var support=map.SupportAt(new NavPoint(inside.x,inside.y));
                    float y=support==null?(float)ThermalRiftMap.Summit:(float)support.HeightAt(new NavPoint(inside.x,inside.y));
                    var inner=new Vector3(q.x,y,q.y);
                    var lip=inner+new Vector3(normal.x*reach,-.14f,normal.y*reach);
                    var bottom=lip+new Vector3(-normal.x,-29-y,-normal.y);
                    if(edge>1||i>0)
                    {
                        mesh.Quad(lastInner,inner,lip,lastLip,Vector3.up,RiftSnow,0);
                        var wallNormal=Vector3.Cross(Vector3.up,lip-lastLip).normalized;
                        mesh.Quad(lastLip,lip,bottom,lastBottom,wallNormal,RiftShade,0);
                    }
                    lastInner=inner;lastLip=lip;lastBottom=bottom;
                }
            }
        }

        static CityMesh RiftSlate(System.Collections.Generic.IReadOnlyList<NavObstacle> plates,int lod)
        {
            var mesh=new CityMesh();
            var shale=new Color(.32f,.36f,.39f);
            var cleft=new Color(.23f,.31f,.34f);
            var shelf=new Color(.56f,.59f,.61f);
            float crest=0;
            foreach(var plate in plates)crest=Mathf.Max(crest,(float)(plate.Top-plate.Bottom));
            foreach(var plate in plates)
            {
                var outline=plate.Footprint.Vertices;
                Vector3 centre=Vector3.zero;
                foreach(var p in outline)centre+=new Vector3((float)p.X,0,(float)p.Z);
                centre/=outline.Count;
                float height=(float)(plate.Top-plate.Bottom);
                var foot=new Vector3[outline.Count];
                var lip=new Vector3[outline.Count];
                var bed=new Vector3[outline.Count];
                var crown=new Vector3[outline.Count];
                var snow=new Vector3[outline.Count];
                float dip=Mathf.Sin(centre.x+centre.z)*.045f;
                for(int i=0;i<outline.Count;i++)
                {
                    var p=outline[i];
                    var radial=new Vector3((float)p.X-centre.x,0,(float)p.Z-centre.z);
                    float chip=Mathf.PerlinNoise((float)p.X*.46f+112,(float)p.Z*.46f+209);
                    foot[i]=centre+radial+Vector3.up*(float)plate.Bottom;
                    // The upper bedding plane is continuous across the joint faces.
                    // Expose the lower shelf on one flank, tapering it to a hairline on the other.
                    float exposure=Mathf.Clamp01(.4f+.14f*radial.x+.10f*radial.z+chip*.35f);
                    lip[i]=foot[i]-radial*.018f+Vector3.up*(height*(.26f+.17f*chip));
                    bed[i]=lip[i]-radial*(.015f+exposure*.23f)+Vector3.up*(height*.034f);
                    crown[i]=centre+radial*.91f+Vector3.up*((float)plate.Top-height*.09f+
                        Mathf.Clamp(radial.x*dip-radial.z*.025f,-height*.1f,height*.09f));
                    snow[i]=crown[i]-radial*.062f+Vector3.up*(height*(.035f+.06f*chip));
                }
                for(int i=0;i<outline.Count;i++)
                {
                    int next=(i+1)%outline.Count;
                    void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color tint)
                    {
                        var normal=Vector3.Cross(d-a,b-a).normalized;
                        mesh.Quad(a,b,c,d,normal,tint,-2);
                    }
                    if(lod<2)
                    {
                        Face(foot[i],foot[next],lip[next],lip[i],cleft);
                        Face(lip[i],lip[next],bed[next],bed[i],shelf);
                    }
                    else Face(foot[i],foot[next],bed[next],bed[i],cleft);
                    if(lod==0)
                    {
                        var mid=Vector3.Lerp(bed[i],crown[i],.51f);
                        var end=Vector3.Lerp(bed[next],crown[next],.51f);
                        Face(bed[i],bed[next],end,mid,new Color(.38f,.46f,.47f));
                        Face(mid,end,crown[next],crown[i],shale);
                    }
                    else Face(bed[i],bed[next],crown[next],crown[i],shale);
                    var rim=Color.Lerp(shelf,RiftShade,Mathf.PerlinNoise(crown[i].x*.19f+97,crown[i].z*.23f+211));
                    Face(crown[i],crown[next],snow[next],snow[i],rim);
                }
                // Wind leaves exposed stone on low shelves beside the snowy upper blocks.
                int capRole=height<crest*.68f?-3:-1;
                var indices=plate.Footprint.Triangles;
                for(int t=0;t<indices.Count;t+=3)
                {
                    var a=snow[indices[t]];var b=snow[indices[t+1]];var c=snow[indices[t+2]];
                    mesh.Triangle(a,b,c,Vector3.Cross(c-a,b-a).normalized,RiftSnow,capRole);
                }
            }
            return mesh;
        }

        // Cylinders share a single batch per LOD. Radial tessellation falls with projected size.
        static void RiftTube(CityMesh mesh,Vector3 a,Vector3 b,float radius,Color color,int facets)
        {
            var axis=(b-a).normalized;
            var u=Vector3.Cross(axis,Mathf.Abs(axis.y)>.9f?Vector3.right:Vector3.up).normalized;
            var v=Vector3.Cross(axis,u);
            Vector3 Edge(int i)
            {
                float t=2*Mathf.PI*i/facets;
                return radius*(u*Mathf.Cos(t)+v*Mathf.Sin(t));
            }
            for(int i=0;i<facets;i++)
            {
                var p=Edge(i);var q=Edge(i+1);
                mesh.Quad(a+p,a+q,b+q,b+p,(p+q).normalized,color,2);
                mesh.Triangle(a,a+p,a+q,-axis,color,2);
                mesh.Triangle(b,b+p,b+q,axis,color,2);
            }
        }

        static CityMesh RiftHall(int lod)
        {
            var mesh=new CityMesh();
            float depth=(float)ThermalRiftMap.HallHalfDepth;
            var eaves=Vector3.up*(float)ThermalRiftMap.HallEaves;
            var crown=eaves+Vector3.up*(float)ThermalRiftMap.HallRoofRise;
            var edge=Vector3.forward*depth;
            var spine=ThermalRiftMap.HallSpine;
            for(int i=1;i<spine.Count;i++)
            {
                var a=new Vector3((float)spine[i-1].X,0,(float)spine[i-1].Z);
                var b=new Vector3((float)spine[i].X,0,(float)spine[i].Z);
                var wallNormal=Vector3.Cross(b-a,Vector3.up).normalized;
                foreach(int side in new[]{-1,1})
                {
                    var offset=edge*side;
                    mesh.Quad(a+offset,b+offset,b+offset+eaves,a+offset+eaves,wallNormal*side,RiftSteel,1);
                    mesh.Quad(a+offset+eaves,b+offset+eaves,b+crown,a+crown,
                        Vector3.up,RiftSnow,0);
                    if(lod<2)
                    {
                        var sill=offset+Vector3.up*2.15f+wallNormal*(side*.04f);
                        mesh.Quad(a+sill,b+sill,b+sill+Vector3.up*.45f,a+sill+Vector3.up*.45f,
                            wallNormal*side,RiftCopper,1);
                    }
                }
                if(i==1 || i==spine.Count-1)
                {
                    var end=i==1?a:b;
                    var normal=i==1?Vector3.left:Vector3.right;
                    mesh.Quad(end-edge,end+edge,end+edge+eaves,end-edge+eaves,normal,RiftSteel,1);
                    mesh.Triangle(end-edge+eaves,end+edge+eaves,end+crown,normal,RiftSnow,0);
                }
                if(lod==0)
                {
                    var vent=(a+b)*.5f+eaves;
                    mesh.Box(vent+Vector3.up*.8f,new Vector3(3,.8f,2),RiftSteel,1);
                    for(int slat=-1;slat<=1;slat++)
                        mesh.Box(vent+new Vector3(slat*.8f,1.24f,0),new Vector3(.3f,.1f,1.7f),RiftCopper,1);
                }
            }
            return mesh;
        }

        static CityMesh RiftStation(int lod,int side)
        {
            var mesh=new CityMesh();
            int facets=lod==0?20:lod==1?12:6;
            float inner=(float)ThermalRiftMap.StationInnerX;
            float width=(float)ThermalRiftMap.StationWidth;
            mesh.Box(new Vector3(side*(inner+width*.5f),.2f,(float)ThermalRiftMap.StationZ),
                new Vector3(width,.4f,(float)ThermalRiftMap.StationDepth),RiftSteel,1);
            float x=side*(inner+4);
            mesh.Box(new Vector3(x,1.35f,-83),new Vector3(6,2.4f,9),RiftSteel,2);
            RiftTube(mesh,new Vector3(x,2.45f,-87),new Vector3(x,2.45f,-79),2.95f,RiftCopper,facets);
            // Silver expansion rings across the copper vault and the two well heads.
            for(int i=0;i<(lod==2?2:5);i++)
            {
                float z=-86+i*(lod==2?6:1.55f);
                RiftTube(mesh,new Vector3(x,2.45f,z),new Vector3(x,2.45f,z+.14f),3.01f,RiftShade,facets);
            }
            RiftTube(mesh,new Vector3(x,1.65f,-79),new Vector3(x,1.65f,-76),.67f,RiftSteel,facets);
            RiftTube(mesh,new Vector3(x,.3f,-76),new Vector3(x,2.1f,-76),.9f,RiftCopper,facets);
            // A wind-bent steam column above each well. The shader fades the edges and animates the vapour.
            Vector3 centre=new Vector3(x,2.2f,-76);
            for(int face=0;face<facets;face++)
            {
                float a=face*2*Mathf.PI/facets, b=(face+1)*2*Mathf.PI/facets;
                var u=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                var v=new Vector3(Mathf.Cos(b),0,Mathf.Sin(b));
                var top=centre+new Vector3(1.3f,5.5f,.5f);
                mesh.Quad(centre+u*.36f,centre+v*.36f,top+v*1.35f,top+u*1.35f,
                    (u+v).normalized,RiftSnow,5);
            }
            if(side<0)
            {
                float annex=-(inner+10);
                mesh.Box(new Vector3(annex,1.75f,-82),new Vector3(4,3.5f,8),new Color(.92f,.61f,.22f),2);
                mesh.Box(new Vector3(annex,3.55f,-82),new Vector3(4.3f,.28f,8.3f),RiftSnow,0);
                mesh.Box(new Vector3(annex,2.1f,-77.92f),new Vector3(2.8f,.55f,.15f),new Color(.55f,.87f,.95f),3);
            }
            return mesh;
        }
    }
}
