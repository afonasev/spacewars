using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Spacewars.Input;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

public class ConstructionPreviewTests
{
    [UnityTest] public IEnumerator VacantPadsUsePlayerModelsAndRememberOccupancy()
    {
        var p=PlayableProfile.ThreeCrossingsDefault;
        var map=TerritoryRules.Sites(p);
        var host=new GameObject("Construction review");var world=new PlayableWorld(host.transform,p);
        var colour=new Color(.12f,.72f,.93f);world.OwnerPaint=_=>colour;
        world.SetPresentationLayer(10);world.Fog.ShowPublic();
        var cam=new GameObject("Review camera").AddComponent<Camera>();
        cam.orthographic=true;cam.cullingMask=1<<10;
        var rt=new RenderTexture(900,660,24);rt.antiAliasing=4;rt.Create();cam.targetTexture=rt;
        var lamp=new GameObject("Sun").AddComponent<Light>();lamp.type=LightType.Directional;lamp.intensity=1.25f;lamp.transform.rotation=Quaternion.Euler(55,-30,0);
        string dir=Environment.GetEnvironmentVariable("PAD_PREVIEW_EVIDENCE");
        var hq=map.First(s=>s.Kind==PlayableBuildingKind.Headquarters);
        var outpost=map.First(s=>s.Kind==PlayableBuildingKind.Outpost);
        var mine=map.First(s=>s.Kind==PlayableBuildingKind.Mine);
        var sites=new[]{hq,outpost,mine};int tick=0;
        Transform Preview()=>host.GetComponentsInChildren<Transform>().SingleOrDefault(t=>t.name.StartsWith("Construction preview "));
        var participants = new[]
        {
            new OfflineParticipant("player-1",1,1,OfflineControl.Human),
            new OfflineParticipant("enemy-1",2,2,OfflineControl.Ai),
            new OfflineParticipant("ally-1",3,1,OfflineControl.Ai)
        };
        PlayableSnapshot Frame(bool ready=false,TeamVisionSnapshot vision=null,double capture=0,PlayableOwner baseOwner=PlayableOwner.Player)=>new PlayableSnapshot(p.ProfileId,p.Revision,1,42,++tick,tick,RuntimeStatus.Running,false,PlayableMatchOutcome.Playing,1000,null,Array.Empty<PlayableEntitySnapshot>(),
            ready?new[]{new PlayableBuildingSnapshot(1,baseOwner,hq.Kind,hq.Position,100,1,0,0,default,hq.Id,0,phase:ConstructionPhase.Ready)}:Array.Empty<PlayableBuildingSnapshot>(),
            Array.Empty<PlayableProjectileSnapshot>(),null,null,sites:ready?new[]{new TerritorySiteSnapshot(hq,baseOwner,baseOwner,1,false,1,true)}:capture>0?new[]{new TerritorySiteSnapshot(mine,null,PlayableOwner.Player,capture,false,0,false)}:null,publicSites:sites,activeProfile:p,vision:vision,team:1,participants:participants);
        void Aim(NavPoint pos,float size){var focus=world.Point(pos)+Vector3.up*.18f;cam.orthographicSize=size;cam.transform.position=focus+new Vector3(.1f,1.65f,-1)*22;cam.transform.LookAt(focus);}
        void Shot(string file){if(string.IsNullOrEmpty(dir))return;Directory.CreateDirectory(dir);cam.Render();var old=RenderTexture.active;RenderTexture.active=rt;var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply();File.WriteAllBytes(Path.Combine(dir,file+".png"),tex.EncodeToPNG());RenderTexture.active=old;Object.DestroyImmediate(tex);}
        try{
            yield return world.Preparation;
            world.RenderSites(Frame(),cam);
            foreach(var site in sites){
                world.HidePadPreview();Aim(site.Position,site==mine?3:3.8f);Shot(site.Kind+"-empty");
                world.HoverConstruction(site.Position,cam);var preview=Preview();Assert.NotNull(preview);Assert.AreEqual("Construction preview "+site.Kind,preview.name);
                var tint=preview.GetComponentInChildren<MeshRenderer>().sharedMaterial.GetColor("_Tint");
                Assert.That(tint.b,Is.EqualTo(colour.b).Within(.001));Assert.Less(tint.a,1);
                Shot(site.Kind+"-hover");
                if(site!=mine){
                    Assert.AreEqual(1+site.Slots.Count+site.DefenseSlots(p).Count,preview.childCount);
                    Aim(site.Position,(float)p.SlotRingRadius*2.5f);Shot(site.Kind+"-layout");
                }
            }
            world.HidePadPreview();
            Aim(mine.Position,3);
            world.RenderSites(Frame(capture:.55),cam);
            var minePad=host.GetComponentsInChildren<Transform>().Single(t=>t.name=="Site pad "+mine.Id+":0");
            Assert.Greater(minePad.Find("Capture").localPosition.y,minePad.Find("Technical apron").GetComponent<MeshFilter>().sharedMesh.bounds.max.y);
            Shot("Mine-capture");
            var team=new PlayableVision(0,p.ArenaHalfExtent,p.ArenaHalfExtent,1,.5);
            team.Refresh(new[]{new VisionSource(outpost.Position,p.SlotRingRadius*2)},Array.Empty<KnownBuilding>());
            team.Refresh(Array.Empty<VisionSource>(),Array.Empty<KnownBuilding>());
            var mist=Frame(vision:team.Snapshot());
            world.RenderSites(mist,cam);world.Fog.Update(mist.Vision,10);
            Aim(outpost.Position,6);world.HoverConstruction(outpost.Position,cam);
            var fogPreview=Preview();
            var future=fogPreview.Find("Future Factory").GetComponent<Renderer>().sharedMaterial;
            Assert.IsTrue(future.IsKeywordEnabled("_GROUND_FOOTPRINT"));
            Assert.AreSame(world.Fog.Texture,future.GetTexture("_FogMask"));
            Assert.IsFalse(fogPreview.GetChild(0).GetComponentInChildren<MeshRenderer>().sharedMaterial.IsKeywordEnabled("_GROUND_FOOTPRINT"));
            Shot("Outpost-fog");
            world.Fog.ShowPublic();world.RenderSites(Frame(),cam);
            colour=new Color(.94f,.34f,.19f);Aim(mine.Position,3);
            world.HoverConstruction(mine.Position,cam);
            var alternate=Preview().GetComponentInChildren<MeshRenderer>().sharedMaterial.GetColor("_Tint");
            Assert.Greater(alternate.r,alternate.b*2);Shot("Mine-other-player");
            colour=new Color(.12f,.72f,.93f);
            var setup=host.AddComponent<PlayableBootstrap>();setup.enabled=false;
            var controls=host.AddComponent<PlayableInput>();var mouse=InputSystem.AddDevice<Mouse>();controls.AssignedMouse=mouse;
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            void Set(string name,object value)=>typeof(PlayableBootstrap).GetField(name,flags).SetValue(setup,value);
            void Pointer()=>typeof(PlayableBootstrap).GetMethod("UpdateConstructionPreview",flags).Invoke(setup,null);
            try{
                Set("world",world);Set("cameraView",cam);Set("profile",p);Set("input",controls);Set("inLobby",false);
                var vision=new PlayableVision(0,p.ArenaHalfExtent,p.ArenaHalfExtent,1,.5);
                var observed=new KnownBuilding(77,1,PlayableOwner.Enemy,mine.Kind,mine.Position,0);
                vision.Refresh(Array.Empty<VisionSource>(),new[]{observed});
                var hidden=Frame(vision:vision.Snapshot());Set("view",hidden);world.RenderSites(hidden,cam);
                Aim(mine.Position,3);var screen=(Vector2)cam.WorldToScreenPoint(world.Point(mine.Position));
                InputSystem.QueueStateEvent(mouse,new MouseState{position=screen});InputSystem.Update();
                Pointer();Assert.NotNull(Preview(),"Unseen occupant cannot suppress a public-site preview");
                controls.IsPointerOverUi=_=>true;Pointer();Assert.IsNull(Preview());
                controls.IsPointerOverUi=null;
                vision.Refresh(new[]{new VisionSource(mine.Position,6)},new[]{observed});
                vision.Refresh(Array.Empty<VisionSource>(),new[]{observed});
                var remembered=Frame(vision:vision.Snapshot());Set("view",remembered);world.RenderSites(remembered,cam);
                Pointer();Assert.IsNull(Preview(),"Remembered building suppresses the vacant slot");
            }finally{InputSystem.RemoveDevice(mouse);Set("world",null);Set("cameraView",null);}
            world.RenderSites(Frame(true),cam);world.HoverConstruction(hq.Position,cam);Assert.IsNull(Preview());
            var headquarters=world.Building(1,"Headquarters",true);headquarters.Root.position=world.Point(hq.Position);
            world.FaceBuilding(headquarters);headquarters.Health.parent.gameObject.SetActive(false);
            var ordinary=hq.Slots.First();var defense=hq.DefenseSlots(p).First();
            Aim(hq.Position,(float)p.SlotRingRadius*2.55f);Shot("base");
            foreach(var slot in new[]{ordinary,defense}){
                world.HidePadPreview();Aim(slot.Position,slot==ordinary?2.9f:2f);Shot((slot==ordinary?"ordinary":"defense")+"-empty");
                world.HoverConstruction(slot.Position,cam);var preview=Preview();Assert.NotNull(preview);
                string chosen=preview.name;world.HidePadPreview();world.HoverConstruction(slot.Position,cam);Assert.AreEqual(chosen,Preview().name);
                Assert.AreEqual(slot==defense?"Construction preview SentryTurret":"Construction preview Refinery",chosen);
                Shot((slot==ordinary?"ordinary":"defense")+"-hover");
            }
            foreach(var kind in new[]{PlayableBuildingKind.Factory,PlayableBuildingKind.Refinery,PlayableBuildingKind.Hangar,PlayableBuildingKind.ScientificCenter,PlayableBuildingKind.RepairTower,PlayableBuildingKind.GaussTower}){
                var slot=TerritoryRules.Defensive(kind)?defense:ordinary;Aim(slot.Position,slot==ordinary?2.9f:2f);
                world.HoverConstructionAction(hq.Id,slot.Id,kind,cam);Assert.AreEqual("Construction preview "+kind,Preview().name);Shot(kind+"-menu");
            }
            foreach (var slot in new[] { ordinary, defense })
            {
                var kind = slot == defense ? PlayableBuildingKind.SentryTurret : PlayableBuildingKind.Refinery;
                foreach (var foreignOwner in new[] { PlayableOwner.Enemy, PlayableOwner.Third })
                {
                    world.RenderSites(Frame(true),cam);
                    world.HoverConstruction(slot.Position,cam);
                    Assert.IsNotNull(Preview(),"Own pad allows a preview before ownership changes.");

                    var foreign = Frame(true,baseOwner:foreignOwner);
                    world.RenderSites(foreign,cam);
                    var pad = host.GetComponentsInChildren<Transform>().Single(t=>t.name=="Site pad "+hq.Id+":"+slot.Id);
                    Assert.IsTrue(pad.Find("Technical apron").GetComponent<Renderer>().enabled);
                    world.HoverConstruction(slot.Position,cam);
                    Assert.IsNull(Preview(),$"Hovering a pad belonging to {foreignOwner} must clear the silhouette.");
                    world.HoverConstructionAction(hq.Id,slot.Id,kind,cam);
                    Assert.IsNull(Preview(),$"A construction menu selection must never preview a pad belonging to {foreignOwner}.");
                }
            }
        }finally{cam.targetTexture=null;rt.Release();Object.DestroyImmediate(rt);world.Dispose();Object.DestroyImmediate(host);Object.DestroyImmediate(cam.gameObject);Object.DestroyImmediate(lamp.gameObject);}
    }
}
