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
        private VisualElement replayScreen;
        private Guid? selectedReplay;
        private bool replayEditOpen;
        private Texture2D replayPreviewTexture;

        private void ShowReplayLibrary()
        {
            ReleaseReplayLibraryUi();
            if (nativeMainMenu?.ScreenRoot != null)
                nativeMainMenu.ScreenRoot.style.display = DisplayStyle.None;
            var page = replayScreen = LobbyPage("replays");
            var back = MatchBack("Главное меню", "replay-back", CloseReplayLibrary, withIcon: true);
            var title = LobbyText("Повторы", 42);
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            page.Add(title);

            var columns = ReplayRow();
            columns.style.alignItems = Align.Stretch;
            columns.style.flexGrow = 1;
            columns.style.minHeight = 0;
            page.Add(columns);

            var left = LobbyPanel();
            left.style.flexGrow = 3;
            left.style.flexBasis = 0;
            left.style.marginRight = 20;
            columns.Add(left);

            var details = MatchSidebar();
            columns.Add(details);
            FitMatchMenuColumns(page, columns, left, details);

            var header = ReplayRow();
            header.AddToClassList("match-menu-header");
            AddReplayTableCells(header, "Название", "Карта", "Игроки", "Длительность", "Дата", header: true);
            left.Add(LobbyText("Записи матчей", 18, LobbyCyan));
            left.Add(header);
            var records = new ScrollView(ScrollViewMode.Vertical);
            records.style.flexGrow = 1;
            left.Add(records);
            var footer = MatchMenuActions();
            footer.style.justifyContent = Justify.SpaceBetween;
            footer.Add(back);
            var actions = MatchMenuActions();
            actions.style.marginTop = 0;
            actions.style.maxWidth = Length.Percent(100);
            footer.Add(actions);
            page.Add(footer);

            var focus = back;
            try
            {
                var tickets = RetainLatestAutomaticReplay();
                var (recordings, last) = LocalReplays.Read();
                var pending = tickets.Where(ticket => ticket.Metadata != null &&
                    !recordings.Any(entry => entry.Match.Id == ticket.Id)).ToDictionary(ticket => ticket.Id);
                var entries = recordings.Concat(pending.Values.Select(ticket => new MatchReplayLibrary.Entry
                {
                    Match = ticket.Metadata, Title = ticket.Title ?? MatchReplayLibrary.DefaultTitle(ticket.Metadata), Saved = ticket.Pinned
                })).OrderByDescending(entry => entry.Match.StartedAt).ToArray();
                var selected = entries.FirstOrDefault(entry => entry.Match.Id == selectedReplay) ?? entries.FirstOrDefault();
                selectedReplay = selected?.Match.Id;
                foreach (var entry in entries)
                {
                    var match = entry.Match;
                    var row = new Button { name = "replay-" + match.Id.ToString("N") };
                    row.AddToClassList("match-menu-row");
                    row.EnableInClassList("match-menu-selected", entry == selected);
                    void Select()
                    {
                        if (selectedReplay == match.Id) return;
                        selectedReplay = match.Id;
                        foreach (var other in records.Query<Button>().ToList())
                            other.EnableInClassList("match-menu-selected", other == row);
                        details.Clear();
                        actions.Clear();
                        if (replayPreviewTexture) Destroy(replayPreviewTexture);
                        replayPreviewTexture = null;
                        FillReplayDetails(details, actions, entry,
                            pending.TryGetValue(match.Id, out var ticket) ? ticket : null);
                        menuNavigation.UpdateHints();
                    }
                    row.clicked += Select;
                    row.RegisterCallback<FocusInEvent>(_ => Select());
                    row.RegisterCallback<NavigationSubmitEvent>(evt => {
                        Select();
                        var watch = actions.Q<Button>("replay-watch");
                        if (watch?.enabledInHierarchy == true) menuNavigation.ActivateElement(watch);
                        evt.StopImmediatePropagation();
                    }, TrickleDown.TrickleDown);
                    string tag = pending.TryGetValue(match.Id, out var waiting) ?
                        ReplayTicketExpired(waiting) ? "   ·   Срок хранения истёк" : "   ·   Ожидает загрузки" :
                        match.Id == last ? "   ·   Последний" : "";
                    AddReplayTableCells(row, entry.Title + tag,
                        match.MapName, match.Players.Length.ToString(), ReplayTime(PlayableRuntime.MatchSecondsAt(match.CutoffTick ?? match.LastTick)),
                        match.StartedAt.ToLocalTime().ToString("dd.MM.yyyy"), header: false);
                    records.Add(row);
                    if (entry == selected) focus = row;
                }

                if (selected == null)
                    details.Add(LobbyText("Записей пока нет.", 14, Muted));
                else
                    FillReplayDetails(details, actions, selected,
                        pending.TryGetValue(selected.Match.Id, out var ticket) ? ticket : null);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException)
            {
                details.Add(LobbyText("Не удалось открыть список повторов.", 14, Muted));
                Debug.LogWarning("Библиотека повторов: " + error.Message);
            }

            menuNavigation.Start = null;
            menuNavigation.SetScope(page, CloseReplayLibrary, focus);
        }

        private void FillReplayDetails(VisualElement details, VisualElement actions, MatchReplayLibrary.Entry entry,
            ReplayTicket pending)
        {
            var match = entry.Match;
            details.Add(LobbyText(entry.Title, 20));
            if (entry.Title != match.MapName) details.Add(LobbyText(match.MapName, 16, Muted));
            var map = ReplayMap(match);
            if (map != null)
            {
                replayPreviewTexture = PlayableTacticalMapTerrain.LoadPackagedTexture(map);
                var preview = new PlayableMapSurface(map, replayPreviewTexture);
                SetLobbyMapMarks(preview, map);
                var frame = LobbyPreviewFrame(preview);
                frame.style.maxHeight = 182;
                details.Add(frame);
            }
            details.Add(LobbyText(match.Players.Length + " · " +
                ReplayTime(PlayableRuntime.MatchSecondsAt(match.CutoffTick ?? match.LastTick)) + " · " +
                match.StartedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm"), 13));
            if (match.Interrupted) details.Add(LobbyText("Матч прерван", 12, Muted));
            if (match.LeftEarly) details.Add(LobbyText("До выхода", 12, Muted));

            var header = ReplayRow();
            header.Add(ReplayCell("Никнейм", 44, Muted));
            header.Add(ReplayCell("Команда", 27, Muted));
            header.Add(ReplayCell("Бонус HP", 29, Muted));
            details.Add(header);
            var players = new ScrollView(ScrollViewMode.Vertical);
            players.style.flexGrow = 1;
            details.Add(players);
            foreach (var player in match.Players)
            {
                var row = ReplayRow();
                row.style.height = 24;
                row.style.flexShrink = 0;
                var color = Ink;
                if (player.Color >= 0 && player.Color < NativeLobbyConfiguration.ColorHex.Length &&
                    ColorUtility.TryParseHtmlString(NativeLobbyConfiguration.ColorHex[player.Color], out var paint))
                    color = paint;
                row.Add(ReplayCell(player.Name, 44, color));
                row.Add(ReplayCell(player.Team.ToString(), 27, Ink));
                row.Add(ReplayCell(player.Handicap > 0 ? "+" + player.Handicap + "%" : "—", 29, Ink));
                players.Add(row);
            }

            if (pending != null)
            {
                details.Add(LobbyText(ReplayTicketExpired(pending) ? "Срок хранения истёк" : "Ожидает загрузки", 12, Muted));
                if (!pending.Pinned)
                    actions.Add(ReplayAction("Сохранить", 112, MenuActionIcon.Kind.Save, () =>
                    {
                        pending.Pinned = true;
                        if (!LocalReplays.Save(match.Id)) LocalReplayTickets.Save(pending);
                        ShowReplayLibrary();
                    }));
                actions.Add(ReplayAction("Переименовать", 148, MenuActionIcon.Kind.Rename, () => EditReplay(entry, delete: false, pending: true)));
                actions.Add(ReplayAction("Удалить", 96, MenuActionIcon.Kind.Delete, () => EditReplay(entry, delete: true, pending: true)));
                return;
            }
            if (!entry.Saved)
                actions.Add(ReplayAction("Сохранить", 112, MenuActionIcon.Kind.Save, () => { LocalReplays.Save(match.Id); ShowReplayLibrary(); }));
            actions.Add(ReplayAction("Переименовать", 148, MenuActionIcon.Kind.Rename, () => EditReplay(entry, delete: false)));
            actions.Add(ReplayAction("Удалить", 96, MenuActionIcon.Kind.Delete, () => EditReplay(entry, delete: true)));
            var watch = MenuActionIcon.Attach(OrbitalTheme.Action("Смотреть повтор", () => OpenReplayPlayback(entry, map), "replay-watch", true), MenuActionIcon.Kind.Play);
            watch.SetEnabled(map != null);
            actions.Add(watch);
            MatchPadHint(watch, "A");
            if (map == null) details.Add(LobbyText("Требуется исходная версия карты.", 12, Muted));
        }

        private void EditReplay(MatchReplayLibrary.Entry entry, bool delete, bool pending = false)
        {
            var invoker = root.focusController?.focusedElement as VisualElement;
            replayEditOpen = true;
            var overlay = MatchMenuDialog(replayScreen, delete ? "Удалить запись?" : "Название повтора", out var dialog);
            var title = new TextField { value = entry.Title, maxLength = 100 };
            title.style.display = delete ? DisplayStyle.None : DisplayStyle.Flex;
            StyleLobbyField(title);
            dialog.Add(title);
            var buttons = MatchMenuActions();
            void Cancel()
            {
                replayEditOpen = false;
                overlay.RemoveFromHierarchy();
                menuNavigation.SetScope(replayScreen, CloseReplayLibrary, invoker);
            }
            var apply = OrbitalTheme.Action(delete ? "Удалить" : "Сохранить", () =>
            {
                Guid id = entry.Match.Id;
                bool changed = delete
                    ? (pending && LocalReplayTickets.Remove(id)) || LocalReplays.Delete(id)
                    : (pending && LocalReplayTickets.Rename(id, title.value)) || LocalReplays.Rename(id, title.value);
                if (changed) ShowReplayLibrary();
            }, "replay-edit-submit", true);
            MenuActionIcon.Attach(apply, delete ? MenuActionIcon.Kind.Delete : MenuActionIcon.Kind.Save);
            title.RegisterValueChangedCallback(change => apply.SetEnabled(!string.IsNullOrWhiteSpace(change.newValue)));
            var cancel = MatchCancel(Cancel, "replay-edit-cancel");
            buttons.Add(cancel);
            buttons.Add(apply);
            dialog.Add(buttons);
            menuNavigation.SetScope(overlay, Cancel, delete ? cancel : (VisualElement)title);
        }

        private void CloseReplayLibrary()
        {
            ReleaseReplayLibraryUi();
            selectedReplay = null;
            if (nativeMainMenu?.ScreenRoot != null)
            {
                nativeMainMenu.RestoreFocus(nativeMainMenu.ScreenRoot.Q<Button>("main-replays"));
            }
            else ShowMainMenu();
        }

        private void ReleaseReplayLibraryUi()
        {
            replayScreen?.RemoveFromHierarchy();
            replayScreen = null;
            replayEditOpen = false;
            if (replayPreviewTexture) Destroy(replayPreviewTexture);
            replayPreviewTexture = null;
        }

        private static PlayableProfile ReplayMap(MatchReplayLibrary.Recording recording)
        {
            if (recording.Balance == null) return null;
            var options = new NativeLobbyConfiguration { AiTestMap = recording.MapName == AiTestLobbyName };
            if (!options.AiTestMap)
            {
                var choice = LanMaps.FirstOrDefault(item => item.Name == recording.MapName);
                if (choice == null) return null;
                ConfigureLanMap(options, choice);
            }
            var terrain = CreateLobbyTerrain(options,recording.MapRevision);
            return terrain.Id == recording.MapId &&
                terrain.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) == recording.MapRevision
                ? PlayableProfile.Create(recording.Balance, terrain, recording.ProfileLabel) : null;
        }

        private static VisualElement ReplayRow() =>
            new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };

        private Button ReplayAction(string text, int minWidth, MenuActionIcon.Kind icon, Action action)
        {
            var button = MenuActionIcon.Attach(LobbyAction(text, action), icon);
            button.style.width = StyleKeyword.Auto;
            button.style.minWidth = minWidth;
            button.style.marginRight = StyleKeyword.Null;
            return button;
        }

        private static Label ReplayCell(string text, float width, Color color)
        {
            var label = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.style.width = Length.Percent(width);
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            label.tooltip = text;
            label.style.paddingLeft = 4;
            label.style.marginLeft = label.style.marginRight = 0;
            label.style.color = color;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            label.style.overflow = Overflow.Hidden;
            label.style.textOverflow = TextOverflow.Ellipsis;
            return label;
        }

        private static void AddReplayTableCells(VisualElement row, string title, string map, string players,
            string duration, string date, bool header)
        {
            var color = header ? Muted : Ink;
            row.Add(ReplayCell(title, 35, color));
            row.Add(ReplayCell(map, 22, color));
            row.Add(ReplayCell(players, 11, color));
            row.Add(ReplayCell(duration, 16, color));
            row.Add(ReplayCell(date, 16, color));
        }

        private static string ReplayTime(double seconds)
        {
            var time = TimeSpan.FromSeconds(seconds);
            return ((int)time.TotalMinutes).ToString("00") + ":" + time.Seconds.ToString("00");
        }
    }
}
