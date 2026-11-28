using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class PersistentConstructionApronTests
{
    private GameObject host;
    private PlayableWorld world;
    private Camera camera;
    private long tick;
    private PlayableProfile profile;
    [SetUp] public void Setup()
    {
        profile=PlayableProfile.Default;host=new GameObject("Persistent apron preview");world=new PlayableWorld(host.transform,profile);world.Fog.ShowPublic();world.SetPresentationLayer(8);tick=0;
        camera=new GameObject("Apron camera").AddComponent<Camera>();camera.transform.SetParent(host.transform);camera.cullingMask=1<<8;camera.orthographic=true;camera.orthographicSize=10.5f;
        camera.transform.position=new Vector3(15,28,-28);camera.transform.LookAt(new Vector3(0,0,3));camera.backgroundColor=new Color(.06f,.09f,.1f);camera.clearFlags=CameraClearFlags.SolidColor;
        var light=new GameObject("Preview sun").AddComponent<Light>();light.transform.SetParent(host.transform);light.type=LightType.Directional;light.intensity=1.15f;light.transform.rotation=Quaternion.Euler(50,-35,0);
    }
    [TearDown] public void Cleanup(){world.Dispose();UnityEngine.Object.DestroyImmediate(host);}
    private Transform Pad(string key)=>host.GetComponentsInChildren<Transform>().Single(t=>t.name=="Site pad "+key);
    [UnityTest] public IEnumerator BasaltMinePadsFaceNearestEdgeAndStayAlignedThroughVisibilityChanges()
    {
        world.Dispose();
        var folder=Path.GetFullPath("../.local/basalt-mine-pad-facing");Directory.CreateDirectory(folder);
        var release=new NativeBalanceStore(PlayableProfile.Default,Path.Combine(folder,"balance.json"),false,startOnRelease:true).Active;
        var map=new BasaltCrownMap();profile=PlayableProfile.Create(release.CopyData(),map);
        Debug.Log("Basalt mine facing profile: "+profile.ProfileId+" / "+profile.Revision);
        world=new PlayableWorld(host.transform,profile);world.SetPresentationLayer(8);world.Fog.ShowPublic();
        yield return world.Preparation;
        var mines=map.Sites(profile).Where(s=>s.Kind==PlayableBuildingKind.Mine).ToArray();Assert.AreEqual(4,mines.Length);
        PlayableSnapshot View(int mode)=>new PlayableSnapshot(profile.ProfileId,profile.Revision,1,7,++tick,tick,
            RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),
            mode==3?mines.Select(s=>Building(100+s.Id,s.Kind,s.Position,s.Id,0)).ToArray():Array.Empty<PlayableBuildingSnapshot>(),
            Array.Empty<PlayableProjectileSnapshot>(),null,null,
            sites:mode==1||mode==3?mines.Select(s=>new TerritorySiteSnapshot(s,null,null,0,false,mode==3?100+s.Id:0,mode==3)).ToArray():null,
            discoveredSites:mode==2?mines:null,publicSites:mode==0?mines:null);
        var vacant=View(0);world.RenderSites(vacant,camera);
        var image=new RenderTexture(1600,1200,24);image.Create();camera.targetTexture=image;
        try
        {
            camera.orthographicSize=11;
            for(int i=0;i<mines.Length;i++)
            {
                camera.rect=new Rect((i%2)*.5f,(i/2)*.5f,.5f,.5f);
                var focus=world.Point(mines[i].Position);
                camera.transform.position=focus+new Vector3(0,40,-.01f);camera.transform.LookAt(focus,Vector3.forward);
                camera.Render();
            }
            var png=new Texture2D(image.width,image.height,TextureFormat.RGB24,false);var previous=RenderTexture.active;
            try{RenderTexture.active=image;png.ReadPixels(new Rect(0,0,image.width,image.height),0,0);png.Apply();File.WriteAllBytes(Path.Combine(folder,"mine-pads.png"),png.EncodeToPNG());}
            finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(png);}
        }
        finally{camera.rect=new Rect(0,0,1,1);camera.targetTexture=null;image.Release();UnityEngine.Object.DestroyImmediate(image);}
        foreach(int mode in new[]{0,1,2,3})foreach(float yaw in new[]{0f,73f,155f})
        {
            camera.transform.rotation=Quaternion.Euler(45,yaw,0);var view=View(mode);world.RenderSites(view,camera);
            if(mode==3)Actors(view);
            foreach(var site in mines)
            {
                var expected=Math.Abs(site.Position.X)>Math.Abs(site.Position.Z)
                    ?new Vector3(-(float)Math.Sign(site.Position.X),0,0):new Vector3(0,0,-(float)Math.Sign(site.Position.Z));
                Assert.That(Vector3.Dot(Pad(site.Id+":0").forward,expected),Is.GreaterThan(.9999f),"site "+site.Id+", visibility "+mode);
                if(mode==3)Assert.Less(Quaternion.Angle(Pad(site.Id+":0").rotation,world.Actors[100+site.Id].Hull.rotation),.001f);
            }
        }
    }
    private PlayableSnapshot SceneView(bool occupied,bool upgraded=false)
    {
        var sites=new[]{
            new TerritorySite(100,PlayableBuildingKind.Headquarters,new NavPoint(-7,7),Enumerable.Range(0,3).Select(i=>{double angle=i*2*Math.PI/3;return new TerritorySlot(i+1,new NavPoint(-7+profile.SlotRingRadius*Math.Cos(angle),7+profile.SlotRingRadius*Math.Sin(angle)),angle);}).ToArray()),
            new TerritorySite(200,PlayableBuildingKind.Outpost,new NavPoint(0,7),Array.Empty<TerritorySlot>()),
            new TerritorySite(300,PlayableBuildingKind.Mine,new NavPoint(7,7),Array.Empty<TerritorySlot>())};
        var buildings=sites.Select((s,i)=>Building(10+i,s.Kind,s.Position,s.Id,0)).ToList();
        if(occupied)foreach(var slot in sites[0].Slots)buildings.Add(Building(40+slot.Id,slot.Id==1?PlayableBuildingKind.Factory:slot.Id==2?PlayableBuildingKind.Refinery:PlayableBuildingKind.ScientificCenter,slot.Position,100,slot.Id,upgraded&&slot.Id==2));
        return new PlayableSnapshot(profile.ProfileId,profile.Revision,1,7,++tick,tick,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,1000,null,Array.Empty<PlayableEntitySnapshot>(),buildings.ToArray(),Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,sites.Select((s,i)=>new TerritorySiteSnapshot(s,PlayableOwner.Player,PlayableOwner.Player,1,false,10+i,true)).ToArray());
    }
    private static PlayableBuildingSnapshot Building(int id,PlayableBuildingKind kind,NavPoint position,int site,int slot,bool upgraded=false)=>new PlayableBuildingSnapshot(id,PlayableOwner.Player,kind,position,250,1,0,0,default,site,slot,phase:ConstructionPhase.Ready,refineryUpgraded:upgraded);
    private void Actors(PlayableSnapshot view)
    {
        foreach(var b in view.Buildings)
        {
            if(!world.Actors.TryGetValue(b.Id,out var a))a=world.Building(b.Id,b.Kind.ToString(),true);
            a.Root.position=world.Point(b.Position);a.Root.rotation=Quaternion.Euler(0,73,0);world.FaceBuilding(a,camera);a.Health.parent.gameObject.SetActive(false);
        }
    }
    private void Fits(PlayableBuildingSnapshot b)
    {
        var pad=Pad(b.SiteId+":"+b.SlotId);var bounds=pad.GetComponentInChildren<MeshFilter>().sharedMesh.bounds;var actor=world.Actors[b.Id];var art=EnvironmentArtProfile.Load();float margin=art.apronMargin+(b.Kind==PlayableBuildingKind.Outpost?art.outpostApronMargin:0);
        Assert.Less(Quaternion.Angle(pad.rotation,actor.Hull.rotation),.001f);
        // Replacement display meshes have different node names (the armored factory has no
        // separate concrete mesh). The retained StyleA prefab is the approved support datum.
        string key=b.Kind==PlayableBuildingKind.ScientificCenter?"research-scanner":b.Kind==PlayableBuildingKind.Refinery&&b.RefineryUpgraded?"refineryUpgraded":b.Kind.ToString().ToLowerInvariant();
        var calibration=Resources.Load<GameObject>("StyleA/"+key);Assert.NotNull(calibration,key+" support calibration");
        var half=Vector2.zero;
        void Measure(Vector3 modelCorner)
        {
            var p=pad.InverseTransformPoint(actor.Hull.TransformPoint(modelCorner));
            half=Vector2.Max(half,new Vector2(Mathf.Abs(p.x),Mathf.Abs(p.z)));
        }
        if(b.Kind==PlayableBuildingKind.ScientificCenter)
        {
            var nodes=calibration.GetComponentsInChildren<Transform>(true);
            foreach(var name in new[]{"footprintMin","footprintMax"})
                Measure(calibration.transform.InverseTransformPoint(nodes.Single(t=>t.name==name).position));
        }
        else
        {
            var foundation=calibration.GetComponentsInChildren<Renderer>(true).Single(r=>r.name.EndsWith(":foundation-concrete",StringComparison.Ordinal));
            for(int i=0;i<8;i++)
            {
                var bb=foundation.localBounds;var corner=bb.center+Vector3.Scale(bb.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                Measure(calibration.transform.InverseTransformPoint(foundation.transform.TransformPoint(corner)));
            }
        }
        Assert.AreEqual(half.x+margin,bounds.extents.x,.001f,b.Kind+" exact lower-platform width");
        Assert.AreEqual(half.y+margin,bounds.extents.z,.001f,b.Kind+" exact lower-platform depth");
        Assert.IsFalse(pad.GetComponentInChildren<MeshFilter>().sharedMesh.colors.Any(c=>c.b>c.r+.2f&&c.g>c.r+.2f),"No cyan/player-style corner markings");
        Assert.IsEmpty(pad.GetComponentsInChildren<Collider>());
        foreach(var t in pad.GetComponentsInChildren<Transform>())Assert.AreEqual(8,t.gameObject.layer);
    }
    [Test] public void EveryKindAndUpgradedRefineryMatchesItsLowerPlatform()
    {
        var view=SceneView(true);world.RenderSites(view,camera);Actors(view);foreach(var b in view.Buildings)Fits(b);
        var refinery=view.Buildings.Single(b=>b.Kind==PlayableBuildingKind.Refinery);var original=Pad("100:2");
        var upgraded=SceneView(true,true);world.UpdateRefineryModel(world.Actors[refinery.Id],upgraded.Buildings.Single(b=>b.Kind==PlayableBuildingKind.Refinery),30);world.RenderSites(upgraded,camera);
        world.FaceBuilding(world.Actors[refinery.Id],camera);Fits(upgraded.Buildings.Single(b=>b.Id==refinery.Id));Assert.AreSame(original,Pad("100:2"));
        Assert.AreEqual(EnvironmentArtProfile.Load().apronHeight,world.Actors[refinery.Id].Root.position.y,.0001f);
    }
    [UnityTest] public IEnumerator PausedCameraTurnKeepsApronsSquareAndRebindRecalculatesModelEnvelope()
    {
        var view=SceneView(true);world.RenderSites(view,camera);Actors(view);var before=Pad("100:1").GetComponentInChildren<MeshFilter>().sharedMesh.bounds;
        camera.transform.rotation=Quaternion.Euler(45,155,0);world.RenderSites(view,camera);Actors(view);foreach(var b in view.Buildings)Fits(b);
        var data=profile.CopyData();data.factoryModelScale=profile.FactoryModelScale+.5;world.Rebind(PlayableProfile.Create(data));world.RenderSites(view,camera);yield return null;
        Assert.Greater(Pad("100:1").GetComponentInChildren<MeshFilter>().sharedMesh.bounds.size.x,before.size.x);
    }
    [Test] public void DiscoveredApronsBindFogWithoutInspectingHiddenBuildings()
    {
        var initial=SceneView(true);world.RenderSites(initial,camera);var original=Pad("100:0");var supportBounds=Pad("100:2").GetComponentInChildren<MeshFilter>().sharedMesh.bounds;
        var discovered=initial.Sites.Select(s=>s.Site).ToArray();
        var hidden=new PlayableSnapshot(profile.ProfileId,profile.Revision,1,7,++tick,tick,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,discoveredSites:discovered);
        world.RenderSites(hidden,camera);Assert.AreSame(original,Pad("100:0"));Assert.AreEqual(supportBounds,Pad("100:2").GetComponentInChildren<MeshFilter>().sharedMesh.bounds,"Hidden plots retain observed support dimensions");Assert.AreEqual(9,host.GetComponentsInChildren<Transform>().Count(t=>t.name.StartsWith("Site pad ")));
        foreach(var pad in host.GetComponentsInChildren<Transform>().Where(t=>t.name.StartsWith("Site pad ")))
        {
            var material=pad.GetComponentInChildren<MeshRenderer>().sharedMaterial;Assert.AreEqual("Spacewars/ConstructionApron",material.shader.name);Assert.IsTrue(material.shader.isSupported);Assert.AreSame(world.Fog.Texture,material.GetTexture("_FogMask"));
        }
    }
    [Test] public void PlayerRendersOnlyPublicCentralApronsInUndiscoveredFog()
    {
        world.Dispose();
        profile=PlayableProfile.Create(profile.CopyData(),new AiTestMap());
        world=new PlayableWorld(host.transform,profile);
        world.SetPresentationLayer(8);
        var sites=SceneView(false).Sites.Select(state=>state.Site).ToArray();
        var vision=new PlayableVision(0,profile.ArenaHalfExtent,profile.ArenaHalfExtent,profile.VisionCellSize,profile.FogEdgeFeather);
        vision.Refresh(Array.Empty<VisionSource>(),Array.Empty<KnownBuilding>());
        var view=new PlayableSnapshot(profile.ProfileId,profile.Revision,1,7,++tick,tick,
            RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),
            Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),null,null,
            vision:vision.Snapshot(),publicSites:sites);
        world.Fog.Reset();
        world.Fog.Update(view.Vision,1);
        world.RenderSites(view,camera);

        var target=new RenderTexture(800,640,24);
        var image=new Texture2D(800,640,TextureFormat.RGB24,false);
        var previous=RenderTexture.active;
        try
        {
            camera.targetTexture=target;
            camera.Render();
            RenderTexture.active=target;
            image.ReadPixels(new Rect(0,0,800,640),0,0);
            image.Apply();
            string path=Path.GetFullPath("../.local/public-construction-pads-in-fog/field.png");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path,image.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active=previous;
            camera.targetTexture=null;
            UnityEngine.Object.DestroyImmediate(image);
            UnityEngine.Object.DestroyImmediate(target);
        }

        Assert.IsEmpty(view.DiscoveredSites);
        Assert.IsEmpty(view.Sites);
        Assert.AreEqual(sites.Length,PlayableMapView.Marks(view).Count);
        Assert.AreEqual(sites.Length,host.GetComponentsInChildren<Transform>().Count(t=>t.name.StartsWith("Site pad ")));
        foreach(var site in sites)
        {
            var pad=Pad(site.Id+":0");
            Assert.AreEqual(world.Point(site.Position),pad.position);
            var deck=pad.Find("Technical apron").GetComponent<MeshRenderer>();
            Assert.AreSame(world.Fog.Texture,deck.sharedMaterial.GetTexture("_FogMask"));
            Assert.IsFalse(deck.sharedMaterial.HasProperty("_FogLimit"),"Public pads use the full terrain fog mask");
            Assert.Zero(pad.Find("Capture").GetComponent<MeshFilter>().sharedMesh.vertexCount);
            Assert.IsNull(pad.Find("Mine reserve"));
        }
    }

    [UnityTest] public IEnumerator ChildApronsWaitForObservedReadyCenterAndRememberOnlyObservedReadiness()
    {
        foreach(var kind in new[]{PlayableBuildingKind.Headquarters,PlayableBuildingKind.Outpost})
        {
            world.ClearPads();yield return null;
            var site=new TerritorySite(500,kind,new NavPoint(0,0),new[]{new TerritorySlot(1,new NavPoint(-5,0),0),new TerritorySlot(2,new NavPoint(5,0),0)});
            PlayableSnapshot State(ConstructionPhase? phase,bool hidden=false)
            {
                var buildings=phase.HasValue?new[]{new PlayableBuildingSnapshot(50,PlayableOwner.Player,kind,site.Position,100,phase==ConstructionPhase.Ready?1:.5,0,0,default,site.Id,0,phase:phase.Value)}:Array.Empty<PlayableBuildingSnapshot>();
                return new PlayableSnapshot(profile.ProfileId,profile.Revision,1,7,++tick,tick,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),buildings,Array.Empty<PlayableProjectileSnapshot>(),null,null,
                    sites:hidden?null:new[]{new TerritorySiteSnapshot(site,PlayableOwner.Player,PlayableOwner.Player,1,false,phase.HasValue?50:0,phase==ConstructionPhase.Ready)},discoveredSites:hidden?new[]{site}:null);
            }
            void Count(int expected){Assert.AreEqual(expected,host.GetComponentsInChildren<Transform>().Count(t=>t.name.StartsWith("Site pad ")));Assert.NotNull(Pad("500:0"));}
            world.RenderSites(State(null,true));yield return null;Count(1);
            foreach(ConstructionPhase? phase in new ConstructionPhase?[]{null,ConstructionPhase.Pending,ConstructionPhase.Constructing})
            {world.RenderSites(State(phase));yield return null;Count(1);}
            world.RenderSites(State(ConstructionPhase.Ready));yield return null;Count(5);
            world.RenderSites(State(null,true));yield return null;Count(5);
            world.RenderSites(State(null));yield return null;Count(1);
            world.RenderSites(State(null,true));yield return null;Count(1);
        }
    }
    [UnityTest] public IEnumerator CaptureSweepsWholeInsetPadAndRetainsTransparentFogMaterial()
    {
        var site=new TerritorySite(600,PlayableBuildingKind.Outpost,new NavPoint(0,0),Array.Empty<TerritorySlot>());
        var art=EnvironmentArtProfile.Load();
        camera.transform.position=new Vector3(0,20,0);camera.transform.LookAt(Vector3.zero,Vector3.forward);camera.orthographicSize=5;
        var target=new RenderTexture(800,640,24);target.Create();camera.targetTexture=target;
        try
        {
            float previousFront=float.NegativeInfinity;
            foreach(float progress in new[]{0f,.25f,.5f,.5005f,.75f,1f,0f})
            {
                var view=new PlayableSnapshot(profile.ProfileId,profile.Revision,1,7,++tick,tick,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),null,null,
                    sites:new[]{new TerritorySiteSnapshot(site,null,PlayableOwner.Player,progress,false,0,false)});
                world.RenderSites(view,camera);yield return null;
                var fill=Pad("600:0").Find("Capture");var mesh=fill.GetComponent<MeshFilter>().sharedMesh;
                if(progress==0){Assert.Zero(mesh.vertexCount);continue;}
                var surface=Pad("600:0").Find("Technical apron").GetComponent<MeshFilter>().sharedMesh;
                Assert.Greater(mesh.bounds.size.x,surface.bounds.size.x*.8f,"Capture must span the apron width, not a service-edge strip");
                Assert.Greater(mesh.bounds.max.z,previousFront,"Even sub-band progress must advance continuously");previousFront=mesh.bounds.max.z;
                Assert.Greater(mesh.bounds.size.z,surface.bounds.size.z*progress*.8f);
                var renderer=fill.GetComponent<MeshRenderer>();var material=renderer.sharedMaterial;
                Assert.IsTrue(material.shader.isSupported);Assert.AreSame(world.Fog.Texture,material.GetTexture("_FogMask"));
                Assert.AreEqual(3000,material.renderQueue);Assert.Zero(material.GetInt("_ZWrite"));
                var block=new MaterialPropertyBlock();renderer.GetPropertyBlock(block);Assert.AreEqual(art.captureFillOpacity,block.GetColor("_BaseColor").a,.0001f);
                if(progress==.25f||progress==.5f||progress==.75f||progress==1)Capture(target,"capture-"+Mathf.RoundToInt(progress*100)+".png");
            }
        }
        finally{camera.targetTexture=null;target.Release();UnityEngine.Object.DestroyImmediate(target);}
    }
    [UnityTest] public IEnumerator CaptureReadabilityAndCenterConstructionLifecycle()
    {
        var target=new RenderTexture(1600,1000,24);target.Create();camera.targetTexture=target;
        try
        {
            var view=SceneView(true);world.RenderSites(view,camera);Actors(view);
            foreach(var actor in world.Actors.Values){actor.Selection.SetActive(true);PlayableWorld.UpdateHealth(actor,camera,.65f,true);}
            yield return null;Capture(target,"readability-buildings.png");
            camera.orthographicSize=5;camera.transform.position=new Vector3(7,11,-11);camera.transform.LookAt(new Vector3(0,0,7));world.RenderSites(view,camera);
            foreach(var actor in world.Actors.Values){world.FaceBuilding(actor,camera);PlayableWorld.UpdateHealth(actor,camera,.65f,true);}
            yield return null;Capture(target,"outpost-close.png");
        }
        finally{camera.targetTexture=null;target.Release();UnityEngine.Object.DestroyImmediate(target);}
    }
    [Test] public void ApronProfileControlsHaveMetadataAndRejectInvalidRanges()
    {
        var art=EnvironmentArtProfile.Load();var fields=art.Parameters().Where(f=>f.Path.Contains(".apron")||f.Path.EndsWith(".outpostApronMargin")).ToArray();Assert.AreEqual(5,fields.Length);
        foreach(var f in fields){float original=f.Read();Assert.IsNotEmpty(f.Description);Assert.IsNotEmpty(f.Unit);Assert.Greater(f.Step,0);foreach(float bad in new[]{float.NaN,float.PositiveInfinity,f.Minimum-f.Step,f.Maximum+f.Step}){f.Write(bad);Assert.Throws<ArgumentException>(()=>art.Validate());}f.Write(original);}art.Validate();
    }
    [UnityTest] public IEnumerator CaptureEmptyOccupiedAndFoundryApronsWithRealModelsAndUnits()
    {
        float volume=AudioListener.volume;AudioListener.volume=0;var oldAmbient=RenderSettings.ambientLight;RenderSettings.ambientLight=new Color(.6f,.64f,.67f);
        var target=new RenderTexture(1600,1000,24);target.Create();camera.targetTexture=target;
        try
        {
            var empty=SceneView(false);world.RenderSites(empty,camera);Actors(empty);
            for(int i=0;i<3;i++){var a=world.Tank(900+i,true,i==1?PlayableEntityKind.Explorer:i==2?PlayableEntityKind.Shkval:PlayableEntityKind.Tank);a.Root.position=new Vector3(-8+i*8,0,-7);a.Health.parent.gameObject.SetActive(false);}
            yield return null;yield return null;Capture(target,"empty-ordinary.png");
            var occupied=SceneView(true);world.RenderSites(occupied,camera);Actors(occupied);yield return null;Capture(target,"occupied-all-kinds.png");
            foreach(var b in occupied.Buildings)Fits(b);
            world.Dispose();yield return null;
            profile=FoundryGreybox.LoadProfile();world=new PlayableWorld(host.transform,profile);world.SetPresentationLayer(8);world.Fog.ShowPublic();
            var home=TerritoryRules.Sites(profile).First(s=>s.Kind==PlayableBuildingKind.Headquarters);var hs=new TerritorySiteSnapshot(home,PlayableOwner.Player,PlayableOwner.Player,1,false,1,true);
            var buildings=new[]{Building(1,home.Kind,home.Position,home.Id,0),Building(2,PlayableBuildingKind.Factory,home.Slots[0].Position,home.Id,home.Slots[0].Id),Building(3,PlayableBuildingKind.Refinery,home.Slots[1].Position,home.Id,home.Slots[1].Id),Building(4,PlayableBuildingKind.ScientificCenter,home.Slots[2].Position,home.Id,home.Slots[2].Id)};
            var view=new PlayableSnapshot(profile.ProfileId,profile.Revision,1,7,++tick,tick,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,1000,null,Array.Empty<PlayableEntitySnapshot>(),buildings,Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,new[]{hs});
            var center=world.Point(home.Position);camera.orthographicSize=13;camera.transform.position=center+new Vector3(12,24,-24);camera.transform.LookAt(center);world.RenderSites(view,camera);Actors(view);
            for(int i=0;i<3;i++){var a=world.Tank(900+i,true);a.Root.position=world.Point(new NavPoint(home.Position.X-3+i*3,home.Position.Z-9));a.Health.parent.gameObject.SetActive(false);}
            yield return null;yield return null;Capture(target,"foundry-home.png");
            camera.orthographicSize=8;yield return null;Capture(target,"foundry-close.png");
        }
        finally{camera.targetTexture=null;target.Release();UnityEngine.Object.DestroyImmediate(target);RenderSettings.ambientLight=oldAmbient;AudioListener.volume=volume;}
    }
    private void Capture(RenderTexture target,string filename)
    {
        string dir=Path.GetFullPath("../.local/persistent-construction-aprons/evidence");Directory.CreateDirectory(dir);camera.Render();var previous=RenderTexture.active;var texture=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        try{RenderTexture.active=target;texture.ReadPixels(new Rect(0,0,target.width,target.height),0,0);texture.Apply();File.WriteAllBytes(Path.Combine(dir,filename),texture.EncodeToPNG());}
        finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(texture);}
    }
}
