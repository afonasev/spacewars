using UnityEngine;

namespace Spacewars.Presentation
{
    // One world and team perspective per camera, including local split screen.
    public sealed class UnitOcclusionView : MonoBehaviour
    {
        internal readonly Color[] Colors = new Color[8];
        internal int Owners;
        internal const int FirstRenderingLayer = 16;

        internal void Include(PlayableWorld.Actor actor, int owner, Color color)
        {
            if ((uint)owner >= Colors.Length) return;
            Owners |= 1 << owner;
            Colors[owner] = color;
            if (actor.OutlineHull == actor.Hull && actor.OutlineOwner == owner) return;
            actor.OutlineHull = actor.Hull;
            actor.OutlineOwner = owner;
            actor.OutlineMeshes = actor.Hull.GetComponentsInChildren<Renderer>(true);
            actor.OutlineRadius = 0;
            uint mask = 1u << (FirstRenderingLayer + owner);
            foreach (var renderer in actor.OutlineMeshes)
                if (renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                {
                    renderer.renderingLayerMask = (renderer.renderingLayerMask & ~(255u << FirstRenderingLayer)) | mask;
                    // Bound a full turret rotation and moving weapon parts conservatively.
                    var bounds = renderer.bounds;
                    float reach = Vector3.Distance(bounds.center,actor.Hull.position) + bounds.extents.magnitude;
                    actor.OutlineRadius = Mathf.Max(actor.OutlineRadius,reach * 2);
                }
        }
    }
}
