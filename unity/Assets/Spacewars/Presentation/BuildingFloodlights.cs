using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Spacewars.Presentation
{
    // A fixture either sweeps on the match clock or follows a defense tower’s yaw.
    public sealed class BuildingFloodlights : MonoBehaviour
    {
        [Serializable] internal class Placement
        {
            public Vector3 mount;
            public float scale, intensity, range;
        }

        [Serializable] internal sealed class Profile : Placement
        {
            public Vector3 lens;
            public float pitch, yaw, sweep, holdSeconds, turnSeconds;
            public float innerAngle, outerAngle;
        }

        [Serializable] private sealed class DefenseProfile
        {
            public Placement sentry, gauss;
            public float pitch, innerAngle, outerAngle;
        }

        private static Profile profile;
        private static DefenseProfile defense;
        private static Placement outpost;
        private static Mesh[] meshes;
        private static Material[] finishes;
        // Stock maps have up to eight headquarters and twelve outposts, each
        // with two fixtures and at most five defense slots. Keep room for all.
        private const int MaxGroundBeams = 192;
        private static readonly List<BuildingFloodlights> fixtures = new();
        private static readonly Plane[] viewPlanes = new Plane[6];
        private static readonly Vector4[] groundPositions = new Vector4[MaxGroundBeams];
        private static readonly Vector4[] groundDirections = new Vector4[MaxGroundBeams];
        private static readonly Vector4[] groundCones = new Vector4[MaxGroundBeams];
        private static readonly int GroundCount = Shader.PropertyToID("_BuildingGroundLightCount");
        private static readonly int GroundPosition = Shader.PropertyToID("_BuildingGroundLightPosition");
        private static readonly int GroundDirection = Shader.PropertyToID("_BuildingGroundLightDirection");
        private static readonly int GroundCone = Shader.PropertyToID("_BuildingGroundLightCone");
        private static readonly int GroundColor = Shader.PropertyToID("_BuildingGroundLightColor");
        private static readonly Color BeamColor = new(1f, .955f, .88f);

        private readonly Light[] beams = new Light[2];
        private readonly MeshFilter[] heads = new MeshFilter[2];
        private readonly Vector4[] cones = new Vector4[2];
        private int beamCount;
        private bool sweeping;
        private Transform defenseYaw;
        private Vector3 defenseMount;
        private Quaternion defenseRotation;
        private ModelDetailLod detail;
        private int currentTier = -1;
        private readonly float[] bearings = { float.NaN, float.NaN };
        private bool powered;

        internal static Profile HeadquartersProfile => profile ??=
            JsonUtility.FromJson<Profile>(Resources.Load<TextAsset>("HeadquartersFloodlights").text);

        // The menu and the world fixtures use the same bearings and dwell intervals.
        internal static float SweepBearing(int buildingId, int side, double seconds)
        {
            var settings = HeadquartersProfile;
            double interval = settings.turnSeconds + settings.holdSeconds * (side == 0 ? 1 : 1.28);
            double phase = seconds + (uint)buildingId % 7 + side * interval * .61;
            long step = (long)Math.Floor(phase / interval);
            float t = Mathf.SmoothStep(0, 1, (float)((phase - step * interval) / settings.turnSeconds));
            float direction = (step & 1) == 0 ? 1 : -1;
            return settings.yaw + direction * settings.sweep * (2 * t - 1);
        }

        internal static Quaternion HeadRotation(int index, float bearing) =>
            Quaternion.Euler(0, (index == 0 ? -1 : 1) * bearing, 0);

        internal static MeshFilter CloseHead => Resources.Load<GameObject>("StyleA/hq-floodlight")
            .GetComponentsInChildren<MeshFilter>(true).Single(filter => filter.name == "FloodlightClose");

        private void LoadAssets()
        {
            _ = HeadquartersProfile;
            if (meshes == null || !meshes[0])
            {
                var asset = Resources.Load<GameObject>("StyleA/hq-floodlight");
                var tiers = asset.GetComponentsInChildren<MeshFilter>(true);
                meshes = new[] { "FloodlightClose", "FloodlightNormal", "FloodlightFar" }
                    .Select(name => tiers.Single(filter => filter.name == name).sharedMesh).ToArray();
                finishes = tiers.Single(filter => filter.name == "FloodlightClose").GetComponent<Renderer>().sharedMaterials;
            }
            detail = GetComponent<ModelDetailLod>();
        }

        public void Initialize(int id, bool isOutpost)
        {
            LoadAssets();
            if (isOutpost && outpost == null)
                outpost = JsonUtility.FromJson<Placement>(Resources.Load<TextAsset>("OutpostFloodlights").text);
            var placement = isOutpost ? outpost : profile;
            sweeping = true;
            beamCount = 2;
            for (int i = 0; i < beamCount; i++)
            {
                int side = i == 0 ? -1 : 1;
                var mount = Vector3.Scale(placement.mount, new Vector3(side, 1, 1));
                AddFixture(i, transform, mount, Quaternion.identity, placement,
                    profile.pitch, profile.innerAngle, profile.outerAngle);
            }
            Drive(id, 0, true);
        }

        public void InitializeDefense(Transform actorRoot, SentryTurretRig rig, bool isGauss)
        {
            LoadAssets();
            defense ??= JsonUtility.FromJson<DefenseProfile>(Resources.Load<TextAsset>("DefenseFloodlights").text);
            rig.Bind();
            var placement = isGauss ? defense.gauss : defense.sentry;
            var up = rig.Yaw.InverseTransformDirection(transform.up);
            var forward = Vector3.ProjectOnPlane(rig.Yaw.InverseTransformDirection(rig.Forward), up);
            defenseYaw = rig.Yaw;
            defenseRotation = Quaternion.LookRotation(forward, up);
            defenseMount = defenseRotation * placement.mount;
            beamCount = 1;
            // Keep the decorative fixture out of the hull's combat geometry.
            AddFixture(0, actorRoot, Vector3.zero, Quaternion.identity, placement,
                defense.pitch, defense.innerAngle, defense.outerAngle);
            heads[0].transform.localScale *= transform.localScale.x;
            SyncDefenseMount();
            Drive(0, 0, false);
        }

        private void AddFixture(int index, Transform parent, Vector3 mount, Quaternion rotation,
            Placement placement, float pitch, float innerAngle, float outerAngle)
        {
            var pivot = new GameObject("Floodlight mount") { layer = gameObject.layer };
            pivot.transform.SetParent(parent, false);
            pivot.transform.SetLocalPositionAndRotation(mount, rotation);
            pivot.transform.localScale = Vector3.one * placement.scale;
            heads[index] = pivot.AddComponent<MeshFilter>();
            pivot.AddComponent<MeshRenderer>().sharedMaterials = finishes;
            var aperture = new GameObject("Optical axis") { layer = gameObject.layer };
            aperture.transform.SetParent(pivot.transform, false);
            aperture.transform.SetLocalPositionAndRotation(profile.lens, Quaternion.Euler(pitch, 0, 0));
            var light = beams[index] = aperture.AddComponent<Light>();
            light.type = LightType.Spot;
            light.shadows = LightShadows.None;
            light.color = BeamColor;
            light.intensity = placement.intensity;
            light.range = placement.range * transform.lossyScale.x;
            light.spotAngle = outerAngle;
            light.innerSpotAngle = innerAngle;
            light.cullingMask = 1 << gameObject.layer;
            float outerCos = Mathf.Cos(outerAngle * .5f * Mathf.Deg2Rad);
            float innerCos = Mathf.Cos(innerAngle * .5f * Mathf.Deg2Rad);
            float falloff = 1f / Mathf.Max(.001f, innerCos - outerCos);
            cones[index] = new Vector4(falloff, -outerCos * falloff, 0, 0);
        }

        public void Drive(int buildingId, double seconds, bool ready)
        {
            powered = ready;
            int tier = detail ? detail.Level : 0;
            for (int i = 0; i < beamCount; i++)
            {
                if (tier != currentTier) heads[i].sharedMesh = meshes[tier];
                if (!powered && beams[i].enabled) beams[i].enabled = false;
                if (!sweeping) continue;
                float bearing = SweepBearing(buildingId, i, seconds);
                if (bearings[i] != bearing)
                {
                    heads[i].transform.localRotation = HeadRotation(i, bearing);
                    bearings[i] = bearing;
                }
            }
            currentTier = tier;
        }

        private void LateUpdate()
        {
            if (defenseYaw) SyncDefenseMount();
        }

        private void SyncDefenseMount()
        {
            heads[0].transform.SetPositionAndRotation(defenseYaw.TransformPoint(defenseMount),
                defenseYaw.rotation * defenseRotation);
        }

        private void OnDestroy()
        {
            if (!sweeping && heads[0]) Destroy(heads[0].gameObject);
        }

        private void OnEnable()
        {
            if (!sweeping && heads[0]) heads[0].gameObject.SetActive(true);
            if (fixtures.Count == 0) RenderPipelineManager.beginCameraRendering += BindView;
            fixtures.Add(this);
        }

        private void OnDisable()
        {
            if (!sweeping && heads[0]) heads[0].gameObject.SetActive(false);
            fixtures.Remove(this);
            if (fixtures.Count != 0) return;
            RenderPipelineManager.beginCameraRendering -= BindView;
            Shader.SetGlobalInt(GroundCount, 0);
        }

        private static void BindView(ScriptableRenderContext context, Camera camera)
        {
            GeometryUtility.CalculateFrustumPlanes(camera, viewPlanes);
            int count = 0;
            foreach (var fixture in fixtures)
                fixture.BindBeams(camera, ref count);

            // Do not key the ground pass off URP's camera-culling keyword.
            // Respect the pipeline's configured lighting quality independently.
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline ||
                pipeline.additionalLightsRenderingMode != LightRenderingMode.PerPixel)
                count = 0;
            Shader.SetGlobalInt(GroundCount, count);
            if (count == 0) return;
            Shader.SetGlobalVectorArray(GroundPosition, groundPositions);
            Shader.SetGlobalVectorArray(GroundDirection, groundDirections);
            Shader.SetGlobalVectorArray(GroundCone, groundCones);
            Color color = QualitySettings.activeColorSpace == ColorSpace.Linear ? BeamColor.linear : BeamColor;
            Shader.SetGlobalVector(GroundColor, color);
        }

        private void BindBeams(Camera camera, ref int count)
        {
            // Local renders share coordinates but each uses its own lights and meshes.
            int mask = 1 << gameObject.layer;
            bool visible = powered && (camera.cullingMask & mask) != 0;
            for (int i = 0; i < beamCount; i++)
            {
                var beam = beams[i];
                if (beam.cullingMask != mask) beam.cullingMask = mask;
                if (beam.enabled != visible) beam.enabled = visible;
                if (!visible || count == MaxGroundBeams) continue;

                var source = beam.transform.position;
                float range = beam.range;
                // The whole range sphere is independent of head yaw. If a
                // visible fragment can be lit, keep the beam in the ground pass.
                bool intersects = true;
                foreach (var plane in viewPlanes)
                    if (plane.GetDistanceToPoint(source) < -range) { intersects = false; break; }
                if (!intersects) continue;
                var forward = beam.transform.forward;
                groundPositions[count] = new Vector4(source.x, source.y, source.z, 1f / (range * range));
                groundDirections[count] = new Vector4(-forward.x, -forward.y, -forward.z, beam.intensity);
                groundCones[count] = cones[i];
                count++;
            }
        }
    }
}
