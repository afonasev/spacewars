#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Spacewars.Input;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private static bool NetworkLoadRequested => Environment.GetCommandLineArgs().Contains("-networkLoad400");

        private PlayableRuntime preparedLoadRuntime;

        private IEnumerator PrepareLoadRuntime(NativeLobbyConfiguration roster)
        {
            var setup = roster.Copy();
            setup.HasExplicitSeed = true;
            setup.ExplicitSeed = 120950;
            var loadProfile = ComposeLobbyProfile(lanBalance, setup);
            var aiProfile = balanceStore.ReleasedAiProfile;
            long nextGeneration = generation + 1;
            var task = Task.Run(() => PlayableRuntime.CreateNetworkLoadMatch(loadProfile, nextGeneration, setup, true, aiProfile));
            while (!task.IsCompleted) yield return null;
            preparedLoadRuntime = task.GetAwaiter().GetResult();
        }

        private IEnumerator RunNetworkLoad(Func<Func<bool>,string,IEnumerator> wait, Action<string> click)
        {
            Screen.SetResolution(960, 600, FullScreenMode.Windowed);
            var args = Environment.GetCommandLineArgs();
            string role = args[Array.IndexOf(args,"-lanEvidence")+1];
            bool local = role == "local";
            bool authority = role != "guest";
            const int seed = 120950;
            var endPeers = new CancellationTokenSource();
            var peers = new List<Task>();
            string listingPath = LanEvidencePath("listing.json");
            var proxy = new IPEndPoint(IPAddress.Loopback, local ? 1 :
                int.Parse(Environment.GetEnvironmentVariable("SPACEWARS_LAN_QA_PROXY_PORT")));
            try
            {
                if (local)
                {
                    ShowLobby();
                    EnsureBalanceStore();
                    lanBalance = balanceStore.ReleasedProfile;
                    var setup = new NativeLobbyConfiguration { DeafMirror = true, HasExplicitSeed = true, ExplicitSeed = seed };
                    setup.Participants = Enumerable.Range(0,8).Select(i => new NativeLobbyParticipant {
                        Name = "Seat " + i, Team = i%2+1, Color = i, Human = i==1, DeviceId = 0 }).ToList();
                    lobbySetup = setup;
                    yield return PrepareLoadRuntime(setup);
                    BeginLobbyMatch();
                }
                else
                {
                    click("main-network");
                    yield return null;
                    lanName.value = role;
                    if (authority)
                    {
                        click("lan-create");
                        lanRoomName.value = "Network load";
                        click("lan-open-room");
                        lanMapChoice.value = DeafMirrorMap.DisplayName;
                        var listing = LanJson.Read<LanAnnouncement>(LanPacket.Text(lanHost.ListingForEvidence));
                        File.WriteAllText(LanEvidencePath("host-port"), listing.Port.ToString());
                        File.WriteAllBytes(listingPath+".tmp",lanHost.ListingForEvidence);
                        File.Move(listingPath+".tmp",listingPath);
                        yield return wait(() => lanHost.Setup.Participants.Count == 2, "visible guest takes seat two");
                        var peerProfile = ComposeLobbyProfile(lanBalance, lanHost.Setup);
                        for (int i=0;i<6;i++)
                        {
                            string name = "Peer " + i;
                            peers.Add(Task.Factory.StartNew(() => PumpLoadGuest(proxy, listing, name, peerProfile, endPeers.Token),
                                endPeers.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default));
                        }
                        yield return wait(() => peers.Any(p=>p.IsFaulted) || lanHost.Setup.Participants.Count == 8,
                            "six additional TCP clients");
                        foreach (var task in peers.Where(p=>p.IsFaulted)) task.GetAwaiter().GetResult();
                        yield return PrepareLoadRuntime(lanHost.Setup);
                        click("lan-start");
                    }
                    else
                    {
                        yield return wait(() => File.Exists(listingPath), "load host listing");
                        var listing = LanJson.Read<LanAnnouncement>(LanPacket.Text(File.ReadAllBytes(listingPath)));
                        JoinLanRoom(listing,proxy);
                    }
                }
                yield return wait(() => !string.IsNullOrEmpty(lobbyActionError) || !preparing && !inLobby && view?.Tick > 0 && !paused, "eight-seat match running");
                if (!string.IsNullOrEmpty(lobbyActionError)) throw new InvalidOperationException(lobbyActionError);
                if (localPresentations.Count != 1 || view.Participants.Count != 8 ||
                    view.Entities.Count(e=>e.Owner==view.Owner) != 50)
                    throw new InvalidOperationException("Load fixture requires one viewport and fifty units on each of eight seats.");
                if (GameObject.Find("Abandoned observatory stations") != null)
                    throw new InvalidOperationException("Vacant station ruins in a fully occupied match.");
                ScreenCapture.CaptureScreenshot(LanEvidencePath(role+"-headquarters.png"));
                if (authority)
                {
                    var current = runtime.OfflineFrame;
                    if (current.Views.Count != 8) throw new InvalidOperationException("Missing army views.");
                    foreach (var seat in current.Views.Values)
                    {
                        var own = seat.Entities.Where(e=>e.Owner==seat.Owner).ToArray();
                        if (own.Length != 50) throw new InvalidOperationException("Unexpected army size.");

                    }
                    StartCoroutine(RecordLoadMotion(role));
                }
                sequence = Math.Max(sequence,10);
                if (local || !authority)
                {
                    yield return wait(() => view.Tick >= 15 && File.Exists(LanEvidencePath("all-moving")),
                        "moving army before input");
                    yield return MeasureLoadInput(role);
                    File.WriteAllText(LanEvidencePath("measure-done"), "done");
                }
                else yield return wait(() => File.Exists(LanEvidencePath("measure-done")), "visible input samples");
                if (peers.Any(task=>task.IsFaulted)) throw peers.First(task=>task.IsFaulted).Exception;
                File.WriteAllText(LanEvidencePath(role+"-identity.json"), JsonConvert.SerializeObject(new {
                    role, map=profile.AuthoredMap.Id, profileId=profile.ProfileId, revision=profile.Revision,
                    seed = authority ? runtime.Latest.Seed : seed, tick=view.Tick, seats=view.Participants.Count,
                    peers=peers.Count, owner=view.OwnerId, viewport=cameraView.pixelRect.ToString(), camera=cameraView.transform.position.ToString() }));
                if (authority)
                {
                    yield return null;
                    runtime.RequestStop();
                    yield return wait(()=>runtime.IsStopped,"authority shutdown");
                }
            }
            finally
            {
                endPeers.Cancel();
            }
            Application.Quit();
        }

        private static void PumpLoadGuest(IPEndPoint endpoint,LanAnnouncement listing,string name, PlayableProfile profile, CancellationToken cancel)
        {
            using var guest = new LanRoomGuest(endpoint,listing.RoomId,listing.Version,name);
            var geometry = new NavGeometry(profile.ArenaHalfExtent, profile.AuthoredMap.MovementBlockers.ToArray(), 1);
            bool ready = false;
            while (!cancel.IsCancellationRequested)
            {
                guest.Pump();
                if (guest.Failure != null) throw new IOException(guest.Failure);
                if (guest.Start != null && guest.PreparePlayer == null)
                {
                    var roster = guest.Start.Roster.Select((seat, i) => new OfflineParticipant(
                        LanRoomHost.OwnerId(i), i + 1, seat.Team, OfflineControl.Human, seat.HealthBonusPercent)).ToArray();
                    guest.PreparePlayer = frame => frame.Materialize(profile, roster, geometry);
                }
                if (!ready && guest.Frame != null)
                {
                    guest.Frame.Prepared ??= guest.PreparePlayer(guest.Frame);
                    guest.Ready();
                    ready = true;
                }
                guest.PlanRoutes(_ => guest.Frame?.Prepared);
                cancel.WaitHandle.WaitOne(8);
            }
        }

        private IEnumerator RecordLoadMotion(string role)
        {
            using var output = new StreamWriter(LanEvidencePath(role+"-motion.csv")) { AutoFlush = true };
            output.WriteLine("time,tick,moving,displaced,perSeat,utcMs");
            var previous = new Dictionary<int,NavPoint>();
            long tick = -1;
            while (!File.Exists(LanEvidencePath("measure-done")))
            {
                var current = runtime.OfflineFrame;
                if (current.Tick > tick)
                {
                    tick = current.Tick;
                    int moved=0, moving=0;
                    var counts=new List<int>();
                    foreach (var seat in current.Views.Values.OrderBy(v=>v.Owner))
                    {
                        int n=0;
                        foreach(var e in seat.Entities.Where(e=>e.Owner==seat.Owner))
                        {
                            if(e.Moving) moving++;
                            if(previous.TryGetValue(e.Id,out var prior) && !prior.Equals(e.Position)) n++;
                            previous[e.Id]=e.Position;
                        }
                        counts.Add(n); moved+=n;
                    }
                    if (moved == 400 && !File.Exists(LanEvidencePath("all-moving"))) File.WriteAllText(LanEvidencePath("all-moving"), tick.ToString());
                    output.WriteLine(FormattableString.Invariant($"{Time.realtimeSinceStartupAsDouble:R},{tick},{moving},{moved},{string.Join("/",counts)},{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}"));
                }
                yield return null;
            }
        }

        private IEnumerator MeasureLoadInput(string role)
        {
            // The paired Players share a desktop. Keep the synthetic input seat active through OS focus changes.
            battleHudUnattended = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            var pad = InputSystem.AddDevice<Gamepad>();
            var mouse = InputSystem.AddDevice<Mouse>();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            yield return null; // Let the live LAN seat registry observe the newly attached devices.
            int control = LanMatch ? LanLocalControls[0] : 0;
            void BindPad(bool enabled)
            {
                if (LanMatch)
                {
                    lanKeyboardControl = enabled ? -1 : control;
                    if (enabled) lanPads[control] = pad;
                    else lanPads.Remove(control);
                }
                localBinding.DeviceId = enabled ? pad.deviceId : 0;
                localInputFocused = true;
                input.SetFocus(true);
                root.Focus();
            }
            var samples=new List<object>();
            double orderMs = 0;
            var end = new WaitForEndOfFrame();
            IEnumerator Settle(Func<bool> ready, string step)
            {
                double deadline = Time.realtimeSinceStartupAsDouble + 5;
                do { yield return null; yield return end; }
                while (!ready() && Time.realtimeSinceStartupAsDouble < deadline);
                if (!ready()) throw new InvalidOperationException($"Failed to settle {step}: menu={menuPaused}, paused={paused}, ui={modal.resolvedStyle.display}, start={pad.startButton.isPressed}, focus={localInputFocused}");
            }
            IEnumerator Observe(string action, Action issue, Func<bool> visible, Action captureBefore = null)
            {
                // Issue just after a completed render. Count the next completed frame containing the visual change.
                yield return end;
                captureBefore?.Invoke();
                if (visible()) throw new InvalidOperationException($"Already visible before {action}");
                localInputFocused = true;
                input.SetFocus(true);
                double start=Time.realtimeSinceStartupAsDouble;
                long utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                long startTick = view.Tick;
                int first=Time.frameCount;
                orderMs = 0;
                issue();
                yield return null;
                yield return end;
                bool firstPadDown = pad.startButton.isPressed;
                bool firstMouseDown = mouse.rightButton.isPressed;
                bool firstMenu = menuPaused;
                while (!visible() && Time.realtimeSinceStartupAsDouble-start<5)
                {
                    yield return null;
                    yield return end;
                }
                bool hit=visible();
                samples.Add(new {action,hit,ms=(Time.realtimeSinceStartupAsDouble-start)*1000,
                    frames=Time.frameCount-first,utcMs,startTick,tick=view.Tick,ping=LanGuest?.HostPingMilliseconds,
                    firstPadDown,firstMouseDown,firstMenu,focus=localInputFocused,
                    orderMs,mainUpdateMs=lastMainUpdateMs,frameMs=Time.unscaledDeltaTime*1000});
                File.WriteAllText(LanEvidencePath(role+"-input.json"),JsonConvert.SerializeObject(samples));
                if (!hit) throw new InvalidOperationException($"No visible {action}: tick={view.Tick}, menu={menuPaused}, paused={paused}, focus={localInputFocused}, seat={localBinding.DeviceId}, world={input.WorldInputEnabled}, command={input.CommandInputEnabled}, selection={selection.Count}, pulse={orderInputPulse?.Kind}, draw={orderMarkerLayer.InputPulseDrawFrame}");
            }
            BindPad(true);
            yield return null;
            for (int sample = 0; sample < 12; sample++)
            {
                yield return Observe("menu", () => InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.Start)),
                    () => modal.resolvedStyle.display == DisplayStyle.Flex && resumeButton.worldBound.width > 0);
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return Settle(() => !pad.startButton.isPressed, "Start release");
                menuNavigation.ActivateElement(resumeButton);
                yield return Settle(() => !MenuOwnsInput && modal.resolvedStyle.display == DisplayStyle.None, "Resume");
            }
            ToggleMap();
            yield return null;
            yield return end;
            for (int sample = 0; sample < 12; sample++)
            {
                Vector2 before = default;
                float direction = sample % 2 == 0 ? 1 : -1;
                yield return Observe("cursor", () => InputSystem.QueueStateEvent(pad, new GamepadState {leftStick=new Vector2(direction,0)}),
                    () => battleCursorVisual.resolvedStyle.display == DisplayStyle.Flex &&
                        Vector2.Distance(before, battleCursorVisual.worldBound.position) > .5f,
                    () => before = battleCursorVisual.worldBound.position);
                InputSystem.QueueStateEvent(pad,new GamepadState());
                yield return Settle(() => pad.leftStick.ReadValue().sqrMagnitude == 0, "stick neutral");
            }
            CloseMap();
            BindPad(false);
            mouse.MakeCurrent();
            keyboard.MakeCurrent();
            input.enabled = true;
            input.AssignedKeyboard = keyboard;
            input.AssignedMouse = mouse;
            input.SetFocus(true);
            root.Focus();
            // The compact map replaces the tactical overlay on the next layout pass.
            yield return null;
            yield return end;
            var scout = view.Entities.First(e => e.Owner == view.Owner && e.Kind == PlayableEntityKind.Explorer);
            SetPadSelection(new[]{scout.Id});
            long firstOrderSequence = sequence + 1;
            Vector2[] FieldTargets()
            {
                var rect = cameraView.pixelRect;
                return (from y in Enumerable.Range(3, 6) from x in Enumerable.Range(2, 8)
                    let point = new Vector2(rect.xMin + rect.width * x / 12, rect.yMin + rect.height * y / 12)
                    where !OverUi(point) && MapAt(point) == 0 && Pick(point, false) == 0
                    let ground = Ground(point)
                    where view.Vision.IsVisible(ground) && profile.AuthoredMap.SupportsFootprint(ground, profile.ExplorerCollisionRadius)
                    where view.Entities.All(e => PointDistance(e.Position, ground) > 3)
                    orderby Vector2.Distance(point, rect.center)
                    select point).ToArray();
            }

            void MouseAt(Vector2 point, bool down = false)
            {
                mouse.MakeCurrent();
                keyboard.MakeCurrent();
                input.AssignedMouse = mouse;
                input.AssignedKeyboard = keyboard;
                var state = new MouseState { position = point, delta = point - mouse.position.ReadValue() };
                if (down) state = state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Right);
                InputSystem.QueueStateEvent(mouse, state);
            }

            var dispatchOrder = input.Order;
            input.Order = (point, attack, append) =>
            {
                double started = Time.realtimeSinceStartupAsDouble;
                try { dispatchOrder(point, attack, append); }
                finally { orderMs = (Time.realtimeSinceStartupAsDouble - started) * 1000; }
            };
            for (int sample = 0; sample < 12; sample++)
            {
                var pixels = FieldTargets();
                if (pixels.Length == 0) throw new InvalidOperationException("No ground target under camera.");
                var target = pixels[sample % pixels.Length];
                MouseAt(target);
                yield return Settle(() => mouse.position.ReadValue() == target && !mouse.rightButton.isPressed,
                    "mouse at order target");
                var previous = orderInputPulse;
                yield return Observe("marker", () => MouseAt(target, true), () =>
                    orderInputPulse != null && !ReferenceEquals(orderInputPulse, previous) &&
                    orderMarkerLayer.InputPulseDrawFrame == Time.frameCount);
                MouseAt(target);
                yield return Settle(() => !mouse.rightButton.isPressed, "right button release");
            }

            input.Order = dispatchOrder;
            var field = FieldTargets().First();
            var viewport = cameraView.pixelRect;
            var hud = (from y in Enumerable.Range(1, 19) from x in Enumerable.Range(1, 19)
                       let point = new Vector2(viewport.xMin + viewport.width * x / 20, viewport.yMin + viewport.height * y / 20)
                       where top.worldBound.Contains(GlobalPanelPoint(point)) && MapAt(point) == 0
                       orderby Vector2.Distance(point, field)
                       select point).First();
            MouseAt(hud);
            yield return Settle(() => mouse.position.ReadValue() == hud, "mouse above HUD");
            localInputFocused = true;
            input.SetFocus(true);
            root.Focus();
            keyboard.MakeCurrent();
            Key attackKey = PlayableKeyboardLayout.Current.Attack;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(attackKey));
            yield return Settle(() => input.AttackMode, "attack mode armed");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            for (int sample = 0; sample < 12; sample++)
            {
                yield return Observe("mouseCursor", () => MouseAt(field),
                    () => commandCursor.AttackVisible && MouseCursorVisible);
                MouseAt(hud);
                yield return Settle(() => !commandCursor.AttackVisible, "mouse returns to HUD");
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
            yield return Settle(() => !input.AttackMode, "attack mode exit");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            double motionDeadline = Time.realtimeSinceStartupAsDouble + 15;
            while (Time.realtimeSinceStartupAsDouble < motionDeadline)
            {
                var actor = view.Entities.First(unit => unit.Id == scout.Id);
                var stamp = actor.OrderStamp;
                if (stamp?.Kind == PlayableCommandKind.Move && stamp.Sequence >= firstOrderSequence &&
                    !actor.Position.Equals(scout.Position) && (actor.Moving || actor.Completion?.Order.Sequence == stamp.Sequence))
                {
                    File.WriteAllText(LanEvidencePath(role + "-order-motion.json"), JsonConvert.SerializeObject(new {
                        actor.Id, stamp.Sequence, stamp.Tick, observedTick = view.Tick, actor.Moving,
                        before = scout.Position, after = actor.Position, arrived = actor.Completion?.Order.Sequence == stamp.Sequence
                    }));
                    yield break;
                }
                yield return null;
            }
            throw new InvalidOperationException("No authoritative scout motion observed after a measured order.");
        }
    }
}
#endif
