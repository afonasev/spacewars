using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private MatchReplayPlayback replayPlayback;
        private MatchReplayLibrary.Entry playingReplay;
        private Stream replayStream;
        private MatchReplayTimeline replayTimeline;
        private Task<MatchReplayPlayback> openingReplay;
        private Task<MatchReplayPlayback.PreparedSeek> replaySeek;
        private double? requestedReplaySeek;
        private double runningReplaySeek, lastReplayUpdateTime;
        private PlayableProfile profileBeforeReplay;
        private VisualElement replayControls;
        private Slider replayPosition;
        private Label replayClock;
        private int replayClockSecond;
        private string replayDurationText;
        private Button replayPause;
        private bool replayDragging;
        private VisualElement replayMenu;
        private Button replayMenuResume, replayMenuSettings;

        private void OpenReplayPlayback(MatchReplayLibrary.Entry entry, PlayableProfile map)
        {
            if (map == null || replayPlayback != null || preparing) return;
            try
            {
                replayStream = LocalReplays.Open(entry.Match.Id);
                replayTimeline = new MatchReplayTimeline(replayStream);
                var roster = entry.Match.Players.Select((player, index) =>
                    new OfflineParticipant(player.Id, index + 1, player.Team, player.Control, player.Handicap)).ToArray();
                var timeline = replayTimeline;
                openingReplay = Task.Run(() => new MatchReplayPlayback(timeline, map, roster, entry.Match.CutoffTick));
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
            OrbitalLoadingView.SetTitle(loadingScreen, entry.Match.MapName);
            loadingScreen.Q<Label>("loading-status").text = "Загрузка повтора…";
            loadingScreen.Q<Label>("loading-profile").style.display = DisplayStyle.None;
            panelRoot.Add(loadingScreen);
            loadingScreen.style.display = DisplayStyle.Flex;
            StartCoroutine(LoadingPreparation.Run(PrepareReplayPlayback(), error =>
            {
                loadingScreen.style.display = DisplayStyle.None;
                Debug.LogWarning("Не удалось открыть повтор: " + error.Message);
                ExitReplayPlayback(showStatistics: false);
                replayScreen?.Add(LobbyText("Запись повреждена или несовместима с этой версией игры.", 14, Muted));
            }));
        }

        private IEnumerator PrepareReplayPlayback()
        {
            if(profile.AuthoredMap is not ThermalRiftMap)yield return PrepareMapPresentation();
            while (!openingReplay.IsCompleted) yield return null;
            replayPlayback = openingReplay.GetAwaiter().GetResult();
            openingReplay = null;
            if(profile.AuthoredMap is ThermalRiftMap)
            {
                profile=WithRiftYards(profile,RiftLobbyYards(matchSetup,replayPlayback.Frame.Overview.Seed));
                yield return PrepareMapPresentation();
            }
            preparingPresentation = preparing = false;
            loadingScreen.style.display = DisplayStyle.None;
            cameraView.enabled = true;
            SetMatchUi(true);
            input.CommandInputEnabled = false;
            input.InspectionInputEnabled = true;
            spectatorPanel.style.display = DisplayStyle.Flex;
            lastReplayUpdateTime = Time.realtimeSinceStartupAsDouble;
            AddReplayControls();
            root.Focus();
        }

        private void AddReplayControls()
        {
            replayControls = ReplayRow();
            replayControls.name = "replay-controls";
            spectatorPanel.Insert(1, replayControls);
            replayPause = OrbitalTheme.Action("Ⅱ", ToggleReplayPause, "replay-pause");
            replayPause.tooltip = "Пауза";
            replayControls.Add(replayPause);

            replayPosition = new Slider((float)replayPlayback.Start, (float)replayPlayback.Duration)
            {
                name = "replay-position",
                tooltip = "Перемотка повтора",
                fill = true
            };
            replayPosition.RegisterCallback<PointerDownEvent>(_ => replayDragging = true, TrickleDown.TrickleDown);
            replayPosition.RegisterCallback<PointerUpEvent>(_ => CommitReplaySeek(), TrickleDown.TrickleDown);
            replayPosition.RegisterCallback<PointerCaptureOutEvent>(_ => CommitReplaySeek());
            replayPosition.RegisterValueChangedCallback(change =>
            {
                UpdateReplayClock(change.newValue);
                if (!replayDragging) SeekReplay(change.newValue);
            });
            replayControls.Add(replayPosition);
            replayClock = new Label
            {
                name = "replay-clock",
                pickingMode = PickingMode.Ignore
            };
            replayClockSecond = -1;
            replayDurationText = ReplayTime(replayPlayback.Duration);
            UpdateReplayClock(replayPlayback.Position);
            replayControls.Add(replayClock);
        }

        private void UpdateReplayClock(double position)
        {
            int second = (int)position;
            if (second == replayClockSecond) return;
            replayClockSecond = second;
            replayClock.text = ReplayTime(second) + " / " + replayDurationText;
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
            replaySeek = replayPlayback.PrepareSeekAsync(runningReplaySeek);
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
            matchNotifications.Reset();
            spectatorSequence = -1;
            selection.Clear();
            gameplayAudio?.ResetAudio();
        }

        private void CloseReplayReader()
        {
            // A seek at the displayed time can complete from cache while prefetch is active.
            var pending = replayPlayback?.PendingRead ?? (Task)replaySeek ?? openingReplay;
            openingReplay = null;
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
            TickMenuInput();
            if (replayPlayback == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            double elapsed = Math.Max(0, now - lastReplayUpdateTime);
            lastReplayUpdateTime = now;
            ApplyCompletedReplaySeek();
            replayPlayback.SelectPerspective(spectatorPerspective);
            if (!menuPaused && !replayDragging && replaySeek == null)
            {
                try { replayPlayback.Advance(elapsed); }
                catch (Exception error)
                {
                    Debug.LogWarning("Не удалось прочитать кадр повтора: " + error.Message);
                    ExitReplayPlayback(showStatistics: false);
                    return;
                }
            }
            spectatorFrame = replayPlayback.Frame;
            view = replayPlayback.PresentationView;
            paused = menuPaused || replayPlayback.Paused || replayDragging || replaySeek != null;
            RefreshLocalKeyboardBinding();
            input.WorldInputEnabled = !menuPaused;
            input.CommandInputEnabled = false;
            input.InspectionInputEnabled = true;
            Render();
            if (!paused && replayPlayback.FollowingView is { } next)
                world.PrepareReplayTrailGeometry(replayPlayback.View, next, replayPlayback.Position);
            UpdateMaps();
            UpdateSpectatorHud();
            UpdateMatchNotifications();
            if (!replayDragging && replaySeek == null)
            {
                replayPosition.SetValueWithoutNotify((float)replayPlayback.Position);
                UpdateReplayClock(replayPlayback.Position);
            }
            replayPause.text = replayPlayback.Paused ? "▶" : "Ⅱ";
            replayPause.tooltip = replayPlayback.Paused ? "Продолжить" : "Пауза";
        }

        private void SetReplayMenu(bool open)
        {
            if (replayPlayback == null || preparingPresentation || open == menuPaused) return;
            menuPaused = open;
            input.WorldInputEnabled = !open;
            input.ClearMode();
            CloseMap();

            if (open)
            {
                replayDragging = false;
                if (replayMenu == null)
                {
                    replayMenu = CreateMatchMenuCard("replay-menu-card");
                    var title = LobbyText("Пауза", 34, Ink);
                    title.style.unityFontStyleAndWeight = FontStyle.Bold;
                    title.style.unityTextAlign = TextAnchor.MiddleLeft;
                    title.style.marginBottom = 12;
                    replayMenu.Add(title);
                    replayMenuResume = OrbitalTheme.Action("Продолжить", () => SetReplayMenu(false), "replay-resume");
                    replayMenuSettings = OrbitalTheme.Action("Настройки", OpenPauseSettings, "replay-settings");
                    var finish = OrbitalTheme.Action("Завершить", () => ExitReplayPlayback(showStatistics: true), "replay-finish");
                    foreach (var action in new[] { replayMenuResume, replayMenuSettings, finish })
                    {
                        StyleMatchMenuAction(action);
                        replayMenu.Add(action);
                    }
                    modal.Add(replayMenu);
                }

                paused = true;
                modalCard.style.display = DisplayStyle.None;
                replayMenu.style.display = DisplayStyle.Flex;
                modal.style.display = DisplayStyle.Flex;
                modal.BringToFront();
                FocusReplayMenu(replayMenuResume);
            }
            else
            {
                CloseChildMenu();
                modal.style.display = DisplayStyle.None;
                replayMenu.style.display = DisplayStyle.None;
                modalCard.style.display = StyleKeyword.Null;
                menuNavigation.SetScope(null);
                root.Focus();
            }
        }

        private void FocusReplayMenu(Button preferred) =>
            menuNavigation.SetScope(replayMenu, () => SetReplayMenu(false), preferred);

        private void ExitReplayPlayback(bool showStatistics)
        {
            if (menuPaused) SetReplayMenu(false);
            var entry = playingReplay;
            var recordedProfile = profile;
            replayControls?.RemoveFromHierarchy();
            replayControls = null;
            replayDragging = false;
            CloseReplayReader();
            replayPlayback = null;
            playingReplay = null;
            if (profileBeforeReplay != null) profile = profileBeforeReplay;
            profileBeforeReplay = null;
            matchSetup = null;
            view = null;
            ResetSpectatorPresentation();
            paused = menuPaused = preparing = preparingPresentation = false;
            inLobby = true;
            SetMatchUi(false);

            if (!showStatistics || entry?.Match.Statistics == null)
            {
                cameraView.enabled = false;
                world.Clear();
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
                cameraView.enabled = false;
                world.Clear();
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
