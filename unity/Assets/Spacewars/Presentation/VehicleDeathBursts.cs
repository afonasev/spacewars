using System;
using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableWorld
    {
        sealed class VehicleBurst
        {
            public Transform Hull;
            public MeshRenderer Flame;
            public Vector3 Start, FirstPose, Offset;
            public Quaternion StartRotation;
            public NavPoint Position;
            public long Death, Swap, End;
            public float Strength, Radius;
            public bool VisibleThisFrame;
        }

        readonly Dictionary<int, VehicleBurst> vehicleBursts = new Dictionary<int, VehicleBurst>();
        readonly List<int> finishedBursts = new List<int>();
        readonly MaterialPropertyBlock burstProperties = new MaterialPropertyBlock();
        Mesh burstParticles;
        Material burstMaterial;
        long burstGeneration = -1, burstTick = -1;

        bool ShowingIntactHull(int id) => vehicleBursts.TryGetValue(id, out var burst) && burst.Hull;

        void RenderVehicleBursts(PlayableSnapshot view, bool wrecksEnabled)
        {
            if (view.Generation != burstGeneration || view.Tick < burstTick) ClearVehicleBursts();
            burstGeneration = view.Generation;
            burstTick = view.Tick;
            foreach (var burst in vehicleBursts.Values) burst.VisibleThisFrame = false;
            long ignition = Math.Max(1L, (long)Math.Ceiling(profile.ImpactEffectSec * 30));
            if (wrecksEnabled)
            {
                foreach (var wreck in view.Wrecks)
                {
                    if (wreck.DestroyedTick >= 0) continue;
                    long swap = !PlayableUnitRules.Aircraft(wreck.Kind) ? wreck.RevealTick : wreck.DeathTick + ignition;
                    if (PlayableUnitRules.Aircraft(wreck.Kind) && wreck.HasGround)
                        swap = Math.Min(swap, wreck.LandTick);
                    Vector3 origin = new Vector3((float)wreck.Position.X, (float)wreck.DeathHeight, (float)wreck.Position.Z);
                    Vector3 pose = origin;
                    var tilt = Quaternion.identity;
                    if (PlayableUnitRules.Aircraft(wreck.Kind) && wreck.HasGround && wreck.LandTick > wreck.DeathTick)
                    {
                        float fall = Mathf.Clamp01((float)(view.Tick - wreck.DeathTick) / (wreck.LandTick - wreck.DeathTick));
                        float groundHeight = Point(wreck.Position).y;
                        pose.y = Mathf.Lerp(origin.y, groundHeight, fall * fall);
                        if (wreck.IsAirborneKind)
                        {
                            var heading = Quaternion.Euler(0, 90 - (float)wreck.Heading * Mathf.Rad2Deg, 0);
                            AirWreckPose(wreck, view.Tick, fall, origin.y - groundHeight, heading, out var drift, out tilt);
                            pose += drift;
                        }
                    }
                    ObserveBurst(view, wreck.Id, wreck.Kind, wreck.Owner, wreck.PositionAt(view.Tick), pose, wreck.Heading,
                        wreck.DeathTick, swap, wreck.Upgraded, (float)wreck.Radius, tilt);
                }
            }
            else
            {
                // With obstacles disabled the domain still publishes the visible kill.
                foreach (var death in view.Sounds)
                {
                    if (death.Kind != PlayableSoundKind.Destroyed || death.Building || death.UnitId == 0) continue;
                    if (!actors.ContainsKey(death.UnitId) && !vehicleBursts.ContainsKey(death.UnitId)) continue;
                    var pose = Point(death.Position);
                    if (PlayableUnitRules.Aircraft(death.Weapon)) pose.y = (float)death.Altitude;
                    ObserveBurst(view, death.UnitId, death.Weapon, death.Owner ?? view.Owner, death.Position, pose,
                        death.HullHeading, death.Tick, death.Tick + ignition, false, (float)PlayableUnitRules.Radius(profile, death.Weapon), Quaternion.identity);
                }
            }
            finishedBursts.Clear();
            foreach (var pair in vehicleBursts)
                if (!pair.Value.VisibleThisFrame) finishedBursts.Add(pair.Key);
            foreach (int id in finishedBursts)
            {
                ReleaseBurst(vehicleBursts[id]);
                vehicleBursts.Remove(id);
            }
        }

        void ObserveBurst(PlayableSnapshot view, int id, PlayableEntityKind kind, PlayableOwner owner,
            NavPoint position, Vector3 pose, double heading, long death, long swap, bool upgraded, float radius, Quaternion tilt)
        {
            if (view.Tick < death || view.Vision != null && !view.Vision.IsVisible(position)) return;
            if (!vehicleBursts.TryGetValue(id, out var burst))
            {
                long end = swap + WreckProfile.burstTailTicks;
                if (view.Tick >= end) return;
                // The first presented snapshot may skip over the swap. Preserve one
                // ignition frame on the actual last-seen hull even at low frame rates.
                if (view.Tick >= swap && actors.ContainsKey(id))
                {
                    swap = view.Tick + 1;
                    end = swap + WreckProfile.burstTailTicks;
                }
                uint seed = unchecked((uint)id * 2654435761u ^ (uint)death * 2246822519u);
                seed ^= seed >> 16;
                bool heavy = kind == PlayableEntityKind.Cerberus || kind == PlayableEntityKind.Leviathan;
                uint roll = seed % 100;
                float strength = roll < 30 ? 0 : roll >= (heavy ? 70 : 93) ? 2 : 1;
                // Wrecks have stable ID order. Leave room around the first prominent burst.
                foreach (var other in vehicleBursts.Values)
                {
                    if (other.Strength == 0 || other.End <= view.Tick || other.Death > view.Tick) continue;
                    if (view.Vision != null && !view.Vision.IsVisible(other.Position)) continue;
                    double dx = position.X - other.Position.X, dz = position.Z - other.Position.Z;
                    float separation = (radius + other.Radius) * WreckProfile.burstSpacing;
                    if (dx * dx + dz * dz < separation * separation) { strength = 0; break; }
                }

                EnsureBurstArt();
                var effect = new GameObject("Vehicle death burst " + id);
                effect.transform.SetParent(root, false);
                effect.AddComponent<MeshFilter>().sharedMesh = burstParticles;
                var flame = effect.AddComponent<MeshRenderer>();
                flame.sharedMaterial = burstMaterial;
                flame.shadowCastingMode = ShadowCastingMode.Off;
                flame.receiveShadows = false;
                Layer(effect);
                burst = new VehicleBurst { Flame = flame, Start = pose, FirstPose = pose, Position = position, Death = death,
                    Swap = swap, End = end, Radius = radius, Strength = strength };
                if (view.Tick < swap)
                {
                    if (actors.TryGetValue(id, out var actor))
                    {
                        burst.Hull = actor.Hull;
                        burst.Start = actor.Hull.position;
                        burst.Hull.SetParent(root, true);
                    }
                    else
                    {
                        burst.Hull = Model(UnitModelKey(kind, upgraded), root, owner == view.Owner);
                        burst.Hull.localScale = Vector3.one * UnitModelScale(kind);
                        burst.Hull.SetPositionAndRotation(pose, OrientUnitModel(kind, Quaternion.Euler(0, 90 - (float)heading * Mathf.Rad2Deg, 0)));
                    }
                    burst.StartRotation = burst.Hull.rotation;
                    foreach (var component in burst.Hull.GetComponentsInChildren<MonoBehaviour>(true)) component.enabled = false;
                    foreach (var collider in burst.Hull.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                }
                // Place ignition just above the hull so the depth test leaves the silhouette readable.
                burst.Offset = Vector3.up * radius * .65f;
                if (burst.Hull)
                {
                    float top = 0;
                    foreach (var renderer in burst.Hull.GetComponentsInChildren<Renderer>())
                        if (renderer.enabled && (renderer is MeshRenderer || renderer is SkinnedMeshRenderer))
                            top = Mathf.Max(top, renderer.bounds.max.y - burst.Start.y);
                    burst.Offset.y = Mathf.Clamp(top, radius * .35f, radius * 2);
                }
                burstProperties.Clear();
                burstProperties.SetFloat("_Seed", seed % 997);
                burstProperties.SetFloat("_Strength", strength);
                burstProperties.SetFloat("_Ground", PlayableUnitRules.Aircraft(kind) ? 0 : 1);
                burstProperties.SetFloat("_Radius", radius);
                flame.SetPropertyBlock(burstProperties);
                vehicleBursts.Add(id, burst);
            }
            if (view.Tick >= burst.End) return;
            swap = burst.Swap;
            burst.VisibleThisFrame = true;
            float ignitionPhase = Mathf.Clamp01((float)(view.Tick - death) / Math.Max(1, swap - death));
            var anchor = kind == PlayableEntityKind.Skat
                ? pose + (burst.Start - burst.FirstPose) * (1 - ignitionPhase)
                : Vector3.Lerp(burst.Start, pose, ignitionPhase);
            if (burst.Hull)
            {
                if (view.Tick < swap)
                {
                    if (kind == PlayableEntityKind.Skat) tilt = Quaternion.Inverse(SkatModelHalfTurn) * tilt * SkatModelHalfTurn;
                    burst.Hull.SetPositionAndRotation(anchor, burst.StartRotation * tilt);
                }
                else { HideAndRelease(burst.Hull.gameObject); burst.Hull = null; }
            }
            burst.Flame.transform.position = anchor + burst.Offset;
            // Keep the flame near its peak across the exact frame that reveals the wreck.
            float phase = view.Tick < swap ? ignitionPhase * .40f :
                Mathf.Lerp(.40f, 1, (float)(view.Tick - swap) / (burst.End - swap));
            burst.Flame.GetPropertyBlock(burstProperties);
            burstProperties.SetFloat("_Phase", phase);
            burst.Flame.SetPropertyBlock(burstProperties);
        }

        void EnsureBurstArt()
        {
            if (burstMaterial) return;
            burstMaterial = new Material(Resources.Load<Shader>("VehicleDeathBurst"));
            var vertices = new List<Vector3>();
            var ids = new List<Vector2>();
            var triangles = new List<int>();
            // Three flame lobes, seven flying sparks and one low dust puff share one draw.
            for (int i = 0; i < 11; i++)
            {
                int first = vertices.Count;
                vertices.AddRange(new[] { new Vector3(-1,-1), new Vector3(1,-1), new Vector3(1,1), new Vector3(-1,1) });
                for (int corner = 0; corner < 4; corner++) ids.Add(new Vector2(i, 0));
                triangles.AddRange(new[] { first, first+1, first+2, first, first+2, first+3 });
            }
            burstParticles = new Mesh { name = "Vehicle burst particles" };
            burstParticles.SetVertices(vertices);
            burstParticles.SetUVs(0, ids);
            burstParticles.SetTriangles(triangles, 0);
            burstParticles.bounds = new Bounds(Vector3.zero, Vector3.one * 32);
        }

        static void HideAndRelease(GameObject obj)
        {
            if (!obj) return;
            obj.SetActive(false);
            ReleaseWorldObject(obj);
        }

        static void ReleaseBurst(VehicleBurst burst)
        {
            if (burst.Hull) HideAndRelease(burst.Hull.gameObject);
            HideAndRelease(burst.Flame.gameObject);
        }

        void ClearVehicleBursts()
        {
            foreach (var burst in vehicleBursts.Values) ReleaseBurst(burst);
            vehicleBursts.Clear();
            ReleaseWorldObject(burstMaterial);
            ReleaseWorldObject(burstParticles);
            burstMaterial = null;
            burstParticles = null;
        }
    }
}
