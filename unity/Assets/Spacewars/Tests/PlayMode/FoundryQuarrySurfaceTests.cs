using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Tests.PlayMode
{
    public sealed class FoundryQuarrySurfaceTests
    {
        [TestCase(1d)] [TestCase(1.5d)]
        public void ActualFoundationFootprintsAreHardAndOpenQuarryIsSoft(double scale)
        {
            var map=new FoundryMap(new FoundryProfileData{scale=scale});
            var p=PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            var art=FoundrySurfaceProfile.Load();var root=new GameObject("Foundry pad material boundary");
            var world=new PlayableWorld(root.transform,p);
            {
                try
                {
                    var sites=map.Sites(p);Assert.AreEqual(24,sites.Length);
                    foreach(var site in sites)
                    {
                        if(site.Kind==PlayableBuildingKind.Mine)continue;
                        var pad=FoundryTerrainMesh.SitePad(site,p,art);
                        Assert.AreEqual(GroundTrailSurfaceKind.Hard,world.TrailSurface(site.Position));
                        foreach(var corner in pad.Footprint.Vertices)
                        {
                            var inside=new NavPoint(corner.X*.99+site.Position.X*.01,corner.Z*.99+site.Position.Z*.01);
                            Assert.AreEqual(GroundTrailSurfaceKind.Hard,world.TrailSurface(inside),"Every static foundation corner remains hard");
                        }
                    }
                    foreach(var q in new[]{map.Point(17,0),map.Point(65,80),map.Point(77,13),map.Point(0,116)})
                        Assert.AreEqual(GroundTrailSurfaceKind.Slag,world.TrailSurface(q),"Open supported quarry ground accepts impressions");
                    foreach(var rock in map.Solids)
                        Assert.AreEqual(GroundTrailSurfaceKind.Hard,world.TrailSurface(rock.Footprint.Vertices[0]));
                    var homePads=root.GetComponentsInChildren<MeshRenderer>().Where(r=>r.name.StartsWith("Hexagonal steel home ")).ToArray();
                    var yards=root.GetComponentsInChildren<MeshFilter>().Where(f=>f.name.StartsWith("Steel mine work yard ")).ToArray();
                    Assert.IsEmpty(yards,"Mine yards are supplied by the shared live apron renderer");
                    Assert.AreEqual(6,homePads.Length);Assert.IsEmpty(root.GetComponentsInChildren<Collider>());
                    foreach(var pad in homePads){var block=new MaterialPropertyBlock();pad.GetPropertyBlock(block);Assert.AreEqual(1,block.GetVector("_FoundryPadBounds").w);Assert.AreEqual(1,pad.sharedMaterial.GetVector("_FoundrySteel").x);}
                }
                finally{world.Dispose();UnityEngine.Object.DestroyImmediate(root);}
            }
        }
        [Test]
        public void MineUsesSharedApronInFogDuringCaptureAndWhenOccupied()
        {
            var p=FoundryGreybox.LoadProfile();var root=new GameObject("Foundry mine yard lifecycle");var world=new PlayableWorld(root.transform,p);
            try
            {
                var map=(FoundryMap)p.AuthoredMap;
                var site=map.Sites(p).First(s=>s.Kind==PlayableBuildingKind.Mine);
                PlayableSnapshot Frame(long tick,bool occupied)=>new PlayableSnapshot(p.ProfileId,p.Revision,1,7,tick,tick,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),
                    occupied?new[]{new PlayableBuildingSnapshot(site.Id,PlayableOwner.Player,site.Kind,site.Position,250,1,0,0,default,site.Id,0,phase:ConstructionPhase.Ready)}:Array.Empty<PlayableBuildingSnapshot>(),
                    Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,
                    new[]{new TerritorySiteSnapshot(site,PlayableOwner.Player,PlayableOwner.Player,occupied?1:.6,false,occupied?site.Id:0,occupied)});
                var hidden=new PlayableSnapshot(p.ProfileId,p.Revision,1,7,0,0,RuntimeStatus.Running,false,
                    PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),
                    Array.Empty<PlayableProjectileSnapshot>(),null,null,publicSites:new[]{site});
                world.RenderSites(hidden);

                var pad=root.GetComponentsInChildren<Transform>().Single(t=>t.name=="Site pad "+site.Id+":0");
                var technical=pad.Find("Technical apron").GetComponent<MeshFilter>();var capture=pad.Find("Capture").GetComponent<MeshFilter>();
                Assert.Greater(technical.sharedMesh.vertexCount,0);
                var deck=technical.GetComponent<Renderer>();
                Assert.AreSame(world.Fog.Texture,deck.sharedMaterial.GetTexture("_FogMask"));
                Assert.IsFalse(deck.sharedMaterial.HasProperty("_FogLimit"),"Public pads use the full terrain fog mask");
                Assert.Zero(capture.sharedMesh.vertexCount);
                Assert.AreEqual(GroundTrailSurfaceKind.Hard,world.TrailSurface(site.Position));
                var outside=technical.transform.TransformPoint(technical.sharedMesh.bounds.max+Vector3.right*.2f);
                Assert.AreEqual(GroundTrailSurfaceKind.Slag,world.TrailSurface(new NavPoint(outside.x,outside.z)));
                world.RenderSites(Frame(1,false));
                Assert.Greater(technical.sharedMesh.vertexCount,0);
                Assert.Greater(capture.sharedMesh.vertexCount,0,"Capture progress must remain visible");
                Assert.AreSame(world.Fog.Texture,capture.GetComponent<Renderer>().sharedMaterial.GetTexture("_FogMask"));
                world.Fog.ShowPublic();
                world.InspectionReveal();
                CaptureMinePad(root.transform,world.Point(site.Position));
                world.RenderSites(Frame(2,true));Assert.Zero(capture.sharedMesh.vertexCount,"Completed mine has no permanent colored square");
                Assert.Greater(technical.sharedMesh.vertexCount,0);
            }
            finally{world.Dispose();UnityEngine.Object.DestroyImmediate(root);}
        }
        [Test]
        public void PreparedFoundryRestoresTerrainWithoutTheOldMineYards()
        {
            var previous=PreparedMapCache.DirectoryOverride;
            string directory=Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../.local/foundry-standard-mine-pads/cache",Guid.NewGuid().ToString("N")));
            PreparedMapCache.DirectoryOverride=directory;
            var profile=FoundryGreybox.LoadProfile();
            try
            {
                for(int pass=0;pass<2;pass++)
                {
                    var host=new GameObject("Foundry cache check");
                    try
                    {
                        using var world=new PlayableWorld(host.transform,profile);
                        Assert.AreEqual(pass==1,world.PreparationCacheHit);
                        Assert.IsFalse(host.GetComponentsInChildren<MeshFilter>().Any(
                            filter=>filter.name.StartsWith("Steel mine work yard ")));
                    }
                    finally{UnityEngine.Object.DestroyImmediate(host);}
                }
            }
            finally{PreparedMapCache.DirectoryOverride=previous;}
        }

        private static void CaptureMinePad(Transform host,Vector3 center)
        {
            var light=new GameObject("Mine pad light").AddComponent<Light>();
            light.transform.SetParent(host,false);
            IndustrialLightingProfile.Load("foundry").ApplyScene(light);
            var camera=new GameObject("Mine pad camera").AddComponent<Camera>();
            camera.transform.SetParent(host,false);
            camera.orthographic=true;camera.orthographicSize=5;
            camera.transform.position=center+new Vector3(8,14,-9);camera.transform.LookAt(center);
            var target=new RenderTexture(800,600,24);
            var previous=RenderTexture.active;
            var pixels=new Texture2D(800,600,TextureFormat.RGB24,false);
            try
            {
                camera.targetTexture=target;
                camera.Render();
                RenderTexture.active=target;
                pixels.ReadPixels(new Rect(0,0,800,600),0,0);pixels.Apply();
                string directory=Path.GetFullPath(Path.Combine(Application.dataPath,"../../.local/foundry-standard-mine-pads"));
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory,"mine-during-capture.png"),pixels.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture=null;
                RenderTexture.active=previous;
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
        [Test]
        public void CrossingAFoundationClipsImpressionsAndRetainsHeightAndLifetime()
        {
            bool old=NativeGraphicsSettings.GroundTrailsEnabled;NativeGraphicsSettings.GroundTrailsEnabled=true;
            var p=FoundryGreybox.LoadProfile();var root=new GameObject("Foundry actual trail clipping");var world=new PlayableWorld(root.transform,p);
            try
            {
                world.InspectionReveal();
                var facts=new[]{new PlayableGroundTrail(new NavPoint(-52,106),new NavPoint(-52,90),-Math.PI/2,0,3,PlayableEntityKind.Tank),new PlayableGroundTrail(new NavPoint(-37,106),new NavPoint(-37,90),-Math.PI/2,0,3,PlayableEntityKind.Explorer)};
                PlayableSnapshot Frame(long tick)=>new PlayableSnapshot(p.ProfileId,p.Revision,1,7,tick,tick,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,groundTrails:facts);
                world.RenderGroundTrails(Frame(5));Assert.Greater(world.GroundTrailQuadCount,0);
                var filter=root.GetComponentsInChildren<MeshFilter>().Single(f=>f.name=="Ground vehicle trails");
                foreach(var v in filter.sharedMesh.vertices)
                {
                    var q=new NavPoint(v.x,v.z);Assert.AreEqual(GroundTrailSurfaceKind.Slag,world.TrailSurface(q),"No impression crosses steel, concrete or rock");
                    Assert.That(v.y,Is.EqualTo(p.AuthoredMap.SurfaceHeight(q)+.012).Within(.0001));
                }
                var channels=new System.Collections.Generic.List<Vector4>();filter.sharedMesh.GetUVs(1,channels);
                CollectionAssert.AreEquivalent(new[]{0f,1f},channels.Select(c=>c.y).Distinct());
                world.RenderGroundTrails(Frame(3+p.GroundTrailLifetimeTicks));Assert.Zero(world.GroundTrailQuadCount);
            }
            finally{world.Dispose();UnityEngine.Object.DestroyImmediate(root);NativeGraphicsSettings.GroundTrailsEnabled=old;}
        }
    }
}
