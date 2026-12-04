using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableWorld
    {
        // Intersect individual model parts in their local space so a projecting gun or
        // wheel can be picked separately from the overlapping unit's hull.
        internal int PickUnitModel(Camera camera, PlayableSnapshot view, Vector2 pointer,
            bool onlyOwn, bool onlyHostile = false)
        {
            var ray = camera.ScreenPointToRay(pointer);
            float nearest = float.PositiveInfinity;
            int picked = 0;
            foreach (var unit in view.Entities)
            {
                if (unit.Health <= 0 || onlyOwn && unit.Owner != view.Owner || onlyHostile && !view.IsHostile(unit.Owner) ||
                    !actors.TryGetValue(unit.Id, out var actor) || actor.OutlineMeshes == null) continue;
                var offset=actor.Hull.position-ray.origin;
                float along=Vector3.Dot(offset,ray.direction);
                if (along < -actor.OutlineRadius || (offset-ray.direction*along).sqrMagnitude > actor.OutlineRadius*actor.OutlineRadius)
                    continue;
                foreach (var part in actor.OutlineMeshes)
                {
                    if (!part || !part.enabled || !part.gameObject.activeInHierarchy ||
                        !part.bounds.IntersectRay(ray, out float bound) || bound > nearest) continue;
                    var local = part.worldToLocalMatrix;
                    var test = new Ray(local.MultiplyPoint3x4(ray.origin), local.MultiplyVector(ray.direction));
                    if (!part.localBounds.IntersectRay(test, out float enter)) continue;
                    var hit = part.localToWorldMatrix.MultiplyPoint3x4(test.GetPoint(enter));
                    float distance = Vector3.Dot(hit - ray.origin, ray.direction);
                    if (distance < nearest) { nearest = distance; picked = unit.Id; }
                }
            }
            return picked;
        }

        internal bool UnitOnSelectionScreen(Camera camera, PlayableEntitySnapshot entity)
        {
            if (PlayableUnitRules.Aircraft(entity.Kind))
                return HawkScreenBounds(camera, entity, out _);

            var center = camera.WorldToScreenPoint(UnitPickPoint(entity));
            return center.z >= camera.nearClipPlane && center.z <= camera.farClipPlane &&
                camera.pixelRect.Contains(new Vector2(center.x, center.y));
        }

        internal IEnumerable<int> VisibleOwnUnitsOfType(Camera camera, PlayableSnapshot view,
            PlayableEntityKind kind)
        {
            foreach (var entity in view.Entities)
                if (entity.Owner == view.Owner && entity.Health > 0 && entity.Kind == kind &&
                    UnitOnSelectionScreen(camera, entity))
                    yield return entity.Id;
        }

        internal int PickNearbyOwnUnit(Camera camera, PlayableSnapshot view, Vector2 pointer,
            bool mirrored = false, float? mousePaddingPixels = null)
        {
            var viewport = camera.pixelRect;
            if (!viewport.Contains(pointer)) return 0;
            // Match the legacy local camera's horizontal reflection before using native projections.
            if (mirrored) pointer.x = viewport.xMin + viewport.xMax - pointer.x;

            // The gamepad retains the original margin tied to the selection gesture.
            float padding = mousePaddingPixels ?? 2 * (float)profile.SelectionDragPixels;
            int picked = 0;
            float best = float.PositiveInfinity;
            foreach (var entity in view.Entities)
            {
                if (entity.Owner != view.Owner || entity.Health <= 0) continue;

                Vector2 center;
                if (PlayableUnitRules.Aircraft(entity.Kind))
                {
                    if (!HawkScreenBounds(camera, entity, out var bounds)) continue;
                    center = bounds.center;
                    var nearest = new Vector2(Mathf.Clamp(pointer.x, bounds.xMin, bounds.xMax),
                        Mathf.Clamp(pointer.y, bounds.yMin, bounds.yMax));
                    if ((pointer - nearest).sqrMagnitude > padding * padding) continue;
                }
                else
                {
                    var position = UnitPickPoint(entity) + Vector3.up * .5f;
                    var screen = camera.WorldToScreenPoint(position);
                    center = new Vector2(screen.x, screen.y);
                    if (screen.z < camera.nearClipPlane || screen.z > camera.farClipPlane ||
                        !viewport.Contains(center)) continue;
                    float radius = (float)(PlayableUnitRules.Radius(profile, entity.Kind) *
                        profile.TargetPickRadiusMultiplier);
                    var rim = camera.WorldToScreenPoint(position + camera.transform.right * radius);
                    float limit = Vector2.Distance(center, rim) + padding;
                    if ((pointer - center).sqrMagnitude > limit * limit) continue;
                }
                float distance = (pointer - center).sqrMagnitude;
                if (distance < best || (distance == best && entity.Id < picked))
                {
                    picked = entity.Id;
                    best = distance;
                }
            }
            return picked;
        }
    }
}
