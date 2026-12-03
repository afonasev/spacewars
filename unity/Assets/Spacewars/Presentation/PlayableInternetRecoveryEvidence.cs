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
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private IEnumerator RunInternetRecoveryEvidence(string role, Func<Func<bool>, string, IEnumerator> wait,
            Action<string> click)
        {
            const string roomName = "Spacewars Internet recovery QA";
            const string privateText = "Связь с союзником при обрыве хоста";
            var signalPoint = new NavPoint(3, 4);
            bool host = role == "host", split = role == "guest-a";
            string Marker(string name) => LanEvidencePath(name + ".ready");
            bool Has(string name) => File.Exists(Marker(name));
            void Mark(string name) => File.WriteAllText(Marker(name), "");
            IEnumerator Await(string name) => wait(() => Has(name), name);
            void Require(bool condition, string step)
            {
                if (!condition) throw new InvalidOperationException("Internet recovery witness: " + step);
            }

            click("main-network");
            click("lan-mode-internet");
            yield return wait(() => internetReady, "directory available");
            var result = new JObject { ["role"] = role };

            if (host)
            {
                lanName.value = "Хост";
                click("lan-create");
                lanRoomName.value = roomName;
                click("lan-open-room");
                if (lanHost != null) lanMapChoice.value = MossLobbyName;
                yield return wait(() => lanHost?.Published == true, "room advertised");
                yield return Await("allied-roster");
                yield return wait(() => root.Q<Button>("lan-start")?.enabledInHierarchy == true, "room ready");
                click("lan-start");
                yield return wait(() => !inLobby && !preparing && runtime?.OfflineFrame.Tick > 0, "threaded host starts");
                var authority = runtime;
                long oldGeneration = runtime.Generation;
                result["profile"] = profile.ProfileId + "@" + profile.Revision;
                result["map"] = profile.AuthoredMap.Id;
                result["generation"] = oldGeneration;
                result["seed"] = runtime.Latest.Seed;
                result["roster"] = JArray.FromObject(lanHost.Setup.Participants.Select(player => new { player.Name, player.Team }));
                var lost = string.Empty;
                double lostElapsed = 0;
                yield return wait(() =>
                {
                    var device = lanHost.PauseState(Time.realtimeSinceStartupAsDouble).Waiting.SingleOrDefault();
                    if (device == null) return false;
                    lost = device.Id;
                    lostElapsed = device.Elapsed;
                    Require(device.Names.Length == 2, "both seats lost together");
                    return true;
                }, "split guest link lost");
                Require(lostElapsed < 30 && !lanHost.Exclude(lost, Time.realtimeSinceStartupAsDouble), "exclude disabled before 30 seconds");
                yield return wait(() => lanHost.PauseState(Time.realtimeSinceStartupAsDouble).Waiting.Single().Elapsed > 30,
                    "keep split seats after 30 seconds");
                result["waitSeconds"] = lanHost.PauseState(Time.realtimeSinceStartupAsDouble).Waiting.Single().Elapsed;
                Mark("split-return");
                yield return Await("other-guest-continued");
                lanHost.SuspendInternetForEvidence(true);
                yield return wait(() => runtime.Latest.Paused, "host reaches network barrier");
                var lastTick = runtime.OfflineFrame.Tick;
                yield return Await("private-received");
                Require(runtime.OfflineFrame.Tick == lastTick, "host stays at network barrier");
                result["hostOfflineTick"] = lastTick;
                lanHost.SuspendInternetForEvidence(false);
                yield return wait(() => lanHost.Published, "same host republishes");
                Mark("host-online");
                yield return wait(() => !lanHost.MissingGuest && runtime.OfflineFrame.Tick > lastTick + 1,
                    "live host resumes simulation");
                Require(ReferenceEquals(runtime, authority), "original authority instance");
                result["transport"] = lanHost.TransportPaths;
                result["resumedSentBytes"] = lanHost.TransportSentBytes;
                result["resumedReceivedBytes"] = lanHost.TransportReceivedBytes;
                Mark("all-resumed");
                yield return wait(() => lanHost.PauseState(Time.realtimeSinceStartupAsDouble).Waiting.SingleOrDefault()?.Elapsed > 30,
                    "second loss reaches exclusion threshold");
                var deviceToExclude = lanHost.PauseState(Time.realtimeSinceStartupAsDouble).Waiting.Single();
                Require(deviceToExclude.Id == lost && lanHost.Exclude(lost, Time.realtimeSinceStartupAsDouble),
                    "exclude original device after threshold");
                yield return wait(() => runtime.OfflineFrame.EliminatedOwners.Count == 2, "both split seats excluded");
                Mark("both-excluded");
                yield return wait(() => runtime.Result != null, "result from ordinary host");
                var exits = runtime.Result.Facts.Where(fact => fact.Kind == MatchFactKind.PlayerDisconnected).ToArray();
                Require(exits.Length == 2 && exits[0].Tick == exits[1].Tick, "atomic exclusion facts");
                result["exclusionTick"] = exits[0].Tick;
                yield return wait(() => inLobby && runtime == null && lanRoster != null, "result returns to the room");
                Require(lanHost.Room.Roster.Length == 2, "retained host and other guest");
                click("lan-start");
                yield return wait(() => runtime != null && runtime.Generation > oldGeneration &&
                    runtime.OfflineFrame.Tick > 0, "restarted room uses a new generation");
                result["restartGeneration"] = runtime.Generation;
                yield return Await("guest-b-restarted");
                File.WriteAllText(LanEvidencePath("host-recovery.json"), result.ToString());
                runtime.RequestStop();
                yield return wait(() => runtime.IsStopped, "host stops");
                Application.Quit();
                yield break;
            }

            lanName.value = split ? "Гость А" : "Гость Б";
            if (!split) yield return Await("guest-a-roster");
            yield return wait(() => lanKnown.Values.Any(row => row.Room.Name == roomName), "discover original room");
            string id = lanKnown.Values.Single(row => row.Room.Name == roomName).Room.RoomId;
            menuNavigation.Focus(lanRooms.Q<Button>("lan-join-" + id));
            click("lan-join-selected");
            yield return wait(() => lanGuest?.Room != null && lanGuest.InternetCommunicationsReady, "guest ready in room");
            if (split)
            {
                var pad = InputSystem.AddDevice<Gamepad>();
                Button Assigned() => root.Query<Button>().ToList().FirstOrDefault(button => ReferenceEquals(button.userData, pad));
                yield return wait(() => Assigned()?.enabledInHierarchy == true, "find local split controller");
                menuNavigation.ActivateElement(Assigned());
                yield return wait(() => lanGuest.Room.Roster.Any(seat => seat.LocalControl == 1), "assign split seat");
                Mark("guest-a-roster");
            }
            else
            {
                var roster = lanGuest.Room.Roster;
                var other = roster.Single(seat => seat.Player.Name == "Гость А");
                var own = roster.Single(seat => seat.LocalControl == 0);
                lanGuest.Edit(new LanSeatRequest { Operation = LanSeatOperation.Edit, Id = own.Id,
                    Color = own.Player.Color, Team = other.Player.Team });
                yield return wait(() => lanGuest.Room.Roster.Single(seat => seat.LocalControl == 0).Player.Team == other.Player.Team,
                    "guest alliance confirmed");
                Mark("allied-roster");
            }

            yield return wait(() => !inLobby && !preparing && view?.Tick > 0, "guest presents host frame");
            var start = lanGuest.Start;
            result["room"] = id;
            result["transport"] = lanGuest.TransportPath;
            result["seats"] = JArray.FromObject(start.Seats);
            Require(runtime == null, "one authority");
            if (split)
            {
                VerifyLanTestViewports();
                Require(lanGuest.Pause(LanRoomHost.OwnerId(start.Seats[1]), true), "split seat requests pause");
                yield return wait(() => lanGuest.PauseState?.Author != null && lanGuest.Frame.Paused, "manual pause appears");
                long tick = lanGuest.Frame.Tick;
                var initial = lanGuest.Frames.Select(frame => frame.Entities.Single(entity => entity.Owner == frame.Owner && entity.Kind == PlayableEntityKind.Explorer)).ToArray();
                lanGuest.DropLinkForTests();
                ShowLanCatalog(resume: true);
                yield return Await("split-return");
                var started = Time.realtimeSinceStartupAsDouble;
                click("lan-resume");
                yield return wait(() => lanGuest.LostAt == null && !lanGuest.CanReconnect, "split returns through menu");
                result["splitReturnMs"] = 1000 * (Time.realtimeSinceStartupAsDouble - started);
                Require(lanGuest.Start.Seats.SequenceEqual(start.Seats) && lanGuest.Frame.Tick == tick && lanGuest.Frame.Paused,
                    "same seats, tick and manual pause");
                Require(lanGuest.Frames.Select(frame => frame.Entities.Single(entity => entity.Owner == frame.Owner && entity.Kind == PlayableEntityKind.Explorer))
                    .Zip(initial, (current, previous) => current.Id == previous.Id && current.Position.Equals(previous.Position)).All(same => same),
                    "original armies and positions");
                Mark("split-returned");
            }
            else
            {
                yield return Await("split-returned");
                Require(lanGuest.Pause(LocalOwnerId, false), "different guest clears manual pause");
                yield return wait(() => lanGuest.Frame.Paused == false, "battle resumes");
                Mark("other-guest-continued");
            }

            yield return wait(() => lanGuest.CanCommunicateWhileWaiting && lanGuest.LostAt.HasValue, "guest waits for offline host");
            if (split)
            {
                Require(lanGuest.Chat(start.Generation, start.Seat, view.Team, privateText), "chat sends without host");
                Require(SendInternetTeamSignal(PlayableCommandKind.SignalDefend, signalPoint), "send the existing manual signal");
            }
            else
            {
                yield return wait(() => SharedChat.Visible((int)view.Owner, false, Time.unscaledTimeAsDouble)
                    .Any(message => message.Text == privateText) &&
                    ProjectLocalTeamSignals().Count(signal => signal.Point.Equals(signalPoint)) == 1,
                    "same-team chat and signal arrive without host");
                result["privateChat"] = true;
                result["privateSignal"] = true;
                result["frozenTick"] = view.Tick;
                ScreenCapture.CaptureScreenshot(LanEvidencePath("guest-waiting.png"));
                Mark("private-received");
            }
            yield return Await("host-online");
            var reconnectStarted = Time.realtimeSinceStartupAsDouble;
            yield return wait(() => lanGuest.LostAt == null && lanGuest.Frame.Paused == false, "live host return");
            result["hostReturnMs"] = 1000 * (Time.realtimeSinceStartupAsDouble - reconnectStarted);
            yield return Await("all-resumed");
            Require(lanGuest.Start.Generation == start.Generation, "original generation after host return");

            if (split)
            {
                lanGuest.DropLinkForTests();
                ShowLanCatalog(resume: true);
                yield return Await("both-excluded");
                yield return wait(() => File.Exists(LanEvidencePath("host-recovery.json")), "host completes next match");
            }
            else
            {
                yield return Await("both-excluded");
                Require(lanGuest.Surrender(LocalOwnerId), "end ordinary match");
                yield return wait(() => lanGuest.Result != null, "show results");
                Require(lanGuest.Return(), "return to room after results");
                yield return wait(() => lanGuest.Start?.Generation > start.Generation && !inLobby && !preparing && view?.Tick > 0,
                    "second match on same client");
                Require(lanGuest.RoomId == id, "same room ID");
                result["restartGeneration"] = lanGuest.Start.Generation;
                Mark("guest-b-restarted");
                yield return wait(() => File.Exists(LanEvidencePath("host-recovery.json")), "host saves recovery report");
            }
            File.WriteAllText(LanEvidencePath(role + "-recovery.json"), result.ToString());
            Application.Quit();
        }
    }
}
#endif
