using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class RelayGroundPavingTests
{
    static readonly string[] Maps = {"MossHighland","WhiteMeridian","Foundry","AntennaCity","DeafMirror","CrimsonGrove","AiTest","ThreeCrossings","NullDock","BasaltCrown","Nereida"};

    static void CheckCaptureRims(PlayableWorld world, PlayableProfile profile)
    {
        var sites = profile.AuthoredMap.Sites(profile).Where(s => s.Kind == PlayableBuildingKind.RelayTower).ToArray();
        bool onIce = profile.AuthoredMap is NereidaMap;
        Assert.AreEqual(onIce ? 4 : 2, sites.Length);
        foreach (var site in sites)
        {
            var node = world.GraphicsRoot.Find("Relay ground " + site.Id);
            Assert.IsNotNull(node);
            var texture = (Texture2D)node.GetComponent<MeshRenderer>().sharedMaterial.GetTexture("_MainTex");
            if (onIce)
            {
                Assert.AreEqual("Nereida", texture.name);
                var plate = texture.GetPixelBilinear(.60f, .52f);
                Assert.Greater(plate.b, plate.r, "The relay on the ice uses blued steel.");
            }
            var mesh = node.GetComponent<MeshFilter>().sharedMesh;
            // Recover world-to-UV from the actual projected mesh, including its rotation.
            var vertices = mesh.vertices;
            var origin = vertices[0];
            var axisU = vertices[1] - origin;
            axisU.y = 0;
            float step = mesh.uv[1].x - mesh.uv[0].x;
            axisU /= step;
            var axisV = new Vector3(-axisU.z, 0, axisU.x);
            for (int i = 0; i < 32; i++)
            {
                double angle = i * Math.PI / 16;
                foreach (double fraction in new[]{.99, 1.01})
                {
                    double radius = profile.RelayCaptureRadius * fraction;
                    var point = new NavPoint(site.Position.X + Math.Cos(angle)*radius, site.Position.Z + Math.Sin(angle)*radius);
                    var offset = new Vector3((float)point.X-origin.x, 0, (float)point.Z-origin.z);
                    float u = Vector3.Dot(offset,axisU)/axisU.sqrMagnitude;
                    float v = Vector3.Dot(offset,axisV)/axisV.sqrMagnitude;
                    Assert.AreEqual(fraction < 1, texture.GetPixelBilinear(u,v).a >= .5f, $"paint site={site.Id} angle={i} radius={radius}");
                    var outside=GroundTrailSurfaceKind.Salt;
                    if(profile.AuthoredMap is NereidaMap shelf){
                        bool snow=Enumerable.Range(0,4).Any(q=>shelf.SnowDrifts(q).Any(drift=>drift.Contains(point)));
                        outside=snow?GroundTrailSurfaceKind.Snow:GroundTrailSurfaceKind.Hard;
                    }
                    Assert.AreEqual(fraction<1?GroundTrailSurfaceKind.Hard:outside,world.TrailSurface(point),
                        $"trail site={site.Id} angle={i} radius={radius}");
                }
            }
        }
    }

    [UnityTest]
    public IEnumerator InspectRelaySurface([ValueSource(nameof(Maps))] string mapKey)
    {
        var author = AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Spacewars.Editor.PreparedMapsAuthoring")).First(t=>t!=null);
        var p = (PlayableProfile)author.GetMethod("Profile").Invoke(null,new object[]{mapKey});
        var root = new GameObject("Relay finish inspection");
        PlayableWorld world = null;
        try
        {
            world = new PlayableWorld(root.transform,p,staged:true);
            yield return world.Preparation;
            var sites = p.AuthoredMap.Sites(p).Where(s=>s.Kind==PlayableBuildingKind.RelayTower).ToArray();
            Assert.IsNotEmpty(sites);
            bool overlay = mapKey!="NullDock" && mapKey!="BasaltCrown";
            foreach(var site in sites)
            {
                Assert.AreEqual(overlay,world.GraphicsRoot.Find("Relay ground "+site.Id)!=null);
                Assert.AreEqual(GroundTrailSurfaceKind.Hard,world.TrailSurface(site.Position));
                if(mapKey=="ThreeCrossings")
                    Assert.AreEqual(GroundTrailSurfaceKind.Soil,world.TrailSurface(new NavPoint(site.Position.X,site.Position.Z+p.RelayCaptureRadius*.7)));
            }
            if(mapKey=="WhiteMeridian" || mapKey=="Nereida")
            {
                CheckCaptureRims(world,p);
                var data=p.CopyData();
                data.relayCaptureRadius=p.RelayCaptureRadius*.5;
                var smaller=PlayableProfile.Create(data,p.AuthoredMap);
                world.Rebind(smaller);
                yield return null;
                CheckCaptureRims(world,smaller);
                world.Rebind(p);
            }
            if(mapKey=="AiTest")
            {
                var at=sites[0].Position;
                Assert.AreEqual(GroundTrailSurfaceKind.Hard,world.TrailSurface(new NavPoint(at.X+p.RelayCaptureRadius*.95,at.Z)));
                Assert.AreEqual(GroundTrailSurfaceKind.Sand,world.TrailSurface(new NavPoint(at.X+p.RelayCaptureRadius*1.05,at.Z)));
                var data=p.CopyData();data.relayCaptureRadius=p.RelayCaptureRadius*.5;
                world.Rebind(PlayableProfile.Create(data,p.AuthoredMap));
                Assert.AreEqual(GroundTrailSurfaceKind.Sand,world.TrailSurface(new NavPoint(at.X+p.RelayCaptureRadius*.75,at.Z)));
                world.Rebind(p);
            }
            string output=Environment.GetEnvironmentVariable("RELAY_PAVING_EVIDENCE");
            if(string.IsNullOrEmpty(output))yield break;
            Directory.CreateDirectory(output);
            var frame=new PlayableSnapshot(p.ProfileId,p.Revision,1,3112026,1,0,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,0,null,
                Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),default,null,activeProfile:p,publicSites:sites);
            world.UpdateMatchAnimation(frame, overview:true);
            world.RenderSites(frame);
            world.Fog.ShowPublic();
            var light=new GameObject("Relay sun");light.transform.SetParent(root.transform);
            IndustrialLightingProfile.Load(p.AuthoredMap.Id).ApplyScene(light.AddComponent<Light>());
            var camera=new GameObject("Relay camera").AddComponent<Camera>();
            camera.transform.SetParent(root.transform);camera.orthographic=true;camera.farClipPlane=900;
            NullDockArtTests.ConfigureInspectionCamera(camera,root.transform,p.AuthoredMap.Id);
            yield return null;
            var target=world.Point(sites[0].Position);
            NullDockArtTests.SaveFrame(camera,output,mapKey,target,(float)p.RelayCaptureRadius*2,new Vector3(0,90,-45));
            NullDockArtTests.SaveFrame(camera,output,mapKey+"-normal",target,(float)p.CameraOrthoSize,
                new Vector3((float)p.CameraOffsetX,(float)p.CameraHeight,(float)p.CameraOffsetZ));
            if(p.AuthoredMap is AntennaCityMap city)
            {
                var street=city.PointAt(-90,124*Math.Cos(Math.PI/6));
                NullDockArtTests.SaveFrame(camera,output,"AntennaCity-ring-road",world.Point(street),
                    18,new Vector3(0,65,-40));
            }
            if(mapKey=="ThreeCrossings")
                NullDockArtTests.SaveFrame(camera,output,"ThreeCrossings-roads",Vector3.zero,(float)p.ArenaHalfExtent,new Vector3(0,145,-1));
            File.WriteAllText(Path.Combine(output,mapKey+".txt"),p.ProfileId+" @"+p.Revision+" radius="+p.RelayCaptureRadius+" prepared="+world.PreparationCacheHit);
        }
        finally {world?.Dispose();UnityEngine.Object.Destroy(root);}
    }
}
