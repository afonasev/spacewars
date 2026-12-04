using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using UnityEngine;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

namespace Spacewars.Tests.PlayMode
{
    public sealed class NereidaPreviewTests
    {
        [UnityTest] public IEnumerator ActualMeshPreviewPreservesUnderpassesAndCapturesReviewViews()
        {
            var root=new GameObject("Nereida render test");var ambient=RenderSettings.ambientLight;
            var ambientMode=RenderSettings.ambientMode;float volume=AudioListener.volume;
            try {
                AudioListener.volume=0;RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;RenderSettings.ambientLight=new Color(.6f,.66f,.72f);
                var preview=root.AddComponent<NereidaPreview>();preview.Build(NereidaPreview.LoadProfile());
                var sun=new GameObject("Sun").AddComponent<Light>();sun.transform.SetParent(root.transform);sun.type=LightType.Directional;sun.intensity=1.4f;sun.transform.rotation=Quaternion.Euler(55,-35,0);
                var camera=new GameObject("Camera").AddComponent<Camera>();camera.transform.SetParent(root.transform);camera.orthographic=true;camera.nearClipPlane=.1f;camera.farClipPlane=900;camera.backgroundColor=new Color(.035f,.07f,.11f);camera.clearFlags=CameraClearFlags.SolidColor;
                yield return null;
                foreach(var bridge in preview.Map.VisibleSupports.Where(s=>s.IsBridge)) {
                    var mesh=root.GetComponentsInChildren<Transform>().Single(t=>t.name==bridge.Id).GetComponent<MeshFilter>().sharedMesh;
                    Assert.AreEqual(preview.Map.MiddleHeight-preview.Map.DeckThickness,mesh.bounds.min.y,1e-5,bridge.Id);
                    Assert.AreEqual(preview.Map.MiddleHeight,mesh.bounds.max.y,1e-5);
                }
                foreach(var support in preview.Map.VisibleSupports) {
                    var mesh=root.GetComponentsInChildren<Transform>().Single(t=>t.name==support.Id).GetComponent<MeshFilter>().sharedMesh;
                    foreach(var point in support.Bounds.Footprint.Vertices) {
                        var expected=new Vector3((float)point.X,(float)support.HeightAt(point),(float)point.Z);
                        Assert.True(mesh.vertices.Any(vertex=>Vector3.Distance(vertex,expected)<.001f),"Rendered boundary must include the exact support vertex: "+support.Id);
                    }
                }
                // Connector landing IDs refer to sections of the adjacent visible meshes.
                // All their corners must have actual support at the assigned height.
                foreach(var landing in preview.Map.Supports.Except(preview.Map.VisibleSupports))
                    foreach(var vertex in landing.Bounds.Footprint.Vertices)
                        Assert.IsTrue(preview.Map.VisibleSupports.Any(surface=>surface.Contains(vertex) &&
                            Math.Abs(surface.HeightAt(vertex)-landing.HeightAt(vertex))<1e-5),landing.Id+" at "+vertex);
                var water=root.transform.Find("Open water (not traversable)").GetComponent<MeshRenderer>();
                Assert.Less(water.bounds.max.y,0);
                Assert.Greater(water.bounds.extents.x,preview.Map.HalfExtent);
                Assert.AreEqual(4,water.sharedMaterial.GetFloat("_Role"));
                Assert.That(water.sharedMaterial.GetTexture("_CoastDistance").width,Is.GreaterThan(1));
                var decks = preview.Map.Ramps.Concat(preview.Map.VisibleSupports.Where(s => s.IsBridge)).ToArray();
                Assert.AreEqual(16, decks.Length);
                var deckProperties = new MaterialPropertyBlock();
                var surfaces = root.GetComponentsInChildren<MeshRenderer>();
                foreach (var deck in decks)
                {
                    var renderer = surfaces.Single(r => r.name == deck.Id);
                    Assert.AreEqual(deck.IsBridge ? 7 : 6, renderer.sharedMaterial.GetFloat("_Role"), deck.Id);
                    renderer.GetPropertyBlock(deckProperties);
                    var footprint = deck.Bounds;
                    var expected = new Vector4((float)(footprint.MinX+footprint.MaxX)*.5f, (float)(footprint.MinZ+footprint.MaxZ)*.5f,
                        (float)(footprint.MaxX-footprint.MinX)*.5f, (float)(footprint.MaxZ-footprint.MinZ)*.5f);
                    Assert.AreEqual(expected, deckProperties.GetVector("_RampSpan"), "Frost follows both road shoulders of " + deck.Id);
                }
                // Each end must share its shader frame with exactly one receiving
                // shelf at deck elevation. This also covers rotated and descending ends.
                var shelves = preview.Map.VisibleSupports.Except(decks).ToArray();
                foreach (var deck in decks)
                {
                    surfaces.Single(r => r.name == deck.Id).GetPropertyBlock(deckProperties);
                    var ends = deckProperties.GetVectorArray("_DeckLandings");
                    Assert.AreEqual(2, deckProperties.GetFloat("_LandingCount"), deck.Id);
                    Assert.AreEqual(2, ends.Length, deck.Id);
                    Assert.AreEqual(-ends[0].z, ends[1].z);
                    Assert.AreEqual(-ends[0].w, ends[1].w);
                    foreach (var end in ends)
                    {
                        var direction = new Vector2(end.z, end.w).normalized;
                        var edge = new Spacewars.Simulation.NavPoint(end.x, end.y);
                        var outside = new Spacewars.Simulation.NavPoint(end.x + .1 * direction.x, end.y + .1 * direction.y);
                        var shelf = shelves.Single(s => s.Contains(outside) && Math.Abs(s.HeightAt(outside) - deck.HeightAt(edge)) < .001);
                        surfaces.Single(r => r.name == shelf.Id).GetPropertyBlock(deckProperties);
                        Assert.LessOrEqual(deckProperties.GetFloat("_LandingCount"), 8, shelf.Id);
                        CollectionAssert.Contains(deckProperties.GetVectorArray("_DeckLandings"), end, deck.Id + " -> " + shelf.Id);
                    }
                }
                foreach (var site in preview.Map.Sites(Spacewars.Simulation.PlayableProfile.Default))
                {
                    if (site.Kind == Spacewars.Simulation.PlayableBuildingKind.RelayTower) continue;
                    var yard = root.transform.Find("Nereida yard " + site.Id);
                    Assert.IsNotNull(yard, "Missing permanent yard at site " + site.Id);
                    Assert.IsNull(yard.GetComponent<Collider>());
                    var centerHeight = preview.Map.SurfaceHeight(site.Position);
                    foreach (var vertex in yard.GetComponent<MeshFilter>().sharedMesh.vertices)
                    {
                        var world = yard.TransformPoint(vertex);
                        var at = new Spacewars.Simulation.NavPoint(world.x, world.z);
                        Assert.AreEqual(centerHeight, preview.Map.SurfaceHeight(at), 1e-4, "Yard crosses a ledge at site " + site.Id);
                        Assert.That(world.y - centerHeight, Is.InRange(.005, .019), "Between terrain and the minimum construction apron height");
                    }
                }
                Assert.AreEqual(20,root.GetComponentsInChildren<Transform>().Count(t=>t.name.StartsWith("Reserved site ")));
                var labs=root.GetComponentsInChildren<Transform>().Where(t=>t.name=="Station laboratory").ToArray();
                Assert.AreEqual(4,labs.Length);Assert.AreEqual(4,labs.Select(t=>t.localPosition).Distinct().Count(),"Station compounds must use distinct layouts.");
                Assert.AreEqual(4,labs.Select(t=>t.localScale).Distinct().Count(),"Station laboratories must have distinct authored footprints.");
                var piers = surfaces.Where(r => r.name.StartsWith("Bridge water pier/")).ToArray();
                Assert.AreEqual(16,piers.Length);
                foreach (var pier in piers)
                {
                    Assert.IsNull(pier.GetComponent<Collider>());
                    var detail = pier.GetComponent<ModelDetailLod>();
                    var tiers = new[]{detail.OriginalMeshes[0],detail.NormalMeshes[0],detail.FarMeshes[0]};
                    Assert.Greater(tiers[0].triangles.Length,tiers[1].triangles.Length);
                    Assert.Greater(tiers[1].triangles.Length,tiers[2].triangles.Length);
                    Assert.AreEqual(11,pier.sharedMaterial.GetFloat("_Role"));
                    Assert.That(pier.bounds.max.y,Is.EqualTo(preview.Map.MiddleHeight-preview.Map.DeckThickness+.015).Within(.002));
                    foreach (var tier in tiers)
                    {
                        var finish = new System.Collections.Generic.List<Vector4>();
                        tier.GetUVs(0,finish);
                        Assert.True(finish.Any(v => v.z > .8f && v.y > 0),"Ice above the waterline");
                        foreach (var vertex in tier.vertices)
                        {
                            var at = pier.transform.TransformPoint(vertex);
                            var pos = new Spacewars.Simulation.NavPoint(at.x,at.z);
                            Assert.True(decks.Any(d => d.IsBridge && d.Contains(pos)),pier.name+" must meet the deck");
                            Assert.False(preview.Map.VisibleSupports.Any(d => !d.IsBridge && d.Contains(pos)),pier.name+" leaves the water channel");
                        }
                    }
                }
                foreach (var arm in preview.Map.VisibleSupports.Where(s => s.Id.StartsWith("ice-arm/")))
                {
                    var ice = surfaces.Single(r => r.name == arm.Id).GetComponent<MeshFilter>().sharedMesh;
                    var tags = new System.Collections.Generic.List<Vector4>();
                    ice.GetUVs(0,tags);
                    var vertices = ice.vertices;
                    Assert.AreEqual(vertices.Length,tags.Count,arm.Id);
                    var bridge = decks.Single(d => d.Id == arm.Id.Replace("ice-arm/","bridge/"));
                    bool facetAtBridge = false, crackAtBridge = false;
                    for (int i=0; i<tags.Count; ++i)
                    {
                        if (tags[i].z < .5f) continue;
                        var pos = new Spacewars.Simulation.NavPoint(vertices[i].x,vertices[i].z);
                        Assert.Less(arm.Bounds.Footprint.DistanceSquared(pos),1e-8,arm.Id + " shoreline escapes the ice");
                        if (bridge.Bounds.Footprint.DistanceSquared(pos) > 10*10) continue;
                        if (tags[i].z == 1 && vertices[i].y < -.25f) facetAtBridge = true;
                        if (tags[i].z == 2 && Math.Abs(tags[i].w) == 1) crackAtBridge = true;
                    }
                    Assert.True(facetAtBridge && crackAtBridge,arm.Id + " needs broken faces and inland fissures near the bridge");
                    var drift = surfaces.Single(r => r.name == "ice-flotsam/"+arm.Id);
                    Assert.IsNull(drift.GetComponent<Collider>());
                    var detail = drift.GetComponent<MeshFilter>().sharedMesh;
                    var kinds = new System.Collections.Generic.List<Vector4>();
                    detail.GetUVs(0,kinds);
                    var pieces = detail.vertices;
                    int beneathDeck = 0;
                    for (int i=0; i<pieces.Length; ++i)
                    {
                        if (kinds[i].z != 1 || kinds[i].x != 0 || kinds[i].y != 0) continue;
                        var p = new Spacewars.Simulation.NavPoint(pieces[i].x,pieces[i].z);
                        Assert.False(preview.Map.VisibleSupports.Any(s => !s.IsBridge && s.Contains(p)),drift.name);
                        Assert.That(pieces[i].y+preview.Map.WaterDepth,Is.InRange(.05,.3));
                        Assert.True(kinds.Any(v => v.z < 0 && v.w == kinds[i].w),"Fragment has no matching ripple");
                        foreach (var pier in piers)
                        {
                            var center = pier.transform.position;
                            float reach = Vector2.Distance(new Vector2(center.x,center.z),new Vector2(pieces[i].x,pieces[i].z));
                            Assert.Greater(reach,1.94f*(float)preview.Map.Scale,"Ice fragment intersects a pier");
                        }
                        if (bridge.Contains(p)) beneathDeck++;
                    }
                    Assert.Greater(beneathDeck,0,arm.Id+" has no floating ice under the bridge");
                }
                foreach(var fracture in root.GetComponentsInChildren<Transform>().Where(t=>t.name.StartsWith("Ice fracture/"))) {
                    Assert.IsNull(fracture.GetComponent<Collider>());
                    foreach(var vertex in fracture.GetComponent<MeshFilter>().sharedMesh.vertices)
                        Assert.True(preview.Map.IsValidLocation(new Spacewars.Simulation.NavLocation(new Spacewars.Simulation.NavPoint(vertex.x,vertex.z),"ice"),0),"Ice artwork must not extend into water");
                }
                Assert.AreEqual(4,root.GetComponentsInChildren<Transform>().Count(t=>t.name.StartsWith("Ice fracture/")));
                foreach(string feature in new[]{"Antenna spine","Observatory dome","Cooling stack","Stepped roof annex"})
                    Assert.True(root.GetComponentsInChildren<Transform>().Any(t=>t.name==feature),feature);
                preview.Art.Validate();
                foreach(var parameter in preview.Art.Parameters()) {
                    float old=parameter.Read();parameter.Write(float.NaN);
                    Assert.Throws<ArgumentException>(()=>preview.Art.Validate(),parameter.Path);parameter.Write(old);
                }
                var drifts=root.GetComponentsInChildren<Transform>().Where(t=>t.name.StartsWith("Snow drift/")).ToArray();
                Assert.AreEqual(8,drifts.Length);
                foreach(var drift in drifts) {
                    Assert.IsNull(drift.GetComponent<Collider>());
                    var mesh=drift.GetComponent<MeshFilter>().sharedMesh;
                    foreach(var vertex in mesh.vertices)Assert.True(preview.Map.IsValidLocation(new Spacewars.Simulation.NavLocation(new Spacewars.Simulation.NavPoint(vertex.x,vertex.z),"ice"),0),drift.name);
                    Assert.Less(mesh.bounds.max.y,.03f,"Flush art cannot close or raise a route");
                }
                var imports=new System.Collections.Generic.List<string>();
                foreach(var role in new[]{"NaturalFrontier/Rock","NaturalFrontier/Concrete","NaturalFrontier/Steel","Nereida/ShelfIce"})foreach(var suffix in new[]{"","-b","-c"}) {
                    var tex=Resources.Load<Texture2D>("Environment/"+role+suffix);
                    Assert.IsNotNull(tex);Assert.GreaterOrEqual(tex.width,1024);Assert.Greater(tex.mipmapCount,1);
                    Assert.AreEqual(TextureWrapMode.Repeat,tex.wrapMode);Assert.AreEqual(FilterMode.Trilinear,tex.filterMode);Assert.GreaterOrEqual(tex.anisoLevel,8);
                    Assert.AreNotEqual(TextureFormat.RGBA32,tex.format,"Imported family must remain compressed");
                    imports.Add(tex.name+": "+tex.width+"x"+tex.height+" "+tex.format+" mips="+tex.mipmapCount+" "+tex.wrapMode+" "+tex.filterMode+" aniso="+tex.anisoLevel);
                }
                foreach(var support in preview.Map.VisibleSupports)Assert.AreEqual("Spacewars/NereidaSurface",root.GetComponentsInChildren<Transform>().Single(t=>t.name==support.Id).GetComponent<Renderer>().sharedMaterial.shader.name);
                foreach(var finish in root.GetComponentsInChildren<Transform>().Where(t=>t.name.StartsWith("Finish/"))) {
                    var point=new Spacewars.Simulation.NavPoint(finish.position.x,finish.position.z);
                    Assert.True(Enumerable.Range(0,4).Any(q=>preview.Map.IsValidLocation(new Spacewars.Simulation.NavLocation(point,"home/"+q),0)),finish.name);
                    var lab=labs.Single(l=>Math.Abs(l.position.x-finish.position.x)<20&&Math.Abs(l.position.z-finish.position.z)<20);
                    foreach(var vertex in finish.GetComponent<MeshFilter>().sharedMesh.vertices) {
                        var local=lab.InverseTransformPoint(finish.TransformPoint(vertex));
                        Assert.LessOrEqual(Math.Abs(local.x),.501f,finish.name+" laboratory X envelope");
                        Assert.LessOrEqual(Math.Abs(local.z),.501f,finish.name+" laboratory Z envelope");
                    }
                    Assert.Greater(finish.GetComponent<Renderer>().bounds.min.y,(float)preview.Map.HomeHeight-.01f);
                }
                Assert.False(root.GetComponentsInChildren<Renderer>().Any(r=>r.sharedMaterials.Any(m=>!m||!m.shader.isSupported)));
                var output=Environment.GetEnvironmentVariable("NEREIDA_EVIDENCE")??Path.GetFullPath("../.local/nereida-review");Directory.CreateDirectory(output);
                Shot("top-down",new Vector3(0,340,0),new Vector3(0,0,0),148);
                Shot("oblique",new Vector3(180,210,-220),new Vector3(0,0,0),205);
                File.WriteAllLines(Path.Combine(output,"texture-imports.txt"),imports);
                Shot("station-ramp",new Vector3(34,39,69),new Vector3(62,9,98),21);
                Shot("ice-close",new Vector3(25,45,106),new Vector3(0,0,94),30);
                Shot("station-close",new Vector3(140,70,147),new Vector3(108,12,109),36);
                Shot("vertical-cliff",new Vector3(53,5,124),new Vector3(80,5,115),23);
                Shot("underpass",new Vector3(0,8,95),new Vector3(0,3,42),34);
                File.WriteAllText(Path.Combine(output,"render-state.txt"),preview.Map.Id+"@"+preview.Map.Revision+"; actual Unity meshes; Editor PlayMode inspection; no live match; no seed-dependent geometry; profile Resources/NereidaProfile.json; inspection scene with current Nereida art profile.\n");
                void Shot(string name,Vector3 position,Vector3 target,float size) {
                    camera.transform.position=position;camera.transform.LookAt(target,Math.Abs(position.x)<.01f&&Math.Abs(position.z)<.01f?Vector3.forward:Vector3.up);camera.orthographicSize=size;
                    // Fixed capture resolution is evidence quality, not gameplay tuning.
                    var rt=new RenderTexture(1600,1600,24);var old=RenderTexture.active;var png=new Texture2D(1600,1600,TextureFormat.RGB24,false);
                    try{camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;png.ReadPixels(new Rect(0,0,1600,1600),0,0);png.Apply();
                        var pixels=png.GetPixels32();if(name=="top-down"||name=="oblique"||name=="underpass")Assert.Greater(pixels.Count(c=>c.g>c.r+12&&c.b>c.r+12),pixels.Length/20,"Ice/water missing from actual render");
                        File.WriteAllBytes(Path.Combine(output,name+".png"),png.EncodeToPNG());}
                    finally{camera.targetTexture=null;RenderTexture.active=old;Object.Destroy(png);rt.Release();Object.Destroy(rt);}
                }
            }
            finally{AudioListener.volume=volume;RenderSettings.ambientLight=ambient;RenderSettings.ambientMode=ambientMode;Object.Destroy(root);}
            yield return null;
        }
    }
}
