using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class ConstructionPadSurfaceOrderTests
{
    [UnityTest, Timeout(600000)]
    public IEnumerator PreparedGroundStaysBelowEveryConstructionPad() => InspectPads(false);

    [UnityTest, Timeout(600000)]
    public IEnumerator GroundStaysBelowMinimumHeightDecks() => InspectPads(true);

    private static IEnumerator InspectPads(bool minimumDeck)
    {
        var author = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Spacewars.Editor.PreparedMapsAuthoring")).First(t => t != null);
        var failures = new List<string>();
        var output = Environment.GetEnvironmentVariable("SPACEWARS_PAD_CHECK");
        var target = new RenderTexture(384, 384, 24);
        target.Create();
        var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        try {
            foreach (string key in (string[])author.GetField("Maps").GetValue(null)) {
                var profile = (PlayableProfile)author.GetMethod("Profile").Invoke(null, new object[]{key});
                var host = new GameObject("Construction surface inspection");
                var world = new PlayableWorld(host.transform, profile, staged:true);
                try {
                    if (minimumDeck) {
                        var art = EnvironmentArtProfile.Load();
                        var copy = JsonUtility.FromJson<EnvironmentArtProfile>(JsonUtility.ToJson(art));
                        copy.apronHeight = .02f;
                        typeof(PlayableWorld).GetField("apronArt", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(world,copy);
                    }
                    yield return world.Preparation;
                    world.SetPresentationLayer(8);
                    world.Fog.ShowPublic();
                    var camera = new GameObject("Pad camera").AddComponent<Camera>();
                    camera.transform.SetParent(host.transform);
                    camera.enabled = false;
                    camera.orthographic = true;
                    camera.targetTexture = target;
                    camera.allowHDR = false;
                    camera.allowMSAA = false;
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = Color.green;
                    camera.transform.rotation = Quaternion.Euler(90, 0, 0);
                    var sun = new GameObject("Inspection light").AddComponent<Light>();
                    sun.transform.SetParent(host.transform);
                    sun.transform.rotation = Quaternion.Euler(90, 0, 0);
                    sun.type = LightType.Directional;
                    sun.shadows = LightShadows.None;
                    var sites = TerritoryRules.Sites(profile).Where(s => s.Kind != PlayableBuildingKind.RelayTower).ToArray();
                    var view = new PlayableSnapshot(profile.ProfileId,profile.Revision,1,7,1,1,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,0,null,
                        Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),null,null,
                        sites.Select(s => new TerritorySiteSnapshot(s,PlayableOwner.Player,null,0,false,0,true)).ToArray());
                    world.RenderSites(view, camera);
                    var decks = host.GetComponentsInChildren<MeshRenderer>().Where(r => r.name == "Technical apron").ToArray();
                    var tint = new MaterialPropertyBlock();
                    tint.SetColor("_BaseColor", new Color(1,0,1,1));
                    foreach (var deck in decks) {
                        deck.gameObject.layer = 9;
                        deck.SetPropertyBlock(tint);
                    }
                    int expected = sites.Sum(s => 1+s.ConstructionSlots(profile).Count());
                    Assert.AreEqual(expected, decks.Length, key + " central, ordinary and defensive pads");
                    int covered = 0;
                    var checkedPads = new HashSet<MeshRenderer>();
                    foreach (var site in sites) {
                        var siteDecks = decks.Where(d => d.transform.parent.name.StartsWith("Site pad "+site.Id+":", StringComparison.Ordinal)).ToArray();
                        var bounds = siteDecks[0].bounds;
                        foreach (var deck in siteDecks) bounds.Encapsulate(deck.bounds);
                        camera.transform.position = bounds.center + Vector3.up*40;
                        camera.orthographicSize = Mathf.Max(bounds.extents.x,bounds.extents.z)+1;
                        camera.nearClipPlane = .1f;
                        camera.farClipPlane = 60;
                        Color32[] Capture(int layers) {
                            camera.cullingMask = layers;
                            camera.Render();
                            var previous = RenderTexture.active;
                            try {
                                RenderTexture.active = target;
                                pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                                pixels.Apply();
                                return pixels.GetPixels32();
                            } finally {RenderTexture.active = previous;}
                        }
                        var reference = Capture(1<<9);
                        var actual = Capture((1<<9)|(1<<8));
                        foreach (var deck in siteDecks) {
                            var at = camera.WorldToViewportPoint(deck.bounds.center);
                            int x = Mathf.FloorToInt(at.x*target.width), y = Mathf.FloorToInt(at.y*target.height);
                            Assert.That(x, Is.InRange(0,target.width-1), deck.transform.parent.name);
                            Assert.That(y, Is.InRange(0,target.height-1), deck.transform.parent.name);
                            var centerPixel = reference[y*target.width+x];
                            Assert.That(centerPixel.r,Is.GreaterThan(centerPixel.g+6),key+" "+deck.transform.parent.name+" outside reference image");
                            checkedPads.Add(deck);
                        }
                        int changed = 0, count = 0;
                        for (int i=0;i<reference.Length;i++) {
                            var p=reference[i];
                            if (p.r<=p.g+6 || p.b<=p.g+6)continue;
                            count++;
                            var q=actual[i];
                            if (Math.Abs(p.r-q.r)>2 || Math.Abs(p.g-q.g)>2 || Math.Abs(p.b-q.b)>2)changed++;
                        }
                        Assert.Greater(count,0,key+" site "+site.Id+" had no deck pixels");
                        covered += changed;
                        if (changed>0 && !string.IsNullOrEmpty(output)) {
                            Directory.CreateDirectory(output);
                            File.WriteAllBytes(Path.Combine(output,(minimumDeck?"minimum-":"")+key+"-"+site.Id+".png"),pixels.EncodeToPNG());
                        }
                    }
                    Assert.AreEqual(expected,checkedPads.Count,key+" inspected pads");
                    var result = $"{key}: {sites.Length} sites, {decks.Length} pads, {covered} covered pixels; {profile.ProfileId}@{profile.Revision}";
                    TestContext.WriteLine(result);
                    if (covered>0)failures.Add(result);
                } finally {world.Dispose(); UnityEngine.Object.Destroy(host);}
                yield return null;
            }
        } finally {
            target.Release();
            UnityEngine.Object.Destroy(target);
            UnityEngine.Object.Destroy(pixels);
        }
        Assert.IsEmpty(failures,string.Join("\n",failures));
    }
}
