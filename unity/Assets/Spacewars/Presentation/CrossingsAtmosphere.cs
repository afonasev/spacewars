using System;
using UnityEngine;

namespace Spacewars.Presentation
{
    public enum PolarSnowfall { Light, Heavy, Blizzard }

    [Serializable]
    public sealed class CrossingsAtmosphereProfile
    {
        [Serializable] public struct Sky
        {
            public float at, elevation, azimuth, intensity, saturation, ambient, shadow;
        }
        public string id;
        public bool orbitalSun, dryClouds, cloudOnly, occasionalDrizzle;
        public float cloudEdgeInset;
        public float cloudCellMetres = 28f, cloudShadowStrength = .52f;
        public float orbitalElevation;
        public bool urbanRain;
        public bool volcanicAsh;
        public int ashFlakes, farAshFlakes;
        public int stormFlakes, farStormFlakes;
        public float ashFallChance, ashFlakeRadius, rumbleRange;
        public IndustrialLightingProfile meridianNight;
        public float nightMinute;
        public int[] morningWindowMinutes, eveningWindowMinutes, gustRestSeconds;
        public bool IsHighland => id == "moss-highland-atmosphere";
        public bool IsPolar => id == "nereida-polar-weather";
        public bool IsBasalt => id == "basalt-crown-atmosphere";
        public bool IsMeridian => meridianNight != null && id == "meridian-atmosphere-v1";
        public int weatherGridCells;
        public int[] showerSeconds;
        public int revision, phaseCount, rainStrips, farRainStrips, dustWisps;
        public float cycleMinutes, transitionSeconds, weatherVolume;
        public int[] startMinutes, clearSeconds, weatherSeconds, gustSeconds;
        public Sky[] light;
        public static CrossingsAtmosphereProfile Load(bool city = false, bool meridian = false, bool foundry = false, bool dock = false, bool basalt = false, bool highland = false, bool polar = false) =>
            LoadResource(polar ? "NereidaAtmosphere" : highland ? "MossHighlandAtmosphere" : basalt ? "BasaltCrownAtmosphere" : dock ? "NullDockAtmosphere" : foundry ? "FoundryAtmosphere" : meridian ? "MeridianAtmosphere" : city ? "NovaCityAtmosphere" : "CrossingsAtmosphere");

        public static CrossingsAtmosphereProfile LoadResource(string name) =>
            JsonUtility.FromJson<CrossingsAtmosphereProfile>(Resources.Load<TextAsset>(name).text);

        public static string MapResource(Spacewars.Simulation.IPlayableTerrain map)
        {
            switch (map)
            {
                case Spacewars.Simulation.ThreeCrossingsMap _: return "CrossingsAtmosphere";
                case Spacewars.Simulation.WhiteMeridianMap _: return "MeridianAtmosphere";
                case Spacewars.Simulation.AntennaCityMap _: return "NovaCityAtmosphere";
                case Spacewars.Simulation.FoundryMap _: return "FoundryAtmosphere";
                case Spacewars.Simulation.BasaltCrownMap _: return "BasaltCrownAtmosphere";
                case Spacewars.Simulation.MossHighlandMap _: return "MossHighlandAtmosphere";
                case Spacewars.Simulation.NereidaMap _: return "NereidaAtmosphere";
                case Spacewars.Simulation.NullDockMap _: return "NullDockAtmosphere";
                case Spacewars.Simulation.DeafMirrorMap _: return "LunarAtmosphere";
                case Spacewars.Simulation.AiTestMap _: return "RangeAtmosphere";
                case Spacewars.Simulation.CrimsonGroveMap _: return "GroveAtmosphere";
                default: return null;
            }
        }
    }

    // Everything is indexed by the match clock. Looking up a restored tick never
    // advances the simulation RNG or replays intervening weather transitions.
    public sealed class CrossingsAtmosphere
    {
        public const string WeatherKey = "spacewars.graphics.weather";
        public const string DaylightKey = "spacewars.graphics.daylight";
        public static bool WeatherEnabled => PlayerPrefs.GetInt(WeatherKey, 1) != 0;
        public static bool DaylightEnabled => PlayerPrefs.GetInt(DaylightKey, 1) != 0;
        public readonly CrossingsAtmosphereProfile Profile;
        public readonly float StartMinute;
        readonly int[] ends;
        readonly float[] cloudSpells;
        readonly PolarSnowfall[] snowfall;
        readonly Vector3[] strengths; // Precipitation, wind-blown material, mist.
        readonly int[] gustStarts, gustLengths;
        readonly int period, offset;
        readonly MeridianDaylight meridianSky;
        Light lastSun;
        Quaternion orbitalBaseRotation, lastOrbitalRotation;
        Color lastFill, lastColor;
        float lastIntensity, lastShadow;

        public CrossingsAtmosphere(CrossingsAtmosphereProfile profile, int seed)
        {
            Profile = profile;
            var random = new System.Random(seed ^ 0x362a59);
            StartMinute = profile.startMinutes[profile.IsMeridian ? WhiteMeridianLightingVariants.Index(seed) : random.Next(profile.startMinutes.Length)];
            if (profile.orbitalSun) return;
            if (profile.IsMeridian) meridianSky = new MeridianDaylight(profile);
            ends = new int[profile.phaseCount];
            strengths = new Vector3[ends.Length];
            cloudSpells = new float[ends.Length];
            if (profile.IsPolar) snowfall = new PolarSnowfall[ends.Length];
            gustStarts = new int[ends.Length];
            gustLengths = new int[ends.Length];
            // Keep weather phases and the starting sun stable for existing seeds.
            var gustRandom = new System.Random(seed ^ 0x4139af);
            bool clear = random.Next(2) == 0;
            for (int i = 0; i < ends.Length; i++, clear = !clear)
            {
                var range = clear ? profile.clearSeconds : profile.weatherSeconds;
                int duration = random.Next(range[0], range[1] + 1);
                period += duration;
                ends[i] = period;
                if (!clear)
                {
                    int type = random.Next(5);
                    float strength = .45f + .55f * (float)random.NextDouble();
                    if (profile.dryClouds && type == 0)
                    {
                        cloudSpells[i] = strength;
                        continue;
                    }
                    if (profile.cloudOnly || profile.occasionalDrizzle)
                    {
                        if (profile.occasionalDrizzle && type == 1)
                            strengths[i].x = .32f + .12f * strength;
                        continue;
                    }
                    if (profile.IsPolar)
                    {
                        snowfall[i] = type == 3 ? PolarSnowfall.Heavy : type == 4 ? PolarSnowfall.Blizzard : PolarSnowfall.Light;
                        strengths[i] = new Vector3(strength, strength, 0);
                        continue;
                    }
                    if (profile.volcanicAsh)
                    {
                        float ash = random.NextDouble() < profile.ashFallChance ? .75f + .25f * strength : 0;
                        strengths[i] = new Vector3(ash, strength, 0);
                        gustLengths[i] = gustRandom.Next(profile.gustSeconds[0], profile.gustSeconds[1] + 1);
                        gustStarts[i] = gustRandom.Next(profile.gustRestSeconds[0], profile.gustRestSeconds[1] + 1);
                        continue;
                    }
                    if (profile.IsMeridian || profile.IsBasalt)
                    {
                        gustLengths[i] = gustRandom.Next(profile.gustSeconds[0], profile.gustSeconds[1] + 1);
                        gustStarts[i] = gustRandom.Next(profile.gustRestSeconds[0], profile.gustRestSeconds[1] + 1);
                        strengths[i] = new Vector3(0, strength, profile.IsBasalt || type < 2 ? strength : 0);
                        continue;
                    }
                    if (profile.urbanRain)
                    {
                        bool shower = profile.IsHighland || type == 4;
                        strengths[i].x = shower ? .85f + .15f * strength : .30f + .15f * strength;
                        if (shower)
                        {
                            gustLengths[i] = gustRandom.Next(profile.showerSeconds[0], profile.showerSeconds[1] + 1);
                            gustStarts[i] = gustRandom.Next(10, duration - gustLengths[i] - 9);
                        }
                        continue;
                    }
                    if (type == 3)
                    {
                        gustLengths[i] = gustRandom.Next(profile.gustSeconds[0], profile.gustSeconds[1] + 1);
                        int margin = (int)profile.transitionSeconds;
                        gustStarts[i] = gustRandom.Next(margin, duration - gustLengths[i] - margin + 1);
                    }
                    strengths[i] = (type < 3 ? Vector3.right : type == 3 ? Vector3.up : Vector3.forward) * strength;
                }
            }
            offset = random.Next(period);
        }

        public PolarSnowfall SnowfallAt(double seconds)
        {
            if (snowfall == null) return PolarSnowfall.Light;
            int index = Array.BinarySearch(ends, (int)((seconds + offset) % period) + 1);
            return snowfall[index < 0 ? ~index : index];
        }

        public float DryCloudCover(double seconds)
        {
            if (!Profile.dryClouds) return 0;
            double t = (seconds + offset) % period;
            int i = Array.BinarySearch(ends, (int)t + 1);
            if (i < 0) i = ~i;
            int start = i == 0 ? 0 : ends[i - 1];
            float edge = (float)Math.Min(t - start, ends[i] - t);
            return cloudSpells[i] * Mathf.SmoothStep(0, 1, edge / Profile.transitionSeconds);
        }

        public Vector3 Weather(double seconds) => Weather(seconds, seconds);

        public Vector3 Weather(double seconds, double skySeconds)
        {
            if (Profile.orbitalSun) return Vector3.zero;
            double t = (seconds + offset) % period;
            int i = Array.BinarySearch(ends, (int)t + 1);
            if (i < 0) i = ~i;
            float age = (float)(t - (i == 0 ? 0 : ends[i - 1]));
            if (Profile.IsPolar)
            {
                float minute = (float)((skySeconds / 60 + StartMinute) % Profile.cycleMinutes);
                float duration = ends[i] - (i == 0 ? 0 : ends[i - 1]);
                float envelope = Mathf.SmoothStep(0, 1, Mathf.Min(age, duration-age)/Profile.transitionSeconds);
                return new Vector3(strengths[i].x * WindowStrength(minute, Profile.eveningWindowMinutes, Profile.cycleMinutes),
                    strengths[i].y * WindowStrength(minute, Profile.morningWindowMinutes, Profile.cycleMinutes), 0) * envelope;
            }
            if (Profile.volcanicAsh)
            {
                if (gustLengths[i] == 0) return Vector3.zero;
                float duration = ends[i] - (i == 0 ? 0 : ends[i - 1]);
                float envelope = Mathf.SmoothStep(0, 1, Mathf.Min(age, duration - age) / Profile.transitionSeconds);
                float gustAge = age % (gustStarts[i] + gustLengths[i]) - gustStarts[i];
                float gust = age - gustAge + gustLengths[i] <= duration
                    ? Mathf.SmoothStep(0, 1, Mathf.Min(gustAge, gustLengths[i] - gustAge) / 3f) : 0;
                return new Vector3(strengths[i].x, strengths[i].y * (.28f + .72f * gust), 0) * envelope;
            }
            if (meridianSky != null || Profile.IsBasalt)
            {
                if (gustLengths[i] == 0) return Vector3.zero;
                float duration = ends[i] - (i == 0 ? 0 : ends[i - 1]);
                float duskOrDawn = (float)((skySeconds / 60 + StartMinute) % Profile.cycleMinutes);
                float morning = WindowStrength(duskOrDawn, Profile.morningWindowMinutes, Profile.cycleMinutes);
                float mist = strengths[i].z > 0 ? morning : 0;
                float gustAge = age % (gustLengths[i] + gustStarts[i]);
                float gustStart = age - gustAge;
                float fadeSeconds = Profile.IsBasalt ? gustLengths[i] * .38f : 3f;
                float gust = gustStart + gustLengths[i] <= duration
                    ? Mathf.SmoothStep(0, 1, Mathf.Clamp01(Mathf.Min(gustAge, gustLengths[i] - gustAge) / fadeSeconds)) : 0;
                float bank = Mathf.SmoothStep(0, 1, Mathf.Clamp01(Mathf.Min(age, duration - age) / Profile.transitionSeconds));
                float windWindow = Profile.IsBasalt ? WindowStrength(duskOrDawn, Profile.eveningWindowMinutes, Profile.cycleMinutes) : 1 - mist;
                return new Vector3(0, strengths[i].y * gust * windWindow, strengths[i].z * mist * bank);
            }
            int last = (i + ends.Length - 1) % ends.Length;
            if (Profile.urbanRain && gustLengths[i] > 0)
            {
                float elapsed = age - gustStarts[i];
                float edge = Mathf.Min(elapsed, gustLengths[i] - elapsed);
                return Vector3.right * strengths[i].x * Mathf.SmoothStep(0, 1, edge / 5f);
            }
            float mix = Mathf.SmoothStep(0, 1, Mathf.Clamp01(age / Profile.transitionSeconds));
            // Slow variation within a spell; keep the phase boundaries continuous.
            float previousAge = ends[last] - (last == 0 ? 0 : ends[last - 1]);
            float Envelope(float ageInPhase) => .84f + .16f * Mathf.Cos(ageInPhase / 19f);
            var weather = Vector3.Lerp((Profile.urbanRain && gustLengths[last] > 0 ? Vector3.zero : strengths[last]) * Envelope(previousAge + age),
                strengths[i] * Envelope(age), mix);
            weather.y = 0;
            if (gustLengths[i] > 0)
            {
                float elapsed = age - gustStarts[i];
                float remaining = gustLengths[i] - elapsed;
                float fade = Mathf.SmoothStep(0, 1, Mathf.Clamp01(Mathf.Min(elapsed,remaining) / 3f));
                weather.y = strengths[i].y * fade;
            }
            return weather;
        }

        static float WindowStrength(float minute, int[] window, float cycle)
        {
            if (minute >= cycle + window[0]) minute -= cycle;
            return Mathf.SmoothStep(0, 1, Mathf.InverseLerp(window[0], window[1], minute)) *
                (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(window[2], window[3], minute)));
        }

        internal float VehicleDustStrength(double seconds)
        {
            float rain = Weather(seconds).x;
            return rain > 0 ? 0 : 1 - Mathf.Clamp01(RoadWetness(seconds, 0));
        }

        // Sample recent rain on the match clock, including after a replay seek.
        public float RoadWetness(double seconds, float rain)
        {
            float wet = rain;
            for (int lag = 6; lag <= 36; lag += 6)
                wet = Mathf.Max(wet, Weather(Math.Max(0, seconds - lag)).x * (1 - lag / 42f));
            return wet;
        }

        public void Illuminate(Light sun, double seconds, float rain)
        {
            float phase = (float)(((seconds / 60 + StartMinute) / Profile.cycleMinutes) % 1);
            if (Profile.orbitalSun)
            {
                // A graphics-settings rebind supplies a new base direction for the orbit.
                if (lastSun != sun || sun.transform.rotation != lastOrbitalRotation)
                    orbitalBaseRotation = Profile.orbitalElevation > 0
                        ? Quaternion.Euler(Profile.orbitalElevation,sun.transform.eulerAngles.y,0) : sun.transform.rotation;
                sun.transform.rotation = Quaternion.AngleAxis(360 * phase, Vector3.up) * orbitalBaseRotation;
                lastOrbitalRotation = sun.transform.rotation;
                lastSun = sun;
                return;
            }
            if (meridianSky != null)
            {
                meridianSky.Sample(phase, out var rotation, out var direct, out var ambient, out var power, out var opacity);
                sun.transform.rotation = rotation;
                sun.color = direct;
                sun.intensity = power;
                sun.shadowStrength = opacity;
                if (lastSun != sun || ColorChanged(ambient, RenderSettings.ambientLight)) RenderSettings.ambientLight = ambient;
                lastSun = sun;
                return;
            }
            var keys = Profile.light;
            int next = 1;
            while (next < keys.Length - 1 && keys[next].at < phase) next++;
            var a = keys[next - 1];
            var b = keys[next];
            float t = Mathf.InverseLerp(a.at, b.at, phase);
            float night = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.53f, .65f, phase)) *
                (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.88f, 1, phase)));
            float saturation = Mathf.Lerp(a.saturation, b.saturation, t);
            float hue = Profile.IsPolar
                ? Mathf.Lerp(.086f, .97f - 1, WindowStrength(phase * Profile.cycleMinutes, Profile.eveningWindowMinutes, Profile.cycleMinutes))
                : .086f;
            Color warm = Color.HSVToRGB(Mathf.Repeat(hue,1), saturation, 1);
            Color cool = Color.HSVToRGB(.61f, saturation + .14f, 1);
            float coolMix = night;
            if (Profile.urbanRain || Profile.IsBasalt || Profile.IsPolar)
            {
                float morning = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.10f, .27f, phase));
                float dawn = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.88f, 1, phase));
                coolMix = Mathf.Max(night, Mathf.Max(morning, dawn));
            }
            Color color = Color.Lerp(Color.Lerp(warm, cool, coolMix), new Color(.84f,.89f,.96f), rain * .6f);
            sun.transform.rotation = Quaternion.Euler(Mathf.Lerp(a.elevation,b.elevation,t), Mathf.Lerp(a.azimuth,b.azimuth,t), 0);
            float intensity = Mathf.Lerp(a.intensity,b.intensity,t) * (1 - .28f * rain);
            float shadow = Mathf.Lerp(a.shadow,b.shadow,t) * (1 - .4f * rain);
            // Quantize only the expensive environment update. A rotating key light
            // still advances each frame, including when the fill has not changed.
            Color fill = Color.HSVToRGB(.59f, .16f + .1f * night, Mathf.Lerp(a.ambient,b.ambient,t));
            bool first = lastSun != sun;
            if (first || ColorChanged(fill, lastFill)) RenderSettings.ambientLight = lastFill = fill;
            if (first || ColorChanged(color, lastColor)) sun.color = lastColor = color;
            if (first || Mathf.Abs(intensity-lastIntensity) > .001f) sun.intensity = lastIntensity = intensity;
            if (first || Mathf.Abs(shadow-lastShadow) > .001f) sun.shadowStrength = lastShadow = shadow;
            lastSun = sun;
        }

        static bool ColorChanged(Color a, Color b) =>
            Mathf.Abs(a.r-b.r) + Mathf.Abs(a.g-b.g) + Mathf.Abs(a.b-b.b) > .002f;
    }
}
