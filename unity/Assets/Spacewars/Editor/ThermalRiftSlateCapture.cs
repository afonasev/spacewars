using System;
using System.IO;
using System.Linq;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Spacewars.Editor
{
    // Batch-mode still of the real map and models. No window, match clock or input.
    public static class ThermalRiftSlateCapture
    {
        public static void East() => Capture(1);
        public static void West() => Capture(-1);

        static void Capture(int side)
        {
            string file=Environment.GetEnvironmentVariable("THERMAL_SLATE_FRAME");
            if(string.IsNullOrEmpty(file))throw new ArgumentException("Set THERMAL_SLATE_FRAME to the output PNG path.");
            var profile=PreparedMapsAuthoring.Profile("ThermalRift-None");
            var map=(ThermalRiftMap)profile.AuthoredMap;
            var fort=map.Sites(profile).Single(s=>s.Kind==PlayableBuildingKind.Outpost && s.Position.X*side>0 && s.Position.Z>0);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var host=new GameObject("Thermal Rift still");
            try
            {
                var sun=new GameObject("Daylight").AddComponent<Light>();
                sun.transform.SetParent(host.transform,false);
                sun.type=LightType.Directional;
                sun.transform.rotation=Quaternion.Euler(50,-35,0);
                sun.intensity=1.8f;
                sun.shadows=LightShadows.Soft;
                RenderSettings.sun=sun;
                RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight=new Color(.52f,.55f,.60f);
                using var world=new PlayableWorld(host.transform,profile);
                world.InspectionReveal();
                var camera=new GameObject("Combat camera").AddComponent<Camera>();
                camera.transform.SetParent(host.transform,false);
                camera.orthographic=true;
                camera.orthographicSize=22.7f;
                camera.aspect=1.6f;
                camera.nearClipPlane=.1f;
                camera.farClipPlane=300;
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color(.045f,.075f,.10f);
                camera.transform.position=new Vector3((float)profile.CameraOffsetX,(float)profile.CameraHeight,(float)profile.CameraOffsetZ);
                camera.transform.LookAt(Vector3.zero);
                var center=world.Point(fort.Position);
                var ray=camera.ViewportPointToRay(new Vector3(side>0?.595f:.405f,.5f));
                if(!new Plane(Vector3.up,center).Raycast(ray,out var distance))throw new InvalidOperationException("Camera does not see outpost plane");
                camera.transform.position+=center-ray.GetPoint(distance);

                const int buildingId=1;
                const PlayableOwner owner=PlayableOwner.Player;
                var building=new PlayableBuildingSnapshot(buildingId,owner,fort.Kind,fort.Position,100,1,0,0,fort.Position,siteId:fort.Id);
                var site=new TerritorySiteSnapshot(fort,owner,owner,1,false,buildingId,true);
                var snapshot=new PlayableSnapshot(profile.ProfileId,profile.Revision,1,2,1,0,RuntimeStatus.Running,false,
                    PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),new[]{building},
                    Array.Empty<PlayableProjectileSnapshot>(),null,null,sites:new[]{site},activeProfile:profile);
                world.RenderSites(snapshot,camera);
                var outpost=world.Building(buildingId,"outpost",true);
                outpost.Root.position=center;
                world.FaceBuilding(outpost,camera);
                var paint=new Color(.10f,.58f,.78f);
                PlayableWorld.PaintOwner(outpost,paint);
                for(int i=0;i<3;i++)
                {
                    var scout=world.Tank(i+2,true,PlayableEntityKind.Explorer);
                    scout.Root.position=world.Point(new NavPoint(side*(18+i*4),17+(i==1?1.1:-.7)));
                    scout.Hull.rotation=Quaternion.Euler(0,side*90,0);
                    PlayableWorld.PaintOwner(scout,paint);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)));
                MapRockOptimizationAudit.Save(camera,file);
                Debug.Log($"SLATE_STILL {map.Id} at {fort.Position}, 3 scouts, zoom {camera.orthographicSize}, {file}");
            }
            finally{Object.DestroyImmediate(host);}
        }
    }
}
