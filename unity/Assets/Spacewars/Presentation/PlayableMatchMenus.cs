using System;
using System.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private const float LobbyMapSidebarWidth = 431;
        private const float LobbyPreviewMaximum = 389;
        private const string LastMatchMap = "last-match-map";
        private void RememberMatchMap(string key)
        {
#if UNITY_EDITOR
            if (Application.isBatchMode) return;
#endif
            PlayerPrefs.SetString(LastMatchMap, key);
            PlayerPrefs.Save();
        }

        private TextField RoomPasswordField(string caption)
        {
            var field = new TextField(caption) { name = "lan-room-password", maxLength = 64, isPasswordField = true };
            StyleLobbyField(field);
            field.labelElement.style.minWidth = 160;
            return field;
        }

        private void AskRoomPassword(LanAnnouncement room, System.Net.IPEndPoint endpoint, string error = "")
        {
            var overlay = MatchMenuDialog(lanScreen, "Вход в матч", out var panel);
            panel.Add(LobbyText(room.Name, 18));
            var password = RoomPasswordField("Пароль матча");
            panel.Add(password);
            panel.Add(LobbyText(error, 14, Amber));
            var actions = MatchMenuActions();
            panel.Add(actions);
            void Cancel()
            {
                overlay.RemoveFromHierarchy();
                menuNavigation.SetScope(lanScreen, BackFromLan, lanRooms.Q<Button>("lan-join-" + room.RoomId) ?? catalogJoin);
            }
            actions.Add(MatchCancel(Cancel, "lan-password-cancel"));
            actions.Add(MenuActionIcon.Attach(OrbitalTheme.Action("Подключиться", () => JoinLanRoom(room, endpoint, password.value), "lan-password-submit", true), MenuActionIcon.Kind.Connect));
            menuNavigation.SetScope(overlay, Cancel, password);
        }

        private string selectedCatalogRoom, catalogPreviewMap;
        private Button catalogJoin;
        private VisualElement catalogStats, catalogOffline, catalogColumns;
        private readonly Label[] catalogCounts = new Label[4];

        private VisualElement BuildInternetActivity()
        {
            catalogStats = ReplayRow();
            catalogStats.name = "lan-catalog-stats";
            catalogStats.style.alignItems = Align.FlexStart;
            catalogStats.style.flexBasis = 0;
            catalogStats.style.flexGrow = 4;
            catalogStats.style.minWidth = 244;
            catalogStats.style.marginLeft = catalogStats.style.marginRight = 8;
            string[] captions = { "Ждут старта", "Идут сейчас", "Начались за 24 часа", "Начались за 7 дней" };
            for (int i = 0; i < captions.Length; i++)
            {
                var cell = new VisualElement();
                cell.style.alignItems = Align.Center;
                cell.style.minWidth = i < 2 ? 52 : 70;
                cell.style.flexGrow = 1;
                cell.style.flexShrink = 1;
                cell.style.paddingLeft = cell.style.paddingRight = 2;
                var count = catalogCounts[i] = LobbyText("—", 16, LobbyCyan);
                var caption = LobbyText(captions[i], 12, Ink);
                count.style.unityTextOutlineColor = caption.style.unityTextOutlineColor = Color.black;
                count.style.unityTextOutlineWidth = caption.style.unityTextOutlineWidth = .35f;
                count.style.textShadow = caption.style.textShadow = new TextShadow { color = Color.black, blurRadius = 1.5f };
                count.style.marginTop = count.style.marginBottom = 0;
                caption.style.marginTop = caption.style.marginBottom = 0;
                count.style.paddingTop = count.style.paddingBottom = 0;
                caption.style.paddingTop = caption.style.paddingBottom = 0;
                caption.style.marginLeft = caption.style.marginRight = 0;
                caption.style.paddingLeft = caption.style.paddingRight = 0;
                caption.style.unityTextAlign = TextAnchor.UpperCenter;
                cell.Add(count);
                cell.Add(caption);
                catalogStats.Add(cell);
            }
            return catalogStats;
        }

        private void BuildCatalogOfflinePanel(VisualElement content)
        {
            catalogOffline = LobbyPanel();
            catalogOffline.name = "lan-catalog-offline";
            catalogOffline.style.flexGrow = 1;
            catalogOffline.style.alignItems = Align.Center;
            catalogOffline.style.justifyContent = Justify.Center;
            catalogOffline.Add(LobbyText("Игра через интернет недоступна", 24, Amber));
            catalogOffline.Add(LobbyText("Нет связи с сервером. Можно продолжить в локальной сети.", 16));
            var actions = MatchMenuActions();
            actions.Add(OrbitalTheme.Action("Перейти в LAN", () => SetLanMode(false), "lan-offline-local"));
            actions.Add(OrbitalTheme.Action("Повторить", () => SetLanMode(true), "lan-offline-retry", true));
            actions.Q<Button>("lan-offline-local").SetEnabled(!lanResumeCatalog);
            catalogOffline.Add(actions);
            content.Add(catalogOffline);
        }

        private void UpdateActivity(InternetCatalogActivity activity)
        {
            catalogCounts[0].text = activity?.Waiting.ToString() ?? "—";
            catalogCounts[1].text = activity?.Playing.ToString() ?? "—";
            catalogCounts[2].text = activity?.Day.ToString() ?? "—";
            catalogCounts[3].text = activity?.Week.ToString() ?? "—";
        }

        private void SetCatalogOffline(bool offline)
        {
            var focused = root.focusController?.focusedElement as VisualElement;
            bool hadFocus = focused != null && catalogOffline.Contains(focused);
            catalogOffline.style.display = offline ? DisplayStyle.Flex : DisplayStyle.None;
            catalogColumns.style.display = offline ? DisplayStyle.None : DisplayStyle.Flex;
            catalogStats.style.display = lanInternet && !offline ? DisplayStyle.Flex : DisplayStyle.None;
            if (offline && !hadFocus && menuNavigation.Scope == lanScreen &&
                (!NativeMenuNavigation.Visible(root.focusController?.focusedElement as VisualElement) || catalogColumns.Contains(root.focusController?.focusedElement as VisualElement)))
                menuNavigation.Focus(catalogOffline.Q<Button>("lan-offline-retry"));
            if (!offline && hadFocus) menuNavigation.Focus(lanScreen.Q<Button>("lan-mode-internet"));
        }
        private Label catalogMode;
        private VisualElement catalogPreview;
        private Texture2D catalogTexture;

        private Button MatchBack(string caption, string name, Action action, bool withIcon = false)
        {
            var button = LobbyAction(caption, action);
            button.name = name;
            if (withIcon) MenuActionIcon.Attach(button, MenuActionIcon.Kind.Back);
            MatchPadHint(button, "B");
            return button;
        }

        private Button MatchCancel(Action cancel, string name)
        {
            var button = OrbitalTheme.Action("Отмена", cancel, name);
            MatchPadHint(button, "B");
            return button;
        }

        private static VisualElement MatchMenuActions()
        {
            var bar = ReplayRow();
            bar.AddToClassList("match-menu-actions");
            bar.style.flexWrap = Wrap.Wrap;
            bar.style.flexShrink = 0;
            bar.style.justifyContent = Justify.FlexEnd;
            bar.style.marginTop = 8;
            return bar;
        }

        private VisualElement MatchMenuDialog(VisualElement page, string title, out VisualElement body)
        {
            var overlay = new VisualElement();
            overlay.AddToClassList("lobby-spatial-navigation");
            overlay.style.position = Position.Absolute;
            overlay.style.top = overlay.style.bottom = overlay.style.left = overlay.style.right = 0;
            overlay.style.backgroundColor = new Color(.015f, .03f, .04f, .82f);
            overlay.style.justifyContent = Justify.Center;
            overlay.style.alignItems = Align.Center;
            body = LobbyPanel();
            body.style.width = 480;
            body.style.maxWidth = Length.Percent(95);
            body.Add(LobbyText(title, 24));
            overlay.Add(body);
            page.Add(overlay);
            return overlay;
        }

        private VisualElement MatchSidebar()
        {
            var panel = LobbyPanel();
            panel.AddToClassList("match-menu-sidebar");
            return panel;
        }

        private static bool FitMatchSidebar(VisualElement panel, float viewportWidth)
        {
            bool stacked = viewportWidth > 0 && viewportWidth < 1000;
            panel.EnableInClassList("match-menu-sidebar--stacked", stacked);
            return stacked;
        }

        private static void SizeMatchSidebar(VisualElement panel, bool narrow, bool lobbyLayout = false)
        {
            panel.style.width = narrow ? Length.Percent(100) : lobbyLayout ? LobbyMapSidebarWidth : 340;
            panel.style.maxWidth = narrow ? Length.Percent(100) : Length.Percent(38);
        }

        private static void FitMatchMenuColumns(VisualElement page, VisualElement columns, VisualElement list, VisualElement details, bool lobbyLayout = false)
        {
            page.RegisterCallback<GeometryChangedEvent>(evt => {
                bool narrow = FitMatchSidebar(details, evt.newRect.width);
                columns.style.flexDirection = narrow ? FlexDirection.Column : FlexDirection.Row;
                list.style.marginRight = narrow ? 0 : 14;
                list.style.marginBottom = narrow ? 6 : 0;
                details.style.flexGrow = narrow ? 2 : 0;
                SizeMatchSidebar(details, narrow, lobbyLayout);
                list.style.flexGrow = 3;
                details.style.minHeight = list.style.minHeight = 0;
            });
        }

        private void MatchPadHint(Button button, string pad)
        {
            if (button.Q<MenuActionIcon>() == null && !string.IsNullOrEmpty(button.text))
            {
                var caption = new Label(button.text) { pickingMode = PickingMode.Ignore };
                caption.style.whiteSpace = WhiteSpace.NoWrap;
                button.text = "";
                button.Add(caption);
            }
            new NativeControllerGlyph(pad, () => MenuPad, false).AttachToButton(button);
        }

        private void BuildCatalogTable(VisualElement content)
        {
            var columns = catalogColumns = ReplayRow();
            columns.style.alignItems = Align.Stretch;
            columns.style.flexGrow = 1;
            columns.style.minHeight = 0;
            content.Add(columns);
            var list = LobbyPanel();
            list.style.flexBasis = 0;
            list.style.flexGrow = 3;
            columns.Add(list);
            list.Add(LobbyText("Матчи в ожидании старта", 18, LobbyCyan));
            var header = ReplayRow();
            header.AddToClassList("match-menu-header");
            CatalogCells(header, "Название матча", "Карта", "Занято / всего", "Свободно", Muted);
            list.Add(header);
            lanRooms = OrbitalTheme.Scroll();
            lanRooms.name = "lan-rooms";
            lanRooms.style.flexGrow = 1;
            list.Add(lanRooms);
            var details = MatchSidebar();
            SizeMatchSidebar(details, false, lobbyLayout: true);
            details.style.paddingTop = details.style.paddingBottom = 12;
            columns.Add(details);
            details.Add(LobbyText("Миникарта", 18, LobbyCyan));
            catalogPreview = new VisualElement { name = "lan-catalog-preview" };
            catalogPreview.style.flexGrow = 1;
            details.Add(catalogPreview);
            catalogMode = LobbyText("", 14, Muted);
            details.Add(catalogMode);
            FitMatchMenuColumns(lanScreen, columns, list, details, lobbyLayout: true);
            catalogPreviewMap = null;
            catalogPreview.RegisterCallback<DetachFromPanelEvent>(_ => {
                if (catalogTexture) Destroy(catalogTexture);
                catalogTexture = null;
            });
        }

        private static void CatalogCells(VisualElement row, string title, string map, string occupied, string free, Color color)
        {
            row.Add(ReplayCell(title, 34, color));
            row.Add(ReplayCell(map, 32, color));
            row.Add(ReplayCell(occupied, 19, color));
            row.Add(ReplayCell(free, 15, color));
        }

        private void SelectCatalogRoom(string id)
        {
            selectedCatalogRoom = id;
            var selected = id != null && lanKnown.TryGetValue(id, out var item) ? item.Room : null;
            catalogJoin.SetEnabled(selected != null && (selected.Free > 0 || selected.SpectatorSpace) && !lanResumeCatalog);
            foreach (var row in lanRooms.Query<Button>().ToList())
                row.EnableInClassList("match-menu-selected", row.name == "lan-join-" + id);
            catalogMode.text = selected?.Domination is bool domination
                ? (domination ? "Доминирование" : "Уничтожение") : "";
            string mapName = selected?.Map ?? "";
            if (catalogPreviewMap == mapName) return;
            catalogPreviewMap = mapName;
            catalogPreview.Clear();
            if (catalogTexture) Destroy(catalogTexture);
            catalogTexture = null;
            var choice = LanMaps.FirstOrDefault(map => map.Name == mapName);
            if (choice == null)
            {
                catalogPreview.Add(LobbyText(selected == null ? "Выберите матч" : "Карта недоступна", 14, Muted));
                return;
            }
            EnsureBalanceStore();
            var setup = new NativeLobbyConfiguration { NetworkRoom = true };
            ConfigureLanMap(setup, choice);
            var mapProfile = ComposeLobbyProfile(balanceStore.ReleasedProfile, setup);
            catalogTexture = PlayableTacticalMapTerrain.LoadPackagedTexture(mapProfile);
            var preview = new PlayableMapSurface(mapProfile, catalogTexture);
            SetLobbyMapMarks(preview, mapProfile);
            var frame = LobbyPreviewFrame(preview);
            frame.AddToClassList("lan-catalog-preview-frame");
            frame.style.marginTop = frame.style.marginBottom = 10;
            catalogPreview.Add(frame);
        }

        private void JoinSelectedRoom()
        {
            if (!lanResumeCatalog && selectedCatalogRoom != null && lanKnown.TryGetValue(selectedCatalogRoom, out var item)
                && (item.Room.Free > 0 || item.Room.SpectatorSpace) && !item.Room.InProgress)
            {
                if (item.Room.RequiresPassword) AskRoomPassword(item.Room, item.Endpoint);
                else JoinLanRoom(item.Room, item.Endpoint);
            }
        }

        private void PaintLanCatalog()
        {
            var focused = root.focusController?.focusedElement as VisualElement;
            bool listHadFocus = focused != null && lanRooms.Contains(focused);
            string previouslySelected = selectedCatalogRoom;
            lanRooms.Clear();
            var ordered = lanKnown.Values.Where(item => !item.Room.InProgress)
                .OrderBy(item => item.Room.Name).ThenBy(item => item.Room.RoomId).ToArray();
            foreach (var item in ordered)
            {
                var room = item.Room;
                var row = new Button { name = "lan-join-" + room.RoomId };
                row.AddToClassList("match-menu-row");
                int capacity = room.Capacity > 0 ? room.Capacity : LanMaps.FirstOrDefault(map => map.Name == room.Map)?.Starts ?? 0;
                string slots = capacity >= Math.Max(1, room.Free) ? (capacity - room.Free) + "/" + capacity : "—";
                CatalogCells(row, room.Name, room.Map, slots, room.Free.ToString(), Ink);
                if (room.RequiresPassword)
                {
                    var title = row.Q<Label>();
                    var nameCell = new VisualElement { pickingMode = PickingMode.Ignore };
                    nameCell.style.width = title.style.width;
                    nameCell.style.height = Length.Percent(100);
                    nameCell.style.flexDirection = FlexDirection.Row;
                    nameCell.style.alignItems = Align.Center;
                    title.RemoveFromHierarchy();
                    row.Insert(0, nameCell);
                    title.style.width = StyleKeyword.Auto;
                    title.style.flexGrow = 1;
                    title.style.minWidth = 0;
                    title.tooltip = "Вход по паролю · " + room.Name;
                    var icon = new VisualElement { pickingMode = PickingMode.Ignore };
                    icon.style.marginLeft = 4;
                    icon.style.marginRight = 2;
                    icon.style.flexShrink = 0;
                    icon.style.width = 13;
                    icon.style.height = 16;
                    icon.generateVisualContent += ctx => {
                        var pen = ctx.painter2D;
                        pen.strokeColor = Amber;
                        pen.lineWidth = 1.6f;
                        pen.BeginPath(); pen.Arc(new Vector2(6.5f,6),4,180,360); pen.Stroke();
                        pen.BeginPath(); pen.MoveTo(new Vector2(1,7)); pen.LineTo(new Vector2(12,7));
                        pen.LineTo(new Vector2(12,15)); pen.LineTo(new Vector2(1,15)); pen.ClosePath(); pen.Stroke();
                    };
                    nameCell.Add(icon);
                    nameCell.Add(title);
                }
                row.clicked += () => SelectCatalogRoom(room.RoomId);
                row.RegisterCallback<FocusInEvent>(_ => SelectCatalogRoom(room.RoomId));
                row.RegisterCallback<NavigationSubmitEvent>(evt => {
                    if (selectedCatalogRoom == room.RoomId) JoinSelectedRoom();
                    evt.StopImmediatePropagation();
                }, TrickleDown.TrickleDown);
                lanRooms.Add(row);
            }
            if (ordered.Length == 0) lanRooms.Add(LobbyText("Открытых комнат пока нет", 14, Muted));
            bool lostSelection = previouslySelected != null && !ordered.Any(item => item.Room.RoomId == previouslySelected);
            string next = lostSelection ? null : previouslySelected ?? ordered.FirstOrDefault().Room?.RoomId;
            SelectCatalogRoom(next);
            if (listHadFocus)
                menuNavigation.Focus(next == null ? lanScreen.Q<Button>(lanInternet ? "lan-mode-internet" : "lan-mode-local") : lanRooms.Q<Button>("lan-join-" + next));
        }

        private bool CatalogShortcut(Gamepad pad)
        {
            if (menuNavigation.Scope != lanScreen || lanRooms == null || menuNavigation.EditingText) return false;
            if (pad.leftShoulder.wasPressedThisFrame && lanInternet) SetLanMode(false);
            else if (pad.rightShoulder.wasPressedThisFrame && !lanInternet) SetLanMode(true);
            else if (pad.buttonWest.wasPressedThisFrame && lanScreen.Q<Button>("lan-create").enabledInHierarchy) ShowLanCreation();
            else return false;
            return true;
        }

        private bool CatalogShortcut(KeyDownEvent evt)
        {
            if (menuNavigation.Scope != lanScreen || lanRooms == null) return false;
            if (evt.ctrlKey && evt.keyCode == KeyCode.LeftArrow && lanInternet) SetLanMode(false);
            else if (evt.ctrlKey && evt.keyCode == KeyCode.RightArrow && !lanInternet) SetLanMode(true);
            else if (evt.keyCode == KeyCode.N && lanScreen.Q<Button>("lan-create").enabledInHierarchy) ShowLanCreation();
            else return false;
            return true;
        }
    }
}
