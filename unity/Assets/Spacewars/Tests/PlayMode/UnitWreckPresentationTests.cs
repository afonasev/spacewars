using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
namespace Spacewars.Tests.PlayMode
{
    public sealed class UnitWreckPresentationTests
    {
        GameObject host;PlayableWorld world;bool wrecksEnabled;
        static PlayableWreckSnapshot Wreck(long destroyed=-1)=>new PlayableWreckSnapshot(41,PlayableOwner.Player,PlayableEntityKind.Tank,default,.75,.72,0,.1,1,0,0,5,905,965,destroyed);
        static PlayableSnapshot Frame(long tick,PlayableWreckSnapshot[] wrecks=null,TeamVisionSnapshot vision=null,long generation=1,bool paused=false,PlayableSoundEvent[] sounds=null)
            =>new PlayableSnapshot(PlayableProfile.RequiredProfileId,1,generation,7,1,tick,RuntimeStatus.Running,paused,PlayableMatchOutcome.Playing,0,null,Array.Empty<PlayableEntitySnapshot>(),Array.Empty<PlayableBuildingSnapshot>(),Array.Empty<PlayableProjectileSnapshot>(),new PlayableRuntimeMetrics(0,0,0,0,0),null,vision:vision,sounds:sounds,wrecks:wrecks);
        GameObject Model()=>host.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Unit wreck 41").gameObject;
        [Test]
        public void NereidaWrecksFollowTheirOwnBridgeIceAndRampSurfaces()
        {
            var map = UseNereida(out _);
            var crossing = map.Point(0, 0, 42);
            Assert.IsNull(map.SupportAt(crossing), "The bridge and ice must overlap in X/Z.");
            var ramp = map.Ramps.Single(piece => piece.Id == "ice-access/0");
            var positions = new[] { ("bridge/0", crossing), ("ice", crossing), (ramp.SurfaceId, map.Point(0, 23, 96)) };
            var wrecks = positions.Select((entry, index) => {
                var (surface, point) = entry;
                int layer = map.Provider.Surfaces.ToList().FindIndex(row => row.Id == surface);
                Assert.That(layer, Is.GreaterThanOrEqualTo(0), surface);
                return new PlayableWreckSnapshot(41 + index, PlayableOwner.Player, PlayableEntityKind.Tank,
                    point, 0, .72, 0, .1, 1, 0, 0, 5, 905, 965, physicalLayer: layer);
            }).ToArray();

            world.RenderUnitWrecks(Frame(5, wrecks));
            Assert.AreEqual(3, world.UnitWreckCount);
            for (int i = 0; i < wrecks.Length; i++)
            {
                var (surface, point) = positions[i];
                var support = map.Supports.First(piece => piece.SurfaceId == surface && piece.Contains(point));
                var model = host.GetComponentsInChildren<Transform>().Single(node => node.name == "Unit wreck " + wrecks[i].Id);
                Assert.That(model.position.y, Is.EqualTo(support.HeightAt(point) - .1).Within(.0001), surface);
                var expectedUp = new Vector3(-(float)support.Gradient.X, 1, -(float)support.Gradient.Z).normalized;
                Assert.That(Vector3.Distance(model.up, expectedUp), Is.LessThan(.0001f), surface);
            }
        }

        [Test]
        public void NereidaAirDebrisRendersOverOpenWater()
        {
            var map = UseNereida(out var profile);
            var water = new NavPoint(0, 0);
            Assert.IsNull(map.SupportAt(water));
            var wreck = new PlayableWreckSnapshot(41, PlayableOwner.Player, PlayableEntityKind.Hawk,
                water, 0, .72, 10, 0, 1, 0, -1, 0, 60, 60);

            // Until the ignition effect swaps out the intact hull, the fragments are hidden.
            long swapTick = Math.Max(1L, (long)Math.Ceiling(profile.ImpactEffectSec * 30));
            world.RenderUnitWrecks(Frame(swapTick, new[] { wreck }));
            var debris = host.GetComponentsInChildren<Transform>().Single(node => node.name == "Air destruction 41");
            Assert.That(debris.Cast<Transform>().Any(fragment => fragment.gameObject.activeSelf));
        }

        NereidaMap UseNereida(out PlayableProfile profile)
        {
            var map = new NereidaMap(NereidaPreview.LoadProfile());
            var release = new NativeBalanceStore(PlayableProfile.Default, authoring: false, startOnRelease: true).ReleasedProfile;
            world.Dispose();
            profile = PlayableProfile.Create(release.CopyData(), map);
            world = new PlayableWorld(host.transform, profile, staged: true);
            TestContext.WriteLine($"Nereida r{map.Revision}, {release.ProfileId}@{release.Revision}");
            return map;
        }

        [SetUp]public void Setup(){wrecksEnabled=NativeGraphicsSettings.UnitWrecksEnabled;NativeGraphicsSettings.UnitWrecksEnabled=true;host=new GameObject("Wreck lifetime test");host.layer=11;world=new PlayableWorld(host.transform,PlayableProfile.Default);world.SetPresentationLayer(11);}
        [TearDown]public void Cleanup(){NativeGraphicsSettings.UnitWrecksEnabled=wrecksEnabled;if(host.GetComponent<PlayableBootstrap>())UnityEngine.Object.DestroyImmediate(host);else{world.Dispose();UnityEngine.Object.DestroyImmediate(host);}}
        [Serializable]class SourceManifest{public SourceModel[] models,hawkModels,upgradedModels;}
        [Serializable]class SourceModel{public string kind;public int variant;public SourceLod lod0;}
        [Serializable]class SourceLod{public string file,sha256;public SourceBounds bounds;}
        [Serializable]class SourceBounds{public float width,height,depth;}
        [Test]public void AllNineApprovedMeshesAndTexturesImportWithoutCollisionOrGlow()
        {
            string folder=Path.Combine(Application.dataPath,"Spacewars/Content/Wrecks");var manifest=JsonUtility.FromJson<SourceManifest>(File.ReadAllText(Path.Combine(folder,"source-manifest.json")));Assert.AreEqual(9,manifest.models.Length);
            foreach(var row in manifest.models)
            {
                using(var sha=SHA256.Create())Assert.AreEqual(row.lod0.sha256,BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(Path.Combine(folder,row.lod0.file)))).Replace("-","").ToLowerInvariant());
                var prefab=Resources.Load<GameObject>("Wrecks/"+row.kind+"-"+row.variant);Assert.NotNull(prefab);Assert.Zero(prefab.GetComponentsInChildren<Collider>(true).Length);Assert.Zero(prefab.GetComponentsInChildren<Rigidbody>(true).Length);
                var instance=UnityEngine.Object.Instantiate(prefab);try
                {
                    var renderers=instance.GetComponentsInChildren<MeshRenderer>();Assert.AreEqual(3,renderers.Length);var bounds=renderers[0].bounds;foreach(var r in renderers)bounds.Encapsulate(r.bounds);
                    Assert.That(bounds.size.x,Is.EqualTo(row.lod0.bounds.width).Within(.015f));Assert.That(bounds.size.y,Is.EqualTo(row.lod0.bounds.height).Within(.015f));Assert.That(bounds.size.z,Is.EqualTo(row.lod0.bounds.depth).Within(.015f));
                    foreach(var r in renderers)foreach(var m in r.sharedMaterials){Assert.AreEqual("Universal Render Pipeline/Lit",m.shader.name);Assert.NotNull(m.GetTexture("_BaseMap"));Assert.IsFalse(m.IsKeywordEnabled("_EMISSION"));Assert.Zero(m.GetColor("_EmissionColor").maxColorComponent);}
                }finally{UnityEngine.Object.DestroyImmediate(instance);}
            }
        }
        [Test]public void CurrentHawkAndUpgradeSourcesArePinnedAndImportWithoutCollisionOrGlow()
        {
            string folder=Path.Combine(Application.dataPath,"Spacewars/Content/Wrecks");var manifest=JsonUtility.FromJson<SourceManifest>(File.ReadAllText(Path.Combine(folder,"source-manifest.json")));
            Assert.AreEqual(4,manifest.hawkModels.Length);Assert.AreEqual(13,manifest.upgradedModels.Length);
            foreach(var row in manifest.hawkModels.Concat(manifest.upgradedModels))
            {
                using(var sha=SHA256.Create())Assert.AreEqual(row.lod0.sha256,BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(Path.Combine(folder,row.lod0.file)))).Replace("-","").ToLowerInvariant());
                var prefab=Resources.Load<GameObject>("Wrecks/"+Path.GetFileNameWithoutExtension(row.lod0.file));Assert.NotNull(prefab);Assert.Zero(prefab.GetComponentsInChildren<Collider>(true).Length);Assert.Zero(prefab.GetComponentsInChildren<Rigidbody>(true).Length);
                var rs=prefab.GetComponentsInChildren<MeshRenderer>();Assert.AreEqual(3,rs.Length);var bounds=rs[0].bounds;foreach(var r in rs)bounds.Encapsulate(r.bounds);
                Assert.That(bounds.size.x,Is.EqualTo(row.lod0.bounds.width).Within(.015f));Assert.That(bounds.size.y,Is.EqualTo(row.lod0.bounds.height).Within(.015f));Assert.That(bounds.size.z,Is.EqualTo(row.lod0.bounds.depth).Within(.015f));
                foreach(var r in rs)foreach(var m in r.sharedMaterials){Assert.AreEqual("Universal Render Pipeline/Lit",m.shader.name);Assert.NotNull(m.GetTexture("_BaseMap"));Assert.IsFalse(m.IsKeywordEnabled("_EMISSION"));Assert.Zero(m.GetColor("_EmissionColor").maxColorComponent);}
            }
        }
        [UnityTest]public IEnumerator CapturedTankUpgradeSelectsItsOwnMeshesAfterFogAndGenerationReset()=>CheckCapturedUpgrade(PlayableEntityKind.Tank);
        [UnityTest]public IEnumerator CapturedExplorerUpgradeSelectsItsOwnMeshesAfterFogAndGenerationReset()=>CheckCapturedUpgrade(PlayableEntityKind.Explorer);
        [UnityTest]public IEnumerator CapturedShkvalUpgradeSelectsItsOwnMeshesAfterFogAndGenerationReset()=>CheckCapturedUpgrade(PlayableEntityKind.Shkval);
        [UnityTest]public IEnumerator CapturedHawkUpgradeSelectsItsOwnMeshesAfterFogAndGenerationReset()=>CheckCapturedUpgrade(PlayableEntityKind.Hawk);
        IEnumerator CheckCapturedUpgrade(PlayableEntityKind kind)
        {
            string key=kind==PlayableEntityKind.Explorer?"explorer":kind.ToString().ToLowerInvariant();
            for(int variant=1;variant<=(kind==PlayableEntityKind.Hawk?4:3);variant++)
            {
                world.Clear();yield return null;var state=new PlayableWreckSnapshot(41,PlayableOwner.Player,kind,default,.75,.72,0,.1,variant,0,0,5,905,965,upgraded:true);var rows=new[]{state};
                world.RenderUnitWrecks(Frame(10,rows,generation:variant));var expected=Resources.Load<GameObject>("Wrecks/"+key+"-upgraded-"+variant).GetComponentsInChildren<MeshFilter>().Select(m=>m.sharedMesh).ToArray();
                CollectionAssert.AreEqual(expected,Model().GetComponentsInChildren<MeshFilter>().Select(m=>m.sharedMesh).ToArray());
                world.RenderUnitWrecks(Frame(11));Assert.Zero(world.UnitWreckCount);yield return null;world.RenderUnitWrecks(Frame(12,rows));
                CollectionAssert.AreEqual(expected,Model().GetComponentsInChildren<MeshFilter>().Select(m=>m.sharedMesh).ToArray());
                world.RenderUnitWrecks(Frame(12,rows,generation:variant+100));yield return null;CollectionAssert.AreEqual(expected,Model().GetComponentsInChildren<MeshFilter>().Select(m=>m.sharedMesh).ToArray());
            }
        }
        [Test] public void WreckLodUsesScreenPercentAndReturnsToExactOriginalWithoutChangingLifecycle()
        {
            var previous=ModelDetailProfile.Current.Copy();var cameraObject=new GameObject("Wreck LOD camera");
            try{
                ModelDetailProfile.UseSession(ModelDetailProfile.Load());world.RenderUnitWrecks(Frame(10,new[]{Wreck()}));
                var model=Model();var lod=model.GetComponent<ModelDetailLod>();Assert.NotNull(lod);
                var original=lod.OriginalMeshes.ToArray();var materials=lod.Renderers.Select(r=>r.sharedMaterials).ToArray();var bounds=lod.Renderers.Select(r=>r.localBounds).ToArray();var pose=model.transform.localToWorldMatrix;
                var camera=cameraObject.AddComponent<Camera>();camera.orthographic=true;var center=lod.transform.TransformPoint(lod.ReferenceBounds.center);camera.transform.position=center+new Vector3(0,80,-60);camera.transform.LookAt(center);
                foreach(var row in new[]{(ratio:.2f,level:0),(ratio:.08f,level:1),(ratio:.03f,level:2),(ratio:.08f,level:1),(ratio:.2f,level:0)}){
                    camera.orthographicSize=1;float actualSize=lod.ProjectedScreenRatio(camera)*2;camera.orthographicSize=actualSize/(row.ratio*2);world.SelectEnvironmentDetail(camera);
                    Assert.AreEqual(row.level,lod.Level);Assert.AreEqual(pose,model.transform.localToWorldMatrix);Assert.AreEqual(1,world.UnitWreckCount);
                    for(int i=0;i<lod.Renderers.Length;i++){CollectionAssert.AreEqual(materials[i],lod.Renderers[i].sharedMaterials);Assert.AreEqual(bounds[i],lod.Renderers[i].localBounds);}
                }
                CollectionAssert.AreEqual(original,model.GetComponentsInChildren<MeshFilter>(true).Select(f=>f.sharedMesh));
                world.RenderUnitWrecks(Frame(965));Assert.Zero(world.UnitWreckCount);
            }finally{ModelDetailProfile.UseSession(previous);UnityEngine.Object.DestroyImmediate(cameraObject);}
        }
        [Test]public void AuthorityLifetimeSmokeSinkingAndPauseFollowGameTicks()
        {
            var rows=new[]{Wreck()};world.RenderUnitWrecks(Frame(0,rows));Assert.AreEqual(1,world.UnitWreckCount);Assert.False(Model().activeSelf);
            world.RenderUnitWrecks(Frame(5,rows));Assert.True(Model().activeSelf);Assert.True(host.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Wreck residual smoke").gameObject.activeSelf);
            var pose=Model().transform.localToWorldMatrix;for(int i=0;i<12;i++)world.RenderUnitWrecks(Frame(5,rows,paused:true));Assert.AreEqual(pose,Model().transform.localToWorldMatrix);
            Assert.True(Model().GetComponentsInChildren<Transform>(true).All(t=>t.gameObject.layer==11));Assert.Zero(Model().GetComponentsInChildren<Collider>(true).Length);
            world.RenderUnitWrecks(Frame(60,rows));Assert.False(host.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Wreck residual smoke").gameObject.activeSelf);
            world.RenderUnitWrecks(Frame(935,rows));Assert.Less(Model().transform.position.y,-.1f);world.RenderUnitWrecks(Frame(965));Assert.Zero(world.UnitWreckCount);
        }
        [Test]public void HitRemovesModelWithProjectileFlashAndSmallSmoke()
        {
            world.RenderUnitWrecks(Frame(5,new[]{Wreck()}));world.RenderUnitWrecks(Frame(10,new[]{Wreck(10)}));Assert.False(Model().activeSelf);Assert.Zero(world.UnitWreckCount);
            Assert.True(host.GetComponentsInChildren<Transform>(true).Any(t=>t.name=="Wreck residual smoke"&&t.gameObject.activeSelf));
            world.RenderUnitWrecks(Frame(29));Assert.Zero(world.UnitWreckCount);
        }
        [Test]public void SoundJournalCannotCreateWreckAndVisibleAuthorityRestoresAfterFog()
        {
            world.RenderUnitWrecks(Frame(0,sounds:new[]{new PlayableSoundEvent(1,0,PlayableSoundKind.Destroyed,default,PlayableEntityKind.Tank,unitId:41)}));Assert.Zero(world.UnitWreckCount);
            var rows=new[]{Wreck()};world.RenderUnitWrecks(Frame(30,rows));Assert.True(Model().activeSelf);world.RenderUnitWrecks(Frame(30));Assert.Zero(world.UnitWreckCount);
            world.RenderUnitWrecks(Frame(50,rows));Assert.AreEqual(1,world.UnitWreckCount);world.RenderUnitWrecks(Frame(0,generation:2));Assert.Zero(world.UnitWreckCount);
        }
        [UnityTest]public IEnumerator WreckFinishAppliesAtCreationAndRefreshesExistingModelsWithoutChangingSharedAssets()
        {
            world.RenderUnitWrecks(Frame(5,new[]{Wreck()}));var renderer=Model().GetComponentInChildren<MeshRenderer>();var source=renderer.sharedMaterial;var color=source.GetColor("_BaseColor");var metallic=source.GetFloat("_Metallic");
            var block=new MaterialPropertyBlock();renderer.GetPropertyBlock(block,0);Assert.AreEqual(world.MaterialFinish.wreckMetallic,block.GetFloat("_Metallic"));Assert.Greater(block.GetColor("_BaseColor").b,block.GetColor("_BaseColor").r);
            var finish=ActorMaterialProfile.Load();finish.wreckMetallic=.2f;finish.wreckSmoothness=.3f;
            var light=IndustrialLightingProfile.Load();light.sunSaturation=0;world.ApplyGraphics(finish,light);renderer.GetPropertyBlock(block,0);
            Assert.AreEqual(.2f,block.GetFloat("_Metallic"));Assert.AreEqual(.3f,block.GetFloat("_Smoothness"));Assert.AreEqual(Color.white,block.GetColor("_BaseColor"),"White light must not acquire a compensating blue tint.");
            world.Clear();yield return null;world.RenderUnitWrecks(Frame(5,new[]{Wreck()},generation:2));renderer=Model().GetComponentInChildren<MeshRenderer>();renderer.GetPropertyBlock(block,0);Assert.AreEqual(Color.white,block.GetColor("_BaseColor"),"Generation reset must retain the active neutral lighting finish.");
            Assert.AreEqual(color,source.GetColor("_BaseColor"));Assert.AreEqual(metallic,source.GetFloat("_Metallic"));
            var controls=NativeGraphicsSettings.Parameters.Where(p=>p.Path.StartsWith("visual.actorFinish.wreck")).ToArray();Assert.AreEqual(3,controls.Length);Assert.True(controls.All(p=>NativeGraphicsSettings.Group(p)=="Остовы · обгоревший металл"));
        }
        [UnityTest]public IEnumerator VisualPreferenceSkipsBothViewsAndRestoresCurrentPausedSnapshot()
        {
            var secondHost=new GameObject("Second local wreck view");var second=new PlayableWorld(secondHost.transform,PlayableProfile.Default);
            try{
                var snapshot=Frame(5,new[]{Wreck()},paused:true);
                foreach(var view in new[]{world,second}){view.RenderUnitWrecks(snapshot);Assert.AreEqual(1,view.UnitWreckCount);}
                var oldModels=host.GetComponentsInChildren<Transform>(true).Concat(secondHost.GetComponentsInChildren<Transform>(true)).Where(n=>n.name=="Unit wreck 41").Select(n=>n.gameObject).ToArray();
                NativeGraphicsSettings.UnitWrecksEnabled=false;
                foreach(var view in new[]{world,second}){view.RenderUnitWrecks(snapshot);Assert.Zero(view.UnitWreckCount);}
                Assert.True(oldModels.All(m=>!m.activeSelf),"Old renderers hidden immediately before deferred destruction");
                yield return null;
                foreach(var view in new[]{world,second})view.RenderUnitWrecks(snapshot);
                Assert.False(host.GetComponentsInChildren<Transform>(true).Any(n=>n.name=="Unit wreck 41"));
                Assert.False(secondHost.GetComponentsInChildren<Transform>(true).Any(n=>n.name=="Unit wreck 41"));
                NativeGraphicsSettings.UnitWrecksEnabled=true;
                foreach(var view in new[]{world,second}){view.RenderUnitWrecks(snapshot);Assert.AreEqual(1,view.UnitWreckCount);}
                Assert.True(Model().activeSelf,"Same paused tick is rebuilt");
                NativeGraphicsSettings.UnitWrecksEnabled=false;
                foreach(var view in new[]{world,second})view.RenderUnitWrecks(Frame(50,generation:2));
                NativeGraphicsSettings.UnitWrecksEnabled=true;
                foreach(var view in new[]{world,second}){view.RenderUnitWrecks(Frame(50,generation:2));Assert.Zero(view.UnitWreckCount);}
                yield return null;
                Assert.False(host.GetComponentsInChildren<Transform>(true).Any(n=>n.name=="Unit wreck 41"),"Expired or fog-omitted wreck cannot resurrect after reset");
            }finally{second.Dispose();UnityEngine.Object.DestroyImmediate(secondHost);}
        }
        [TestCase(PlayableEntityKind.Tank, true)]
        [TestCase(PlayableEntityKind.Hawk, true)]
        [TestCase(PlayableEntityKind.Skat, false)]
        [TestCase(PlayableEntityKind.Leviathan, false)]
        public void BurstTransfersTheActualHullAndOutlivesTheSwap(PlayableEntityKind kind, bool lands)
        {
            bool air = PlayableUnitRules.Aircraft(kind);
            var live = world.Tank(41, true, kind);
            live.Root.position = new Vector3(0, air ? 3 : 0, 0);
            live.Hull.localRotation = Quaternion.Euler(0, 42, 0);
            var hull = live.Hull;
            var pose = hull.localToWorldMatrix;
            long land = lands ? (air ? 30 : 0) : -1;
            var wreck = new PlayableWreckSnapshot(41, PlayableOwner.Player, kind, default, .75, .72,
                live.Root.position.y, .1, 1, 0, land, air ? Math.Max(0,land) : 5, 905, 965);
            var rows = new[]{wreck};
            world.RenderUnitWrecks(Frame(0,rows));
            world.Remove(41);
            Assert.AreEqual(pose, hull.localToWorldMatrix);
            Assert.True(hull.gameObject.activeInHierarchy);
            Assert.IsEmpty(world.Actors);
            var flame = host.GetComponentsInChildren<MeshRenderer>().Single(r => r.name == "Vehicle death burst 41");
            var shader = flame.sharedMaterial.shader;
            Assert.True(shader.isSupported);
            Assert.AreEqual("Spacewars/VehicleDeathBurst", shader.name);
            var pieces = host.GetComponentsInChildren<Transform>(true).Single(t =>
                t.name == (lands ? "Unit wreck 41" : "Air destruction 41"));
            Assert.False(pieces.gameObject.activeSelf);
            world.RenderUnitWrecks(Frame(5,rows));
            Assert.False(hull && hull.gameObject.activeSelf);
            Assert.True(pieces.gameObject.activeSelf);
            Assert.True(flame.gameObject.activeSelf);
            var block = new MaterialPropertyBlock();
            flame.GetPropertyBlock(block);
            float phase = block.GetFloat("_Phase");
            world.RenderUnitWrecks(Frame(5,rows,paused:true));
            flame.GetPropertyBlock(block);
            Assert.AreEqual(phase, block.GetFloat("_Phase"));
            world.RenderUnitWrecks(Frame(24,rows));
            Assert.False(flame && flame.gameObject.activeSelf);
        }

        [Test] public void LateFirstSnapshotStillIgnitesLastSeenHullBeforeSwap()
        {
            var hull = world.Tank(41,true).Hull;
            var rows = new[]{Wreck()};
            world.RenderUnitWrecks(Frame(6,rows));
            world.Remove(41);
            Assert.True(hull.gameObject.activeSelf);
            Assert.False(Model().activeSelf);
            world.RenderUnitWrecks(Frame(7,rows));
            Assert.False(hull && hull.gameObject.activeSelf);
            Assert.True(Model().activeSelf);
        }

        [Test] public void DisabledObstaclesStillShowTheVisibleKillWithoutMakingAWreck()
        {
            NativeGraphicsSettings.UnitWrecksEnabled=false;
            var hull = world.Tank(41,true).Hull;
            var events = new[]{new PlayableSoundEvent(1,0,PlayableSoundKind.Destroyed,default,PlayableEntityKind.Tank,unitId:41)};
            world.RenderUnitWrecks(Frame(0,sounds:events));
            world.Remove(41);
            Assert.True(hull.gameObject.activeSelf);
            world.RenderUnitWrecks(Frame(8,sounds:events));
            Assert.False(hull && hull.gameObject.activeSelf);
            Assert.Zero(world.UnitWreckCount);
            Assert.True(host.GetComponentsInChildren<MeshRenderer>().Any(r=>r.name=="Vehicle death burst 41"));
        }

        [Test] public void NearbyDeathsLeaveOneFlameAndDistantDeathsKeepTheirIntensity()
        {
            var rows = Enumerable.Range(1,12).Select(i=>new PlayableWreckSnapshot(i,PlayableOwner.Player,
                PlayableEntityKind.Cerberus,new NavPoint(i==12?40:i*.1,0),0,1,0,.1,1,0,0,5,905,965)).ToArray();
            world.RenderUnitWrecks(Frame(2,rows));
            var block = new MaterialPropertyBlock();
            float Strength(int id)
            {
                var renderer = host.GetComponentsInChildren<MeshRenderer>().Single(r=>r.name=="Vehicle death burst "+id);
                renderer.GetPropertyBlock(block);
                return block.GetFloat("_Strength");
            }
            Assert.AreEqual(1, rows.Take(11).Count(w=>Strength(w.Id)>0));
            float distant = Strength(12);
            world.RenderUnitWrecks(Frame(2,new[]{rows.Last()},generation:2));
            Assert.AreEqual(distant, Strength(12));
        }

        [UnityTest] public IEnumerator ReleasedProfileShowsThreeBurstTiersAcrossWreckReveal()
        {
            string folder = Environment.GetEnvironmentVariable("SPACEWARS_DEATH_BURST_FRAMES");
            var store = new NativeBalanceStore(PlayableProfile.Default, Path.Combine(Application.temporaryCachePath,
                Guid.NewGuid().ToString("N") + ".json"), authoring:false, startOnRelease:true);
            var profile = store.Active;
            world.Rebind(profile);
            world.Fog.ShowPublic();
            int reveal = (int)Math.Ceiling(profile.ImpactEffectSec * 30);
            int[] ids = {41,42,44};
            var kinds = new[]{PlayableEntityKind.Explorer,PlayableEntityKind.Tank,PlayableEntityKind.Cerberus};
            var rows = new PlayableWreckSnapshot[3];
            for (int i=0;i<ids.Length;i++)
            {
                var point = new NavPoint((i-1)*5,0);
                var actor = world.Tank(ids[i], true, kinds[i]);
                actor.Root.position = world.Point(point);
                actor.Hull.localRotation = Quaternion.Euler(0,55,0);
                actor.Selection.SetActive(false);
                actor.Health.parent.gameObject.SetActive(false);
                rows[i] = new PlayableWreckSnapshot(ids[i],PlayableOwner.Player,kinds[i],point,
                    35*Math.PI/180,PlayableUnitRules.Radius(profile,kinds[i]),actor.Root.position.y,.1,1,0,0,reveal,900,960);
            }
            var camera = new GameObject("Burst review camera").AddComponent<Camera>();
            camera.transform.SetParent(host.transform,false);
            camera.orthographic = true;
            camera.orthographicSize = 2.8f;
            camera.transform.position = new Vector3(0,9,-7);
            camera.transform.LookAt(Vector3.zero);
            camera.cullingMask = 1<<11;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.16f,.19f,.20f);
            var sun = new GameObject("Burst review light").AddComponent<Light>();
            sun.transform.SetParent(host.transform,false);
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(50,-28,0);
            sun.intensity = 1.8f;
            var target = RenderTexture.GetTemporary(1200,420,24);
            camera.targetTexture = target;
            try
            {
                yield return null;
                Capture("before");
                for(int tick=0;tick<=reveal+world.WreckProfile.burstTailTicks;tick++)
                {
                    world.RenderUnitWrecks(Frame(tick,rows));
                    if(tick==0) foreach(int id in ids) world.Remove(id);
                    yield return null;
                    Capture("tick-"+tick.ToString("D2"));
                    if(tick!=reveal) continue;
                    var block = new MaterialPropertyBlock();
                    for(int i=0;i<ids.Length;i++)
                    {
                        var effect = host.GetComponentsInChildren<MeshRenderer>().Single(r=>r.name=="Vehicle death burst "+ids[i]);
                        effect.GetPropertyBlock(block);
                        Assert.AreEqual(i,block.GetFloat("_Strength"));
                        Assert.True(host.GetComponentsInChildren<Transform>().Any(t=>t.name=="Unit wreck "+ids[i]));
                    }
                }
                if(folder!=null) File.WriteAllText(Path.Combine(folder,"profile.txt"),store.ActiveIdentity+"; reveal tick "+reveal);
            }
            finally { camera.targetTexture=null; RenderTexture.ReleaseTemporary(target); }
            void Capture(string name)
            {
                if(folder==null) return;
                camera.Render();
                var old = RenderTexture.active;
                var pixels = new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
                try
                {
                    RenderTexture.active=target;
                    pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                    pixels.Apply();
                    File.WriteAllBytes(Path.Combine(folder,name+".png"),pixels.EncodeToPNG());
                }
                finally {RenderTexture.active=old; UnityEngine.Object.DestroyImmediate(pixels);}
            }
        }

        [TestCase(PlayableEntityKind.Hawk,0)]
        [TestCase(PlayableEntityKind.Skat,0)]
        [TestCase(PlayableEntityKind.Skat,4)]
        public void AircraftFallBanksAndSettlesAtItsPointOfContact(PlayableEntityKind kind,int travel)
        {
            var wreck = new PlayableWreckSnapshot(41,PlayableOwner.Player,kind,new NavPoint(travel,0),0,1,5,0,1,10,34,34,934,994,deathPosition:new NavPoint(0,0));
            var rows = new[]{wreck};
            world.RenderUnitWrecks(Frame(10,rows));
            var model = Model().transform;
            var start = model.position;
            var level = model.rotation;
            float lastHeight = start.y;
            var path = new Vector3[25];
            for (int step=0; step<=24; step++)
            {
                world.RenderUnitWrecks(Frame(10+step,rows));
                path[step] = model.position;
                Assert.LessOrEqual(model.position.y,lastHeight);
                lastHeight=model.position.y;
                if (step==12)
                {
                    Assert.Greater(Vector3.Angle(model.up,Vector3.up),kind==PlayableEntityKind.Skat && travel>0 ? 10 : 20);
                    if(kind==PlayableEntityKind.Hawk)
                        Assert.Greater(Vector3.ProjectOnPlane(model.position-start,Vector3.up).magnitude,.5f);
                    var pose=model.localToWorldMatrix;
                    world.RenderUnitWrecks(Frame(22,rows,paused:true));
                    Assert.AreEqual(pose,model.localToWorldMatrix);
                    var resumedHost=new GameObject("Restored aircraft wreck");
                    var resumed=new PlayableWorld(resumedHost.transform,PlayableProfile.Default);
                    try {
                        resumed.RenderUnitWrecks(Frame(22,rows,generation:2));
                        var restored=resumedHost.GetComponentsInChildren<Transform>().Single(x=>x.name=="Unit wreck 41");
                        Assert.AreEqual(pose,restored.localToWorldMatrix);
                    } finally { resumed.Dispose(); UnityEngine.Object.DestroyImmediate(resumedHost); }
                }
            }
            Assert.That(path[24].x,Is.EqualTo(start.x+travel).Within(.0001f));
            Assert.That(path[24].z,Is.EqualTo(start.z).Within(.0001f));
            if (kind==PlayableEntityKind.Hawk)
            {
                Assert.Less((path[6].z-start.z)*(path[18].z-start.z),0);
            }
            else
            {
                for(int step=0;step<=24;step++){
                    Assert.That(path[step].x,Is.EqualTo(start.x+travel*step/24f).Within(.0001f));
                    Assert.That(path[step].z,Is.EqualTo(start.z).Within(.0001f));
                }
                Assert.Greater(Vector3.Angle(model.up,Vector3.up),travel==0 ? 65 : 25);
                Assert.Greater(path[24].y,world.Point(wreck.Position).y);
                world.RenderUnitWrecks(Frame(34+world.WreckProfile.skatSettleTicks,rows));
                Assert.AreEqual(path[24].x,model.position.x);
            }
            Assert.That(model.position.y,Is.EqualTo(world.Point(wreck.Position).y).Within(.0001f));
            Assert.Less(Quaternion.Angle(level,model.rotation),.01f);
        }
        [Test]public void ProfileKeepsLifetimeControlsRangeValidated()
        {
            var p=UnitWreckProfile.Load();Assert.AreEqual(30,p.lifetimeSeconds);var field=p.Parameters().Single();Assert.AreEqual("visual.unitWreck.lifetimeSeconds",field.Path);Assert.AreEqual(120,field.Maximum);
            foreach(float bad in new[]{float.NaN,float.PositiveInfinity,field.Minimum-field.Step,field.Maximum+field.Step}){field.Write(bad);Assert.Throws<ArgumentException>(()=>p.Validate());}
        }
    }
}
