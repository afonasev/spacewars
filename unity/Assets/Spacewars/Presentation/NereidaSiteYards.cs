using System;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Spacewars.Presentation
{
    public sealed partial class NereidaPreview
    {
        private void BuildSiteYards(PlayableProfile profile)
        {
            // One shared outline and concrete material for each type of permanent yard.
            var sites = Map.Sites(profile);
            foreach (var kind in new[] { PlayableBuildingKind.Headquarters, PlayableBuildingKind.Outpost, PlayableBuildingKind.Mine })
            {
                bool mine = kind == PlayableBuildingKind.Mine;
                bool headquarters = kind == PlayableBuildingKind.Headquarters;
                var mesh = YardOutline(headquarters ? .32f : mine ? .24f : .15f);
                var finish = new Material(steelMaterial);
                finish.SetFloat("_Role", headquarters ? 8 : mine ? 10 : 9);
                owned.Add(mesh);
                owned.Add(finish);
                foreach (var site in sites)
                {
                    if (site.Kind != kind) continue;
                    var half = YardHalfSize(site, profile);
                    var node = new GameObject("Nereida yard " + site.Id);
                    node.transform.SetParent(transform, false);
                    var p = site.Position;
                    node.transform.localPosition = new Vector3((float)p.X, (float)Map.SurfaceHeight(p) + .012f, (float)p.Z);
                    // The loading bays follow the mine's authored quadrant axes.
                    if (mine) node.transform.localRotation = Quaternion.Euler(0, -90 * ((site.Id - 9) % 4), 0);
                    node.transform.localScale = new Vector3(half.x, 1, half.y);
                    node.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = node.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = finish;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                }
            }
        }

        private static Vector2 YardHalfSize(TerritorySite site, PlayableProfile profile)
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

        private static Mesh YardOutline(float cut)
        {
            var outline = new[] {
                new Vector2(-1 + cut, -1), new Vector2(1 - cut, -1), new Vector2(1, -1 + cut), new Vector2(1, 1 - cut),
                new Vector2(1 - cut, 1), new Vector2(-1 + cut, 1), new Vector2(-1, 1 - cut), new Vector2(-1, -1 + cut)
            };
            var points = Array.ConvertAll(outline, p => new Vector3(p.x, 0, p.y));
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
