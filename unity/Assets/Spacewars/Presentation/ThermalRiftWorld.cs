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

        void CreateThermalRift(ThermalRiftMap map)
        {
            cityMaterial=new Material(Resources.Load<Shader>("ThermalRiftSurface")){name="Thermal Rift snow, stone and copper"};
            cityMaterial.SetTexture("_FogMask",Fog.Texture);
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
                terrain.Add(TerrainMesh.Prism(land.Bounds,-28,land.Height,land.HeightAt),
                    land.Id=="plateau"?RiftSnow:land.Id=="descent"?Color.Lerp(RiftSnow,RiftShade,.5f):RiftShade,0);
            }
            foreach(var peak in map.Peaks) RiftPeak(terrain,peak);
            foreach(var land in map.Supports)
            {
                var outline=land.Bounds.Footprint.Vertices;
                for(int edge=0;edge<outline.Count;edge++)
                {
                    var a=outline[edge];var b=outline[(edge+1)%outline.Count];
                    // Deposit ice only on faces exposed to the chasm, below their walkable edge.
                    if(a.X*b.X<=0 || System.Math.Abs(a.X)>40 || System.Math.Abs(b.X)>40 || a.Z<ThermalRiftMap.ValleyEdge || b.Z<ThermalRiftMap.ValleyEdge || a.Z==b.Z)continue;
                    RiftCliff(terrain,land,a,b);
                }
            }
            foreach(int side in new[]{-1,1})
            {
                foreach(var road in RiftRoads) for(int i=0;i<road.Length-1;i++)
                {
                    Vector3 a=RoadPoint(map,road[i],side), b=RoadPoint(map,road[i+1],side);
                    terrain.Strip(a,b,4.6f,new Color(.56f,.62f,.66f),1);
                    terrain.Strip(a+Vector3.up*.015f,b+Vector3.up*.015f,3.8f,new Color(.42f,.48f,.53f),1);
                    Vector3 normal=new Vector3(b.z-a.z,0,a.x-b.x).normalized;
                    for(float dist=2;dist<Vector3.Distance(a,b);dist+=5)
                    {
                        var marker=Vector3.MoveTowards(a,b,dist)+normal*2.12f+Vector3.up*.11f;
                        terrain.Box(marker,new Vector3(.26f,.19f,.44f),new Color(.98f,.7f,.28f),3);
                    }
                }
            }
            EmitCityMesh(terrain,"Снежные полки и серпантин");
            EmitCityDetail("Геотермальная лаборатория",RiftStation);
        }

        // Every bend that crosses a slope boundary includes a vertex on that boundary.
        static readonly Vector2[][] RiftRoads={
            new[]{
                new Vector2(47,89),new Vector2(78,89),new Vector2(80,82),new Vector2(80,63),
                new Vector2(84,56),new Vector2(78,(float)ThermalRiftMap.PlateauEdge),
                new Vector2(66,46),new Vector2(63,44),new Vector2(75,40),new Vector2(78,38),
                new Vector2(66,(float)ThermalRiftMap.ValleyEdge),new Vector2(59,25),new Vector2(61,14),
                new Vector2(68,6),new Vector2(68,-18),new Vector2(58,-29),new Vector2(40,-36),
                new Vector2(19,-40),new Vector2(0,-40)
            },
            new[]{
                new Vector2(68,-18),new Vector2(75,-24),new Vector2(70,-40),
                new Vector2(57,-52),new Vector2(57,-68),new Vector2(46,-74),
                new Vector2(22,-72),new Vector2(9,-67),new Vector2(0,-67)
            }
        };
        static Vector3 RoadPoint(ThermalRiftMap map,Vector2 point,int side)
        {
            var p=new NavPoint(point.x*side,point.y);
            return new Vector3((float)p.X,(float)map.SurfaceHeight(p)+.095f,(float)p.Z);
        }

        internal static bool ThermalRoadAt(NavPoint point)
        {
            var p=new Vector2((float)System.Math.Abs(point.X),(float)point.Z);
            foreach(var road in RiftRoads) for(int i=1;i<road.Length;i++)
            {
                var a=road[i-1];var v=road[i]-a;
                var closest=a+v*Mathf.Clamp01(Vector2.Dot(p-a,v)/v.sqrMagnitude);
                if((p-closest).sqrMagnitude<=2.3f*2.3f) return true;
            }
            return false;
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

        static void RiftPeak(CityMesh mesh,ThermalRiftMap.Ridge peak)
        {
            const int faces=ThermalRiftMap.Ridge.Faces;
            float x=(float)peak.X,z=(float)peak.Z,baseY=(float)peak.Base,height=(float)peak.Height;
            Vector3 Vertex(int i,int ring)
            {
                float angle=(i%faces)*Mathf.PI*2/faces;
                float scale=ring==0?1: ring==1?.72f:ring==2?.39f:ring==3?.17f:0;
                float wave=Mathf.PerlinNoise(x*.21f+Mathf.Cos(angle)*3,z*.16f+Mathf.Sin(angle)*3);
                float y=ring==0?-1:ring==4?height:height*(ring*.24f+.19f*(wave-.5f));
                var foot=peak.Foot(i);
                return new Vector3(x+((float)foot.X-x)*scale+ring*.52f,
                    baseY+y,z+((float)foot.Z-z)*scale-ring*.43f);
            }
            void Face(Vector3 a,Vector3 b,Vector3 c,int ring)
            {
                var n=Vector3.Cross(b-a,c-a).normalized;
                if(n.y<0)n=-n;
                var color=ring>=2||n.y>.69f?RiftSnow:Color.Lerp(RiftRock,RiftShade,Mathf.Clamp01(n.y*.9f));
                mesh.Triangle(a,b,c,n,color,ring>=2?0:2);
            }
            for(int ring=0;ring<4;ring++) for(int i=0;i<faces;i++)
            {
                var a=Vertex(i,ring);var b=Vertex(i+1,ring);var c=Vertex(i+1,ring+1);var d=Vertex(i,ring+1);
                Face(a,b,c,ring);
                if(ring<3)Face(a,c,d,ring);
            }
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

        static CityMesh RiftStation(int lod)
        {
            var mesh=new CityMesh();
            int facets=lod==0?20:lod==1?12:6;
            mesh.Box(new Vector3(-33.5f,.2f,-82),new Vector3(21,.4f,14),RiftSteel,1);
            foreach(float x in new[]{-39f,-31f})
            {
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
            }
            mesh.Box(new Vector3(-25.5f,1.75f,-82),new Vector3(4,3.5f,8),new Color(.92f,.61f,.22f),2);
            mesh.Box(new Vector3(-25.5f,3.55f,-82),new Vector3(4.3f,.28f,8.3f),RiftSnow,0);
            mesh.Box(new Vector3(-25.5f,2.1f,-77.92f),new Vector3(2.8f,.55f,.15f),new Color(.55f,.87f,.95f),3);
            return mesh;
        }
    }
}
