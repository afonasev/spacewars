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
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Spacewars.Tests.PlayMode
{
    public sealed class RiftCoverMatchTests
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        PlayableBootstrap app;
        T Field<T>(string name) => (T)typeof(PlayableBootstrap).GetField(name, Private).GetValue(app);
        void Call(string name) => typeof(PlayableBootstrap).GetMethod(name, Private).Invoke(app, null);

        static IEnumerator Until(Func<bool> ready, double seconds, string description)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (!ready() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            Assert.True(ready(), description);
        }

        static Color32[] Frame(Camera camera, RenderTexture target, Texture2D pixels, string name)
        {
            camera.Render();
            RenderTexture.active=target;
            pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
            pixels.Apply();
            string output=Environment.GetEnvironmentVariable("SPACEWARS_MATCH_OUTLINE_EVIDENCE");
            if (!string.IsNullOrEmpty(output)) {
                Directory.CreateDirectory(output);
                File.WriteAllBytes(Path.Combine(output,name+".png"),pixels.EncodeToPNG());
            }
            return pixels.GetPixels32();
        }

        static void CheckFrames(Camera camera, UnitOcclusionView outline, Vector3 unit, string label)
        {
            var prior=camera.targetTexture;
            var active=RenderTexture.active;
            var target=new RenderTexture(960,640,24);
            var pixels=new Texture2D(960,640,TextureFormat.RGB24,false);
            var position=camera.transform.position;
            int owners=outline.Owners;
            try {
                camera.transform.position=unit-camera.transform.forward*40;
                camera.targetTexture=target;
                var withContour=Frame(camera,target,pixels,label+"-on");
                outline.Owners=0;
                var withoutContour=Frame(camera,target,pixels,label+"-off");
                var center=camera.WorldToScreenPoint(unit+Vector3.up*.45f);
                int changed=0;
                // Solid owner-colored edges suppress channels even on the bright snow.
                for (int y=(int)center.y-45;y<=(int)center.y+45;y++)
                for (int x=(int)center.x-45;x<=(int)center.x+45;x++) {
                    var on=withContour[y*target.width+x]; var off=withoutContour[y*target.width+x];
                    int diff=Math.Abs(on.r-off.r)+Math.Abs(on.g-off.g)+Math.Abs(on.b-off.b);
                    if (diff>65 && Math.Max(on.r,Math.Max(on.g,on.b))-Math.Min(on.r,Math.Min(on.g,on.b))>55) changed++;
                }
                TestContext.WriteLine(label+" changed saturated pixels near scout="+changed);
                Assert.Greater(changed,7,label+" must show the owner's outline");
            } finally {
                outline.Owners=owners;camera.targetTexture=prior;camera.transform.position=position;RenderTexture.active=active;
                target.Release();Object.Destroy(target);Object.Destroy(pixels);
            }
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator DiscoveredScoutBehindMineCoverGetsAnOutline()
        {
            var host=new GameObject("Thermal Rift ordinary match");
            bool ownKeyboard=Keyboard.current==null, ownMouse=Mouse.current==null;
            var keyboard=ownKeyboard?InputSystem.AddDevice<Keyboard>():Keyboard.current;
            var mouse=ownMouse?InputSystem.AddDevice<Mouse>():Mouse.current;
            PlayableRuntime runtime=null;
            try {
                app=host.AddComponent<PlayableBootstrap>();
                yield return Until(()=>Field<VisualElement>("lobbyScreen")!=null,90,"Lobby ready");
                Call("ShowLobby");
                Field<VisualElement>("lobbyScreen").Q<DropdownField>("lobby-map-choice").value=ThermalRiftMap.DisplayName;
                var draft=Field<NativeLobbyConfiguration>("lobbySetup");
                draft.HasExplicitSeed=true;draft.ExplicitSeed=1;draft.Participants.RemoveRange(1,2);
                Call("RebuildRoster");Call("RefreshLobbyValidation");Call("LaunchLobbyMatch");
                yield return Until(()=>!Field<bool>("inLobby")&&!Field<bool>("preparing"),90,"Duel ready");
                runtime=Field<PlayableRuntime>("runtime");
                yield return Until(()=>runtime.Latest.Tick>=8,20,"Host running");
                var view=runtime.Latest;
                var scout=view.Entities.Single(e=>e.Owner==view.Owner && e.Kind==PlayableEntityKind.Explorer);
                var camera=Field<Camera>("cameraView");
                var outline=camera.GetComponent<UnitOcclusionView>();
                Assert.NotNull(camera.GetComponent<ContactOcclusionCamera>());
                Assert.AreEqual(1<<(int)scout.Owner,outline.Owners,"Unseen enemy is excluded from the team's outline pass");
                var world=Field<PlayableWorld>("world");
                // With seed 1 the local scout starts on the west plateau. These points are
                // behind the west mine's slate ledge and the hall by the southernmost mine.
                var cover=new[]{("slate",new NavPoint(-96.4,-10.63)),("southern-mine",new NavPoint(0,-55.65))};
                foreach (var (label,point) in cover) {
                    var command=new PlayableCommand(runtime.Generation,runtime.HumanSequenceWatermark+1,"player-1",PlayableCommandKind.Move,new[]{scout.Id},point).AsHuman();
                    Assert.True(runtime.TrySubmit(command).Accepted);
                    bool Arrived() => runtime.Latest.Entities.Any(e=>e.Id==scout.Id && Math.Pow(e.Position.X-point.X,2)+Math.Pow(e.Position.Z-point.Z,2)<.35*.35);
                    TestContext.WriteLine(label+" target="+point.X+","+point.Z);
                    yield return Until(Arrived,85,"Scout arrives behind "+label);
                    yield return null;
                    Assert.True(Field<PlayableSnapshot>("view").Entities.Any(e=>e.Id==scout.Id),"Current team contact");
                    var actor=world.Actors[scout.Id];
                    TestContext.WriteLine(Field<NativeBalanceStore>("balanceStore").ActiveIdentity+" "+label+" scout="+actor.Root.position);
                    CheckFrames(camera,outline,actor.Root.position,label);
                }
            } finally {
                runtime?.RequestStop();Object.Destroy(host);
                if(ownKeyboard)InputSystem.RemoveDevice(keyboard);
                if(ownMouse)InputSystem.RemoveDevice(mouse);
            }
        }
    }
}
