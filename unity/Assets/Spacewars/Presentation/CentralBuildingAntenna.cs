using System;
using System.Linq;
using UnityEngine;

namespace Spacewars.Presentation
{
    internal sealed class CentralBuildingAntenna
    {
        [Serializable] private sealed class Profile
        {
            public float headquartersDegreesPerSecond, outpostDegreesPerSecond;
        }

        private static Profile profile;
        private readonly Transform rotor;
        private readonly Quaternion bind;
        private readonly float degreesPerSecond;

        internal CentralBuildingAntenna(Transform model, bool headquarters)
        {
            profile ??= JsonUtility.FromJson<Profile>(Resources.Load<TextAsset>("CentralBuildingAntenna").text);
            rotor = model.GetComponentsInChildren<Transform>(true).Single(t => t.name == "antennaYaw");
            bind = rotor.localRotation;
            degreesPerSecond = headquarters ? profile.headquartersDegreesPerSecond : profile.outpostDegreesPerSecond;
        }

        internal void Sample(double matchSeconds)
        {
            float yaw = (float)(matchSeconds * degreesPerSecond % 360);
            rotor.localRotation = bind * Quaternion.AngleAxis(yaw, Vector3.up);
        }
    }
}
