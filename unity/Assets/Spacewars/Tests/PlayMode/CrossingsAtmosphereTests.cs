using NUnit.Framework;
using Spacewars.Presentation;
using UnityEngine;

namespace Spacewars.Tests.PlayMode
{
    public sealed class CrossingsAtmosphereTests
    {
        [TestCase(false), TestCase(true)] public void MatchClockAndWeatherAreRepeatableAndMostlyClear(bool city)
        {
            var profile = CrossingsAtmosphereProfile.Load(city);
            Assert.AreEqual(city ? "nova-city-atmosphere" : "crossings-atmosphere-v1",profile.id);
            int clear = 0, total = 0;
            for (int seed = 0; seed < 64; seed++)
            {
                var sampled = new CrossingsAtmosphere(profile,seed);
                var restored = new CrossingsAtmosphere(profile,seed);
                for (int seconds = 0; seconds < 7200; seconds += 13)
                {
                    var weather = sampled.Weather(seconds);
                    Assert.AreEqual(weather, restored.Weather(seconds));
                    if (weather == Vector3.zero) clear++;
                    total++;
                }
            }
            Assert.GreaterOrEqual(clear / (double)total, .50);
            if (city) Assert.LessOrEqual(clear / (double)total, .70);
            Assert.AreEqual(300, Spacewars.Runtime.PlayableRuntime.MatchSecondsAt(9000));
        }

        [TestCase(false, false), TestCase(true, false), TestCase(false, true)] public void EveryCuratedStartMovesGentlyInFiveMinutesAndNightRemainsLit(bool city, bool foundry)
        {
            var source = new GameObject("Daylight test");
            var savedAmbient = RenderSettings.ambientLight;
            try
            {
                var sun = source.AddComponent<Light>();
                var profile = CrossingsAtmosphereProfile.Load(city, foundry: foundry);
                foreach (var key in profile.light)
                    Assert.That(key.elevation, Is.InRange(48f, 90f), "Cast shadows must stay shorter than the caster on flat ground");
                foreach (int start in profile.startMinutes)
                {
                    var sky = new CrossingsAtmosphere(profile, 7);
                    double startOffset = (start - sky.StartMinute + profile.cycleMinutes)*60;
                    sky.Illuminate(sun, startOffset, 0);
                    var before = sun.transform.rotation;
                    sky.Illuminate(sun, startOffset+300, 0);
                    Assert.That(Quaternion.Angle(before,sun.transform.rotation), Is.InRange(8f,30f));
                    var steady = sun.transform.rotation;
                    sky.Illuminate(sun, startOffset+300, 1);
                    Assert.Less(Quaternion.Angle(steady,sun.transform.rotation),.1f);
                    sky.Illuminate(sun,(profile.cycleMinutes*.78 - sky.StartMinute)*60,0);
                    Assert.That(sun.intensity, Is.InRange(.35f,.8f));
                }
            }
            finally { RenderSettings.ambientLight = savedAmbient; Object.DestroyImmediate(source); }
        }

        [Test] public void FoundryAshIsOccasionalAndFollowsTheMatchClock()
        {
            var profile = CrossingsAtmosphereProfile.Load(foundry: true);
            Assert.IsTrue(profile.volcanicAsh);
            Assert.IsTrue(Resources.Load<Shader>("FoundryAsh").isSupported);
            Assert.Greater(Resources.Load<AudioClip>("FoundryRumble").length, 10);
            int clear = 0, ash = 0, total = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                var sky = new CrossingsAtmosphere(profile, seed);
                var restored = new CrossingsAtmosphere(profile, seed);
                for (int t = 0; t < 14000; t += 7)
                {
                    var weather = sky.Weather(t);
                    Assert.AreEqual(weather, restored.Weather(t, 0));
                    Assert.Zero(weather.z);
                    if (weather == Vector3.zero) clear++;
                    if (weather.x > 0) ash++;
                    total++;
                }
            }
            Assert.That(clear / (double)total, Is.InRange(.50, .70));
            Assert.That(ash / (double)total, Is.InRange(.07, .29));
        }

        [Test] public void GustsEndWithinThirtySecondsWithStillAirBetweenThem()
        {
            var sky = new CrossingsAtmosphere(CrossingsAtmosphereProfile.Load(),22);
            int start = -1, complete = 0;
            for (int t=0; t<86400; t++)
            {
                bool windy = sky.Weather(t).y>0;
                if (windy && start<0) start=t;
                if (windy || start<0) continue;
                // Integer samples omit the zero endpoints of the continuous envelope.
                if (start>0) { Assert.That(t-start+1, Is.InRange(10,30)); complete++; }
                start=-1;
            }
            Assert.Greater(complete,0);
        }

        [Test] public void CityRainDriesBetweenSpellsAndShowersAreShort()
        {
            var sky = new CrossingsAtmosphere(CrossingsAtmosphereProfile.Load(true), 22);
            int first = -1, showers = 0, drizzle = 0;
            float peak = 0;
            for (int t=0; t<24000; t++)
            {
                var w = sky.Weather(t);
                Assert.AreEqual(0, w.y + w.z);
                if (w.x > 0)
                {
                    if (first < 0) first=t;
                    peak=Mathf.Max(peak,w.x);
                }
                else if (first>=0)
                {
                    if (first>0)
                    {
                        if (peak>.5f) { Assert.That(t-first+1, Is.InRange(25,45)); showers++; }
                        else { Assert.Greater(t-first, 150); drizzle++; }
                        Assert.Greater(sky.RoadWetness(t,0),0);
                        Assert.AreEqual(0,sky.RoadWetness(t+42,0));
                    }
                    first=-1;
                    peak=0;
                }
            }
            Assert.Greater(showers,0);
            Assert.Greater(drizzle,0);
        }

        [Test] public void WeatherAssetsLoad()
        {
            Assert.IsNotNull(Resources.Load<Shader>("CrossingsWeather"));
            Assert.IsNotNull(Resources.Load<Texture2D>("CrossingsWeatherDensity"));
            foreach (string clip in new[]{"CrossingsRain","CrossingsWind"})
            {
                var audio = Resources.Load<AudioClip>(clip);
                Assert.IsNotNull(audio);
                Assert.Greater(audio.length, 10);
            }
        }
    }
}
