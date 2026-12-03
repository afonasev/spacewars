#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.IO;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class CrossingStartYardEvidence
    {
        IEnumerator CompareCityMaterials(PlayableProfile profile, Vector3? focus = null)
        {
            Require(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SPACEWARS_GRAPHICS_PREFS_NAMESPACE")),
                "isolated graphics preferences for material comparison");
            bool live = Array.IndexOf(Environment.GetCommandLineArgs(), "-novaCityMaterialLive") >= 0;
            if (!live)
            {
                runtime.RequestPause(true);
                yield return Wait(() => View.Paused, 10, "fixed simulation state");
            }
            long startTick = View.Tick;
            reveal = true;
            app.RevealWeatherForInspection = true;
            double seconds = 0;
            var atmosphere = Get<CrossingsAtmosphere>("atmosphere");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-materialRain") >= 0)
            {
                Require(atmosphere != null && CrossingsAtmosphere.WeatherEnabled, "rain enabled");
                while (seconds < 18000 && atmosphere.Weather(seconds).x < .65f) seconds += 5;
                Require(seconds < 18000, "rain interval");
            }
            app.ReviewAtmosphereSeconds = seconds;
            var camera = Get<Camera>("cameraView");
            var center = focus ?? new Vector3(-50, 0, 88);
            var tilt = new Vector3(0, (float)profile.CameraHeight, (float)profile.CameraOffsetZ);
            camera.orthographicSize = (float)profile.CameraOrthoSize;
            var previousVsync = QualitySettings.vSyncCount;
            var previousLimit = Application.targetFrameRate;
            var previousFinish = NativeGraphicsSettings.EnhancedMaterialsEnabled;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            log.WriteLine($"profile={Get<NativeBalanceStore>("balanceStore").ActiveIdentity} seed={runtime.MatchSeed} tick={View.Tick} zoom={camera.orthographicSize} center={center} sky={atmosphere?.StartMinute} weatherSeconds={seconds} weather={atmosphere?.Weather(seconds)}");
            try
            {
                const int frames = 180;
                var samples = new NativeRouteFrameSample[frames];
                using var probe = new NativeFrameTimingProbe(output, true);
                using var csv = new StreamWriter(Path.Combine(output,"materials.csv"));
                csv.WriteLine("block,enabled,frame,wall_ms,gpu_ms,gpu_stamp");
                bool[] sequence = {false,true,true,false,true,false,false,true};
                for (int block=0; block<sequence.Length; block++)
                {
                    NativeGraphicsSettings.EnhancedMaterialsEnabled = sequence[block];
                    for (int i=-45; i<frames; i++)
                    {
                        Pose(Mathf.Max(0,i)/(float)(frames-1));
                        yield return null;
                        var sample = new NativeRouteFrameSample();
                        probe.Read(ref sample);
                        if (i>=0) samples[i]=sample;
                    }
                    for (int i=0; i<frames; i++)
                    {
                        var s=samples[i];
                        csv.WriteLine(FormattableString.Invariant($"{block},{(sequence[block]?1:0)},{i},{s.WallFrameMs:F4},{s.GpuMs:F4},{s.TimingStamp}"));
                    }
                }
                if (live)
                {
                    Require(!View.Paused && View.Tick > startTick, "simulation advanced during the comparison");
                    log.WriteLine($"endTick={View.Tick}");
                    yield break;
                }
                // Readbacks and video encoding stay outside every timing block.
                foreach (bool enabled in new[]{ false, true })
                {
                    NativeGraphicsSettings.EnhancedMaterialsEnabled = enabled;
                    string folder = Path.Combine(output,enabled ? "on" : "off");
                    Directory.CreateDirectory(folder);
                    for (int i=0; i<72; i++)
                    {
                        Pose(i/71f);
                        yield return null;
                        yield return new WaitForEndOfFrame();
                        var image = ScreenCapture.CaptureScreenshotAsTexture();
                        try
                        {
                            if(i==36) File.WriteAllBytes(Path.Combine(output,enabled?"on.png":"off.png"), image.EncodeToPNG());
                            File.WriteAllBytes(Path.Combine(folder,i.ToString("D3")+".jpg"),image.EncodeToJPG(90));
                        }
                        finally { Destroy(image); }
                    }
                }
            }
            finally
            {
                NativeGraphicsSettings.EnhancedMaterialsEnabled = previousFinish;
                QualitySettings.vSyncCount = previousVsync;
                Application.targetFrameRate = previousLimit;
                app.ReviewAtmosphereSeconds = null;
                app.RevealWeatherForInspection = false;
                reveal = false;
            }

            void Pose(float t)
            {
                var point = center + Vector3.right * Mathf.Lerp(-7,7,t);
                camera.transform.position = point + Quaternion.Euler(0,Mathf.Lerp(18,46,t),0)*tilt;
                camera.transform.LookAt(point);
            }
        }
    }
}
#endif
