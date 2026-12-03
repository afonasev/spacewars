using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

public sealed class BreacherRangeEntryTests
{
    private static void Capture(RenderTexture target,string path)
    {
        var before=RenderTexture.active;var image=new Texture2D(target.width,target.height,TextureFormat.RGBA32,false);
        try{RenderTexture.active=target;image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);image.Apply();File.WriteAllBytes(path,image.EncodeToPNG());}
        finally{RenderTexture.active=before;UnityEngine.Object.DestroyImmediate(image);}
    }
    [UnityTest] public IEnumerator PlaceFromLaboratoryThroughFactionButton()
    {
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var host=new GameObject("Proving ground entry");var game=host.AddComponent<PlayableBootstrap>();
        T Read<T>(string field)=>(T)typeof(PlayableBootstrap).GetField(field,flags).GetValue(game);
        void Call(string method,params object[] args)=>typeof(PlayableBootstrap).GetMethod(method,flags).Invoke(game,args);
        IEnumerator Until(Func<bool> ready,string stage)
        {
            float end=Time.realtimeSinceStartup+45;
            while(!ready()&&Time.realtimeSinceStartup<end)yield return null;
            Assert.True(ready(),stage);
        }
        try
        {
            yield return Until(()=>Read<bool>("inLobby")&&!Read<bool>("initializingMenu"),"main menu");
            string path=Path.Combine(Application.temporaryCachePath,"guardian-range-"+Guid.NewGuid()+".json");
            var balance=new NativeBalanceStore(PlayableProfile.Default,path,authoring:false,startOnRelease:true);
            typeof(PlayableBootstrap).GetField("balanceStore",flags).SetValue(game,balance);
            var menu=Read<NativeMenuNavigation>("menuNavigation");Call("OpenLaboratory");
            menu.ActivateElement(Read<NativeBalanceView>("laboratoryPage").Page.Q<Button>("lab-proving-ground"));
            yield return Until(()=>Read<VisualElement>("provingGroundLayer")!=null&&!Read<bool>("provingGroundBusy"),"live range");
            VisualElement Layer()=>Read<VisualElement>("provingGroundLayer");
            menu.ActivateElement(Layer().Q<Button>("proving-faction-0-Guardians"));
            menu.ActivateElement(Layer().Q<Button>("proving-unit-0-Breacher"));
            var point=new NavPoint(-5,10);Call("PlaceProvingGround",point);
            yield return Until(()=>Read<PlayableSnapshot>("view").Entities.Any(e=>e.Kind==PlayableEntityKind.Breacher),"placed unit");
            var entity=Read<PlayableSnapshot>("view").Entities.Single(e=>e.Kind==PlayableEntityKind.Breacher);
            var world=Read<PlayableWorld>("world");yield return Until(()=>world.Actors.ContainsKey(entity.Id),"live actor");
            var actor=world.Actors[entity.Id];
            Assert.AreEqual(3,actor.Hull.GetComponentsInChildren<SkinnedMeshRenderer>().Length);
            var folder=Environment.GetEnvironmentVariable("SPACEWARS_GUARDIAN_EVIDENCE");
            if(!string.IsNullOrEmpty(folder))
            {
                // Batch PlayMode has no presented Game view. Read the actual range
                // camera and UI Toolkit panel at the same resolution.
                for(int i=0;i<8;i++)yield return null;
                var camera=Read<Camera>("cameraView");var aim=actor.Hull.position+Vector3.up*.45f;
                game.enabled=false;
                camera.orthographicSize=4.2f;
                camera.transform.position=aim+new Vector3(5,7,-6);camera.transform.LookAt(aim);
                var panel=host.GetComponentsInChildren<UIDocument>(true).Single(doc=>doc.rootVisualElement.Contains(Layer())).panelSettings;
                var previous=panel.targetTexture;var cameraTarget=camera.targetTexture;
                var terrain=new RenderTexture(1440,900,24);var overlay=new RenderTexture(1440,900,24);terrain.Create();overlay.Create();
                try
                {
                    camera.targetTexture=terrain;panel.targetTexture=overlay;panel.clearColor=true;panel.colorClearValue=Color.clear;
                    for(int i=0;i<5;i++)yield return null;
                    camera.Render();Directory.CreateDirectory(folder);
                    foreach(var skin in actor.Hull.GetComponentsInChildren<SkinnedMeshRenderer>())
                    {
                        Assert.Less(skin.bounds.size.magnitude,5f,"Renderer bounds must use game metres");
                        Assert.True(skin.bounds.Contains(actor.Hull.position+Vector3.up*.4f),"Bounds must follow the unit");
                    }
                    var bone=actor.Hull.GetComponentsInChildren<Transform>().First(b=>b.name=="L1.foot");
                    Assert.Less(Vector3.Distance(bone.position,actor.Root.position),2f,"Animated rig must follow its range actor.");
                    Capture(terrain,Path.Combine(folder,"range-world.png"));Capture(overlay,Path.Combine(folder,"range-ui.png"));
                }
                finally
                {
                    camera.targetTexture=cameraTarget;panel.targetTexture=previous;
                    UnityEngine.Object.DestroyImmediate(terrain);UnityEngine.Object.DestroyImmediate(overlay);
                }
            }
        }
        finally{UnityEngine.Object.DestroyImmediate(host);}
    }
}
