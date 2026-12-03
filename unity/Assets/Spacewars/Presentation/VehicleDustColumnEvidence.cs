#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class GroundTrailVideoEvidence
    {
        static NavPoint[] DustComparisonLanes(PlayableProfile profile, OfflineMatchConfiguration config, int count)
        {
            // Validate the same compact salt-basin lanes used by the trail-density witness.
            var map = profile.AuthoredMap;
            var center = new NavPoint(-7.4, -19.4);
            var positions = new List<NavPoint>();
            var geometry = new NavGeometry(profile.ArenaHalfExtent, map.MovementBlockers.ToArray(), 1);
            double radius = new[] { PlayableEntityKind.Tank, PlayableEntityKind.Shkval, PlayableEntityKind.Explorer }
                .Max(kind => PlayableUnitRules.Radius(profile, kind));
            for (int z = -5; z <= 5; z++)
            for (int x = -5; x <= 5; x++)
            {
                var point = new NavPoint(center.X + 2.4*x, center.Z + 2.4*z);
                var end = new NavPoint(point.X + 14, point.Z);
                if (geometry.SegmentFree(point,end,radius) && map.SupportsSweep(point,end,radius) &&
                    GroundTrailSurface.At(map,point) == GroundTrailSurfaceKind.Salt &&
                    config.Sites.All(site => Distance(point,site.Position) > TerritoryRules.Radius(profile,site.Kind)+radius+1))
                    positions.Add(point);
            }
            return positions.Count >= count ? positions.OrderBy(a => Distance(a, center)).Take(count).ToArray() : null;
        }

        IEnumerator CompareDust(Camera camera, PlayableProfile profile)
        {
            // Capture the movement once from the ordinary threaded authority. The timed passes replay
            // exactly these views; readback and film encoding happen only after the comparison.
            var recorded = new List<PlayableSnapshot>();
            long firstMotion = -1;
            double deadline = Time.realtimeSinceStartupAsDouble + 60;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                routes.Service(runtime, profile.NavigationRequestsPerFrame);
                var view = runtime.ParticipantView("player-1");
                if (view.Failure != null || routes.LastProjectionFailure != null)
                    throw new InvalidOperationException(view.Failure + " " + routes.LastProjectionFailure);
                if (firstMotion < 0 && GroundTrailDensity.VisibleMovingGroundCount(view) > 0) firstMotion = view.Tick;
                if (firstMotion >= 0 && (recorded.Count == 0 || view.Tick > recorded[recorded.Count-1].Tick)) recorded.Add(view);
                if (firstMotion >= 0 && view.Tick >= firstMotion + 180) break;
                yield return null;
            }
            if (recorded.Count < 60 || recorded.Max(GroundTrailDensity.VisibleMovingGroundCount) < 20)
                throw new InvalidOperationException("Insufficient moving column");
            runtime.RequestStop();
            runtime.Dispose();
            runtime = null;
            bool previous = NativeGraphicsSettings.VehicleDustEnabled;
            int[] enabledPasses = {0, 1, 1, 0, 1, 0, 0, 1};
            try
            {
                var rows = new List<string>();
                rows.Add("pass,enabled,tick,moving,particles,frame_ms");
                for (int pass = -1; pass < enabledPasses.Length; pass++)
                {
                    bool enabled = pass < 0 || enabledPasses[pass] != 0;
                    NativeGraphicsSettings.VehicleDustEnabled = enabled;
                    world.ResetDustComparison();
                    int index = 0;
                    double began = Time.realtimeSinceStartupAsDouble;
                    while (true)
                    {
                        long tick = recorded[0].Tick + (long)((Time.realtimeSinceStartupAsDouble - began)*30);
                        if (tick > recorded[recorded.Count-1].Tick) break;
                        while (index+1 < recorded.Count && recorded[index+1].Tick <= tick) index++;
                        var view = recorded[index];
                        ShowDustView(view, camera);
                        int particles = world.DustParticleCount;
                        yield return null;
                        if (pass >= 0 && view.Tick >= firstMotion+15 && GroundTrailDensity.VisibleMovingGroundCount(view) > 0)
                            rows.Add(FormattableString.Invariant($"{pass},{(enabled?1:0)},{view.Tick},{GroundTrailDensity.VisibleMovingGroundCount(view)},{particles},{Time.unscaledDeltaTime*1000d:R}"));
                    }
                }
                File.WriteAllLines(Path.Combine(output,"dust-frames.csv"), rows);
                var file = Path.Combine(output,"film");
                Directory.CreateDirectory(file);
                target = new RenderTexture(1280,800,24);
                target.Create();
                camera.targetTexture = target;
                pixels = new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
                foreach (bool enabled in new[] {false,true})
                {
                    NativeGraphicsSettings.VehicleDustEnabled = enabled;
                    world.ResetDustComparison();
                    int frame = 0;
                    long next = recorded[0].Tick;
                    foreach (var view in recorded)
                    {
                        ShowDustView(view, camera);
                        if (view.Tick < next) continue;
                        next += 2;
                        camera.Render();
                        var prior = RenderTexture.active;
                        RenderTexture.active = target;
                        pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                        pixels.Apply();
                        RenderTexture.active = prior;
                        File.WriteAllBytes(Path.Combine(file,(enabled?"on-":"off-")+(frame++).ToString("D3")+".png"),pixels.EncodeToPNG());
                        yield return null;
                    }
                }
                camera.targetTexture = null;
                File.WriteAllText(Path.Combine(output,"capture-complete.txt"), "views="+recorded.Count+"; peak moving="+recorded.Max(GroundTrailDensity.VisibleMovingGroundCount));
            }
            finally { NativeGraphicsSettings.VehicleDustEnabled = previous; }
            Application.Quit(0);
        }

        void ShowDustView(PlayableSnapshot view, Camera camera)
        {
            world.Fog.Update(view.Vision, Time.unscaledDeltaTime);
            world.RenderSites(view, camera);
            foreach (var unit in view.Entities)
            {
                if (!world.Actors.TryGetValue(unit.Id, out var actor)) actor = world.Tank(unit.Id, true, unit.Kind);
                actor.Health.parent.gameObject.SetActive(false);
                actor.Root.position = world.Point(unit.Position);
                actor.Hull.localRotation = Quaternion.Euler(0,90-(float)unit.HullHeading*Mathf.Rad2Deg,0);
            }
            world.RenderGroundTrails(view, camera);
        }
    }

    public sealed partial class PlayableWorld
    {
        internal void ResetDustComparison() { ClearGroundTrails(); ResetDustMotion(); }
        internal int DustParticleCount => dust ? dust.particleCount : 0;
    }
}
#endif
