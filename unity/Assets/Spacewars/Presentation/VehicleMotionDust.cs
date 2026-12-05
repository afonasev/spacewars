using System;
using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Spacewars.Presentation
{
    [Serializable]
    internal sealed class VehicleDustProfile
    {
        public string id;
        public int sampleTicks, particleLimit;
        public float lifetime, opacity, size, lift;
        public static VehicleDustProfile Load()
        {
            var value = JsonUtility.FromJson<VehicleDustProfile>(Resources.Load<TextAsset>("VehicleDustProfile").text);
            if (value.id != "vehicle-motion-dust-v1" || value.sampleTicks < 1 || value.particleLimit < 2 ||
                !(value.lifetime > 0 && value.size > 0 && value.lift >= 0 && value.opacity > 0 && value.opacity <= 1))
                throw new InvalidOperationException("Invalid vehicle dust profile");
            return value;
        }
    }

    public sealed partial class PlayableWorld
    {
        VehicleDustProfile dustArt;
        ParticleSystem dust;
        Material dustMaterial;
        Mesh dustQuad;
        Dictionary<int, NavPoint> dustPrevious = new Dictionary<int, NavPoint>();
        Dictionary<int, NavPoint> dustCurrent = new Dictionary<int, NavPoint>();
        CrossingsAtmosphere dustAtmosphere;
        bool dustWeatherResolved;
        long dustGeneration = -1, dustTick = -1, dustSample = -1;

        void ClearVehicleDust()
        {
            if (dust) ReleaseWorldObject(dust.gameObject);
            if (dustMaterial) ReleaseWorldObject(dustMaterial);
            dust = null;
            dustMaterial = null;
            if (dustQuad) ReleaseWorldObject(dustQuad);
            dustQuad = null;
            dustAtmosphere = null;
            dustWeatherResolved = false;
            ResetDustMotion();
        }

        void ResetDustMotion()
        {
            if (dust) dust.Clear(false);
            dustPrevious.Clear();
            dustCurrent.Clear();
            dustSample = dustTick = -1;
        }

        float DryGround(PlayableSnapshot view)
        {
            if (!CrossingsAtmosphere.WeatherEnabled) return 1;
            if (!dustWeatherResolved)
            {
                dustWeatherResolved = true;
                var resource = CrossingsAtmosphereProfile.MapResource(profile.AuthoredMap);
                if (resource != null)
                {
                    var weather = CrossingsAtmosphereProfile.LoadResource(resource);
                    if (!weather.orbitalSun && !weather.IsBasalt && !weather.IsPolar && !weather.IsMeridian && !weather.volcanicAsh)
                        dustAtmosphere = new CrossingsAtmosphere(weather, view.Seed);
                }
            }
            if (dustAtmosphere == null) return 1;
            return dustAtmosphere.VehicleDustStrength(view.Tick / 30d);
        }

        void RenderVehicleDust(PlayableSnapshot view, Camera camera)
        {
            if (!camera || !NativeGraphicsSettings.VehicleDustEnabled || camera.orthographicSize >= ModelDetailProfile.Current.trailHideZoom)
            {
                if (dustTick >= 0) ResetDustMotion();
                return;
            }
            if (dustGeneration != view.Generation || view.Tick < dustTick)
            {
                ResetDustMotion();
                dustAtmosphere = null;
                dustWeatherResolved = false;
                dustGeneration = view.Generation;
            }
            if (view.Tick == dustTick) return;
            if (dust && dust.particleCount > 0 && dustTick >= 0)
                dust.Simulate(Mathf.Min((view.Tick - dustTick) / 30f, dustArt.lifetime + 1), false, false, false);
            dustTick = view.Tick;
            dustArt ??= VehicleDustProfile.Load();
            long elapsed = view.Tick - dustSample;
            if (dustSample >= 0 && elapsed < dustArt.sampleTicks) return;
            float seconds = elapsed / 30f;
            bool continuous = dustSample >= 0 && seconds <= dustArt.lifetime && !view.Paused;
            dustSample = view.Tick;
            int divisor = GroundTrailDensity.Divisor(view, ModelDetailProfile.Current);
            float dryness = -1;
            dustCurrent.Clear();
            for (int i = 0; i < view.Entities.Count; i++)
            {
                var unit = view.Entities[i];
                if (PlayableUnitRules.Aircraft(unit.Kind) ||
                    unit.Health <= 0 || unit.MaterializationProgress < 1 || unit.Id % divisor != 0 ||
                    (view.Vision != null && !view.Vision.IsVisible(unit.Position))) continue;
                NavPoint position = unit.Position;
                var ground = unit.Location.HasValue ? PointOnSurface(unit.Location.Value) : Point(position);
                var screen = camera.WorldToViewportPoint(ground);
                if (screen.z <= 0 || screen.x < 0 || screen.x > 1 || screen.y < 0 || screen.y > 1) continue;
                dustCurrent[unit.Id] = position;
                if (!continuous || !dustPrevious.TryGetValue(unit.Id, out var from)) continue;
                var delta = new Vector3((float)(position.X - from.X), 0, (float)(position.Z - from.Z));
                float distance = delta.magnitude;
                if (distance < .001f || distance >= 10) continue;
                if (dryness < 0) dryness = DryGround(view);
                if (dryness <= 0) continue;
                float relativeSpeed = Mathf.Clamp01(distance / (seconds * (float)PlayableUnitRules.Speed(profile, unit)));
                float radius = (float)FactoryReleaseRules.ModelRadius(profile, unit.Kind);
                var direction = delta / distance;
                var side = new Vector3(-direction.z, 0, direction.x);
                // One diffuse wake per stretch of travel. Stagger the contact along the last
                // displacement and vary its side so adjacent vehicles never stamp matching pairs.
                uint seed = DustSeed(unit.Id, view.Tick);
                float phase = (seed & 255) / 255f;
                float lateral = ((seed >> 8 & 255) / 127.5f - 1) * .28f;
                var rear = ground - direction * (.73f * radius + distance * (.30f + .35f * phase));
                var contact = rear + side * (radius * lateral);
                var point = new NavPoint(contact.x, contact.z);
                var surface = DustSurface(point, unit.Location);
                if (surface != GroundTrailSurfaceKind.Sand && surface != GroundTrailSurfaceKind.Salt &&
                    surface != GroundTrailSurfaceKind.Slag) continue;
                if (view.Vision != null && !view.Vision.IsVisible(point)) continue;
                contact.y = unit.Location.HasValue ? PointOnSurface(new NavLocation(point, unit.Location.Value.SurfaceId)).y : Point(point).y;
                EmitDust(contact, direction, radius, distance, relativeSpeed, dryness, surface, seed);
            }
            (dustPrevious, dustCurrent) = (dustCurrent, dustPrevious);
        }

        GroundTrailSurfaceKind DustSurface(NavPoint point, NavLocation? location)
        {
            var map = profile.AuthoredMap;
            if (location.HasValue && map != null)
            {
                // A bridge can cover a second drivable layer at the same XZ.
                var top = map.SupportAt(point);
                if (top != null && top.SurfaceId == location.Value.SurfaceId) return TrailSurface(point, top);
                if (top != null)
                    foreach (var support in map.Supports)
                        if (support.SurfaceId == location.Value.SurfaceId && support.Contains(point))
                            return TrailSurface(point, support);
            }
            return TrailSurface(point);
        }

        static uint DustSeed(int id, long tick)
        {
            uint value = unchecked((uint)id * 0x9e3779b9u + (uint)tick);
            value = unchecked((value ^ (value >> 16)) * 0x85ebca6bu);
            return value ^ (value >> 13);
        }

        void EmitDust(Vector3 contact, Vector3 direction, float radius, float distance, float speed,
            float dryness, GroundTrailSurfaceKind surface, uint seed)
        {
            if (!dust) CreateDustRenderer();
            float variation = (seed >> 16 & 255) / 255f;
            float drift = (seed >> 24) / 127.5f - 1;
            var side = new Vector3(-direction.z, 0, direction.x);
            var color = surface == GroundTrailSurfaceKind.Salt ? new Color(.86f,.83f,.73f)
                : profile.AuthoredMap is BasaltCrownMap || profile.AuthoredMap is FoundryMap ? new Color(.59f,.55f,.52f) : new Color(.84f,.67f,.46f);
            color.a = dryness * dustArt.opacity * Mathf.Lerp(.36f, 1, speed);
            float width = radius * dustArt.size * Mathf.Lerp(.75f, 1.18f, speed);
            // Overlap even on the fast scout: during one sample period it can move
            // farther than the visible core of a chassis-sized round billboard.
            float length = Mathf.Max(width * 1.65f, Mathf.Min(3.0f * distance, 3.2f * radius));
            var puff = new ParticleSystem.EmitParams {
                position = contact + Vector3.up * dustArt.lift,
                velocity = -direction * (.18f * speed) + side * (.24f * drift) + Vector3.up * dustArt.lift,
                startColor = color,
                rotation3D = new Vector3(0, -Mathf.Atan2(direction.z, direction.x) * Mathf.Rad2Deg + drift * 9, 0),
                startLifetime = dustArt.lifetime * Mathf.Lerp(.46f, 1, speed) * (.90f + .2f * variation),
                startSize3D = new Vector3(length, 1, width * (.88f + .24f * variation))
            };
            dust.Emit(puff, 1);
        }

        void CreateDustRenderer()
        {
            var obj = new GameObject("Vehicle motion dust");
            obj.transform.SetParent(root, false);
            obj.layer = presentationLayer;
            dust = obj.AddComponent<ParticleSystem>();
            dust.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = dust.main;
            main.playOnAwake = false;
            main.startSize3D = true;
            main.startRotation3D = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = dustArt.particleLimit;
            var emission = dust.emission;
            emission.enabled = false;
            var shape = dust.shape;
            shape.enabled = false;
            var fade = dust.colorOverLifetime;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(.75f, 0), new GradientAlphaKey(1, .17f), new GradientAlphaKey(0, 1) });
            fade.color = gradient;
            fade.enabled = true;
            var size = dust.sizeOverLifetime;
            size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0, .96f, 1, 1.42f));
            size.enabled = true;
            var renderer = obj.GetComponent<ParticleSystemRenderer>();
            dustQuad = new Mesh { name = "Ground-aligned dust wisp" };
            dustQuad.vertices = new[] { new Vector3(-.5f,0,-.5f), new Vector3(.5f,0,-.5f),
                new Vector3(.5f,0,.5f), new Vector3(-.5f,0,.5f) };
            dustQuad.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            dustQuad.triangles = new[] { 0,2,1, 0,3,2 };
            dustQuad.RecalculateBounds();
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = dustQuad;
            renderer.alignment = ParticleSystemRenderSpace.Local;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            dustMaterial = new Material(Resources.Load<Shader>("VehicleMotionDust"));
            dustMaterial.SetTexture("_FogMask", Fog.Texture);
            dustMaterial.SetFloat("_Extent", (float)profile.ArenaHalfExtent);
            renderer.sharedMaterial = dustMaterial;
        }
    }
}
