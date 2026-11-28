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
            material = new Material(Resources.Load<Shader>(profile.volcanicAsh ? "FoundryAsh" : "CrossingsWeather")) {name = "Crossings weather"};
            material.SetFloat("_Extent", (float)terrain.HalfExtent);
            if (profile.volcanicAsh) material.SetFloat("_FlakeRadius", profile.ashFlakeRadius);
            else material.SetFloat("_CityRain", profile.urbanRain ? 1 : 0);
            material.SetTexture("_FogMask", fog);
            if (!profile.volcanicAsh) material.SetFloat("_Salt", profile.IsMeridian ? 1 : 0);
            if (map != null || profile.IsMeridian) material.SetTexture("_Density", Resources.Load<Texture2D>("CrossingsWeatherDensity"));
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            // For mist only: ellipsoid radii and signed sample depth along the view ray.
            var volumes = new List<Vector4>();
            var indices = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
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
                // Stratification keeps gusts visible near each base at ordinary zoom.
                int cells = Mathf.CeilToInt(Mathf.Sqrt(profile.dustWisps));
                for (int i = 0; i < profile.dustWisps; i++)
                {
                    var p = new NavPoint(((i%cells + Unit())/cells*2-1)*map.HalfExtent,
                                         ((i/cells + Unit())/cells*2-1)*map.HalfExtent);
                    double height = map.SamplePresentationSurface(p).Height;
                    if (height >= 0) Quad(1, new Vector3((float)p.X, (float)height+.32f, (float)p.Z), Unit());
                }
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
            if (terrain is WhiteMeridianMap meridian)
            {
                // Align narrow ribbons with the hull, leaving the two crossings between sections clear.
                foreach (var section in meridian.Wreck)
                {
                    float width = (float)(section.MaxX - section.MinX);
                    float x = (float)(section.MinX + section.MaxX) * .5f;
                    for (int i = 0; i < profile.dustWisps; i++)
                    {
                        float z = (float)section.MinZ - (float)meridian.Scale * (1 + 4 * Unit());
                        var anchor = new Vector3(x + (Unit() - .5f) * width * .5f, .28f, z);
                        Quad(1, anchor, Unit(), new Vector4(width, 0, 0, 0));
                    }
                }
                const int slices = 5;
                for (int slice = 0; slice < slices; slice++)
                {
                    foreach (var basin in profile.basinCenters)
                    {
                        var p = meridian.Point(basin.x, basin.y);
                        var center = new Vector3((float)p.X, (float)meridian.SurfaceHeight(p) + .9f, (float)p.Z);
                        Quad(2, center, Mathf.Repeat(basin.x * .37f, 1),
                            new Vector4(5.8f, 1.15f, 3.6f, (slice + .5f) * 2 / slices - 1));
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
        public void Draw(Camera camera, double seconds, Vector3 strengths)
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
                Graphics.DrawMesh(mesh, Matrix4x4.identity, material, layer, camera, kind == 0 && farRain ? 3 : kind, properties,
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
