using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableWorld
    {
        const float RiftRoadHalfWidth = 2.3f;
        const float RiftRoadShoulder = .9f;
        const float RiftRoadJointPitch = 3.8f;
        Texture2D riftRoadMask;

        // Centre lines on the east bank. The service road mirrors across the pass.
        static readonly RiftRoadSegment[] FullBankRoads = BuildRiftRoadSegments(true);
        static readonly RiftRoadSegment[] SoloBankRoads = BuildRiftRoadSegments(false);

        readonly struct RiftRoadSegment
        {
            public readonly Vector2 Start, Direction, Min, Max;
            public readonly float Length, Run;
            public RiftRoadSegment(Vector2 a, Vector2 b, float run)
            {
                Start = a;
                Length = Vector2.Distance(a, b);
                Direction = (b-a)/Length;
                Run = run;
                var margin = Vector2.one * (RiftRoadHalfWidth + RiftRoadShoulder);
                Min = Vector2.Min(a,b) - margin;
                Max = Vector2.Max(a,b) + margin;
            }

            public float DistanceSquared(Vector2 point, out float along, out float across)
            {
                var delta = point - Start;
                along = Mathf.Clamp(Vector2.Dot(delta,Direction),0,Length);
                across = Direction.x*delta.y - Direction.y*delta.x;
                return (delta-Direction*along).sqrMagnitude;
            }
        }

        static RiftRoadSegment[] BuildRiftRoadSegments(bool rearYard)
        {
            var segments = new List<RiftRoadSegment>();
            void Road(params Vector2[] knots)
            {
                Vector2 previous = knots[0];
                float run = 0;
                void Line(Vector2 to)
                {
                    if ((to-previous).sqrMagnitude < .00001f) return;
                    var segment = new RiftRoadSegment(previous,to,run);
                    segments.Add(segment);
                    previous = to;
                    run += segment.Length;
                }
                for (int i=1;i<knots.Length-1;i++)
                {
                    Vector2 corner=knots[i], incoming=corner-knots[i-1], outgoing=knots[i+1]-corner;
                    float radius=Mathf.Min(4, .45f*Mathf.Min(incoming.magnitude,outgoing.magnitude));
                    var start=corner-incoming.normalized*radius;
                    var end=corner+outgoing.normalized*radius;
                    Line(start);
                    for (int j=1;j<=6;j++)
                    {
                        float t=j/6f;
                        Line(Vector2.Lerp(Vector2.Lerp(start,corner,t),Vector2.Lerp(corner,end,t),t));
                    }
                }
                Line(knots[knots.Length-1]);
            }

            var highway=new List<Vector2>();
            if(rearYard)
            {
                highway.AddRange(new Vector2[]{new(45,85),new(56,83),new(74,83),new(80,79)});
                Road(new(65,62),new(80,62));
            }
            else highway.AddRange(new Vector2[]{new(65,62),new(80,62)});
            highway.AddRange(new Vector2[]{new(80,56),new(74,51),new(65,49),new(65,23),new(61,18),
                new(45,21),new(33,18),new(24,17),new(0,17)});
            Road(highway.ToArray());
            Road(new(61,18),new(68,6),new(68,-18),new(58,-29),new(40,-36),new(19,-40),new(0,-40));
            Road(new(68,6),new(75,5));
            Road(new(68,-18),new(75,-24),new(70,-40),new(57,-52),new(57,-68),new(46,-72),
                new(29,-72.5f),new(13,-72.5f),new(0,-72));
            Road(new(57,-52),new(54,-47));
            Road(new(0,-40),new(0,-49));
            return segments.ToArray();
        }

        internal static bool ThermalRoadAt(ThermalRiftMap map,NavPoint point)
        {
            var p = new Vector2((float)System.Math.Abs(point.X),(float)point.Z);
            foreach (var segment in map.HasRearYard(point.X) ? FullBankRoads : SoloBankRoads)
                if (p.x>=segment.Min.x && p.x<=segment.Max.x && p.y>=segment.Min.y && p.y<=segment.Max.y &&
                    segment.DistanceSquared(p,out _,out _) <= RiftRoadHalfWidth*RiftRoadHalfWidth) return true;
            return false;
        }

        // Paint directly onto the terrain so the same ribbon follows every grade and all junctions.
        // R = distance to the centre line, GB = longitudinal joint phase, A = signed side.
        static Texture2D MakeRiftRoadMask(ThermalRiftMap map)
        {
            const int size=1024;
            int half=size/2;
            float metresPerPixel=2*(float)map.HalfExtent/size, reach=RiftRoadHalfWidth+RiftRoadShoulder;
            var pixels=new Color32[size*size];
            var nearest=new float[size*size];
            System.Array.Fill(nearest,float.PositiveInfinity);
            foreach (int side in new[]{-1,1})
            foreach (var segment in map.HasRearYard(side) ? FullBankRoads : SoloBankRoads)
            {
                int x0=Mathf.Clamp(Mathf.FloorToInt(segment.Min.x/metresPerPixel),0,half-1);
                int x1=Mathf.Clamp(Mathf.CeilToInt(segment.Max.x/metresPerPixel),0,half-1);
                int z0=Mathf.Clamp(Mathf.FloorToInt((segment.Min.y+(float)map.HalfExtent)/metresPerPixel),0,size-1);
                int z1=Mathf.Clamp(Mathf.CeilToInt((segment.Max.y+(float)map.HalfExtent)/metresPerPixel),0,size-1);
                for (int z=z0;z<=z1;z++) for (int x=x0;x<=x1;x++)
                {
                    var point=new Vector2((x+.5f)*metresPerPixel,(z+.5f)*metresPerPixel-(float)map.HalfExtent);
                    float d2=segment.DistanceSquared(point,out float along,out float across);
                    int index=z*size+(side<0 ? half-1-x : half+x);
                    if (d2>=nearest[index] || d2>=reach*reach) continue;
                    nearest[index]=d2;
                    float phase=(segment.Run+along)*(2*Mathf.PI/RiftRoadJointPitch);
                    Color32 c=new Color(1-Mathf.Sqrt(d2)/reach,.5f+.5f*Mathf.Cos(phase),
                        .5f+.5f*Mathf.Sin(phase),.5f+.5f*Mathf.Clamp(across/reach,-1,1));
                    pixels[index]=c;
                }
            }
            var texture=new Texture2D(size,size,TextureFormat.RGBA32,false,true)
                {name="Thermal Rift road coverage",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            texture.SetPixels32(pixels);
            texture.Apply(false);
            return texture;
        }

        static Vector2 RiftYardHalf(TerritorySite site, PlayableProfile profile)
        {
            var half=PolarSiteYard.YardHalfSize(site,profile);
            // The paired headquarters stand 21 m apart. Leave a snow joint between their yards.
            if (site.Kind==PlayableBuildingKind.Headquarters) half.y=Mathf.Min(half.y,10.25f);
            return half;
        }

        static NavObstacle RiftYardFootprint(TerritorySite site,PlayableProfile profile)
        {
            var half=RiftYardHalf(site,profile);
            return new NavObstacle(new NavPolygon(System.Array.ConvertAll(PolarSiteYard.YardCorners(PolarSiteYard.YardCut(site.Kind)),
                p=>new NavPoint(site.Position.X+p.x*half.x,site.Position.Z+p.y*half.y))));
        }

        void CreateRiftYards(ThermalRiftMap map)
        {
            var meshes=new Dictionary<PlayableBuildingKind,Mesh>();
            foreach (var site in map.PavedSites(profile))
            {
                if (site.Kind==PlayableBuildingKind.RelayTower) continue;
                if (!meshes.TryGetValue(site.Kind,out var mesh))
                {
                    mesh=PolarSiteYard.YardOutline(PolarSiteYard.YardCut(site.Kind));
                    int role=site.Kind==PlayableBuildingKind.Headquarters?8:site.Kind==PlayableBuildingKind.Outpost?9:10;
                    var roles=new Vector2[mesh.vertexCount];
                    System.Array.Fill(roles,new Vector2(-role,0));
                    mesh.uv2=roles;
                    meshes.Add(site.Kind,mesh);
                    terrainMeshes.Add(mesh);
                }
                var node=new GameObject("Polar yard "+site.Id);
                node.layer=presentationLayer;
                node.transform.SetParent(root,false);
                var p=site.Position;
                var half=RiftYardHalf(site,profile);
                node.transform.localPosition=new Vector3((float)p.X,(float)map.SurfaceHeight(p)+ConstructionApronMesh.YardSlab,(float)p.Z);
                node.transform.localScale=new Vector3(half.x,1,half.y);
                node.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=node.AddComponent<MeshRenderer>();
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.sharedMaterial=cityMaterial;
            }
        }
    }
}
