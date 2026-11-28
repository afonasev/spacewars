using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using Spacewars.Runtime;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

public sealed class MeridianAtmosphereTests
{
    [Test] public void FourExistingPalettesKeepTheirSeedsAndMoveThroughALitNight()
    {
        var profile = CrossingsAtmosphereProfile.Load(meridian: true);
        var variants = WhiteMeridianLightingVariants.Load();
        var host = new GameObject("Meridian light");
        var ambient = RenderSettings.ambientLight;
        try
        {
            var sun = host.AddComponent<Light>();
            foreach (var group in Enumerable.Range(0, 64).GroupBy(WhiteMeridianLightingVariants.Index))
            {
                var seed = group.First();
                var expected = variants.Select(seed).lighting;
                var sky = new CrossingsAtmosphere(profile, seed);
                sky.Illuminate(sun, 0, 0);
                Assert.That(Quaternion.Angle(sun.transform.rotation, Quaternion.Euler(expected.sunElevation, expected.sunAzimuth, 0)), Is.LessThan(.1f));
                Assert.That(sun.color, Is.EqualTo(Color.HSVToRGB(expected.sunHue, expected.sunSaturation, 1)));
                Assert.AreEqual(expected.sunIntensity, sun.intensity, .001f);
                var initial = sun.transform.rotation;
                sky.Illuminate(sun, 300, 0);
                Assert.That(Quaternion.Angle(initial, sun.transform.rotation), Is.InRange(8f, 30f));
                for (int t = 0; t < profile.cycleMinutes * 60; t += 23)
                {
                    sky.Illuminate(sun, t, 0);
                    Assert.That(sun.transform.eulerAngles.x, Is.InRange(48f, 75f));
                }
                sky.Illuminate(sun, (profile.nightMinute - sky.StartMinute) * 60, 0);
                Assert.That(sun.intensity, Is.InRange(.45f, .8f));
            }
            Assert.AreEqual(4, Enumerable.Range(0, 64).Select(WhiteMeridianLightingVariants.Index).Distinct().Count());
        }
        finally { RenderSettings.ambientLight = ambient; Object.DestroyImmediate(host); }
    }

    [Test] public void MeridianLoadsOnlyTheWindLoopForGusts()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var host = new GameObject("Meridian weather audio");
        host.SetActive(false);
        try
        {
            var app = host.AddComponent<PlayableBootstrap>();
            var sky = new CrossingsAtmosphere(CrossingsAtmosphereProfile.Load(meridian: true), 7108);
            typeof(PlayableBootstrap).GetField("atmosphere", flags).SetValue(app, sky);
            typeof(PlayableBootstrap).GetMethod("LoadWeatherLoops", flags).Invoke(app, null);
            var wind = (AudioClip)typeof(PlayableBootstrap).GetField("windLoop", flags).GetValue(app);
            Assert.AreSame(Resources.Load<AudioClip>("CrossingsWind"), wind);
            Assert.Greater(wind.length, 10);
            Assert.IsNull(typeof(PlayableBootstrap).GetField("rainLoop", flags).GetValue(app));
        }
        finally { Object.DestroyImmediate(host); }
    }

    [Test] public void SaltGustsAndRareMorningMistRespectBothClocks()
    {
        var profile = CrossingsAtmosphereProfile.Load(meridian: true);
        int clear = 0, total = 0, mist = 0, gusts = 0;
        for (int seed = 0; seed < 8; seed++)
        {
            var sky = new CrossingsAtmosphere(profile, seed);
            var restored = new CrossingsAtmosphere(profile, seed);
            int start = -1;
            double frozenNoon = ((20 - sky.StartMinute + profile.cycleMinutes) % profile.cycleMinutes) * 60;
            for (int t = 0; t < 12000; t++)
            {
                var w = sky.Weather(t);
                Assert.AreEqual(w, restored.Weather(t));
                Assert.Zero(w.x);
                var dry = sky.Weather(t, frozenNoon);
                Assert.Zero(dry.z);
                if (dry.y > 0 && start < 0) start = t;
                if (dry.y == 0 && start >= 0)
                {
                    if (start > 0) { Assert.That(t - start + 1, Is.InRange(10, 30)); gusts++; }
                    start = -1;
                }
                if (w == Vector3.zero) clear++;
                if (w.z > 0)
                {
                    float minute = (t / 60f + sky.StartMinute) % profile.cycleMinutes;
                    Assert.IsTrue(minute < 15 || minute > 95);
                    mist++;
                }
                total++;
            }
        }
        Assert.That(clear / (double)total, Is.InRange(.5, .7));
        Assert.That(mist / (double)total, Is.InRange(.001, .1));
        Assert.Greater(gusts, 0);
    }

    [UnityTest] public IEnumerator LobbyRendersLocalWeatherOverLatestSaltFlats()
        => CaptureLobbyWeather(false);

    [UnityTest] public IEnumerator FoundryLobbyRendersAshAtMaximumZoom() => CaptureLobbyWeather(true);

    static IEnumerator CaptureLobbyWeather(bool foundry)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var host = new GameObject("Atmosphere lobby");
        var app = host.AddComponent<PlayableBootstrap>();
        T Field<T>(string name) => (T)typeof(PlayableBootstrap).GetField(name, flags).GetValue(app);
        void Call(string name) => typeof(PlayableBootstrap).GetMethod(name, flags).Invoke(app, null);
        void Set(string name, object value) => typeof(PlayableBootstrap).GetProperty(name, flags).SetValue(app, value);
        var output = Environment.GetEnvironmentVariable(foundry ? "SPACEWARS_FOUNDRY_WEATHER_FRAMES" : "SPACEWARS_MERIDIAN_WEATHER_FRAMES");
        var settings = new[] { CrossingsAtmosphere.WeatherKey, CrossingsAtmosphere.DaylightKey };
        var saved = settings.ToDictionary(k => k, k => PlayerPrefs.HasKey(k) ? (int?)PlayerPrefs.GetInt(k) : null);
        Camera camera = null;
        var target = RenderTexture.GetTemporary(1280, 800, 24);
        try
        {
            foreach (var key in settings) PlayerPrefs.SetInt(key, 1);
            double until = Time.realtimeSinceStartupAsDouble + 120;
            while (Field<VisualElement>("lobbyScreen") == null && Time.realtimeSinceStartupAsDouble < until) yield return null;
            Call("ShowLobby");
            Field<VisualElement>("lobbyScreen").Q<DropdownField>("lobby-map-choice").value = foundry ? "Огненный разлом (6)" : WhiteMeridianMap.DisplayName;
            var config = Field<NativeLobbyConfiguration>("lobbySetup");
            config.HasExplicitSeed = true;
            config.ExplicitSeed = 7108;
            config.InitializeParticipants();
            foreach (var seat in config.Participants) { seat.Human = false; seat.ScreenSlot = -1; }
            Call("LaunchLobbyMatch");
            while (Field<CrossingsAtmosphere>("atmosphere") == null && Time.realtimeSinceStartupAsDouble < until) yield return null;
            var sky = Field<CrossingsAtmosphere>("atmosphere");
            Assert.IsNotNull(sky);
            Assert.IsTrue(foundry ? sky.Profile.volcanicAsh : sky.Profile.IsMeridian);
            var profile = Field<PlayableProfile>("profile");
            camera = Field<Camera>("cameraView");
            camera.targetTexture = target;
            Set("RevealWeatherForInspection", true);
            if (!string.IsNullOrEmpty(output))
            {
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "profile.txt"), Field<NativeBalanceStore>("balanceStore").ActiveIdentity.ToString());
            }
            Assert.IsTrue(Field<bool>("spectatorMode"));
            var runtime = Field<PlayableRuntime>("runtime");
            runtime.RequestPause(true);
            while (!Field<PlayableSnapshot>("view").Paused && Time.realtimeSinceStartupAsDouble < until) yield return null;
            Assert.IsTrue(Field<PlayableSnapshot>("view").Paused);
            var headquarters = Field<PlayableSnapshot>("view").Buildings.First(b => b.Kind == PlayableBuildingKind.Headquarters);
            var home = new Vector3((float)headquarters.Position.X, 0, (float)headquarters.Position.Z);
            var world = Field<PlayableWorld>("world");
            int gust = Enumerable.Range(0, 86400).First(t => sky.Weather(t).y > .7f);
            int precipitation = Enumerable.Range(0, 86400).First(t => foundry ? sky.Weather(t).x > .83f : sky.Weather(t).z > .66f);
            float far = (float)profile.CameraMaxZoom;
            var shots = foundry ? new[] {
                ("clear", precipitation, home, far, false), ("ashfall", precipitation, home, far, true),
                ("ashfall-motion", precipitation+1, home, far, true),
                ("fissure-gust", gust, new Vector3(43,0,0), 18f, true),
                ("night", (int)((sky.Profile.cycleMinutes*.78f - sky.StartMinute)*60), home, far, false) }
                : new[] {
                ("wreck-clear", gust, Vector3.zero, 24f, false), ("wreck-salt", gust, Vector3.zero, 24f, true),
                ("north-clear", precipitation, new Vector3(0,0,50), 24f, false), ("north-mist", precipitation, new Vector3(0,0,50), 24f, true),
                ("day-overview", 0, home, (float)profile.CameraMaxZoom, false),
                ("night-overview", (int)((sky.Profile.nightMinute-sky.StartMinute)*60), home, (float)profile.CameraMaxZoom, false) };
            var samples = shots.Select(shot => (name: shot.Item1, seconds: (double)shot.Item2,
                focus: shot.Item3, zoom: shot.Item4, weather: shot.Item5));
            if (foundry && !string.IsNullOrEmpty(output))
            {
                Directory.CreateDirectory(Path.Combine(output, "motion"));
                samples = samples.Concat(Enumerable.Range(0, 72).Select(frame =>
                    ($"motion/{frame:D3}", precipitation + frame / 24.0, home, far, true)));
            }
            var offset = foundry ? new Vector3((float)profile.CameraOffsetX, (float)profile.CameraHeight, (float)profile.CameraOffsetZ)
                : new Vector3(0, 160, -100);
            foreach (var shot in samples)
            {
                Set("ReviewAtmosphereSeconds", (double?)shot.seconds);
                PlayerPrefs.SetInt(CrossingsAtmosphere.WeatherKey, shot.weather ? 1 : 0);
                yield return null;
                world.InspectionReveal();
                camera.transform.position = shot.focus + offset;
                camera.transform.LookAt(shot.focus);
                camera.orthographicSize = shot.zoom;
                camera.farClipPlane = 600;
                Call("UpdateAtmosphere");
                if (shot.weather) Assert.IsNotNull(Field<object>("weatherField"));
                camera.Render();
                if (!string.IsNullOrEmpty(output))
                {
                    var active = RenderTexture.active;
                    var tex = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                    try
                    {
                        RenderTexture.active = target;
                        tex.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                        tex.Apply();
                        File.WriteAllBytes(Path.Combine(output, shot.name + ".png"), tex.EncodeToPNG());
                    }
                    finally { RenderTexture.active = active; Object.Destroy(tex); }
                }
            }
        }
        finally
        {
            foreach (var entry in saved)
                if (entry.Value.HasValue) PlayerPrefs.SetInt(entry.Key, entry.Value.Value); else PlayerPrefs.DeleteKey(entry.Key);
            if (camera) camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
            Object.Destroy(host);
        }
        yield return null;
    }
}
