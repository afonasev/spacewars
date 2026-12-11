using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Spacewars.Input.Tests
{
    public sealed partial class OrdinaryLocalPadTests
    {
        [UnityTest, Timeout(120000)]
        public IEnumerator LocalSaveSlotsCanBeCreatedReplacedAndLoadedWithGamepad()
        {
            string folder=Path.Combine(Path.GetTempPath(),"spacewars-saves-test-"+Guid.NewGuid().ToString("N"));
            var library=new LocalMatchSaveLibrary(folder);
            var replays=new MatchReplayLibrary(Path.Combine(folder,"Replays"));
            string spool=Path.Combine(folder,"spool");
            try
            {
                yield return StartOrdinary(1,mapName:"Огненный разлом (6)",replayLibrary:replays);
                Put(app,"saveLibrary",library);
                var pad=pads[0];
                var navigation=Get<NativeMenuNavigation>(app,"menuNavigation");
                var roster=Runtime.Latest.Participants.Select(p=>p.Id).ToArray();
                var owner=Runtime.Latest.Participants.Single(p=>p.Control==OfflineControl.Human).Id;
                yield return Wait(()=>Runtime.Latest.Tick>=65,"before save");

                Tap(pad,pad.startButton);
                var save=Get<Button>(app,"pauseSaveMatch");
                Assert.AreEqual(DisplayStyle.Flex,save.style.display.value);
                navigation.Focus(save);
                Tap(pad,pad.buttonSouth);
                var page=Get<VisualElement>(app,"saveSlotsPage");
                Assert.NotNull(page);
                Assert.AreEqual("save-match-new",Focused(page)?.name);
                Assert.NotNull(page.Q<Button>("save-match-confirm").Q<NativeControllerGlyph>());
                Call(app,"UpdateFrame");
                Tap(pad,pad.buttonSouth);
                yield return Wait(()=>!Get<bool>(app,"saveSlotBusy")&&library.List().Length==1,"first save");
                var first=library.List().Single();
                Call(app,"UpdateFrame");

                Tap(pad,pad.buttonSouth);
                yield return Wait(()=>!Get<bool>(app,"saveSlotBusy")&&library.List().Length==2,"second save");
                var second=library.List().Single(slot=>slot.Id!=first.Id);
                Call(app,"UpdateFrame");
                var entries=library.List();
                var rowName="match-slot-"+first.Id.ToString("N");
                page=Get<VisualElement>(app,"saveSlotsPage");
                yield return null;
                Call(app,"UpdateFrame");
                Assert.AreEqual(2,page.Query<Button>().ToList().Count(row=>row.name.StartsWith("match-slot-")));
                yield return Capture("local-save-picker",captureWidth:1280,captureHeight:800,
                    captureChecks:()=>Assert.AreEqual("save-match-new",Focused(page)?.name));
                Call(app,"UpdateFrame");
                int moves=Array.FindIndex(entries,slot=>slot.Id==first.Id)+1;
                for(int i=0;i<moves;i++)MoveSaveMenu(pad,Vector2.down);
                Assert.AreEqual(rowName,Focused(page)?.name,"available controls: "+string.Join(", ",navigation.Controls().Select(x=>x.name)));
                Tap(pad,pad.buttonSouth);
                Assert.NotNull(page.Q<Button>("save-overwrite-confirm"));
                Tap(pad,pad.buttonEast);
                Assert.IsNull(page.Q<Button>("save-overwrite-confirm"));
                Assert.AreEqual(first.Metadata.SavedUtcTicks,library.List().Single(slot=>slot.Id==first.Id).Metadata.SavedUtcTicks);

                Tap(pad,pad.buttonSouth);
                Assert.AreEqual("save-overwrite-cancel",Focused(page)?.name);
                yield return null;
                Call(app,"UpdateFrame");
                MoveSaveMenu(pad,Vector2.right);
                Assert.AreEqual("save-overwrite-confirm",Focused(page)?.name);
                Tap(pad,pad.buttonSouth);
                yield return Wait(()=>!Get<bool>(app,"saveSlotBusy")&&library.List().Any(slot=>slot.Id==first.Id&&slot.Metadata.SavedUtcTicks>first.Metadata.SavedUtcTicks),"overwrite");
                Assert.AreEqual(2,library.List().Length);
                Assert.AreEqual(second.Metadata.SavedUtcTicks,library.List().Single(slot=>slot.Id==second.Id).Metadata.SavedUtcTicks);
                first=library.List().Single(slot=>slot.Id==first.Id);
                Assert.That(first.Metadata.Tick,Is.GreaterThanOrEqualTo(10));

                using var payload=library.Load(first.Id,spool);
                using var savedPrefix=payload.TakeReplayPrefix();
                using var savedTimeline=new MatchReplayTimeline(savedPrefix);
                Assert.That(savedTimeline.Count,Is.GreaterThanOrEqualTo(3));
                Assert.AreEqual(first.Metadata.Tick,savedTimeline.LastTick);
                Assert.That(savedTimeline.FirstTick,Is.LessThan(5));
                Assert.Catch<IOException>(()=>library.Save(Guid.NewGuid(),payload.Metadata,payload.World,savedPrefix));
                Assert.AreEqual(2,library.List().Length,"failed overwrite preserves the existing slots");
                CollectionAssert.AreEqual(payload.World,library.Load(first.Id).World);
                Assert.IsEmpty(Directory.GetFiles(folder,"*.tmp"));
                var corruptId=Guid.NewGuid();
                var corruptPath=Path.Combine(folder,corruptId.ToString("N")+".swsave");
                File.Copy(Path.Combine(folder,first.Id.ToString("N")+".swsave"),corruptPath);
                using(var stream=new FileStream(corruptPath,FileMode.Open,FileAccess.ReadWrite))
                {
                    stream.Position=stream.Length-1;
                    int lastByte=stream.ReadByte();
                    stream.Position--;
                    stream.WriteByte((byte)(lastByte^1));
                }
                Assert.Throws<InvalidDataException>(()=>library.Load(corruptId,spool));
                File.Delete(corruptPath);

                Guid legacyId=Guid.NewGuid();
                string legacyPath=Path.Combine(folder,legacyId.ToString("N")+".swsave");
                payload.Metadata.Format=1;
                byte[] legacyHeader=System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload.Metadata));
                using(var writer=new BinaryWriter(File.Create(legacyPath)))
                {
                    writer.Write(legacyHeader.Length);
                    writer.Write(legacyHeader);
                    writer.Write(payload.World);
                }
                Assert.True(library.List().Single(slot=>slot.Id==legacyId).CanLoad);
                using(var legacy=library.Load(legacyId,spool))
                {
                    CollectionAssert.AreEqual(payload.World,legacy.World);
                    Assert.IsNull(legacy.TakeReplayPrefix());
                }
                File.Delete(legacyPath);

                Call(app,"UpdateFrame");
                Tap(pad,pad.buttonEast);
                Assert.IsNull(Get<VisualElement>(app,"saveSlotsPage"));

                var previous=Runtime;
                previous.RequestStop();
                yield return Wait(()=>previous.IsStopped&&replays.Read().Last.HasValue,"stop saved match");
                Assert.True(replays.Delete(replays.Read().Last.Value),"remove the old replay before loading");
                UnityEngine.Object.DestroyImmediate(host);
                host=new GameObject("Fresh Spacewars client");
                app=host.AddComponent<PlayableBootstrap>();
                app.enabled=false;
                Put(app,"profile",PlayableProfile.ThreeCrossingsDefault);
                Call(app,"CreateWorld");
                Call(app,"CreateHud");
                Put(app,"input",host.AddComponent<PlayableInput>());
                Call(app,"BindLocalKeyboardInput");
                Call(app,"CreateLobby");
                Put(app,"saveLibrary",new LocalMatchSaveLibrary(folder));
                Put(app,"replayLibrary",replays);
                Put(app,"replayTickets",new ReplayTicketStore(Path.Combine(replays.StorageDirectory,"tickets")));
                Call(app,"OnApplicationFocus",true);
                pad.MakeCurrent();
                var freshNavigation=Get<NativeMenuNavigation>(app,"menuNavigation");
                var main=Get<VisualElement>(app,"menuScreen");
                freshNavigation.Focus(main.Q<Button>("main-load-match"));
                Call(app,"UpdateFrame");
                Tap(pad,pad.buttonSouth);
                Call(app,"UpdateFrame");
                page=Get<VisualElement>(app,"saveSlotsPage");
                Assert.NotNull(page.Q<PlayableMapSurface>());
                Assert.NotNull(page.Q<Button>(rowName));
                yield return Capture("local-save-library",captureWidth:1280,captureHeight:800,
                    captureChecks:()=>Assert.NotNull(page.Q<PlayableMapSurface>()));
                Call(app,"UpdateFrame");
                if(Focused(page)?.name!=rowName)MoveSaveMenu(pad,Vector2.down);
                Assert.AreEqual(rowName,Focused(page)?.name);
                Tap(pad,pad.buttonSouth);
                // Read the first paused snapshot before the route worker publishes diagnostics.
                double restoredDeadline=Time.realtimeSinceStartupAsDouble+15;
                while(Runtime==null&&Time.realtimeSinceStartupAsDouble<restoredDeadline)
                {
                    Call(app,"UpdateFrame");
                    yield return null;
                }
                Assert.NotNull(Runtime,"load did not create an authority");
                Assert.That(Runtime.Latest.Tick,Is.EqualTo(first.Metadata.Tick));
                CollectionAssert.AreEqual(roster,Runtime.Latest.Participants.Select(p=>p.Id).ToArray());
                yield return Wait(()=>!Get<bool>(app,"preparing")&&Runtime.Latest.Tick>first.Metadata.Tick,"continue loaded match");
                Assert.AreEqual(owner,Get<PlayableSnapshot>(Seats.Single(),"view").OwnerId);
                Assert.AreEqual(pad.deviceId,Runtime.LobbyConfiguration.Participants.Single(p=>p.Human).DeviceId);
                yield return Wait(()=>Runtime.Latest.Tick>=first.Metadata.Tick+35,"record continuation");
                Runtime.RequestStop();
                yield return Wait(()=>Runtime.IsStopped&&replays.Read().Last.HasValue,"stop loaded match");
                using var branchStream=replays.Open(replays.Read().Last.Value);
                using var branch=new MatchReplayTimeline(branchStream);
                Assert.AreEqual(savedTimeline.FirstTick,branch.FirstTick);
                Assert.Greater(branch.LastTick,first.Metadata.Tick);
                int seam=branch.FindFrame(first.Metadata.Tick);
                Assert.AreEqual(savedTimeline.Count-1,seam);
                Assert.AreEqual(first.Metadata.Tick,branch.TickAt(seam));
                Assert.Greater(branch.TickAt(seam+1),first.Metadata.Tick);
                for(int i=0;i<savedTimeline.Count;i++)
                    CollectionAssert.AreEqual(savedTimeline.ReadSerialized(i),branch.ReadSerialized(i));
                Assert.IsNotEmpty(branch.ReadSerialized(seam+1));
                Assert.IsNotEmpty(branch.ReadSerialized(0),"seeking back across the seam must still decode");
            }
            finally
            {
                if(Directory.Exists(folder))Directory.Delete(folder,true);
            }
        }

        [UnityTest]
        public IEnumerator LocalSaveActionIsHiddenWithMultipleHumans()
        {
            yield return StartOrdinary(2,allied:true);
            Tap(pads[0],pads[0].startButton);
            Assert.AreEqual(DisplayStyle.None,Get<Button>(app,"pauseSaveMatch").style.display.value);
            Call(app,"ShowSaveMatchSlots");
            Assert.IsNull(Get<VisualElement>(app,"saveSlotsPage"));
        }

        [UnityTest]
        public IEnumerator LocalSaveActionIsHiddenForSpectatorAndNetworkMatch()
        {
            yield return StartOrdinary(1);
            Tap(pads[0],pads[0].startButton);
            var button=Get<Button>(app,"pauseSaveMatch");
            Assert.AreEqual(DisplayStyle.Flex,button.style.display.value);
            var lobby=Get<NativeLobbyConfiguration>(app,"matchSetup");
            lobby.NetworkRoom=true;
            Call(app,"UpdateFrame");
            Assert.AreEqual(DisplayStyle.None,button.style.display.value);
            Call(app,"ShowSaveMatchSlots");
            Assert.IsNull(Get<VisualElement>(app,"saveSlotsPage"));
            lobby.NetworkRoom=false;
            var previous=Runtime;
            previous.RequestStop();
            yield return Wait(()=>previous.IsStopped,"stop player match");
            UnityEngine.Object.DestroyImmediate(host);

            yield return StartOrdinary(0,configureRoster:setup=>{
                foreach(var participant in setup.Participants)participant.Human=false;
            });
            Assert.True(Get<NativeLobbyConfiguration>(app,"matchSetup").Spectator);
            Call(app,"Pause",true);
            Call(app,"UpdateFrame");
            Assert.AreEqual(DisplayStyle.None,Get<Button>(app,"pauseSaveMatch").style.display.value);
            Call(app,"ShowSaveMatchSlots");
            Assert.IsNull(Get<VisualElement>(app,"saveSlotsPage"));
        }

        private void MoveSaveMenu(Gamepad pad,Vector2 direction)
        {
            Set(pad.leftStick,direction);
            InputSystem.Update();
            Call(app,"UpdateFrame");
            Set(pad.leftStick,Vector2.zero);
            InputSystem.Update();
            Call(app,"UpdateFrame");
        }

        private static VisualElement Focused(VisualElement page)=>page.focusController.focusedElement as VisualElement;
    }
}
