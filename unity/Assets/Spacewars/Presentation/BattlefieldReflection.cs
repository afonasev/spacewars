using UnityEngine;
using UnityEngine.Rendering;

namespace Spacewars.Presentation
{
    // One static environment for opaque Lit materials. Roughness selects the
    // convolved mip. There is no scene capture and no hidden actor in the image.
    [RequireComponent(typeof(ReflectionProbe))]
    public sealed class BattlefieldReflection : MonoBehaviour
    {
        private ReflectionProbe probe;

        public void Configure(float halfExtent)
        {
            probe = GetComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Custom;
            probe.customBakedTexture = Resources.Load<Cubemap>("FrontierHorizon");
            probe.boxProjection = false;
            probe.blendDistance = 0;
            probe.size = Vector3.one * (halfExtent * 2 + 2);
            UpdateExposure();
        }

        private void LateUpdate() => UpdateExposure();

        private void UpdateExposure()
        {
            float exposure = RenderSettings.ambientLight.maxColorComponent;
            if (Mathf.Abs(probe.intensity - exposure) > .005f)
                probe.intensity = exposure;
        }
    }
}
