using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        internal const string NereidaLobbyName=NereidaMap.DisplayName+" (4)";
        private const string CrossingsLobbyName="Переправа (2)",FoundryLobbyName="Огненный разлом (6)",AiTestLobbyName="Полигон (8)",BasaltLobbyName=BasaltCrownMap.DisplayName,MossLobbyName=MossHighlandMap.DisplayName,MeridianLobbyName=WhiteMeridianMap.DisplayName,GroveLobbyName=CrimsonGroveMap.DisplayName;
        private const string CrossingsLobbyDescription="После первого пиратского налёта паромщик с сыном условились о сигнале. Два коротких гудка означали «выходи встречать», один долгий — «уводи людей от воды». Через неделю пираты взяли паром и велели хозяину созвать посёлок к причалу. Он потянул за шнур. На берегу сын обернулся лишь однажды — после громкого выстрела одинокий гудок всё ещё надрывно тянулся над рекой.";
        private const string FoundryLobbyDescription="В ту ночь пол литейного цеха треснул от печи до самых ворот. Мастер вывел смену, пересчитал людей под дождём из пепла и только тогда заметил, что всё ещё держит в руке мелок. Теперь у разлома снова льют металл. На первом ковше рабочие выбили фамилии семей, которые отстроили завод. Покупателю из столицы колонии пришлось трижды повышать цену, прежде чем он понял, что ковш ему не продадут. В следующий раз он прислал охрану.";
        private NativeLobbyConfiguration lobbySetup = new NativeLobbyConfiguration(), matchSetup;
        private bool preparingPresentation;
        private VisualElement menuScreen, lobbyScreen, lobbyColumns, rosterPanel, mapPanel, mapInfo, loadingScreen;
        private Label lobbyStatus, humanReady, aiReady;
        private ScrollView rosterScroll;
        private Button addBotButton, joinButton;
        private string lobbyActionError;
        private bool lobbyPadArmed, lobbyRosterEdited,lobbyEntryBound;
        private int lobbyDefaultDeviceId;
        private Button launchButton, hudLobbyButton, modalLobbyButton;
        private Texture2D lobbyTerrain;
        private PlayableProfile lobbyPreviewProfile;
        private int? thermalPreviewSeed;
        private VisualElement lobbyPreviewFrame;
        private PlayableMapSurface lobbyPreview;
        private bool inLobby, returningToLobby, preparing, nativeMainMenuEnabled;
        private NativeMainMenu nativeMainMenu;
        private string lobbyEvidence;
        private Keyboard lobbyKeyboard;private Mouse lobbyMouse;
        private bool devicesReady => lobbyKeyboard?.added==true && lobbyMouse?.added==true;
        private static readonly Color Graphite = new Color(.035f,.05f,.055f);
        private static readonly Color LobbyLine = new Color(.325f,.388f,.416f);
        private static readonly Color LobbyCyan = new Color(.44f,.85f,.91f);
        private static readonly Color Amber = new Color(.95f,.72f,.34f);

        private VisualElement LobbyPanel()
        {
            var panel = new VisualElement();
            panel.style.paddingLeft = 20; panel.style.paddingRight = 20;
            panel.style.paddingTop = 18; panel.style.paddingBottom = 18;
            // Native painter reproduces the original shell's fine clipped corners.
            panel.generateVisualContent += ctx => {
                float w=panel.layout.width,h=panel.layout.height;
                var p=ctx.painter2D; p.fillColor=new Color(.025f,.05f,.065f,.88f); p.strokeColor=LobbyLine; p.lineWidth=1;
                p.BeginPath();p.MoveTo(new Vector2(10,0));p.LineTo(new Vector2(w,0));p.LineTo(new Vector2(w,h-10));
                p.LineTo(new Vector2(w-10,h));p.LineTo(new Vector2(0,h));p.LineTo(new Vector2(0,10));p.ClosePath();p.Fill();p.Stroke();
            };
            return panel;
        }
        private VisualElement MenuPage()
        {
            var page=new VisualElement(); page.style.position=Position.Absolute;
            page.style.left=0;page.style.right=0;page.style.top=0;page.style.bottom=0;
            page.style.backgroundColor=new Color(.035f,.05f,.055f);
            page.style.paddingLeft=28;page.style.paddingRight=28;page.style.paddingTop=24;page.style.paddingBottom=24;
            root.Add(page); return page;
        }
        private VisualElement LobbyPage(string name, bool artwork = true)
        {
            var page=MenuPage();
            page.name=name;
            if (artwork) CommandPostBackdrop.Apply(page);
            page.style.paddingLeft=page.style.paddingRight=38;
            page.AddToClassList("lobby-spatial-navigation");
            return page;
        }

        private Label LobbyText(string text, int size=14, Color? color=null)
        {
            var label=new Label(text);label.style.whiteSpace=WhiteSpace.Normal;label.style.fontSize=size;
            label.style.color=color??Ink;label.style.marginBottom=8;return label;
        }
        private Button LobbyAction(string text, Action action)
        {
            var button=new Button(action);var caption=new Label(text){pickingMode=PickingMode.Ignore};caption.style.whiteSpace=WhiteSpace.NoWrap;caption.style.marginLeft=caption.style.marginRight=0;button.Add(caption);StyleAction(button);button.style.width=210;button.style.minWidth=0;button.style.flexShrink=0;button.style.whiteSpace=WhiteSpace.NoWrap;
            button.style.height=42;button.style.backgroundColor=new Color(.067f,.106f,.125f);
            button.style.borderLeftColor=LobbyLine;button.style.borderRightColor=LobbyLine;
            button.style.borderTopColor=LobbyLine;button.style.borderBottomColor=LobbyLine;
            return button;
        }
        private Button LobbyLaunchAction(Action action, string name)
        {
            var button=LobbyAction("Начать матч",action);button.name=name;button.style.width=330;
            button.style.height=50;button.style.backgroundColor=new Color(.04f,.35f,.42f);button.style.color=Color.white;button.style.fontSize=19;button.style.unityFontStyleAndWeight=FontStyle.Bold;
            button.style.borderLeftWidth=button.style.borderRightWidth=button.style.borderTopWidth=button.style.borderBottomWidth=2;button.style.borderLeftColor=button.style.borderRightColor=button.style.borderTopColor=button.style.borderBottomColor=LobbyCyan;
            new NativeControllerGlyph("Start",()=>MenuPad,false).AttachToButton(button);
            return button;
        }
        private static VisualElement AddLobbyFooter(VisualElement page, Label hint, Button launch)
        {
            var footer = new VisualElement { style = { alignItems = Align.FlexEnd, flexShrink = 0 } };
            var target = new VisualElement { name = "match-launch-target" };
            target.style.width = launch.style.width;
            target.style.maxWidth = Length.Percent(100);
            launch.style.width = Length.Percent(100);
            launch.style.marginLeft = launch.style.marginRight = 0;
            hint.AddToClassList("match-launch-hint");
            hint.enableRichText = false;
            hint.pickingMode = PickingMode.Ignore;
            hint.style.color = Ink;
            hint.style.marginBottom = 0;
            hint.style.display = DisplayStyle.None;
            target.Add(launch);
            target.Add(hint);
            target.RegisterCallback<PointerEnterEvent>(evt => {
                if (evt.target != target) return;
                target.AddToClassList("match-launch-hovered");
                if (!string.IsNullOrEmpty(hint.text)) hint.style.display = DisplayStyle.Flex;
            });
            target.RegisterCallback<PointerLeaveEvent>(evt => {
                if (evt.target != target) return;
                target.RemoveFromClassList("match-launch-hovered");
                hint.style.display = DisplayStyle.None;
            });
            footer.Add(target);
            page.Add(footer);
            return target;
        }

        private static void SetLobbyLaunchState(Button launch, Label hint, string blocker, string notice = null)
        {
            bool enabled = blocker == null;
            if (launch.enabledSelf != enabled)
            {
                launch.SetEnabled(enabled);
                launch.pickingMode = enabled ? PickingMode.Position : PickingMode.Ignore;
                launch.style.backgroundColor = enabled ? new Color(.04f, .35f, .42f) : new Color(.07f, .10f, .12f);
                launch.style.color = enabled ? Color.white : new Color(.48f, .55f, .60f);
                var glyph = launch.Q<NativeControllerGlyph>();
                if (glyph != null) glyph.style.opacity = enabled ? 1 : .45f;
                var border = enabled ? LobbyCyan : new Color(.24f, .31f, .35f);
                launch.style.borderLeftColor = launch.style.borderRightColor =
                    launch.style.borderTopColor = launch.style.borderBottomColor = border;
            }
            var message = blocker ?? notice ?? "";
            if (blocker != null && !string.IsNullOrEmpty(notice) && notice != blocker)
                message += "\n" + notice;
            if (hint.text == message) return;
            hint.text = message;
            hint.style.display = message.Length > 0 && launch.parent.ClassListContains("match-launch-hovered") ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private const string LobbyDominationPreference = "spacewars.lobby.domination";
        private bool LobbyHasRelays => profile.AuthoredMap.Sites(profile).Any(site=>site.Kind==PlayableBuildingKind.RelayTower);

        private static VisualElement LobbyToolbar(VisualElement panel)
        {
            var toolbar=new VisualElement { style={flexDirection=FlexDirection.Row,flexShrink=0,marginTop=12,flexWrap=Wrap.Wrap} };
            toolbar.AddToClassList("match-roster-actions");
            panel.Add(toolbar);
            return toolbar;
        }

        private Button LobbyToolbarAction(VisualElement toolbar,string caption,string glyph,string name,Action action)
        {
            var button=LobbyAction(caption,action);
            button.name=name;
            button.style.marginRight=StyleKeyword.Null;
            new NativeControllerGlyph(glyph).AttachToButton(button);
            toolbar.Add(button);
            return button;
        }

        private void AddLobbyMatchMode(VisualElement toolbar,bool hasRelays,Func<bool> read,Action<bool> write)
        {

            var modeContainer=new VisualElement();
            var mode=LobbyAction("",null);
            mode.name="lobby-match-mode";
            mode.style.width=190;
            mode.style.flexDirection=FlexDirection.Row;
            mode.style.justifyContent=Justify.SpaceBetween;
            mode.style.paddingLeft=18;
            mode.style.paddingRight=16;
            mode.style.opacity=hasRelays?1:.65f;
            var caption=mode.Q<Label>();

            var switchIcon=new VisualElement { name="lobby-mode-switch", pickingMode=PickingMode.Ignore };
            switchIcon.AddToClassList("lobby-mode-switch");
            var thumb=new VisualElement { pickingMode=PickingMode.Ignore };
            thumb.AddToClassList("lobby-mode-switch__thumb");
            switchIcon.Add(thumb);
            mode.Add(switchIcon);

            void RefreshMode()
            {
                bool domination=hasRelays&&read();
                caption.text=domination?"Доминирование":"Уничтожение";
                switchIcon.EnableInClassList("lobby-mode-switch--active",domination);
            }
            RefreshMode();
            if (write != null)
                mode.clicked += () => {
                    if (!hasRelays) return;
                    write(!read());
                    RefreshMode();
                };
            mode.SetEnabled(write!=null);
            modeContainer.Add(mode);
            toolbar.Add(modeContainer);

            string explanation=hasRelays
                ?"Доминирование · Вышки дают очки. Победить можно по доминированию.\nУничтожение · Вышки приносят кредиты."
                :"На этой карте нет вышек связи.";
            var hint=LobbyText(explanation,14,Ink);
            hint.name="lobby-match-mode-hint";
            hint.pickingMode=PickingMode.Ignore;
            hint.style.position=Position.Absolute;
            hint.style.bottom=42;
            hint.style.left=0;
            hint.style.width=330;
            hint.style.paddingLeft=hint.style.paddingRight=10;
            hint.style.paddingTop=hint.style.paddingBottom=8;
            hint.style.backgroundColor=new Color(.06f,.12f,.16f);
            hint.style.display=DisplayStyle.None;
            modeContainer.Add(hint);
            bool hovered=false,focused=false;
            void RefreshHint()=>hint.style.display=hovered||focused?DisplayStyle.Flex:DisplayStyle.None;
            mode.RegisterCallback<PointerEnterEvent>(_=>{hovered=true;RefreshHint();});
            mode.RegisterCallback<PointerLeaveEvent>(_=>{hovered=false;RefreshHint();});
            mode.RegisterCallback<FocusInEvent>(_=>{focused=MenuPadHints;RefreshHint();});
            mode.RegisterCallback<FocusOutEvent>(_=>{focused=false;RefreshHint();});
        }

        private void CreateLobby()
        {
            lobbySetup.Domination=PlayerPrefs.GetInt(LobbyDominationPreference,1)!=0;
            hudLobbyButton.style.display=DisplayStyle.None;modalLobbyButton.style.display=DisplayStyle.None;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            (root.panel?.visualTree??root).RegisterCallback<KeyDownEvent>(evt=>{
                if(evt.keyCode!=KeyCode.F12||lobbyEvidence==null)return;
                Directory.CreateDirectory(lobbyEvidence);
                ScreenCapture.CaptureScreenshot(Path.Combine(lobbyEvidence,"manual-"+Time.frameCount+".png"));
                evt.StopImmediatePropagation();
            },TrickleDown.TrickleDown);
#endif
            menuScreen = MenuPage();
            menuScreen.style.justifyContent = Justify.Center;
            menuScreen.style.alignItems = Align.Center;
            var main=LobbyPanel();main.style.width=440;main.style.maxWidth=Length.Percent(100);menuScreen.Add(main);
            main.Add(LobbyText("SPACEWARS",32,LobbyCyan));main.Add(LobbyText("ЛОКАЛЬНАЯ ИГРА",12,Muted));
            main.Add(LobbyText("Выберите карту, подготовьте состав и начните бой."));
            main.Add(LobbyAction("Локальная игра",ShowLobby));
            var loadMatch=LobbyAction("Загрузка",ShowLoadMatchSlots);loadMatch.name="main-load-match";main.Add(loadMatch);
            main.Add(LobbyAction("Выйти из приложения",()=>Application.Quit()));
            lobbyScreen=LobbyPage("premium-lobby");
            var header=new VisualElement();header.style.flexDirection=FlexDirection.Row;header.style.alignItems=Align.Center;
            var back=MatchBack("Главное меню","lobby-back",ShowMainMenu);header.Add(back);var title=LobbyText("Подготовка матча",28);title.style.marginLeft=16;header.Add(title);lobbyScreen.Add(header);
            lobbyColumns=new VisualElement();lobbyColumns.style.flexGrow=1;lobbyColumns.style.flexDirection=FlexDirection.Row;
            lobbyColumns.style.marginTop=18;lobbyColumns.style.marginBottom=18;lobbyScreen.Add(lobbyColumns);
            rosterPanel=LobbyPanel();rosterPanel.style.flexGrow=3;rosterPanel.style.flexBasis=0;rosterPanel.style.marginRight=18;lobbyColumns.Add(rosterPanel);
            mapPanel=MatchSidebar();SizeMatchSidebar(mapPanel,false,lobbyLayout:true);lobbyColumns.Add(mapPanel);
            mapInfo=new VisualElement();mapInfo.style.flexShrink=0;mapPanel.Add(mapInfo);
            var mapControls=new VisualElement { name="lobby-map-controls" };mapInfo.Add(mapControls);
            var maps=LobbyMapField("lobby-map-choice",new List<string>{CrossingsLobbyName,NullDockMap.DisplayName,BasaltLobbyName,MossLobbyName,MeridianLobbyName,NereidaLobbyName,ThermalRiftMap.DisplayName,FoundryLobbyName,AntennaCityMap.DisplayName,DeafMirrorMap.DisplayName,GroveLobbyName,AiTestLobbyName});mapControls.Add(maps);
            maps.RegisterValueChangedCallback(evt=>{ var chosen=LanMaps.FirstOrDefault(map=>map.Name==evt.newValue); if(chosen!=null||evt.newValue==AiTestLobbyName) RememberMatchMap(chosen?.Key??"ai-test"); SelectLobbyMap(evt.newValue==FoundryLobbyName,evt.newValue==AiTestLobbyName,evt.newValue==BasaltLobbyName,evt.newValue==MossLobbyName,evt.newValue==MeridianLobbyName,evt.newValue==GroveLobbyName,evt.newValue==NullDockMap.DisplayName,evt.newValue==AntennaCityMap.DisplayName,evt.newValue==DeafMirrorMap.DisplayName,evt.newValue==NereidaLobbyName,evt.newValue==ThermalRiftMap.DisplayName);});
            lobbyPreviewProfile=profile;
            lobbyTerrain=PlayableTacticalMapTerrain.LoadPackagedTexture(lobbyPreviewProfile);
            lobbyPreview=new PlayableMapSurface(profile,lobbyTerrain){name="lobby-map-preview",OwnerPaint=LobbyPaint};
            lobbyPreviewFrame=LobbyPreviewFrame(lobbyPreview);
            mapPanel.Add(lobbyPreviewFrame);
            // Public authored landmarks over the static terrain image.
            lobbySetup.InitializeParticipants();RefreshLobbyPreview();
            var description=LobbyText(CrossingsLobbyDescription,14,Muted);description.name="lobby-map-description";description.style.flexShrink=0;mapPanel.Add(description);

            lobbyStatus=LobbyText("",14,Amber);lobbyStatus.name="lobby-validation";lobbyStatus.style.flexGrow=1;lobbyStatus.style.flexShrink=1;
            launchButton=LobbyLaunchAction(LaunchLobbyMatch,"lobby-launch");
            AddLobbyFooter(lobbyScreen,lobbyStatus,launchButton);
            loadingScreen=OrbitalTheme.Loading(root,"Подготовка матча…");
            loadingScreen.style.display=DisplayStyle.None;
            lobbyScreen.RegisterCallback<GeometryChangedEvent>(_=>ResizeLobby());

            BindLobbyDevices();RebuildRoster();ShowMainMenu();
        }
        private PlayableProfile ComposeLobbyProfile(PlayableProfile balance)=>ComposeLobbyProfile(balance,lobbySetup);
        internal static PlayableProfile ComposeLobbyProfile(PlayableProfile balance,NativeLobbyConfiguration lobbySetup)
            => PlayableProfile.Create(balance.CopyData(), CreateLobbyTerrain(lobbySetup), balance.DisplayName);

        private static PlayableProfile WithRiftYards(PlayableProfile original,ThermalRearYards yards)
        {
            if(original.AuthoredMap is not ThermalRiftMap rift || rift.RearYards==yards)return original;
            return PlayableProfile.Create(original.CopyData(),rift.WithRearYards(yards),original.DisplayName);
        }

        private static ThermalRearYards RiftLobbyYards(NativeLobbyConfiguration setup,int seed)=>
            setup.Participants==null ? ThermalRearYards.Both :
                ThermalRiftMap.RearYardsForTeams(setup.Participants.Select(p=>p.Team),seed);

        internal static IPlayableTerrain CreateLobbyTerrain(NativeLobbyConfiguration lobbySetup,string savedRevision=null)
        {
            bool Previous(int revision) => savedRevision == revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
            T Load<T>(string name) => JsonUtility.FromJson<T>(Resources.Load<TextAsset>(name).text);
            if(lobbySetup.ThermalRift)return new ThermalRiftMap(Previous(ThermalRiftMap.PreviousHeadquartersRevision));
            if(lobbySetup.Nereida)return new NereidaMap(NereidaPreview.LoadProfile());
            if(lobbySetup.DeafMirror)return new DeafMirrorMap(Previous(DeafMirrorMap.PreviousHeadquartersRevision));
            if(lobbySetup.AntennaCity)
            {
                var data=Load<AntennaCityProfileData>("AntennaCityProfile");
                if(Previous(AntennaCityMap.PreviousHeadquartersRevision))data.revision=AntennaCityMap.PreviousHeadquartersRevision;
                return new AntennaCityMap(data);
            }
            if(lobbySetup.NullDock)return new NullDockMap(Load<NullDockProfileData>("NullDockProfile"));
            if(lobbySetup.CrimsonGrove)return new CrimsonGroveMap(Load<CrimsonGroveProfileData>("CrimsonGroveProfile"));
            if(lobbySetup.WhiteMeridian)return new WhiteMeridianMap(Load<WhiteMeridianProfileData>("WhiteMeridianProfile"));
            if(lobbySetup.MossHighland)return new MossHighlandMap(Load<MossHighlandProfileData>("MossHighlandProfile"));
            if(lobbySetup.BasaltCrown)return new BasaltCrownMap();
            if(lobbySetup.AiTestMap)return new AiTestMap(Previous(AiTestMap.PreviousHeadquartersRevision));
            if(lobbySetup.Foundry)
            {
                var data=Load<FoundryProfileData>("FoundryProfile");
                if(Previous(FoundryMap.PreviousHeadquartersRevision))data.revision=FoundryMap.PreviousHeadquartersRevision;
                return new FoundryMap(data);
            }
            return new ThreeCrossingsMap(Load<ThreeCrossingsProfileData>("ThreeCrossingsProfile"));
        }
        private void SelectLobbyMap(bool foundry,bool aiTest=false,bool basalt=false,bool moss=false,bool meridian=false,bool grove=false,bool dock=false,bool city=false,bool mirror=false,bool nereida=false,bool thermalRift=false)
        {
            bool defaults=!lobbyRosterEdited;
            bool leavingDefaultPolygon=defaults&&lobbySetup.AiTestMap&&!aiTest;
            lobbySetup.Foundry=foundry;lobbySetup.AiTestMap=aiTest;lobbySetup.BasaltCrown=basalt;lobbySetup.MossHighland=moss;lobbySetup.WhiteMeridian=meridian;lobbySetup.CrimsonGrove=grove;lobbySetup.NullDock=dock;lobbySetup.AntennaCity=city;lobbySetup.DeafMirror=mirror;lobbySetup.Nereida=nereida;lobbySetup.ThermalRift=thermalRift;
            EnsureBalanceStore();profile=ComposeLobbyProfile(balanceStore.Active);
            int seats=lobbySetup.LobbyCapacity(profile);
            bool trimmed=TrimLobbyParticipants(seats);
            if(defaults)ResetDefaultLobbyParticipants(trimmed&&!leavingDefaultPolygon);
            if(mirror&&!defaults){
                var counts=new int[2];
                foreach(var player in lobbySetup.Participants){
                    if(player.Team<1||player.Team>2||counts[player.Team-1]>=4)
                        player.Team=counts[0]<=counts[1]?1:2;
                    counts[player.Team-1]++;
                }
            }
            lobbyActionError=null;
            if(lobbyTerrain)Destroy(lobbyTerrain);
            lobbyPreviewProfile=profile;
            lobbyTerrain=PlayableTacticalMapTerrain.LoadPackagedTexture(lobbyPreviewProfile);
            lobbyPreview.Rebind(lobbyPreviewProfile,lobbyTerrain);
            mapPanel.Q<Label>("lobby-map-description").text=LobbyMapStory(lobbySetup);
            RebuildRoster();RefreshLobbyPreview();RefreshLobbyValidation();
        }
        private static string LobbyMapStory(NativeLobbyConfiguration setup) =>
                setup.ThermalRift?"На картах снабжения здесь числилась одна метеобудка. Дежурная по станции первой поняла, что их нашли. Пилот грузового рейса попросил посадку у второй турбины. С воздуха сквозь пар её не разглядеть.":
                setup.Nereida?"У пилотов, летающих на Нереиду, есть обычай. В свой первый рейс новичок везёт для зимовщиков что-нибудь свежее, хоть одно яблоко. Когда за посадочные вышки начались бои, снабжение колонии взяла на себя частная военная компания. Первый её пилот спустился на лёд в бронежилете. Из кармана у него торчала веточка винограда.":
                setup.DeafMirror?"Раз в год обсерватория отдавала колонистам час связи с Землёй. К антеннам приходили с новорождёнными на руках, чтобы родные когда-нибудь услышали их первый крик. В тот год час выкупила корпорация. Пока на западном берегу её связисты зачитывали приказы флоту, с восточного успели передать короткую запись. На далекой земле маленькая девочка впервые услышала голос отца, который сразу после ее рождения отправился на фронтир, чтобы прокормить семью.":
                setup.AntennaCity?"В Нова-Сити можно продать руду, купить буксир и набрать команду, ни разу не перейдя улицу. В сезон дождей это особенно удобно. Под навесом закусочной у биржи капитаны пьют кофе и слушают портовую частоту. За причалы бьются наёмники двух корпораций. С утра плату за разгрузку объявляли уже трижды, и каждый раз у диспетчера был другой голос.":
                setup.NullDock?"Первый пуск опытного магнитного двигателя в Нулевом доке назначили на шесть утра. Без пяти шесть стальная ложка в кружке у механика повернулась ручкой к переборке. Его двигатель стоял обесточенный. По ту сторону переборки, в соседнем ангаре, инженеры конкурирующей корпорации уже испытывали второй — собранный по украденным чертежам его изобретения.":
                setup.CrimsonGrove?"Геологи прозвали багряные заросли на склонах котловины певчим лесом. Стоило ударить молотком по одной хрустальной ветви, и соседние тихо отзывались ей до самого дна. В ночь обстрела старый шахтёр долго слушал этот перезвон у входа в штольню. Потом вернулся к своим и велел разбудить смену. Он узнал голос гряды прямо над ними.":
                setup.WhiteMeridian?"Имя корабля на борту давно съела соль. На открытой частоте всё ещё звучит голос женщины, успевшей перед крушением передать координаты и попросить о помощи. Спасатели прилетели много лет назад и никого не нашли. Теперь пилоты, пересекая эту часть сектора, настраиваются на её голос и по нему сверяют курс.":
                setup.MossHighland?"Старый землемер дважды провёл границу по нагорью. На карте для посёлка родник остался у пастухов, на карте для рудной компании оказался за её оградой. За вторую работу ему заплатили столько, что он смог улететь на Землю. Следующей весной пастухи подняли стада и увидели у воды чужой караул.":
                setup.BasaltCrown?"Первую зиму колонисты пережили в кольце чёрных скал. На площади до сих пор лежат плиты с именами семей, деливших тогда одну печь. В короткое затишье молодой наёмник нашёл на камне фамилию деда. Ещё полчаса назад площадь занимал отряд противника. Кто-то из них почему-то смахнул пепел именно с этой фамилии.":
                setup.AiTestMap?"Здесь испытывали автономные боевые соединения для войны, которая тогда казалась далёкой. Приказ о завершении испытаний так и не поступил.":
                setup.Foundry?FoundryLobbyDescription:CrossingsLobbyDescription;

        private bool TrimLobbyParticipants(int capacity)
        {
            var participants=lobbySetup.Participants;
            if(participants.Count<=capacity)return false;

            for(int index=participants.Count-1;index>=0&&participants.Count>capacity;index--)
                if(!participants[index].Human)participants.RemoveAt(index);

            if(participants.Count>capacity)
                participants.RemoveRange(capacity,participants.Count-capacity);
            return true;
        }
        private void ResetDefaultLobbyParticipants(bool keepTrimmedRoster)
        {
            var roster=lobbySetup.Participants;
            var previous=roster.FirstOrDefault(p=>p.Human);
            lobbyDefaultDeviceId=previous?.DeviceId??lobbyDefaultDeviceId;
            lobbySetup.Participants=null;
            lobbySetup.InitializeParticipants();
            var first=lobbySetup.Participants.FirstOrDefault(p=>p.Human);
            if(first!=null)first.DeviceId=lobbyDefaultDeviceId;
            if(keepTrimmedRoster)
            {
                var defaults=lobbySetup.Participants;
                for(int index=0;index<Math.Min(roster.Count,defaults.Count);index++)
                    roster[index].Team=defaults[index].Team;
                lobbySetup.Participants=roster;
            }
        }
        private IEnumerator PrepareMapPresentation()
        {
            world?.Dispose();world=new PlayableWorld(transform,profile,staged:true){OwnerPaint=MatchPaint};
            yield return world.Preparation;
            BindMatchLighting();
            tacticalTerrain?.Dispose();
            tacticalTerrain = new PlayableTacticalMapTerrain(profile, staged: true, overheadSource: world);
            yield return tacticalTerrain.Preparation;
            mapTerrain?.Dispose();
            mapTerrain = new PlayableMapTerrain(profile, staged: true, overheadTerrain: tacticalTerrain.CompactTerrain);
            yield return mapTerrain.Preparation;
            compactMap.Rebind(profile,mapTerrain.Texture);
            BindTacticalMap();
            cameraView.transform.position=new Vector3((float)profile.CameraOffsetX,(float)profile.CameraHeight,(float)profile.CameraOffsetZ);cameraView.transform.LookAt(Vector3.zero);
            if (!(profile.AuthoredMap is ILayeredPlayableTerrain))
            {
                var home=profile.Headquarters(LocalOwner);
                cameraView.transform.position+=new Vector3((float)home.X,(float)profile.AuthoredMap.SurfaceHeight(home),(float)home.Z);
            }
            RememberKeyboardCamera();
        }
        private bool IsOpponent(PlayableOwner owner)=>view.Participants.Count==0?owner!=view.Owner:(int)owner>=0&&(int)owner<view.Participants.Count&&view.Participants[(int)owner].Team!=view.Team;
        private static VisualElement LobbyPreviewFrame(PlayableMapSurface preview)
        {
            var frame=new VisualElement();
            frame.style.flexGrow=1;frame.style.flexBasis=0;frame.style.minHeight=130;frame.style.maxHeight=LobbyPreviewMaximum;
            frame.style.marginTop=frame.style.marginBottom=14;
            frame.style.alignItems=Align.Center;
            frame.style.justifyContent=Justify.Center;
            frame.RegisterCallback<GeometryChangedEvent>(evt=>{
                float side=Mathf.Min(evt.newRect.width,evt.newRect.height);
                preview.style.width=preview.style.height=side;
            });
            frame.Add(preview);
            return frame;
        }

        private void RefreshLobbyPreview()
        {
            if(lobbyPreviewProfile.AuthoredMap is ThermalRiftMap rift && lobbySetup.ThermalRift)
            {
                int seed=lobbySetup.HasExplicitSeed ? lobbySetup.ExplicitSeed : (thermalPreviewSeed??=lobbySetup.ResolveSeed());
                var yards=RiftLobbyYards(lobbySetup,seed);
                if(rift.RearYards!=yards)
                {
                    if(lobbyTerrain)Destroy(lobbyTerrain);
                    lobbyPreviewProfile=WithRiftYards(lobbyPreviewProfile,yards);
                    lobbyTerrain=PlayableTacticalMapTerrain.LoadPackagedTexture(lobbyPreviewProfile);
                    lobbyPreview.Rebind(lobbyPreviewProfile,lobbyTerrain);
                }
            }
            SetLobbyMapMarks(lobbyPreview,lobbyPreviewProfile);
        }
        private static void SetLobbyMapMarks(PlayableMapSurface preview, PlayableProfile previewProfile)
        {
            var sites=previewProfile.AuthoredMap is ThermalRiftMap rift ? rift.PavedSites(previewProfile) : previewProfile.AuthoredMap.Sites(previewProfile);
            preview.SetPublic(sites.Select(s=>new PlayableMapMark(s.Id,s.Position,s.Kind,
                MapMarkState.Ready,null)).ToArray(),previewProfile.ArenaHalfExtent);
        }
        private Color LobbyPaint(PlayableOwner? owner)
        {
            if(provingGround!=null)return !owner.HasValue?Color.white:owner==PlayableOwner.Player?new Color(.22f,.53f,.94f):new Color(.93f,.34f,.23f);
            if(campaignConfiguration!=null)return !owner.HasValue?Color.white:owner==PlayableOwner.Enemy?new Color(.93f,.34f,.23f):new Color(.22f,.53f,.94f);
            var setup=matchSetup??lobbySetup;int i=setup.ParticipantColor(owner.HasValue?(int)owner.Value:0);
            if(!owner.HasValue)return Color.white;
            ColorUtility.TryParseHtmlString(NativeLobbyConfiguration.ColorHex[i],out var color);return color;
        }
        private void RebuildRoster()
        {
            CloseLobbyColorPicker(false);CloseLobbyScreenPicker(false);
            lobbySetup.InitializeParticipants();NativeScreenLayout.Normalize(lobbySetup);humanReady=aiReady=null;
            rosterPanel.Clear();
            rosterScroll=OrbitalTheme.Scroll();rosterScroll.style.flexGrow=1;rosterScroll.style.minHeight=0;rosterPanel.Add(rosterScroll);
            foreach(var participant in lobbySetup.Participants)ParticipantRow(participant);
            if (lobbySetup.Spectator)
            {
                var status = LobbyText("РЕЖИМ ЗРИТЕЛЯ · В составе только боты", 13, LobbyCyan);
                status.name = "lobby-mode-reason";
                status.style.flexShrink = 0;
                rosterPanel.Add(status);
            }
            var toolbar=LobbyToolbar(rosterPanel);
            joinButton=LobbyToolbarAction(toolbar,"Присоединиться","Y","lobby-join",JoinLobbyWithKeyboardMouse);
            addBotButton=LobbyToolbarAction(toolbar,"Добавить бота","X","lobby-add-bot",()=>AddLobbyParticipant(false,null));
            AddLobbyMatchMode(toolbar,LobbyHasRelays,()=>lobbySetup.Domination,value=>lobbySetup.Domination=value);
            ResizeLobby();RefreshLobbyValidation();
        }
        private static VisualElement LobbyParticipantStrip(int color, string name)
        {
            var row = new VisualElement { name = name };
            row.AddToClassList("lobby-seat");
            row.AddToClassList("premium-participant");
            ColorUtility.TryParseHtmlString(NativeLobbyConfiguration.ColorHex[color], out var paint);
            row.style.borderLeftColor = paint;
            return row;
        }

        private void ParticipantRow(NativeLobbyParticipant participant)
        {
            int index=lobbySetup.Participants.IndexOf(participant);
            var row=LobbyParticipantStrip(participant.Color,"lobby-participant-"+index);
            rosterScroll.Add(row);
            var identity=LobbyIdentity(row);
            if(participant.Human)
            {
                var name=new TextField{value=participant.Name,maxLength=24,name=index==0?"lobby-human-name":"lobby-name-"+index};StyleLobbyField(name);name.style.height=38;name.style.minHeight=38;name.style.marginBottom=0;identity.Add(name);
                name.RegisterValueChangedCallback(evt=>{lobbyRosterEdited=true;participant.Name=evt.newValue;if(index==0)lobbySetup.HumanName=evt.newValue;RefreshLobbyValidation();});
            }
            else
            {
                var name=LobbyText("ИИ",18,Ink);name.name="lobby-ai-label-"+index;name.style.marginBottom=0;name.style.marginLeft=3;name.style.paddingLeft=6;name.style.height=38;name.style.unityTextAlign=TextAnchor.MiddleLeft;identity.Add(name);
            }
            var color=new LobbyColorField(participant.Color){name="lobby-color-"+index};StyleLobbyField(color);color.style.width=64;row.Add(color);color.Trigger.name="lobby-color-trigger-"+index;color.Open=()=>OpenLobbyColorPicker(color, i => lobbySetup.Participants.Any(p => p != participant && p.Color == i), lobbyScreen, ShowMainMenu);
            color.RegisterValueChangedCallback(evt=>{lobbyRosterEdited=true;participant.Color=evt.newValue;ColorUtility.TryParseHtmlString(NativeLobbyConfiguration.ColorHex[participant.Color],out var c);row.style.borderLeftColor=c;RefreshLobbyPreview();RefreshLobbyValidation();});
            var team=LobbyTeamField("lobby-team-"+index,participant.Team,lobbySetup.DeafMirror?2:8);row.Add(team);team.RegisterValueChangedCallback(evt=>{lobbyRosterEdited=true;participant.Team=team.index+1;RefreshLobbyPreview();RefreshLobbyValidation();});
            if(participant.Human)
            {
                var pads=Gamepad.all.ToArray();var choices=new List<string>{"Клавиатура + мышь"};choices.AddRange(pads.Select((pad,i)=>"Геймпад "+(i+1)+" · "+pad.displayName));
                int deviceIndex=participant.DeviceId==0?0:Array.FindIndex(pads,pad=>pad.deviceId==participant.DeviceId)+1;
                if(participant.DeviceId!=0&&deviceIndex==0){choices.Add("Ожидание контроллера");deviceIndex=choices.Count-1;}
                var device=LobbyDeviceField(choices,deviceIndex,"lobby-device-"+index);row.Add(device);
                device.RegisterValueChangedCallback(evt=>{int id=device.index==0?0:device.index<=pads.Length?pads[device.index-1].deviceId:participant.DeviceId;if(lobbySetup.Participants.Any(p=>p!=participant&&p.Human&&p.DeviceId==id)){device.SetValueWithoutNotify(evt.previousValue);lobbyActionError="Это устройство уже назначено другому участнику.";}else{lobbyRosterEdited=true;participant.DeviceId=id;lobbyActionError=null;}RefreshLobbyValidation();menuNavigation?.UpdateHints();});
            }
            else
            {
                var difficulty=LobbyDeviceField(NativeLobbyConfiguration.DifficultyNames.ToList(),(int)participant.Difficulty,index==1?"lobby-ai-difficulty":"lobby-ai-difficulty-"+index);row.Add(difficulty);
                difficulty.RegisterValueChangedCallback(evt=>{lobbyRosterEdited=true;participant.Difficulty=(AiDifficulty)difficulty.index;if(index==1)lobbySetup.Difficulty=participant.Difficulty;RefreshLobbyValidation();});
            }
            var bonuses=NativeLobbyConfiguration.HealthBonusOptions;
            var handicap=LobbyHandicapField("lobby-health-bonus-"+index,participant.HealthBonusPercent);
            row.Add(handicap);
            handicap.RegisterValueChangedCallback(evt=>{
                lobbyRosterEdited=true;
                participant.HealthBonusPercent=bonuses[handicap.index];
                RefreshLobbyValidation();
            });
            row.Add(LobbyScreenButton(participant,index));
            row.Add(LobbyRemoveAction("lobby-remove-"+index,()=>{lobbyRosterEdited=true;lobbySetup.Participants.Remove(participant);lobbyActionError=null;RebuildRoster();RefreshLobbyPreview();}));
        }

        private static VisualElement LobbyIdentity(VisualElement row)
        {
            var identity=new VisualElement();identity.style.flexGrow=2;identity.style.flexBasis=0;identity.style.minWidth=120;identity.style.height=38;row.Add(identity);
            return identity;
        }

        private DropdownField LobbyMapField(string name,List<string> maps)
        {
            var field=new DropdownField(maps,0){name=name,tooltip="Выбрать карту"};
            StyleLobbyField(field);
            return field;
        }

        private DropdownField LobbyDeviceField(List<string> choices,int index,string name)
        {
            var field=new DropdownField(choices,index){name=name};StyleLobbyField(field);
            field.style.flexGrow=3;field.style.flexBasis=0;field.style.minWidth=145;return field;
        }

        private DropdownField LobbyTeamField(string name,int team,int teams)
        {
            var field=new DropdownField(Enumerable.Range(1,teams).Select(n=>n.ToString()).ToList(),team-1){name=name};
            StyleLobbyField(field);field.style.width=80;
            return field;
        }

        private DropdownField LobbyHandicapField(string name,int value)
        {
            var bonuses=NativeLobbyConfiguration.HealthBonusOptions;
            var handicap=new DropdownField(bonuses.Select(value=>"HP +"+value+"%").ToList(),
                Array.IndexOf(bonuses,value)){name=name,tooltip="Гандикап здоровья юнитов и зданий"};
            handicap.formatSelectedValueCallback=choice=>string.IsNullOrEmpty(choice)?"+0%":choice.Substring("HP ".Length);
            handicap.AddToClassList(NativeMenuNavigation.CompactDropdownClass);
            StyleLobbyField(handicap);
            handicap.style.width=82;
            handicap.style.flexShrink=0;
            return handicap;
        }

        private static Button LobbyRemoveAction(string name, Action action)
        {
            var remove=new Button(action){text="×",name=name,tooltip="Удалить участника"};
            remove.style.width=38;remove.style.minWidth=38;remove.style.height=38;remove.style.alignSelf=Align.Center;
            remove.style.marginTop=remove.style.marginBottom=0;
            remove.style.paddingLeft=remove.style.paddingRight=remove.style.paddingTop=remove.style.paddingBottom=0;
            remove.style.backgroundColor=Color.clear;
            remove.style.borderLeftWidth=remove.style.borderRightWidth=remove.style.borderTopWidth=remove.style.borderBottomWidth=0;remove.style.color=Ink;remove.style.fontSize=26;remove.style.unityTextAlign=TextAnchor.MiddleCenter;return remove;
        }
        private void AddLobbyParticipant(bool human,Gamepad pad)
        {
            lobbyActionError=lobbySetup.AddParticipant(human,pad?.deviceId??0,lobbySetup.LobbyCapacity(profile));
            if(lobbyActionError==null){lobbyRosterEdited=true;RebuildRoster();RefreshLobbyPreview();var row=rosterScroll.Q<VisualElement>("lobby-participant-"+(lobbySetup.Participants.Count-1));row?.Q<TextField>()?.Focus();rosterScroll.ScrollTo(row);}
            RefreshLobbyValidation();
        }
        private void JoinLobbyWithKeyboardMouse()
        {
            if(lobbySetup.Participants.Any(participant=>participant.Human&&participant.DeviceId==0))
            {
                lobbyActionError=null;RefreshLobbyValidation();return;
            }
            AddLobbyParticipant(true,null);
        }
        private void PollLobbyControllers()
        {
            bool room=lanRoster!=null && menuNavigation?.Scope==lanScreen;
            if(!inLobby||!localInputFocused||(!room&&menuNavigation?.Scope!=lobbyScreen)||menuNavigation.EditingText)return;
            if(!lobbyPadArmed){lobbyPadArmed=Gamepad.all.All(p=>!p.buttonWest.isPressed&&!p.buttonNorth.isPressed);return;}
            foreach(var pad in Gamepad.all)
            {
                if(pad.buttonNorth.wasPressedThisFrame){if(room)JoinLanRoomWithPad(pad);else AddLobbyParticipant(true,pad); }
                else if(pad==MenuPad&&pad.buttonWest.wasPressedThisFrame){if(room){if(lanAddBot.enabledInHierarchy)lanHost.AddBot();}else AddLobbyParticipant(false,null);}
            }
            menuNavigation?.UpdateHints();
        }
        private bool StartLobbyMatchFromGamepad(Gamepad pad)
        {
            if(lobbyColorOverlay!=null||lobbyScreenOverlay!=null)return true;
            if(lanRoster!=null && menuNavigation?.Scope==lanScreen)
            {
                if(!menuNavigation.EditingText && lanStart.enabledInHierarchy)BeginLanHostMatch();
                return true;
            }
            if(menuNavigation?.Scope!=lobbyScreen)return false;
            if(menuNavigation.EditingText)return true;
            LaunchLobbyMatch();
            return true;
        }
        private void StyleLobbyField(VisualElement field)
        {
            field.style.marginBottom=8;field.style.minHeight=42;field.style.color=Ink;
            var label=field.Q<Label>(className:"unity-base-field__label");if(label!=null){label.style.minWidth=65;label.style.flexShrink=0;label.style.color=Muted;}
            var inputElement=field.Q(className:"unity-base-field__input");
            if(inputElement!=null){inputElement.style.backgroundColor=new Color(.067f,.106f,.125f);inputElement.style.color=Ink;inputElement.style.minHeight=36;}
        }
        // Menu packing dimensions keep a square preview and footer apart; they do not tune gameplay, camera or combat readability.
        private void ResizeLobby()
        {
            if(lobbyScreen==null||rosterPanel==null)return;
            float width=lobbyScreen.resolvedStyle.width,height=lobbyScreen.resolvedStyle.height;
            bool narrow=FitMatchSidebar(mapPanel,width);bool compact=height>0&&height<740;
            lobbyScreen.style.paddingTop=16;
            lobbyColumns.style.marginTop=lobbyColumns.style.marginBottom=narrow?8:5;
            if(narrow&&compact){mapPanel.style.paddingTop=mapPanel.style.paddingBottom=8;}
            lobbyColumns.style.flexDirection=narrow?FlexDirection.Column:FlexDirection.Row;
            rosterPanel.style.marginRight=narrow?0:18;rosterPanel.style.marginBottom=narrow?12:0;
            mapPanel.style.flexDirection=narrow?FlexDirection.Row:FlexDirection.Column;
            SizeMatchSidebar(mapPanel,narrow,lobbyLayout:true);
            bool polygon=lobbySetup.AiTestMap;
            bool showCompactStory=narrow&&!polygon;
            int previewSize=compact?(showCompactStory?136:100):150;
            int cardHeight=compact?(showCompactStory?188:116):(showCompactStory?212:174);
            lobbyScreen.style.paddingBottom=16;
            if(showCompactStory&&compact)
            {
                lobbyScreen.style.paddingTop=8;
                lobbyColumns.style.marginTop=0;
                lobbyColumns.style.marginBottom=0;
            }
            mapPanel.style.paddingLeft=mapPanel.style.paddingRight=showCompactStory?12:20;
            mapPanel.style.height=narrow?new StyleLength(cardHeight):new StyleLength(StyleKeyword.Auto);
            mapPanel.style.paddingTop=mapPanel.style.paddingBottom=narrow?(compact?(showCompactStory?5:8):12):(polygon?12:6);

            lobbyPreviewFrame.style.width=lobbyPreviewFrame.style.height=narrow?new StyleLength(previewSize):new StyleLength(StyleKeyword.Auto);
            lobbyPreviewFrame.style.flexBasis=narrow?new StyleLength(StyleKeyword.Auto):new StyleLength(0f);
            lobbyPreviewFrame.style.minHeight=narrow?previewSize:(polygon?130:170);
            lobbyPreviewFrame.style.maxHeight=narrow?previewSize:LobbyPreviewMaximum;
            lobbyPreviewFrame.style.flexGrow=narrow?0:1;
            lobbyPreviewFrame.style.flexShrink=narrow?0:1;
            lobbyPreviewFrame.style.alignSelf=showCompactStory?Align.Center:Align.Stretch;
            lobbyPreviewFrame.style.marginTop=lobbyPreviewFrame.style.marginBottom=narrow?0:(polygon?14:6);

            mapInfo.style.flexGrow=narrow?1:0;
            mapInfo.style.flexBasis=narrow?new StyleLength(0f):new StyleLength(StyleKeyword.Auto);
            mapInfo.style.marginRight=narrow?12:0;
            var controls=mapInfo.Q("lobby-map-controls");
            controls.style.flexShrink=0;
            controls.style.flexDirection=showCompactStory?FlexDirection.Row:FlexDirection.Column;
            controls.style.alignItems=showCompactStory?Align.Center:Align.Stretch;
            var selector=controls.Q<DropdownField>("lobby-map-choice");
            selector.style.flexGrow=showCompactStory?1:0;
            selector.style.marginRight=0;
            selector.style.marginBottom=4;

            var story=mapPanel.Q<Label>("lobby-map-description");
            var storyParent=showCompactStory?mapInfo:mapPanel;
            if(story.parent!=storyParent)storyParent.Add(story);
            story.style.display=narrow&&polygon?DisplayStyle.None:DisplayStyle.Flex;
            story.style.marginBottom=showCompactStory?0:4;
            story.style.fontSize=showCompactStory&&compact?13:14;
            lobbyColumns.style.minHeight=0;rosterPanel.style.minHeight=120;rosterPanel.style.flexShrink=1;
            SizeLobbyRows(rosterPanel, width);
        }

        private static void SizeLobbyRows(VisualElement roster, float width)
        {
            bool wrap = width < 780;
            foreach (var row in roster.Query<VisualElement>(className: "premium-participant").ToList())
            {
                row.style.flexWrap = wrap ? Wrap.Wrap : Wrap.NoWrap;
                row.style.height = wrap ? new StyleLength(StyleKeyword.Auto) : new StyleLength(46);
                foreach (var field in row.Query<VisualElement>(className: "unity-base-field").ToList())
                {
                    field.style.marginTop = field.style.marginBottom = 0;
                    field.style.height = field.style.minHeight = 38;
                }
            }
        }
        private void RefreshLobbyValidation()
        {
            if(lobbyStatus==null)return;
            var error=lobbySetup.ValidateLobby(profile,lobbyKeyboard?.added==true,lobbyMouse?.added==true);
            if(error==null&&lobbySetup.Participants.Any(p=>p.Human&&p.DeviceId>0&&!Gamepad.all.Any(pad=>pad.deviceId==p.DeviceId)))error="Ожидание назначенного контроллера.";
            SetLobbyLaunchState(launchButton, lobbyStatus,
                preparing ? "Матч готовится к запуску." : error, lobbyActionError);
            if(humanReady!=null){humanReady.text=devicesReady?"Мышь и клавиатура  ·  Готов":"Мышь и клавиатура  ·  Ожидание устройства";humanReady.style.color=devicesReady?Muted:Amber;}
        }
        private void BindLobbyDevices()
        {
            lobbyKeyboard=Keyboard.current;lobbyMouse=Mouse.current;
            input.AssignedKeyboard=lobbyKeyboard;input.AssignedMouse=lobbyMouse;
        }
        private IEnumerator StartEvidenceMatch()
        {
            float deadline=Time.realtimeSinceStartup+(Array.IndexOf(Environment.GetCommandLineArgs(),"-hawkCombatEvidence")>=0?90:30);
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(SplitScreenPerformanceRequested||ObserverPerformanceRequested){
                deadline=Time.realtimeSinceStartup+120;
                Screen.SetResolution(ObserverPerformanceRequested?3456:SplitScaleRequested?SplitScaleArgument("-screen-width",1920):3456,ObserverPerformanceRequested?2234:SplitScaleRequested?SplitScaleArgument("-screen-height",1080):2234,SplitScaleRequested&&!SplitScaleNativeBaselineRequested?FullScreenMode.Windowed:FullScreenMode.FullScreenWindow);
                for(int frame=0;frame<10;frame++)yield return null;
            }
#endif
            if(nativeMainMenuEnabled)
            {
                while(nativeMainMenu?.ScreenRoot==null&&Time.realtimeSinceStartup<deadline)yield return null;
                if(nativeMainMenu?.ScreenRoot==null){Record("evidence entry FAIL main menu timeout");Quit();yield break;}
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(evidence,"entry-main.png"));
                nativeMainMenu.ScreenRoot.Q<Button>("main-play").Focus();menuNavigation.Activate();
            }
            else ShowLobby();
            while(lobbyScreen.style.display.value!=DisplayStyle.Flex&&Time.realtimeSinceStartup<deadline)yield return null;
            if(lobbyScreen.style.display.value!=DisplayStyle.Flex){Record("evidence entry FAIL lobby timeout");Quit();yield break;}
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(evidence,"entry-lobby.png"));
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(ObserverPerformanceRequested){
                lobbyScreen.Q<DropdownField>("lobby-map-choice").value=GroveLobbyName;
                for(int i=0;i<lobbySetup.Participants.Count;i++){var p=lobbySetup.Participants[i];p.Human=false;p.Team=i+1;p.ScreenSlot=i<4?i:-1;p.Name="ИИ "+(i+1);p.Difficulty=Spacewars.Simulation.Ai.AiDifficulty.Fighter;}
                RebuildRoster();RefreshLobbyValidation();
            }
            else if(SplitScreenPerformanceRequested){
                while(lobbySetup.Participants.Count<4)lobbySetup.AddParticipant(false,0,4);
                for(int i=0;i<4;i++){var p=lobbySetup.Participants[i];p.Human=true;p.Team=i/2+1;p.DeviceId=i==0?0:UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>().deviceId;p.Name="Benchmark human "+(i+1);if(SplitScaleRequested&&i==3&&Array.IndexOf(Environment.GetCommandLineArgs(),"-splitScaleAi")>=0){p.Human=false;p.DeviceId=-1;p.Difficulty=Spacewars.Simulation.Ai.AiDifficulty.Fighter;p.Name="Benchmark AI";}}
                RebuildRoster();RefreshLobbyValidation();
            }
            else if(Array.IndexOf(Environment.GetCommandLineArgs(),"-hawkCombatEvidence")>=0){
                // Explicit automation seat: never reported as physical-device acceptance.
                var pad=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>();lobbySetup.Participants[1].Human=true;lobbySetup.Participants[1].DeviceId=pad.deviceId;lobbySetup.Participants[1].Name="Игрок 2";RebuildRoster();RefreshLobbyValidation();
            }
            else if(routePerformanceEvidence&&Array.IndexOf(Environment.GetCommandLineArgs(),"-eightPlayerPerformanceEvidence")>=0){
                lobbyScreen.Q<DropdownField>("lobby-map-choice").value=AiTestLobbyName;
                for(int i=0;i<lobbySetup.Participants.Count;i++){var p=lobbySetup.Participants[i];p.Human=false;p.Team=i+1;p.Name="ИИ "+(i+1);p.Difficulty=Spacewars.Simulation.Ai.AiDifficulty.Fighter;}
                RebuildRoster();RefreshLobbyValidation();
            }
            else if(routePerformanceEvidence&&Array.IndexOf(Environment.GetCommandLineArgs(),"-sixPlayerPerformanceEvidence")>=0){
                lobbyScreen.Q<DropdownField>("lobby-map-choice").value=FoundryLobbyName;
                for(int i=0;i<lobbySetup.Participants.Count;i++){var p=lobbySetup.Participants[i];p.Human=false;p.Name="ИИ "+(i+1);p.Difficulty=Spacewars.Simulation.Ai.AiDifficulty.Fighter;}
                RebuildRoster();RefreshLobbyValidation();
            }
            else if(routePerformanceEvidence&&Array.IndexOf(Environment.GetCommandLineArgs(),"-fourPlayerPerformanceEvidence")>=0){
                lobbyScreen.Q<DropdownField>("lobby-map-choice").value=MossLobbyName;
                for(int i=0;i<lobbySetup.Participants.Count;i++){var p=lobbySetup.Participants[i];p.Human=false;p.Team=i+1;p.Name="ИИ "+(i+1);p.Difficulty=Spacewars.Simulation.Ai.AiDifficulty.Fighter;}
                RebuildRoster();RefreshLobbyValidation();
            }
            if(SplitScreenPerformanceRequested)LaunchTechnicalLobbyMatch();
            else
#endif
            {
                launchButton.Focus();menuNavigation.Activate();
            }
            while((inLobby||preparing)&&Time.realtimeSinceStartup<deadline)yield return null;
            if(inLobby||preparing||runtime==null){Record("evidence entry FAIL match timeout");Quit();yield break;}
            Record("evidence entry PASS main/lobby/match");
        }
        private void ShowMainMenu()
        {
            RestoreLanReplayTransfer();
            if(lobbySetup.Participants!=null){
                foreach(var participant in lobbySetup.Participants)participant.HealthBonusPercent=0;
                RebuildRoster();
            }
            CloseLobbyColorPicker(false);
            inLobby=true;menuScreen.style.display=nativeMainMenuEnabled?DisplayStyle.None:DisplayStyle.Flex;
            if(menuNavigation!=null)menuNavigation.Start=null;
            lobbyScreen.style.display=DisplayStyle.None;SetMatchUi(false);
            if(!nativeMainMenuEnabled)menuNavigation?.SetScope(menuScreen);
            if(nativeMainMenuEnabled&&nativeMainMenu==null)
            {
                nativeMainMenu=new GameObject("Spacewars main menu").AddComponent<NativeMainMenu>();
                nativeMainMenu.HostRoot=root;nativeMainMenu.LocalControls=LocalControlSettings;nativeMainMenu.Navigation=menuNavigation;nativeMainMenu.Play=ShowLobby;nativeMainMenu.Network=OpenLanGames;nativeMainMenu.Replays=ShowReplayLibrary;nativeMainMenu.LoadMatch=ShowLoadMatchSlots;nativeMainMenu.Campaign=LaunchCampaign;nativeMainMenu.Laboratory=OpenLaboratory;
            }
        }
        private Gamepad MenuPad
        {
            get
            {
                var coordinator=localCoordinator??this;
                if(coordinator.inLobby&&(coordinator.lanScreen?.panel!=null||coordinator.saveSlotsPage?.panel!=null))
                    return Gamepad.current;
                var setup=coordinator.matchSetup??coordinator.lobbySetup;
                bool mainMenuVisible=coordinator.menuScreen?.style.display.value==DisplayStyle.Flex||
                    coordinator.nativeMainMenu!=null&&coordinator.lobbyScreen?.style.display.value==DisplayStyle.None;
                if(mainMenuVisible||!coordinator.lobbyEntryBound&&coordinator.matchSetup==null)return Gamepad.current;
                var first=setup?.Participants.FirstOrDefault(p=>p.Human);
                // A map may supply only bots while leaving the default lobby roster unedited.
                int device=first?.DeviceId??(coordinator.inLobby&&coordinator.matchSetup==null&&
                    !coordinator.lobbyRosterEdited?coordinator.lobbyDefaultDeviceId:0);
                return device>0?Gamepad.all.FirstOrDefault(p=>p.deviceId==device):null;
            }
        }
        private bool MenuPadHints
        {
            get
            {
                bool matchMenu = replayScreen?.panel != null || saveSlotsPage?.panel != null || inLobby &&
                    (lanScreen?.panel != null || lobbyScreen?.style.display.value == DisplayStyle.Flex);
                if (matchMenu) return menuNavigation?.UsingGamepad == true;
                return lobbyEntryBound || matchSetup != null ? MenuPad != null : menuNavigation?.UsingGamepad == true;
            }
        }
        private void ShowLobby(){
            bool fromLocalMenu=menuNavigation?.Scope==menuScreen;
            var entryPad=nativeMainMenu!=null?nativeMainMenu.EntryGamepad:
                (!lobbyEntryBound||fromLocalMenu)&&menuNavigation?.UsingGamepad==true?menuNavigation.CurrentGamepad:null;
            var first=lobbySetup.Participants.FirstOrDefault(p=>p.Human);
            bool bindEntryPad=entryPad?.added==true&&first!=null&&first.DeviceId==0&&
                !lobbySetup.Participants.Any(p=>p.Human&&p.DeviceId==entryPad.deviceId);
            if(bindEntryPad)
            {
                first.DeviceId=entryPad.deviceId;
                if(!lobbyRosterEdited)lobbyDefaultDeviceId=first.DeviceId;
            }
            if(!lobbyEntryBound||bindEntryPad){
                lobbyEntryBound=true;RebuildRoster();
            }
            CloseLobbyColorPicker(false);campaignConfiguration=null;campaignRetryBytes=null;inLobby=true;lobbyPadArmed=false;matchSetup=null;ResetSpectatorPresentation();menuScreen.style.display=DisplayStyle.None;lobbyScreen.style.display=DisplayStyle.Flex;SetMatchUi(false);RefreshLobbyValidation();RefreshLobbyPreview();if(menuNavigation!=null)menuNavigation.Start=StartLobbyMatchFromGamepad;menuNavigation?.SetScope(lobbyScreen,ShowMainMenu,launchButton);}
        private void SetMatchUi(bool visible){if(!visible){HideOrbitalAbilityTooltip();CloseOrbital();if(orbitalPanel!=null)orbitalPanel.style.display=DisplayStyle.None;if(orbitalXpTooltip!=null)orbitalXpTooltip.style.display=DisplayStyle.None;CloseChat();if(chatPanel!=null)chatPanel.style.display=DisplayStyle.None;}top.style.display=bottom.style.display=visible?DisplayStyle.Flex:DisplayStyle.None;modal.style.display=DisplayStyle.None;if(!visible){if(spectatorPanel!=null)spectatorPanel.style.display=DisplayStyle.None;if(spectatorTooltip!=null)spectatorTooltip.style.display=DisplayStyle.None;}input.WorldInputEnabled=visible&&!preparing&&!(localCoordinator?.preparing??false);input.CommandInputEnabled=input.WorldInputEnabled&&!spectatorMode&&matchSetup?.Spectator!=true;}
        private void LaunchLobbyMatch()
        {
            RefreshLobbyValidation();if(!launchButton.enabledSelf||preparing)return;
            BeginLobbyMatch();
        }
#if DEVELOPMENT_BUILD || UNITY_EDITOR
        private void LaunchTechnicalLobbyMatch()
        {
            if(preparing||lobbySetup.Validate(profile,lobbyKeyboard?.added==true,lobbyMouse?.added==true)!=null)return;
            BeginLobbyMatch();
        }
#endif
        private void BeginLobbyMatch()
        {
            CloseLobbyColorPicker(false);CloseLobbyScreenPicker(false);
            lobbyActionError = null;
            OrbitalLoadingView.SetTitle(loadingScreen, ReplayMapName(lobbySetup));
            if(menuNavigation!=null)menuNavigation.Start=null;menuNavigation?.SetScope(null);matchSetup=lobbySetup.Copy();preparing=preparingPresentation=true;cameraView.enabled=false;loadingScreen.Q<Label>("loading-profile").style.display=DisplayStyle.None;loadingScreen.Q<Label>("loading-status").text="Подготовка матча…";panelRoot.Add(loadingScreen);loadingScreen.style.display=DisplayStyle.Flex;lobbyScreen.style.display=DisplayStyle.None;
            StartCoroutine(LoadingPreparation.Run(PrepareLobbyMatch(),FailLobbyPreparation));
        }
        private IEnumerator PrepareLobbyMatch(LocalMatchSaveLibrary.LoadedSave saved=null)
        {
            yield return null; // Present actual preparation state before creating authority.
            EnsureBalanceStore();
            profile=saved==null?ComposeLobbyProfile(lanBalance??balanceStore.Active, matchSetup)
                :PlayableProfile.Create(saved.Metadata.Profile,CreateLobbyTerrain(matchSetup,saved.Metadata.MapRevision),saved.Metadata.ProfileLabel);
            if(matchSetup.ThermalRift)
            {
                if(!matchSetup.HasExplicitSeed)
                {
                    matchSetup.HasExplicitSeed=true;
                    matchSetup.ExplicitSeed=thermalPreviewSeed??AiMatchSeed.Resolve(null);
                }
                profile=WithRiftYards(profile,RiftLobbyYards(matchSetup,matchSetup.ExplicitSeed));
                thermalPreviewSeed=null;
            }
            if(saved!=null&&(profile.AuthoredMap.Id!=saved.Metadata.MapId||profile.AuthoredMap.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture)!=saved.Metadata.MapRevision))
                throw new InvalidDataException("Saved map revision differs.");

            NativeGameplayAudioProfile.UseSession(lanHost!=null?balanceStore.ReleasedAudio:balanceStore.ActiveAudio);
            ModelDetailProfile.UseSession(lanHost!=null?balanceStore.ReleasedModelDetail:balanceStore.ActiveModelDetail);
            // Authority prepares on its existing worker while the main thread builds terrain.
            // It is born paused; neither match time nor gameplay input starts here.
            if(saved==null)StartSessionCore(false);
            else StartSessionCore(false,()=>PlayableRuntime.RestoreLobbyBytes(saved.World,profile,matchSetup,
                new AiProfile(saved.Metadata.Ai)));
            paused=true;
            if (lanHost != null) StartLocalReplayCapture(runtime);
            lanHost?.Begin(runtime, profile);
            loadingScreen.Q<Label>("loading-status").text="Подготовка поверхности…";yield return null;
            yield return PrepareMapPresentation();
            loadingScreen.Q<Label>("loading-status").text="Подготовка участников…";yield return null;
            while(runtime.Latest==null||!runtime.IsPrepared){
                if(runtime.IsStopped&&lanHost!=null)throw new InvalidOperationException(runtime.Latest?.Failure??"LAN host preparation stopped.");
                if(runtime.IsStopped&&saved!=null)throw new InvalidOperationException(runtime.Latest?.Failure??"Saved match preparation stopped.");
                if(runtime.IsStopped){preparing=preparingPresentation=false;loadingScreen.style.display=DisplayStyle.None;ShowLobby();lobbyActionError="Не удалось подготовить матч. Проверьте журнал и повторите запуск.";RefreshLobbyValidation();yield break;}
                yield return null;
            }
            yield return PrepareLocalPresentations();loadingScreen.BringToFront();
            loadingScreen.Q<Label>("loading-status").text="Подготовка первого кадра…";yield return null;
            foreach(var seat in localPresentations)seat.cameraView.enabled=true;
            ReadPresentationFrame();ServiceRoutes();Render();UpdateHud();UpdateMaps();
            // Stage exact contact geometry before the first volley, one shared mesh per frame.
            yield return directContactSurface.Prepare(world.Actors.Values.Select(a=>a.Hull));
            yield return null; // First prepared frame; also progresses in autonomous batch Editor QA.
            ActivatePreparedLobbyMatch(saved?.TakeReplayPrefix());
            inLobby=false;preparing=preparingPresentation=false;menuNavigation?.SetScope(null);loadingScreen.style.display=DisplayStyle.None;SetMatchUi(true);if(lanHost!=null)lanHost.MarkHostPrepared();else Pause(false);
            if(saved==null&&lanHost==null&&LobbyHasRelays&&((PlayerPrefs.GetInt(LobbyDominationPreference,1)!=0)!=matchSetup.Domination))
                NativePreferenceWriter.SetInt(LobbyDominationPreference,matchSetup.Domination?1:0);
            Record("lobby launch "+matchSetup.MatchHumanName+" team="+matchSetup.HumanTeam+" vs "+matchSetup.MatchAiName+" team="+matchSetup.AiTeam);
        }
        private void ActivatePreparedLobbyMatch(FileStream replayPrefix=null)
        {
            if (lanHost == null) StartLocalReplayCapture(runtime,replayPrefix);
            ActivateLobbyTelemetry(runtime);
        }

        private void FailLobbyPreparation(Exception error)
        {
            Debug.LogException(error);
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(qaDeadlinePath!=null){BeginQaFinish("FAIL match preparation "+error,true);return;}
#endif
            runtime?.RequestStop();runtime=null;preparing=preparingPresentation=false;
            DisposeLocalChildren();ResetLocalViewport();loadingScreen.style.display=DisplayStyle.None;ShowLobby();
            lobbyActionError="Не удалось подготовить матч. Проверьте журнал и повторите запуск.";RefreshLobbyValidation();
        }
        private void ReturnToLobby(){if(provingGround!=null){ExitProvingGround();return;}if(localCoordinator!=null){localCoordinator.ReturnToLobby();return;}if(inLobby||returningToLobby)return;if(RequestLanRoomReturn())return;returningToLobby=true;input.WorldInputEnabled=false;runtime?.RequestStop();}
        private void UpdateLobby()
        {
            if(inLobby){input.WorldInputEnabled=false;PollLobbyControllers();RefreshLobbyValidation();}
            else if(matchSetup!=null&&!spectatorMode&&!matchSetup.Spectator&&!paused){var missing=localPresentations.FirstOrDefault(seat=>!seat.SeatReady);if(missing!=null){PauseFrom(missing,true);missing.notice="Подключите устройство игрока «"+missing.localBinding.Name+"» и продолжите матч.";}}
        }
    }
}
