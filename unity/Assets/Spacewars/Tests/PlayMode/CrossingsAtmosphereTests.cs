using NUnit.Framework;
using Spacewars.Presentation;
using UnityEngine;

namespace Spacewars.Tests.PlayMode
{
    public sealed class CrossingsAtmosphereTests
    {
        [Test] public void NereidaHasMorningDriftAndEveningSnowWithClearIntervals()
        {
            var profile = CrossingsAtmosphereProfile.Load(polar: true);
            for (int seed = 0; seed < 8; seed++)
            {
                var sky = new CrossingsAtmosphere(profile, seed);
                bool drift = false, snow = false;
                for (int t = 0; t < profile.cycleMinutes * 60; t += 5)
                {
                    float minute = (sky.StartMinute + t/60f) % profile.cycleMinutes;
                    var weather = sky.Weather(t);
                    if (minute >= 13 && minute <= 95) Assert.Zero(weather.y);
                    if (minute <= 38 || minute >= 60) Assert.Zero(weather.x);
                    Assert.Zero(weather.x * weather.y + weather.z);
                    drift |= weather.y > .25f;
                    snow |= weather.x > .25f;
                }
                Assert.IsTrue(drift && snow, "Both spells in cycle for seed " + seed);
            }
        }

        [Test] public void HighlandShowersAreShortAndSlateDriesAfterEachShower()
        {
            var profile = CrossingsAtmosphereProfile.Load(highland: true);
            Assert.IsTrue(profile.IsHighland);
            var sky = new CrossingsAtmosphere(profile, 12);
            int streak = 0, showers = 0;
            for (int t = 0; t < profile.cycleMinutes * 60; t++)
            {
                var weather = sky.Weather(t);
                Assert.Zero(weather.y + weather.z);
                if (weather.x > 0) { streak++; continue; }
                if (streak == 0) continue;
                Assert.LessOrEqual(streak, profile.showerSeconds[1]);
                Assert.Greater(sky.RoadWetness(t, 0), 0);
                Assert.Zero(sky.RoadWetness(t + 42, 0));
                streak = 0;
                showers++;
            }
            Assert.Greater(showers, 2);
        }

        [Test] public void BasaltMistAndAshStayInTheirOwnLightWindows()
        {
            var profile = CrossingsAtmosphereProfile.Load(basalt: true);
            for (int seed = 0; seed < 8; seed++)
            {
                var sky = new CrossingsAtmosphere(profile, seed);
                bool mist = false, ash = false;
                for (int seconds = 0; seconds < profile.cycleMinutes * 60; seconds += 3)
                {
                    float minute = (sky.StartMinute + seconds / 60f) % profile.cycleMinutes;
                    var weather = sky.Weather(seconds);
                    Assert.Zero(weather.x);
                    if (minute >= 13 && minute <= 95) Assert.Zero(weather.z);
                    if (minute <= 38 || minute >= 60) Assert.Zero(weather.y);
                    mist |= weather.z > .25f;
                    ash |= weather.y > .25f;
                    Assert.AreEqual(Vector3.zero, sky.Weather(seconds, (26 - sky.StartMinute + profile.cycleMinutes) * 60),
                        "Holding the lighting at midday keeps the road clear.");
                }
                Assert.IsTrue(mist && ash, "Both effects occur during a full cycle, seed " + seed);
            }
        }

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

        [TestCase(false),TestCase(true)]
        public void DryCloudSpellsLeavePrecipitationAndGroundDry(bool city)
        {
            var sky=new CrossingsAtmosphere(CrossingsAtmosphereProfile.Load(city),12);
            int cloudSamples=0;
            for (int t=0;t<86400;t+=11)
            {
                if (sky.DryCloudCover(t)<=0) continue;
                Assert.AreEqual(Vector3.zero,sky.Weather(t));
                Assert.Zero(sky.RoadWetness(t,0));
                cloudSamples++;
            }
            Assert.Greater(cloudSamples,0);
        }

        [TestCase("GroveAtmosphere",true),TestCase("RangeAtmosphere",false)]
        public void ValleyAndRangeHaveOccasionalDryClouds(string resource,bool expectDrizzle)
        {
            var sky=new CrossingsAtmosphere(CrossingsAtmosphereProfile.LoadResource(resource),12);
            int clouds=0, drizzle=0;
            for (int t=0;t<86400;t+=11)
            {
                var weather=sky.Weather(t);
                Assert.Zero(weather.y+weather.z);
                Assert.Less(weather.x,.45f);
                if (weather.x>0) drizzle++;
                if (sky.DryCloudCover(t)>0) { Assert.Zero(weather.x); clouds++; }
            }
            Assert.That(clouds,Is.InRange(1,86400/44));
            Assert.AreEqual(expectDrizzle,drizzle>0);
        }

        [Test] public void LunarSunTurnsWithoutChangingBrightnessOrWeather()
        {
            var sky=new CrossingsAtmosphere(CrossingsAtmosphereProfile.LoadResource("LunarAtmosphere"),12);
            var host=new GameObject("Lunar sun");
            try
            {
                var sun=host.AddComponent<Light>();
                sky.Illuminate(sun,0,0);
                var rotation=sun.transform.rotation;
                float power=sun.intensity;
                double halfOrbit=sky.Profile.cycleMinutes*30;
                sky.Illuminate(sun,halfOrbit,0);
                Assert.AreEqual(31,sun.transform.eulerAngles.x,.01);
                Assert.AreEqual(180,Quaternion.Angle(rotation,sun.transform.rotation),.01);
                Assert.AreEqual(power,sun.intensity);
                Assert.AreEqual(Vector3.zero,sky.Weather(halfOrbit));
            }
            finally { Object.DestroyImmediate(host); }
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
