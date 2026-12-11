using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.InputSystem;
using Spacewars.Simulation.Ai;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private const int LanProtocolVersion = 10;
        private const string DefaultInternetEndpoint = "tls://spacewars.afonasev.tech:42544";
        private const string LanKeyboardName = "lan-keyboard-name";
        private const string LanMapName = MossHighlandMap.DisplayName;
        private LanRoomDiscovery lanSearch;
        private LanRoomHost lanHost;
        private LanRoomGuest lanGuest;
        private VisualElement lanScreen, lanRooms;
        private ScrollView lanRosterRows;
        private VisualElement lanMapPanel, lanPreviewSlot;
        private DropdownField lanMapChoice;
        private Texture2D lanPreviewTexture;
        private VisualElement lanModeSlot;
        private bool lanHasRelays, lanDisplayedDomination;
        private readonly Dictionary<int, int> lanScreenSlots = new();
        private ScrollView lanChatHistory;
        private Label lanMapStory, lanRoomChat;
        private TextField lanRoomMessage;
        private readonly Queue<string> roomChatLines = new Queue<string>();
        private Label createRoomStatus, lanStatus, lanRoster, lanMap, lanTitle;
        private TextField createRoomPassword;
        private Toggle allowSpectators;
        private (LanAnnouncement Room, IPEndPoint Endpoint) pendingPasswordRoom;
        private string lanRoomNotice, lanValidatedMap, lanRosterBlocker;
        private int lanValidatedRevision = -1;
        private Button lanStart, lanAddBot, lanJoin;
        private int lanRosterRevision = -1;
        private string lanRosterMap;
        private ThermalRearYards? lanPreviewYards;
        private LanRoomState lanLastRoomWithError;
        private int[] lanPadIds = Array.Empty<int>();
        private int lanKeyboardControl = 0;
        private readonly Dictionary<int, Gamepad> lanPads = new Dictionary<int, Gamepad>();
        private readonly HashSet<int> lanConfirmedControls = new HashSet<int>();
        private TextField lanName, lanRoomName;
        private string lanVersion;
        private double lanNextSearch;
        private bool lanPreparingGuest, lanInternet;
        private InternetRoomService internetRooms;
        private CancellationTokenSource internetSearch;
        private Task<InternetCatalogSnapshot> internetListings;
        private bool internetReady;

        internal static InternetRoomService ReadInternetRoomService()
        {
            string address = Environment.GetEnvironmentVariable("SPACEWARS_INTERNET_SERVICE");
            string pin = null;
            bool relay = false, blockDirect = false;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            var arguments = Environment.GetCommandLineArgs();
            string Value(string name)
            {
                int index = Array.IndexOf(arguments, name);
                return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
            }
            address = Value("-internetService") ?? address;
            pin = Value("-internetServicePin");
            relay = arguments.Contains("-internetForceRelay");
            blockDirect = arguments.Contains("-internetBlockDirect");
#endif
            if (!Uri.TryCreate(address ?? DefaultInternetEndpoint, UriKind.Absolute, out var uri) || uri.Scheme != "tls" ||
                uri.Port < 1 || !string.IsNullOrEmpty(uri.UserInfo) || pin != null && !InternetRoomService.IsPin(pin))
                return null;
            return new InternetRoomService(uri, pin, relay, blockDirect);
        }
        private PlayableProfile lanBalance;
        private OfflineParticipant[] lanParticipants;
        private NavGeometry lanPublicGeometry;
        private MatchResult lanResult;
        private bool lanReturnToRoom, lanResumeCatalog;
        private PlayableBootstrap lanMenuSeat;
        private Button lanManualPause, lanResumeMatch, lanLeaveMatch, leaveObserverMatch;
        private VisualElement lanPauseBanner;
        private Label lanBannerTitle, lanBannerPlayer, lanBannerTime, lanSignalPadHint;
        private double nextReconnect;
        private double? observedHostLoss;
        private VisualElement lanSignalBar;
        private PlayableCommandKind? lanSignalKind;
        private bool lanSignalMap, lanSignalRegistered, lanSignalPad;
        private Label lanSignalPadChoice;
        private static readonly (PlayableCommandKind Kind, string Label)[] LanSignalChoices =
        {
            (PlayableCommandKind.SignalAttack, "Атака"),
            (PlayableCommandKind.SignalDefend, "Защита"),
            (PlayableCommandKind.SignalRecon, "Разведка")
        };
        private VisualElement lanExclusions;
        private readonly Dictionary<string, (LanAnnouncement Room, IPEndPoint Endpoint, double Seen)> lanKnown =
            new Dictionary<string, (LanAnnouncement, IPEndPoint, double)>();

        private MatchResult CurrentMatchResult => runtime?.Result ?? (localCoordinator ?? this).lanResult;
        private bool RemoteMatch => (localCoordinator ?? this).lanGuest?.Start != null;
        private bool LanMatch => (localCoordinator ?? this).lanHost != null || RemoteMatch;
        private LanRoomGuest LanGuest => (localCoordinator ?? this).lanGuest;
        private bool InNetworkMatch
        {
            get
            {
                var coordinator = localCoordinator ?? this;
                return !coordinator.inLobby && !coordinator.preparing && coordinator.LanMatch
                    && coordinator.CurrentMatchResult == null;
            }
        }

        private (bool active, int? milliseconds) ReadHostPing() =>
            (InNetworkMatch, LanGuest is LanRoomGuest guest ? guest.HostPingMilliseconds : 0);
        private int[] LanLocalSeats => lanGuest?.Start?.Seats ?? lanHost?.LocalSeats ?? Array.Empty<int>();
        private int[] LanLocalControls => lanGuest?.Start?.Controls ?? lanHost?.LocalControls ?? Array.Empty<int>();

        private string ReadLanVersion()
        {
            string version = Application.version;
            var path = Path.Combine(Application.streamingAssetsPath, "TestBuildIdentity.json");
            if (File.Exists(path))
            {
                var identity = JObject.Parse(File.ReadAllText(path));
                var source = (string)identity["SourceRevision"];
                if (!string.IsNullOrEmpty(source)) version += "–" + source.Substring(0, Math.Min(9, source.Length));
            }
            return version + " / LAN " + LanProtocolVersion;
        }

        private void OpenLanGames()
        {
            nativeMainMenu.ScreenRoot.style.display = DisplayStyle.None;
            lanInternet = false;
            ShowLanCatalog();
        }

        private VisualElement OpenLanCard(string title, bool room = false)
        {
            CloseLobbyColorPicker(false);
            CloseLobbyScreenPicker(false);
            menuNavigation.Start = null;
            lanScreen?.RemoveFromHierarchy();
            lanScreen = LobbyPage("native-lan-screen");
            lanScreen.style.paddingTop = lanScreen.style.paddingBottom = 16;
            var content = room ? new VisualElement() : LobbyPanel();
            content.name = "native-lan-card";
            content.style.width = 680;
            content.style.maxWidth = Length.Percent(100);
            content.style.alignSelf = Align.Center;
            lanScreen.style.justifyContent = Justify.Center;
            lanScreen.Add(content);
            lanTitle = LobbyText(title, 28);
            lanTitle.enableRichText = false;
            content.Add(lanTitle);
            lanStatus = OrbitalTheme.Text("", "orbital-muted");
            lanStatus.name = "lan-status";
            lanStatus.style.whiteSpace = WhiteSpace.Normal;
            lanStatus.style.color = Amber;
            lanRooms = null;
            lanRoster = null;
            lanRosterRows = null;
            lanRoomChat = null;
            lanRoomMessage = null;
            lanRosterMap = null;
            lanRosterRevision = lanValidatedRevision = -1;
            lanRoomNotice = lanValidatedMap = lanRosterBlocker = null;
            lanPadIds = Array.Empty<int>();
            lanStart = lanAddBot = null;
            return content;
        }

        private void ShowLanCatalog(string message = "", bool resume = false)
        {
            if (!resume) DisposeLanConnections();
            lanResumeCatalog = resume;
            lanVersion = ReadLanVersion();
            var content = OpenLanCard("Сетевая игра", room: true);
            content.style.width = Length.Percent(100);
            content.style.flexGrow = 1;
            content.style.minHeight = 0;
            var modes = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            var local = OrbitalTheme.Action("LAN", () => SetLanMode(false), "lan-mode-local", true);
            var internet = OrbitalTheme.Action("Интернет", () => SetLanMode(true), "lan-mode-internet");
            local.style.minWidth = 88;
            local.style.whiteSpace = WhiteSpace.NoWrap;
            internet.style.whiteSpace = WhiteSpace.NoWrap;
            modes.Add(local);
            modes.Add(internet);
            var catalogHeader = ReplayRow();
            var back = MatchBack("Главное меню", "lan-back", BackFromLan, withIcon: true);
            catalogHeader.Add(back);
            lanTitle.style.marginLeft = 16;
            lanTitle.style.flexGrow = 1;
            catalogHeader.Add(lanTitle);
            content.Add(catalogHeader);
            var filters = ReplayRow();
            filters.style.flexWrap = Wrap.Wrap;
            filters.style.justifyContent = Justify.SpaceBetween;
            filters.Add(modes);
            filters.Add(BuildInternetActivity());
            content.Add(filters);
            lanName = new TextField("Имя игрока") { name = "lan-player-name", maxLength = 24,
                value = PlayerPrefs.GetString(LanKeyboardName, "Игрок") };
            StyleLobbyField(lanName);
            lanName.labelElement.style.fontSize = 14;
            lanName.style.flexBasis = 148;
            lanName.style.flexGrow = 1;
            lanName.style.maxWidth = 280;
            filters.Add(lanName);
            var create = MenuActionIcon.Attach(OrbitalTheme.Action("Создать свой матч", ShowLanCreation, "lan-create"), MenuActionIcon.Kind.Add);
            var returnButton = MenuActionIcon.Attach(OrbitalTheme.Action("Вернуться в матч", ResumeFromLanCatalog, "lan-resume"), MenuActionIcon.Kind.Connect);
            returnButton.SetEnabled(resume);
            returnButton.style.display = resume ? DisplayStyle.Flex : DisplayStyle.None;
            create.SetEnabled(!resume);
            BuildCatalogOfflinePanel(content);
            BuildCatalogTable(content);
            content.Add(lanStatus);
            var actions = MatchMenuActions();
            actions.Add(returnButton);
            actions.Add(create);
            catalogJoin = MenuActionIcon.Attach(OrbitalTheme.Action("Подключиться", JoinSelectedRoom, "lan-join-selected", true), MenuActionIcon.Kind.Connect);
            catalogJoin.SetEnabled(false);
            actions.Add(catalogJoin);
            MatchPadHint(create, "X");
            MatchPadHint(catalogJoin, "A");
            MatchPadHint(local, "LB");
            MatchPadHint(internet, "RB");
            content.Add(actions);
            lanStatus.text = message;
            menuNavigation.SetScope(lanScreen, BackFromLan, resume ? returnButton : create);
            SetLanMode(lanInternet);
            if (!string.IsNullOrEmpty(message)) lanStatus.text = message;
        }

        private void SetLanMode(bool internet)
        {
            if (lanResumeCatalog && internet != lanInternet) return;
            lanInternet = internet;
            catalogStats.style.display = internet ? DisplayStyle.Flex : DisplayStyle.None;
            UpdateActivity(null);
            SetCatalogOffline(false);
            var localMode = lanScreen.Q<Button>("lan-mode-local");
            var internetMode = lanScreen.Q<Button>("lan-mode-internet");
            localMode.EnableInClassList("orbital-primary", !internet);
            internetMode.EnableInClassList("orbital-primary", internet);
            localMode.SetEnabled(!lanResumeCatalog || !internet);
            internetMode.SetEnabled(!lanResumeCatalog || internet);
            StopLanSearch();
            lanKnown.Clear();
            selectedCatalogRoom = null;
            PaintLanCatalog();
            lanNextSearch = 0;
            lanStatus.text = "";
            var create = lanScreen.Q<Button>("lan-create");
            create.SetEnabled(!internet && !lanResumeCatalog);
            if (internet)
            {
                internetRooms ??= ReadInternetRoomService();
                if (internetRooms != null) internetSearch = new CancellationTokenSource();
                lanStatus.text = internetSearch == null ? "Сервис интернет-игр недоступен." : "Поиск интернет-игр…";
                if (internetSearch == null) SetCatalogOffline(true);
                return;
            }
            try { lanSearch = new LanRoomDiscovery(false); }
            catch (SocketException error) { lanStatus.text = "Поиск комнат недоступен: " + error.SocketErrorCode; }
        }

        private void StopLanSearch()
        {
            lanSearch?.Dispose();
            lanSearch = null;
            internetSearch?.Cancel();
            internetSearch?.Dispose();
            internetSearch = null;
            internetListings?.ContinueWith(task => _ = task.Exception, TaskScheduler.Default);
            internetListings = null;
            internetReady = false;
        }

        private void ShowLanCreation()
        {
            string player = SaveLanName();
            if (player == null) return;
            var overlay = MatchMenuDialog(lanScreen, "Создать матч", out var content);
            lanRoomName = new TextField("Название матча") { name = "lan-room-name", maxLength = 48, value = player };
            StyleLobbyField(lanRoomName);
            createRoomPassword = RoomPasswordField("Пароль (необязательно)");
            lanRoomName.labelElement.style.width = createRoomPassword.labelElement.style.width = Length.Percent(48);
            lanRoomName.labelElement.style.minWidth = createRoomPassword.labelElement.style.minWidth = 0;
            content.Add(lanRoomName);
            content.Add(createRoomPassword);
            allowSpectators = new Toggle("Разрешить зрителей") { name = "lan-allow-spectators", value = true };
            content.Add(allowSpectators);
            createRoomStatus = LobbyText("", 14, Amber);
            content.Add(createRoomStatus);
            var actions = MatchMenuActions();
            content.Add(actions);
            void Cancel()
            {
                overlay.RemoveFromHierarchy();
                menuNavigation.SetScope(lanScreen, BackFromLan, lanScreen.Q<Button>("lan-create"));
            }
            actions.Add(MatchCancel(Cancel, "lan-create-cancel"));
            actions.Add(MenuActionIcon.Attach(OrbitalTheme.Action("Создать матч", () => CreateLanRoom(player), "lan-open-room", true), MenuActionIcon.Kind.Add));
            menuNavigation.SetScope(overlay, Cancel, lanRoomName);
        }

        private string SaveLanName()
        {
            var player = lanName.value?.Trim();
            if (string.IsNullOrEmpty(player) || player.Any(char.IsControl))
            {
                lanStatus.text = "Укажите имя игрока.";
                return null;
            }
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if (lanEvidence != null) return player;
#endif
            PlayerPrefs.SetString(LanKeyboardName, player);
            PlayerPrefs.Save();
            return player;
        }

        private void CreateLanRoom(string player)
        {
            var title = lanRoomName.value?.Trim();
            if (string.IsNullOrEmpty(title) || title.Any(char.IsControl)) { createRoomStatus.text = "Укажите название комнаты."; return; }
            EnsureBalanceStore();
            lanBalance = balanceStore.ReleasedProfile;
            var setup = new NativeLobbyConfiguration
            {
                NetworkRoom = true, Participants = new List<NativeLobbyParticipant>
                {
                    new NativeLobbyParticipant { Name = player, Human = true, Team = 1, Color = 0 }
                }
            };
            var lastMap = PlayerPrefs.GetString(LastMatchMap);
            var map = LanMaps.FirstOrDefault(choice => choice.Key == lastMap) ?? LanMaps[0];
            ConfigureLanMap(setup, map);
            try { lanHost = new LanRoomHost(lanVersion, title, map.Name, map.Starts, setup, map.Key, lanInternet ? internetRooms : null, createRoomPassword.value, allowSpectators.value); }
            catch (Exception error) when (InternetRoomService.NetworkError(error) || error is PlatformNotSupportedException)
            {
                Debug.LogWarning(error);
                createRoomStatus.text = "Не удалось открыть комнату.";
                return;
            }
            StopLanSearch();
            BindLanEntryDevice();
            ShowLanRoom(title, true);
        }

        private void JoinLanRoom(LanAnnouncement room, IPEndPoint endpoint, string password = null)
        {
            string player = SaveLanName();
            if (player == null) return;
            pendingPasswordRoom = (room, endpoint);
            try { lanGuest = new LanRoomGuest(endpoint, room.RoomId, lanVersion, player, lanInternet ? internetRooms : null, password); }
            catch (SocketException error) { lanStatus.text = "Не удалось войти в комнату: " + error.SocketErrorCode; return; }
            StopLanSearch();
            BindLanEntryDevice();
            ShowLanRoom(room.Name, false);
            lanStatus.text = "Подключение…";
        }

        private void BindLanEntryDevice()
        {
            if (menuNavigation.UsingGamepad && MenuPad is Gamepad pad)
            {
                lanPads[0] = pad;
                lanKeyboardControl = -1;
            }
        }

        private void ShowLanRoom(string title, bool host)
        {
            var content = OpenLanCard(title, room: true);
            content.style.width = Length.Percent(100);
            content.style.flexGrow = 1;
            content.style.minHeight = 0;
            var header = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            content.Add(header);
            var back = MatchBack("Выйти из комнаты", "lan-back", () => ShowLanCatalog(), withIcon: true);
            header.Add(back);
            lanTitle.style.marginLeft = 16;
            lanTitle.style.minWidth = 0;
            lanTitle.style.flexShrink = 1;
            header.Add(lanTitle);
            if (host)
            {
                var name = new TextField("Название") { name = "lan-room-title-edit", maxLength = 48, isDelayed = true, value = title };
                name.RegisterValueChangedCallback(change =>
                {
                    if (lanHost?.Rename(change.newValue) == true)
                    {
                        name.SetValueWithoutNotify(lanHost.Name);
                        lanRoomNotice = null;
                    }
                    else
                    {
                        name.SetValueWithoutNotify(change.previousValue);
                        lanRoomNotice = "Укажите название комнаты.";
                    }
                });
                StyleLobbyField(name);
                name.style.width = 420;
                name.style.minWidth = 0;
                name.style.marginLeft = name.style.marginRight = 16;
                name.style.marginTop = name.style.marginBottom = 0;
                name.labelElement.style.minWidth = 0;
                name.labelElement.style.marginRight = 10;
                header.Add(name);
                lanTitle.style.display = DisplayStyle.None;
            }
            var columns = new VisualElement { style = { flexGrow = 1, minHeight = 0, flexDirection = FlexDirection.Row } };
            columns.style.marginTop = 8;
            columns.style.marginBottom = 12;
            content.Add(columns);
            var roster = LobbyPanel();
            roster.style.paddingTop = roster.style.paddingBottom = 10;
            roster.style.maxHeight = Length.Percent(100);
            roster.style.flexGrow = 3;
            roster.style.flexBasis = 0;
            roster.style.minHeight = 0;
            columns.Add(roster);
            lanMapPanel = MatchSidebar();
            SizeMatchSidebar(lanMapPanel, false, lobbyLayout: true);
            columns.Add(lanMapPanel);
            lanMap = LobbyText(LanMapName, 18);
            lanMapPanel.Add(lanMap);
            lanMap.style.display = DisplayStyle.None;
            lanMapChoice = LobbyMapField("lan-map-choice",LanMaps.Select(choice => choice.Name).ToList());
            lanMapChoice.style.marginLeft = lanMapChoice.style.marginRight = 0;
            lanMapChoice.style.minWidth = 0;
            var mapInput = lanMapChoice.Q(className: "unity-base-field__input");
            mapInput.style.marginLeft = mapInput.style.marginRight = 0;
            lanMapChoice.SetEnabled(host);
            lanMapChoice.RegisterValueChangedCallback(evt => {
                if (lanHost != null) ChangeLanMap(LanMaps.First(choice => choice.Name == evt.newValue));
            });
            lanMapPanel.Add(lanMapChoice);
            lanPreviewSlot = new VisualElement { style = { flexGrow = 1, minWidth = 100 } };
            lanMapPanel.Add(lanPreviewSlot);
            lanMapStory = LobbyText("", 14, Muted);
            lanMapStory.name = "lan-map-story";
            lanMapStory.style.marginLeft = lanMapStory.style.marginRight = 0;
            lanMapPanel.Add(lanMapStory);
            lanPreviewSlot.RegisterCallback<DetachFromPanelEvent>(_ => {
                if (lanPreviewTexture) Destroy(lanPreviewTexture);
                lanPreviewTexture = null;
            });
            roster.Add(LobbyText("Состав матча", 18, LobbyCyan));
            lanRoster = LobbyText("", 14, Muted);
            lanRoster.name = "lan-roster";
            roster.Add(lanRoster);
            lanRosterRows = OrbitalTheme.Scroll();
            lanRosterRows.name = "lan-roster-rows";
            lanRosterRows.style.flexGrow = 0;
            lanRosterRows.style.flexShrink = 1;
            lanRosterRows.style.minHeight = 0;
            roster.Add(lanRosterRows);
            var rosterRows = lanRosterRows;
            rosterRows.contentViewport.RegisterCallback<GeometryChangedEvent>(evt =>
                SizeLanRoomRows(rosterRows, evt.newRect.width));
            lanRoomChat = new Label(string.Join("\n", roomChatLines)) { name = "lan-chat-lines", enableRichText = true, parseEscapeSequences = false };
            StyleChatText(lanRoomChat);
            lanRoomChat.style.whiteSpace = WhiteSpace.Normal;
            lanChatHistory = OrbitalTheme.Scroll();
            lanChatHistory.name = "lan-chat-history";
            lanChatHistory.focusable = true;
            lanChatHistory.AddToClassList("menu-scroll-focus");
            // The chat scrolls in the space between the roster and its bottom actions.
            var chatSpace = new VisualElement { pickingMode = PickingMode.Ignore };
            chatSpace.style.flexBasis = 92;
            chatSpace.style.flexGrow = 1;
            chatSpace.style.flexShrink = 0;
            chatSpace.style.marginTop = 4;
            chatSpace.style.justifyContent = Justify.FlexEnd;
            chatSpace.style.overflow = Overflow.Hidden;
            roster.Add(chatSpace);
            var chat = new VisualElement { name = "lan-room-chat" };
            chat.style.minHeight = 92;
            chat.style.maxHeight = Length.Percent(100);
            chat.style.overflow = Overflow.Hidden;
            chat.style.paddingLeft = chat.style.paddingRight = 8;
            chat.style.paddingTop = chat.style.paddingBottom = 2;
            chat.style.backgroundColor = new Color(0, 0, 0, .60f);
            chatSpace.Add(chat);
            lanChatHistory.style.flexGrow = 1;
            lanChatHistory.style.minHeight = 0;
            lanChatHistory.contentViewport.style.overflow = Overflow.Hidden;
            var history = lanChatHistory;
            void FollowChatAfterLayout(GeometryChangedEvent evt)
            {
                if (evt.oldRect.size != evt.newRect.size)
                    history.schedule.Execute(() => history.scrollOffset = new Vector2(0, history.verticalScroller.highValue));
            }
            history.contentContainer.RegisterCallback<GeometryChangedEvent>(FollowChatAfterLayout);
            history.contentViewport.RegisterCallback<GeometryChangedEvent>(FollowChatAfterLayout);
            lanChatHistory.Add(lanRoomChat);
            chat.Add(lanChatHistory);
            lanRoomMessage = CreateChatInput();
            lanRoomMessage.userData = (Action)SendLanRoomChat;
            lanRoomMessage.textEdition.placeholder = "Сообщение…";
            lanRoomMessage.style.height = 24;
            lanRoomMessage.style.flexGrow = 0;
            lanRoomMessage.style.flexShrink = 0;
            lanRoomMessage.style.flexBasis = StyleKeyword.Auto;
            lanRoomMessage.style.borderTopWidth = 1;
            lanRoomMessage.style.borderTopColor = new Color(.32f, .47f, .52f, .6f);
            chat.Add(lanRoomMessage);
            var toolbar = LobbyToolbar(roster);
            toolbar.style.marginTop = 16;
            lanJoin = LobbyToolbarAction(toolbar, "Присоединиться", "Y", "lan-join-local",
                () => { if(lanKeyboardControl < 0) AddLanLocalControl(null); else JoinLanRoomWithPad(Gamepad.all.FirstOrDefault(pad => pad.added && !lanPads.Values.Contains(pad))); });
            lanAddBot = LobbyToolbarAction(toolbar, "Добавить бота", "X", "lan-add-bot", () => lanHost?.AddBot());
            lanModeSlot = new VisualElement();
            toolbar.Add(lanModeSlot);
            lanStart = LobbyLaunchAction(BeginLanHostMatch, "lan-start");
            if (!host)
            {
                StyleLanGuestAction(lanAddBot);
                lanStart.Q<NativeControllerGlyph>()?.RemoveFromHierarchy();
            }
            var launchTarget = AddLobbyFooter(content, lanStatus, lanStart);
            launchTarget.AddToClassList("lan-room-launch");
            launchTarget.style.width = LobbyMapSidebarWidth;
            RefreshLanLaunch(host ? lanHost?.Room : lanGuest?.Room, host);

            lanScreen.RegisterCallback<GeometryChangedEvent>(evt => {
                bool narrow = FitMatchSidebar(lanMapPanel, evt.newRect.width);
                lanMapPanel.style.height = narrow ? new StyleLength(134) : new StyleLength(StyleKeyword.Auto);
                lanMapPanel.style.paddingTop = lanMapPanel.style.paddingBottom = narrow ? 10 : 14;
                columns.style.flexDirection = narrow ? FlexDirection.ColumnReverse : FlexDirection.Row;
                lanMapPanel.style.flexDirection = narrow ? FlexDirection.Row : FlexDirection.Column;
                lanTitle.style.fontSize = narrow ? 24 : 28;
                lanMapStory.style.display = narrow ? DisplayStyle.None : DisplayStyle.Flex;
                lanMapPanel.style.marginLeft = narrow ? 0 : 12;
                SizeMatchSidebar(lanMapPanel, narrow, lobbyLayout: true);
                launchTarget.style.width = narrow ? Length.Percent(100) : LobbyMapSidebarWidth;
                lanMapChoice.style.alignSelf = narrow ? Align.Center : Align.Stretch;
                lanMapChoice.style.marginBottom = narrow ? 0 : 8;
                lanMapChoice.style.flexGrow = narrow ? 1 : 0;
                lanMapChoice.style.flexBasis = narrow ? new StyleLength(0f) : new StyleLength(StyleKeyword.Auto);
                lanMapChoice.style.marginRight = narrow ? 12 : 0;
                lanPreviewSlot.style.flexBasis = narrow ? new StyleLength(0f) : new StyleLength(StyleKeyword.Auto);
                launchTarget.EnableInClassList("lan-room-launch--stacked", narrow);
            });
            toolbar.RegisterCallback<GeometryChangedEvent>(evt => {
                const float gap = 12;
                bool stacked = evt.newRect.width < 600;
                toolbar.style.flexDirection = stacked ? FlexDirection.Column : FlexDirection.Row;
                toolbar.style.flexWrap = Wrap.NoWrap;
                var width = stacked ? new StyleLength(Length.Percent(100)) :
                    new StyleLength((evt.newRect.width - 2 * gap) / 3);
                foreach (var action in toolbar.Children())
                {
                    action.style.width = width;
                    action.style.minWidth = 0;
                    action.style.marginLeft = 0;
                    action.style.marginRight = !stacked && action != lanModeSlot ? gap : 0;
                }
            });
            lobbyPadArmed = false;
            menuNavigation.Start = StartLobbyMatchFromGamepad;
            menuNavigation.SetScope(lanScreen, () => ShowLanCatalog(), host ? lanStart : back);
        }

        private static void StyleLanGuestAction(Button button, bool showState = false)
        {
            button.SetEnabled(false);
            button.Q<NativeControllerGlyph>()?.RemoveFromHierarchy();
            button.style.opacity = 1;
            button.style.backgroundColor = new Color(.07f, .10f, .12f);
            var border = new Color(.24f, .31f, .35f);
            button.style.borderLeftColor = button.style.borderRightColor =
                button.style.borderTopColor = button.style.borderBottomColor = border;
            button.style.borderLeftWidth = button.style.borderRightWidth =
                button.style.borderTopWidth = button.style.borderBottomWidth = 1;
            button.style.unityFontStyleAndWeight = FontStyle.Normal;
            button.style.color = showState ? new Color(.71f, .77f, .81f) : new Color(.48f, .55f, .60f);
        }

        private readonly List<(LanRoomHost Host, PlayableRuntime Runtime, UnityHostRouteService Routes, int Budget)> backgroundMatches = new();

        private bool HasOtherLocalPlayer => CurrentMatchResult == null && localPresentations.Any(seat =>
            seat.LocalOwnerId != pendingLanSurrender && seat.view?.OwnerEliminated == false);

        private string SurrenderResultExitLabel() => HasOtherLocalPlayer ? "К матчу" : "К списку матчей";

        private void LeaveSurrenderResults()
        {
            if (HasOtherLocalPlayer)
            {
                ClosePostMatchOverview();
                ResetPostMatch();
                return;
            }
            LeaveNetworkMatch();
        }

        private void LeaveNetworkMatch()
        {
            if (lanHost != null && runtime != null)
            {
                if (runtime.Result == null) MarkHostReplayExit(view?.Tick ?? runtime.Latest?.Tick ?? 0);
                backgroundMatches.Add((lanHost, runtime, routeService, profile.NavigationRequestsPerFrame));
                localReplaySave = null;
                lanHost = null;
                runtime = null;
                routeService = null;
                routeLane = new CertifiedRouteLane();
            }
            EndLanPresentation();
            ShowLanCatalog();
        }

        private void PumpBackgroundMatches(double now)
        {
            for (int i = backgroundMatches.Count - 1; i >= 0; i--)
            {
                var match = backgroundMatches[i];
                match.Host.Pump(now);
                if (!match.Runtime.IsStopped && match.Host.HasMatchGuests && !match.Host.ReturnRequested)
                {
                    match.Routes.Service(match.Runtime, match.Budget);
                    continue;
                }
                match.Runtime.RequestStop();
                if (!match.Runtime.IsStopped) continue;
                match.Host.Dispose();
                match.Routes.Dispose();
                backgroundMatches.RemoveAt(i);
            }
        }

        private void PumpLan()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            PumpBackgroundMatches(now);
            if (lanRooms != null)
            {
                if (lanInternet && internetSearch != null) PumpInternetCatalog(now);
                else if (lanSearch != null) PumpLanCatalog(now);
            }
            if (lanHost != null || lanGuest != null) RefreshLanPadBindings();
            if (lanHost != null)
            {
                lanHost.Pump(now);
                bool countdownFinished = lanHost.AdvanceStartCountdown(now);
                ReceiveLanChat(lanHost.DrainChat());
                if (countdownFinished) StartLanHostPreparation();
                if (lanHost.ReturnRequested && pendingLanSurrender == null && !returningToLobby) ReturnToLobby();
                if (lanRoster != null)
                {
                    PaintLanRoom(lanHost.Room, true);
                }
                if (!inLobby && runtime != null) ApplyLanPausePanel();
            }

            if (lanGuest == null) return;
            bool measurePing = NativeDevicePreferences.ShowPing;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            measurePing |= NetworkLoadRequested;
#endif
            lanGuest.Pump(measurePing && InNetworkMatch);
            ObserveGuestReplay();
            if (!inLobby && !preparing && lanParticipants != null && lanGuest.Start?.Spectator != true)
                lanGuest.PlanRoutes(seat => ReadLanView(LanRoomHost.OwnerId(seat)));
            ReceiveLanChat(lanGuest.DrainChat());
            ReceiveLanAiCommunications();
            if (lanPreparingGuest && lanGuest.Start == null && lanGuest.Room != null && pendingLanSurrender == null)
            {
                awaitingLanRoomReturn = false;
                EndLanPresentation();
                ShowLanRoom(lanGuest.Room.Name, false);
                return;
            }
            if (lanGuest.Result != null && lanResult == null && profile != null && matchSetup != null)
                lanResult = lanGuest.Result.Materialize(profile, matchSetup);
            if (lanGuest.Failure != null)
            {
                if (awaitingLanRoomReturn && !lanGuest.Connected)
                {
                    EndLanPresentation();
                    ShowLanCatalog();
                    return;
                }
                if (!lanPreparingGuest && inLobby)
                {
                    var failure = lanGuest.Failure;
                    var retry = pendingPasswordRoom;
                    ShowLanCatalog(failure);
                    if (failure == LanRoomPassword.Incorrect && retry.Room != null)
                        AskRoomPassword(retry.Room, retry.Endpoint, failure);
                    return;
                }
                notice = lanGuest.Failure;
            }
            if (lanRoster != null && lanGuest.Room is LanRoomState room)
            {
                if (room.Error != null && lanLastRoomWithError != room)
                {
                    lanRosterRevision = -1;
                    lanLastRoomWithError = room;
                    var confirmed = room.Roster.Where(row => row.LocalControl >= 0).Select(row => row.LocalControl).ToHashSet();
                    foreach (int pending in lanPads.Keys.Where(control => !confirmed.Contains(control)).ToArray()) lanPads.Remove(pending);
                    if (lanKeyboardControl >= 0 && !confirmed.Contains(lanKeyboardControl)) lanKeyboardControl = -1;
                }
                PaintLanRoom(room, false);
            }
            if (lanGuest.Start != null && !lanPreparingGuest) BeginLanGuestMatch(lanGuest.Start);
            else if (RemoteMatch && !preparing && !inLobby) ApplyLanPausePanel();
        }

        private void SendLanRoomChat()
        {
            if (lanRoomMessage == null) return;
            var room = lanHost?.Room ?? lanGuest?.Room;
            var seat = room?.Roster?.FirstOrDefault(row => row.LocalControl == 0);
            if (seat == null) return;
            string message = NativeMatchChat.Normalize(lanRoomMessage.value).Trim();
            if (message.Length == 0) return;
            if (SendLanChat(0, seat.Id, NativeMatchChat.Public, message)) lanRoomMessage.value = "";
        }

        private bool SendLanChat(long match, int seat, int channel, string text)
        {
            var coordinator = localCoordinator ?? this;
            if (coordinator.lanHost != null)
                return coordinator.lanHost.SendLocalChat(new LanChatLine { Generation = match, Seat = seat, Channel = channel, Text = text });
            return coordinator.lanGuest?.Chat(match, seat, channel, text) == true;
        }

        private void ReceiveLanChat(IEnumerable<LanChatLine> lines)
        {
            foreach (var line in lines)
            {
                if (line.Generation == 0)
                {
                    if (roomChatLines.Count == 128) roomChatLines.Dequeue();
                    var author = (lanHost?.Room ?? lanGuest?.Room)?.Roster.FirstOrDefault(seat => seat.Id == line.Seat);
                    var paint = Ink;
                    if (author?.Player.Color >= 0) ColorUtility.TryParseHtmlString(NativeLobbyConfiguration.ColorHex[author.Player.Color],out paint);
                    roomChatLines.Enqueue(line.Seat == LanChatLine.SystemSeat ? line.Text : ChatLineText(line.Name,line.Text,paint));
                    if (lanRoomChat != null)
                    {
                        lanRoomChat.text = string.Join("\n", roomChatLines);
                        var history = lanChatHistory;
                        history.schedule.Execute(() => history.verticalScroller.value = history.verticalScroller.highValue);
                    }
                }
                else if (line.Generation == generation)
                {
                    double now = Time.unscaledTimeAsDouble;
                    if (line.Seat == LanChatLine.SystemSeat && line.DepartedSeat == null)
                        SharedChat?.AnnounceObserver(line.Name, line.Text, now);
                    else if (line.Seat == LanChatLine.SystemSeat && line.DepartedSeat is int slot)
                        SharedChat?.AnnounceDeparture(slot, now, line.Name);
                    else
                    {
                        if (line.Channel == NativeMatchChat.Spectators) SharedChat?.RegisterSpectator(line.Seat, line.Name);
                        SharedChat?.Send(line.Seat, line.Channel, line.Text, now);
                    }
                }
            }
        }

        private void SubmitLanPause(PlayableBootstrap requester, bool value)
        {
            var coordinator = localCoordinator ?? this;
            if (coordinator.lanHost != null)
                coordinator.lanHost.SetLocalPause(requester.localRosterIndex, value, Time.realtimeSinceStartupAsDouble);
            else coordinator.lanGuest?.Pause(requester.LocalOwnerId, value);
        }

        private LanPauseState LanPauseStatus => lanHost?.PauseState(Time.realtimeSinceStartupAsDouble) ?? LanGuest?.PauseState;

        private bool LanFieldFrozen => !lanSignalMap && IsLanFieldPaused;
        private bool IsLanFieldPaused => LanMatch && paused && !(localCoordinator ?? this).menuPaused &&
            !lanResumeCatalog && !inLobby && !preparing && CurrentMatchResult == null;
        private bool CanUseLanSignalMap => IsLanFieldPaused && !chatOpen &&
            view?.OwnerEliminated == false && view.Outcome == PlayableMatchOutcome.Playing &&
            (LanGuest?.LostAt.HasValue != true || LanGuest.CanCommunicateWhileWaiting);
        private void SetLanLocalMenu(bool open)
        {
            var coordinator = localCoordinator ?? this;
            if (coordinator.LanGuest?.LostAt.HasValue == true && open) return;
            if (open && coordinator.ReturnFromResultOverview()) return;
            if (open && !coordinator.menuPaused) coordinator.lanMenuSeat = this;
            if (!open) coordinator.lanMenuSeat = null;
            coordinator.menuPaused = open;
            coordinator.BroadcastPause(open);
            coordinator.input?.ClearMode();
            coordinator.CloseMap();
            if (!open)
            {
                coordinator.input?.SuppressUntilNeutral();
                coordinator.CloseChildMenu();
                coordinator.menuNavigation?.SetScope(null);
            }
        }

        private void ApplyLanPausePanel()
        {
            var state = LanPauseStatus;
            bool lostHost = LanGuest?.LostAt.HasValue == true;
            bool show = lostHost || state?.Author != null || state?.Waiting?.Length > 0;
            if (lostHost && menuPaused) SetLanLocalMenu(false);
            if (lanGuest != null && observedHostLoss != lanGuest.LostAt)
            {
                observedHostLoss = lanGuest.LostAt;
                nextReconnect = Time.realtimeSinceStartupAsDouble + 2;
            }
            if (lostHost && !lanResumeCatalog && lanGuest.CanReconnect && Time.realtimeSinceStartupAsDouble >= nextReconnect)
            {
                nextReconnect = Time.realtimeSinceStartupAsDouble + 3;
                try { lanGuest.Reconnect(); }
                catch (Exception error) when (InternetRoomService.NetworkError(error)) { notice = "Ждём хоста"; }
            }
            paused = menuPaused || show || (lanHost != null ? !lanHost.Started : LanGuest?.Frame?.Paused != false);
        }

        private void UpdateLanPauseText()
        {
            if (lanSignalMap && !CanUseLanSignalMap) CloseLanSignalMap();
            bool active = LanMatch && !inLobby && !preparing && CurrentMatchResult == null;
            var state = active ? (localCoordinator ?? this).LanPauseStatus : null;
            bool lostHost = active && LanGuest?.LostAt.HasValue == true;
            bool waiting = state?.Waiting?.Length > 0;
            bool localMenu = (localCoordinator ?? this).menuPaused;
            bool banner = active && !localMenu && !lanSignalMap && !lanResumeCatalog &&
                (lostHost || waiting || state?.Author != null);
            if (lanPauseBanner == null && active)
            {
                lanPauseBanner = LobbyPanel();
                lanPauseBanner.name = "lan-pause-banner";
                lanPauseBanner.style.position = Position.Absolute;
                lanPauseBanner.style.top = Length.Percent(18);
                lanPauseBanner.style.alignSelf = Align.Center;
                lanPauseBanner.style.alignItems = Align.Center;
                lanPauseBanner.style.minWidth = 250;
                lanBannerTitle = LobbyText("", 22, LobbyCyan);
                lanBannerTitle.enableRichText = false;
                lanBannerPlayer = LobbyText("", 18);
                lanBannerPlayer.enableRichText = false;
                lanBannerTime = LobbyText("", 16);
                lanBannerTime.enableRichText = false;
                lanPauseBanner.Add(lanBannerTitle);
                lanPauseBanner.Add(lanBannerPlayer);
                lanPauseBanner.Add(lanBannerTime);
                lanSignalPadHint = LobbyText("Select — сигналы", 14);
                lanPauseBanner.Add(lanSignalPadHint);
                lanResumeMatch = OrbitalTheme.Action("Снять с паузы", () => {
                    if (LanGuest?.LostAt.HasValue != true && (localCoordinator ?? this).LanPauseStatus?.Author != null)
                        SubmitLanPause(this, false);
                }, "lan-resume-match");
                lanPauseBanner.Add(lanResumeMatch);
                lanLeaveMatch = OrbitalTheme.Action("Выйти из игры", () => {
                    var coordinator = localCoordinator ?? this;
                    coordinator.lanGuest?.LeaveSpectator();
                    coordinator.EndLanPresentation();
                    coordinator.ShowLanCatalog();
                }, "lan-leave-match");
                lanPauseBanner.Add(lanLeaveMatch);
                root.Add(lanPauseBanner);
                lanManualPause = OrbitalTheme.Action("Пауза", () => {
                    var coordinator = localCoordinator ?? this;
                    if (coordinator.LanPauseStatus?.Author != null || coordinator.LanPauseStatus?.Waiting?.Length > 0) return;
                    coordinator.SubmitLanPause(coordinator.lanMenuSeat ?? this, true);
                    coordinator.SetLanLocalMenu(false);
                }, "lan-manual-pause");
                StyleMatchMenuAction(lanManualPause);
                modalCard.Insert(modalCard.IndexOf(resumeButton) + 1, lanManualPause);
                leaveObserverMatch = OrbitalTheme.Action("Выйти из матча", () => {
                    if (spectatorMode)
                    {
                        lanHost?.LeaveLocalObserver();
                        LanGuest?.LeaveSpectator();
                    }
                    LeaveNetworkMatch();
                }, "lan-leave-observer");
                StyleMatchMenuAction(leaveObserverMatch);
                modalCard.Add(leaveObserverMatch);
            }
            if (lanPauseBanner == null) return;
            leaveObserverMatch.style.display = active && localMenu && (spectatorMode || SurrenderSeat.view?.OwnerEliminated == true &&
                !(localCoordinator ?? this).localPresentations.Any(seat => seat.view?.OwnerEliminated == false)) ? DisplayStyle.Flex : DisplayStyle.None;
            lanPauseBanner.style.display = banner ? DisplayStyle.Flex : DisplayStyle.None;
            lanSignalPadHint.style.display = CanUseLanSignalMap && SeatPad?.added == true ? DisplayStyle.Flex : DisplayStyle.None;
            lanManualPause.style.display = active && localMenu && !lostHost && !waiting && state?.Author == null &&
                (lanHost != null ? lanHost.Started : LanGuest?.Frame?.Paused == false) ? DisplayStyle.Flex : DisplayStyle.None;
            bool manual = state?.Author != null && !lostHost;
            lanResumeMatch.style.display = manual ? DisplayStyle.Flex : DisplayStyle.None;
            lanLeaveMatch.style.display = lostHost ? DisplayStyle.Flex : DisplayStyle.None;
            if (!LanMatch) modalRestartButton.style.display = StyleKeyword.Null;
            if (active && localMenu)
            {
                modalTitle.text = "Меню матча";
                modalRestartButton.style.display = DisplayStyle.None;
            }
            if (banner)
            {
                var first = state?.Waiting?.FirstOrDefault();
                string name;
                int? color;
                double seconds;
                if (lostHost)
                {
                    var start = LanGuest.Start;
                    var host = start?.Roster?.ElementAtOrDefault(start.HostSeat);
                    lanBannerTitle.text = "Ожидание хоста";
                    name = host?.Name ?? start?.HostSpectatorName;
                    color = host?.Color;
                    seconds = LanGuest.LostSeconds;
                }
                else if (first != null)
                {
                    lanBannerTitle.text = "Ожидание игрока";
                    name = first.Names.FirstOrDefault();
                    color = first.FirstColor;
                    seconds = first.Elapsed;
                }
                else
                {
                    lanBannerTitle.text = "Пауза";
                    name = state.Author;
                    color = state.AuthorColor;
                    seconds = state.Elapsed;
                }
                lanBannerPlayer.text = name;
                lanBannerPlayer.style.color = color >= 0 && color < NativeLobbyConfiguration.ColorHex.Length && ColorUtility.TryParseHtmlString(
                    NativeLobbyConfiguration.ColorHex[color.Value], out var paint) ? paint : Ink;
                lanBannerTime.text = (int)seconds + " с";
            }
            if (banner && (lostHost || manual) && !chatOpen && (menuNavigation.Scope != lanPauseBanner ||
                lanPauseBanner.focusController?.focusedElement == (lostHost ? lanResumeMatch : lanLeaveMatch)))
                menuNavigation.SetScope(lanPauseBanner, null, lostHost ? lanLeaveMatch : lanResumeMatch);
            else if ((!banner || !(lostHost || manual) || chatOpen) && menuNavigation.Scope == lanPauseBanner)
                menuNavigation.SetScope(null);
            if (lanExclusions != null) lanExclusions.style.display = DisplayStyle.None;
            if (lanHost != null && waiting && localMenu)
            {
                if (lanExclusions == null) { lanExclusions = new VisualElement(); modalCard.Add(lanExclusions); }
                lanExclusions.style.display = DisplayStyle.Flex;
                foreach (var action in lanExclusions.Children().ToArray())
                    if (!state.Waiting.Any(device => action.name == "lan-exclude-" + device.Id))
                        action.RemoveFromHierarchy();
                foreach (var device in state.Waiting.Where(device => device.Elapsed >= LanRoomHost.ExclusionAfterSeconds))
                {
                    if (lanExclusions.Q<Button>("lan-exclude-" + device.Id) != null) continue;
                    var action = OrbitalTheme.Action("Исключить " + string.Join(", ", device.Names),
                        () => lanHost.Exclude(device.Id, Time.realtimeSinceStartupAsDouble), "lan-exclude-" + device.Id);
                    lanExclusions.Add(action);
                }
            }

        }

        private void OpenLanSignalMap() => OpenLanSignalMapForInput(null);

        private void OpenLanSignalMapForInput(Gamepad pad)
        {
            if (lanSignalMap || !CanUseLanSignalMap) return;
            lanSignalMap = true;
            lanSignalPad = pad != null;
            if (!mapOpen) ToggleMap();
            tacticalOverlay.BringToFront();
            lanSignalBar = new VisualElement { name = "lan-signal-controls", style = { flexDirection = FlexDirection.Row } };
            tacticalOverlay.Add(lanSignalBar);

            if (lanSignalPad)
            {
                menuNavigation.SetScope(null);
                CancelTeamSignal();
                battleController = true;
                battleGestures.SetMode("tacticalMap");
                padCursorGround = padCursorInitialized ? padCursorGround :
                    view.Buildings.FirstOrDefault(b => b.Owner == LocalOwner && b.Kind == PlayableBuildingKind.Headquarters)?.Position ?? default;
                EnsureOrdinaryPadUi();
                lanSignalPadChoice = LobbyText("", 16);
                lanSignalBar.Add(lanSignalPadChoice);
                lanSignalBar.Add(new RadialControlHint("LS", "Точка", true, pad));
                lanSignalBar.Add(new RadialControlHint("A", "Отправить", true, pad));
                lanSignalBar.Add(new RadialControlHint("B", "Закрыть", true, pad));
                SelectLanSignal(0);
                root.Focus();
                return;
            }

            if (!lanSignalRegistered)
            {
                tacticalMap.RegisterCallback<PointerDownEvent>(eventData =>
                {
                    if (!lanSignalMap || lanSignalPad || !lanSignalKind.HasValue || eventData.button != 0) return;
                    var point = tacticalMap.Ground(tacticalMap.WorldToLocal(eventData.position));
                    SubmitLanMapSignal(point);
                    eventData.StopImmediatePropagation();
                });
                lanSignalRegistered = true;
            }
            tacticalMap.pickingMode = PickingMode.Position;
            foreach (var choice in LanSignalChoices)
                lanSignalBar.Add(OrbitalTheme.Action(choice.Label, () => lanSignalKind = choice.Kind));
            lanSignalBar.Add(OrbitalTheme.Action("Назад", CloseLanSignalMap));
            menuNavigation.SetScope(lanSignalBar, CloseLanSignalMap, lanSignalBar.Q<Button>());
        }

        private void SelectLanSignal(int index)
        {
            var choice = LanSignalChoices[(index + LanSignalChoices.Length) % LanSignalChoices.Length];
            lanSignalKind = choice.Kind;
            lanSignalPadChoice.text = "← / →  " + choice.Label;
        }

        private bool PollLanSignalPad(Gamepad pad)
        {
            if (lanSignalPad && (pad?.added != true || !localInputFocused || !CanUseLanSignalMap))
                CloseLanSignalMap();
            if (pad?.added != true || !localInputFocused || !CanUseLanSignalMap) return false;
            if (!lanSignalMap)
            {
                if (!pad.selectButton.wasPressedThisFrame) return false;
                OpenLanSignalMapForInput(pad);
            }
            else if (!lanSignalPad)
            {
                return false;
            }
            else
            {
                if (pad.selectButton.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame)
                {
                    CloseLanSignalMap();
                    return true;
                }
                int direction = (pad.dpad.right.wasPressedThisFrame ? 1 : 0) - (pad.dpad.left.wasPressedThisFrame ? 1 : 0);
                if (direction != 0)
                    SelectLanSignal(Array.FindIndex(LanSignalChoices, choice => choice.Kind == lanSignalKind) + direction);
                MovePadMapCursor(pad.leftStick.ReadValue());
                if (pad.buttonSouth.wasPressedThisFrame)
                {
                    SubmitLanMapSignal(padCursorGround);
                    return true;
                }
            }
            RenderOrdinaryPadCursor();
            return true;
        }

        private void SubmitLanMapSignal(NavPoint point)
        {
            if (!CanUseLanSignalMap || !lanSignalKind.HasValue) return;
            var kind = lanSignalKind.Value;
            if (!SendInternetTeamSignal(kind, point))
            {
                var order = new PlayableCommand(generation, ++sequence, LocalOwnerId, kind, Array.Empty<int>(), point);
                var result = RemoteMatch ? LanGuest.Submit(order) : runtime.TrySubmitLanSignal(order);
                if (!result.Accepted) notice = "Не удалось отправить сигнал.";
            }
            CloseLanSignalMap();
        }

        private void CloseLanSignalMap()
        {
            if (lanSignalPad)
            {
                HideOrdinaryPadUi();
                battleGestures.Cancel();
            }
            lanSignalMap = lanSignalPad = false;
            lanSignalKind = null;
            lanSignalBar?.RemoveFromHierarchy();
            lanSignalBar = null;
            lanSignalPadChoice = null;
            tacticalMap.pickingMode = PickingMode.Ignore;
            CloseMap();
            menuNavigation.SetScope(null);
            root.Focus();
        }

        private void ResumeFromLanCatalog()
        {
            if (!lanResumeCatalog) return;
            if (LanGuest?.CanReconnect == true)
            {
                lanKnown.TryGetValue(LanGuest.RoomId, out var room);
                try
                {
                    if (!LanGuest.Reconnect(room.Endpoint)) return;
                }
                catch (SocketException error)
                {
                    lanStatus.text = "Связь с хостом недоступна: " + error.SocketErrorCode;
                    return;
                }
            }
            CloseLanResumeCatalog();
        }

        private void CloseLanResumeCatalog()
        {
            lanResumeCatalog = false;
            StopLanSearch();
            lanScreen?.RemoveFromHierarchy();
            lanScreen = lanRooms = null;
            menuNavigation.SetScope(null);
            SetLanLocalMenu(false);
        }

        private void PaintLanRoom(LanRoomState room, bool host)
        {
            if (room?.Roster == null) return;
            lanTitle.text = room.Name;
            lanMap.text = room.Map;
            lanRoster.text = "Свободных мест: " + (room.Capacity - room.Roster.Count(row => row.Player.Team != 0));
            RefreshLanLaunch(room, host);
            bool space = room.Roster.Count(row => row.Player.Team != 0) < room.Capacity && !preparing;
            lanAddBot.SetEnabled(host && space);
            lanJoin.SetEnabled(space && !room.Roster.Any(row => row.LocalControl >= 0 && row.Player.Team == 0) && room.Roster.Count(row => row.LocalControl >= 0) < LanSeatRoster.DeviceLimit &&
                (lanKeyboardControl < 0 || Gamepad.all.Any(pad => pad.added && !lanPads.Values.Contains(pad))));
            if (room.Revision == lanRosterRevision && room.MapKey == lanRosterMap && lanDisplayedDomination == room.Domination && lanPreviewYards == room.RiftRearYards) return;
            if (lanRosterMap != room.MapKey || lanPreviewYards != room.RiftRearYards)
            {
                var choice = LanMaps.FirstOrDefault(map => map.Key == room.MapKey);
                if (choice != null)
                {
                    EnsureBalanceStore();
                    var setup = new NativeLobbyConfiguration { NetworkRoom = true };
                    ConfigureLanMap(setup, choice);
                    lanMapStory.text = LobbyMapStory(setup);
                    lanPreviewYards = room.RiftRearYards;
                    var mapProfile = WithRiftYards(ComposeLobbyProfile(balanceStore.ReleasedProfile, setup),lanPreviewYards ?? ThermalRearYards.Both);
                    lanPreviewSlot.Clear();
                    if (lanPreviewTexture) Destroy(lanPreviewTexture);
                    lanPreviewTexture = PlayableTacticalMapTerrain.LoadPackagedTexture(mapProfile);
                    var preview = new PlayableMapSurface(mapProfile, lanPreviewTexture);
                    SetLobbyMapMarks(preview,mapProfile);
                    var frame = LobbyPreviewFrame(preview);
                    frame.AddToClassList("lan-room-preview-frame");
                    frame.style.minHeight = frame.style.marginTop = frame.style.marginBottom = StyleKeyword.Null;
                    frame.style.maxHeight = LobbyPreviewMaximum;
                    lanPreviewSlot.Add(frame);
                    lanHasRelays = mapProfile.AuthoredMap.Sites(mapProfile).Any(site => site.Kind == PlayableBuildingKind.RelayTower);
                }
            }
            if (lanModeSlot.childCount == 0 || lanRosterMap != room.MapKey || lanDisplayedDomination != room.Domination)
            {
                bool focusedMode = (root.focusController?.focusedElement as VisualElement)?.name == "lobby-match-mode";
                lanModeSlot.Clear();
                lanDisplayedDomination = room.Domination;
                AddLobbyMatchMode(lanModeSlot, lanHasRelays, () => host ? lanHost.Setup.Domination : room.Domination,
                    host ? lanHost.SetDomination : null);
                var mode = lanModeSlot.Q<Button>("lobby-match-mode");
                mode.style.width = StyleKeyword.Auto;
                mode.style.marginLeft = mode.style.marginRight = 0;
                if (!host) StyleLanGuestAction(mode, showState: true);
                if (focusedMode) mode.Focus();
            }
            int humans = room.Roster.Count(row => row.Player.Human && row.Player.Team != 0);
            lanMapChoice.choices = LanMaps.Where(choice => choice.Starts >= humans).Select(choice => choice.Name).ToList();
            lanMapChoice.SetValueWithoutNotify(room.Map);
            lanRosterRevision = room.Revision;
            lanRosterMap = room.MapKey;
            var assignedControls = room.Roster.Where(row => row.LocalControl >= 0).Select(row => row.LocalControl).ToArray();
            foreach (int removed in lanConfirmedControls.Except(assignedControls))
            {
                lanPads.Remove(removed);
                if (lanKeyboardControl == removed) lanKeyboardControl = -1;
            }
            lanConfirmedControls.Clear();
            lanConfirmedControls.UnionWith(assignedControls);
            var focused = root.focusController?.focusedElement as VisualElement;
            string restore = focused != null && lanRosterRows.Contains(focused) ? focused.name : null;
            if (lobbyColorOverlay != null) CloseLobbyColorPicker();
            if (lobbyScreenOverlay != null) CloseLobbyScreenPicker();
            var localRows = room.Roster.Where(row => row.Player.Human && row.Player.Team != 0 && row.LocalControl >= 0).ToArray();
            var screens = new NativeLobbyConfiguration { Participants = localRows.Select(row => {
                var player = new NativeLobbyParticipant { Human = true };
                player.ScreenSlot = lanScreenSlots.TryGetValue(row.LocalControl, out var slot) ? slot : -1;
                return player;
            }).ToList() };
            NativeScreenLayout.Normalize(screens);
            void SaveScreens()
            {
                lanScreenSlots.Clear();
                for (int i = 0; i < localRows.Length; i++) lanScreenSlots[localRows[i].LocalControl] = screens.Participants[i].ScreenSlot;
            }
            SaveScreens();
            lanRosterRows.Clear();
            foreach (var row in room.Roster)
            {
                int index = Array.IndexOf(localRows, row);
                VisualElement screen;
                if (index >= 0)
                    screen = LobbyScreenButton(screens, screens.Participants[index], "lan-screen-"+row.Id, lanScreen,
                        () => ShowLanCatalog(), () => {SaveScreens();lanRosterRevision=-1;PaintLanRoom(room,host);});
                else
                {
                    screen = new VisualElement { pickingMode = PickingMode.Ignore };
                    SizeLobbyScreenCell(screen);
                }
                AddLanRosterRow(row, host, room, screen);
            }
            SizeLanRoomRows(lanRosterRows, lanRosterRows.contentViewport.resolvedStyle.width);
            if (!string.IsNullOrEmpty(restore)) lanRosterRows.Q(restore)?.Focus();
            menuNavigation.UpdateHints();
        }

        private static void SizeLanRoomRows(ScrollView rows, float width)
        {
            rows.EnableInClassList("lan-roster--wrapped", width < 780);
            SizeLobbyRows(rows, width);
        }

        private void JoinLanRoomWithPad(Gamepad pad)
        {
            var room = lanHost?.Room ?? lanGuest?.Room;
            if (pad != null && room != null && lanJoin.enabledInHierarchy)
                AddLanLocalControl(pad);
        }

        private void AddLanRosterRow(LanLobbySeat row, bool host, LanRoomState room, VisualElement screen)
        {
            var player = row.Player;
            bool watching = player.Team == 0;
            var controls = LobbyParticipantStrip(Math.Max(0, player.Color), "lan-seat-" + row.Id);
            if (watching) controls.style.borderLeftColor = Ink;
            var identity = LobbyIdentity(controls);
            bool local = row.LocalControl >= 0;
            if (player.Human)
            {
                var name = new TextField { value = player.Name, maxLength = 24, isDelayed = true, name = "lan-seat-name-" + row.Id };
                StyleLobbyField(name);
                name.style.height = name.style.minHeight = 38;
                name.style.marginBottom = 0;
                name.SetEnabled(local);
                name.RegisterValueChangedCallback(change =>
                {
                    SendLanSeat(new LanSeatRequest { Operation = LanSeatOperation.Edit, Id = row.Id, LocalControl = row.LocalControl,
                        Name = change.newValue, Team = player.Team, Color = player.Color });
                    if (row.LocalControl == lanKeyboardControl) SaveLanNamePreference(LanKeyboardName, change.newValue);
                    else if (lanPads.TryGetValue(row.LocalControl, out var pad))
                        SaveLanNamePreference(PadNameKey(pad, row.LocalControl), change.newValue);
                });
                identity.Add(name);
            }
            else identity.Add(LobbyText("ИИ",18,Ink));

            var team = LobbyTeamField("lan-team-"+row.Id, Math.Max(1, player.Team), 8);
            team.style.width = 108;
            if (watching || row.CanWatch)
            {
                team.choices.Add("Зритель");
                if (watching)
                {
                    team.AddToClassList(NativeMenuNavigation.CompactDropdownClass);
                    team.style.minWidth = 120;
                    team.style.width = 120;
                    team.SetValueWithoutNotify("Зритель");
                }
            }
            if (watching)
            {
                controls.Add(team);
                team.SetEnabled((local || host) && room.Roster.Count(other => other.Player.Team != 0) < room.Capacity);
                team.RegisterValueChangedCallback(_ => SendLanSeat(new LanSeatRequest { Operation = LanSeatOperation.ChangeRole, Id = row.Id, Team = team.index + 1 }));
                lanRosterRows.Add(controls);
                return;
            }
            var color = new LobbyColorField(player.Color) { name = "lan-color-" + row.Id };
            StyleLobbyField(color);
            color.style.width = 64;
            color.Trigger.name = "lan-color-trigger-" + row.Id;
            color.Open = () => OpenLobbyColorPicker(color, i => room.Roster.Any(other =>
                other.Id != row.Id && other.Player.Color == i), lanScreen, () => ShowLanCatalog());
            void Update(int? health = null, AiDifficulty? difficulty = null) => SendLanSeat(new LanSeatRequest {
                Operation = LanSeatOperation.Edit, Id = row.Id, LocalControl = row.LocalControl,
                Team = team.index + 1, Color = color.value, HealthBonus = health, Difficulty = difficulty });
            team.RegisterValueChangedCallback(_ => {
                if (team.value == "Зритель") SendLanSeat(new LanSeatRequest { Operation = LanSeatOperation.ChangeRole, Id = row.Id, Team = 0 });
                else Update();
            });
            color.RegisterValueChangedCallback(_ => Update());
            color.SetEnabled(local || host);team.SetEnabled(local || host);
            controls.Add(color);controls.Add(team);
            var detailsBreak = new VisualElement { pickingMode = PickingMode.Ignore };
            detailsBreak.AddToClassList("lan-seat-detail-break");
            controls.Add(detailsBreak);
            if (player.Human)
            {
                lanPads.TryGetValue(row.LocalControl, out var bound);
                var pads = Gamepad.all.Where(pad => pad.added && (pad == bound || !lanPads.Values.Contains(pad))).ToArray();
                bool keyboardAvailable = local && (lanKeyboardControl < 0 || lanKeyboardControl == row.LocalControl);
                var choices = new List<string>();
                if (!local) choices.Add("Сетевой игрок");
                else
                {
                    if (keyboardAvailable) choices.Add("Клавиатура + мышь");
                    if (row.LocalControl != lanKeyboardControl && (bound == null || !bound.added)) choices.Add("Назначить геймпад");
                    choices.AddRange(pads.Select(pad => "Геймпад "+(Gamepad.all.ToList().IndexOf(pad)+1)+" · "+pad.displayName));
                }
                int offset = local ? choices.Count - pads.Length : choices.Count;
                int selected = bound != null && bound.added ? offset+Array.IndexOf(pads,bound) :
                    row.LocalControl != lanKeyboardControl && keyboardAvailable ? 1 : 0;
                var device = LobbyDeviceField(choices, local ? selected : 0, "lan-pad-rebind-"+row.LocalControl);
                device.userData = pads;
                device.SetEnabled(local && choices.Count > 1);
                device.RegisterValueChangedCallback(_=>{
                    if (keyboardAvailable && device.index == 0)
                    {
                        lanPads.Remove(row.LocalControl);
                        lanKeyboardControl = row.LocalControl;
                        SaveLanNamePreference(LanKeyboardName,player.Name);
                    }
                    else if (device.index >= offset)
                    {
                        if (lanKeyboardControl == row.LocalControl) lanKeyboardControl = -1;
                        lanPads[row.LocalControl]=pads[device.index-offset];
                        SaveLanNamePreference(PadNameKey(lanPads[row.LocalControl],row.LocalControl),player.Name);
                    }
                    lanRosterRevision=-1;
                });
                controls.Add(device);
            }
            else
            {
                var difficulty=LobbyDeviceField(NativeLobbyConfiguration.DifficultyNames.ToList(),(int)player.Difficulty,"lan-difficulty-"+row.Id);
                difficulty.SetEnabled(host);
                difficulty.RegisterValueChangedCallback(_=>Update(difficulty:(AiDifficulty)difficulty.index));
                controls.Add(difficulty);
            }
            var handicap=LobbyHandicapField("lan-health-"+row.Id,player.HealthBonusPercent);
            handicap.SetEnabled(host);
            handicap.RegisterValueChangedCallback(_=>Update(NativeLobbyConfiguration.HealthBonusOptions[handicap.index]));
            controls.Add(handicap);
            controls.Add(screen);
            var remove=LobbyRemoveAction("lan-seat-remove-"+row.Id,()=>{
                SendLanSeat(new LanSeatRequest { Operation=LanSeatOperation.Remove,Id=row.Id });
                if(local){lanPads.Remove(row.LocalControl);if(lanKeyboardControl==row.LocalControl)lanKeyboardControl=-1;}
            });
            remove.SetEnabled((local||host)&&(!host||row.LocalControl!=0));
            controls.Add(remove);
            lanRosterRows.Add(controls);
        }

        private void AddLanLocalControl(Gamepad pad)
        {
            var room = lanHost?.Room ?? lanGuest?.Room;
            if (room == null || room.Roster.Count(row => row.Player.Team != 0) >= room.Capacity || room.Roster.Any(row => row.LocalControl >= 0 && row.Player.Team == 0) ||
                (pad == null ? lanKeyboardControl >= 0 : !pad.added || lanPads.Values.Contains(pad))) return;
            for (int control = 1; control < LanSeatRoster.DeviceLimit; control++)
            {
                if (control == lanKeyboardControl || lanPads.ContainsKey(control) || room.Roster.Any(row => row.LocalControl == control)) continue;
                if (pad == null) lanKeyboardControl = control; else lanPads.Add(control, pad);
                SendLanSeat(new LanSeatRequest { Operation = LanSeatOperation.Add, LocalControl = control,
                    Name = PlayerPrefs.GetString(pad == null ? LanKeyboardName : PadNameKey(pad, control), "Игрок " + (control + 1)) });
                return;
            }
            lanRoomNotice = "На устройстве заняты все четыре места.";
        }

        private bool LanRoomControlsPresent(LanRoomState room) =>
            room.Roster.Where(row => row.LocalControl >= 0 && row.LocalControl != lanKeyboardControl)
                .All(row => lanPads.TryGetValue(row.LocalControl, out var pad) && pad.added);

        private void RefreshLanPadBindings()
        {
            var pads = Gamepad.all;
            int same = 0;
            while (same < pads.Count && same < lanPadIds.Length && pads[same].deviceId == lanPadIds[same]) same++;
            if (same == pads.Count && same == lanPadIds.Length) return;
            lanPadIds = pads.Select(pad => pad.deviceId).ToArray();
            lanRosterRevision = -1;
            foreach (int control in lanPads.Keys.ToArray())
            {
                var previous = lanPads[control];
                if (previous.added || string.IsNullOrWhiteSpace(previous.description.serial)) continue;
                var replacement = Gamepad.all.FirstOrDefault(pad => pad.added && !lanPads.Values.Contains(pad) &&
                    PadNameKey(previous, control) == PadNameKey(pad, control));
                if (replacement != null) lanPads[control] = replacement;
            }
            var seats = LanLocalSeats;
            foreach (var seat in localPresentations)
            {
                int index = Array.IndexOf(seats, seat.localRosterIndex);
                if (seat.localBinding != null && index >= 0) seat.localBinding.DeviceId = LanDeviceId(index);
            }
        }

        private static string PadNameKey(Gamepad pad, int assignedControl)
        {
            // Without a stable device serial the explicit LAN assignment owns
            // the nickname, including for two indistinguishable controllers.
            string serial = pad.description.serial;
            return string.IsNullOrWhiteSpace(serial) ? "lan-pad-assignment-" + assignedControl :
                "lan-pad-serial-" + pad.description.interfaceName + "-" + serial;
        }

        private void SaveLanNamePreference(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 24 || value.Any(char.IsControl)) return;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if (lanEvidence != null) return;
#endif
            PlayerPrefs.SetString(key, value.Trim());
            PlayerPrefs.Save();
        }

        private void SendLanSeat(LanSeatRequest request)
        {
            if (lanHost != null)
            {
                string error = lanHost.EditLocal(request);
                lanRoomNotice = error;
                if (error != null && request.Operation == LanSeatOperation.Add) lanPads.Remove(request.LocalControl);
                lanRosterRevision = -1;
            }
            else if (lanGuest?.Edit(request) != true)
            {
                if (request.Operation == LanSeatOperation.Add) lanPads.Remove(request.LocalControl);
                lanRoomNotice = "Изменение не отправлено.";
            }
        }

        private sealed class LanMapChoice
        {
            internal readonly string Key, Name;
            internal readonly int Starts;
            internal readonly Action<NativeLobbyConfiguration> Apply;
            internal LanMapChoice(string key, string name, int starts, Action<NativeLobbyConfiguration> apply)
            { Key = key; Name = name; Starts = starts; Apply = apply; }
        }

        private static readonly LanMapChoice[] LanMaps =
        {
            new LanMapChoice("crossings", CrossingsLobbyName, 2, _ => { }),
            new LanMapChoice("null-dock", NullDockMap.DisplayName, 2, s => s.NullDock = true),
            new LanMapChoice("basalt", BasaltLobbyName, 2, s => s.BasaltCrown = true),
            new LanMapChoice("moss", MossLobbyName, 4, s => s.MossHighland = true),
            new LanMapChoice("meridian", MeridianLobbyName, 4, s => s.WhiteMeridian = true),
            new LanMapChoice("thermal-rift", ThermalRiftMap.DisplayName, 4, s => s.ThermalRift = true),
            new LanMapChoice("nereida", NereidaLobbyName, 4, s => s.Nereida = true),
            new LanMapChoice("foundry", FoundryLobbyName, 6, s => s.Foundry = true),
            new LanMapChoice("antenna", AntennaCityMap.DisplayName, 6, s => s.AntennaCity = true),
            new LanMapChoice("mirror", DeafMirrorMap.DisplayName, 8, s => s.DeafMirror = true),
            new LanMapChoice("grove", GroveLobbyName, 8, s => s.CrimsonGrove = true)
        };

        private static void ConfigureLanMap(NativeLobbyConfiguration setup, LanMapChoice choice)
        {
            setup.Foundry = setup.AiTestMap = setup.CrimsonGrove = setup.AntennaCity = setup.DeafMirror =
                setup.ThermalRift = setup.Nereida = setup.BasaltCrown = setup.MossHighland = setup.WhiteMeridian = setup.NullDock = false;
            choice.Apply(setup);
        }

        private void ChangeLanMap(LanMapChoice choice)
        {
            if (!lanHost.ChangeMap(choice.Key, choice.Name, choice.Starts, setup => ConfigureLanMap(setup, choice)))
                lanRoomNotice = "На карте нет стартов для всех игроков.";
            else
            {
                lanRoomNotice = null;
                RememberMatchMap(choice.Key);
            }
        }

        private void PumpLanCatalog(double now)
        {
            if (now >= lanNextSearch)
            {
                lanNextSearch = now + 0.8;
                lanSearch.Search();
            }
            bool changed = false;
            lanSearch.Collect((bytes, sender) =>
            {
                LanAnnouncement room;
                try { room = LanJson.Read<LanAnnouncement>(LanPacket.Text(bytes)); }
                catch (JsonException) { return; }
                if (room == null || !Guid.TryParseExact(room.RoomId, "N", out _) || room.Port < 1 || room.Port > 65535 ||
                    room.Free < 0 || room.Free > 8 || string.IsNullOrWhiteSpace(room.Name) || room.Name.Length > 48 ||
                    string.IsNullOrWhiteSpace(room.Map) || room.Map.Length > 60) return;
                if (!lanKnown.TryGetValue(room.RoomId, out var old) || old.Room.Free != room.Free ||
                    old.Room.SpectatorSpace != room.SpectatorSpace || old.Room.InProgress != room.InProgress ||
                    old.Room.Name != room.Name || old.Room.Map != room.Map || old.Room.Capacity != room.Capacity || old.Room.Domination != room.Domination || old.Room.RequiresPassword != room.RequiresPassword) changed = true;
                lanKnown[room.RoomId] = (room, new IPEndPoint(sender.Address, room.Port), now);
            });
            foreach (var expired in lanKnown.Where(row => now - row.Value.Seen > 3).Select(row => row.Key).ToArray())
            {
                lanKnown.Remove(expired);
                changed = true;
            }
            if (changed) PaintLanCatalog();
        }

        private void PumpInternetCatalog(double now)
        {
            if (internetListings == null && now >= lanNextSearch)
            {
                lanNextSearch = now + 1;
                internetListings = internetRooms.ReadCatalog(internetSearch.Token);
            }
            if (internetListings?.IsCompleted != true) return;
            try
            {
                ApplyInternetCatalog(internetListings.GetAwaiter().GetResult(), now);
            }
            catch (Exception error) when (InternetRoomService.NetworkError(error))
            {
                lanKnown.Clear();
                PaintLanCatalog();
                SetCatalogOffline(true);
                lanStatus.text = "";
                internetReady = false;
            }
            finally
            {
                internetListings = null;
                lanScreen.Q<Button>("lan-create").SetEnabled(internetReady && !lanResumeCatalog);
            }
        }

        private void ApplyInternetCatalog(InternetCatalogSnapshot snapshot, double now)
        {
            SetCatalogOffline(false);
            UpdateActivity(snapshot.Activity);
            var listings = snapshot.Rooms.Where(room => room != null &&
                Guid.TryParseExact(room.RoomId, "N", out _) && !room.InProgress && room.Free >= 0 && room.Free <= 8 &&
                !string.IsNullOrWhiteSpace(room.Name) && room.Name.Length <= 48 &&
                !string.IsNullOrWhiteSpace(room.Map) && room.Map.Length <= 60).ToArray();
            var old = lanKnown.Values.Select(row => LanJson.Write(row.Room)).OrderBy(value => value).ToArray();
            lanKnown.Clear();
            foreach (var room in listings) lanKnown[room.RoomId] = (room, null, now);
            if (!old.SequenceEqual(lanKnown.Values.Select(row => LanJson.Write(row.Room)).OrderBy(value => value)))
                PaintLanCatalog();
            if (!internetReady) lanStatus.text = "";
            internetReady = true;
            lanScreen.Q<Button>("lan-create").SetEnabled(!lanResumeCatalog);
        }

        private void RefreshLanLaunch(LanRoomState room, bool host)
        {
            string blocker = host ? LanHostLaunchBlocker(room) :
                room == null ? "Подключаемся к хосту." : "Матч запускает хост.";
            string notice = room?.Error ?? lanRoomNotice;
            SetLobbyLaunchState(lanStart, lanStatus, blocker, notice);
        }

        private string LanHostLaunchBlocker(LanRoomState room)
        {
            if (lanHost == null || room?.Roster == null) return "Комната ещё не готова.";
            if (preparing) return "Матч готовится к запуску.";
            if (lanHost.CountingDown) return "Идёт отсчёт до начала матча.";
            if (!lanHost.Published) return "Связь с каталогом интернет-игр недоступна.";
            if (room.Roster.Count(row => row.Player.Team != 0) < 2) return "Добавьте не менее двух участников.";
            if (!LanRoomControlsPresent(room)) return "Подключите геймпады участников.";
            if (!lanHost.CanStart) return "Матч уже запущен.";
            if (room.Revision != lanValidatedRevision || room.MapKey != lanValidatedMap)
            {
                var setup = lanHost.Setup;
                lanRosterBlocker = setup.ValidateLobby(ComposeLobbyProfile(lanBalance, setup), true, true);
                lanValidatedRevision = room.Revision;
                lanValidatedMap = room.MapKey;
            }
            return lanRosterBlocker;
        }

        private void BeginLanHostMatch()
        {
            var room = lanHost?.Room;
            if (LanHostLaunchBlocker(room) != null)
            {
                RefreshLanLaunch(room, true);
                return;
            }
            lanRoomNotice = null;
            lanHost.RequestStartCountdown(Time.realtimeSinceStartupAsDouble);
            RefreshLanLaunch(room, true);
        }

        private void StartLanHostPreparation()
        {
            var room = lanHost?.Room;
            if (LanHostLaunchBlocker(room) != null)
            {
                RefreshLanLaunch(room, true);
                return;
            }
            matchSetup = lanHost.Setup;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if (NetworkLoadRequested)
            {
                matchSetup.HasExplicitSeed = true;
                matchSetup.ExplicitSeed = 120950;
            }
            if (lanRouteComparison)
            {
                matchSetup.HasExplicitSeed = true;
                matchSetup.ExplicitSeed = 7;
            }
#endif
            BeginLanPreparation();
            StartCoroutine(LoadingPreparation.Run(PrepareLobbyMatch(), FailLanPreparation));
        }

        private void BeginLanGuestMatch(LanMatchStart start)
        {
            lanPreparingGuest = true;
            EnsureBalanceStore();
            lanBalance = balanceStore.ReleasedProfile;
            var mapChoice = LanMaps.FirstOrDefault(choice => choice.Key == start.MapKey);
            if (mapChoice == null) { ShowLanCatalog("Карта комнаты не найдена."); return; }
            matchSetup = new NativeLobbyConfiguration
            {
                NetworkRoom = true, Domination = start.Domination,
                Participants = start.Roster.Select(seat => seat.ToParticipant()).ToList()
            };
            ConfigureLanMap(matchSetup, mapChoice);
            profile = WithRiftYards(ComposeLobbyProfile(lanBalance, matchSetup),start.RiftRearYards??ThermalRearYards.Both);
            if (profile.ProfileId != start.ProfileId || profile.Revision != start.ProfileRevision || profile.AuthoredMap.Id != start.MapId)
            {
                ShowLanCatalog("У хоста другая версия карты или баланса.");
                return;
            }
            ownerFrame = null;
            lanPublicGeometry = new NavGeometry(profile.ArenaHalfExtent, profile.AuthoredMap.MovementBlockers.ToArray(), 1);
            generation = start.Generation;
            sequence = 0;
            lanParticipants = matchSetup.Participants.Select((seat, i) => new OfflineParticipant(LanRoomHost.OwnerId(i),
                i + 1, seat.Team, seat.Human ? OfflineControl.Human : OfflineControl.Ai, seat.HealthBonusPercent)).ToArray();
            var matchProfile = profile;
            var participants = lanParticipants;
            var geometry = lanPublicGeometry;
            lanGuest.PreparePlayer = frame => frame.Materialize(matchProfile, participants, geometry);
            lanGuest.PrepareObserver = packet => packet.Materialize(matchProfile, participants);
            selection.Clear();
            paused = true;
            ResetChat();
            ResetSpectatorPresentation();
            BeginLanPreparation();
            StartCoroutine(LoadingPreparation.Run(PrepareLanGuest(), FailLanPreparation));
        }

        private void BeginLanPreparation()
        {
            CloseLobbyColorPicker(false);
            CloseLobbyScreenPicker(false);
            menuNavigation.Start = null;
            lanScreen?.RemoveFromHierarchy();
            lanScreen = null;
            lanRoster = null;
            lanRosterRows = null;
            nativeMainMenu.ScreenRoot.style.display = DisplayStyle.None;
            menuNavigation.Start = null;
            menuNavigation.SetScope(null);
            preparing = preparingPresentation = true;
            cameraView.enabled = false;
            OrbitalLoadingView.SetTitle(loadingScreen, ReplayMapName(matchSetup));
            loadingScreen.Q<Label>("loading-profile").style.display = DisplayStyle.None;
            loadingScreen.Q<Label>("loading-status").text = "Подготовка сетевого матча…";
            panelRoot.Add(loadingScreen);
            loadingScreen.style.display = DisplayStyle.Flex;
        }

        private IEnumerator PrepareLanGuest()
        {
            yield return null;
            NativeGameplayAudioProfile.UseSession(balanceStore.ReleasedAudio);
            ModelDetailProfile.UseSession(balanceStore.ReleasedModelDetail);
            yield return PrepareMapPresentation();
            while (lanGuest.Frame == null)
            {
                if (!lanGuest.Connected) throw new InvalidOperationException(lanGuest.Failure);
                yield return null;
            }
            yield return PrepareLocalPresentations();
            loadingScreen.BringToFront();
            foreach (var seat in localPresentations) seat.cameraView.enabled = true;
            ReadPresentationFrame();
            Render();
            UpdateHud();
            UpdateMaps();
            yield return directContactSurface.Prepare(world.Actors.Values.Select(a => a.Hull));
            inLobby = preparing = preparingPresentation = false;
            loadingScreen.style.display = DisplayStyle.None;
            SetMatchUi(true);
            lanGuest.Ready();
        }

        private PlayableSnapshot ReadLanView(string owner)
        {
            if (LanGuest?.Frame is not LanOwnerFrame frame) return null;
            var coordinator = localCoordinator ?? this;
            if (coordinator.ownerFrame == null || frame.Sequence > coordinator.ownerFrame.Sequence)
            {
                var snapshots = LanGuest.Frames.Select(row => row.Prepared ?? row.Materialize(coordinator.profile, coordinator.lanParticipants,
                    coordinator.lanPublicGeometry)).ToDictionary(snapshot => snapshot.OwnerId);
                coordinator.ownerFrame = new OfflinePresentationFrame(snapshots, Array.Empty<OfflineReceipt>(), 0, coordinator.ownerFrame);
            }
            var pauseState = LanGuest.PauseState;
            paused = LanGuest.LostAt.HasValue || LanGuest.Failure != null || frame.Paused || menuPaused ||
                pauseState?.Author != null || pauseState?.Waiting?.Length > 0;
            return coordinator.ownerFrame.Views[owner];
        }

        private int LanDeviceId(int seatIndex)
        {
            var controls = LanLocalControls;
            int control = controls[seatIndex];
            return control == lanKeyboardControl ? 0 : lanPads.TryGetValue(control, out var pad) ? pad.deviceId : -1;
        }

        private void EndLanPresentation()
        {
            ObserveGuestReplay(leaving: true);
            DisposeLocalChildren();
            ResetLocalViewport();
            ResetPostMatch();
            ownerFrame = null;
            view = null;
            lanResult = null;
            if(lanSignalMap)CloseLanSignalMap();
            paused = menuPaused = false;
            lanPreparingGuest = false;
            inLobby = true;
            ClearLanMatchUi();
        }

        private void ClearLanMatchUi()
        {
            world.Clear();
            selection.Clear();
            CloseMap();
            SetMatchUi(false);
            if (cameraView) cameraView.enabled = false;
        }

        private bool awaitingLanRoomReturn;

        private bool RequestLanRoomReturn()
        {
            if (lanHost != null && runtime?.Result != null)
            {
                lanReturnToRoom = true;
                returningToLobby = true;
                input.WorldInputEnabled = false;
                runtime.RequestStop();
                return true;
            }
            if (RemoteMatch && LanGuest.Result != null && LanGuest.Return())
            {
                awaitingLanRoomReturn = true;
                notice = "Возвращаемся в комнату…";
                return true;
            }
            return false;
        }

        private void CompleteLanHostReturn()
        {
            lanHost.ReturnToLobby();
            runtime = null;
            returningToLobby = returningToMain = lanReturnToRoom = false;
            EndLanPresentation();
            ShowLanRoom(lanHost.Name, true);
        }

        private void FailLanPreparation(Exception error)
        {
            Debug.LogException(error);
            runtime?.RequestStop();
            runtime = null;
            inLobby = true;
            preparing = preparingPresentation = false;
            loadingScreen.style.display = DisplayStyle.None;
            ResetLocalViewport();
            SetMatchUi(false);
            ShowLanCatalog("Не удалось подготовить матч.");
        }

        private void BackFromLan()
        {
            if (lanResumeCatalog) { CloseLanResumeCatalog(); return; }
            DisposeLanConnections();
            lanScreen?.RemoveFromHierarchy();
            lanScreen = null;
            nativeMainMenu.RestoreFocus(nativeMainMenu.ScreenRoot.Q<Button>("main-network"));
        }

        private void DisposeLanConnections()
        {
            ObserveGuestReplay(leaving: true);
            guestReplayTicket = null;
            StopLanSearch();
            awaitingLanRoomReturn = false;
            nextReconnect = 0;
            observedHostLoss = null;
            lanMenuSeat = null;
            if (lanPauseBanner != null) lanPauseBanner.style.display = DisplayStyle.None;
            lanHost?.Dispose();
            lanGuest?.Dispose();
            lanSearch = null;
            lanHost = null;
            lanGuest = null;
            lanPreparingGuest = false;
            lanResumeCatalog = false;
            lanReturnToRoom = false;
            lanResult = null;
            lanBalance = null;
            lanKnown.Clear();
            lanPads.Clear();
            lanKeyboardControl = 0;
            lanConfirmedControls.Clear();
            lanScreenSlots.Clear();
            roomChatLines.Clear();
            lanNextSearch = 0;
        }
    }
}
