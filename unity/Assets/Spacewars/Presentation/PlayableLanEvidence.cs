#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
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
        private string lanEvidence;
        private bool lanRouteComparison, lanHostRouteSearch, lanAirWitness, lanInternetEvidence;
        private void StartLanEvidence(string[] args)
        {
            int flag = Array.IndexOf(args, "-lanEvidence");
            if (flag < 0) return;
            lanInternetEvidence = args.Contains("-lanInternetEvidence");
            lanRouteComparison = Array.IndexOf(args, "-lanRouteComparison") >= 0;
            lanHostRouteSearch = Array.IndexOf(args, "-lanHostRouteSearch") >= 0;
            lanAirWitness = Array.IndexOf(args, "-lanAirWitness") >= 0;
            string role = args[flag + 1];
            bool host = role.StartsWith("host", StringComparison.Ordinal);
            bool two = role.EndsWith("-two", StringComparison.Ordinal);
            bool recovery = args.Contains("-lanInternetRecovery");
            lanEvidence = Path.GetFullPath(args[flag + 2]);
            Directory.CreateDirectory(lanEvidence);
            StartCoroutine(LoadingPreparation.Run(RunLanEvidence(host, two, recovery ? role : null), error =>
            {
                File.WriteAllText(LanEvidencePath(recovery ? role + "-failure.txt" : host ? "host-failure.txt" : "guest-failure.txt"), error.ToString());
                Debug.LogException(error);
                runtime?.RequestStop();
                Application.Quit(1);
            }));
        }

        private IEnumerator RunSpectatorEvidence(bool host, Func<Func<bool>,string,IEnumerator> wait, Action<string> click)
        {
            click("main-network");
            yield return null;
            var title = "Зрители " + new DirectoryInfo(lanEvidence).Name;
            bool hostObserves = Environment.GetCommandLineArgs().Contains("-lanHostObserves");
            lanName.value = host ? "Орион" : "Вега";
            if (host)
            {
                click("lan-create");
                lanRoomName.value = title;
                click("lan-open-room");
                lanMapChoice.value = MossLobbyName;
                if (hostObserves)
                {
                    var organizer = lanHost.Room.Roster.Single(row => row.LocalControl == 0);
                    string roleField = "lan-team-" + organizer.Id;
                    yield return wait(() => root.Q<DropdownField>(roleField) != null, "organizer role control");
                    root.Q<DropdownField>(roleField).value = "Зритель";
                    yield return wait(() => lanHost.LocalSpectator, "host selected spectator team");
                }
                while (lanHost.Setup.Participants.Count < lanHost.Capacity) click("lan-add-bot");
                File.WriteAllBytes(LanEvidencePath("host-listing.json"), lanHost.ListingForEvidence);
                yield return wait(() => lanHost.Room.Roster.Length == lanHost.Capacity + (hostObserves ? 2 : 1), "viewer in full room");
                yield return wait(() => File.Exists(LanEvidencePath("guest-room-ready")), "observer room visible");
                click("lan-start");
                yield return wait(() => !preparing && view?.Tick > 0 && spectatorMode == hostObserves, "host running");
                yield return wait(() => File.Exists(LanEvidencePath("guest-checked")), "observer HUD");
                File.WriteAllText(LanEvidencePath("host-checked"), $"{profile.ProfileId} r{profile.Revision}, tick {view.Tick}");
            }
            else
            {
                yield return wait(() => lanKnown.Values.Any(item => item.Room.Name == title && item.Room.SpectatorSpace && item.Room.Free == 0), "full LAN room");
                var listing = lanKnown.Values.Single(item => item.Room.Name == title);
                menuNavigation.Focus(lanRooms.Q<Button>("lan-join-" + listing.Room.RoomId));
                click("lan-join-selected");
                yield return wait(() => lanGuest?.Room?.Roster.Last().Player.Team == 0 && lanRosterRows?.childCount > 0, "observer roster");
                ScreenCapture.CaptureScreenshot(LanEvidencePath("room.png"));
                yield return null;
                File.WriteAllText(LanEvidencePath("guest-room-ready"), "ready");
                yield return wait(() => !preparing && !inLobby && spectatorMode && spectatorFrame?.Overview.Tick > 0, "live overview");
                var player = spectatorFrame.Players.First();
                yield return wait(() => root.Q<Button>("spectator-player-" + player.OwnerId) != null, "spectator table");
                ScreenCapture.CaptureScreenshot(LanEvidencePath("overview.png"));
                yield return null;
                click("spectator-player-" + player.OwnerId);
                yield return wait(() => spectatorPerspective == player.Owner && view?.Owner == player.Owner, "selected perspective");
                // Selection updates the snapshot immediately. Give the normal presentation loop
                // a frame to render that snapshot before recording the visual witness.
                yield return null;
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(LanEvidencePath("perspective.png"));
                yield return null;
                SetLanLocalMenu(true);
                yield return wait(() => lanManualPause?.resolvedStyle.display == DisplayStyle.Flex, "manual pause action");
                click("lan-manual-pause");
                yield return wait(() => LanPauseStatus?.Author == "Вега" && !LanPauseStatus.AuthorColor.HasValue, "observer pause");
                click("lan-resume-match");
                yield return wait(() => !paused && LanPauseStatus?.Author == null, "observer resumed");
                File.WriteAllText(LanEvidencePath("guest-checked"), $"{profile.ProfileId} r{profile.Revision}, tick {view.Tick}, {view.OwnerId}");
                yield return wait(() => File.Exists(LanEvidencePath("host-checked")), "host result");
            }
            Application.Quit();
        }

        private IEnumerator RunLanEvidence(bool host, bool two, string recoveryRole)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 150;
            IEnumerator Wait(Func<bool> condition, string step)
            {
                while (!condition() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                if (!condition()) throw new InvalidOperationException("LAN witness timeout: " + step + " · " + lanStatus?.text);
            }
            void Click(string name)
            {
                var button = root.Q<Button>(name);
                if (button == null || !button.enabledInHierarchy || !button.visible)
                    throw new InvalidOperationException("Missing or disabled LAN action " + name);
                menuNavigation.ActivateElement(button);
            }
            yield return Wait(() => !initializingMenu && nativeMainMenu?.ScreenRoot != null, "main menu");
            if (NetworkLoadRequested)
            {
                yield return RunNetworkLoad(Wait, Click);
                yield break;
            }
            if (recoveryRole != null)
            {
                yield return RunInternetRecoveryEvidence(recoveryRole, Wait, Click);
                yield break;
            }
            if (Environment.GetCommandLineArgs().Contains("-lanSpectatorWitness"))
            {
                yield return RunSpectatorEvidence(host, Wait, Click);
                yield break;
            }
            bool menuWitness = Environment.GetCommandLineArgs().Contains("-lanMenuWitness");
            string roomName = lanInternetEvidence ? "Spacewars Internet QA" : "Spacewars LAN QA";
            bool motionWitness = int.TryParse(Environment.GetEnvironmentVariable("SPACEWARS_LAN_QA_PROXY_PORT"), out int proxyPort);
            if (motionWitness) roomName += " " + proxyPort;
            var assignedPad = two ? InputSystem.AddDevice<Gamepad>() : null;
            Button AddAssignedPad() => lanJoin;
            void TapRoomPad(Gamepad pad, GamepadButton key)
            {
                pad.MakeCurrent();
                localInputFocused = true;
                void State(GamepadState state)
                {
                    InputSystem.QueueStateEvent(pad,state);
                    InputSystem.Update();
                    menuNavigation.Tick();
                    PollLobbyControllers();
                }
                State(new GamepadState());State(new GamepadState().WithButton(key));State(new GamepadState());
            }
            void PickRoomMap(Gamepad pad,string key)
            {
                var name = LanMaps.First(map => map.Key == key).Name;
                int delta = lanMapChoice.choices.IndexOf(name) - lanMapChoice.index;
                lanMapChoice.Focus();
                TapRoomPad(pad,GamepadButton.South);
                if (menuNavigation.Scope?.name != "menu-dropdown-overlay")
                    throw new InvalidOperationException("Controller did not open map selection");
                for (int i=0; i<Math.Abs(delta); i++)
                    TapRoomPad(pad,delta>0 ? GamepadButton.DpadDown : GamepadButton.DpadUp);
                TapRoomPad(pad,GamepadButton.South);
                if(lanMapChoice.value!=name) throw new InvalidOperationException("Controller selected the wrong map: "+lanMapChoice.value);
            }
            Gamepad witnessPad = menuWitness ? InputSystem.AddDevice<Gamepad>() : null;
            if (menuWitness) InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            Click("main-network");
            yield return null;
            if (lanInternetEvidence)
            {
                Click("lan-mode-internet");
                yield return Wait(() => internetReady, "Internet directory reached");
            }
            lanName.value = host ? "Орион" : "Вега";
            if (host)
            {
                Click("lan-create");
                lanRoomName.value = roomName;
                Click("lan-open-room");
                if (lanHost != null) lanMapChoice.value = MossLobbyName;
                if (lanHost == null) throw new InvalidOperationException(lanStatus.text);
                lanHost.HostRouteSearchForEvidence = lanRouteComparison && lanHostRouteSearch;
                yield return Wait(() => lanHost.Published, "room published");
                if (motionWitness)
                {
                    var listing = LanEvidencePath("host-listing");
                    File.WriteAllBytes(listing + ".tmp", lanHost.ListingForEvidence);
                    File.Move(listing + ".tmp", listing);
                }
                int routeBytes = 0, airRouteBytes = 0;
                using var frames = new StreamWriter(LanEvidencePath("host-positions.csv")) { AutoFlush = true };
                using var routeEvents = new StreamWriter(LanEvidencePath("host-route-events.csv")) { AutoFlush = true };
                routeEvents.WriteLine("event,seconds,request,unit,part,last");
                lanHost.RoutePartAcceptedForEvidence = part =>
                {
                    int bytes = LanPacket.Encode(LanMessage.RoutePart, part).Length;
                    if (part.Binding.Request < 0) airRouteBytes += bytes;
                    else routeBytes += bytes;
                    routeEvents.WriteLine(FormattableString.Invariant(
                        $"accept,{Time.realtimeSinceStartupAsDouble:R},{part.Binding.Request},{part.Binding.Unit},{part.Number},{part.Last}"));
                };
                lanHost.PacketSentForEvidence = (kind, data) =>
                {
                    if (kind == LanMessage.Start) File.WriteAllBytes(LanEvidencePath("host-start.packet"), data);
                    if (kind == LanMessage.RouteOffer)
                    {
                        var binding = LanPacket.Decode<LanRouteBinding>(data);
                        routeEvents.WriteLine(FormattableString.Invariant(
                            $"offer,{Time.realtimeSinceStartupAsDouble:R},{binding.Request},{binding.Unit},0,False"));
                    }
                    if (kind is not (LanMessage.Frame or LanMessage.FrameBundle)) return;
                    if (!File.Exists(LanEvidencePath("host-first-frame.packet")))
                        File.WriteAllBytes(LanEvidencePath("host-first-frame.packet"), data);
                    var rows = kind == LanMessage.Frame ? new[]{LanPacket.Decode<LanOwnerFrame>(data)} :
                        LanPacket.Decode<LanFrameBundle>(data).Views;
                    foreach (var row in rows)
                        foreach (var entity in row.Entities.Where(e => e.Owner == row.Owner))
                        {
                            frames.WriteLine(FormattableString.Invariant($"{row.Tick},{entity.Id},{entity.Position.X:R},{entity.Position.Z:R}"));
                            if (!motionWitness || row.Motion == null || !row.Motion.TryGetValue(entity.Id, out var samples)) continue;
                            int stride = LanMotionHistory.Stride(entity.Kind);
                            for (int i = 0; i < samples.Length; i += stride)
                                frames.WriteLine(FormattableString.Invariant($"{row.Tick - 1 - i / stride},{entity.Id},{samples[i]:R},{samples[i + 1]:R}"));
                        }
                };
                if (two)
                {
                    yield return Wait(() => AddAssignedPad()?.enabledInHierarchy == true, "host assigned pad");
                    TapRoomPad(assignedPad, GamepadButton.North);
                    yield return Wait(() => lanHost.Setup.Participants.Count == 4, "2+2 roster");
                    var seat = lanHost.Room.Roster.Single(row => row.LocalControl == 1);
                    if (!lanPads.TryGetValue(1, out var bound) || !ReferenceEquals(bound, assignedPad))
                        throw new InvalidOperationException("The fixture did not assign its own synthetic controller.");
                    var spare = InputSystem.AddDevice<Gamepad>();
                    if (spare.description.serial != assignedPad.description.serial ||
                        PadNameKey(assignedPad, 1) == PadNameKey(spare, 2))
                        throw new InvalidOperationException("Controller fixture must exercise independent assignments without serials.");
                    InputSystem.RemoveDevice(assignedPad);
                    File.WriteAllText(LanEvidencePath("host-pad-change.txt"),
                        $"bound={bound.deviceId}/{bound.added} spare={spare.deviceId}/{spare.added} listed={string.Join(",", Gamepad.all.Select(pad => pad.deviceId))}");
                    yield return Wait(() => root.Q<DropdownField>("lan-pad-rebind-1")?.enabledInHierarchy == true,
                        "explicit reassignment for indistinguishable gamepad");
                    var rebind = root.Q<DropdownField>("lan-pad-rebind-1");
                    rebind.index = 1 + Array.IndexOf((Gamepad[])rebind.userData, spare);
                    yield return Wait(() => root.Q<Button>("lan-start")?.enabledInHierarchy == true, "matching local controller required");
                    if (lanPads[1] != spare || lanHost.Room.Roster.Single(row => row.LocalControl == 1).Id != seat.Id)
                        throw new InvalidOperationException("The reassigned controller must retain authority membership.");
                    File.WriteAllText(LanEvidencePath("host-pad-rebind.txt"),
                        "PASS two indistinguishable synthetic controllers use independent assignments; replacement retains the same room seat.");
                }
                else
                {
                    yield return Wait(() => lanHost.Setup.Participants.Count == 2, "guest in lobby");
                    if (!Environment.GetCommandLineArgs().Contains("-lanDuelSurrender"))
                    {
                        if(menuWitness)TapRoomPad(witnessPad,GamepadButton.West);
                        else Click("lan-add-bot");
                    }
                    if (menuWitness)
                    {
                        lanRoomMessage.value = "Готовы к старту?";
                        menuNavigation.UseKeyboardMouse();
                        lanRoomMessage.Focus();
                        menuNavigation.Activate();
                        using (var enter = KeyDownEvent.GetPooled(new Event { type = EventType.KeyDown, keyCode = KeyCode.Return }))
                        {
                            enter.target = lanRoomMessage;
                            lanRoomMessage.SendEvent(enter);
                        }
                        yield return Wait(() => lanRoomChat.text.Contains("Готовы к старту?"), "room chat displayed");
                        if (!lanRoomChat.text.Contains(ChatLineText("Орион", "Готовы к старту?", RoomAuthorPaint("Орион"))))
                            throw new InvalidOperationException("Wrong host chat author or color");
                        var mode = lanModeSlot.Q<Button>("lobby-match-mode");
                        bool previous = lanHost.Setup.Domination;
                        mode.Focus();
                        TapRoomPad(witnessPad,GamepadButton.South);
                        yield return Wait(() => lanHost.Setup.Domination != previous, "controller switches match mode");
                        yield return Wait(() => File.Exists(LanEvidencePath("guest-room.png")), "guest saw chat and selected mode");
                        if (Environment.GetCommandLineArgs().Contains("-lanChatOverflow"))
                            yield return CheckRoomChatClip();
                        PickRoomMap(witnessPad,"foundry");
                        yield return Wait(() => File.Exists(LanEvidencePath("guest-map")), "guest received selected map");
                        PickRoomMap(witnessPad,"moss");
                        yield return Wait(() => lanRosterMap == "moss", "restore map for match");
                    }
                }
                yield return null;
                if (menuWitness) VerifyLanScreenColumn(lanHost.Room);
                ScreenCapture.CaptureScreenshot(LanEvidencePath("host-room.png"));
                yield return null;
                if(menuWitness)TapRoomPad(witnessPad,GamepadButton.Start);else Click("lan-start");
                yield return Wait(() => !preparing && !inLobby && runtime?.Latest?.Tick > 0, "threaded host started");
                if (menuWitness)
                {
                    if (matchSetup.Domination) throw new InvalidOperationException("Host started with wrong match mode");
                    if (Environment.GetCommandLineArgs().Contains("-lanSurrenderWitness"))
                        yield return VerifyLanSurrender("host", Wait, Click);
                    else yield return VerifyLanMenuHost(Wait, Click);
                    Application.Quit();
                    yield break;
                }
                if (two) VerifyLanTestViewports();
                else
                {
                    var botView = runtime.OfflineFrame.Views.Values.Single(v => v.OwnerId == "foundry-3");
                    var bot = botView.Entities.First(e => e.Owner == botView.Owner && e.Kind == PlayableEntityKind.Explorer);
                    yield return Wait(() => runtime.OfflineFrame.Views[botView.OwnerId].Entities.Any(e =>
                        e.Id == bot.Id && PointDistance(e.Position, bot.Position) > .25), "bot moved in threaded host");
                }
                yield return Wait(() => File.Exists(LanEvidencePath("guest-result.json")), "guest motion confirmed");
                File.WriteAllText(LanEvidencePath("host-result.json"), new JObject
                {
                    ["profile"] = profile.ProfileId + "@" + profile.Revision, ["map"] = profile.AuthoredMap.Id,
                    ["seed"] = runtime.Latest.Seed, ["botMoved"] = !two, ["localViewports"] = localPresentations.Count, ["tick"] = runtime.Latest.Tick,
                    ["logging"] = TestMatchLogSession.CurrentDirectory,
                    ["registeredGuestRoutes"] = lanHost.RegisteredGuestRoutes,
                    ["guestRouteFallbacks"] = lanHost.GuestRouteFallbacks, ["guestRouteBytes"] = routeBytes,
                    ["installedGuestAirSections"] = lanHost.InstalledGuestAirSections,
                    ["guestAirRouteFallbacks"] = lanHost.GuestAirRouteFallbacks, ["guestAirRouteBytes"] = airRouteBytes,
                    ["hostRouteSearch"] = lanHost.HostRouteSearchForEvidence,
                    ["transport"] = lanHost.TransportPaths, ["sentBytes"] = lanHost.TransportSentBytes,
                    ["receivedBytes"] = lanHost.TransportReceivedBytes
                }.ToString());
                runtime.RequestStop();
                yield return Wait(() => runtime.IsStopped, "authority stopped");
                if (PerformanceProfile.Enabled)
                {
                    yield return Wait(() => routeService.StopDiagnosticWorker(), "route worker timing flushed");
                    PerformanceProfile.Flush();
                }
                Application.Quit();
                yield break;
            }

            if (motionWitness)
            {
                // The jitter fixture owns both processes. Use the host's normal listing
                // to reach its real TCP listener without depending on OS multicast policy.
                var path = LanEvidencePath("host-listing");
                yield return Wait(() => File.Exists(path), "local host listing");
                var room = LanJson.Read<LanAnnouncement>(LanPacket.Text(File.ReadAllBytes(path)));
                File.WriteAllText(LanEvidencePath("host-port"), room.Port.ToString());
                JoinLanRoom(room, new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, proxyPort));
            }
            else
            {
                yield return Wait(() => lanKnown.Values.Any(x => x.Room.Name == roomName), lanInternetEvidence ? "room discovered via Internet directory" : "room discovered over UDP");
                var discovered = lanKnown.Values.Single(x => x.Room.Name == roomName);
                ScreenCapture.CaptureScreenshot(LanEvidencePath("guest-catalog.png"));
                yield return null;
                menuNavigation.Focus(lanRooms.Q<Button>("lan-join-" + discovered.Room.RoomId));
                Click("lan-join-selected");
            }
            if (menuWitness)
            {
                int expectedSeats = Environment.GetCommandLineArgs().Contains("-lanDuelSurrender") ? 2 : 3;
                yield return Wait(() => lanGuest?.Room?.Roster.Length == expectedSeats && lanPreviewTexture != null, "guest roster and map");
                yield return null;
                if (Environment.GetCommandLineArgs().Contains("-lanMenuWitnessSplit"))
                {
                    yield return Wait(() => lanJoin.enabledInHierarchy, "guest pad available");
                    TapRoomPad(witnessPad,GamepadButton.North);
                    yield return Wait(() => lanGuest.Room.Roster.Any(row => row.LocalControl == 1), "guest pad joined");
                }
                if (lanMapChoice.enabledInHierarchy || lanAddBot.enabledInHierarchy || lanStart.enabledInHierarchy || lanModeSlot.Q<Button>().enabledInHierarchy) throw new InvalidOperationException("Guest can change the host map");
                var own = lanGuest.Room.Roster.Single(seat => seat.LocalControl == 0);
                var trigger = root.Q<Button>("lan-color-trigger-" + own.Id);
                trigger.Focus();
                TapRoomPad(witnessPad,GamepadButton.South);
                int next = Enumerable.Range(0, NativeLobbyConfiguration.ColorHex.Length)
                    .First(i => lanGuest.Room.Roster.All(row => row.Player.Color != i));
                root.Q<Button>("lobby-color-option-"+next).Focus();
                TapRoomPad(witnessPad,GamepadButton.South);
                yield return Wait(() => lanGuest.Room.Roster.Single(seat => seat.Id == own.Id).Player.Color == next, "guest color confirmed");
                yield return Wait(() => !lanGuest.Room.Domination && lanRoomChat.text.Contains("Готовы к старту?"), "host mode and chat on guest");
                lanRoomMessage.value = "Готовы!";
                lanRoomMessage.Focus();
                TapRoomPad(witnessPad,GamepadButton.South);
                menuNavigation.Scope.Query<Button>().ToList().Single(button => button.text == "Готово").Focus();
                TapRoomPad(witnessPad,GamepadButton.South);
                yield return Wait(() => lanRoomChat.text.Contains("Готовы!"), "room message sent by controller");
                if (!lanRoomChat.text.Contains(ChatLineText("Вега", "Готовы!", RoomAuthorPaint("Вега"))))
                    throw new InvalidOperationException("Wrong guest chat author or color");
                if (Environment.GetCommandLineArgs().Contains("-lanMenuWitnessSplit"))
                {
                    int seat = lanGuest.Room.Roster.Single(row=>row.LocalControl==1).Id;
                    root.Q<Button>("lan-screen-"+seat).Focus();
                    TapRoomPad(witnessPad,GamepadButton.South);
                    root.Q<Button>("lobby-screen-option-0").Focus();
                    TapRoomPad(witnessPad,GamepadButton.South);
                    if(lanScreenSlots[1]!=0 || lanScreenSlots[0]!=1)throw new InvalidOperationException("Local screens did not swap");
                }
                yield return null;
                if (Environment.GetCommandLineArgs().Contains("-lanChatOverflow"))
                {
                    for (int i = 1; i <= 20; i++)
                    {
                        lanRoomMessage.value = $"Сообщение {i}. Проверяем связь перед стартом. Все игроки видят сообщения комнаты и могут ответить в нижней строке.";
                        SendLanRoomChat();
                    }
                    yield return CheckRoomChatClip();
                }
                VerifyLanScreenColumn(lanGuest.Room);
                ScreenCapture.CaptureScreenshot(LanEvidencePath("guest-room.png"));
                yield return Wait(() => lanRosterMap == "foundry" && lanPreviewTexture != null, "remote map preview");
                File.WriteAllText(LanEvidencePath("guest-map"), lanRosterMap);
                yield return Wait(() => !inLobby && !preparing && view?.Tick > 0, "guest match");
                if (Environment.GetCommandLineArgs().Contains("-lanSurrenderWitness"))
                    yield return VerifyLanSurrender("guest", Wait, Click);
                else yield return VerifyLanMenuGuest(Wait, Click);
                Application.Quit();
                yield break;
            }
            if (two)
            {
                yield return Wait(() => AddAssignedPad()?.enabledInHierarchy == true, "guest assigned pad");
                TapRoomPad(assignedPad, GamepadButton.North);
            }
            yield return Wait(() => !inLobby && !preparing && !paused && view?.Tick > 0, "guest presented host frame");
            if (lanInternetEvidence)
            {
                var args = Environment.GetCommandLineArgs();
                string expected = args.Contains("-internetForceRelay") || args.Contains("-internetExpectRelay") ? "relay" : "direct";
                if (LanGuest.TransportPath != expected)
                    throw new InvalidOperationException($"Expected {expected} connection, got {LanGuest.TransportPath}.");
                ScreenCapture.CaptureScreenshot(LanEvidencePath("guest-match.png"));
            }
            if (runtime != null) throw new InvalidOperationException("Guest created an authority runtime.");
            if (two)
            {
                VerifyLanTestViewports();
                ScreenCapture.CaptureScreenshot(LanEvidencePath("guest-viewports.png"));
                File.WriteAllText(LanEvidencePath("guest-viewport-owners.txt"), string.Join("\n", localPresentations.Select(seat => seat.view.OwnerId)));
                yield return null;
            }
            var scout = view.Entities.Single(e => e.Owner == view.Owner && e.Kind == PlayableEntityKind.Explorer);
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            keyboard.MakeCurrent();
            mouse.MakeCurrent();
            input.AssignedKeyboard = keyboard;
            input.AssignedMouse = mouse;
            input.SetFocus(true);
            localInputFocused = true;
            root.Focus();
            NavPoint routeTarget = default;
            LanGuest.CommandSentForEvidence = command =>
            {
                if (command.Kind != PlayableCommandKind.Move || !command.EntityIds.Contains(scout.Id)) return;
                routeTarget = command.Target;
                if (lanRouteComparison)
                    File.WriteAllText(LanEvidencePath("guest-issued-target.txt"),
                        FormattableString.Invariant($"{scout.Id},{scout.Position.X:R},{scout.Position.Z:R},{routeTarget.X:R},{routeTarget.Z:R}"));
            };
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F2));
            InputSystem.Update();
            input.Poll();
            if (!selection.Contains(scout.Id)) throw new InvalidOperationException("Guest F2 did not select its scout.");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            if (motionWitness)
            {
                var before = cameraView.transform.position;
                var tick = view.Tick;
                input.Pan(Vector2.right);
                if (cameraView.transform.position == before || view.Tick != tick)
                    throw new InvalidOperationException("Camera failed to pan on the input frame.");
                input.Pan(Vector2.left);
            }
            double issuedAt;
            if (lanRouteComparison)
            {
                // The same start and destination isolate the routing choice from
                // the two windows' independent camera interpolation.
                var target = new NavPoint(43.5, 29.5);
                double horizon = LanRouteProgress.HorizonSeconds * PlayableUnitRules.Speed(profile, scout);
                double radius = PlayableUnitRules.Radius(profile, scout.Kind);
                if (!scout.Location.HasValue || PointDistance(scout.Position, target) <= horizon ||
                    !profile.AuthoredMap.TryTraverse(scout.Location.Value, target, radius, out var location))
                    throw new InvalidOperationException("The matched route must traverse the map and span multiple parts.");
                issuedAt = Time.realtimeSinceStartupAsDouble;
                Submit(PlayableCommandKind.Move, target: target, location: location);
            }
            else
            {
                var cameraRect = cameraView.pixelRect;
                var pixels = from x in Enumerable.Range(1, 11)
                             from y in Enumerable.Range(2, 8)
                             let pixel = new Vector2(cameraRect.xMin + cameraRect.width * x / 12f,
                                 cameraRect.yMin + cameraRect.height * y / 11f)
                             where !OverUi(pixel) && MapAt(pixel) == 0 && Pick(pixel, false) == 0
                             let ground = Ground(pixel)
                             let distance = PointDistance(scout.Position, ground)
                             where distance > 4 && distance < 18 && view.Vision.IsVisible(ground)
                             orderby Math.Abs(distance - 11)
                             select (Vector2?)pixel;
                var destination = pixels.FirstOrDefault() ??
                    throw new InvalidOperationException("No visible ground target inside the guest viewport.");
                InputSystem.QueueStateEvent(mouse, new MouseState { position = destination });
                InputSystem.Update();
                input.Poll();
                var order = input.Order;
                bool dispatched = false;
                input.Order = (point, attack, append) =>
                {
                    dispatched = true;
                    order(point, attack, append);
                };
                issuedAt = Time.realtimeSinceStartupAsDouble;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = destination }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Right));
                InputSystem.Update();
                input.Poll();
                input.Order = order;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = destination });
                InputSystem.Update();
                input.Poll();
                if (!dispatched) throw new InvalidOperationException("Guest right button did not enter the normal order path.");
            }
            if (motionWitness && orderInputPulse?.Kind != PlayableCommandKind.Move)
                throw new InvalidOperationException("Missing local order marker on the input frame.");
            yield return Wait(() => lanLastAppliedReceipt > 0 && view.Entities.Any(e =>
                e.Id == scout.Id && PointDistance(e.Position, scout.Position) > .5), "guest command applied and unit moved");
            var moved = view.Entities.Single(e => e.Id == scout.Id);
            long observedTick = view.Tick;
            double firstMotionMs = 1000 * (Time.realtimeSinceStartupAsDouble - issuedAt);
            if (motionWitness)
            {
                using var samples = new StreamWriter(LanEvidencePath("guest-motion.csv"));
                samples.WriteLine("time,tick,displayTick,x,z");
                double until = Time.realtimeSinceStartupAsDouble + 4;
                int betweenPackets = 0;
                long lastTick = -1;
                Vector3 lastPosition = default;
                while (Time.realtimeSinceStartupAsDouble < until)
                {
                    var position = world.Actors[scout.Id].Root.position;
                    if (view.Tick == lastTick && (position - lastPosition).sqrMagnitude > 1e-8f) betweenPackets++;
                    samples.WriteLine(FormattableString.Invariant($"{Time.realtimeSinceStartupAsDouble:R},{view.Tick},{networkMotion.DisplayTick:R},{position.x:R},{position.z:R}"));
                    lastPosition = position;
                    lastTick = view.Tick;
                    yield return null;
                }
                if (betweenPackets < 2 || routeTarget.Equals(default(NavPoint)))
                    throw new InvalidOperationException($"Guest movement between packets: {betweenPackets}, command target: {routeTarget}");
            }
            int waitingSamples = 0;
            long sampledTick = -1;
            if (lanRouteComparison)
            {
                yield return Wait(() =>
                {
                    var unit = view.Entities.Single(e => e.Id == scout.Id);
                    if (view.Tick != sampledTick && unit.NavigationOutcome == NavigationOutcome.Waiting) waitingSamples++;
                    sampledTick = view.Tick;
                    return unit.NavigationOutcome == NavigationOutcome.Arrived &&
                        PointDistance(unit.Position, routeTarget) <= profile.Navigation.ArrivalTolerance;
                }, "guest reached the original destination");
            }
            double arrivalMs = 1000 * (Time.realtimeSinceStartupAsDouble - issuedAt);
            var terminal = view.Entities.Single(e => e.Id == scout.Id).Position;
            ScreenCapture.CaptureScreenshot(LanEvidencePath("guest-match.png"));
            yield return null;
            long groundArrivalTick = view.Tick, groundReceiptTick = lanLastAppliedReceipt;
            if (lanAirWitness) yield return RunLanAirEvidence(Wait);
            File.WriteAllText(LanEvidencePath("guest-result.json"), new JObject
            {
                ["profile"] = profile.ProfileId + "@" + profile.Revision, ["map"] = profile.AuthoredMap.Id,
                ["tick"] = observedTick, ["receiptTick"] = groundReceiptTick, ["unit"] = scout.Id,
                ["fromX"] = scout.Position.X, ["fromZ"] = scout.Position.Z, ["x"] = moved.Position.X, ["z"] = moved.Position.Z,
                ["authorityRuntime"] = runtime != null, ["localViewports"] = localPresentations.Count,
                ["goalX"] = routeTarget.X, ["goalZ"] = routeTarget.Z, ["arrivalTick"] = groundArrivalTick,
                ["arrivalX"] = terminal.X, ["arrivalZ"] = terminal.Z, ["waitingSamples"] = waitingSamples,
                ["firstMotionMs"] = firstMotionMs, ["arrivalMs"] = arrivalMs,
                ["transport"] = LanGuest.TransportPath, ["sentBytes"] = LanGuest.TransportSentBytes,
                ["receivedBytes"] = LanGuest.TransportReceivedBytes
            }.ToString());
            yield return Wait(() => File.Exists(LanEvidencePath("host-result.json")), "host confirmed AI and matching packet");
            Application.Quit();
        }

        private IEnumerator RunLanAirEvidence(Func<Func<bool>, string, IEnumerator> wait)
        {
            var home = view.Buildings.Single(b => b.Owner == view.Owner && b.Kind == PlayableBuildingKind.Headquarters);
            int slot = view.Sites.Single(row => row.Site.Id == home.SiteId).Site.Slots[0].Id;
            QueueHumanIntent(new PlayableCommand(generation, 0, LocalOwnerId, PlayableCommandKind.BuildAt,
                Array.Empty<int>(), siteId: home.SiteId, slotId: slot, parentId: home.Id, buildingKind: PlayableBuildingKind.Hangar));
            PlayableBuildingSnapshot hangar = null;
            yield return wait(() => (hangar = view.Buildings.FirstOrDefault(b => b.Owner == view.Owner &&
                b.Kind == PlayableBuildingKind.Hangar && b.Phase == ConstructionPhase.Ready)) != null, "guest hangar");
            Submit(PlayableCommandKind.QueueHawk, new[]{hangar.Id});
            PlayableEntitySnapshot aircraft = null;
            yield return wait(() => (aircraft = view.Entities.FirstOrDefault(u => u.Owner == view.Owner &&
                u.Kind == PlayableEntityKind.Hawk && !u.Departing && u.Altitude > 0)) != null, "guest Hawk launched");
            var origin = aircraft.Position;
            double distance = PointDistance(origin, default);
            double length = PlayableUnitRules.Speed(profile, aircraft) * LanRouteProgress.HorizonSeconds + 6;
            if (distance < length) throw new InvalidOperationException("Air witness needs a long route from the hangar.");
            var goal = new NavPoint(origin.X * (1 - length / distance), origin.Z * (1 - length / distance));
            int unitId = aircraft.Id;
            PlayableEntitySnapshot OwnHawk() => view.Entities.Single(u => u.Id == unitId);
            LanRoutePart first = null;
            bool release = false;
            LanGuest.AllowRoutePartForEvidence = part =>
            {
                if (part.Binding.Unit != unitId) return true;
                if (part.Number > 1) return release;
                first = part;
                return true;
            };
            Submit(PlayableCommandKind.Move, new[]{unitId}, goal);
            yield return wait(() => first != null && view.Tick > 0 && !OwnHawk().Position.Equals(origin),
                "Hawk moves with only the first part sent");
            var moving = OwnHawk();
            if (first.Last || moving.Altitude <= 0 || moving.CurrentOrder?.Destination.Equals(goal) != true ||
                moving.NavigationOutcome != NavigationOutcome.Moving)
                throw new InvalidOperationException("Expected a certified air prefix executing under its assigned order.");
            long firstMotionTick = view.Tick;
            release = true;
            yield return wait(() => OwnHawk().NavigationOutcome == NavigationOutcome.Arrived &&
                PointDistance(OwnHawk().Position, goal) <= profile.Navigation.ArrivalTolerance, "Hawk reached its assigned order");
            LanGuest.AllowRoutePartForEvidence = null;
            File.WriteAllText(LanEvidencePath("guest-air-result.json"), new JObject
            {
                ["unit"] = unitId, ["request"] = first.Binding.Request, ["firstMotionTick"] = firstMotionTick,
                ["firstMotionAltitude"] = moving.Altitude, ["firstMotionX"] = moving.Position.X,
                ["firstMotionZ"] = moving.Position.Z, ["firstBoundaryX"] = first.Points.Last().Position.X,
                ["firstBoundaryZ"] = first.Points.Last().Position.Z, ["goalX"] = goal.X, ["goalZ"] = goal.Z,
                ["arrivalTick"] = view.Tick, ["arrivalX"] = OwnHawk().Position.X, ["arrivalZ"] = OwnHawk().Position.Z,
                ["arrivalAltitude"] = OwnHawk().Altitude, ["arrivalTolerance"] = profile.Navigation.ArrivalTolerance
            }.ToString());
        }

        private void VerifyLanTestViewports()
        {
            if (localPresentations.Count != 2 || localPresentations.Any(seat => !seat.cameraView.enabled) ||
                localPresentations.Select(seat => seat.view.Owner).Distinct().Count() != 2 ||
                localPresentations.Select(seat => seat.view.Team).Distinct().Count() != 2 ||
                localPresentations.Count(seat => seat.SeatUsesKeyboard) != 1 ||
                localPresentations.Any(seat => !seat.SeatUsesKeyboard && seat.SeatPad == null))
                throw new InvalidOperationException("Expected two distinct FFA owner viewports and bindings.");
        }

        private IEnumerator VerifyLanSurrender(string role, Func<Func<bool>, string, IEnumerator> wait, Action<string> click)
        {
            bool duel = Environment.GetCommandLineArgs().Contains("-lanDuelSurrender");
            bool exits = role == (Environment.GetCommandLineArgs().Contains("-hostSurrenders") ? "host" : "guest");
            File.WriteAllText(LanEvidencePath(role+"-ready"), "");
            yield return wait(() => File.Exists(LanEvidencePath("guest-ready")) && File.Exists(LanEvidencePath("host-ready")), "both in match");
            if (exits)
            {
                if (localPresentations.Count > 1)
                {
                    var second = localPresentations.Single(seat => seat != this);
                    PauseFrom(second, true);
                    yield return null;
                    click("pause-surrender");
                    click("pause-surrender");
                    yield return wait(() => ResultsVisible && personalSurrenderResult != null, "second player's surrender report");
                    if (pendingLanSurrender != second.LocalOwnerId || postMatch.Root.Q<Button>("result-menu").text != "К матчу")
                        throw new InvalidOperationException("Wrong local player or result destination");
                    click("result-menu");
                    yield return wait(() => !ResultsVisible && view.OwnerEliminated == false, "remaining local player on field");
                }
                SetLanLocalMenu(true);
                yield return null;
                if (pauseMain.resolvedStyle.display != DisplayStyle.None || finishMatch.resolvedStyle.display != DisplayStyle.None ||
                    modalCard.Q("lan-pause-catalog") != null) throw new InvalidOperationException("Competing exit in Esc menu");
                ScreenCapture.CaptureScreenshot(LanEvidencePath("esc.png"));
                yield return null;
                click("pause-surrender");
                click("pause-surrender");
                yield return wait(() => ResultsVisible && personalSurrenderResult != null, "surrender statistics");
                if (personalSurrenderResult.WinnerTeam.HasValue != duel || !personalSurrenderResult.Facts.Any(f => f.Kind == MatchFactKind.PlayerLeft))
                    throw new InvalidOperationException("Expected current stats and remaining teams");
                ScreenCapture.CaptureScreenshot(LanEvidencePath("statistics.png"));
                yield return null;
                click("result-menu");
                yield return wait(() => inLobby && root.Q<Button>("lan-create")?.enabledInHierarchy == true, "open catalog");
                ScreenCapture.CaptureScreenshot(LanEvidencePath("catalog.png"));
                File.WriteAllText(LanEvidencePath("in-catalog"), "");
                yield return wait(() => File.Exists(LanEvidencePath("survivor-playing")), "other participant continued playing");
            }
            else
            {
                yield return wait(() => File.Exists(LanEvidencePath("in-catalog")), "surrendered device at catalog");
                if (duel)
                    yield return wait(() => ResultsVisible && CurrentMatchResult?.WinnerTeam.HasValue == true, "remaining team won");
                else
                {
                    long tick = view.Tick;
                    yield return wait(() => view.Tick > tick+10 && !paused && CurrentMatchResult == null, "other player still advancing");
                }
                File.WriteAllText(LanEvidencePath("survivor-playing"), view.Tick.ToString());
                yield return wait(() => File.Exists(LanEvidencePath("exit-finished")), "departing side checked result");
            }
            if (exits) File.WriteAllText(LanEvidencePath("exit-finished"), role);
        }

        private long lanLastAppliedReceipt;
        private IEnumerator VerifyLanMenuHost(Func<Func<bool>, string, IEnumerator> wait, Action<string> click)
        {
            SetLanLocalMenu(true);
            yield return null;
            menuNavigation.ActivateElement(resumeButton);
            if (menuPaused || LanPauseStatus.Author != null) throw new InvalidOperationException("Local menu changed authority pause");
            yield return wait(() => File.Exists(LanEvidencePath("guest-playing")), "guest on field");
            SetLanLocalMenu(true);
            yield return null;
            click("lan-manual-pause");
            yield return wait(() => LanPauseStatus.Author != null && runtime.Latest.Paused, "manual freeze");
            long tick = runtime.Latest.Tick;
            yield return wait(() => SharedChat.Visible(ChatAuthorId, false, Time.unscaledTimeAsDouble)
                .Any(line => line.Text == "Связь есть"), "guest battle chat received");
            if (runtime.Latest.Tick != tick) throw new InvalidOperationException("Simulation advanced on pause");
            File.WriteAllText(LanEvidencePath("chat-received"), tick.ToString());
            yield return wait(() => lanBannerTitle.text == "Ожидание игрока" && LanPauseStatus.Waiting.First().Elapsed >= 1, "first disconnected guest");
            var guest = LanPauseStatus.Waiting.First();
            VerifyBannerPlayer("Вега", guest.FirstColor.Value);
            ScreenCapture.CaptureScreenshot(LanEvidencePath("waiting-player.png"));
            yield return wait(() => File.Exists(LanEvidencePath("guest-returned")), "guest resumed after loss");
            File.WriteAllText(LanEvidencePath("menu-pass.txt"), profile.ProfileId + "@" + profile.Revision);
            runtime.RequestStop();
            yield return wait(() => runtime.IsStopped, "host stopped");
        }

        private void VerifyLanScreenColumn(LanRoomState room)
        {
            float? column = null;
            foreach (var seat in room.Roster)
            {
                var row = lanRosterRows.Q("lan-seat-" + seat.Id);
                var button = row.Q<Button>("lan-screen-" + seat.Id);
                bool localHuman = seat.Player.Human && seat.LocalControl >= 0;
                if ((button != null && button.enabledInHierarchy) != localHuman ||
                    (row.Q<LobbyScreenIcon>() != null) != localHuman || (!localHuman && button != null))
                    throw new InvalidOperationException($"Wrong screen control for seat {seat.Id}");
                var cross = row.Q<Button>("lan-seat-remove-" + seat.Id).worldBound;
                if (cross.width <= 0 || Mathf.Abs(cross.center.y - row.worldBound.center.y) > 1 ||
                    (column.HasValue && Mathf.Abs(cross.center.x - column.Value) > 1))
                    throw new InvalidOperationException($"Misaligned remove button for seat {seat.Id}: {cross}");
                column = cross.center.x;
            }
        }

        private IEnumerator CheckRoomChatClip()
        {
            float deadline = Time.realtimeSinceStartup + 10;
            while (Time.realtimeSinceStartup < deadline)
            {
                var scroll = lanChatHistory.verticalScroller;
                var viewport = lanChatHistory.contentViewport;
                if (lanRoomChat.text.Contains("Сообщение 20.") && scroll.highValue > 10 &&
                    Mathf.Abs(scroll.value - scroll.highValue) < 1 &&
                    viewport.worldBound.yMin >= lanRosterRows.worldBound.yMax - 1 &&
                    lanRoomMessage.worldBound.yMax <= lanJoin.parent.worldBound.yMin + 1 &&
                    viewport.worldBound.yMax <= lanRoomMessage.worldBound.yMin + 1 &&
                    viewport.style.overflow.value == Overflow.Hidden)
                    yield break;
                yield return null;
            }
            throw new InvalidOperationException($"Room chat bounds: last={lanRoomChat.text.Contains("Сообщение 20.")}, " +
                $"scroll={lanChatHistory.verticalScroller.value}/{lanChatHistory.verticalScroller.highValue}, " +
                $"viewport={lanChatHistory.contentViewport.worldBound}, toolbar={lanJoin.parent.worldBound}, input={lanRoomMessage.worldBound}");
        }

        private Color RoomAuthorPaint(string name)
        {
            var player = (lanHost?.Room ?? lanGuest.Room).Roster.Single(row => row.Player.Name == name).Player;
            ColorUtility.TryParseHtmlString(NativeLobbyConfiguration.ColorHex[player.Color], out var paint);
            return paint;
        }

        private void VerifyBannerPlayer(string name,int color)
        {
            ColorUtility.TryParseHtmlString(NativeLobbyConfiguration.ColorHex[color],out var paint);
            if (lanBannerPlayer.text != name || lanBannerPlayer.style.color.value != paint ||
                !int.TryParse(lanBannerTime.text.Replace(" с",""),out int seconds) || seconds < 0)
                throw new InvalidOperationException("Incorrect pause banner identity or timer");
        }

        private IEnumerator VerifyLanMenuGuest(Func<Func<bool>, string, IEnumerator> wait, Action<string> click)
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            keyboard.MakeCurrent();
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            input.AssignedKeyboard = keyboard;
            input.SetFocus(true);
            localInputFocused = true;
            void Enter()
            {
                keyboard.MakeCurrent();
                input.AssignedKeyboard = keyboard;
                input.SetFocus(true);
                localInputFocused = true;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter));
                InputSystem.Update();
                input.Poll();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                input.Poll();
            }
            File.WriteAllText(LanEvidencePath("guest-playing"), "");
            yield return wait(() => lanBannerTitle?.text == "Пауза" && lanBannerPlayer.text == LanPauseStatus.Author && LanGuest.Frame.Paused, "pause banner");
            yield return wait(() => LanPauseStatus.Elapsed >= 1, "manual pause clock advances");
            SetLanLocalMenu(true);
            yield return null;
            if (lanManualPause.style.display.value != DisplayStyle.None || modalCard.Contains(lanResumeMatch))
                throw new InvalidOperationException("Pause controls visible in paused Esc menu");
            ScreenCapture.CaptureScreenshot(LanEvidencePath("manual-menu.png"));
            yield return null;
            menuNavigation.ActivateElement(resumeButton);
            yield return null;
            if (menuPaused || !LanGuest.Frame.Paused || input.CommandInputEnabled)
                throw new InvalidOperationException("Continue released the shared pause or enabled commands");
            VerifyBannerPlayer("Орион", LanPauseStatus.AuthorColor.Value);
            ScreenCapture.CaptureScreenshot(LanEvidencePath("manual-pause.png"));
            yield return null;
            Enter();
            if (!chatOpen) throw new InvalidOperationException("Enter failed to open paused chat");
            chatInput.value = "Связь есть";
            ScreenCapture.CaptureScreenshot(LanEvidencePath("manual-chat.png"));
            yield return null;
            Enter();
            yield return wait(() => File.Exists(LanEvidencePath("chat-received")), "chat delivered to host");
            yield return wait(() => menuNavigation.Scope == lanPauseBanner && lanResumeMatch.resolvedStyle.display == DisplayStyle.Flex, "resume on pause banner");
            click("lan-resume-match");
            yield return wait(() => !LanGuest.Frame.Paused && LanPauseStatus.Author == null, "explicit resume");
            if (Environment.GetCommandLineArgs().Contains("-lanMenuWitnessSplit"))
            {
                var second = localPresentations.Single(seat => seat != this);
                PauseFrom(second, true);
                yield return null;
                click("lan-manual-pause");
                yield return wait(() => LanPauseStatus?.Author == second.localBinding.Name, "second local player named as pause author");
                yield return wait(() => menuNavigation.Scope == lanPauseBanner, "split resume banner");
                click("lan-resume-match");
                yield return wait(() => !LanGuest.Frame.Paused && LanPauseStatus.Author == null, "release second seat pause");
                File.WriteAllText(LanEvidencePath("split-author"), second.localBinding.Name);
            }
            SetLanLocalMenu(true);
            yield return null;
            click("lan-manual-pause");
            yield return wait(() => lanBannerTitle.text == "Пауза" && LanGuest.Frame.Paused, "manual pause before loss");
            VerifyBannerPlayer(lanBannerPlayer.text,LanPauseStatus.AuthorColor.Value);
            long generationBefore = LanGuest.Start.Generation;
            LanGuest.DropLinkForTests();
            yield return wait(() => lanLeaveMatch.style.display.value == DisplayStyle.Flex, "host wait and exit");
            if (lanResumeMatch.style.display.value != DisplayStyle.None) throw new InvalidOperationException("Resume visible while waiting for host");
            yield return wait(() => LanGuest.LostSeconds >= 1, "host wait clock advances");
            var host = LanGuest.Start.Roster[LanGuest.Start.HostSeat];
            if (lanBannerTitle.text != "Ожидание хоста") throw new InvalidOperationException("Wrong lost-host title");
            VerifyBannerPlayer("Орион", host.Color);
            ScreenCapture.CaptureScreenshot(LanEvidencePath("waiting-host.png"));
            yield return wait(() => LanGuest.LostAt == null && lanBannerTitle.text == "Пауза", "automatic reconnection restores manual banner");
            click("lan-resume-match");
            yield return wait(() => !LanGuest.Frame.Paused, "release after reconnect");
            if (LanGuest.Start.Generation != generationBefore) throw new InvalidOperationException("Lost the original match");
            File.WriteAllText(LanEvidencePath("guest-returned"), generationBefore.ToString());
            yield return wait(() => File.Exists(LanEvidencePath("menu-pass.txt")), "host finished");
        }

        private string LanEvidencePath(string file) => Path.Combine(lanEvidence, file);
        private static double PointDistance(NavPoint a, NavPoint b) =>
            Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));
    }
}
#endif
