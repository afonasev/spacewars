using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class BreacherRangeTests
{
    [Test] public void CommittedModelHasSevenPlayableClipsAndSharedFactionPortrait()
    {
        var scene=new GameObject("Breacher range review");
        try
        {
            using var world=new PlayableWorld(scene.transform,PlayableProfile.Default,staged:true);
            var actor=world.Tank(714,true,PlayableEntityKind.Breacher);
            var skins=actor.Hull.GetComponentsInChildren<SkinnedMeshRenderer>();
            Assert.AreEqual(3,skins.Length);
            var group=actor.Hull.GetComponent<LODGroup>();Assert.AreEqual(3,group.lodCount);
            Assert.IsTrue(skins[0].sharedMaterials.Any(m=>m.name=="Enamel"||m.name=="Breacher enamel"));
            Assert.IsNotNull(Resources.Load<Texture2D>("DockPortraits/breacher"));
            var clips=Resources.LoadAll<AnimationClip>("StyleA/Breacher/Breacher").Where(c=>!c.name.StartsWith("__")).ToArray();
            CollectionAssert.AreEquivalent(new[]{"Inspect","Walk","Accelerate","Ram","BodyShove","ShoulderLeft","ShoulderRight"},clips.Select(c=>c.name.Split('|').Last()));
            var model=actor.Hull.GetChild(0).gameObject;
            var foot=model.GetComponentsInChildren<Transform>().Single(b=>b.name=="R1.foot");
            var walk=clips.Single(c=>c.name.EndsWith("Walk"));walk.SampleAnimation(model,0);
            var rest=foot.position;walk.SampleAnimation(model,walk.length*.25f);
            Assert.Greater(Vector3.Distance(rest,foot.position),.015f);
            var folder=Environment.GetEnvironmentVariable("SPACEWARS_GUARDIAN_EVIDENCE");
            if(!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
                var light=new GameObject("Review sun").AddComponent<Light>();light.transform.SetParent(scene.transform);
                light.type=LightType.Directional;light.intensity=2;light.transform.rotation=Quaternion.Euler(49,25,0);
                var camera=new GameObject("Range model camera").AddComponent<Camera>();camera.transform.SetParent(scene.transform);
                var point=actor.Hull.position+Vector3.up*.48f;
                camera.transform.position=point+new Vector3(2.4f,1.5f,3.3f);camera.transform.LookAt(point);
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.18f,.21f,.24f);
                camera.orthographic=true;camera.orthographicSize=1.28f;
                var target=RenderTexture.GetTemporary(900,620,24);var previous=RenderTexture.active;
                var pixels=new Texture2D(900,620,TextureFormat.RGB24,false);
                try { camera.targetTexture=target;camera.Render();RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,900,620),0,0);pixels.Apply();File.WriteAllBytes(Path.Combine(folder,"breacher.png"),pixels.EncodeToPNG()); }
                finally{camera.targetTexture=null;RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);UnityEngine.Object.DestroyImmediate(pixels);}
            }
        }
        finally{UnityEngine.Object.DestroyImmediate(scene);}
    }

    [Test] public void SavedRangePreservesCustomGuardianDamageAndUnitState()
    {
        var data=PlayableProfile.Default.CopyData();data.breacherDamage=67;data.breacherHealth=610;
        var setup=new ProvingGroundSetup(PlayableProfile.Create(data));
        Assert.IsNull(setup.PlaceUnit(0,PlayableEntityKind.Breacher,new NavPoint(-6,10)));
        var config=setup.Configuration();var authority=new PlayableAuthorityTick(config,712);
        PlayableAuthorityTick restored=null;
        try
        {
            byte[] original=authority.CaptureBytes();restored=PlayableAuthorityTick.RestoreBytes(original,config);
            CollectionAssert.AreEqual(original,restored.CaptureBytes());
        }
        finally{restored?.Domain.DestroyOwnedNavigation();authority.Domain.DestroyOwnedNavigation();}
    }
    [UnityTest] public IEnumerator RangeUnitChargesWithRealNavigationAndAlternatesContactHits()
    {
        string path=Path.Combine(Application.temporaryCachePath,"breacher-"+Guid.NewGuid()+".json");
        var store=new NativeBalanceStore(PlayableProfile.Default,path,authoring:false,startOnRelease:true);
        TestContext.WriteLine("Profile "+store.ActiveIdentity);
        var setup=new ProvingGroundSetup(store.Active);
        Assert.True(PlayableUnitRules.RangePlaceable(PlayableEntityKind.Breacher));
        Assert.False(PlayableUnitRules.Supported(PlayableEntityKind.Breacher));
        Assert.IsNull(setup.PlaceUnit(0,PlayableEntityKind.Breacher,new NavPoint(-3,10)));
        Assert.IsNull(setup.PlaceUnit(1,PlayableEntityKind.Breacher,new NavPoint(3,10)));
        using var runtime=new PlayableRuntime(setup.Configuration(),713);
        using var host=new UnityHostRouteService();
        float deadline=Time.realtimeSinceStartup+35;
        bool started=false,charge=false,ram=false,shove=false;
        while(!shove&&Time.realtimeSinceStartup<deadline)
        {
            host.Service(runtime,setup.Profile.NavigationRequestsPerFrame);
            Assert.IsNull(runtime.Latest?.Failure);
            if(!started&&runtime.IsPrepared){Assert.True(runtime.StartProvingGroundBattle());started=true;}
            var unit=runtime.Latest?.Entities.FirstOrDefault(e=>e.Kind==PlayableEntityKind.Breacher&&e.Owner==PlayableOwner.Player);
            if(unit!=null)
            {
                charge|=unit.Charging&&unit.Moving;
                ram|=unit.WeaponSequence>0&&(unit.WeaponSequence&3)==0;
                shove|=unit.WeaponSequence>4&&(unit.WeaponSequence&3)!=0&&unit.Health<store.Active.BreacherHealth;
            }
            yield return null;
        }
        Assert.IsTrue(charge,"accelerated approach");Assert.IsTrue(ram,"first contact was a ram");Assert.IsTrue(shove,"repeat melee hit");
    }
}
