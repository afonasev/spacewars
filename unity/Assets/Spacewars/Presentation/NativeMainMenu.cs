using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using Spacewars.Runtime;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    // The launcher owns update UI, downloading, trust and activation. Only hidden startup admission remains here.
    public sealed class NativeMainMenu : MonoBehaviour
    {
        [Serializable] private sealed class AdmissionState { public string state; }
        public Action Play, Laboratory, Campaign, Network, Replays, LoadMatch;
        public UnityEngine.InputSystem.Gamepad EntryGamepad {get;private set;}
        public VisualElement HostRoot;
        public NativeMenuNavigation Navigation;
        public VisualElement ScreenRoot { get; private set; }
        private bool ownsNavigation;
        private VisualElement card;
        private CommandPostBackdrop backdrop;
        private string endpoint,token;
        private Label launchStatus;
        private Button playButton;
        private PanelSettings panel;
        public NativeLocalControlSettings LocalControls;
        private bool busy;
        private Label connectionStatus;
        private Coroutine connectionCheck;
        private double nextConnectionCheck;
        private CancellationTokenSource connectionCancellation;
        private UnityWebRequest connectionRequest;
        private const double ConnectionCheckInterval = 30;
        private const string Connecting = "Подключение к серверу…";
        private void Start()
        {
            endpoint=Environment.GetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT");token=Environment.GetEnvironmentVariable("SPACEWARS_UPDATE_TOKEN");
            VisualElement root=HostRoot;
            if(root==null){panel=ScriptableObject.CreateInstance<PanelSettings>();panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");panel.scaleMode=PanelScaleMode.ScaleWithScreenSize;panel.referenceResolution=new Vector2Int(1280,800);var doc=gameObject.AddComponent<UIDocument>();doc.panelSettings=panel;root=doc.rootVisualElement;OrbitalTheme.ConfigurePanel(panel,root);}
            OrbitalTheme.Install(root);ScreenRoot=OrbitalTheme.Screen(root,"native-main-menu");
            backdrop = new CommandPostBackdrop();
            ScreenRoot.Add(backdrop);
            OrbitalTheme.Footer(ScreenRoot);
            connectionStatus=OrbitalTheme.Text(Connecting,"orbital-server-status");
            connectionStatus.name="main-server-status";
            ScreenRoot.Add(connectionStatus);
            if(Navigation==null){Navigation=new NativeMenuNavigation(root);ownsNavigation=true;}
            card=new VisualElement();card.AddToClassList("orbital-main-stack");ScreenRoot.Add(card);
            var logo = OrbitalTheme.Text("SPACEWARS","orbital-logo");
            logo.style.backgroundImage = Resources.Load<Texture2D>("CommandPost/Wordmark");
            card.Add(logo);
            playButton = MenuActionIcon.Attach(OrbitalTheme.Action("В бой!", () => StartCoroutine(EnterGame()), "main-play", true), MenuActionIcon.Kind.Sword, TextAnchor.MiddleLeft);
            card.Add(playButton);
            var campaign=OrbitalTheme.Action("Кампания",OpenCampaign,"main-campaign");
            campaign.style.display=DisplayStyle.None;
            card.Add(campaign);
            var network = MenuActionIcon.Attach(OrbitalTheme.Action("Сетевая игра", () => Network?.Invoke(), "main-network"), MenuActionIcon.Kind.Network, TextAnchor.MiddleLeft);
            network.SetEnabled(Network != null);
            card.Add(network);
            if (Replays != null)
                card.Add(MenuActionIcon.Attach(OrbitalTheme.Action("Повторы", Replays, "main-replays"), MenuActionIcon.Kind.Film, TextAnchor.MiddleLeft));
            if (LoadMatch != null)
                card.Add(MenuActionIcon.Attach(OrbitalTheme.Action("Загрузка", LoadMatch, "main-load-match"), MenuActionIcon.Kind.Save, TextAnchor.MiddleLeft));
            card.Add(MenuActionIcon.Attach(OrbitalTheme.Action("Настройки", OpenSettings, "main-settings"), MenuActionIcon.Kind.Settings, TextAnchor.MiddleLeft));
            card.Add(MenuActionIcon.Attach(OrbitalTheme.Action("Лаборатория геймдизайна", () => Laboratory?.Invoke(), "main-laboratory"), MenuActionIcon.Kind.Flask, TextAnchor.MiddleLeft));
            card.Add(MenuActionIcon.Attach(OrbitalTheme.Action("Выйти", () => Application.Quit(), "main-exit"), MenuActionIcon.Kind.Door, TextAnchor.MiddleLeft));
            launchStatus=OrbitalTheme.Text("","orbital-muted");launchStatus.name="main-launch-status";launchStatus.style.whiteSpace=WhiteSpace.Normal;launchStatus.style.display=DisplayStyle.None;card.Add(launchStatus);
            ScreenRoot.RegisterCallback<GeometryChangedEvent>(_=>{
                float width = ScreenRoot.resolvedStyle.width;
                float height = ScreenRoot.resolvedStyle.height;
                float scale = Mathf.Clamp(Mathf.Min(width / 1280f, height / 800f), .72f, 1.35f);
                card.style.left = width * .03f;
                card.style.top = Mathf.Max(30, height * .098f);
                card.style.width = Mathf.Min(width * .94f, 420 * scale);
                logo.style.width = 332 * scale;
                logo.style.height = 73 * scale;
                logo.style.marginBottom = Mathf.Min(61 * scale, height * .077f);
                foreach (var element in card.Children())
                {
                    if (!(element is Button action)) continue;
                    action.style.height = Mathf.Min(55 * scale, height * .067f);
                    action.style.fontSize = 24 * scale;
                    action.style.width = Mathf.Min(width * .94f,
                        (action.name == "main-laboratory" ? 420 : 330) * scale);
                    action.style.paddingLeft = 19 * scale;
                    action.style.paddingRight = 5 * scale;
                }
            });
            RestoreFocus(playButton);
            if(!string.IsNullOrEmpty(endpoint))StartCoroutine(RequestAdmission("/ready",null));
        }
        private void OpenCampaign()
        {
            ScreenRoot.style.display=DisplayStyle.None;
            var host=HostRoot??GetComponent<UIDocument>().rootVisualElement;
            var page=OrbitalTheme.Screen(host,"campaign-menu",true);var content=OrbitalTheme.Card(page,"campaign-card");
            content.Add(OrbitalTheme.Text("КАМПАНИЯ","orbital-title"));
            var list=new VisualElement();content.Add(list);
            var brief=new VisualElement{name="campaign-briefing"};brief.style.display=DisplayStyle.None;content.Add(brief);
            list.Add(OrbitalTheme.Action("Спорная территория · "+(PlayerPrefs.GetInt("campaign.disputed-territory.completed",0)==1?"пройдена":"не пройдена"),()=>{list.style.display=DisplayStyle.None;brief.style.display=DisplayStyle.Flex;Navigation.SetScope(page,Back,brief.Q<Button>("campaign-start"));},"campaign-mission-1",true));
            brief.Add(OrbitalTheme.Text("Спорная территория","orbital-title"));var description=OrbitalTheme.Text(Spacewars.Simulation.CampaignReconOpening.Briefing);description.style.whiteSpace=WhiteSpace.Normal;brief.Add(description);
            brief.Add(OrbitalTheme.Action("Начать миссию",()=>StartCoroutine(EnterGame(()=>{page.RemoveFromHierarchy();Campaign?.Invoke();})),"campaign-start",true));
            void Back(){page.RemoveFromHierarchy();RestoreFocus(card.Q<Button>("main-campaign"));}
            content.Add(OrbitalTheme.Action("Назад",Back,"campaign-back"));Navigation.SetScope(page,Back,list.Q<Button>());
        }
        public void RestoreFocus(VisualElement preferred=null)
        {
            if (ScreenRoot.style.display.value == DisplayStyle.None) backdrop.Park();
            ScreenRoot.style.display=DisplayStyle.Flex;
            nextConnectionCheck=0;
            Navigation.SetScope(ScreenRoot,null,preferred??playButton);
        }
        private void OpenSettings()
        {
            ScreenRoot.style.display=DisplayStyle.None;
            NativeSettingsView.Open(HostRoot??GetComponent<UIDocument>().rootVisualElement,Navigation,()=>RestoreFocus(card.Q<Button>("main-settings")),LocalControls);
        }
        private void Update()
        {
            if(ownsNavigation)Navigation?.Tick();
            if(ScreenRoot?.style.display.value!=DisplayStyle.Flex)
            {
                if(connectionCheck!=null)StopConnectionCheck();
                return;
            }
            backdrop.Advance(Time.unscaledDeltaTime);
            if(connectionCheck!=null || Time.realtimeSinceStartupAsDouble<nextConnectionCheck)return;
            connectionCheck=StartCoroutine(CheckServerConnection());
        }

        private IEnumerator CheckServerConnection()
        {
            using var cancellation = new CancellationTokenSource();
            connectionCancellation=cancellation;
            bool telemetryEnabled=NativeTelemetry.Enabled;
            var telemetryEndpoint=telemetryEnabled?NativeTelemetry.ReadEndpoint():null;
            var internet=PlayableBootstrap.ReadInternetRoomService();
            var internetResult=internet==null?null:CheckInternet(internet,cancellation.Token);
            using var telemetry=telemetryEndpoint==null?null:new UnityWebRequest(telemetryEndpoint,"POST");
            connectionRequest=telemetry;
            UnityWebRequestAsyncOperation telemetryResult=null;
            if(telemetry!=null)
            {
                // The receiver rejects the empty object before accessing storage.
                telemetry.uploadHandler=new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes("{}"));
                telemetry.SetRequestHeader("Content-Type","application/json");
                telemetry.timeout=4;
                telemetry.redirectLimit=0;
                telemetryResult=telemetry.SendWebRequest();
            }

            // Always yield before completion so the coroutine handle can be assigned.
            do { yield return null; }
            while(telemetryResult?.isDone==false || internetResult?.IsCompleted==false);

            var telemetryAvailable=telemetryEndpoint==null?(bool?)null:telemetry.responseCode==400;
            bool? internetAvailable=null;
            if(internetResult!=null)
            {
                internetAvailable=internetResult.Status==TaskStatus.RanToCompletion && internetResult.Result;
                _=internetResult.Exception;
            }
            bool available=ServicesAvailable(telemetryAvailable,internetAvailable);
            connectionStatus.text=available?"Подключение установлено":"Сервер недоступен";
            connectionStatus.EnableInClassList("orbital-server-unavailable",!available);
            connectionStatus.tooltip="Телеметрия: "+(telemetryEnabled?ConnectionDetail(telemetryAvailable):"выключена")
                +"\nИнтернет-игра: "+ConnectionDetail(internetAvailable);
            nextConnectionCheck=Time.realtimeSinceStartupAsDouble+ConnectionCheckInterval;
            connectionRequest=null;
            connectionCancellation=null;
            connectionCheck=null;
        }

        internal static bool ServicesAvailable(bool? telemetry, bool? internet) =>
            (telemetry==true || internet==true) && telemetry!=false && internet!=false;

        private static string ConnectionDetail(bool? available) =>
            available.HasValue ? (available.Value?"есть связь":"нет связи") : "адрес не настроен";

        private static async Task<bool> CheckInternet(InternetRoomService service,CancellationToken cancellation)
        {
            try
            {
                await service.List(cancellation).ConfigureAwait(false);
                return true;
            }
            catch(Exception error) when(InternetRoomService.NetworkError(error)) { return false; }
        }
        private void LateUpdate(){if(ownsNavigation)UnityEngine.Cursor.visible=!Application.isFocused||Navigation?.UsingGamepad!=true;}
        private void OnDisable()
        {
            if(ownsNavigation)UnityEngine.Cursor.visible=true;
            StopConnectionCheck();
        }

        private void StopConnectionCheck()
        {
            connectionRequest?.Abort();
            connectionRequest?.Dispose();
            connectionRequest=null;
            connectionCancellation?.Cancel();
            connectionCancellation?.Dispose();
            if(connectionCheck!=null)StopCoroutine(connectionCheck);
            connectionCancellation=null;
            connectionCheck=null;
            nextConnectionCheck=0;
        }
        private IEnumerator RequestAdmission(string path,Action<bool> done)
        {
            using(var request=new UnityWebRequest(endpoint+path,"POST"))
            {
                request.downloadHandler=new DownloadHandlerBuffer();request.timeout=15;request.SetRequestHeader("Authorization","Bearer "+token);
                yield return request.SendWebRequest();
                bool allowed=false;
                if(request.result==UnityWebRequest.Result.Success)
                {
                    try{allowed=!string.IsNullOrEmpty(JsonUtility.FromJson<AdmissionState>(request.downloadHandler.text)?.state);}
                    catch(ArgumentException){}
                }
                done?.Invoke(allowed);
            }
        }
        private IEnumerator EnterGame(Action route=null)
        {
            if(busy)yield break;EntryGamepad=Navigation.UsingGamepad?Navigation.CurrentGamepad:null;busy=true;playButton.SetEnabled(false);launchStatus.style.display=DisplayStyle.None;
            bool allowed=string.IsNullOrEmpty(endpoint);if(!allowed)yield return RequestAdmission("/play",s=>allowed=s);
            if(allowed){var action=route??Play;ScreenRoot.style.display=DisplayStyle.None;Navigation.SetScope(null);action?.Invoke();Destroy(gameObject);}else{busy=false;playButton.SetEnabled(true);launchStatus.text="Не удалось начать игру. Попробуйте ещё раз.";launchStatus.style.display=DisplayStyle.Flex;}
        }
        private void OnDestroy(){ScreenRoot?.RemoveFromHierarchy();if(ownsNavigation)Navigation?.Dispose();if(panel)Destroy(panel);}
    }
}
