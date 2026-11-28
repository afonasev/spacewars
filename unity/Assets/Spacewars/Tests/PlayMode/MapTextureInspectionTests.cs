using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class MapTextureInspectionTests
{
    [Explicit("Full-territory visual inspection at normal gameplay zoom"), UnityTest]
    public IEnumerator SweepAtGameplayZoom()
    {
        var output = Environment.GetEnvironmentVariable("MAP_TEXTURE_FRAMES");
        Assert.IsNotEmpty(output);
        var maps = Environment.GetEnvironmentVariable("MAP_TEXTURE_MAPS");
        Assert.IsNotEmpty(maps);
        foreach (var key in maps.Split(','))
            yield return Inspect(key.Trim(), output);
    }

    private static IEnumerator Inspect(string key, string output)
    {
        var author = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("Spacewars.Editor.PreparedMapsAuthoring")).First(t => t != null);
        var p = (PlayableProfile)author.GetMethod("Profile").Invoke(null, new object[]{key});
        if (key != "Diagnostic") Assert.NotNull(p.AuthoredMap, key);
        var mapId = p.AuthoredMap?.Id;
        var directory = Path.Combine(output, key);
        Directory.CreateDirectory(directory);
        var host = new GameObject("Map surface inspection");
        PlayableWorld world = null;
        var target = new RenderTexture(3456, 2160, 24) { antiAliasing = CameraAntialiasingProfile.Load().Samples };
        var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        var previous = RenderTexture.active;
        try
        {
            var lighting = IndustrialLightingProfile.Load(mapId);
            var sun = new GameObject("Map sun");
            sun.transform.SetParent(host.transform);
            lighting.ApplyScene(sun.AddComponent<Light>());
            if (key == "Nereida")
            {
                var preview = new GameObject("Nereida preview");
                preview.transform.SetParent(host.transform);
                preview.AddComponent<NereidaPreview>().Build(NereidaPreview.LoadProfile());
            }
            else
            {
                world = new PlayableWorld(host.transform, p, staged:true);
                yield return world.Preparation;
                if (p.AuthoredMap == null)
                    foreach (var obstacle in PlayableMap.SolidObstacles(p)) world.Obstacle(obstacle);
                world.ApplyGraphics(ActorMaterialProfile.Load(),lighting);
                var view = new PlayableSnapshot(p.ProfileId,p.Revision,1,3112026,1,0,RuntimeStatus.Running,false,
                    PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),
                    Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),default,null,
                    activeProfile:p,publicSites:p.AuthoredMap?.Sites(p).ToArray());
                world.UpdateMatchAnimation(view,overview:true);
                world.RenderSites(view);
                world.Fog.ShowPublic();
            }

            var camera = new GameObject("Gameplay zoom camera").AddComponent<Camera>();
            camera.transform.SetParent(host.transform);
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = (float)p.CameraOrthoSize;
            camera.nearClipPlane = .1f;
            camera.farClipPlane = 300;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.045f,.075f,.10f);
            camera.targetTexture = target;
            NullDockArtTests.ConfigureInspectionCamera(camera,host.transform,mapId);
            var offset = new Vector3((float)p.CameraOffsetX,(float)p.CameraHeight,(float)p.CameraOffsetZ);
            float extent = (float)p.ArenaHalfExtent;
            camera.transform.rotation = Quaternion.LookRotation(-offset);
            // Fit a world-aligned square in the camera footprint, even at a
            // diagonal heading. Overlap leaves room for relief and tall scenery.
            Vector3 right = camera.transform.right, up = camera.transform.up;
            float spanX = 2*camera.orthographicSize*target.width/target.height;
            float stepX = spanX/(Mathf.Abs(right.x)+Mathf.Abs(right.z));
            float stepZ = 2*camera.orthographicSize/(Mathf.Abs(up.x)+Mathf.Abs(up.z));
            int cells = Mathf.CeilToInt(2*extent/(.75f*Mathf.Min(stepX,stepZ)));
            using var log = new StreamWriter(Path.Combine(directory,"camera.csv"));
            log.WriteLine("file,x,z,orthographicSize,profile,revision");
            for (int row=0; row<=cells; row++)
            {
                for (int step=0; step<=cells; step++)
                {
                    int column = row%2 == 0 ? step : cells-step;
                    float x = Mathf.Lerp(-extent,extent,(float)column/cells);
                    float z = Mathf.Lerp(-extent,extent,(float)row/cells);
                    var focus = new Vector3(x,0,z);
                    camera.transform.position = focus+offset;
                    camera.transform.LookAt(focus);
                    world?.SelectEnvironmentDetail(camera);
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                    bool reference = row%4 == 0 && column%4 == 0;
                    string file = $"r{row:D2}-c{column:D2}." + (reference ? "png" : "jpg");
                    File.WriteAllBytes(Path.Combine(directory,file),
                        reference ? pixels.EncodeToPNG() : pixels.EncodeToJPG(94));
                    log.WriteLine(FormattableString.Invariant($"{file},{x},{z},{camera.orthographicSize},{p.ProfileId},{p.Revision}"));
                }
                yield return null;
            }
        }
        finally
        {
            RenderTexture.active = previous;
            UnityEngine.Object.Destroy(pixels);
            UnityEngine.Object.Destroy(target);
            world?.Dispose();
            UnityEngine.Object.Destroy(host);
        }
    }
}
