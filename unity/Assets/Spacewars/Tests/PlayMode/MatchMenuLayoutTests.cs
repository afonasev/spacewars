using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

public sealed class MatchMenuLayoutTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    PlayableBootstrap app;
    GameObject host;
    RenderTexture surface;
    VisualElement root;
    string directory;
    Gamepad pad;
    T Get<T>(string name) => (T)typeof(PlayableBootstrap).GetField(name, Private).GetValue(app);
    void Set(string name, object value) => typeof(PlayableBootstrap).GetField(name, Private).SetValue(app, value);
    void Call(string name, params object[] args) => typeof(PlayableBootstrap).GetMethod(name, Private).Invoke(app, args);

    [SetUp] public void Setup()
    {
        directory = Path.Combine(Application.temporaryCachePath, "match-menus-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        pad = InputSystem.AddDevice<Gamepad>();
        host = new GameObject("Match menu layout");
        app = host.AddComponent<PlayableBootstrap>();
        app.enabled = false;
        Set("profile", PlayableProfile.ThreeCrossingsDefault);
        Set("nativeMainMenuEnabled", true);
        Set("replayLibrary", new MatchReplayLibrary(directory));
        Set("replayTickets", new ReplayTicketStore(Path.Combine(directory, "tickets")));
        Call("CreateWorld");
        Call("CreateHud");
        Call("CreateSpectatorHud");
        Set("input", host.AddComponent<Spacewars.Input.PlayableInput>());
        Call("CreateLobby");
        root = Get<VisualElement>("root");
        root.style.width = 1280;
        root.style.height = 800;
        surface = new RenderTexture(1280, 800, 24);
        surface.Create();
        host.GetComponent<UIDocument>().panelSettings.targetTexture = surface;
    }

    [TearDown] public void Teardown()
    {
        host.GetComponent<UIDocument>().panelSettings.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(host);
        surface.Release();
        UnityEngine.Object.DestroyImmediate(surface);
        if (pad?.added == true) InputSystem.RemoveDevice(pad);
        Directory.Delete(directory, true);
    }

    [UnityTest]
    public IEnumerator ReplayBackDuringScoutArrivalReturnsParkedWithReplayFocus()
    {
        UnityEngine.Object.DestroyImmediate(Get<NativeMainMenu>("nativeMainMenu").gameObject);
        CommandPostBackdrop.BeginSession();
        Call("ShowMainMenu");
        yield return null;
        var menu = Get<NativeMainMenu>("nativeMainMenu");
        var scout = menu.ScreenRoot.Q<Image>("Scout");
        var replays = root.Q<Button>("main-replays");
        Assert.That(scout.style.translate.value.x.value, Is.GreaterThan(350));
        menu.Navigation.ActivateElement(replays);
        yield return null;
        menu.Navigation.ActivateElement(root.Q<Button>("replay-back"));
        yield return null;
        Assert.That(menu.ScreenRoot.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        Assert.That(scout.style.translate.value.x.value, Is.Zero.Within(.01));
        Assert.That(root.focusController.focusedElement, Is.SameAs(replays));
    }

    IEnumerator Capture(string name)
    {
        for (int frame = 0; frame < 5; frame++) yield return null;
        var output = Environment.GetEnvironmentVariable("SPACEWARS_MATCH_MENU_CAPTURE");
        if (string.IsNullOrEmpty(output)) yield break;
        Directory.CreateDirectory(output);
        var previous = RenderTexture.active;
        var image = new Texture2D(Mathf.RoundToInt(root.layout.width), surface.height, TextureFormat.RGB24, false);
        try
        {
            RenderTexture.active = surface;
            image.ReadPixels(new Rect(0, 0, image.width, image.height), 0, 0);
            image.Apply();
            File.WriteAllBytes(Path.Combine(output, name + ".png"), image.EncodeToPNG());
        }
        finally { RenderTexture.active = previous; UnityEngine.Object.Destroy(image); }
    }

    IEnumerator CheckSidebar(VisualElement page, float desktopWidth = 340)
    {
        var sidebar = page.Q(className: "match-menu-sidebar");
        Assert.NotNull(sidebar, page.name);
        Assert.That(sidebar.layout.width, Is.EqualTo(desktopWidth).Within(1), page.name);
        root.style.width = 920;
        yield return null;
        yield return null;
        Assert.That(sidebar.layout.width, Is.EqualTo(sidebar.parent.contentRect.width).Within(1), page.name);
        root.style.width = 1280;
        yield return null;
        yield return null;
        Assert.That(sidebar.layout.width, Is.EqualTo(desktopWidth).Within(1), page.name);
    }

    static void CheckActionSlots(Button button, bool showPad)
    {
        var icon = button.Q("menu-action-icon");
        Assert.NotNull(icon, button.name);
        Assert.That(icon.pickingMode, Is.EqualTo(PickingMode.Ignore), button.name);
        Assert.That(icon.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), button.name);
        var caption = button.Q<Label>("menu-action-caption");
        Assert.NotNull(caption, button.name);
        var captionWidth = caption.MeasureTextSize(caption.text, 0, VisualElement.MeasureMode.Undefined,
            0, VisualElement.MeasureMode.Undefined).x;
        var captionLeft = caption.resolvedStyle.unityTextAlign == TextAnchor.MiddleLeft
            ? caption.worldBound.xMin : caption.worldBound.center.x - captionWidth / 2;
        Assert.That(caption.worldBound.width + 1, Is.GreaterThanOrEqualTo(captionWidth), button.name);
        Assert.That(icon.worldBound.xMax, Is.LessThan(captionLeft), button.name);
        var glyph = button.Q<NativeControllerGlyph>();
        if (glyph == null)
        {
            Assert.False(showPad, button.name);
            return;
        }
        Assert.That(glyph.resolvedStyle.display, Is.EqualTo(showPad ? DisplayStyle.Flex : DisplayStyle.None), button.name);
        if (showPad)
            Assert.That(glyph.worldBound.xMin, Is.GreaterThan(captionLeft + captionWidth), button.name);
    }

    static void CheckMainMenuAction(Button button)
    {
        Assert.NotNull(button);
        var icon = button.Q("menu-action-icon");
        Assert.NotNull(icon, button.name);
        Assert.That(icon.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), button.name);
        var caption = button.Q<Label>("menu-action-caption");
        Assert.NotNull(caption, button.name);
        Assert.That(caption.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), button.name);
        Assert.That(caption.resolvedStyle.unityTextAlign, Is.EqualTo(TextAnchor.MiddleLeft), button.name);
        Assert.That(caption.worldBound.xMin, Is.GreaterThanOrEqualTo(button.worldBound.xMin), button.name);
        Assert.That(caption.worldBound.xMax, Is.LessThanOrEqualTo(button.worldBound.xMax + 1), button.name);
    }

    IEnumerator CheckControllerLayout(NativeMenuNavigation nav, string layout, string capture,
        Button[] actions, string[] symbols)
    {
        InputSystem.RegisterLayout("{\"name\":\"" + layout + "\",\"extend\":\"Gamepad\"}");
        var controller = (Gamepad)InputSystem.AddDevice(layout);
        try
        {
            controller.MakeCurrent();
            nav.UseGamepad();
            yield return Capture(capture);
            for (int i = 0; i < actions.Length; i++)
            {
                CheckActionSlots(actions[i], true);
                var label = actions[i].Q<Label>("controller-glyph-symbol");
                Assert.That(label.text, Is.EqualTo(symbols[i]));
                Assert.That(label.resolvedStyle.visibility,
                    Is.EqualTo(layout.StartsWith("Dual") ? Visibility.Hidden : Visibility.Visible));
            }
        }
        finally
        {
            InputSystem.RemoveDevice(controller);
            InputSystem.RemoveLayout(layout);
            pad.MakeCurrent();
            nav.UseGamepad();
        }
    }

    [UnityTest]
    public IEnumerator ExitedMatchOpensFromLibraryAndEscapeShowsReplayActions()
    {
        var setup = new NativeLobbyConfiguration();
        setup.InitializeParticipants();
        var profile = PlayableProfile.ThreeCrossingsDefault;
        var runtime = PlayableRuntime.CreateLobbyMatch(profile, 42, setup, startPaused: true);
        Set("matchSetup", setup);
        Set("runtime", runtime);
        try
        {
            Call("StartLocalReplayCapture", runtime, null);
            Assert.That(Get<object>("localReplaySave"), Is.Not.Null);
            runtime.RequestPause(false);
            float deadline = Time.realtimeSinceStartup + 15;
            while (runtime.Latest.Tick < 3 && !runtime.IsStopped && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(runtime.Latest.Tick, Is.GreaterThanOrEqualTo(3), runtime.Latest.Failure);
            runtime.RequestStop();
            var library = Get<MatchReplayLibrary>("replayLibrary");
            deadline = Time.realtimeSinceStartup + 15;
            while (library.Read().Last == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            var (entries, last) = new MatchReplayLibrary(directory).Read();
            var entry = entries.Single();
            Assert.That(last, Is.EqualTo(entry.Match.Id));
            Assert.That(entry.Saved, Is.False);
            Assert.That(entry.Match.LeftEarly, Is.True);
            Assert.That(entry.Match.LastTick, Is.EqualTo(runtime.Latest.Tick));
            Assert.That(entry.Match.Statistics.Tick, Is.EqualTo(entry.Match.LastTick));
            Set("runtime", null);
            Set("matchSetup", null);
            Call("ShowMainMenu");
            yield return null;
            Call("ShowReplayLibrary");
            var navigation = Get<NativeMenuNavigation>("menuNavigation");
            navigation.ActivateElement(root.Q<Button>("replay-watch"));
            deadline = Time.realtimeSinceStartup + 20;
            while (root.Q<Slider>("replay-position") == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            var slider = root.Q<Slider>("replay-position");
            Assert.That(slider, Is.Not.Null);
            var playback = Get<MatchReplayPlayback>("replayPlayback");
            playback.SetPaused(true);
            Set("paused", true);
            var panel = host.GetComponent<UIDocument>().panelSettings;
            panel.clearColor = true;
            panel.colorClearValue = new Color(.02f, .04f, .05f, 1);
            var timeline = root.Q("replay-controls");
            var clock = timeline.Q<Label>("replay-clock");
            var pause = timeline.Q<Button>("replay-pause");
            Assert.That(pause.ClassListContains("orbital-button"), Is.True);
            Assert.That(timeline.Query<Button>().ToList(), Is.EqualTo(new[] { pause }));
            float target = slider.highValue * .55f;
            slider.value = target;
            deadline = Time.realtimeSinceStartup + 5;
            while (Get<object>("replaySeek") != null && Time.realtimeSinceStartup < deadline)
            {
                Call("ApplyCompletedReplaySeek");
                yield return null;
            }
            Assert.That(playback.Position, Is.EqualTo(target).Within(.0001));
            Call("UpdateReplayPlayback");
            foreach (int width in new[] { 480, 1280 })
            {
                root.style.width = width;
                yield return null;
                yield return null;
                var controls = root.Q("spectator-controls").worldBound;
                var table = root.Q("spectator-table-scroll").worldBound;
                Assert.That(timeline.worldBound.yMin, Is.GreaterThanOrEqualTo(controls.yMax - .5f));
                Assert.That(timeline.worldBound.yMax, Is.LessThanOrEqualTo(table.yMin + .5f));
                Assert.That(slider.worldBound.yMin, Is.GreaterThanOrEqualTo(timeline.worldBound.yMin));
                Assert.That(slider.worldBound.yMax, Is.LessThanOrEqualTo(timeline.worldBound.yMax));
                Assert.That(slider.worldBound.xMin, Is.GreaterThanOrEqualTo(pause.worldBound.xMax));
                Assert.That(slider.worldBound.xMax, Is.LessThanOrEqualTo(clock.worldBound.xMin));
                Assert.That(slider.worldBound.width, Is.GreaterThan(0));
                var track = slider.Q(className: "unity-base-slider__tracker");
                var handle = slider.Q(className: "unity-base-slider__dragger");
                Assert.That(handle.worldBound.center.y, Is.EqualTo(track.worldBound.center.y).Within(1));
            }
            yield return Capture("replay-timeline");
            slider.Focus();
            using (var escape = KeyDownEvent.GetPooled(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape }))
            {
                escape.target = slider;
                slider.SendEvent(escape);
            }

            var menu = root.Q("replay-menu-card");
            Assert.That(menu, Is.SameAs(navigation.Scope));
            Assert.That(menu.Query<Button>().ToList().Select(button => button.text),
                Is.EqualTo(new[] { "Продолжить", "Настройки", "Завершить" }));
            yield return Capture("replay-pause-menu");
            navigation.ActivateElement(menu.Q<Button>("replay-settings"));
            Assert.That(Get<VisualElement>("childMenu"), Is.Not.Null);
            navigation.Back();
            Assert.That(navigation.Scope, Is.SameAs(menu));
            navigation.ActivateElement(menu.Q<Button>("replay-resume"));
            Assert.That(playback.Paused, Is.True);
            var minimapMenu = root.Q<Button>("minimap-menu");
            Assert.That(minimapMenu.tooltip, Is.EqualTo("Меню паузы"));
            navigation.ActivateElement(minimapMenu);
            Assert.That(navigation.Scope, Is.SameAs(menu));
            navigation.ActivateElement(menu.Q<Button>("replay-finish"));
            Assert.That(root.Q<Label>("result-title").text, Is.EqualTo("Статистика · До выхода"));
            navigation.Back();
            Assert.That(Get<VisualElement>("replayScreen"), Is.Not.Null);
        }
        finally { runtime.RequestStop(); }
    }

    [UnityTest]
    public IEnumerator NaturalDefeatKeepsTheMatchOpenAndRestrictsTheNetworkView()
    {
        var profile = PlayableProfile.ThreeCrossingsDefault;
        var domainField = typeof(PlayableRuntime).GetField("domain", Private);
        foreach (bool network in new[] { true, false })
        {
            var setup = new NativeLobbyConfiguration { NetworkRoom = network, Domination = false,
                HasExplicitSeed = true, ExplicitSeed = 42 };
            setup.InitializeParticipants();
            setup.Participants.Add(new NativeLobbyParticipant { Team = setup.HumanTeam, Color = 2 });
            var runtime = PlayableRuntime.CreateLobbyMatch(profile, network ? 51 : 52, setup, startPaused: true);
            Set("matchSetup", setup);
            Set("runtime", runtime);
            try
            {
                float deadline = Time.realtimeSinceStartup + 15;
                while (!runtime.IsPrepared && !runtime.IsStopped && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.That(runtime.IsPrepared, Is.True, runtime.Latest.Failure);
                string owner = runtime.MatchConfiguration.Roster.Single(player => player.Control == OfflineControl.Human).Id;
                Assert.That(runtime.EnableLocalDefeatObservation(owner), Is.False);
                if (!network) Assert.That(runtime.RequestSurrender(owner), Is.False);

                var initial = runtime.ParticipantView(owner);
                int headquartersId = initial.Buildings.Single(building =>
                    building.Owner == initial.Owner && building.Kind == PlayableBuildingKind.Headquarters).Id;
                var domain = domainField.GetValue(runtime);
                domain.GetType().GetMethod("Damage", Private).Invoke(domain, new object[] { headquartersId, 100000 });
                runtime.RequestPause(false);
                deadline = Time.realtimeSinceStartup + 15;
                while (!runtime.ParticipantView(owner).OwnerEliminated && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.That(runtime.ParticipantView(owner).OwnerEliminated, Is.True);
                Assert.That(runtime.Result, Is.Null);

                Call("ReadPresentationFrame");
                if (network)
                {
                    Assert.That(Get<bool>("spectatorMode"), Is.False);
                    Assert.That(Get<PlayableSnapshot>("view").Vision.Team, Is.EqualTo(initial.Team));
                    Assert.Throws<ArgumentException>(() => runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId));
                }
                else
                {
                    deadline = Time.realtimeSinceStartup + 15;
                    while (!Get<bool>("spectatorMode") && Time.realtimeSinceStartup < deadline)
                    {
                        Call("ReadPresentationFrame");
                        yield return null;
                    }
                    Assert.That(Get<bool>("spectatorMode"), Is.True);
                    Assert.That(Get<PlayableSnapshot>("view"), Is.SameAs(Get<PlayableSpectatorFrame>("spectatorFrame").Overview));
                }
            }
            finally
            {
                runtime.RequestStop();
                Set("runtime", null);
            }
        }
    }

    void CheckLaunchHint(Button launch, Label hint, string message)
    {
        Assert.That(hint.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
        Assert.False(launch.enabledInHierarchy);
        var target = launch.parent;
        Assert.AreSame(target, target.panel.Pick(launch.worldBound.center), "The disabled button must still have a hover target.");
        using (var enter = PointerEnterEvent.GetPooled())
        {
            enter.target = target;
            target.SendEvent(enter);
        }
        Assert.That(hint.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        StringAssert.Contains(message, hint.text);
    }

    [UnityTest]
    public IEnumerator LocalLaunchShowsBlockerOnlyOnHoverAndRecovers()
    {
        Get<NativeMainMenu>("nativeMainMenu").ScreenRoot.style.display = DisplayStyle.None;
        Call("ShowLobby");
        var setup = Get<NativeLobbyConfiguration>("lobbySetup");
        setup.Participants.Clear();
        Call("RebuildRoster");
        yield return Capture("local-launch-blocked-idle");
        var launch = Get<Button>("launchButton");
        var hint = Get<Label>("lobbyStatus");
        CheckLaunchHint(launch, hint, "не менее двух участников");
        Call("LaunchLobbyMatch");
        Assert.False(Get<bool>("preparing"));
        yield return Capture("local-launch-blocked-hovered");

        setup.Participants.Add(new NativeLobbyParticipant { Team = 1, Color = 0 });
        setup.Participants.Add(new NativeLobbyParticipant { Team = 2, Color = 1 });
        Call("RefreshLobbyValidation");
        Assert.True(launch.enabledInHierarchy);
        Assert.That(hint.style.display.value, Is.EqualTo(DisplayStyle.None));
        Assert.IsEmpty(hint.text);
    }

    [UnityTest]
    public IEnumerator GuestRoomActionsFitTheirPanelsAndShowTheHostMode()
    {
        Call("ShowLanRoom", "Сетевая комната", false);
        var room = new LanRoomState {
            Name = "Сетевая комната", MapKey = "moss", Map = MossHighlandMap.DisplayName, Capacity = 4,
            Revision = 1, Domination = true,
            Roster = new[] {
                new LanLobbySeat { Id = 1, Player = new LanStartSeat { Human = true, Name = "Хост", Team = 1 } },
                new LanLobbySeat { Id = 2, LocalControl = 0, CanWatch = true,
                    Player = new LanStartSeat { Human = true, Name = "Гость", Team = 2, Color = 1 } }
            }
        };
        Call("PaintLanRoom", room, false);
        var screen = Get<VisualElement>("lanScreen");
        var join = screen.Q<Button>("lan-join-local");
        var bot = screen.Q<Button>("lan-add-bot");
        var start = screen.Q<Button>("lan-start");
        var chat = screen.Q("lan-room-chat");
        var map = screen.Q(className: "match-menu-sidebar");
        var mapPreview = screen.Q(className: "lan-room-preview-frame");
        var mode = screen.Q<Button>("lobby-match-mode");
        yield return Capture("lan-guest-domination");

        Assert.NotNull(mapPreview);
        Assert.That(mapPreview.Q<PlayableMapSurface>().worldBound.height, Is.EqualTo(389).Within(2f));
        Assert.That(mapPreview.worldBound.height, Is.EqualTo(389).Within(2f));
        Assert.That(screen.Q<Label>("lan-map-story").worldBound.yMin,
            Is.GreaterThanOrEqualTo(mapPreview.worldBound.yMax));

        Assert.False(bot.enabledInHierarchy);
        Assert.False(start.enabledInHierarchy);
        CheckLaunchHint(start, screen.Q<Label>("lan-status"), "Матч запускает хост.");
        yield return Capture("lan-guest-launch-hint");
        using (var leave = PointerLeaveEvent.GetPooled())
        {
            leave.target = start.parent;
            start.parent.SendEvent(leave);
        }
        Assert.False(mode.enabledInHierarchy);
        Assert.IsNull(bot.Q<NativeControllerGlyph>());
        Assert.IsNull(start.Q<NativeControllerGlyph>());
        Assert.That(mode.Q<Label>().text, Is.EqualTo("Доминирование"));
        Assert.True(mode.Q("lobby-mode-switch").ClassListContains("lobby-mode-switch--active"));
        Assert.That(start.resolvedStyle.backgroundColor, Is.EqualTo(bot.resolvedStyle.backgroundColor));
        Assert.That(mode.resolvedStyle.color.r, Is.GreaterThan(bot.resolvedStyle.color.r));
        Assert.That(join.worldBound.xMin, Is.EqualTo(chat.worldBound.xMin).Within(1));
        Assert.That(mode.worldBound.xMax, Is.EqualTo(chat.worldBound.xMax).Within(1));
        Assert.That(bot.layout.width, Is.EqualTo(join.layout.width).Within(1));
        Assert.That(mode.layout.width, Is.EqualTo(join.layout.width).Within(1));
        Assert.That(start.worldBound.xMin, Is.EqualTo(map.worldBound.xMin).Within(1));
        Assert.That(start.worldBound.xMax, Is.EqualTo(map.worldBound.xMax).Within(1));
        Assert.That(screen.Q("lan-team-1").worldBound.xMin, Is.EqualTo(screen.Q("lan-team-2").worldBound.xMin).Within(1));

        room.Domination = false;
        room.Revision++;
        Call("PaintLanRoom", room, false);
        root.style.width = 760;
        yield return Capture("lan-guest-elimination-stacked");
        mode = screen.Q<Button>("lobby-match-mode");
        Assert.False(mode.enabledInHierarchy);
        Assert.That(mode.Q<Label>().text, Is.EqualTo("Уничтожение"));
        Assert.False(mode.Q("lobby-mode-switch").ClassListContains("lobby-mode-switch--active"));
        Assert.That(start.worldBound.xMin, Is.EqualTo(map.worldBound.xMin).Within(1));
        Assert.That(start.worldBound.xMax, Is.EqualTo(map.worldBound.xMax).Within(1));
        var hostRemove = screen.Q<Button>("lan-seat-remove-1");
        var guestRemove = screen.Q<Button>("lan-seat-remove-2");
        Assert.That(hostRemove.worldBound.xMax, Is.EqualTo(guestRemove.worldBound.xMax).Within(1));
        Assert.That(hostRemove.worldBound.center.y, Is.EqualTo(screen.Q("lan-pad-rebind--1").worldBound.center.y).Within(1));
        Assert.That(screen.Q("lan-map-choice").layout.height, Is.LessThan(60));

        root.style.width = 520;
        yield return Capture("lan-guest-narrow");
        foreach (var action in new[] { join, bot, mode })
        {
            Assert.That(action.worldBound.xMin, Is.EqualTo(chat.worldBound.xMin).Within(1), action.name);
            Assert.That(action.worldBound.xMax, Is.EqualTo(chat.worldBound.xMax).Within(1), action.name);
        }
        Assert.That(mode.worldBound.yMin, Is.GreaterThanOrEqualTo(bot.worldBound.yMax - 1));
        Assert.That(start.worldBound.yMax, Is.LessThanOrEqualTo(root.worldBound.yMax));
    }

    [UnityTest]
    public IEnumerator GuestCanOpenOnlyEditableRoomDropdowns()
    {
        Call("ShowLanRoom", "Сетевая комната", false);
        Set("lanKeyboardControl", 0);
        var room = new LanRoomState {
            Name = "Сетевая комната", MapKey = "moss", Map = MossHighlandMap.DisplayName, Capacity = 4,
            Revision = 1,
            Roster = new[] {
                new LanLobbySeat { Id = 1, Player = new LanStartSeat { Human = true, Name = "Хост", Team = 1 } },
                new LanLobbySeat { Id = 2, LocalControl = 0, CanWatch = true,
                    Player = new LanStartSeat { Human = true, Name = "Гость", Team = 2, Color = 1 } },
                new LanLobbySeat { Id = 3, Player = new LanStartSeat { Team = 1, Color = 2, HealthBonusPercent = 25 } },
                new LanLobbySeat { Id = 4, Player = new LanStartSeat { Human = true, Name = "Зритель", Team = 0 } }
            }
        };
        Call("PaintLanRoom", room, false);
        yield return Capture("lan-guest-read-only-fields");
        var screen = Get<VisualElement>("lanScreen");
        var navigation = Get<NativeMenuNavigation>("menuNavigation");
        void Press(DropdownField field)
        {
            var input = field.Q(className: DropdownField.inputUssClassName);
            var mouse = new Event { type = EventType.MouseDown, button = 0, mousePosition = input.worldBound.center };
            using var press = PointerDownEvent.GetPooled(mouse);
            press.target = input;
            input.SendEvent(press);
        }

        foreach (var name in new[] { "lan-map-choice", "lan-team-1", "lan-team-3", "lan-team-4",
            "lan-health-1", "lan-health-2", "lan-health-3", "lan-difficulty-3", "lan-pad-rebind--1" })
        {
            var field = screen.Q<DropdownField>(name);
            Assert.NotNull(field, name);
            Assert.False(field.enabledInHierarchy, name);
            Assert.False(navigation.Controls().Contains(field), name);
            Assert.That(field.Q(className: "unity-base-popup-field__arrow").resolvedStyle.visibility,
                Is.EqualTo(Visibility.Hidden), name);
            Press(field);
            Assert.IsNull(root.Q("menu-dropdown-overlay"), name);
            navigation.ActivateElement(field);
            Assert.IsNull(root.Q("menu-dropdown-overlay"), name);
        }
        Assert.That(screen.Q<DropdownField>("lan-map-choice").value, Is.EqualTo(room.Map));
        Assert.That(screen.Q<DropdownField>("lan-health-3").value, Is.EqualTo("HP +25%"));
        Assert.False(screen.Q<Button>("lan-color-trigger-1").enabledInHierarchy);

        var team = screen.Q<DropdownField>("lan-team-2");
        Assert.That(team.Q(className: "unity-base-popup-field__arrow").resolvedStyle.visibility,
            Is.EqualTo(Visibility.Visible));
        foreach (var field in new[] { team, screen.Q<DropdownField>("lan-pad-rebind-0") })
        {
            Assert.True(navigation.Controls().Contains(field), field.name);
            Press(field);
            Assert.NotNull(root.Q("menu-dropdown-overlay"), field.name);
            yield return null;
            yield return null;
            var popup = root.Q(className: "menu-dropdown-popup");
            if (field == team) Assert.Less(popup.worldBound.width, team.worldBound.width);
            foreach (var label in popup.Query<Label>(className: "unity-base-dropdown__label").ToList())
            {
                float textWidth = label.MeasureTextSize(label.text, 0, VisualElement.MeasureMode.Undefined,
                    0, VisualElement.MeasureMode.Undefined).x;
                Assert.That(label.contentRect.width + 0.5f, Is.GreaterThanOrEqualTo(textWidth), label.text);
            }
            if (field == team)
            {
                Color RowColor(int index) => popup.Q<Button>("menu-dropdown-option-" + index).resolvedStyle.backgroundColor;
                Assert.That(RowColor(2), Is.EqualTo(RowColor(0)));
                Assert.That(RowColor(3), Is.Not.EqualTo(RowColor(2)));
                Assert.That(RowColor(1), Is.Not.EqualTo(RowColor(3)), "The selected team remains highlighted.");
                yield return Capture("lan-guest-own-team-open");
            }
            navigation.Back();
            Assert.IsNull(root.Q("menu-dropdown-overlay"), field.name);
        }
    }

    [UnityTest] public IEnumerator MatchScreensShareCompactRowsAndPreserveSelection()
    {
        yield return null;
        yield return Capture("main");
        foreach (var id in new[] { "main-network", "main-replays", "main-settings" })
            CheckMainMenuAction(root.Q<Button>(id));
        Get<NativeMainMenu>("nativeMainMenu").ScreenRoot.style.display = DisplayStyle.None;
        Call("ShowLobby");
        yield return Capture("single");
        yield return CheckSidebar(Get<VisualElement>("lobbyScreen"), 431);
        var seat = root.Q(className: "premium-participant");
        Assert.That(seat.layout.height, Is.EqualTo(46).Within(1));
        Call("ShowMainMenu");
        Call("OpenLanGames");
        Call("SetLanMode", true);
        var first = new LanAnnouncement { RoomId = "00000000000000000000000000000001", Name = "Лира", Map = "Переправа (2)", Capacity = 2, Free = 1, RequiresPassword = true };
        var full = new LanAnnouncement { RoomId = "00000000000000000000000000000002", Name = "Только свои", Map = MossHighlandMap.DisplayName, Capacity = 4, Free = 0 };
        Call("ApplyInternetCatalog", new InternetCatalogSnapshot {
            Rooms = new[] { first, full }, Activity = new InternetCatalogActivity { Waiting = 2, Playing = 1, Day = 18, Week = 106 }
        }, 0d);
        Assert.True(root.Q<Button>("lan-create").enabledInHierarchy);
        root.Q<Button>("lan-join-" + first.RoomId).Focus();
        yield return Capture("catalog");
        var stats = root.Q("lan-catalog-stats");
        var internetMode = root.Q<Button>("lan-mode-internet");
        var playerName = root.Q<TextField>("lan-player-name");
        void CheckCatalogHeader()
        {
            Assert.That(stats.parent, Is.SameAs(playerName.parent));
            Assert.That(stats.worldBound.xMin, Is.GreaterThanOrEqualTo(internetMode.worldBound.xMax - 1));
            Assert.That(stats.worldBound.xMax, Is.LessThanOrEqualTo(playerName.worldBound.xMin + 1));
            Assert.That(stats.worldBound.center.y, Is.EqualTo(playerName.worldBound.center.y).Within(6));
            Assert.That(stats.Query<Label>().ToList().Select(label => label.text),
                Is.EqualTo(new[] { "2", "Ждут старта", "1", "Идут сейчас", "18", "Начались за 24 часа", "106", "Начались за 7 дней" }));
        }
        CheckCatalogHeader();
        var catalogListTop = root.Q("lan-rooms").worldBound.yMin;
        var create = root.Q<Button>("lan-create");
        var join = root.Q<Button>("lan-join-selected");
        var back = root.Q<Button>("lan-back");
        CheckActionSlots(create, false);
        CheckActionSlots(join, false);
        CheckActionSlots(back, false);
        Assert.That(internetMode.Q("menu-action-icon"), Is.Null);
        Assert.That(root.Q<Button>("lan-mode-local").Q("menu-action-icon"), Is.Null);
        Assert.That(join.worldBound.xMin - create.worldBound.xMax, Is.EqualTo(12).Within(1));
        var catalog = Get<VisualElement>("lanScreen");
        yield return CheckSidebar(catalog, 431);
        string[] keyboardHints = { "Esc", "Enter", "N", "Ctrl+←", "Ctrl+→" };
        Assert.False(catalog.Query<TextElement>().ToList().Any(e => keyboardHints.Contains(e.text)));
        var nav = Get<NativeMenuNavigation>("menuNavigation");
        nav.UseGamepad();
        yield return Capture("catalog-pad");
        CheckActionSlots(create, true);
        CheckActionSlots(join, true);
        CheckActionSlots(back, true);
        var catalogActions = new[] { back, create, join };
        yield return CheckControllerLayout(nav, "DualMatchMenuPad", "catalog-playstation", catalogActions, new[] { "○", "□", "✕" });
        yield return CheckControllerLayout(nav, "SwitchMatchMenuPad", "catalog-nintendo", catalogActions, new[] { "A", "Y", "B" });
        Assert.That(root.Q<Button>("lan-create").Q<NativeControllerGlyph>().resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
        nav.UseKeyboardMouse();
        Assert.That(root.Q<Button>("lan-create").Q<NativeControllerGlyph>().style.display.value, Is.EqualTo(DisplayStyle.None));
        nav.UseGamepad();
        var row = root.Q<Button>("lan-join-" + first.RoomId);
        Assert.That(row.layout.height, Is.EqualTo(28).Within(1));
        Assert.That(row.Query<Label>().ToList().Select(cell => cell.text), Does.Contain("1/2"));
        Assert.NotNull(root.Q("lan-catalog-preview").Q<PlayableMapSurface>());
        Assert.That(root.Q("lan-catalog-preview").Q<PlayableMapSurface>().worldBound.height,
            Is.EqualTo(389).Within(2f));
        Assert.That(root.Q(className: "lan-catalog-preview-frame").worldBound.height,
            Is.EqualTo(389).Within(2f));
        nav.Activate();
        yield return Capture("join-password");
        var password = root.Q<TextField>("lan-room-password");
        Assert.That(password.isPasswordField, Is.True);
        Assert.That(Get<NativeMenuNavigation>("menuNavigation").Scope.Contains(password), Is.True);
        nav.Activate();
        yield return Capture("keyboard");
        nav.Back();
        nav.Back();
        root.Q<Button>("lan-join-" + full.RoomId).Focus();
        Assert.False(root.Q<Button>("lan-join-selected").enabledSelf);
        full.Name = first.Name;
        Call("PaintLanCatalog");
        Assert.AreEqual(full.RoomId, Get<string>("selectedCatalogRoom"), "Names can match, identities cannot");
        full.Name = new string('А', 48);
        Call("PaintLanCatalog");
        Assert.AreEqual(full.RoomId, Get<string>("selectedCatalogRoom"));
        root.style.width = 760;
        yield return Capture("catalog-narrow");
        CheckCatalogHeader();
        CheckActionSlots(create, true);
        CheckActionSlots(join, true);
        CheckActionSlots(back, true);
        Assert.That(root.Q("lan-catalog-preview").layout.height, Is.Positive);
        root.style.width = 1280;
        Call("ApplyInternetCatalog", new InternetCatalogSnapshot { Rooms = new[] { first } }, 1d);
        Assert.IsNull(Get<string>("selectedCatalogRoom"));
        Assert.False(root.Q<Button>("lan-join-selected").enabledSelf);
        Call("SetCatalogOffline", true);
        yield return Capture("internet-offline");
        Assert.That(root.Q("lan-catalog-offline").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
        Assert.That(stats.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
        Call("SetLanMode", false);
        nav.UseKeyboardMouse();
        yield return Capture("catalog-lan");
        Assert.That(stats.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
        Assert.That(root.Q("lan-rooms").worldBound.yMin, Is.EqualTo(catalogListTop).Within(1));
        Set("lanEvidence", directory);
        root.Q<TextField>("lan-player-name").value = "Vega";
        Call("ShowLanCreation");
        yield return Capture("create");
        var roomName = root.Q<TextField>("lan-room-name");
        var roomPassword = root.Q<TextField>("lan-room-password");
        Assert.AreEqual("Vega", roomName.value);
        var allowObservers = root.Q<Toggle>("lan-allow-spectators");
        Assert.IsTrue(allowObservers.value);
        nav.UseGamepad();
        allowObservers.Focus();
        nav.Activate();
        Assert.IsFalse(allowObservers.value);
        nav.Activate();
        Assert.IsTrue(allowObservers.value);
        nav.UseKeyboardMouse();
        void CheckCreateFieldEdges()
        {
            var nameInput = roomName.Q(className: "unity-base-field__input").worldBound;
            var passwordInput = roomPassword.Q(className: "unity-base-field__input").worldBound;
            Assert.That(nameInput.xMin, Is.EqualTo(passwordInput.xMin).Within(.5f), "Left input edges");
            Assert.That(nameInput.xMax, Is.EqualTo(passwordInput.xMax).Within(.5f), "Right input edges");
        }
        CheckCreateFieldEdges();
        root.style.width = 440;
        yield return Capture("create-narrow");
        CheckCreateFieldEdges();
        root.style.width = 1280;
        Call("CreateLanRoom", "Vega");
        var lanHost = Get<LanRoomHost>("lanHost");
        if (string.IsNullOrEmpty(PlayerPrefs.GetString("last-match-map")))
            Assert.That(lanHost.Room.MapKey, Is.EqualTo("crossings"), "First available map on a fresh client");
        Assert.That(lanHost.Room.Map, Does.EndWith("(" + lanHost.Room.Capacity + ")"));
        var startHint = Get<Label>("lanStatus");
        var networkStart = Get<Button>("lanStart");
        yield return Capture("lan-host-missing-participant");
        CheckLaunchHint(networkStart, startHint, "не менее двух участников");
        yield return Capture("lan-host-launch-hint");
        Assert.True(lanHost.AddBot());
        Call("PaintLanRoom", lanHost.Room, true);
        yield return Capture("room");
        Assert.True(networkStart.enabledSelf);
        Assert.IsEmpty(startHint.text);
        var botSeat = lanHost.Room.Roster.Single(row => !row.Player.Human);
        int hostTeam = lanHost.Room.Roster.Single(row => row.LocalControl == 0).Player.Team;
        root.Q<DropdownField>("lan-team-" + botSeat.Id).index = hostTeam - 1;
        Call("PaintLanRoom", lanHost.Room, true);
        Assert.False(networkStart.enabledSelf);
        Assert.IsNotEmpty(startHint.text);
        Call("BeginLanHostMatch");
        Assert.False(lanHost.CountingDown);
        root.Q<DropdownField>("lan-team-" + botSeat.Id).index = botSeat.Player.Team - 1;
        Call("PaintLanRoom", lanHost.Room, true);
        Assert.True(networkStart.enabledSelf);
        int hostId = lanHost.Room.Roster.Single(row => row.LocalControl == 0).Id;
        root.Q<DropdownField>("lan-team-" + hostId).value = "Зритель";
        Call("PaintLanRoom", lanHost.Room, true);
        Assert.IsTrue(lanHost.LocalSpectator);
        Assert.AreEqual(hostId, lanHost.Room.Roster.Last().Id);
        Assert.IsNull(root.Q("lan-color-" + hostId));
        Assert.IsNull(root.Q("lan-health-" + hostId));
        Assert.IsFalse(root.Q<Button>("lan-join-local").enabledSelf);
        yield return Capture("room-observer");
        var role = root.Q<DropdownField>("lan-team-" + hostId);
        var roleLabel = role.Q<TextElement>(className: "unity-base-popup-field__text");
        Assert.That(roleLabel.text, Is.EqualTo("Зритель"));
        Assert.That(roleLabel.contentRect.width, Is.GreaterThanOrEqualTo(
            roleLabel.MeasureTextSize(roleLabel.text, 0, VisualElement.MeasureMode.Undefined,
                0, VisualElement.MeasureMode.Undefined).x), "Observer role must fit in the roster field.");
        root.Q<DropdownField>("lan-team-" + hostId).value = "1";
        Call("PaintLanRoom", lanHost.Room, true);
        Assert.IsFalse(lanHost.LocalSpectator);
        var addBot = root.Q<Button>("lan-add-bot");
        var localJoin = root.Q<Button>("lan-join-local");
        var toolbar = localJoin.parent;
        Assert.That(addBot.worldBound.xMin - localJoin.worldBound.xMax, Is.EqualTo(12).Within(1));
        Assert.That(toolbar.layout.yMax, Is.EqualTo(toolbar.parent.contentRect.yMax).Within(1));
        var chat = root.Q("lan-room-chat");
        void CheckChatGap() => Assert.That(localJoin.worldBound.yMin - chat.worldBound.yMax, Is.EqualTo(16).Within(1));
        CheckChatGap();
        var lines = Enumerable.Range(1, 50).Select(number => new LanChatLine
            { Name = "Vega", Text = "Сообщение " + number + "." }).ToArray();
        Call("ReceiveLanChat", (object)lines);
        yield return (IEnumerator)typeof(PlayableBootstrap).GetMethod("CheckRoomChatClip", Private).Invoke(app, null);
        CheckChatGap();
        Assert.That(toolbar.layout.yMax, Is.EqualTo(toolbar.parent.contentRect.yMax).Within(1));
        yield return CheckSidebar(Get<VisualElement>("lanScreen"), 431);
        Assert.That(root.Q("lan-roster-rows")?.Q(className: "premium-participant") ?? root.Q("native-lan-screen").Q(className: "premium-participant"), Is.Not.Null);
        Call("ShowLanCatalog", "", false);
        Call("BackFromLan");
        var terrain = new ThreeCrossingsMap(JsonUtility.FromJson<ThreeCrossingsProfileData>(Resources.Load<TextAsset>("ThreeCrossingsProfile").text));
        var balance = PlayableProfile.Create(PlayableProfile.ThreeCrossingsDefault.CopyData(), terrain, "Основной");
        var recording = new MatchReplayLibrary.Recording {
            Id = Guid.NewGuid(), MapName = "Переправа (2)", MapId = balance.AuthoredMap.Id,
            MapRevision = balance.AuthoredMap.Revision.ToString(), Balance = balance.CopyData(),
            ProfileLabel = balance.DisplayName, StartedAt = DateTimeOffset.UtcNow, LastTick = 3840,
            Players = new[] {new MatchReplayLibrary.Participant { Name = "Vega", Team = 1 },
                new MatchReplayLibrary.Participant { Name = "Маяк", Team = 2, Color = 2 }}
        };
        var entry = new MatchReplayLibrary.Entry { Match = recording, Title = "Вечерняя дуэль" };
        File.WriteAllBytes(Path.Combine(directory, "library.json"), ReplayMetadata.EncodeLibrary(new { Format = 1, Last = recording.Id, Entries = new[] {entry} }));
        Call("ShowReplayLibrary");
        nav.UseKeyboardMouse();
        yield return Capture("replays");
        var watch = root.Q<Button>("replay-watch");
        CheckActionSlots(watch, false);
        foreach (var caption in new[] { "Сохранить", "Переименовать", "Удалить" })
            CheckActionSlots(root.Query<Button>().ToList().Single(button => button.Q<Label>("menu-action-caption")?.text == caption), false);
        nav.UseGamepad();
        yield return Capture("replays-pad");
        CheckActionSlots(watch, true);
        nav.UseKeyboardMouse();
        yield return CheckSidebar(Get<VisualElement>("replayScreen"));
        Assert.That(root.Q<Button>("replay-" + recording.Id.ToString("N")).layout.height, Is.EqualTo(28).Within(1));
        Call("EditReplay", entry, false, false);
        yield return Capture("rename");
        nav.Back();
        Call("EditReplay", entry, true, false);
        yield return Capture("delete");
    }
}
