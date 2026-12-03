using System;
using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Spacewars.Presentation
{
    internal sealed class CrossingsWeatherField : IDisposable
    {
        readonly Mesh mesh;
        readonly bool volcanicAsh;
        readonly float rainZoomNear, rainZoomFar;
        readonly Material material;
        readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        static readonly int Clock = Shader.PropertyToID("_MatchSeconds");
        static readonly int Strength = Shader.PropertyToID("_Strength");
        static readonly int RainDetail = Shader.PropertyToID("_RainDetail");
        static readonly int Kind = Shader.PropertyToID("_Kind");
        static readonly int Center = Shader.PropertyToID("_Center");

        public CrossingsWeatherField(IPlayableTerrain terrain, CrossingsAtmosphereProfile profile, Texture fog, float maximumZoom)
        {
            var map = terrain as ThreeCrossingsMap;
            volcanicAsh = profile.volcanicAsh;
            rainZoomNear = maximumZoom*.70f;
            rainZoomFar = maximumZoom*.95f;
            material = new Material(Resources.Load<Shader>(profile.IsPolar ? "NereidaSnow" : profile.volcanicAsh ? "FoundryAsh" : "CrossingsWeather")) {name = "Crossings weather"};
            material.SetFloat("_Extent", (float)terrain.HalfExtent);
            if (profile.volcanicAsh) material.SetFloat("_FlakeRadius", profile.ashFlakeRadius);
            else if (!profile.IsPolar) material.SetFloat("_CityRain", profile.urbanRain ? 1 : 0);
            material.SetTexture("_FogMask", fog);
            if (!profile.volcanicAsh && !profile.IsPolar) material.SetFloat("_Salt", profile.IsMeridian ? 1 : 0);
            if (map != null || profile.IsMeridian) material.SetFloat("_GroundField",1);
            if (profile.IsBasalt) material.SetFloat("_BasaltAsh", 1);
            if (map != null || profile.IsMeridian || profile.IsBasalt || profile.IsPolar) material.SetTexture("_Density", Resources.Load<Texture2D>("CrossingsWeatherDensity"));
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            // For mist only: ellipsoid radii and signed sample depth along the view ray.
            var volumes = new List<Vector4>();
            var indices = new List<int>[profile.IsPolar ? 5 : 4];
            for (int i = 0; i < indices.Length; i++) indices[i] = new List<int>();
            var random = new System.Random(127);
            float Unit() => (float)random.NextDouble();

            void Quad(int kind, Vector3 anchor, float phase, Vector4 volume=default)
            {
                int first = vertices.Count;
                for (int j = 0; j < 4; j++)
                {
                    vertices.Add(anchor);
                    // A whole quad shares a seed. Corner winding determines the UV.
                    uv.Add(new Vector2(j, phase));
                    volumes.Add(volume);
                }
                var triangles = indices[kind];
                triangles.Add(first); triangles.Add(first+1); triangles.Add(first+2);
                triangles.Add(first); triangles.Add(first+2); triangles.Add(first+3);
            }

            int strips = profile.volcanicAsh ? profile.ashFlakes : profile.rainStrips;
            int farStrips = profile.volcanicAsh ? profile.farAshFlakes : profile.farRainStrips;
            for (int i = 0; i < strips; i++)
                Quad(0, new Vector3(Unit(), Unit(), Unit()), Unit(),new Vector4(0,0,0,i >= farStrips ? 1 : 0));
            indices[3].AddRange(indices[0].GetRange(0,6*Mathf.Min(farStrips,strips)));
            if (terrain is NereidaMap polar)
            {
                for (int i = 0; i < profile.stormFlakes; i++)
                    Quad(2, new Vector3(Unit(), Unit(), Unit()), Unit(),
                        new Vector4(0,0,0,i >= profile.farStormFlakes ? 1 : 0));
                indices[4].AddRange(indices[2].GetRange(0,6*Mathf.Min(profile.farStormFlakes,profile.stormFlakes)));
                // Use the lower ice polygons even where the upper bridge is also walkable.
                // Water holes and deck edges remain the actual map geometry.
                foreach (var support in polar.VisibleSupports)
                {
                    if (support.SurfaceId != "ice") continue;
                    var polygon = support.Bounds.Footprint;
                    for (int layer = 0; layer < 3; layer++)
                    {
                        int first = vertices.Count;
                        foreach (var point in polygon.Vertices)
                        {
                            vertices.Add(new Vector3((float)point.X,.14f+.19f*layer,(float)point.Z));
                            uv.Add(new Vector2(0,layer*.5f));
                            volumes.Add(Vector4.zero);
                        }
                        foreach (int index in polygon.Triangles) indices[1].Add(first + index);
                    }
                }
            }
            if (terrain is FoundryMap foundry && profile.volcanicAsh)
            {
                var surface = FoundrySurfaceProfile.Load();
                foreach (var channel in foundry.Lava)
                {
                    float height = FoundryFissureMesh.Level(foundry, channel, surface);
                    for (int i = 0; i < profile.dustWisps; i++)
                    {
                        var point = new NavPoint(channel.MinX + Unit() * (channel.MaxX - channel.MinX),
                            channel.MinZ + Unit() * (channel.MaxZ - channel.MinZ));
                        if (channel.Contains(point))
                            Quad(1, new Vector3((float)point.X, height, (float)point.Z), Unit(), new Vector4(Unit(), Unit(), Unit(), 0));
                    }
                }
            }
            if (map != null)
            {
                // Leave the channel clear. The weight tapers on approach to either bank.
                float bank = (float)map.RiverHalfWidth;
                float extent = (float)map.HalfExtent;
                foreach (int side in new[] { -1, 1 })
                    GroundField(1, side*bank, side*extent, -extent, extent, (x,z) =>
                        ((float)map.SamplePresentationSurface(new NavPoint(x,z)).Height,
                         Mathf.SmoothStep(0,1,(Mathf.Abs(x)-bank)/5f)));
                // Slices follow the viewing ray through real 3D banks. Each sample
                // depth-tests against bridges and actors without a camera depth copy.
                var plumes = new List<(Vector3 center, Vector3 radii, float phase)>();
                foreach (var water in map.Water)
                {
                    float length = (float)(water.MaxZ-water.MinZ);
                    int rows = Mathf.Max(1, Mathf.CeilToInt(length/6f));
                    for (int row=0; row<rows; row++)
                    {
                        float z = (float)water.MinZ + (row+.5f)*length/rows;
                        for (int side=-1; side<=1; side+=2)
                        {
                            float x = side*(float)map.RiverHalfWidth*(.19f+.34f*Unit());
                            var point = new NavPoint(x,z);
                            if (!water.Contains(point)) continue;
                            float height = 1.6f+1.35f*Unit();
                            var center = new Vector3(x, height*.87f-(float)map.WaterDepth,z);
                            var radii = new Vector3(4.3f+2.1f*Unit(),height,Mathf.Min(length*.46f,4.8f+2.6f*Unit()));
                            plumes.Add((center,radii,Unit()));
                        }
                    }
                }
                const int slices = 5;
                for (int slice=0; slice<slices; slice++)
                {
                    float depth = (slice+.5f)*2/slices-1;
                    foreach (var plume in plumes)
                        Quad(2,plume.center,plume.phase,new Vector4(plume.radii.x,plume.radii.y,plume.radii.z,depth));
                }
            }
            if (terrain is BasaltCrownMap basalt)
            {
                // Shared terrain-following layers carry continuous world-space density.
                // Adjacent cells share vertices so the wind never restarts at a mesh edge.
                int cells = profile.weatherGridCells;
                int stride = cells + 1;
                for (int layer = 0; layer < 4; layer++)
                {
                    int first = vertices.Count;
                    for (int row = 0; row <= cells; row++)
                    for (int col = 0; col <= cells; col++)
                    {
                        float x = Mathf.Lerp(-(float)basalt.HalfExtent, (float)basalt.HalfExtent, col/(float)cells);
                        float z = Mathf.Lerp(-48, 48, row/(float)cells);
                        float floor = (float)basalt.SurfaceHeight(new NavPoint(x,z));
                        float distance = float.PositiveInfinity;
                        foreach (var ridge in basalt.Solids)
                        {
                            if (double.IsNaN(ridge.Top)) continue;
                            float dx = Mathf.Max(0, Mathf.Max((float)ridge.MinX-x, x-(float)ridge.MaxX));
                            float dz = Mathf.Max(0, Mathf.Max((float)ridge.MinZ-z, z-(float)ridge.MaxZ));
                            distance = Mathf.Min(distance, dx*dx + dz*dz);
                        }
                        float foothill = Mathf.Exp(-distance / 135f) / (1 + floor * 1.8f);
                        vertices.Add(new Vector3(x, floor + .20f + layer*.35f, z));
                        uv.Add(new Vector2(foothill, layer/3f));
                        volumes.Add(Vector4.zero);
                    }
                    for (int row = 0; row < cells; row++)
                    for (int col = 0; col < cells; col++)
                    {
                        int a = first + row*stride + col;
                        for (int kind = 1; kind <= 2; kind++)
                        {
                            var tris = indices[kind];
                            tris.Add(a); tris.Add(a+stride); tris.Add(a+1);
                            tris.Add(a+1); tris.Add(a+stride); tris.Add(a+stride+1);
                        }
                    }
                }
            }
            if (terrain is WhiteMeridianMap meridian)
            {
                float scale = (float)meridian.Scale;
                GroundField(1,-60*scale,70*scale,-29*scale,31*scale,(x,z) =>
                {
                    float plume = 0;
                    foreach (var hull in meridian.Wreck)
                    {
                        float start = (float)hull.MinX;
                        float travel = Mathf.Max(0,x-(float)hull.MaxX);
                        float ridge = (float)hull.MinZ-2*scale + (x-start)*.19f;
                        float crosswind = (z-ridge)/(scale*4+travel*.22f);
                        float density = Mathf.Exp(-crosswind*crosswind-travel/(14*scale));
                        plume = Mathf.Max(plume,density*Mathf.SmoothStep(0,1,(x-start+5*scale)/(6*scale)));
                    }
                    return ((float)meridian.SurfaceHeight(new NavPoint(x,z)),plume);
                });
                GroundField(2,-48*scale,48*scale,31*scale,70*scale,(x,z) =>
                {
                    float floor = (float)meridian.SurfaceHeight(new NavPoint(x,z));
                    float basin = (z/scale-51-3*Mathf.Sin(x/(16*scale)))/9;
                    float weight = Mathf.Exp(-basin*basin)/(1+floor*floor);
                    weight *= Mathf.SmoothStep(0,1,(47-Mathf.Abs(x/scale))/12);
                    return (floor,weight);
                });
            }

            void GroundField(int kind,float x0,float x1,float z0,float z1,
                Func<float,float,(float floor,float weight)> sample)
            {
                int cols = Mathf.CeilToInt(Mathf.Abs(x1-x0)/3);
                int rows = Mathf.CeilToInt((z1-z0)/3);
                int layers = map != null ? 1 : 3;
                for (int layer=0;layer<layers;layer++)
                {
                    int first=vertices.Count;
                    for (int row=0;row<=rows;row++)
                    for (int col=0;col<=cols;col++)
                    {
                        float x=Mathf.Lerp(x0,x1,col/(float)cols);
                        float z=Mathf.Lerp(z0,z1,row/(float)rows);
                        var surface=sample(x,z);
                        float height = map != null ? .08f : .24f+layer*.34f;
                        vertices.Add(new Vector3(x,surface.floor+height,z));
                        uv.Add(new Vector2(surface.weight,layer*.5f));
                        volumes.Add(Vector4.zero);
                        if (row==rows || col==cols) continue;
                        int a=first+row*(cols+1)+col, b=a+cols+1;
                        var tris=indices[kind];
                        tris.Add(a); tris.Add(b); tris.Add(a+1);
                        tris.Add(a+1); tris.Add(b); tris.Add(b+1);
                    }
                }
            }
            mesh = new Mesh {name = "Crossings weather layers", subMeshCount = indices.Length};
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetUVs(1, volumes);
            for (int kind=0; kind<indices.Length; kind++) mesh.SetTriangles(indices[kind],kind,false);
            mesh.bounds = new Bounds(Vector3.zero,Vector3.one*(float)(2*terrain.HalfExtent+80));
            mesh.UploadMeshData(true);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public void RevealForInspection() => material.SetTexture("_FogMask", Texture2D.blackTexture);
#endif
        public void Draw(Camera camera, double seconds, Vector3 strengths, PolarSnowfall snow)
        {
            if (!camera || !camera.enabled) return;
            properties.SetFloat(Clock, (float)seconds);
            if (volcanicAsh) properties.SetFloat("_WindStrength", strengths.y);
            bool farRain = camera.orthographicSize >= rainZoomFar;
            if (strengths.x > .001f || volcanicAsh && strengths.y > .001f)
            {
                var ray = camera.ViewportPointToRay(new Vector3(.5f,.5f,0));
                var center = ray.origin + ray.direction * (-ray.origin.y / ray.direction.y);
                properties.SetFloat(RainDetail, 1-Mathf.InverseLerp(rainZoomNear,rainZoomFar,camera.orthographicSize));
                properties.SetVector(Center, new Vector4(center.x,center.z,camera.orthographicSize,camera.aspect));
            }
            int layer = camera.cullingMask == -1 ? 0 : FirstLayer(camera.cullingMask);
            for (int kind=0; kind<3; kind++)
            {
                if (strengths[kind] <= .001f) continue;
                properties.SetFloat(Kind, kind);
                properties.SetFloat(Strength, strengths[kind]);
                int submesh = kind == 0 && farRain ? 3 : kind;
                if (kind == 0 && snow != PolarSnowfall.Light)
                    submesh = farRain ? 4 : 2;
                properties.SetFloat("_SnowMode", (int)snow);
                Graphics.DrawMesh(mesh, Matrix4x4.identity, material, layer, camera, submesh, properties,
                    ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
            }
        }

        static int FirstLayer(int mask)
        {
            for (int layer=0; layer<32; layer++)
                if ((mask & (1<<layer)) != 0) return layer;
            return 0;
        }
        public void Dispose() { UnityEngine.Object.Destroy(mesh); UnityEngine.Object.Destroy(material); }
    }
}
