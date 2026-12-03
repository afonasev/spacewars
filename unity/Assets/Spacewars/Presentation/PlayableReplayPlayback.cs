using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private MatchReplayPlayback replayPlayback;
        private MatchReplayLibrary.Entry playingReplay;
        private Stream replayStream;
        private MatchReplayTimeline replayTimeline;
        private Task<MatchReplayPlayback.PreparedSeek> replaySeek;
        private double? requestedReplaySeek;
        private double runningReplaySeek;
        private PlayableProfile profileBeforeReplay;
        private VisualElement replayControls;
        private Slider replayPosition;
        private Label replayClock;
        private Button replayPause;
        private bool replayDragging;

        private void OpenReplayPlayback(MatchReplayLibrary.Entry entry, PlayableProfile map)
        {
            if (map == null || replayPlayback != null || preparing) return;
            try
            {
                replayStream = LocalReplays.Open(entry.Match.Id);
                replayTimeline = new MatchReplayTimeline(replayStream);
                var roster = entry.Match.Players.Select((player, index) =>
                    new OfflineParticipant(player.Id, index + 1, player.Team, player.Control, player.Handicap)).ToArray();
                replayPlayback = new MatchReplayPlayback(replayTimeline, map, roster, entry.Match.CutoffTick);
            }
            catch (Exception error) when (error is IOException or ArgumentException or Newtonsoft.Json.JsonException)
            {
                CloseReplayReader();
                replayScreen?.Add(LobbyText("Запись повреждена или несовместима с этой версией игры.", 14, Muted));
                return;
            }

            ReleaseReplayLibraryUi();
            playingReplay = entry;
            profileBeforeReplay = profile;
            profile = map;
            matchSetup = ReplayPresentationRoster(entry.Match);
            ResetSpectatorPresentation();
            gameplayAudio?.ResetAudio();
            spectatorMode = true;
            inLobby = false;
            preparing = preparingPresentation = true;
            menuNavigation.SetScope(null);
            cameraView.enabled = false;
            StartCoroutine(LoadingPreparation.Run(PrepareReplayPlayback(), error =>
            {
                Debug.LogWarning("Не удалось открыть повтор: " + error.Message);
                ExitReplayPlayback(showStatistics: false);
            }));
        }

        private IEnumerator PrepareReplayPlayback()
        {
            yield return PrepareMapPresentation();
            preparingPresentation = preparing = false;
            cameraView.enabled = true;
            SetMatchUi(true);
            input.CommandInputEnabled = false;
            spectatorPanel.style.display = DisplayStyle.Flex;
            AddReplayControls();
            root.Focus();
        }

        private void AddReplayControls()
        {
            replayControls = ReplayRow();
            replayControls.name = "replay-controls";
            replayControls.style.height = 24;
            spectatorPanel.Insert(1, replayControls);
            replayPause = new Button(ToggleReplayPause) { name = "replay-pause", text = "Ⅱ", tooltip = "Пауза" };
            replayPause.style.width = 32;
            replayPause.style.height = 22;
            replayControls.Add(replayPause);
            replayClock = new Label { name = "replay-clock" };
            replayClock.style.minWidth = 100;
            replayControls.Add(replayClock);
            replayPosition = new Slider(0, (float)replayPlayback.Duration) { name = "replay-position" };
            replayPosition.style.flexGrow = 1;
            replayPosition.RegisterCallback<PointerDownEvent>(_ => replayDragging = true, TrickleDown.TrickleDown);
            replayPosition.RegisterCallback<PointerUpEvent>(_ => CommitReplaySeek(), TrickleDown.TrickleDown);
            replayPosition.RegisterCallback<PointerCaptureOutEvent>(_ => CommitReplaySeek());
            replayPosition.RegisterValueChangedCallback(change =>
            {
                replayClock.text = ReplayTime(change.newValue) + " / " + ReplayTime(replayPlayback.Duration);
                if (!replayDragging) SeekReplay(change.newValue);
            });
            replayControls.Add(replayPosition);
            var exit = new Button(() => ExitReplayPlayback(showStatistics: true)) { name = "replay-exit", text = "Выйти" };
            exit.style.height = 22;
            replayControls.Add(exit);
        }

        private void CommitReplaySeek()
        {
            if (!replayDragging || replayPlayback == null) return;
            replayDragging = false;
            SeekReplay(replayPosition.value);
        }

        private void SeekReplay(double position)
        {
            requestedReplaySeek = position;
            if (replaySeek == null) StartReplaySeek();
        }

        private void StartReplaySeek()
        {
            runningReplaySeek = requestedReplaySeek.Value;
            var playback = replayPlayback;
            double target = runningReplaySeek;
            replaySeek = Task.Run(() => playback.PrepareSeek(target));
        }

        private void ApplyCompletedReplaySeek()
        {
            if (replaySeek == null || !replaySeek.IsCompleted) return;
            var task = replaySeek;
            replaySeek = null;
            if (task.IsFaulted)
            {
                requestedReplaySeek = null;
                Debug.LogWarning("Не удалось перемотать повтор: " + task.Exception.GetBaseException().Message);
                return;
            }
            if (requestedReplaySeek != runningReplaySeek)
            {
                StartReplaySeek();
                return;
            }

            requestedReplaySeek = null;
            replayPlayback.ApplySeek(task.Result);
            spectatorSequence = -1;
            selection.Clear();
            gameplayAudio?.ResetAudio();
        }

        private void CloseReplayReader()
        {
            var pending = replaySeek;
            var timeline = replayTimeline;
            var stream = replayStream;
            requestedReplaySeek = null;
            replaySeek = null;
            replayTimeline = null;
            replayStream = null;
            void DisposeReader()
            {
                timeline?.Dispose();
                stream?.Dispose();
            }
            if (pending == null) DisposeReader();
            else _ = pending.ContinueWith(task =>
            {
                _ = task.Exception;
                DisposeReader();
            }, TaskScheduler.Default);
        }

        private PlayableDisplayPose ReplayPose(PlayableEntitySnapshot actor)
        {
            static PlayableDisplayPose Pose(PlayableEntitySnapshot entity) =>
                new PlayableDisplayPose(entity.Position, entity.HullHeading, entity.TurretHeading,
                    entity.Altitude, entity.Pitch, entity.Roll, entity.Location?.SurfaceId);
            var current = Pose(actor);
            return replayPlayback.TryFollowing(actor, out var next, out double fraction)
                ? PlayableUnitMotion.Blend(current, Pose(next), fraction) : current;
        }

        private void ToggleReplayPause() => replayPlayback.SetPaused(!replayPlayback.Paused);

        private void UpdateReplayPlayback()
        {
            if (preparingPresentation) return;
            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                ExitReplayPlayback(showStatistics: true);
                return;
            }
            ApplyCompletedReplaySeek();
            replayPlayback.SelectPerspective(spectatorPerspective);
            if (!replayDragging && replaySeek == null) replayPlayback.Advance(Time.unscaledDeltaTime);
            spectatorFrame = replayPlayback.Frame;
            view = replayPlayback.View;
            paused = replayPlayback.Paused || replayDragging || replaySeek != null;
            input.WorldInputEnabled = true;
            input.CommandInputEnabled = false;
            input.InspectionInputEnabled = true;
            Render();
            UpdateMaps();
            UpdateSpectatorHud();
            if (!replayDragging && replaySeek == null)
            {
                replayPosition.SetValueWithoutNotify((float)replayPlayback.Position);
                replayClock.text = ReplayTime(replayPlayback.Position) + " / " + ReplayTime(replayPlayback.Duration);
            }
            replayPause.text = replayPlayback.Paused ? "▶" : "Ⅱ";
        }

        private void ExitReplayPlayback(bool showStatistics)
        {
            var entry = playingReplay;
            var recordedProfile = profile;
            replayControls?.RemoveFromHierarchy();
            replayControls = null;
            replayDragging = false;
            replayPlayback = null;
            playingReplay = null;
            CloseReplayReader();
            if (profileBeforeReplay != null) profile = profileBeforeReplay;
            profileBeforeReplay = null;
            matchSetup = null;
            view = null;
            ResetSpectatorPresentation();
            paused = preparing = preparingPresentation = false;
            inLobby = true;
            cameraView.enabled = false;
            SetMatchUi(false);
            world.Clear();

            if (!showStatistics || entry?.Match.Statistics == null)
            {
                ShowReplayLibrary();
                return;
            }

            var snapshot = entry.Match;
            var roster = ReplayPresentationRoster(snapshot);
            var result = snapshot.Statistics.Materialize(recordedProfile, roster);
            PostMatchResultsView results = null;
            void Back()
            {
                results.Root.RemoveFromHierarchy();
                ShowReplayLibrary();
            }

            results = new PostMatchResultsView(result, null, Back, null,
                player => snapshot.Players[player.Slot].Name, player => ReplayPlayerColor(snapshot.Players[player.Slot].Color));
            results.Root.Q<Button>("result-menu").text = "К повторам";
            results.Root.Q<Button>("result-overview").style.display = DisplayStyle.None;
            results.Root.Q<Button>("result-repeat").style.display = DisplayStyle.None;
            if (snapshot.LeftEarly) results.Root.Q<Label>("result-title").text = "Статистика · До выхода";
            root.Add(results.Root);
            menuNavigation.SetScope(results.Root, Back, results.FirstTab);
        }

        private static NativeLobbyConfiguration ReplayPresentationRoster(MatchReplayLibrary.Recording recording) =>
            new NativeLobbyConfiguration
            {
                Participants = recording.Players.Select(player => new NativeLobbyParticipant
                {
                    Name = player.Name,
                    Team = player.Team,
                    Color = player.Color,
                    HealthBonusPercent = player.Handicap,
                    Human = player.Control == OfflineControl.Human
                }).ToList()
            };

        private static Color ReplayPlayerColor(int slot) =>
            slot >= 0 && slot < NativeLobbyConfiguration.ColorHex.Length &&
            ColorUtility.TryParseHtmlString(NativeLobbyConfiguration.ColorHex[slot], out var color) ? color : Ink;
    }
}
