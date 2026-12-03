using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Input;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Spacewars.Input.Tests
{
    public sealed class LanGuestTacticalInputTests : InputTestFixture
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTest]
        public IEnumerator GuestOpensTabWithRemoteAllyAndSendsPadSignalWhilePaused()
        {
            const int generation = 71;
            var setup = new NativeLobbyConfiguration { MossHighland = true, NetworkRoom = true };
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(2, setup.Participants.Count - 2);
            var balance = new NativeBalanceStore(PlayableBootstrap.LoadNormalProfile(),
                Path.GetFullPath(Path.Combine(Application.dataPath, "../Temp/lan-tactical-fixture-balance.json")),
                authoring: false);
            var profile = PlayableBootstrap.ComposeLobbyProfile(balance.ReleasedProfile, setup);
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            var pad = InputSystem.AddDevice<Gamepad>();
            var scene = new GameObject("LAN guest tactical HUD");
            try
            {
                var hud = scene.AddComponent<PlayableBootstrap>();
                hud.enabled = false;
                var type = typeof(PlayableBootstrap);
                void Set(string name, object value) => type.GetField(name, Fields).SetValue(hud, value);
                T Get<T>(string name) => (T)type.GetField(name, Fields).GetValue(hud);
                void Call(string name) => type.GetMethod(name, Fields).Invoke(hud, null);
                Set("profile", profile);
                Call("CreateWorld");
                Call("CreateHud");

                using var host = new LanRoomHost("tactical-fixture", "Tactical fixture", "Moss", 4, setup);
                var listing = (LanAnnouncement)typeof(LanRoomHost).GetField("announcement", Fields).GetValue(host);
                using var guest = new LanRoomGuest(new IPEndPoint(IPAddress.Loopback, listing.Port),
                    listing.RoomId, listing.Version, "Guest");
                using var routes = new UnityHostRouteService();

                IEnumerator WaitFor(Func<bool> ready, string step, PlayableRuntime authority = null)
                {
                    double deadline = Time.realtimeSinceStartupAsDouble + 20;
                    while (Time.realtimeSinceStartupAsDouble < deadline)
                    {
                        host.Pump(Time.realtimeSinceStartupAsDouble);
                        guest.Pump();
                        if (authority != null) routes.Service(authority, profile.NavigationRequestsPerFrame);
                        if (ready()) yield break;
                        yield return null;
                    }
                    Assert.Fail($"Timed out waiting for {step}. Connected={guest.Connected}, frame={guest.Frame?.Tick}/{guest.Frame?.Paused}, " +
                        $"pause={guest.PauseState?.Author}, hostPause={host.PauseState(Time.realtimeSinceStartupAsDouble).Author}, " +
                        $"hostResult={authority?.Result != null}, failure={authority?.Latest?.Failure ?? guest.Failure}");
                }

                yield return WaitFor(() => guest.Room?.Roster.Length == 3, "guest joining host and bot");
                var hostSeat = host.LocalSeats.Single();
                int team = host.Setup.Participants[hostSeat].Team;
                var own = guest.Room.Roster[guest.Room.Seat];
                Assert.True(guest.Edit(new LanSeatRequest
                {
                    Operation = LanSeatOperation.Edit,
                    Id = own.Id,
                    Team = team,
                    Color = own.Player.Color
                }));
                yield return WaitFor(() => guest.Room.Roster[guest.Room.Seat].Player.Team == team, "allied roster");

                var matchSetup = host.Setup;
                using var match = PlayableRuntime.CreateLobbyMatch(profile, generation, matchSetup, startPaused: true);
                host.Begin(match, profile);
                host.MarkHostPrepared();
                yield return WaitFor(() => guest.Start != null && guest.Frame != null, "guest initial frame", match);
                guest.Ready();
                yield return WaitFor(() => guest.Frame.Tick > 0 && !guest.Frame.Paused, "running LAN match", match);

                int seat = guest.Start.Seats.Single();
                string ownerId = LanRoomHost.OwnerId(seat);
                string hostId = LanRoomHost.OwnerId(hostSeat);
                string opponentId = match.OfflineFrame.Views.Values.Single(v => v.Team != team).OwnerId;
                var binding = new NativeLobbyParticipant { Human = true };
                Set("matchSetup", matchSetup);
                Set("generation", (long)generation);
                Set("lanGuest", guest);
                Set("localRosterIndex", seat);
                Set("localBinding", binding);
                Set("inLobby", false);
                Set("localInputFocused", true);
                Set("lanParticipants", matchSetup.Participants.Select((p, i) => new OfflineParticipant(
                    LanRoomHost.OwnerId(i), i + 1, p.Team, p.Human ? OfflineControl.Human : OfflineControl.Ai,
                    p.HealthBonusPercent)).ToArray());
                Call("ReadPresentationFrame");
                Assert.That(Get<OfflinePresentationFrame>("ownerFrame").Views.Keys, Is.EquivalentTo(new[] { ownerId }));
                Assert.That(Get<PlayableRuntime>("runtime"), Is.Null);
                var input = scene.AddComponent<PlayableInput>();
                Set("input", input);
                Call("BindLocalKeyboardInput");
                input.AssignedKeyboard = keyboard;
                input.AssignedMouse = mouse;
                input.SetFocus(true);
                input.IsKeyboardInUi = () => false;
                InputSystem.Update();

                void KeyFrame(params Key[] keys)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
                    InputSystem.Update();
                    input.Poll();
                }
                void PadFrame(GamepadState state)
                {
                    InputSystem.QueueStateEvent(pad, state);
                    InputSystem.Update();
                    Call("PollOrdinaryPad");
                }

                TestContext.WriteLine($"LAN tactical profile {profile.ProfileId}@{profile.Revision}, {profile.AuthoredMap.Id}");
                KeyFrame(Key.Tab);
                Assert.That(Get<bool>("mapOpen"), Is.True);
                var rows = Get<ScrollView>("tacticalTeamRows").contentContainer;
                Assert.That(rows.Q("tactical-player-" + ownerId), Is.Not.Null);
                var ally = rows.Q("tactical-player-" + hostId);
                Assert.That(ally.Q<Label>("tactical-player-name").text, Is.EqualTo(matchSetup.ParticipantName(hostSeat)));
                Assert.That(ally.Q<Label>("tactical-player-population").text, Is.EqualTo("—"));
                KeyFrame();
                KeyFrame(Key.Tab);
                Assert.That(Get<bool>("mapOpen"), Is.False);
                KeyFrame();

                Assert.True(guest.Pause(ownerId, true));
                yield return WaitFor(() => guest.Frame.Paused && guest.PauseState?.Author != null, "guest pausing the match", match);
                Call("ReadPresentationFrame");
                long frozenTick = guest.Frame.Tick;
                input.WorldInputEnabled = input.CommandInputEnabled = false;

                KeyFrame(Key.Tab);
                Assert.That(Get<bool>("lanSignalMap"), Is.True);
                Call("UpdateMaps");
                Assert.That(Get<bool>("mapOpen"), Is.True, "the paused map survives the normal HUD update");
                KeyFrame();
                Call("CloseLanSignalMap");

                binding.DeviceId = pad.deviceId;
                input.enabled = false;
                PadFrame(new GamepadState().WithButton(GamepadButton.Select));
                Assert.That(Get<bool>("mapOpen"), Is.True);
                Assert.That(Get<bool>("lanSignalPad"), Is.True);
                var tactical = Get<PlayableMapSurface>("tacticalMap");
                yield return WaitFor(() => tactical.contentRect.width > 0 && tactical.contentRect.height > 0,
                    "map layout", match);
                Call("UpdateMaps");
                Assert.That(Get<bool>("mapOpen"), Is.True);
                var start = Get<NavPoint>("padCursorGround");
                PadFrame(new GamepadState { leftStick = Vector2.right }.WithButton(GamepadButton.DpadRight));
                var target = Get<NavPoint>("padCursorGround");
                Assert.That(target, Is.Not.EqualTo(start), "the left stick moved the map cursor");
                Assert.That(Get<PlayableCommandKind?>("lanSignalKind"), Is.EqualTo(PlayableCommandKind.SignalDefend));
                PadFrame(new GamepadState().WithButton(GamepadButton.South));
                Assert.That(Get<bool>("mapOpen"), Is.False);

                yield return WaitFor(() => guest.Frame.Signals.Any(s => s.Kind == TeamSignalKind.Defend),
                    "replicated defense signal", match);
                Assert.That(guest.Frame.Paused, Is.True);
                Assert.That(guest.Frame.Tick, Is.EqualTo(frozenTick));
                var received = match.OfflineFrame.Views[hostId].TeamSignals.Single();
                Assert.That(received.Kind, Is.EqualTo(TeamSignalKind.Defend));
                Assert.That(received.Point, Is.EqualTo(target));
                Assert.That(match.OfflineFrame.Views[opponentId].TeamSignals, Is.Empty);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(scene);
            }
        }
    }
}
