using System;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Tests.PlayMode
{
    public sealed class VehicleMotionDustTests
    {
        static PlayableSnapshot Frame(long tick, double x, PlayableEntityKind kind = PlayableEntityKind.Tank,
            TeamVisionSnapshot vision = null, bool paused = false)
        {
            var unit = new PlayableEntitySnapshot(1, PlayableOwner.Player, kind, new NavPoint(x,0), 100,true,0,0,0);
            return new PlayableSnapshot(PlayableProfile.RequiredProfileId,1,1,7319,tick,tick,RuntimeStatus.Running,
                paused,PlayableMatchOutcome.Playing,0,null,new[]{unit},Array.Empty<PlayableBuildingSnapshot>(),
                Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,vision:vision);
        }

        [Test] public void VisibleMovementEmitsWithoutTracksAndSettlesOnTheMatchClock()
        {
            var restore = NativePreferenceWriter.Capture();
            var host = new GameObject("Vehicle dust test");
            var camera = new GameObject("Camera").AddComponent<Camera>();
            camera.transform.SetParent(host.transform);
            camera.transform.position = new Vector3(0,10,-10);
            camera.transform.LookAt(Vector3.zero);
            camera.orthographic = true;
            camera.orthographicSize = 8;
            var world = new PlayableWorld(host.transform,PlayableProfile.Create(PlayableProfile.Default.CopyData(),new AiTestMap()));
            try
            {
                NativeGraphicsSettings.GroundTrailsEnabled = false;
                NativeGraphicsSettings.VehicleDustEnabled = true;
                world.Fog.ShowPublic();
                world.RenderGroundTrails(Frame(0,0),camera);
                world.RenderGroundTrails(Frame(3,.4),camera);
                Assert.Greater(world.DustParticleCount,0);
                int initial = world.DustParticleCount;
                world.RenderGroundTrails(Frame(3,.4,paused:true),camera);
                Assert.AreEqual(initial,world.DustParticleCount);
                world.RenderGroundTrails(Frame(33,.4),camera);
                Assert.Zero(world.DustParticleCount,"stationary dust settles even if an order is active");
                world.RenderGroundTrails(Frame(36,.8),camera);
                Assert.Greater(world.DustParticleCount,0);
                NativeGraphicsSettings.VehicleDustEnabled = false;
                world.RenderGroundTrails(Frame(36,.8),camera);
                Assert.Zero(world.DustParticleCount);
                NativeGraphicsSettings.VehicleDustEnabled = true;
                var vision = new PlayableVision(0,50,50,1,1);
                vision.Refresh(new[]{new VisionSource(new NavPoint(30,30),1)},Array.Empty<KnownBuilding>());
                world.RenderGroundTrails(Frame(39,1.2,vision:vision.Snapshot()),camera);
                world.RenderGroundTrails(Frame(42,1.6,vision:vision.Snapshot()),camera);
                Assert.Zero(world.DustParticleCount,"unseen movement");
                world.RenderGroundTrails(Frame(45,2,PlayableEntityKind.Leviathan),camera);
                world.RenderGroundTrails(Frame(48,2.4,PlayableEntityKind.Leviathan),camera);
                Assert.Zero(world.DustParticleCount,"aircraft");
            }
            finally { restore(); world.Dispose(); UnityEngine.Object.DestroyImmediate(host); }
        }

        [Test] public void RainSuppressesDustAndDryingRestoresIt()
        {
            var weather = new CrossingsAtmosphere(CrossingsAtmosphereProfile.LoadResource("MossHighlandAtmosphere"),7319);
            bool wet = false, drying = false, dryAgain = false;
            for (int seconds = 0; seconds < 7200 && !dryAgain; seconds++)
            {
                float strength = weather.VehicleDustStrength(seconds);
                if (weather.Weather(seconds).x > 0) { Assert.Zero(strength); wet = true; }
                else if (wet && strength > 0 && strength < 1) drying = true;
                else if (drying && strength == 1) dryAgain = true;
            }
            Assert.True(wet && drying && dryAgain);
        }
    }
}
