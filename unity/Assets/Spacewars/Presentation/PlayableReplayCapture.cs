using System;
using System.IO;
using System.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private MatchReplayLibrary replayLibrary;
        private LocalReplaySave localReplaySave;
        private bool waitingForReplayQuit;
        private bool LocalReplayReady => localReplaySave?.Completion?.IsCompleted != false;
        private readonly System.Collections.Generic.List<System.Threading.Tasks.Task> replayWrites =
            new System.Collections.Generic.List<System.Threading.Tasks.Task>();

        private sealed class LocalReplaySave
        {
            internal readonly MatchReplayLibrary.Recording Recording;
            internal readonly NetworkReplaySession Network;
            internal Guid Id => Recording.Id;
            internal int Requested;
            internal long ExitTick = long.MaxValue;
            internal System.Threading.Tasks.Task Completion;

            internal LocalReplaySave(MatchReplayLibrary.Recording recording, NetworkReplaySession network)
            {
                Recording = recording;
                Network = network;
            }
        }

        private MatchReplayLibrary LocalReplays => replayLibrary ??=
            new MatchReplayLibrary(Path.Combine(Application.persistentDataPath, "Replays"));

        private void StartLocalReplayCapture(PlayableRuntime match, FileStream replayPrefix = null)
        {
            localReplaySave = null;
#if UNITY_EDITOR
            if (Application.isBatchMode && replayLibrary == null && replayPrefix == null) return;
#endif
            if (RemoteMatch || matchSetup == null || match.IsStopped)
            {
                replayPrefix?.Dispose();
                return;
            }
            var config = match.MatchConfiguration;
            var lobby = match.LobbyConfiguration;
            var matchProfile = config?.Profile;
            var terrain = matchProfile?.AuthoredMap;
            if (terrain == null || lobby?.Participants?.Count != config.Roster.Count)
            {
                replayPrefix?.Dispose();
                return;
            }

            var replay = new MatchReplayLibrary.Recording
            {
                Id = Guid.NewGuid(),
                StartedAt = DateTimeOffset.UtcNow,
                MapId = terrain.Id,
                MapRevision = terrain.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
                MapName = ReplayMapName(lobby),
                MatchMapIdentity = config.MapIdentity,
                Domination = config.Domination,
                Balance = matchProfile.CopyData(),
                ProfileLabel = matchProfile.DisplayName,
                Players = config.Roster.Select((player, index) => new MatchReplayLibrary.Participant
                {
                    Id = player.Id,
                    Name = lobby.ParticipantName(index),
                    Color = lobby.Participants[index].Color,
                    Team = player.Team,
                    Handicap = player.HealthBonusPercent,
                    Control = player.Control,
                    Difficulty = (int)lobby.Participants[index].Difficulty
                }).ToArray()
            };

            var library = LocalReplays;
            var network = lanHost?.PrepareReplay(replay.Id, lanHost.InternetMode ? null : EnsureLanReplayTransfer(),
                lanHost.InternetMode ? null : ReadInternetRoomService());
            replay.LiveStatistics = network?.Internet != null || network?.Lan != null;
            var save = new LocalReplaySave(replay, network);
            string temporary = Application.temporaryCachePath;
            MatchReplayCapture capture = null;
            FileStream stream = replayPrefix;
            InternetReplayUpload upload = null;
            ReplayUploadOutbox outbox = null;
            try
            {
                if (network?.Internet != null)
                {
                    outbox = ReplayUploadOutbox.Create(ReplayOutboxDirectory, network, replay);
                    stream = outbox.OpenWrite();
                    if (network.Lan == null) upload = outbox.OpenUpload(network.Internet);
                }
                else stream ??= ReplayFiles.Spool(Application.temporaryCachePath);
                var live = network?.Lan?.Begin(stream, replay, network);
                Action<long> publish = upload != null ? upload.Publish : live != null ? live.Publish : null;
                capture = new MatchReplayCapture(stream, (recording, lastTick, result) =>
                {
                    replay.LastTick = lastTick;
                    replay.LeftEarly = result?.WinnerTeam == null && result?.Manual != true;
                    replay.Interrupted = replay.LeftEarly && network != null;
                    replay.Statistics = result == null ? null : LanMatchResult.Project(match.Generation, result);
                    long exit = System.Threading.Interlocked.Read(ref save.ExitTick);
                    bool keep = System.Threading.Volatile.Read(ref save.Requested) != 0;
                    if (exit < replay.LastTick)
                    {
                        using var partial = ReplayFiles.Spool(temporary);
                        using var timeline = new MatchReplayTimeline(recording);
                        long actual = timeline.CopyThrough(partial, exit);
                        partial.Position = 0;
                        library.Import(replay.Through(actual, exit), partial, keep);
                    }
                    else library.Import(replay, recording, keep);
                    if (System.Threading.Volatile.Read(ref save.Requested) != 0) library.Save(save.Id);

                    recording.Position = 0;
                    var cutoffs = network?.Cutoffs();
                    outbox?.Complete(replay, cutoffs);
                    upload?.Finish(replay, cutoffs);
                    network?.Lan?.Publish(replay, recording, network.Tokens, cutoffs);
                }, publish,
                    upload == null && live == null ? null : (Action<MatchResult>)(result =>
                    {
                        replay.Statistics = LanMatchResult.Project(match.Generation, result);
                        upload?.Checkpoint(replay);
                    }), hasPrefix: replayPrefix != null);
                match.BindReplayCapture(capture);
                replayWrites.RemoveAll(task => task.IsCompleted);
                save.Completion = capture.Completion;
                replayWrites.Add(save.Completion);
                Application.wantsToQuit -= WaitForReplayBeforeQuit;
                Application.wantsToQuit += WaitForReplayBeforeQuit;
                _ = save.Completion.ContinueWith(_ =>
                {
                    if (capture.Failure == null) return;
                    upload?.Cancel();
                    Debug.LogWarning("Не удалось сохранить запись матча: " + capture.Failure);
                }, System.Threading.Tasks.TaskScheduler.Default);
                if (live != null)
                    _ = capture.Completion.ContinueWith(_ => network.Lan.End(replay.Id),
                        System.Threading.Tasks.TaskScheduler.Default);
                if (upload != null)
                {
                    outbox.Observe(upload, capture.Completion, LogReplayTransferError);
                }
                if (outbox != null && network.Lan != null)
                    _ = capture.Completion.ContinueWith(done =>
                    {
                        if (capture.Failure != null || done.IsFaulted || done.IsCanceled) return;
                        outbox.UploadCompleted(network.Internet, LogReplayTransferError);
                    }, System.Threading.Tasks.TaskScheduler.Default);
                localReplaySave = save;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                network?.Lan?.End(replay.Id);
                upload?.Cancel();
                if (capture != null) capture.Dispose();
                else stream?.Dispose();
                Debug.LogWarning("Не удалось начать запись матча: " + error.Message);
            }
        }

        private void MarkHostReplayExit(long tick)
        {
            var save = localReplaySave;
            var session = save?.Network;
            if (session == null) return;
            System.Threading.Interlocked.Exchange(ref save.ExitTick, tick);
            session.Depart("host", tick);
            runtime?.RequestReplayCheckpoint();
            nextReplayDownload = 0;
            var match = save.Recording;
            LocalReplayTickets.Save(new ReplayTicket
            {
                Id = match.Id, Token = session.For("host"), Internet = session.Lan == null && session.Internet != null, Left = true,
                Address = "127.0.0.1", Pin = session.Lan?.Pin, Port = session.Lan?.Port ?? 0, LastTick = tick,
                Pinned = System.Threading.Volatile.Read(ref save.Requested) != 0,
                Metadata = new MatchReplayLibrary.Recording
                {
                    Id = match.Id, StartedAt = match.StartedAt, MapId = match.MapId, MapName = match.MapName,
                    Players = match.Players, LastTick = tick, LeftEarly = true
                }
            });
        }

        private bool WaitForReplayBeforeQuit()
        {
            if (replayWrites.All(task => task.IsCompleted)) return true;
            if (waitingForReplayQuit) return false;
            waitingForReplayQuit = true;
            StartCoroutine(FinishReplayBeforeQuit());
            return false;
        }

        private System.Collections.IEnumerator FinishReplayBeforeQuit()
        {
            ObserveGuestReplay(leaving: true);
            quitting = true;
            runtime?.RequestStop();
            foreach (var background in backgroundMatches) background.Runtime.RequestStop();
            yield return null;
            while (replayWrites.Any(task => !task.IsCompleted)) yield return null;
            Application.Quit();
        }

        private void FinishReplayWritesOnQuit()
        {
            foreach (var background in backgroundMatches) background.Runtime.RequestStop();
            if (replayWrites.Count != 0 &&
                !System.Threading.Tasks.Task.WaitAll(replayWrites.ToArray(), TimeSpan.FromSeconds(5)))
                Debug.LogWarning("Последняя запись матча не успела завершиться до закрытия игры.");
        }

        private void AddSaveReplayButton(PostMatchResultsView results)
        {
            if (RemoteMatch)
            {
                if (guestReplayTicket != null) AddRemoteReplaySaveButton(results);
                return;
            }
            var save = localReplaySave;
            if (save == null) return;
            Button button = null;
            button = results.AddReplaySaveAction(() =>
            {
                System.Threading.Volatile.Write(ref save.Requested, 1);
                button.text = LocalReplays.Save(save.Id) ? "Запись сохранена" : "Сохранение…";
                button.SetEnabled(false);
            });
        }

        private static string ReplayMapName(NativeLobbyConfiguration lobby) =>
            lobby.AiTestMap ? AiTestLobbyName :
            lobby.Foundry ? FoundryLobbyName :
            lobby.ThermalRift ? ThermalRiftMap.DisplayName :
            lobby.Nereida ? NereidaLobbyName :
            lobby.BasaltCrown ? BasaltLobbyName :
            lobby.MossHighland ? MossLobbyName :
            lobby.WhiteMeridian ? MeridianLobbyName :
            lobby.CrimsonGrove ? GroveLobbyName :
            lobby.DeafMirror ? DeafMirrorMap.DisplayName :
            lobby.AntennaCity ? AntennaCityMap.DisplayName :
            lobby.NullDock ? NullDockMap.DisplayName : CrossingsLobbyName;
    }
}
