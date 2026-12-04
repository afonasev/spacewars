using System;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    internal static class PolarSiteYard
    {
        internal static Vector2 YardHalfSize(TerritorySite site, PlayableProfile profile)
        {
            if (site.Kind == PlayableBuildingKind.Mine)
            {
                float footprint = (float)profile.MineFootprintRadius;
                return new Vector2(footprint + 3.5f, footprint + 2.5f);
            }

            bool headquarters = site.Kind == PlayableBuildingKind.Headquarters;
            float margin = headquarters ? 2 : 1;
            var half = Vector2.one * ((float)TerritoryRules.Radius(profile, site.Kind) + margin);
            double slotRadius = Math.Max(Math.Max(profile.FactoryFootprintRadius, profile.HangarFootprintRadius),
                Math.Max(profile.ScienceFootprintRadius, profile.RefineryFootprintRadius));
            foreach (var slot in site.ConstructionSlots(profile))
            {
                float clearance = margin + (float)(TerritoryRules.DefenseSlot(slot.Id) ? profile.TurretFootprintRadius : slotRadius);
                var offset = new Vector2((float)Math.Abs(slot.Position.X - site.Position.X), (float)Math.Abs(slot.Position.Z - site.Position.Z));
                half = Vector2.Max(half, offset + Vector2.one * clearance);
            }
            return half;
        }

        internal static float YardCut(PlayableBuildingKind kind) => kind==PlayableBuildingKind.Headquarters?.32f:kind==PlayableBuildingKind.Mine?.24f:.15f;

        internal static Vector2[] YardCorners(float cut) => new[] {
                new Vector2(-1 + cut, -1), new Vector2(1 - cut, -1), new Vector2(1, -1 + cut), new Vector2(1, 1 - cut),
                new Vector2(1 - cut, 1), new Vector2(-1 + cut, 1), new Vector2(-1, 1 - cut), new Vector2(-1, -1 + cut)
            };
        internal static Mesh YardOutline(float cut)
        {
            var points = Array.ConvertAll(YardCorners(cut), p => new Vector3(p.x, 0, p.y));
            var triangles = new int[(points.Length - 2) * 3];
            for (int i = 0; i < points.Length - 2; i++)
            {
                triangles[i * 3 + 1] = i + 2;
                triangles[i * 3 + 2] = i + 1;
            }
            var mesh = new Mesh { name = "Chamfered yard slab", vertices = points, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
