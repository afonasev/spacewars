using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Spacewars.Presentation
{
    // One articulated head and one optical axis per fixture, driven by match time.
    public sealed class HeadquartersFloodlights : MonoBehaviour
    {
        [Serializable] private sealed class Profile
        {
            public Vector3 mount, lens;
            public float pitch, yaw, sweep, holdSeconds, turnSeconds;
            public float intensity, range, innerAngle, outerAngle;
        }

        private static Profile profile;
        private static Mesh[] meshes;
        private static Material[] finishes;
        private readonly Light[] beams = new Light[2];
        private readonly MeshFilter[] heads = new MeshFilter[2];
        private ModelDetailLod detail;
        private int currentTier = -1;
        private readonly float[] bearings = { float.NaN, float.NaN };
        private bool powered;

        public void Initialize(int id)
        {
            if (profile == null)
                profile = JsonUtility.FromJson<Profile>(Resources.Load<TextAsset>("HeadquartersFloodlights").text);
            if (meshes == null || !meshes[0])
            {
                var asset = Resources.Load<GameObject>("StyleA/hq-floodlight");
                var tiers = asset.GetComponentsInChildren<MeshFilter>(true);
                meshes = new[] { "FloodlightClose", "FloodlightNormal", "FloodlightFar" }
                    .Select(name => tiers.Single(filter => filter.name == name).sharedMesh).ToArray();
                finishes = tiers.Single(filter => filter.name == "FloodlightClose").GetComponent<Renderer>().sharedMaterials;
            }
            detail = GetComponent<ModelDetailLod>();
            for (int i = 0; i < beams.Length; i++)
            {
                int side = i == 0 ? -1 : 1;
                var pivot = new GameObject("Corner floodlight " + side);
                pivot.layer = gameObject.layer;
                pivot.transform.SetParent(transform, false);
                pivot.transform.localPosition = Vector3.Scale(profile.mount, new Vector3(side, 1, 1));
                heads[i] = pivot.AddComponent<MeshFilter>();
                pivot.AddComponent<MeshRenderer>().sharedMaterials = finishes;
                var aperture = new GameObject("Optical axis");
                aperture.layer = pivot.layer;
                aperture.transform.SetParent(pivot.transform, false);
                aperture.transform.localPosition = profile.lens;
                aperture.transform.localRotation = Quaternion.Euler(profile.pitch, 0, 0);
                var light = beams[i] = aperture.AddComponent<Light>();
                light.type = LightType.Spot;
                light.shadows = LightShadows.None;
                light.color = new Color(1f, .955f, .88f);
                light.intensity = profile.intensity;
                light.range = profile.range * transform.lossyScale.x;
                light.spotAngle = profile.outerAngle;
                light.innerSpotAngle = profile.innerAngle;
                light.cullingMask = 1 << pivot.layer;
            }
            Drive(id, 0, true);
        }

        public void Drive(int buildingId, double seconds, bool ready)
        {
            powered = ready;
            int tier = detail ? detail.Level : 0;
            for (int i = 0; i < beams.Length; i++)
            {
                if (tier != currentTier) heads[i].sharedMesh = meshes[tier];
                // Independent intervals and phase keep both beams from moving in lockstep.
                double interval = profile.turnSeconds + profile.holdSeconds * (i == 0 ? 1 : 1.28);
                double phase = seconds + (uint)buildingId % 7 + i * interval * .61;
                long step = (long)Math.Floor(phase / interval);
                float t = Mathf.SmoothStep(0, 1, Mathf.Clamp01((float)((phase - step * interval) / profile.turnSeconds)));
                float direction = (step & 1) == 0 ? 1 : -1;
                float bearing = profile.yaw + direction * profile.sweep * (2 * t - 1);
                if (bearings[i] != bearing)
                {
                    heads[i].transform.localRotation = Quaternion.Euler(0, (i == 0 ? -1 : 1) * bearing, 0);
                    bearings[i] = bearing;
                }
                if (!powered && beams[i].enabled) beams[i].enabled = false;
            }
            currentTier = tier;
        }

        // Local seats overlap in world coordinates. Cull each seat's lamps before URP gathers lights.
        private void OnEnable() => RenderPipelineManager.beginCameraRendering += BindView;
        private void OnDisable() => RenderPipelineManager.beginCameraRendering -= BindView;
        private void BindView(ScriptableRenderContext context, Camera camera)
        {
            int mask = 1 << gameObject.layer;
            bool visible = powered && (camera.cullingMask & mask) != 0;
            foreach (var beam in beams)
            {
                if (!beam) continue;
                if (beam.cullingMask != mask) beam.cullingMask = mask;
                if (beam.enabled != visible) beam.enabled = visible;
            }
        }
    }
}
