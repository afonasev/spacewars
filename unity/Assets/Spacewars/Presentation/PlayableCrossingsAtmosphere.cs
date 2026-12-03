using System.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        static readonly int CityWetness = Shader.PropertyToID("_NovaCityWetness");
        static readonly int CloudShape = Shader.PropertyToID("_CloudShape");
        static readonly int HighlandWeather = Shader.PropertyToID("_HighlandWeather");
        CrossingsAtmosphere atmosphere;
        CrossingsWeatherField weatherField;
        PlayableWorld fieldWorld;
        PlayableRuntime atmosphereRuntime;
        Light atmosphereSun;
        AudioSource weatherRain, weatherWind;
        AudioClip rainLoop, windLoop;
        AudioClip rumbleLoop;
        AudioSource weatherRumble;
        double previousSkyTickSeconds, skySeconds, displayedSkySeconds, appliedSkySeconds = double.NegativeInfinity;
        double wetnessClock = double.NegativeInfinity;
        float appliedRain = -1;
        bool daylightAdvancing;
        Quaternion appliedSunRotation;

        #if DEVELOPMENT_BUILD || UNITY_EDITOR
        internal double? ReviewAtmosphereSeconds { get; set; }
        internal bool ReviewSuppressWeather { get; set; }
        internal bool RevealWeatherForInspection { get; set; }
#endif

        void UpdateAtmosphere()
        {
            if (localCoordinator != null) return;
            var map = profile?.AuthoredMap;
            bool polar = map is NereidaMap;
            bool highland = map is MossHighlandMap;
            string resource = CrossingsAtmosphereProfile.MapResource(map);
            bool airless = map is NullDockMap || map is DeafMirrorMap;
            bool city = map is AntennaCityMap;
            bool foundry = map is FoundryMap;
            if (inLobby || preparing || returningToLobby || quitting || runtime == null ||
                resource == null || view == null || !cameraView)
            {
                if (atmosphere != null)
                {
                    if (atmosphereSun && resource != null)
                        ActiveLighting.ApplyScene(atmosphereSun);
                    EndAtmosphere();
                }
                return;
            }
            double seconds = PlayableRuntime.MatchSecondsAt(view.Tick);
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            seconds = ReviewAtmosphereSeconds ?? seconds;
#endif
            if (runtime != atmosphereRuntime || atmosphere == null)
            {
                EndAtmosphere();
                atmosphere = new CrossingsAtmosphere(CrossingsAtmosphereProfile.LoadResource(resource), runtime.MatchSeed);
                var sky = atmosphere.Profile;
                Shader.SetGlobalVector(CloudShape, new Vector4(Mathf.Clamp(sky.cloudEdgeInset, 0, .17f),
                    1f/Mathf.Max(1f, sky.cloudCellMetres), Mathf.Clamp01(sky.cloudShadowStrength), 0));
                atmosphereRuntime = runtime;
                atmosphereSun = GetComponentsInChildren<Light>().FirstOrDefault(light => light.type == LightType.Directional);
                daylightAdvancing = CrossingsAtmosphere.DaylightEnabled;
                skySeconds = daylightAdvancing ? seconds : 0;
                if (!airless && !atmosphere.Profile.cloudOnly && !NativeSilentStartup.IsSilent && CrossingsAtmosphere.WeatherEnabled)
                    LoadWeatherLoops();
                displayedSkySeconds = skySeconds;
                previousSkyTickSeconds = seconds;
            }
            bool advance = CrossingsAtmosphere.DaylightEnabled;
            if (daylightAdvancing && advance)
                skySeconds = System.Math.Max(0, skySeconds + seconds - previousSkyTickSeconds);
            previousSkyTickSeconds = seconds;
            daylightAdvancing = advance;
            Vector3 strengths = CrossingsAtmosphere.WeatherEnabled ? atmosphere.Weather(seconds, skySeconds) : Vector3.zero;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if (ReviewSuppressWeather) strengths = Vector3.zero;
#endif
            // Match snapshots can arrive in batches. Ease only the presentation
            // clock between them; an explicit seek or a pause must be exact.
            double error = skySeconds - displayedSkySeconds;
            bool snap = !advance || view.Paused || System.Math.Abs(error) > 2;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            snap |= ReviewAtmosphereSeconds.HasValue;
#endif
            displayedSkySeconds = snap ? skySeconds : displayedSkySeconds + error * (1 - System.Math.Exp(-Time.unscaledDeltaTime * 8));
            // Graphics settings can rebind the initial palette while the match clock is frozen.
            bool rebound = atmosphereSun && atmosphereSun.transform.rotation != appliedSunRotation;
            float cloudCover = foundry || polar ? 0 : strengths.x;
            if (atmosphereSun && (rebound || System.Math.Abs(displayedSkySeconds - appliedSkySeconds) >= .004 ||
                Mathf.Abs(cloudCover - appliedRain) >= .002f || (cloudCover == 0 && appliedRain != 0)))
            {
                atmosphere.Illuminate(atmosphereSun, displayedSkySeconds, cloudCover);
                appliedSunRotation = atmosphereSun.transform.rotation;
                appliedSkySeconds = displayedSkySeconds;
                appliedRain = cloudCover;
            }
            if (airless) return;
            bool rainSurface = highland || city || map is ThreeCrossingsMap || map is CrimsonGroveMap;
            if (rainSurface || atmosphere.Profile.dryClouds)
            {
                bool showWet = CrossingsAtmosphere.WeatherEnabled;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                if (ReviewSuppressWeather) showWet = false;
#endif
                double sample = showWet ? seconds : double.NegativeInfinity;
                if (sample != wetnessClock)
                {
                    float wetness = showWet && rainSurface ? atmosphere.RoadWetness(seconds, strengths.x) : 0;
                    float clouds = highland ? 1 : atmosphere.DryCloudCover(seconds);
                    Shader.SetGlobalFloat("_FrontierWetness", wetness);
                    if (highland || atmosphere.Profile.dryClouds) Shader.SetGlobalVector(HighlandWeather, showWet
                        ? new Vector4((float)seconds, clouds, highland ? wetness : 0, strengths.x) : Vector4.zero);
                    if (city) Shader.SetGlobalFloat(CityWetness, wetness);
                    wetnessClock = sample;
                }
            }
            if (strengths.sqrMagnitude > .00001f)
            {
                if (localPresentations.Count == 0) DrawWeather(this, map, seconds, strengths);
                else foreach (var seat in localPresentations) DrawWeather(seat, map, seconds, strengths);
            }
            MixWeather(strengths, !paused && !view.Paused && !ResultsVisible);
        }

        void DrawWeather(PlayableBootstrap seat, IPlayableTerrain map, double seconds, Vector3 strengths)
        {
            if (seat.world == null || !seat.cameraView) return;
            if (seat.fieldWorld != seat.world || seat.weatherField == null)
            {
                seat.weatherField?.Dispose();
                seat.weatherField = new CrossingsWeatherField(map, atmosphere.Profile, seat.world.Fog.Texture, (float)profile.CameraMaxZoom);
                seat.fieldWorld = seat.world;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (RevealWeatherForInspection) seat.weatherField.RevealForInspection();
#endif
            seat.weatherField.Draw(seat.cameraView, seconds, strengths, atmosphere.SnowfallAt(seconds));
        }

        void MixWeather(Vector3 strengths, bool active)
        {
            if (NativeSilentStartup.IsSilent) return;
            float gain = active ? atmosphere.Profile.weatherVolume * NativeAudioSettings.Weather : 0;
            if (gain > 0 && strengths.sqrMagnitude > .00001f && !windLoop) LoadWeatherLoops();
            if (atmosphere.Profile.volcanicAsh)
            {
                if (!CrossingsAtmosphere.WeatherEnabled) gain = 0;
                if (gain > 0 && !rumbleLoop) LoadWeatherLoops();
                float proximity = 0;
                if (gain > 0 && profile.AuthoredMap is FoundryMap foundry)
                {
                    // The RTS listener follows the camera focus on the ground.
                    var ray = cameraView.ViewportPointToRay(new Vector3(.5f, .5f, 0));
                    var focus = ray.GetPoint(-ray.origin.y / ray.direction.y);
                    var point = new NavPoint(focus.x, focus.z);
                    foreach (var channel in foundry.Lava)
                    {
                        double distance = channel.Contains(point) ? 0 : System.Math.Sqrt(channel.BoundaryDistanceSquared(point));
                        proximity = Mathf.Max(proximity, 1 - Mathf.Clamp01((float)distance / atmosphere.Profile.rumbleRange));
                    }
                }
                MixWeatherLoop(ref weatherRumble, rumbleLoop, gain * proximity);
                MixWeatherLoop(ref weatherWind, windLoop, gain * (.09f + .21f * strengths.x + .7f * strengths.y));
                return;
            }
            if (!atmosphere.Profile.IsPolar) MixWeatherLoop(ref weatherRain, rainLoop, gain * strengths.x);
            MixWeatherLoop(ref weatherWind, windLoop, gain * (strengths.y + .24f * strengths.z));
        }

        void LoadWeatherLoops()
        {
            rumbleLoop = atmosphere.Profile.volcanicAsh ? Resources.Load<AudioClip>("FoundryRumble") : null;
            rainLoop = atmosphere.Profile.IsPolar || atmosphere.Profile.IsBasalt || atmosphere.Profile.IsMeridian || atmosphere.Profile.volcanicAsh ? null : Resources.Load<AudioClip>("CrossingsRain");
            windLoop = Resources.Load<AudioClip>("CrossingsWind");
        }

        void MixWeatherLoop(ref AudioSource source, AudioClip clip, float gain)
        {
            if (gain <= .0001f)
            {
                if (source && source.isPlaying) source.Stop();
                return;
            }
            if (!source)
            {
                source = gameObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.loop = true;
                source.spatialBlend = 0;
                source.clip = clip;
            }
            source.volume = gain;
            if (source.clip && !source.isPlaying) source.Play();
        }

        void EndAtmosphere()
        {
            if (atmosphere?.Profile.IsHighland == true || atmosphere?.Profile.dryClouds == true) Shader.SetGlobalVector(HighlandWeather, Vector4.zero);
            if (atmosphere?.Profile.urbanRain == true) Shader.SetGlobalFloat(CityWetness, 0);
            Shader.SetGlobalFloat("_FrontierWetness", 0);
            Shader.SetGlobalVector(CloudShape, Vector4.zero);
            atmosphere = null;
            atmosphereRuntime = null;
            fieldWorld = null;
            weatherField?.Dispose();
            weatherField = null;
            if (weatherRain) { weatherRain.Stop(); Destroy(weatherRain); }
            if (weatherWind) { weatherWind.Stop(); Destroy(weatherWind); }
            if (weatherRumble) { weatherRumble.Stop(); Destroy(weatherRumble); }
            rainLoop = windLoop = rumbleLoop = null;
            atmosphereSun = null;
            appliedSkySeconds = double.NegativeInfinity;
            appliedRain = -1;
            wetnessClock = double.NegativeInfinity;
        }
    }
}
