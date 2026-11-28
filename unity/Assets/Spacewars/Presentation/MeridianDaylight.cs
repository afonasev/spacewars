using UnityEngine;

namespace Spacewars.Presentation
{
    // Read the same four authored palettes as the lobby, including its seed mapping.
    internal sealed class MeridianDaylight
    {
        readonly IndustrialLightingProfile[] keys;
        readonly float[] minutes;
        readonly float cycle;

        public MeridianDaylight(CrossingsAtmosphereProfile profile)
        {
            var variants = WhiteMeridianLightingVariants.Load().variants;
            var starts = profile.startMinutes;
            cycle = profile.cycleMinutes;
            keys = new[] { variants[2].lighting, variants[0].lighting, variants[1].lighting,
                variants[3].lighting, profile.meridianNight, variants[2].lighting };
            minutes = new[] { (float)starts[2], starts[0], starts[1], starts[3], profile.nightMinute, cycle };
        }

        public void Sample(float phase, out Quaternion rotation, out Color direct, out Color fill,
            out float intensity, out float shadow)
        {
            float minute = phase * cycle;
            int next = 1;
            while (next < minutes.Length - 1 && minute > minutes[next]) next++;
            var a = keys[next - 1];
            var b = keys[next];
            float t = Mathf.InverseLerp(minutes[next - 1], minutes[next], minute);
            rotation = Quaternion.Euler(Mathf.Lerp(a.sunElevation, b.sunElevation, t),
                Mathf.LerpAngle(a.sunAzimuth, b.sunAzimuth, t), 0);
            direct = Color.Lerp(Color.HSVToRGB(a.sunHue, a.sunSaturation, 1),
                Color.HSVToRGB(b.sunHue, b.sunSaturation, 1), t);
            fill = Color.Lerp(Color.HSVToRGB(a.ambientHue, a.ambientSaturation, a.ambientValue),
                Color.HSVToRGB(b.ambientHue, b.ambientSaturation, b.ambientValue), t);
            intensity = Mathf.Lerp(a.sunIntensity, b.sunIntensity, t);
            shadow = Mathf.Lerp(a.shadowStrength, b.shadowStrength, t);
        }
    }
}
