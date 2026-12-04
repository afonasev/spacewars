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
                var mesh = PolarSiteYard.YardOutline(PolarSiteYard.YardCut(kind));
                var finish = new Material(steelMaterial);
                finish.SetFloat("_Role", headquarters ? 8 : mine ? 10 : 9);
                owned.Add(mesh);
                owned.Add(finish);
                foreach (var site in sites)
                {
                    if (site.Kind != kind) continue;
                    var half = PolarSiteYard.YardHalfSize(site, profile);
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

        internal static NavObstacle YardFootprint(TerritorySite site,PlayableProfile profile)
        {
            var half=PolarSiteYard.YardHalfSize(site,profile);
            bool swap=site.Kind==PlayableBuildingKind.Mine && (site.Id-9)%2!=0;
            return new NavObstacle(new NavPolygon(Array.ConvertAll(PolarSiteYard.YardCorners(PolarSiteYard.YardCut(site.Kind)), p=>
                new NavPoint(site.Position.X+p.x*(swap?half.y:half.x),site.Position.Z+p.y*(swap?half.x:half.y)))));
        }

    }
}
