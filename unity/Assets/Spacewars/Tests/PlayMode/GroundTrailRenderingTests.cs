using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
namespace Spacewars.Tests.PlayMode
{
 public sealed class GroundTrailRenderingTests
 {
  [UnityTest] public IEnumerator MossImpressionsAreActuallyVisibleOnGround()=>RenderImpressions(PlayableEntityKind.Tank);
  [UnityTest] public IEnumerator CerberusImpressionsAreActuallyVisibleOnGround()=>RenderImpressions(PlayableEntityKind.Cerberus);
  [UnityTest] public IEnumerator IglaImpressionsAreActuallyVisibleOnGround()=>RenderImpressions(PlayableEntityKind.Igla);
  [UnityTest] public IEnumerator SnowTreadsAreMoreVisibleOnThermalRift()
      => SurfaceContrast(new ThermalRiftMap(), new NavPoint(75, 38), "thermal-rift", GroundTrailSurfaceKind.Snow);

  [UnityTest] public IEnumerator SnowTreadsAreMoreVisibleOnNereida()
  {
   var map = new NereidaMap(NereidaPreview.LoadProfile());
   return SurfaceContrast(map, map.Point(0, -9, 75), "nereida", GroundTrailSurfaceKind.Snow);
  }

  [UnityTest] public IEnumerator TracksStandOutOnTexturedMoss()
      => SurfaceContrast(new MossHighlandMap(), new NavPoint(12, 12), "moss", GroundTrailSurfaceKind.Grass, 1.2);

  [UnityTest] public IEnumerator SlagTreadsAreMoreVisibleOnFoundry()
      => SurfaceContrast(new FoundryMap(new FoundryProfileData()), new NavPoint(0, 0), "foundry", GroundTrailSurfaceKind.Slag);

  [UnityTest] public IEnumerator SaltTreadsAreMoreVisibleOnWhiteMeridian()
      => SurfaceContrast(new WhiteMeridianMap(), new NavPoint(-12, -8), "white-meridian", GroundTrailSurfaceKind.Salt, 1.15);

  static IEnumerator SurfaceContrast(IPlayableTerrain map, NavPoint searchCenter, string label,
      GroundTrailSurfaceKind surface, double minimumContrast = 1.25)
  {
   var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), map);
   var host = new GameObject("Trail contrast " + label);
   var camera = new GameObject("Snow trail camera").AddComponent<Camera>();
   camera.transform.SetParent(host.transform);
   var target = new RenderTexture(960, 640, 24);
   var pixels = new Texture2D(960, 640, TextureFormat.RGB24, false);
   bool enabled = NativeGraphicsSettings.GroundTrailsEnabled;
   try
   {
    using var world = new PlayableWorld(host.transform, profile, staged: true);
    yield return world.Preparation;
    var travel = FindLooseLane(world, searchCenter, surface);
    var first = world.Point(travel.From);
    var last = world.Point(travel.To);
    var focus = (first + last) / 2;
    var sun = new GameObject("Map sunlight").AddComponent<Light>();
    sun.transform.SetParent(host.transform);
    IndustrialLightingProfile.Load(map.Id).ApplyScene(sun);
    world.Fog.ShowPublic();
    camera.orthographic = true;
    camera.orthographicSize = 10;
    camera.transform.position = focus + new Vector3(8, 24, -16);
    camera.transform.LookAt(focus);
    target.Create();
    camera.targetTexture = target;
    var view = new PlayableSnapshot(profile.ProfileId, profile.Revision, 1, 7319, 1, 5,
        RuntimeStatus.Running, false, PlayableMatchOutcome.Playing, 0, null,
        Array.Empty<PlayableEntitySnapshot>(), Array.Empty<PlayableBuildingSnapshot>(),
        Array.Empty<PlayableProjectileSnapshot>(), new PlayableRuntimeMetrics(0, 0, 0, 0, 0), null,
        groundTrails: new[] { travel });
    var output = Environment.GetEnvironmentVariable("SPACEWARS_TRAIL_RENDER_OUTPUT");
    Color32[] Capture(string state)
    {
     camera.Render();
     var previous = RenderTexture.active;
     try
     {
      RenderTexture.active = target;
      pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
      pixels.Apply();
     }
     finally { RenderTexture.active = previous; }
     if (!string.IsNullOrEmpty(output))
     {
      Directory.CreateDirectory(output);
      File.WriteAllBytes(Path.Combine(output, label + "-" + state + ".png"), pixels.EncodeToPNG());
     }
     return pixels.GetPixels32();
    }
    var style = world.TrailArt;
    var defaultStyle = new GroundTrailProfile();
    var candidateSnow = style.snowTint;
    var candidateMoss = style.mossStrength;
    var candidateSalt = style.saltStrength;
    var candidateSlag = style.slagStrength;
    NativeGraphicsSettings.GroundTrailsEnabled = false;
    world.RenderGroundTrails(view);
    yield return null;
    var clean = Capture("clean");
    NativeGraphicsSettings.GroundTrailsEnabled = true;
    style.snowTint = defaultStyle.snowTint;
    style.mossStrength = defaultStyle.mossStrength;
    style.saltStrength = defaultStyle.saltStrength;
    style.slagStrength = defaultStyle.slagStrength;
    world.RenderGroundTrails(view);
    int quads = world.GroundTrailQuadCount;
    Assert.Greater(quads, 0);
    yield return null;
    var before = Capture("before");
    NativeGraphicsSettings.GroundTrailsEnabled = false;
    world.RenderGroundTrails(view);
    style.snowTint = candidateSnow;
    style.mossStrength = candidateMoss;
    style.saltStrength = candidateSalt;
    style.slagStrength = candidateSlag;
    NativeGraphicsSettings.GroundTrailsEnabled = true;
    world.RenderGroundTrails(view);
    Assert.AreEqual(quads, world.GroundTrailQuadCount);
    yield return null;
    var after = Capture("after");
    long Contrast(Color32[] tracked)
    {
     long darkening = 0;
     for (int i = 0; i < clean.Length; i++)
      darkening += Math.Max(0, clean[i].r + clean[i].g + clean[i].b - tracked[i].r - tracked[i].g - tracked[i].b);
     return darkening;
    }
    long beforeContrast = Contrast(before), afterContrast = Contrast(after);
    TestContext.WriteLine(label + " quads=" + quads + " prior contrast=" + beforeContrast + " candidate contrast=" + afterContrast);
    Assert.Greater(beforeContrast, 1000, "The baseline needs a visible impression on the photographed surface.");
    Assert.Greater(afterContrast, beforeContrast * minimumContrast, "Readability needs a visible pixel contrast gain.");
   }
   finally
   {
    NativeGraphicsSettings.GroundTrailsEnabled = enabled;
    camera.targetTexture = null;
    target.Release();
    UnityEngine.Object.DestroyImmediate(target);
    UnityEngine.Object.DestroyImmediate(pixels);
    UnityEngine.Object.DestroyImmediate(host);
   }
  }

  static PlayableGroundTrail FindLooseLane(PlayableWorld world, NavPoint center, GroundTrailSurfaceKind surface)
  {
   foreach (double heading in new[] { 0d, Math.PI / 2, Math.PI / 3, 2 * Math.PI / 3 })
   for (int z = -9; z <= 9; z++)
   for (int x = -9; x <= 9; x++)
   {
    double dx = Math.Cos(heading), dz = Math.Sin(heading);
    var from = new NavPoint(center.X + x, center.Z + z);
    bool onSurface = true;
    for (double step = -1.5; step <= 7 && onSurface; step += .5)
    for (int side = -1; side <= 1 && onSurface; side++)
     onSurface = world.TrailSurface(new NavPoint(from.X + step * dx - side * 1.2 * dz,
         from.Z + step * dz + side * 1.2 * dx)) == surface;
    if (onSurface) return new PlayableGroundTrail(from, new NavPoint(from.X + 7 * dx, from.Z + 7 * dz),
        heading, 0, 3, PlayableEntityKind.Tank);
   }
   throw new AssertionException("No lane on the requested surface fits both tracks.");
  }

  [UnityTest] public IEnumerator ThermalRiftPermanentPavingFollowsMapSites()
  {
   var map = new ThermalRiftMap();
   var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), map);
   var host = new GameObject("Thermal Rift permanent paving");
   try {
    using var world = new PlayableWorld(host.transform, profile, staged: true);
    yield return world.Preparation;
    var surfaces = world.GraphicsRoot.GetComponentsInChildren<MeshRenderer>();
    foreach (var site in map.Sites(profile)) {
     string prefix = site.Kind == PlayableBuildingKind.RelayTower ? "Relay ground " : "Polar yard ";
     Assert.AreEqual(1, surfaces.Count(renderer => renderer.name == prefix + site.Id), prefix + site.Id);
     Assert.AreEqual(GroundTrailSurfaceKind.Hard, world.TrailSurface(site.Position), prefix + site.Id);
    }
    foreach (int side in new[] { -1, 1 }) {
     Assert.AreEqual(GroundTrailSurfaceKind.Hard, world.TrailSurface(new NavPoint(side * 65, 33)), "Road down the slope");
     Assert.AreEqual(GroundTrailSurfaceKind.Snow, world.TrailSurface(new NavPoint(side * 70, 33)), "Snow beside the road");
    }
   } finally { UnityEngine.Object.DestroyImmediate(host); }
  }
  [UnityTest] public IEnumerator LunarRepairDeckAtGameplayZoom()
  {
   var profile=PlayableProfile.Create(PlayableProfile.Default.CopyData(),new DeafMirrorMap());
   var host=new GameObject("Repair deck surface check");
   var world=new PlayableWorld(host.transform,profile,staged:true);
   bool enabled=NativeGraphicsSettings.GroundTrailsEnabled;
   var camera=new GameObject("Deck camera").AddComponent<Camera>();
   camera.transform.SetParent(host.transform);
   var target=new RenderTexture(960,640,24);
   var pixels=new Texture2D(960,640,TextureFormat.RGB24,false);
   try {
    yield return world.Preparation;
    var sun=new GameObject("Lunar sunlight").AddComponent<Light>();
    sun.transform.SetParent(host.transform);
    IndustrialLightingProfile.Load(profile.AuthoredMap.Id).ApplyScene(sun);
    world.Fog.ShowPublic();
    camera.orthographic=true;
    camera.orthographicSize=13;
    camera.transform.position=new Vector3(166,40,-23);
    camera.transform.LookAt(new Vector3(166,0,9));
    camera.targetTexture=target;
    var travel=new PlayableGroundTrail(new NavPoint(166,28),new NavPoint(166,0),-Math.PI/2,0,3,PlayableEntityKind.Tank);
    var view=new PlayableSnapshot(profile.ProfileId,profile.Revision,1,7319,1,5,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,groundTrails:new[]{travel});
    NativeGraphicsSettings.GroundTrailsEnabled=true;
    world.RenderGroundTrails(view);
    Assert.Greater(world.GroundTrailQuadCount,0);
    yield return null;
    camera.Render();
    var previous=RenderTexture.active;
    try {
     RenderTexture.active=target;
     pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
     pixels.Apply();
    } finally { RenderTexture.active=previous; }
    var output=Environment.GetEnvironmentVariable("SPACEWARS_TRAIL_RENDER_OUTPUT");
    if(!string.IsNullOrEmpty(output)) {
     Directory.CreateDirectory(output);
     File.WriteAllBytes(Path.Combine(output,"lunar-repair-deck.png"),pixels.EncodeToPNG());
    }
   } finally {
    NativeGraphicsSettings.GroundTrailsEnabled=enabled;
    world.Dispose();
    camera.targetTexture=null;
    target.Release();
    UnityEngine.Object.DestroyImmediate(target);
    UnityEngine.Object.DestroyImmediate(pixels);
    UnityEngine.Object.DestroyImmediate(host);
   }
  }
  [UnityTest] public IEnumerator PreparedMapSurfaceInventory()
  {
   var author=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Spacewars.Editor.PreparedMapsAuthoring")).First(t=>t!=null);
   var keys=(string[])author.GetField("Maps").GetValue(null);
   foreach(string key in keys){
    var profile=(PlayableProfile)author.GetMethod("Profile").Invoke(null,new object[]{key});
    var host=new GameObject("Surface inventory "+key);
    var world=new PlayableWorld(host.transform,profile,staged:true);
    try{
     yield return world.Preparation;
     var counts=new int[Enum.GetValues(typeof(GroundTrailSurfaceKind)).Length];
     int extent=(int)profile.ArenaHalfExtent;
     for(int z=-extent+1;z<extent;z+=3)
      for(int x=-extent+1;x<extent;x+=3){
       var point=new NavPoint(x,z);
       if(profile.AuthoredMap!=null && profile.AuthoredMap.SupportAt(point)==null)continue;
       counts[(int)world.TrailSurface(point)]++;
      }
     var expected=key switch{
      "MossHighland"=>GroundTrailSurfaceKind.Grass,
      "WhiteMeridian"=>GroundTrailSurfaceKind.Salt,
      "CrimsonGrove" or "ThreeCrossings"=>GroundTrailSurfaceKind.Soil,
      "ThermalRift" or "Nereida"=>GroundTrailSurfaceKind.Snow,
      "Foundry"=>GroundTrailSurfaceKind.Slag,
      "BasaltCrown" or "DeafMirror" or "AiTest" or "Campaign"=>GroundTrailSurfaceKind.Sand,
      "AntennaCity" or "NullDock" or "Diagnostic" or "ProvingGround" or "ProvingGroundNarrow" or "ProvingGroundMedium" or "ProvingGroundWide"=>GroundTrailSurfaceKind.Hard,
      _=>throw new AssertionException("Classify the new map "+key)
     };
     TestContext.WriteLine(key+" "+string.Join(" ",counts.Select((count,index)=>(GroundTrailSurfaceKind)index+"="+count)));
     if(key=="MossHighland")Assert.Greater(counts[(int)GroundTrailSurfaceKind.Soil],0,"Exposed damp soil in the moss");
     if(key=="ThermalRift")Assert.Greater(counts[(int)GroundTrailSurfaceKind.Soil],0,"Thawed ground by the turbines");
     var output=Environment.GetEnvironmentVariable("SPACEWARS_SURFACE_INVENTORY");
     if(!string.IsNullOrEmpty(output)){
      Directory.CreateDirectory(output);
      var capture=typeof(PlayableWorld).Assembly.GetType("Spacewars.Presentation.PlayableMapOverheadCapture").GetMethod("Capture");
      int size=PlayableTacticalMapTerrain.Resolution(profile);
      var image=(byte[])capture.Invoke(null,new object[]{world,profile,size});
      File.WriteAllBytes(Path.Combine(output,key+".png"),image);
      if(key=="DeafMirror" || key=="ThermalRift" || key=="BasaltCrown"){
       string cacheKey=PreparedMapCache.Key(profile.AuthoredMap,profile,size);
       File.WriteAllBytes(Path.Combine(output,PlayableTacticalMapTerrain.OverheadGroup(key)+".bytes"),
           PreparedMapCache.Envelope(cacheKey,writer=>writer.Write(image)));
      }
     }
     Assert.Greater(counts[(int)expected],0,key);
     if(expected==GroundTrailSurfaceKind.Hard)Assert.AreEqual(counts.Sum(),counts[0],key+" hard flooring");
    }finally{world.Dispose();UnityEngine.Object.DestroyImmediate(host);}
   }
  }
  IEnumerator RenderImpressions(PlayableEntityKind vehicle)
  {
   var output=Environment.GetEnvironmentVariable("SPACEWARS_TRAIL_RENDER_OUTPUT");if(string.IsNullOrEmpty(output))output=Path.Combine(Application.temporaryCachePath,"ground-trail-rendering");Directory.CreateDirectory(output);
   bool previous=NativeGraphicsSettings.GroundTrailsEnabled;var host=new GameObject("trail material diagnostic");var p=PlayableProfile.Create(PlayableProfile.Default.CopyData(),new MossHighlandMap());var world=new PlayableWorld(host.transform,p,staged:true);yield return world.Preparation;
   var light=new GameObject("sun").AddComponent<Light>();light.transform.SetParent(host.transform);IndustrialLightingProfile.Load(p.AuthoredMap.Id).ApplyScene(light);
   var cam=new GameObject("camera").AddComponent<Camera>();cam.transform.SetParent(host.transform);cam.orthographic=true;cam.orthographicSize=8;cam.transform.position=new Vector3(-30,20,-42);cam.transform.LookAt(new Vector3(-33,0,-24));cam.nearClipPlane=.1f;cam.farClipPlane=300;
   var rt=new RenderTexture(960,640,24);rt.Create();cam.targetTexture=rt;var image=new Texture2D(960,640,TextureFormat.RGB24,false);
   try{
   var fact=new PlayableGroundTrail(new NavPoint(-40,-24),new NavPoint(-26,-24),0,0,3,vehicle);
   var view=new PlayableSnapshot(p.ProfileId,p.Revision,1,7319,1,5,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,groundTrails:new[]{fact});
    world.Fog.ShowPublic();NativeGraphicsSettings.GroundTrailsEnabled=true;world.RenderGroundTrails(view);Assert.Greater(world.GroundTrailQuadCount,0);
    Color32[] withTrails=null,withoutTrails=null;
    foreach(bool enabled in new[]{true,false}){
     NativeGraphicsSettings.GroundTrailsEnabled=enabled;world.RenderGroundTrails(view);yield return null;cam.Render();var prev=RenderTexture.active;RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,960,640),0,0);image.Apply();RenderTexture.active=prev;
     if(enabled)withTrails=image.GetPixels32();else withoutTrails=image.GetPixels32();
     File.WriteAllBytes(Path.Combine(output,vehicle+(enabled?"-enabled.png":"-disabled.png")),image.EncodeToPNG());
    }
    int changed=0,darker=0;for(int i=0;i<withTrails.Length;i++){int difference=withoutTrails[i].r+withoutTrails[i].g+withoutTrails[i].b-withTrails[i].r-withTrails[i].g-withTrails[i].b;if(Math.Abs(difference)>15)changed++;if(difference>15)darker++;}
    TestContext.WriteLine("VISIBLE_PIXELS changed="+changed+" darker="+darker);Assert.Greater(changed,1000,"Visible impressions must change actual rendered ground, not only populate geometry");Assert.Greater(darker,changed*.9,"Impressions must retain dark ground lighting");
   }finally{NativeGraphicsSettings.GroundTrailsEnabled=previous;world.Dispose();cam.targetTexture=null;rt.Release();UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(host);}
  }
 }
}
