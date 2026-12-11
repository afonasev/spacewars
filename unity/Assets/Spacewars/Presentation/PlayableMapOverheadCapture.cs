using System;
using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Spacewars.Presentation
{
    internal static class PlayableMapOverheadCapture
    {
        const string EnhancedSurfaces = "SPACEWARS_ENHANCED_SURFACES";
        static readonly int FogMask = Shader.PropertyToID("_FogMask");
        static readonly int MatchAnimationTime = Shader.PropertyToID("_MatchAnimationTime");

        // Runs on the loading or authoring path with a newly prepared static world.
        public static byte[] Capture(PlayableWorld world, PlayableProfile profile, int size)
        {
            if (world.Actors.Count != 0)
                throw new InvalidOperationException("The map background must be captured before spawning actors.");

            var root = world.GraphicsRoot;
            var details = root.GetComponentsInChildren<ModelDetailLod>();
            var previousDetail = new int[details.Length];
            var suspendedDetailHooks = new List<Behaviour>();
            var hidden = new List<Renderer>();
            var lights = new List<Light>();
            var probes = new List<ReflectionProbe>();
            var masks = new Dictionary<Material, Texture>();
            var animationTimes = new Dictionary<Material, float>();
            var ambient = RenderSettings.ambientMode;
            var ambientLight = RenderSettings.ambientLight;
            var previousSun = RenderSettings.sun;
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            bool enhancedSurfaces = Shader.IsKeywordEnabled(EnhancedSurfaces);
            float previousRenderScale = pipeline ? pipeline.renderScale : 1;
            float previousShadowDistance = pipeline ? pipeline.shadowDistance : 0;
            // URP can update these legacy settings during a camera render in EditMode.
            bool previousLinearLights = GraphicsSettings.lightsUseLinearIntensity;
            bool previousColorTemperature = GraphicsSettings.lightsUseColorTemperature;
            int previousAntialiasing = QualitySettings.antiAliasing;
            var previousTarget = RenderTexture.active;
            bool previousSrgb = GL.sRGBWrite;
            var rig = new GameObject("Static overhead map capture") { hideFlags = HideFlags.HideAndDontSave };
            var target = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Texture2D image = null;
            try
            {
                // Use the same static material variant in the baker and in a live
                // match. The battle camera can have its own probes and render scale.
                Shader.DisableKeyword(EnhancedSurfaces);
                if (pipeline) pipeline.renderScale = 1;
                foreach (var probe in Object.FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None))
                {
                    if (!probe.enabled) continue;
                    probes.Add(probe);
                    probe.enabled = false;
                }
                for (int i = 0; i < details.Length; i++)
                    previousDetail[i] = details[i].Level;
                foreach (var hook in root.GetComponentsInChildren<CrossingSceneryDetail>())
                    SuspendDetailHook(hook);
                foreach (var hook in root.GetComponentsInChildren<ModelDetailCameraBinding>())
                    SuspendDetailHook(hook);
                foreach (var detail in details)
                    if (detail.Level != 0) detail.SetDetail(0);

                foreach (var renderer in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                {
                    if (!renderer.transform.IsChildOf(root))
                    {
                        if (!renderer.forceRenderingOff)
                        {
                            renderer.forceRenderingOff = true;
                            hidden.Add(renderer);
                        }
                        continue;
                    }
                    foreach (var material in renderer.sharedMaterials)
                    {
                        if (!material) continue;
                        // Static map pixels use the first frame of water and other
                        // terrain animation, independent of the editor clock.
                        if (!animationTimes.ContainsKey(material) && material.HasProperty(MatchAnimationTime))
                        {
                            animationTimes.Add(material, material.GetFloat(MatchAnimationTime));
                            material.SetFloat(MatchAnimationTime, 0);
                        }
                        if (!material.HasProperty(FogMask) || masks.ContainsKey(material)) continue;
                        var original = material.GetTexture(FogMask);
                        if (original != world.Fog.Texture) continue;
                        masks.Add(material, original);
                        material.SetTexture(FogMask, Texture2D.blackTexture);
                    }
                }
                foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                {
                    if (!light.enabled) continue;
                    lights.Add(light);
                    light.enabled = false;
                }
                var sun = rig.AddComponent<Light>();
                var lighting = IndustrialLightingProfile.Load(profile.AuthoredMap?.Id);
                lighting.ApplyScene(sun);
                RenderSettings.sun = sun;

                var cameraObject = new GameObject("Orthographic camera");
                cameraObject.transform.SetParent(rig.transform, false);
                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = (float)profile.ArenaHalfExtent;
                camera.nearClipPlane = .1f;
                camera.farClipPlane = 1000;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.025f, .04f, .057f);
                camera.transform.SetPositionAndRotation(Vector3.up * 300, Quaternion.LookRotation(Vector3.down, Vector3.forward));
                // Use the lighting profile's fixed distance for this static image.
                // The gameplay camera expands coverage through PlayMode callbacks.
                cameraObject.AddComponent<ContactOcclusionCamera>().Configure(ContactOcclusionProfile.Load());
                cameraObject.AddComponent<ActorGlowCamera>().Configure(ActorMaterialProfile.Load());
                cameraObject.AddComponent<CameraAntialiasing>().Configure(CameraAntialiasingProfile.Load());
                camera.targetTexture = target;
                camera.Render();
                camera.targetTexture = null;

                RenderTexture.active = target;
                image = new Texture2D(size, size, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                return image.EncodeToPNG();
            }
            finally
            {
                RenderTexture.active = previousTarget;
                RenderTexture.ReleaseTemporary(target);
                // Restore the live scene after rendering the same full-detail
                // geometry used when baking the static map.
                for (int i = 0; i < details.Length; i++)
                    if (details[i].Level != previousDetail[i])
                        details[i].SetDetail(previousDetail[i]);
                foreach (var hook in suspendedDetailHooks) hook.enabled = true;
                foreach (var entry in animationTimes) entry.Key.SetFloat(MatchAnimationTime, entry.Value);
                foreach (var entry in masks) entry.Key.SetTexture(FogMask, entry.Value);
                foreach (var renderer in hidden) renderer.forceRenderingOff = false;
                foreach (var light in lights) light.enabled = true;
                RenderSettings.sun = previousSun;
                RenderSettings.ambientMode = ambient;
                RenderSettings.ambientLight = ambientLight;
                foreach (var probe in probes) probe.enabled = true;
                if (enhancedSurfaces) Shader.EnableKeyword(EnhancedSurfaces);
                if (pipeline)
                {
                    pipeline.shadowDistance = previousShadowDistance;
                    pipeline.renderScale = previousRenderScale;
                }
                Release(image);
                rig.SetActive(false);
                Release(rig);
                GraphicsSettings.lightsUseLinearIntensity = previousLinearLights;
                GraphicsSettings.lightsUseColorTemperature = previousColorTemperature;
                QualitySettings.antiAliasing = previousAntialiasing;
                GL.sRGBWrite = previousSrgb;
            }

            void SuspendDetailHook(Behaviour hook)
            {
                if (!hook.enabled) return;
                suspendedDetailHooks.Add(hook);
                hook.enabled = false;
            }
        }

        private static void Release(Object value)
        {
            if (!value) return;
            if (Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }
    }
}
