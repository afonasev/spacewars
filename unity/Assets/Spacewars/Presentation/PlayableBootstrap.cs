using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Input;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap : MonoBehaviour
    {
        private static readonly Unity.Profiling.ProfilerMarker RouteServiceMarker=new Unity.Profiling.ProfilerMarker("Spacewars.Main.RouteService");
        private static readonly Unity.Profiling.ProfilerMarker RenderMarker=new Unity.Profiling.ProfilerMarker("Spacewars.Main.Render");
        private static readonly Unity.Profiling.ProfilerMarker FogMarker=new Unity.Profiling.ProfilerMarker("Spacewars.Main.Fog");
        private static readonly Unity.Profiling.ProfilerMarker HudMarker=new Unity.Profiling.ProfilerMarker("Spacewars.Main.Hud");
        private static readonly Unity.Profiling.ProfilerMarker MapsMarker=new Unity.Profiling.ProfilerMarker("Spacewars.Main.Maps");
        private CertifiedRouteLane routeLane=new CertifiedRouteLane();
        private PlayableProfile profile;
        internal static PlayableProfile LoadNormalProfile()=>PlayableProfile.Create(JsonUtility.FromJson<PlayableProfileData>(Resources.Load<TextAsset>("PlayableProfile").text),new ThreeCrossingsMap(JsonUtility.FromJson<ThreeCrossingsProfileData>(Resources.Load<TextAsset>("ThreeCrossingsProfile").text)));
        private PlayableRuntime runtime;
        private readonly HumanMoveOrderQueue humanOrders=new HumanMoveOrderQueue();
        private readonly Dictionary<PlayableCommand,Action<PlayableCommand,PlayableCommandSubmitResult>> humanOrderCallbacks=new Dictionary<PlayableCommand,Action<PlayableCommand,PlayableCommandSubmitResult>>();
        private readonly Dictionary<PlayableCommand,PlayableBootstrap> humanOrderSenders=new Dictionary<PlayableCommand,PlayableBootstrap>();
        private PlayableRuntime humanOrdersRuntime;
        private long loggedFailureGeneration;
        private PlayableInput input;
        private readonly PlayerOrderRepeatFilter repeatOrders = new PlayerOrderRepeatFilter();
        private readonly PlayableOrderMarkers orderMarkers=new PlayableOrderMarkers();
        private PlayableOrderMarkerLayer orderMarkerLayer;
        private PlayableOrderInputPulse orderInputPulse;
        private void SelectionMarkerEvent(){repeatOrders.SelectionChanged(selection);selectionRosterExpanded=false;EndSelectionRosterFocus();orderMarkers.Selected(view,selection,Time.unscaledTimeAsDouble);if(view!=null&&!paused&&!inLobby)SharedAudio?.Selection(view.OwnerId,string.Join(",",selection.OrderBy(id=>id))+":"+selectedSite+":"+selectedSlot+":"+primarySelection,IsChatSpectator ? null : view,selection);}
        private void UpdateOrderMarkers(PlayableCommandReceipt[] receipts)
        {
            double now=Time.unscaledTimeAsDouble;
            world?.ObserveRallyReceipts(receipts);
            repeatOrders.Observe(view, receipts);
            orderMarkers.Observe(view,receipts,now);
            var marks=orderMarkers.Visible(view,selection,now);
            if(paused||orderInputPulse!=null&&(orderInputPulse.Generation!=view.Generation||now>=orderInputPulse.Ends))
                orderInputPulse=null;
            var pulse=orderInputPulse?.Locations(view).ToArray();
            double pulseProgress=orderInputPulse?.Progress(now)??1;
            orderMarkerLayer?.Set(marks,pulse,pulseProgress);
            compactMap?.SetOrderMarkers(marks,pulse,pulseProgress);
            tacticalMap?.SetOrderMarkers(marks,pulse,pulseProgress);
        }
        private PlayableWorld world;
        private Camera cameraView;
        private UnityHostRouteService routeService;
        private readonly HashSet<int> selection=new HashSet<int>();
        private readonly Dictionary<int,GameObject> shells=new Dictionary<int,GameObject>();
        private VisualElement root,top,bottom,modal,dragBox;
        private VisualElement hudRow,buildRegion,armyRegion,commandRegion,buildActions,modalCard;
        private Button keyboardHoldAction, keyboardStopAction;
        private Label keyboardCommandHint;
        private bool? displayedAlternativeKeyboard;
        private Label creditsLabel,selectionLabel,noticeLabel,queueLabel,modalTitle,modalCaption,objective;
        private ProgressBar progress;
        private Button hawkButton,skatButton,leviathanButton,iglaButton,cerberusButton,shkvalButton,explorerButton,tankButton,resumeButton,modalRestartButton,modalExitButton,provingStartButton,provingLabButton,hudFocusButton,buildGauss,buildRepairTower,buildTurret,buildHangar,buildWorkshop,buildFactory,buildRefinery,buildScience,buildCenter,cancelBuilding;
        private Label siteLabel;
        private int selectedSite,selectedSlot;
        private long generation,sequence,noticeSequence,lastTick=-1;
        private bool paused,menuPaused,restarting,quitting;
        private bool routePerformanceEvidence;
        private string notice="";
        private string evidence;
        private StreamWriter metrics,actions;
        private NativeRouteFrameTelemetry routeFrames;
        private NativeFrameTimingProbe preciseFrames;
        private float started;
        private int captures;
        private double lastMainUpdateMs,maxMainUpdateMs,maxSteadyFrameMs;
        private double routeServiceFrameMs,renderFrameMs,hudFrameMs,mapsFrameMs,audioFrameMs;
        private double RouteStageElapsed(ref long began)
        {
            if(began==0)return 0;
            long now=System.Diagnostics.Stopwatch.GetTimestamp();double elapsed=(now-began)*1000d/System.Diagnostics.Stopwatch.Frequency;began=now;return elapsed;
        }
        private int longSteadyFrames;
        private PlayableSnapshot view;
        private readonly List<NavPoint> pads=new List<NavPoint>();
        private GameObject startupLoadingHost;
        private PanelSettings startupLoadingPanel;
        private bool initializingMenu, desktopQuitRequested;
        private System.Collections.IEnumerator Start()
        {
            if (localCoordinator == null && (Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.WindowsPlayer))
                InputSystem.onEvent += ReadDesktopQuitShortcut;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            InitializeQaDeadline();
#endif
            Runtime.NavigationArrivalDiagnostics.StartIfRequested();Runtime.OriginalGroupDiagnostics.StartIfRequested();
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-tankDistantLodEvidence")>=0){gameObject.AddComponent<TankDistantEvidence>();enabled=false;yield break;}
#endif
            initializingMenu=true;nativeMainMenuEnabled=true;
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
            nativeMainMenuEnabled=true;
#endif
            startupLoadingHost=new GameObject("Menu loading");startupLoadingHost.transform.SetParent(transform);
            startupLoadingPanel=ScriptableObject.CreateInstance<PanelSettings>();
            startupLoadingPanel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");startupLoadingPanel.sortingOrder=100;
            var doc=startupLoadingHost.AddComponent<UIDocument>();doc.panelSettings=startupLoadingPanel;
            OrbitalTheme.ConfigurePanel(startupLoadingPanel,doc.rootVisualElement);
            var loading=OrbitalTheme.Loading(doc.rootVisualElement,"Загрузка меню…");
            // Let UI Toolkit lay out and paint before synchronous resource initialization.
            yield return null;yield return null;
            bool failed=false;
            yield return LoadingPreparation.Run(InitializeGame(loading),ex=>{Debug.LogException(ex);
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(qaDeadlinePath!=null)BeginQaFinish("FAIL initialization "+ex,true);
#endif
            failed=true;loading.Q<Label>("loading-status").text="Не удалось загрузить меню. Перезапустите игру.";});
            if(failed)yield break;
            initializingMenu=false;
            yield return null;yield return null;
            if(root==null&&GetComponent<OfflineTwoLocalBootstrap>()==null&&GetComponent<FoundryGreybox>()==null&&GetComponent<ThreeCrossingsInspection>()==null){loading.Q<Label>("loading-status").text="Не удалось загрузить меню. Перезапустите игру.";yield break;}
            Destroy(startupLoadingHost);Destroy(startupLoadingPanel);startupLoadingHost=null;startupLoadingPanel=null;
        }
        internal static bool BypassTwoLocalOnce;
        private System.Collections.IEnumerator InitializeGame(VisualElement loading)
        {
                localInputFocused=Application.isFocused;var commandLine=Environment.GetCommandLineArgs();
                #if DEVELOPMENT_BUILD || UNITY_EDITOR
                if(Array.IndexOf(commandLine,"-repairReview")>=0){gameObject.AddComponent<RepairTowerReviewCapture>();enabled=false;yield break;}
                if(Array.IndexOf(commandLine,"-sentryReview")>=0){gameObject.AddComponent<SentryTurretReviewCapture>();enabled=false;yield break;}
                if(Array.IndexOf(commandLine,"-tankComparison")>=0){gameObject.AddComponent<TankComparisonEvidence>();enabled=false;yield break;}
                if(Array.IndexOf(commandLine,"-groundTrailVideo")>=0){gameObject.AddComponent<GroundTrailVideoEvidence>();enabled=false;yield break;}
#endif
                if(Array.IndexOf(commandLine,"-foundryGreybox")>=0){gameObject.AddComponent<FoundryGreybox>();enabled=false;yield break;}
                if(Array.IndexOf(commandLine,"-twoLocalHumans")>=0&&!BypassTwoLocalOnce){gameObject.AddComponent<OfflineTwoLocalBootstrap>();enabled=false;yield break;}
                BypassTwoLocalOnce=false;
                if(Array.IndexOf(commandLine,"-threeCrossingsEvidence")>=0){gameObject.AddComponent<ThreeCrossingsInspection>();enabled=false;yield break;}
                profile=LoadNormalProfile();
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                if(Array.IndexOf(commandLine,"-orbitalHudEvidence")>=0)
                {
                    // Diagnostic economy only: expose occupied queues promptly; never a shipping default.
                    var fixture=profile.CopyData();fixture.startingCredits=10000;fixture.factoryBuildSeconds=1;fixture.scienceBuildSeconds=1;
                    profile=PlayableProfile.Create(fixture,profile.AuthoredMap,"UI review");
                }
#endif
                // Render cadence belongs to this prototype profile; the domain remains 30 Hz.
                NativeDisplaySettings.ApplyFrameRate(profile.RenderTargetFramesPerSecond);
                if(!NativeSilentStartup.IsSilent)AudioListener.volume=NativeUserSettings.Volume;
                Application.runInBackground=true;
                var args=Environment.GetCommandLineArgs();for(int i=0;i+1<args.Length;i++)if(args[i]=="-playableEvidence")evidence=args[i+1];
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                battleBenchmark=Array.IndexOf(args,"-battleBenchmark")>=0;
                int earlyArg=Array.IndexOf(args,"-earlyScoutEvidence");if(earlyArg>=0){earlyScoutOutput=args[earlyArg+1];Directory.CreateDirectory(earlyScoutOutput);}
                responsiveUiEvidence=Array.IndexOf(args,"-responsiveUiEvidence")>=0;
                battleHudUnattended=Array.IndexOf(args,"-matrixVideo")>=0||earlyScoutOutput!=null||battleBenchmark||Array.IndexOf(args,"-provingGroundEvidence")>=0||Array.IndexOf(args,"-fleetFinishEvidence")>=0||Array.IndexOf(args,"-battleHudEvidence")>=0||Array.IndexOf(args,"-hawkFlightEvidence")>=0||Array.IndexOf(args,"-hawkCombatEvidence")>=0;
                for(int i=0;i+1<args.Length;i++)if(args[i]=="-resultUiEvidence")resultUiEvidence=args[i+1];
                for(int i=0;i+1<args.Length;i++)if(args[i]=="-resultActionEvidence")resultActionEvidence=args[i+1];
                styleASceneEvidence=Array.IndexOf(args,"-styleASceneEvidence")>=0;
                routePerformanceEvidence=Array.IndexOf(args,"-routePerformanceEvidence")>=0;
                if(routePerformanceEvidence&&evidence==null)throw new ArgumentException("Route performance evidence requires -playableEvidence directory.");
                if(resultActionEvidence!=null&&resultActionEvidence!="restart"&&resultActionEvidence!="exit"&&resultActionEvidence!="manual")throw new ArgumentException("Unsupported result action evidence mode.");
#endif
                if(evidence!=null){Directory.CreateDirectory(evidence);metrics=new StreamWriter(Path.Combine(evidence,"native-live.csv"));metrics.WriteLine("elapsed,generation,tick,tick_cpu_ms,tick_interval_ms,command_ms,command_backlog,nav_requests,nav_answers,frame_ms,units,credits,paused,outcome,errors,heap_bytes,nav_pending,missed_deadlines,max_tick_cpu_ms,main_update_ms,max_main_update_ms,max_steady_frame_ms,long_steady_frames,gc0_count,render_frame,buildings,pending_buildings,ready_outposts,ready_mines,income_per_second,fog_targets,fog_uploads,fog_scans,map_uploads,memory_models,own_science,active_refinery_upgrades,upgraded_refineries");actions=new StreamWriter(Path.Combine(evidence,"native-input.txt"));routeFrames=new NativeRouteFrameTelemetry(Path.Combine(evidence,"native-route-frames.csv"));if(PerformanceProfile.Enabled||Environment.GetEnvironmentVariable("SPACEWARS_FRAME_TIMING_ONLY")=="1"||Environment.GetEnvironmentVariable("SPACEWARS_FRAME_TIMING_LIGHT")=="1")preciseFrames=new NativeFrameTimingProbe(evidence,Environment.GetEnvironmentVariable("SPACEWARS_FRAME_TIMING_LIGHT")=="1");}
                started=Time.realtimeSinceStartup;
                InitializeMusic();InitializeGameplayAudio();
                // The menu is opaque: do not build an invisible battlefield only to discard it at launch.
                CreateWorldCore(true);
                loading.Q<Label>("loading-status").text="Подготовка интерфейса…";yield return null;
                mapTerrain=new PlayableMapTerrain(profile,staged:true);yield return mapTerrain.Preparation;
                CreateHud();CreateSpectatorHud();yield return null;
                input=gameObject.AddComponent<PlayableInput>();
                input.Capture=()=>{if(evidence!=null){CaptureProductionSnapshot(++captures);ScreenCapture.CaptureScreenshot(Path.Combine(evidence,"native-"+captures.ToString("D2")+".png"));Record("capture "+captures);}};
                input.Select=Select;input.Order=Order;input.Stop=()=>Submit(PlayableCommandKind.Stop);input.Hold=()=>Submit(PlayableCommandKind.Hold);
                input.CancelContext=()=>
                {
                    if(replayPlayback!=null){SetReplayMenu(true);return true;}
                    if(ReturnFromResultOverview()||CancelScanTarget()||CancelTeamSignal())return true;
                    if(mapOpen){CloseMap();return true;}
                    return CloseBattleContext();
                };
                input.TogglePause=()=>Pause(!menuPaused);input.Restart=Restart;
                input.FocusLost=()=>
                {
                    if(battleHudUnattended||routePerformanceEvidence||resultOverview)return;
                    if(replayPlayback!=null)replayPlayback.SetPaused(true);
                    else Pause(true);
                };
                input.IsPointerOverUi=OverUi;input.IsKeyboardInUi=()=>MenuOwnsInput||spectatorMode&&root?.focusController?.focusedElement is VisualElement focus&&focus!=root||!ProvingPreparation&&(root?.focusController?.focusedElement is Button||root?.focusController?.focusedElement is TextField);
                input.MapAt=MapAt;input.MapSelect=MapSelect;input.MapPan=PanMap;input.MapOrder=MapOrder;input.ToggleMap=ToggleMap;input.CloseMap=()=>{if(!lanSignalMap)CloseMap();};
                input.Pan=Pan;input.Zoom=Zoom;input.Drag=DrawDrag;
                BindKeyboardCommands();BindChatInput();
                input.AttackModeChanged=active=>{commandCursor?.Set(false);notice="";};
                for(int i=0;i+1<args.Length;i++)if(args[i]=="-lobbyEvidence")lobbyEvidence=args[i+1];
                for(int i=0;i+1<args.Length;i++)if(args[i]=="-matchSeed"){lobbySetup.ExplicitSeed=int.Parse(args[i+1],System.Globalization.CultureInfo.InvariantCulture);lobbySetup.HasExplicitSeed=true;}
                CreateLobby();
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                for(int i=0;i+1<args.Length;i++)if(args[i]=="-orbitalUiEvidence")orbitalEvidence=args[i+1];
                StartLanEvidence(args);
                if (orbitalEvidence != null)
                    StartCoroutine(LoadingPreparation.Run(CaptureOrbitalUiEvidence(), error => {
                        Debug.LogException(error);
                        File.WriteAllText(Path.Combine(orbitalEvidence, "failure.txt"), error.ToString());
                        Application.Quit(1);
                    }));
                if(earlyScoutOutput!=null)StartCoroutine(LoadingPreparation.Run(RunEarlyScoutEntry(),error=>{File.WriteAllText(Path.Combine(earlyScoutOutput,"failure.txt"),error.ToString());runtime?.RequestStop();Application.Quit(1);}));
                if(battleBenchmark)StartCoroutine(LoadingPreparation.Run(RunBattleBenchmark(args),error=>{Debug.LogException(error);runtime?.RequestStop();Application.Quit(1);}));
#endif
                // Evidence must enter through the current menu/lobby lifecycle too.
                if(evidence!=null&&Array.IndexOf(args,"-matrixVideo")<0&&Array.IndexOf(args,"-battleBenchmark")<0&&lobbyEvidence==null&&Array.IndexOf(args,"-provingGroundEvidence")<0&&Array.IndexOf(args,"-fleetFinishEvidence")<0)StartCoroutine(StartEvidenceMatch());
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                if(evidence!=null&&Array.IndexOf(args,"-fleetFinishEvidence")>=0)StartCoroutine(LoadingPreparation.Run(CaptureFleetFinishEvidence(),e=>{File.WriteAllText(Path.Combine(evidence,"fleet-result.txt"),"FAIL "+e);Debug.LogException(e);runtime?.RequestStop();Flush();Application.Quit(1);}));
                if(evidence!=null&&Array.IndexOf(args,"-matrixVideo")>=0)StartCoroutine(LoadingPreparation.Run(CaptureMatrixVideo(),e=>{File.WriteAllText(Path.Combine(evidence,"result.txt"),"FAIL "+e);runtime?.RequestStop();Application.Quit(1);}));
                if(evidence!=null&&Array.IndexOf(args,"-provingGroundEvidence")>=0)StartCoroutine(LoadingPreparation.Run(CaptureProvingGroundEvidence(),e=>{File.WriteAllText(Path.Combine(evidence,"proving-result.txt"),"FAIL "+e);Debug.LogException(e);runtime?.RequestStop();Flush();Application.Quit();}));
                if(lobbyEvidence!=null&&Array.IndexOf(args,"-lobbyManual")<0)StartCoroutine(LoadingPreparation.Run(CaptureLobbyEvidence(), FailLobbyEvidence));
                for(int i=0;i+1<args.Length;i++)if(args[i]=="-screenAssignmentEvidence")StartScreenAssignmentEvidence(args[i+1]);
                if(evidence!=null&&Array.IndexOf(args,"-battleHudEvidence")>=0)StartCoroutine(CaptureBattleHudEvidence());
                if(evidence!=null&&Array.IndexOf(args,"-hawkFlightEvidence")>=0)StartCoroutine(CaptureHawkFlightEvidence());
                if(evidence!=null&&Array.IndexOf(args,"-hawkCombatEvidence")>=0)StartCoroutine(CaptureHawkCombatEvidence());
#endif
        }
        private void CreateWorld()=>CreateWorldCore(false);
        private void CreateWorldCore(bool staged)
        {
            var lighting=ActiveLighting;
            if(localCoordinator==null){var sun=new GameObject("Sun").AddComponent<Light>();sun.transform.SetParent(transform);lighting.ApplyScene(sun);}
            cameraView=new GameObject("Command camera").AddComponent<Camera>();cameraView.enabled=!(initializingMenu||preparingPresentation||(localCoordinator?.preparingPresentation??false));cameraView.transform.SetParent(transform);cameraView.orthographic=true;cameraView.orthographicSize=(float)profile.CameraOrthoSize;
            cameraView.transform.position=new Vector3((float)profile.CameraOffsetX,(float)profile.CameraHeight,(float)profile.CameraOffsetZ);cameraView.transform.LookAt(Vector3.zero);
            if(profile.AuthoredMap!=null&&!(profile.AuthoredMap is ILayeredPlayableTerrain)&&matchSetup?.Spectator!=true){var start=profile.Headquarters(LocalOwner);cameraView.transform.position+=new Vector3((float)start.X,0,(float)start.Z);}
            RememberKeyboardCamera();
            cameraView.nearClipPlane=.1f;cameraView.farClipPlane=300;cameraView.backgroundColor=new Color(.045f,.075f,.10f);cameraView.clearFlags=CameraClearFlags.SolidColor;
            world=new PlayableWorld(transform,profile,staged:staged){OwnerPaint=MatchPaint};
            cameraView.gameObject.AddComponent<ContactOcclusionCamera>().Configure(ContactOcclusionProfile.Load());
            cameraView.gameObject.AddComponent<ActorGlowCamera>().Configure(ActorMaterialProfile.Load());
            cameraView.gameObject.AddComponent<CameraAntialiasing>().Configure(CameraAntialiasingProfile.Load());
            cameraView.gameObject.AddComponent<VisibleShadowCoverage>().Configure(transform,lighting);
            cameraView.gameObject.AddComponent<NativeGraphicsBinding>().Configure(world,profile.AuthoredMap?.Id,transform.GetComponentsInChildren<Light>().FirstOrDefault(l=>l.type==LightType.Directional)??FindObjectsByType<Light>(FindObjectsSortMode.None).FirstOrDefault(l=>l.type==LightType.Directional),WhiteMeridianLightingVariants.Supports(profile.AuthoredMap?.Id)?lighting:null);
            // Authored map uses the same profile coordinates as the domain.
            if(profile.AuthoredMap==null)foreach(var obstacle in PlayableMap.SolidObstacles(profile))world.Obstacle(obstacle);

        }
        private void CreateHud()
        {
            var panel=ScriptableObject.CreateInstance<PanelSettings>();panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");panel.scaleMode=PanelScaleMode.ConstantPixelSize;
            var doc=localCoordinator==null?gameObject.AddComponent<UIDocument>():localCoordinator.GetComponent<UIDocument>();if(localCoordinator==null){doc.panelSettings=panel;ownedPanelSettings=panel;}else{Destroy(panel);panel=doc.panelSettings;}
            panelRoot=doc.rootVisualElement;root=new VisualElement{name="local-seat-hud"};root.style.position=Position.Absolute;root.style.left=root.style.right=root.style.top=root.style.bottom=0;panelRoot.Add(root);
            if (localCoordinator == null)
            {
                OrbitalTheme.SetDeviceDiagnosticsVisible(panelRoot, false);
                OrbitalTheme.ConfigurePanel(panel, panelRoot, () => (runtime?.Latest, runtime?.TargetTicksPerSecond ?? 0), ReadHostPing);
            }
            root.pickingMode=PickingMode.Ignore;root.focusable=true;root.tabIndex=-1;OrbitalTheme.Install(root);menuNavigation=new NativeMenuNavigation(root,()=>MenuPad,()=>WorldPadOwnsToolkit||WorldKeyboardOwnsToolkit,()=>MenuOwnsInput||SeatUsesKeyboard){Focused=()=>localInputFocused,WorldOwnsNavigation=()=>WorldCameraOwnsToolkit,ShowGamepadHints=()=>MenuPadHints,GamepadShortcut=CatalogShortcut,KeyboardShortcut=CatalogShortcut};
            orderMarkerLayer=new PlayableOrderMarkerLayer(location=>PlayableOrderMarkerLayer.WorldPoint(root,cameraView,profile,location));root.Insert(0,orderMarkerLayer);
            root.style.unityFont=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");root.style.fontSize=16;root.style.color=Ink;
            top=Panel();top.name="match-header";top.style.right=20;top.style.top=16;top.style.minHeight=48;top.style.flexDirection=FlexDirection.Row;top.style.flexWrap=Wrap.Wrap;top.style.alignItems=Align.Center;StyleRegion(top);root.Add(top);
            var brand=new Label("SPACEWARS");brand.style.fontSize=18;brand.style.color=Cyan;brand.style.unityFontStyleAndWeight=FontStyle.Bold;brand.style.letterSpacing=2;brand.style.marginRight=20;brand.style.display=DisplayStyle.None;top.Add(brand);
            objective=new Label("ЦЕЛЬ  /  Захватите территории · уничтожьте центры противника");objective.style.flexGrow=1;objective.style.minWidth=140;objective.style.fontSize=12;objective.style.maxWidth=340;objective.style.marginRight=20;objective.style.color=Ink;objective.style.whiteSpace=WhiteSpace.Normal;objective.style.display=DisplayStyle.None;top.Add(objective);
            creditsLabel=new Label();creditsLabel.style.fontSize=23;creditsLabel.style.unityFontStyleAndWeight=FontStyle.Bold;creditsLabel.style.color=Cyan;creditsLabel.style.marginRight=20;top.Add(creditsLabel);
            hudFocusButton=new Button(()=>ShowArmyComposition(true)){text="Армия",name="army-capacity"};StyleAction(hudFocusButton);top.Add(hudFocusButton);CreateArmyComposition();var quickRestart=Button("Заново",Restart);quickRestart.style.display=DisplayStyle.None;top.Add(quickRestart);hudLobbyButton=Button("В лобби",ReturnToLobby);hudLobbyButton.style.display=DisplayStyle.None;top.Add(hudLobbyButton);var quickQuit=Button("Выйти",Quit);quickQuit.style.display=DisplayStyle.None;top.Add(quickQuit);
            bottom=Panel();bottom.style.left=20;bottom.style.right=20;bottom.style.bottom=18;bottom.name="match-command-deck";bottom.style.minHeight=0;bottom.style.backgroundColor=Color.clear;bottom.style.paddingLeft=0;bottom.style.paddingRight=0;bottom.style.paddingTop=0;bottom.style.paddingBottom=0;bottom.pickingMode=PickingMode.Ignore;root.Add(bottom);
            hudRow=new VisualElement();hudRow.style.flexDirection=FlexDirection.Row;hudRow.style.alignItems=Align.FlexEnd;hudRow.pickingMode=PickingMode.Ignore;bottom.Add(hudRow);
            CreateMaps(hudRow);
            buildRegion=new VisualElement();buildRegion.style.width=220;buildRegion.style.display=DisplayStyle.None;hudRow.Add(buildRegion);
            siteLabel=new Label("Выберите свободную площадку");siteLabel.style.whiteSpace=WhiteSpace.Normal;buildRegion.Add(siteLabel);
            buildActions=new VisualElement();buildRegion.Add(buildActions);
            buildGauss=Button("Гаусс-башня",()=>BuildSelected(PlayableBuildingKind.GaussTower));buildActions.Add(buildGauss);
            buildRepairTower=Button("Ремонтная вышка",()=>BuildSelected(PlayableBuildingKind.RepairTower));buildActions.Add(buildRepairTower);
            buildTurret=Button("Пулемётная турель",()=>BuildSelected(PlayableBuildingKind.SentryTurret));buildActions.Add(buildTurret);
            buildWorkshop=Button("Экспериментальный цех",()=>BuildSelected(PlayableBuildingKind.ExperimentalWorkshop));buildActions.Add(buildWorkshop);
            buildHangar=Button("Ангар",()=>BuildSelected(PlayableBuildingKind.Hangar));buildActions.Add(buildHangar);
            buildFactory=Button("⬡ Фабрика",()=>BuildSelected(PlayableBuildingKind.Factory));buildActions.Add(buildFactory);
            buildRefinery=Button("⬡ Переработка",()=>BuildSelected(PlayableBuildingKind.Refinery));buildActions.Add(buildRefinery);
            buildScience=Button("Научный центр",()=>BuildSelected(PlayableBuildingKind.ScientificCenter));buildActions.Add(buildScience);
            buildCenter=Button("⬡ Построить",()=>{var site=view.Sites.FirstOrDefault(x=>x.Site.Id==selectedSite);if(site!=null)BuildSelected(site.Site.Kind);});buildActions.Add(buildCenter);
            cancelBuilding=Button("Отменить стройку",()=>Submit(PlayableCommandKind.CancelBuilding));buildActions.Add(cancelBuilding);
            armyRegion=new VisualElement();armyRegion.style.flexGrow=1;armyRegion.style.flexBasis=0;armyRegion.style.minWidth=380;armyRegion.style.marginLeft=14;StyleRegion(armyRegion);armyRegion.name="battle-context";hudRow.Add(armyRegion);
            selectionLabel=new Label("Выберите фабрику или юнита");selectionLabel.style.fontSize=18;selectionLabel.style.unityFontStyleAndWeight=FontStyle.Bold;selectionLabel.style.whiteSpace=WhiteSpace.Normal;selectionLabel.style.marginBottom=12;armyRegion.Add(selectionLabel);
            var productionActions=new VisualElement{name="production-actions"};productionActions.style.display=DisplayStyle.None;productionActions.style.flexDirection=FlexDirection.Row;armyRegion.Add(productionActions);
            hawkButton=Button("Ястреб · "+profile.HawkCreditCost,()=>Submit(PlayableCommandKind.QueueHawk,new[]{productionFactory}));productionActions.Add(hawkButton);
            skatButton=Button("Скат · "+profile.SkatCreditCost,()=>Submit(PlayableCommandKind.QueueSkat,new[]{productionFactory}));
            productionActions.Add(skatButton);
            leviathanButton=Button("Левиафан",()=>Submit(PlayableCommandKind.QueueLeviathan,new[]{productionFactory}));productionActions.Add(leviathanButton);
            iglaButton=Button("Игла",()=>Submit(PlayableCommandKind.QueueIgla,new[]{productionFactory}));productionActions.Add(iglaButton);
            shkvalButton=Button("Шквал · "+profile.ShkvalCreditCost,()=>Submit(PlayableCommandKind.QueueShkval,new[]{productionFactory}));productionActions.Add(shkvalButton);
            explorerButton=Button("Исследователь · "+profile.ExplorerCreditCost,()=>Submit(PlayableCommandKind.QueueExplorer,new[]{productionFactory}));productionActions.Add(explorerButton);
            tankButton=Button(OfflinePadWorldActions.VeprName+" · "+profile.TankCreditCost,()=>Submit(PlayableCommandKind.QueueTank,new[]{productionFactory}));productionActions.Add(tankButton);
            cerberusButton=Button("Цербер",()=>Submit(PlayableCommandKind.QueueCerberus,new[]{productionFactory}));productionActions.Add(cerberusButton);
            foreach(var action in new[]{iglaButton,cerberusButton,shkvalButton,explorerButton,tankButton}){action.style.flexGrow=1;action.style.flexBasis=0;action.style.height=46;action.style.fontSize=14;action.style.whiteSpace=WhiteSpace.Normal;action.style.unityTextAlign=TextAnchor.MiddleCenter;}
            progress=new ProgressBar{lowValue=0,highValue=100,title="Нет производства"};progress.style.height=22;armyRegion.Add(progress);
            StyleProgress(progress);
            queueLabel=new Label();armyRegion.Add(queueLabel);CreateProductionHud(armyRegion);CreateScienceHud(armyRegion);CreateSelectionRoster(armyRegion);armyRegion.Add(cancelBuilding);
            commandRegion=new VisualElement();commandRegion.style.width=220;commandRegion.style.marginLeft=14;commandRegion.style.display=DisplayStyle.None;hudRow.Add(commandRegion);
            keyboardHoldAction=Button("",()=>Submit(PlayableCommandKind.Hold));keyboardHoldAction.name="command-hold";commandRegion.Add(keyboardHoldAction);
            keyboardStopAction=Button("",()=>Submit(PlayableCommandKind.Stop));keyboardStopAction.name="command-stop";commandRegion.Add(keyboardStopAction);CreateBuildingLifecycleHud(commandRegion);
            keyboardCommandHint=new Label();keyboardCommandHint.style.whiteSpace=WhiteSpace.Normal;keyboardCommandHint.style.color=Muted;keyboardCommandHint.style.fontSize=13;keyboardCommandHint.style.marginTop=10;commandRegion.Add(keyboardCommandHint);armyRegion.Add(lifecycleLabel);CreateBattleRing();
            displayedAlternativeKeyboard = null;
            UpdateKeyboardCommandHints();
            noticeLabel=new Label();noticeLabel.style.marginTop=8;noticeLabel.style.fontSize=13;noticeLabel.style.whiteSpace=WhiteSpace.Normal;noticeLabel.style.backgroundColor=PanelColor;noticeLabel.style.color=new Color(.92f,.78f,.48f);bottom.Add(noticeLabel);
            modal=new VisualElement();modal.style.position=Position.Absolute;modal.style.left=0;modal.style.right=0;modal.style.top=0;modal.style.bottom=0;modal.style.backgroundColor=new Color(.015f,.035f,.045f,.54f);modal.style.alignItems=Align.Center;modal.style.justifyContent=Justify.Center;modal.style.display=DisplayStyle.None;root.Add(modal);
            modalCard=CreateMatchMenuCard("match-menu-card");modal.Add(modalCard);
            var modalEyebrow=Section("SPACEWARS  /  КОМАНДОВАНИЕ");modalEyebrow.name="match-menu-eyebrow";modalCard.Add(modalEyebrow);modalTitle=new Label();modalTitle.style.fontSize=34;modalTitle.style.unityFontStyleAndWeight=FontStyle.Bold;modalTitle.style.color=Ink;modalTitle.style.unityTextAlign=TextAnchor.MiddleLeft;modalTitle.style.marginTop=0;modalTitle.style.marginBottom=12;modalCard.Add(modalTitle);
            modalCaption=new Label("Бой приостановлен");modalCaption.style.unityTextAlign=TextAnchor.MiddleLeft;modalCaption.style.color=Muted;modalCaption.style.marginBottom=16;modalCaption.style.whiteSpace=WhiteSpace.Normal;modalCaption.style.display=DisplayStyle.None;modalCard.Add(modalCaption);
            resumeButton=Button("Продолжить",()=>Pause(false));modalCard.Add(resumeButton);
            provingStartButton=Button("Начать бой",StartProvingGround);provingStartButton.name="proving-start";provingStartButton.style.display=DisplayStyle.None;modalCard.Add(provingStartButton);
            modalRestartButton=Button("Начать заново",Restart);modalCard.Add(modalRestartButton);
            modalCard.Add(pauseSaveMatch=OrbitalTheme.Action("Сохранить матч",ShowSaveMatchSlots,"pause-save-match"));
            pauseSaveMatch.style.display=DisplayStyle.None;
            modalCard.Add(pauseSettings=OrbitalTheme.Action("Настройки",OpenPauseSettings,"pause-settings"));
            provingLabButton=Button("Выйти в лабораторию",ExitProvingGround);provingLabButton.name="proving-exit";provingLabButton.style.display=DisplayStyle.None;modalCard.Add(provingLabButton);
            modalCard.Add(pauseMain=OrbitalTheme.Action("В главное меню",ReturnToMainMenu,"pause-main"));
            modalExitButton=Button("Выйти",Quit);modalCard.Add(modalExitButton);modalLobbyButton=Button("В лобби",ReturnToLobby);modalLobbyButton.style.display=DisplayStyle.None;CreatePostMatchActions();CreateCampaignHud();
            foreach(var action in modalCard.Query<Button>().ToList())StyleMatchMenuAction(action);
            CreateDragFrame();
            root.RegisterCallback<GeometryChangedEvent>(_=>ApplyResponsiveHud());
            root.RegisterCallback<KeyDownEvent>(evt=>
            {
                if(evt.keyCode!=KeyCode.Escape||ResultsVisible)return;
                if(!ReturnFromResultOverview())
                {
                    if(replayPlayback==null||MenuOwnsInput)return;
                    SetReplayMenu(true);
                }
                evt.StopImmediatePropagation();
                root.focusController?.IgnoreEvent(evt);
            },TrickleDown.TrickleDown);
            root.RegisterCallback<KeyDownEvent>(evt=>
            {
                if(chatOpen||menuNavigation.Active||!SeatUsesKeyboard&&!MenuOwnsInput)return;
                if((evt.keyCode==KeyCode.Return||evt.keyCode==KeyCode.KeypadEnter)&&SpectatorHudHasChatPriority())
                {
                    evt.StopImmediatePropagation();
                    root.focusController.IgnoreEvent(evt);
                    return;
                }
                if(spectatorMode&&WorldCameraOwnsToolkit&&(evt.keyCode==KeyCode.Tab||evt.keyCode==KeyCode.Home||evt.keyCode==KeyCode.Space))
                {
                    evt.StopImmediatePropagation();
                    root.focusController.IgnoreEvent(evt);
                    return;
                }
                else if(ProvingPreparation&&!menuPaused)return;
                else if(evt.keyCode==KeyCode.F6)ToggleHudFocus();
                else if(evt.keyCode==KeyCode.Tab&&(ModalVisible()||root.focusController?.focusedElement is Button))MoveHudFocus(evt.shiftKey);
                else if((evt.keyCode==KeyCode.Return||evt.keyCode==KeyCode.KeypadEnter||evt.keyCode==KeyCode.Space)&&root.focusController?.focusedElement is Button focused&&HudActionVisible(focused)){menuNavigation.ActivateElement(focused);}
                else if(evt.keyCode==KeyCode.Escape&&ModalVisible())
                {
                    if(paused&&view?.Outcome==PlayableMatchOutcome.Playing)Pause(false);
                    else SyncModalFocus();
                }
                else return;
                evt.StopImmediatePropagation();
            });
            root.RegisterCallback<NavigationSubmitEvent>(evt=>
            {
                if((chatOpen||SpectatorHudHasChatPriority())&&
                    (Keyboard.current?.enterKey.isPressed==true||Keyboard.current?.numpadEnterKey.isPressed==true))
                    evt.StopImmediatePropagation();
            },TrickleDown.TrickleDown);
            CreateChatHud();
            root.Focus();
        }
        private static void StyleProgress(ProgressBar bar)
        {
            // Shared established HUD palette and height, not a new gameplay tunable.
            bar.style.height=22;
            bar.Q<VisualElement>(className:"unity-progress-bar__background").style.backgroundColor=new Color(.10f,.17f,.19f);
            bar.Q<VisualElement>(className:"unity-progress-bar__progress").style.backgroundColor=new Color(.10f,.39f,.38f);
            bar.Q<Label>().style.color=Color.white;
        }
        private VisualElement Panel(){var p=new VisualElement();p.style.position=Position.Absolute;p.style.backgroundColor=PanelColor;p.style.paddingLeft=16;p.style.paddingRight=16;p.style.paddingTop=10;p.style.paddingBottom=10;return p;}
        private Button Button(string text,Action action){var b=new Button(()=>{action();if(ModalVisible())SyncModalFocus();else root.Focus();}){text=text,focusable=true};StyleAction(b);return b;}
        private bool OverUi(Vector2 p){if(cameraView!=null&&!cameraView.pixelRect.Contains(p))return true;if(root?.panel==null)return false;var q=RuntimePanelUtils.ScreenToPanel(root.panel,new Vector2(p.x,Screen.height-p.y));return SharedMapClockAt(q)||orbitalOpen||OrbitalHudAtPanel(q)||ChatMessageAtPanel(q)||ProvingGroundOverUi(q)||(spectatorMode&&spectatorPanel!=null&&spectatorPanel.worldBound.Contains(q))||top.worldBound.Contains(q)||compactMap.parent.worldBound.Contains(q)||armyRegion.worldBound.Contains(q)||(armyComposition.style.display.value==DisplayStyle.Flex&&armyComposition.worldBound.Contains(q))||(battleRing.style.display.value==DisplayStyle.Flex&&battleRing.ContainsPanelPoint(q))||(ResultsVisible&&postMatch.Root.worldBound.Contains(q))||(modal.style.display==DisplayStyle.Flex&&modal.worldBound.Contains(q));}

        private void StartSession()
        {
            StartSessionCore(true);
            if (matchSetup == null || campaignConfiguration != null || LanMatch) return;
            ActivatePreparedLobbyMatch();
            Pause(false);
        }
        private void StartSessionCore(bool initializeLocal)=>StartSessionCore(initializeLocal,null);
        private void StartSessionCore(bool initializeLocal,Func<PlayableRuntime> restore){CloseChat();ResetSpectatorPresentation();gameplayAudio?.ResetAudio();keyboardGroups.Reset();ResetKeyboardCamera();ResetPostMatch();ClearArtilleryEffects();confirmSaleBuilding=0;menuPaused=paused=false;routeService?.Dispose();routeService=new UnityHostRouteService(routeLane);world.Clear();CloseMap();input?.ClearMode();foreach(var shell in shells.Values)Destroy(shell);shells.Clear();runtime=restore==null?CreateSessionRuntime(++generation):restore();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if(earlyScoutOutput!=null)earlyScoutProbe=runtime.EnableEarlyScoutPerformanceProbe();
#endif
            BindMatchLighting(true);if(matchSetup!=null)matchSetup=runtime.LobbyConfiguration;ResetChat();generation=runtime.Generation;sequence=runtime.HumanSequenceWatermark;noticeSequence=0;sharedRallyNotice=default;selection.Clear();selectedSite=selectedSlot=0;restarting=false;modalWasVisible=false;root.Focus();notice="";if(initializeLocal)ConfigureLocalPresentations();Record("start");}
        private void Select(Vector2 from,Vector2 to,bool shift) => SelectAt(from,to,shift,false);
        private void SelectAt(Vector2 from,Vector2 to,bool shift,bool sameType,bool mouse=true)
        {
            if(ProvingPreparation&&(provingUnit.HasValue||(to-from).magnitude<input.SelectionDragPixels&&world.PickHawk(cameraView,view,to,true)==0&&OpenProvingConstruction(Ground(to))))
            {
                if(provingUnit.HasValue)PlaceProvingGround(ProvingPlacementPoint(to));
                return;
            }
            if(ViewingField){InspectAsSpectator(Pick(to,false));return;}
            try{SelectCore(from,to,shift,sameType,mouse);}finally{SelectionMarkerEvent();}
        }
        private void SelectCore(Vector2 from,Vector2 to,bool shift,bool sameType,bool mouse)
        {
            if(view==null)return;runtime?.RecordHumanAction(LocalOwnerId);battleDismissed=false;battleRally=false;confirmSaleBuilding=0;root.Focus();selectedSite=selectedSlot=0;inspectionEntityId=0;bool box=(to-from).magnitude>profile.SelectionDragPixels;
            if(box)
            {
                var ids=BoxSelectionUnits(from,to).ToArray();
                if(!shift)selection.Clear();else selection.RemoveWhere(id=>!view.Entities.Any(e=>e.Id==id&&e.Owner==view.Owner));
                foreach(int id in ids)selection.Add(id);
            }
            else
            {
                int model=world.PickUnitModel(cameraView,view,to,true);
                int hit=model!=0?model:Pick(to,false);
                if(TryInspectForeign(hit))return;
                int id=model!=0?model:world.PickHawk(cameraView,view,to,true);
                if(id==0)
                {
                    var ray=cameraView.ScreenPointToRay(to);
                    var ground=GroundFromRay(ray,out double surfaceDistance);
                    var relay=PickVisibleRelay(ray,surfaceDistance);
                    if(relay!=null)
                    {
                        selection.Clear();selectedSite=relay.Id;
                        battleGestures.SetMode("buildingWheel");keyboardGroups.Observe(selection);
                        Record("relay="+selectedSite);return;
                    }
                    if(PickPad(ground)){keyboardGroups.Observe(selection);Record("site="+selectedSite+" slot="+selectedSlot);return;}
                    id=PickGround(to,true);
                    if(id==0 && hit==0)
                        id=world.PickNearbyOwnUnit(cameraView,view,to,
                            mousePaddingPixels:mouse?KeyboardProfile.mouseUnitPickPaddingPixels:(float?)null);
                }
                var unit=view.Entities.FirstOrDefault(e=>e.Id==id&&e.Owner==view.Owner&&e.Health>0);
                if(!shift||unit==null)selection.Clear();else selection.RemoveWhere(selected=>!view.Entities.Any(e=>e.Id==selected&&e.Owner==view.Owner));
                if(sameType&&unit!=null)
                {
                    primarySelection=0;
                    foreach(int member in world.VisibleOwnUnitsOfType(cameraView,view,unit.Kind))selection.Add(member);
                }
                else if(id!=0)selection.Add(id);
            }
            keyboardGroups.Observe(selection);
            Record("select screen="+to+" resolution="+Screen.width+"x"+Screen.height+" ground="+Ground(to).X+","+Ground(to).Z+" ids="+string.Join(",",selection));notice="";
        }
        private void UpdateConstructionPreview()
        {
            if(inLobby||preparing||restarting||quitting||paused||spectatorMode||orbitalOpen||mapOpen||MenuOwnsInput||input==null||cameraView==null){
                world.HidePadPreview();return;
            }
            var hoveredBuild = DesktopConsoleVisible ? desktopGrid.Hovered?.ConstructionPreview :
                battleRing?.style.display.value==DisplayStyle.Flex ? battleRing.HighlightedBuilding : null;
            if(hoveredBuild is PlayableBuildingKind kind){
                world.HoverConstructionAction(selectedSite,selectedSlot,kind,cameraView);return;
            }
            if(battleController && padCursorInitialized && !PadAuxiliaryWheel && battleGestures.Mode=="world" && MapAt(battleCursor)==0){
                world.HoverConstruction(padCursorGround,cameraView);return;
            }
            if(SeatUsesKeyboard&&input.TryWorldPointer(out var screen)&&cameraView.pixelRect.Contains(screen)&&MapAt(screen)==0)
                world.HoverConstruction(Ground(screen),cameraView);
            else world.HidePadPreview();
        }
        private int HoveredRangeTower()
        {
            if(!SeatUsesKeyboard||input==null||cameraView==null||view==null||MenuOwnsInput||
                !input.TryWorldPointer(out var point)||!cameraView.pixelRect.Contains(point)||MapAt(point)!=0)return 0;
            return Pick(point,false);
        }
        private int Pick(Vector2 point,bool onlyOwn)
        {
            int model=world.PickUnitModel(cameraView,view,point,onlyOwn);
            if(model!=0)return model;
            int hawk=world.PickHawk(cameraView,view,point,onlyOwn);
            return hawk!=0?hawk:PickGround(point,onlyOwn);
        }
        private int PickGround(Vector2 point,bool onlyOwn)
        {
            int picked=0;float best=float.MaxValue;
            foreach(var e in view.Entities)if(e.Kind!=PlayableEntityKind.Hawk&&(!onlyOwn||e.Owner==LocalOwner))
            {
                var shown = world.UnitPickPoint(e);
                var center=cameraView.WorldToScreenPoint(shown+Vector3.up*.5f);
                var rim=cameraView.WorldToScreenPoint(shown+Vector3.right*(float)(PlayableUnitRules.Radius(profile,e.Kind)*profile.TargetPickRadiusMultiplier)+Vector3.up*.5f);
                float d=Vector2.Distance(point,center);
                if(center.z>0&&d<Vector2.Distance(center,rim)&&d<best){best=d;picked=e.Id;}
            }
            foreach(var b in view.Buildings)if(b.Phase!=ConstructionPhase.Pending&&(!onlyOwn||b.Owner==LocalOwner))
            {
                var center=cameraView.WorldToScreenPoint(world.Point(b.Position)+Vector3.up);
                var rim=cameraView.WorldToScreenPoint(world.Point(b.Position)+Vector3.right*(float)profile.BuildingPickRadius+Vector3.up);
                float d=Vector2.Distance(point,center);
                if(center.z>0&&d<Vector2.Distance(center,rim)&&d<best){best=d;picked=b.Id;}
            }
            return picked;
        }
        private NavPoint Ground(Vector2 p)=>GroundFromRay(cameraView.ScreenPointToRay(p),out _);
        private NavPoint GroundFromRay(Ray ray,out double surfaceDistance)
            => GroundFromRay(ray,out surfaceDistance,out _);

        private NavPoint GroundFromRay(Ray ray,out double surfaceDistance,out NavLocation? location)
        {
            location=null;
            surfaceDistance=double.PositiveInfinity;
            if(profile.AuthoredMap==null){if(new Plane(Vector3.up,Vector3.zero).Raycast(ray,out float distance)){surfaceDistance=distance;var v=ray.GetPoint(distance);return new NavPoint(v.x,v.z);}}
            else
            {
                var terrain = profile.AuthoredMap;
                var supports = terrain is NereidaMap nereida ? nereida.VisibleSupports : terrain.Supports;
                NavPoint hit = default;
                foreach (var support in supports)
                {
                    var gradient = support.Gradient;
                    double denominator = ray.direction.y - gradient.X*ray.direction.x - gradient.Z*ray.direction.z;
                    if (System.Math.Abs(denominator) < 1e-9) continue;
                    double distance = (support.HeightAt(new NavPoint(ray.origin.x,ray.origin.z)) - ray.origin.y) / denominator;
                    if (distance < 0 || distance >= surfaceDistance) continue;
                    var at = ray.GetPoint((float)distance);
                    var point = new NavPoint(at.x,at.z);
                    if (!support.Contains(point)) continue;
                    var candidate = new NavLocation(point,support.SurfaceId);
                    if (terrain is ILayeredPlayableTerrain && !terrain.IsValidLocation(candidate,0)) continue;
                    surfaceDistance = distance;
                    hit = point;
                    if (terrain is ILayeredPlayableTerrain) location = candidate;
                }
                if (!double.IsInfinity(surfaceDistance)) return hit;
            }
            // Camera footprint and minimap panning require finite projection even outside support.
            if(new Plane(Vector3.up,Vector3.zero).Raycast(ray,out float fallback)){var v=ray.GetPoint(fallback);return new NavPoint(v.x,v.z);}
            return new NavPoint(double.NaN,double.NaN);
        }
        private void Order(Vector2 p,bool attackMode,bool append)
        {
            if(spectatorMode||matchSetup?.Spectator==true)return;
            var ray=cameraView.ScreenPointToRay(p);
            var target=GroundFromRay(ray,out double surfaceDistance,out var location);
            int id=attackMode?world.PickUnitModel(cameraView,view,p,false,true):0;
            if(id==0)id=Pick(p,false);
            bool enemy=view.Entities.Any(e=>e.Id==id&&IsOpponent(e.Owner))||view.Buildings.Any(b=>b.Id==id&&IsOpponent(b.Owner));
            if (profile.AuthoredMap is ILayeredPlayableTerrain && !location.HasValue && (id==0 || battleRally)) return;
            if(battleRally){CompleteRallyPlacement(target,battleController,location:location);return;}
            var selectedTurret=view.Buildings.FirstOrDefault(b=>TerritoryRules.ArmedDefense(b.Kind)&&b.Owner==LocalOwner&&selection.Contains(b.Id));
            if(selectedTurret!=null){if(enemy)Submit(PlayableCommandKind.Attack,new[]{selectedTurret.Id},target,id);return;}
            if (!attackMode && !append && id != 0 && selection.Count > 0 &&
                selection.All(selected => view.Entities.Any(e => e.Id == selected && e.Kind == PlayableEntityKind.Skat)) &&
                !selection.Contains(id) &&
                (view.Entities.Any(e => e.Id == id && !IsOpponent(e.Owner) && e.Health > 0 && PlayableUnitRules.HealthRatio(profile, e) < 1) ||
                 view.Buildings.Any(b => b.Id == id && !IsOpponent(b.Owner) && b.Phase == ConstructionPhase.Ready &&
                    b.Health > 0 && b.Health < TerritoryRules.MaximumHealth(profile, b))))
            {
                Submit(PlayableCommandKind.RepairTarget, null, target, id);
                return;
            }
            if(!attackMode&&id==0&&selection.Any(unit=>view.Entities.Any(e=>e.Id==unit&&e.Owner==LocalOwner))){
                var relay=world.PickRelay(view,ray,surfaceDistance);
                if(relay!=null){
                    Submit(PlayableCommandKind.Move,target:relay.Position,mode:append?PlayableOrderMode.Append:PlayableOrderMode.Replace,relaySiteId:relay.Id);
                    return;
                }
            }
            if(SelectedRallyProducer()!=null)Submit(PlayableCommandKind.SetRally,new[]{SelectedRallyProducer().Id},target,location:location);
            else if(!attackMode && view.Entities.Any(e=>e.Id==id&&!IsOpponent(e.Owner))) { if(!append)Submit(PlayableCommandKind.Follow,null,target,id); }
            else if(!enemy&&view.Buildings.Any(b=>b.Id==id&&!IsOpponent(b.Owner)))return;
            else Submit(enemy?PlayableCommandKind.Attack:attackMode?PlayableCommandKind.AttackMove:PlayableCommandKind.Move,null,target,enemy?id:0,mode:append?PlayableOrderMode.Append:PlayableOrderMode.Replace,location:location);
        }
        private bool CanSubmitHumanCommand()
            => !BotSeat && !ViewingField && (runtime != null || RemoteMatch) &&
                !paused && !restarting && !quitting && matchSetup?.Spectator != true;

        private void Submit(PlayableCommandKind kind,int[] ids=null,NavPoint target=default(NavPoint),int targetId=0,long productionOrderId=0,PlayableEntityKind unitKind=PlayableEntityKind.Tank,PlayableResearchKind researchKind=PlayableResearchKind.TankChassis,PlayableOrderMode mode=PlayableOrderMode.Replace,int relaySiteId=0,NavLocation? location=null)
        {
            if(!CanSubmitHumanCommand())return;
            if(inspectionEntityId!=0&&ids==null)return;
            ReconcileHumanOrders();
            var recipients=ids??selection.ToArray();
            if(recipients.Length==0&&(kind==PlayableCommandKind.Move||kind==PlayableCommandKind.AttackMove))return;
            var intent=new PlayableCommand(generation,0,LocalOwnerId,kind,recipients,target,targetId:targetId,productionOrderId:productionOrderId,unitKind:unitKind,researchKind:researchKind,mode:mode);
            if (location.HasValue) intent=intent.WithResolvedLocation(location.Value);
            QueueHumanIntent(intent,relaySiteId:relaySiteId);
        }
        private void QueueHumanIntent(PlayableCommand intent,Action<PlayableCommand,PlayableCommandSubmitResult> completed=null,int relaySiteId=0)
        {
            var owner=localCoordinator??this;
            owner.ReconcileHumanOrders();
            if(intent.Kind==PlayableCommandKind.Stop||intent.Kind==PlayableCommandKind.Hold){
                var destinations=new[]{new HumanMoveDestination.Group(intent.EntityIds,intent.Target)};
                bool knownRecipients=intent.EntityIds.Count>0&&intent.EntityIds.Distinct().Count()==intent.EntityIds.Count&&
                    intent.EntityIds.All(id=>view.Entities.Any(u=>u.Id==id&&u.Owner==LocalOwner&&u.Health>0));
                if(SendHumanDestinations(intent,destinations,completed)&&knownRecipients){
                    repeatOrders.CancelRecipients(intent);
                    foreach(var cancelled in owner.humanOrders.SupersedeWithStop(intent)){
                        owner.humanOrderSenders.Remove(cancelled);
                        if(owner.humanOrderCallbacks.Remove(cancelled,out var callback))
                            callback(cancelled,new PlayableCommandSubmitResult(PlayableCommandStatus.Cancelled));
                    }
                    orderInputPulse=orderMarkers.InputPulse(view,intent,Time.unscaledTimeAsDouble);
                    UpdateOrderMarkers(Array.Empty<PlayableCommandReceipt>());
                }
                return;
            }
            // All local seats share one FIFO, including non-spatial commands.
            // This also bounds projection to one job for this match, rather
            // than four simultaneous allocation-heavy floods on one runtime.
            if(orderMarkers.InputPulse(view,intent,Time.unscaledTimeAsDouble) is PlayableOrderInputPulse pulse){
                orderInputPulse=pulse;
                UpdateOrderMarkers(Array.Empty<PlayableCommandReceipt>());
            }
            string surface = intent.TargetLocation?.SurfaceId;
            if (surface == null && profile.AuthoredMap != null &&
                profile.AuthoredMap.TryLocate(intent.Target, 0, out var location))
                surface = location.SurfaceId;
            if (repeatOrders.IsRepeat(view, intent, relaySiteId, surface)) return;
            if(!owner.humanOrders.Enqueue(view.ActiveProfile??profile,view,intent,relaySiteId)){completed?.Invoke(intent,new PlayableCommandSubmitResult(PlayableCommandStatus.Overflow));notice="Не удалось отправить приказ: "+Friendly(PlayableCommandStatus.Overflow);return;}
            repeatOrders.Enqueued(intent, relaySiteId, surface);
            owner.humanOrderSenders.Add(intent,this);
            if(completed!=null)owner.humanOrderCallbacks.Add(intent,completed);owner.DrainHumanOrders();
        }
        private void ReconcileHumanOrders()
        {
            if(!ReferenceEquals(humanOrdersRuntime,runtime)||runtime==null&&!RemoteMatch||runtime?.IsStopRequested==true||restarting||quitting){repeatOrders.Clear();humanOrders.Cancel();humanOrderCallbacks.Clear();humanOrderSenders.Clear();humanOrdersRuntime=runtime;}
        }
        private void DrainHumanOrders()
        {
            if(localCoordinator!=null){localCoordinator.DrainHumanOrders();return;}
            ReconcileHumanOrders();if(runtime==null&&!RemoteMatch||runtime?.IsStopRequested==true||restarting||quitting||paused)return;
            try{while(humanOrders.TryTake(out var intent,out var destinations,out var relaySiteId)){
                humanOrderCallbacks.TryGetValue(intent,out var completed);humanOrderCallbacks.Remove(intent);
                var sender=humanOrderSenders[intent];humanOrderSenders.Remove(intent);
                sender.SendHumanDestinations(intent,destinations,completed,relaySiteId);
            }}catch(Exception error){humanOrderCallbacks.Clear();humanOrderSenders.Clear();humanOrders.Cancel();notice="Не удалось подготовить приказ";Debug.LogException(error);}
        }
        private bool SendHumanDestinations(PlayableCommand intent,HumanMoveDestination.Group[] destinations,Action<PlayableCommand,PlayableCommandSubmitResult> completed,int relaySiteId=0)
        {
            if(intent.Generation!=generation)return false;
            repeatOrders.ProjectionFinished(intent);
            if(destinations.Length==0){
                noticeSequence=0;notice="До вышки связи нет доступного пути в радиус захвата";
                return false;
            }
            bool accepted=false;
            var radioOrder = destinations.Length > 1 || relaySiteId != 0 ? new GameplayAudioPlayer.RadioOrder { Relay = relaySiteId != 0 } : null;
            foreach(var destination in destinations){
                var command=new PlayableCommand(generation,++sequence,LocalOwnerId,intent.Kind,destination.Entities,destination.Target,pad:intent.Pad,siteId:intent.SiteId,slotId:intent.SlotId,buildingKind:intent.BuildingKind,parentId:intent.ParentId,targetId:intent.TargetId,productionOrderId:intent.ProductionOrderId,unitKind:intent.UnitKind,researchKind:intent.ResearchKind,mode:intent.Mode);
                if (destination.Location.HasValue) command=command.WithResolvedLocation(destination.Location.Value);
                else if(intent.TargetLocation.HasValue && intent.Target.Equals(destination.Target))
                    command=command.WithResolvedLocation(intent.TargetLocation.Value);
                var result=RemoteMatch?LanGuest.Submit(command):runtime.TrySubmit(command);AudioCommand(command,result.Accepted,radioOrder);if(result.Accepted)orderMarkers.Submitted(view,command);
                if (result.Accepted) repeatOrders.Submitted(intent, command);
                if(result.Accepted && command.Kind==PlayableCommandKind.SetRally && world!=null){
                    world.RallySubmitted(command);
                    world.RenderRallyFlags(view,selection);
                }
                accepted|=result.Accepted;
                if(completed!=null){completed(command,result);continue;}
                if(intent.Mode!=PlayableOrderMode.Append||!result.Accepted){noticeSequence=sequence;notice=result.Accepted?"":"Не удалось отправить приказ: "+Friendly(result.Status);}
                Record(intent.Kind+" ids="+string.Join(",",destination.Entities)+" target="+destination.Target.X+","+destination.Target.Z+" order="+intent.ProductionOrderId+" admission="+result.Status);
            }
            return accepted;
        }
        private string Friendly(PlayableCommandStatus status){switch(status){case PlayableCommandStatus.Accepted:return "";case PlayableCommandStatus.Cancelled:return "";case PlayableCommandStatus.Applied:return "";case PlayableCommandStatus.InsufficientCredits:return "Недостаточно кредитов";case PlayableCommandStatus.OccupiedPad:return "Площадка занята";case PlayableCommandStatus.InvalidEntity:return "Недоступный объект для приказа";case PlayableCommandStatus.InvalidTarget:return "Недоступная цель";case PlayableCommandStatus.Overflow:return "Слишком много приказов, повторите";default:return "Приказ отклонён";}}
        private void Pause(bool value)
        {
            if (replayPlayback != null) { SetReplayMenu(value); return; }
            if (value && ReturnFromResultOverview()) return;
            // Presentation preparation registers seats before their HUDs are ready.
            if (value && (localCoordinator ?? this).preparing) return;
            if (LanMatch) { SetLanLocalMenu(value); return; }
            if (value) CloseOrbital();
            if (ProvingPreparation) { provingUnit = null; CloseProvingConstruction(); }
            if (localCoordinator != null) { localCoordinator.PauseFrom(this, value); return; }
            if (runtime == null || restarting || quitting ||
                (!value && matchSetup != null && !matchSetup.Spectator && localPresentations.Any(seat => !seat.SeatReady))) return;
            if (runtime.Result != null) { resultOverview = false; ShowPostMatch(); return; }
            confirmSaleBuilding = 0;
            finishConfirmation = false;
            if (finishMatch != null) finishMatch.text = "Завершить матч";
            menuPaused = value;
            paused = value || view?.Mission?.TutorialPauseHeld == true;
            BroadcastPause(value);
            if (!value) { CloseChildMenu(); menuNavigation?.SetScope(null); }
            runtime.RequestPause(value);
            input?.ClearMode();
            CloseMap();
            Record("pause=" + value);
        }
        private void Restart(){if(LanMatch)return;if(provingGround!=null){ResetProvingGround();return;}if(localCoordinator!=null){localCoordinator.Restart();return;}if(runtime==null||restarting||quitting)return;Record("restart requested");restarting=true;runtime.RequestStop();}
        private void Quit(){
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(qaDeadlinePath!=null){BeginQaFinish(routePerformanceStarted<0?"FAIL entry did not reach match":"route harness requested exit",routePerformanceStarted<0);return;}
#endif
            if(localCoordinator!=null){localCoordinator.Quit();return;}if(quitting)return;Record("exit requested");quitting=true;runtime?.RequestStop();}
        private void Pan(Vector2 axis){if(BotSeat)return;PanCameraManually(NativeCameraScrollSettings.Displacement(cameraView.transform,axis,NativeCameraScrollSettings.ArrowSpeed(profile.CameraPanSpeed),Time.unscaledDeltaTime));Record("camera pan");}
        private void Zoom(float delta){if(BotSeat)return;ZoomCameraManually(Mathf.Clamp(cameraView.orthographicSize-delta*(float)profile.CameraZoomSpeed,(float)profile.CameraMinZoom,provingGround!=null?Mathf.Max(keyboardHomeZoom,(float)profile.CameraMaxZoom):(float)profile.CameraMaxZoom));Record("camera zoom");}
        internal static bool DesktopQuitPressed(RuntimePlatform platform, Keyboard keyboard, InputEventPtr inputEvent)
        {
            if (!inputEvent.IsA<StateEvent>() && !inputEvent.IsA<DeltaStateEvent>()) return false;
            if (platform != RuntimePlatform.OSXPlayer && platform != RuntimePlatform.WindowsPlayer) return false;

            // onEvent sees the event before it replaces the previous device state.
            bool Held(Key key) => keyboard[key].ReadValueFromEvent(inputEvent, out var value)
                ? value > 0 : keyboard[key].isPressed;
            if (Held(Key.LeftShift) || Held(Key.RightShift) || Held(Key.LeftCtrl) || Held(Key.RightCtrl)) return false;

            bool command = Held(Key.LeftMeta) || Held(Key.RightMeta);
            bool alt = Held(Key.LeftAlt) || Held(Key.RightAlt);
            bool mac = platform == RuntimePlatform.OSXPlayer;
            if (mac ? !command || alt : !alt || command) return false;

            var trigger = mac ? keyboard.FindKeyOnCurrentKeyboardLayout("q") ?? keyboard.qKey : keyboard.f4Key;
            return !trigger.isPressed && trigger.ReadValueFromEvent(inputEvent, out var pressed) && pressed > 0;
        }

        private void ReadDesktopQuitShortcut(InputEventPtr inputEvent, InputDevice device)
        {
            if (localCoordinator == null && !waitingForReplayQuit && Application.isFocused && device is Keyboard keyboard &&
                DesktopQuitPressed(Application.platform, keyboard, inputEvent))
                desktopQuitRequested = true;
        }

        private void Update()
        {
            if (desktopQuitRequested)
            {
                desktopQuitRequested = false;
                // Use the ordinary quit hooks whether Unity or the OS received the shortcut.
                if (!waitingForReplayQuit)
                {
                    Application.Quit();
                    return;
                }
            }
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(ServiceQaCompletion())return;
#endif
            if(root==null||initializingMenu)return;
            long begin=System.Diagnostics.Stopwatch.GetTimestamp();
            routeServiceFrameMs=renderFrameMs=hudFrameMs=mapsFrameMs=audioFrameMs=0;
            // Diagnostic thresholds: discard startup's first five seconds and count >100ms frames.
            // These define evidence buckets, not gameplay or presentation tuning.
            if(Time.realtimeSinceStartup-started>=5){double ms=Time.unscaledDeltaTime*1000;maxSteadyFrameMs=Math.Max(maxSteadyFrameMs,ms);if(ms>100)longSteadyFrames++;}
            try{UpdateFrame();}
            finally{long audioStage=routeFrames==null?0:System.Diagnostics.Stopwatch.GetTimestamp();UpdateMusic();UpdateGameplayAudio();audioFrameMs=RouteStageElapsed(ref audioStage);lastMainUpdateMs=(System.Diagnostics.Stopwatch.GetTimestamp()-begin)*1000d/System.Diagnostics.Stopwatch.Frequency;maxMainUpdateMs=Math.Max(maxMainUpdateMs,lastMainUpdateMs);RecordRouteFrame();}
        }
        private void UpdateFrame()
        {
            try{UpdateFrameState();}
            finally
            {
                RefreshDeviceDiagnostics();
                SyncSystemCursor();
            }
        }

        private void RefreshDeviceDiagnostics()
        {
            if (localCoordinator != null) return;

            bool matchFieldVisible = view?.Outcome == PlayableMatchOutcome.Playing
                && !inLobby && !preparing && !restarting && !returningToLobby && !quitting
                && !menuPaused && childMenu == null && !ModalVisible() && !ResultsVisible && !resultOverview;
            OrbitalTheme.SetDeviceDiagnosticsVisible(panelRoot, matchFieldVisible);
        }

        private void UpdateFrameState()
        {
            if (playingReplay != null) { UpdateReplayPlayback(); return; }
            LogRuntimeFailure();
            TickMenuInput();PumpLan();UpdateLobby();
            PumpReplayDownloads();
            if(preparingPresentation){if(runtime!=null)ServiceRoutes();return;} // Host preparation still needs its route pump; presentation remains covered.
            if(lanReturnToRoom&&runtime?.IsStopped==true&&LocalReplayReady){CompleteLanHostReturn();return;}
            if(returningToLobby&&(runtime==null||runtime.IsStopped)&&LocalReplayReady){DisposeLocalChildren();ResetLocalViewport();ResetPostMatch();returningToLobby=false;runtime=null;view=null;world.Clear();selection.Clear();CloseMap();if(LanMatch){returningToMain=false;ShowLanCatalog();}else if(returningToMain){returningToMain=false;ShowMainMenu();}else ShowLobby();return;}
            if(inLobby&&!preparing){
                ClearIncomeMarkers();
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                if(resultEvidenceStage>=91)DriveResultUiEvidence();
#endif
                return;
            }
            if(runtime==null&&!RemoteMatch)return;
            if(runtime?.IsStopped==true){if(quitting){if(Runtime.OriginalGroupDiagnostics.Active){if(!routeService.StopDiagnosticWorker())return;Runtime.OriginalGroupDiagnostics.Save(Path.Combine(evidence,"original-group-disposition.bin"));Runtime.OriginalGroupDiagnostics.Stop();}if(Runtime.NavigationArrivalDiagnostics.Active){if(!routeService.StopDiagnosticWorker())return;Runtime.NavigationArrivalDiagnostics.Save(Path.Combine(evidence,"arrival-diagnostic.bin"));Record("arrival-diagnostic FLUSH dropped="+Runtime.NavigationArrivalDiagnostics.Dropped);Runtime.NavigationArrivalDiagnostics.Stop();}Flush();if(!waitingForReplayQuit)Application.Quit();return;}if(restarting&&LocalReplayReady)StartSession();}
            ReadPresentationFrame();var captured=ownerFrame;if(view==null)return;DrainHumanOrders();
            RefreshLocalKeyboardBinding();input.WorldInputEnabled=!BotSeat&&childMenu==null&&!inLobby&&!preparing&&!returningToLobby&&(SeatReady||spectatorMode)&&!menuPaused&&(!paused||ProvingPreparation)&&!restarting&&!quitting&&(view.Outcome==PlayableMatchOutcome.Playing||resultOverview)&&!ResultsVisible&&string.IsNullOrEmpty(view.Failure);input.CommandInputEnabled=input.WorldInputEnabled&&view.Outcome==PlayableMatchOutcome.Playing&&!view.OwnerEliminated&&!spectatorMode&&matchSetup?.Spectator!=true;
            input.InspectionInputEnabled=ViewingField;
            input.PlacementInputEnabled=ProvingPreparation&&provingUnit.HasValue;
            RebindPresentation();
            long phase=routeFrames==null?0:System.Diagnostics.Stopwatch.GetTimestamp();
            using(RouteServiceMarker.Auto())if(runtime!=null)ServiceRoutes();routeServiceFrameMs=RouteStageElapsed(ref phase);
            using(RenderMarker.Auto())Render();renderFrameMs=RouteStageElapsed(ref phase);
            using(HudMarker.Auto())UpdateHud();hudFrameMs=RouteStageElapsed(ref phase);
            using(MapsMarker.Auto())UpdateMaps();mapsFrameMs=RouteStageElapsed(ref phase);
            UpdateLifecycleMarkers();UpdateIncomeMarkers();UpdateTeamSignalPresentation();UpdateScanPresentation();UpdateMatchNotifications();PollBattleController();UpdateKeyboardPresentation();UpdateBotCamera();
            var allReceipts=RemoteMatch?LanGuest.DrainReceipts():runtime.DrainReceipts().ToArray();var markerReceipts=allReceipts.Where(r=>r.OwnerId==LocalOwnerId).ToArray();foreach(var receipt in markerReceipts){if(receipt.Sequence>=noticeSequence&&sharedRallyNotice!=(generation,receipt.Sequence)&&!(receipt.Status==PlayableCommandStatus.Applied&&receipt.Message==null)){noticeSequence=receipt.Sequence;notice=receipt.Message is PlayableUnitRules.WorkshopRequirement or PlayableUnitRules.WorkshopUnitLimitMessage
                ?receipt.Message:Friendly(receipt.Status);}Record("receipt "+receipt.Sequence+" "+receipt.Status+" latency_ms="+receipt.LatencyMilliseconds);}
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(lanEvidence!=null)
                foreach(var receipt in markerReceipts)
                    if(receipt.Status==PlayableCommandStatus.Applied)lanLastAppliedReceipt=receipt.AppliedTick;
#endif
            ObserveScanReceipts(markerReceipts);UpdateOrderMarkers(markerReceipts);if(orbitalOpen)orbitalModal.BringToFront();PresentLocalChildren(captured,allReceipts);foreach(var receipt in allReceipts)gameplayAudio?.Receipt(receipt,generation);
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            DriveResponsiveUiEvidence();
            DriveResultUiEvidence();
            DrivePrototypeResearchEvidence();
            DriveStyleASceneEvidence();
            DriveRoutePerformanceEvidence();DriveEarlyScoutEvidence();
#endif
            if(view.Tick!=lastTick){lastTick=view.Tick;metrics?.WriteLine(string.Join(",",(Time.realtimeSinceStartup-started).ToString("F3",System.Globalization.CultureInfo.InvariantCulture),generation,view.Tick,view.Metrics.TickCpuMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture),view.Metrics.TickIntervalMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture),view.Metrics.CommandLatencyMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture),view.Metrics.CommandBacklog,runtime.Requests.Count,runtime.Answers.Count,Time.unscaledDeltaTime*1000,view.Entities.Count,view.Credits,paused,view.Outcome,view.Metrics.Errors,GC.GetTotalMemory(false),view.Metrics.NavigationPending,view.Metrics.MissedDeadlines,view.Metrics.MaximumTickCpu,lastMainUpdateMs,maxMainUpdateMs,maxSteadyFrameMs,longSteadyFrames,GC.CollectionCount(0),Time.frameCount,view.Buildings.Count,view.Buildings.Count(b=>b.Phase==ConstructionPhase.Pending),view.Buildings.Count(b=>b.Kind==PlayableBuildingKind.Outpost&&b.Phase==ConstructionPhase.Ready),view.Buildings.Count(b=>b.Kind==PlayableBuildingKind.Mine&&b.Phase==ConstructionPhase.Ready),view.IncomePerSecond,world.Fog.TargetBuilds,world.Fog.Uploads,world.Fog.ScannedFrames,mapTerrain.Uploads,world.MemoryCount,view.Buildings.Count(b=>b.Owner==LocalOwner&&b.Kind==PlayableBuildingKind.ScientificCenter&&b.Phase==ConstructionPhase.Ready&&b.PrivateState?.Lifecycle?.Selling!=true),view.Buildings.Count(b=>b.PrivateState?.Upgrade?.Active==true),view.Buildings.Count(b=>b.Owner==LocalOwner&&b.RefineryUpgraded)));if(view.Tick%30==0)Flush();}
        }
        // Consume the authority's immutable failure on the Unity thread, before a
        // restart or return-to-lobby can replace the failed runtime.
        private void LogRuntimeFailure()
        {
            var failed=runtime;var snapshot=failed?.Latest;
            if(snapshot==null||string.IsNullOrEmpty(snapshot.Failure)||loggedFailureGeneration==snapshot.Generation)return;
            loggedFailureGeneration=snapshot.Generation;
            Debug.LogError("[Spacewars simulation failure] generation="+snapshot.Generation+" seed="+snapshot.Seed+" tick="+snapshot.Tick+" map="+snapshot.ActiveProfile?.AuthoredMap?.Id+"\n"+snapshot.Failure);
        }
        private void RecordRouteFrame()
        {
            if(routeFrames==null||runtime==null||view==null)return;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(qaFinishing)return;
#endif
            var host=routeService?.CertifiedPublication;var counters=host?.Counters;
            int motionActor=0;NavPoint authorityPosition=default;Vector3 displayPosition=default;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(routePerformanceActor>0&&world.Actors.TryGetValue(routePerformanceActor,out var motionModel)){
                for(int i=0;i<view.Entities.Count;i++)if(view.Entities[i].Id==routePerformanceActor){
                    motionActor=routePerformanceActor;authorityPosition=view.Entities[i].Position;displayPosition=motionModel.Root.position;break;
                }
            }
#endif
            var sample=new NativeRouteFrameSample{
                Elapsed=Time.realtimeSinceStartup-started,Frame=Time.frameCount,Generation=view.Generation,Tick=view.Tick,Sequence=view.Sequence,
                FrameMs=Time.unscaledDeltaTime*1000,UpdateMs=lastMainUpdateMs,RouteServiceMs=routeServiceFrameMs,RenderMs=renderFrameMs,HudMs=hudFrameMs,MapsMs=mapsFrameMs,AudioMs=audioFrameMs,Units=runtime.DiagnosticGlobalUnits,Buildings=runtime.DiagnosticGlobalBuildings,
                BarrierPolls=runtime.BarrierPolls,Reuses=runtime.BarrierPayloadReuses,Builds=runtime.BarrierPayloadPublications,Pumps=host?.Pumps??0,
                PrepareMs=host?.PreparationElapsedMilliseconds??0,ProviderMs=host?.ProviderElapsedMilliseconds??0,SolveMs=host?.SolveElapsedMilliseconds??0,
                ProjectionMs=host?.ProjectionElapsedMilliseconds??0,TransportWaitMs=host?.TransportWaitMilliseconds??0,TransportHoldMs=host?.TransportHoldMilliseconds??0,
                PublishMs=runtime.PayloadBuildElapsedMilliseconds,Pending=counters?.PendingSubscriptions??0,Ready=counters?.ReadyResults??0,
                QueueAge=counters?.PeakQueueAge??0,Retained=host?.RetainedBytes??0,PeakRetained=host?.PeakRetainedBytes??0,
                MotionActor=motionActor,AuthorityX=authorityPosition.X,AuthorityZ=authorityPosition.Z,DisplayX=displayPosition.x,DisplayY=displayPosition.y,DisplayZ=displayPosition.z,
                Heap=GC.GetTotalMemory(false),GC0=GC.CollectionCount(0),MainAllocated=GC.GetAllocatedBytesForCurrentThread(),WorkerAllocated=host?.AllocatedBytes??0};
            preciseFrames?.Read(ref sample);routeFrames.TryWrite(sample);
        }
        private void ServiceRoutes()=>routeService.Service(runtime,profile.NavigationRequestsPerFrame);
        private readonly LanMotionPlayback networkMotion = new LanMotionPlayback();
        private readonly PlayableUnitMotion unitMotion=new PlayableUnitMotion();
        private readonly TankShotIndex tankShots = new TankShotIndex();
        private readonly HashSet<int> renderedAlive=new HashSet<int>();
        private readonly List<int> renderedRemoved=new List<int>();
        private UnitOcclusionView occlusionView;
        private void Render()
        {
            RefreshDragSelection();
            using var measuredPresentation=PerformanceProfile.Measure(ProfileStage.Presentation);
            using(PerformanceProfile.Measure(ProfileStage.WorldAnimation))
                world.UpdateMatchAnimation(view,replayPlayback != null ? null : spectatorMode?spectatorFrame?.AgeSeconds:ownerFrame?.AgeSeconds,spectatorMode?spectatorRate:1,spectatorMode&&!spectatorPerspective.HasValue);
            using(PerformanceProfile.Measure(ProfileStage.WorldFog))using(FogMarker.Auto())
            {
                if(spectatorMode&&!spectatorPerspective.HasValue)world.Fog.ShowPublic();
                else world.Fog.Update(view.Vision,Time.unscaledDeltaTime,LocalFogRasterSource());
            }
            using(PerformanceProfile.Measure(ProfileStage.WorldMemories))world.RenderMemories(view,cameraView);using(PerformanceProfile.Measure(ProfileStage.WorldSites))world.RenderSites(view,cameraView);
            double poseTime = Time.realtimeSinceStartupAsDouble;
            bool network = RemoteMatch && !spectatorMode;
            world.UseDisplayedUnitPositions = network;
            bool freezeMotion = paused || preparing || restarting || inLobby || view.Paused ||
                view.Status != RuntimeStatus.Running || view.Outcome != PlayableMatchOutcome.Playing;
            using (PerformanceProfile.Measure(ProfileStage.UnitMotion))
            {
                if (network)
                    networkMotion.Advance(LanGuest.Frames.First(row => row.OwnerId == view.OwnerId), poseTime, freezeMotion);
                else if (replayPlayback == null)
                    unitMotion.BeginFrame(view,freezeMotion,spectatorMode?spectatorRate:1,spectatorMode?spectatorFrame?.PreviousPerspective(spectatorPerspective):ownerFrame?.PreviousView(LocalOwnerId),spectatorMode?(spectatorFrame?.AgeSeconds??0):(ownerFrame?.AgeSeconds??0));
            }
            var healthView = new PlayableWorld.HealthBarView(cameraView);
            if (!occlusionView || occlusionView.gameObject != cameraView.gameObject)
                occlusionView = cameraView.GetComponent<UnitOcclusionView>() ?? cameraView.gameObject.AddComponent<UnitOcclusionView>();
            occlusionView.Owners = 0;
            var alive=renderedAlive;alive.Clear();
            using(PerformanceProfile.Measure(ProfileStage.WorldUnits))
            foreach(var e in view.Entities)
            {
                alive.Add(e.Id);
                if(!world.Actors.TryGetValue(e.Id,out var a))a=world.Tank(e.Id,e.Owner==LocalOwner,e.Kind);
                world.UpdateResearchModel(a,e);
                var pose = replayPlayback != null ? ReplayPose(e) : network ? networkMotion.Sample(e) : unitMotion.Sample(e, poseTime);
                if(a.TankMechanism)a.TankMechanism.DriveWithShotIndex(pose,view,e.Id,tankShots);
                world.ApplyUnitPose(a,e.Kind,pose);
                bool selected=DisplayedSelection(e.Id);
                a.Selection.SetActive(selected);
                if(matchSetup!=null||campaignConfiguration!=null||provingGround!=null)PlayableWorld.PaintOwner(a,MatchPaint(e.Owner));
                PlayableWorld.UpdateHealth(a,healthView,(float)PlayableUnitRules.HealthRatio(profile,e),selected);
                world.UpdateAircraft(a,e,view,selected,pose);
                world.AimExplorer(a,e);
                world.SelectExplorerRocketDetail(a);
                world.UpdateReinforcement(a,e);
                world.UpdateStasis(a,e);
                occlusionView.Include(a, (int)e.Owner, MatchPaint(e.Owner));
            }
            using(PerformanceProfile.Measure(ProfileStage.WorldBuildings))foreach(var b in view.Buildings){alive.Add(b.Id);if(b.Phase==ConstructionPhase.Pending)continue;if(!world.Actors.TryGetValue(b.Id,out var a))a=world.Building(b.Id,b.Kind.ToString(),b.Owner==LocalOwner,b.ModelUpgraded);world.UpdateRefineryModel(a,b,view.Tick);world.UpdateFactoryModel(a,b,view);a.Root.position=world.Point(b.Position);a.Root.rotation=Quaternion.Euler(0,-(float)b.Heading*Mathf.Rad2Deg,0);world.FaceBuilding(a,cameraView);a.Root.localScale=new Vector3(1,(float)BuildingCombatGeometry.ConstructionHeight(b.Progress),1);a.Sentry?.Drive(b,view,profile);a.Gauss?.Drive(b,profile,cameraView);a.Healing?.Drive(b,view,profile,cameraView,world.Actors,spectator:spectatorMode);a.Selection.SetActive(DisplayedSelection(b.Id));if(matchSetup!=null||campaignConfiguration!=null||provingGround!=null)PlayableWorld.PaintOwner(a,MatchPaint(b.Owner));double max=TerritoryRules.MaximumHealth(profile,b);world.UpdateBuildingHealth(a,b,healthView,(float)(b.Health/max));}
            using(PerformanceProfile.Measure(ProfileStage.WorldBuildings))foreach(var hangar in view.Buildings.Where(b=>b.Kind==PlayableBuildingKind.Hangar))if(world.Actors.TryGetValue(hangar.Id,out var hangarActor))world.UpdateHangar(hangarActor,hangar,view.Tick);
            using(PerformanceProfile.Measure(ProfileStage.WorldContacts))RenderDirectContacts();using(PerformanceProfile.Measure(ProfileStage.WorldDestruction))world.RenderBuildingDestructions(view);
            using(PerformanceProfile.Measure(ProfileStage.WorldWrecks))world.RenderUnitWrecks(view);
            using(PerformanceProfile.Measure(ProfileStage.WorldRemoval)){
                renderedRemoved.Clear();foreach(var id in world.Actors.Keys)if(!alive.Contains(id))renderedRemoved.Add(id);
                foreach(var id in renderedRemoved){world.Remove(id);selection.Remove(id);}
            }
            using(PerformanceProfile.Measure(ProfileStage.WorldRemoval))unitMotion.KeepVisible(alive);
            using(PerformanceProfile.Measure(ProfileStage.WorldWrecks))world.RenderMines(view,cameraView);world.RenderAbilityEffects(view,cameraView);world.SelectEnvironmentDetail(cameraView);
            using(PerformanceProfile.Measure(ProfileStage.WorldTrails))
            {
                bool shareTrails=SharesLocalTrailMeshes;
                world.RenderGroundTrails(view,cameraView,shareTrails,shareTrails?LocalTrailMeshSource():null);
            }
            UpdateConstructionPreview();
            world.RenderTowerRange(view,selection,primarySelection,!inLobby&&!preparing&&!restarting&&!quitting,relaySiteId:selectedSite,hovered:HoveredRangeTower());
            using(PerformanceProfile.Measure(ProfileStage.WorldRally))world.RenderRallyFlags(view,selection,matchSetup?.Spectator==true);
            using(PerformanceProfile.Measure(ProfileStage.WorldProjectiles))RenderProjectiles();
        }
        private bool observerIdleHudInitialized;
        private long observerIdleHudGeneration=-1;
        private PlayableOwner observerIdleHudOwner;
        private void UpdateKeyboardCommandHints()
        {
            bool alternative = PlayableKeyboardLayout.IsAlternative;
            if (displayedAlternativeKeyboard == alternative) return;
            displayedAlternativeKeyboard = alternative;
            var layout = alternative ? PlayableKeyboardLayout.Alternative : PlayableKeyboardLayout.Classic;
            keyboardHoldAction.text = $"HOLD · {layout.Hold}";
            keyboardStopAction.text = $"Стоп · {layout.Stop}";
            keyboardCommandHint.text = $"ПКМ — приказ\n{layout.Attack} — атаковать\nF6 — выбрать действие";
        }

        private void UpdateHud()
        {
            using var measure=PerformanceProfile.Measure(ProfileStage.BattleHud);
            UpdateChatHud();
            UpdateDominationFlag();
            ValidateInspection();
            // Read-only observers without an inspected entity have no production,
            // research, site action or command panels to project. Initialize their
            // hidden state through the full path, and refresh it on every transition.
            bool idleObserver=spectatorMode&&matchSetup?.Spectator==true&&inspectionEntityId==0&&!inLobby&&!preparing&&!menuPaused&&!paused&&!restarting&&view.Outcome==PlayableMatchOutcome.Playing&&string.IsNullOrEmpty(view.Failure)&&runtime?.Result==null;
            bool reuseObserver=idleObserver&&observerIdleHudInitialized&&observerIdleHudGeneration==view.Generation&&observerIdleHudOwner==view.Owner;
            observerIdleHudInitialized=idleObserver;observerIdleHudGeneration=view.Generation;observerIdleHudOwner=view.Owner;
            if(reuseObserver){
                creditsLabel.text=view.Credits+" <color=#A9BCC3>+"+view.IncomePerSecond.ToString("0.#")+"/с</color>";
                var population=view.Population;hudFocusButton.text=""+(population==null?view.Entities.Count(e=>e.Owner==view.Owner).ToString():population.Living+" / "+population.Capacity);
                PackResourceRow();UpdateResponsiveVisibility();UpdateSpectatorHud();return;
            }
            bool spectator=spectatorMode||matchSetup?.Spectator==true;
            if(spectator)objective.text="ЗРИТЕЛЬ";
            else if(matchSetup?.Foundry==true)objective.text="ЧЁРНАЯ ПЛАВИЛЬНЯ · A1–A3 против B1–B3";else if(matchSetup!=null)objective.text=matchSetup.MatchHumanName+" · Команда "+matchSetup.HumanTeam+"  /  "+matchSetup.MatchAiName+" · Команда "+matchSetup.AiTeam;
            UpdateProvingGroundUi();creditsLabel.style.display=provingGround==null?DisplayStyle.Flex:DisplayStyle.None;
            creditsLabel.text=view.Credits+" <color=#A9BCC3>+"+view.IncomePerSecond.ToString("0.#")+"/с</color>";
            UpdateSiteHud();
            var factory=view.Buildings.FirstOrDefault(b=>(ViewingField?b.Id==inspectionEntityId:selection.Contains(b.Id)&&b.Owner==LocalOwner)&&
                PlayableUnitRules.Producer(b.Kind));
            var building=view.Buildings.FirstOrDefault(b=>ViewingField?b.Id==inspectionEntityId:selection.Contains(b.Id));
            tankButton.SetEnabled(factory!=null&&factory.Progress>=1&&factory.PrivateState?.Lifecycle?.Selling!=true&&view.Outcome==PlayableMatchOutcome.Playing&&!paused);
            selectionLabel.text=building!=null?BuildingDisplayName(building)+" · HP "+building.Health:selection.Count==0?"Ничего не выбрано":"ЮНИТЫ · "+selection.Count+(view.Entities.Any(e=>selection.Contains(e.Id)&&e.Held)?" · HOLD":"");
            double value=building!=null&&building.Progress<1?building.Progress:factory?.ProductionProgress??0;
            var activeOrder=factory?.PrivateState?.Orders.FirstOrDefault(order=>order.Active);
            string productionTitle=activeOrder==null?"Производство":activeOrder.IsUpgrade?"Улучшение":UnitName(activeOrder.Kind);
            progress.value=(float)Math.Min(100,value*100);progress.title=building!=null&&building.Phase==ConstructionPhase.Pending?(building.BlockedReason??"Ожидает начала"):building!=null&&building.Progress<1?"Строительство · "+(int)(value*100)+"%":factory!=null&&factory.QueueCount>0?productionTitle+" · "+(int)Math.Min(100,value*100)+"%":"Нет активного производства";
            progress.style.display=building!=null&&(building.Progress<1||factory!=null)?DisplayStyle.Flex:DisplayStyle.None;
            UpdateProductionHud(factory);UpdateBuildingLifecycleHud(building);UpdateScienceHud(building);
            bool hasUnits=!ViewingField&&view.Entities.Any(e=>selection.Contains(e.Id)),hasBuilding=!ViewingField&&building?.PrivateState!=null;
            UpdateKeyboardCommandHints();
            UpdateRallyCommandHints();
            keyboardHoldAction.style.display=keyboardStopAction.style.display=hasUnits?DisplayStyle.Flex:DisplayStyle.None;
            sellBuilding.style.display=repairBuilding.style.display=lifecycleLabel.style.display=hasBuilding?DisplayStyle.Flex:DisplayStyle.None;
            commandRegion.style.display=DisplayStyle.None;
            UpdateBattleHud(building);
            noticeLabel.text=notice;modal.style.display=(!campaignTutorialShowing||menuPaused)&&childMenu==null&&LocalMenuVisible&&(menuPaused&&CurrentMatchResult==null||view.Outcome!=PlayableMatchOutcome.Playing&&(campaignConfiguration!=null||CurrentMatchResult==null)||restarting||!string.IsNullOrEmpty(view.Failure))?DisplayStyle.Flex:DisplayStyle.None;
            pauseSettings.style.display=view.Outcome==PlayableMatchOutcome.Playing&&!restarting?DisplayStyle.Flex:DisplayStyle.None;pauseMain.style.display=campaignConfiguration!=null?DisplayStyle.Flex:DisplayStyle.None;
            modalExitButton.style.display=view.Outcome==PlayableMatchOutcome.Playing?DisplayStyle.None:DisplayStyle.Flex;
            if(pauseSaveMatch!=null)pauseSaveMatch.style.display=CanSaveLocalMatch?DisplayStyle.Flex:DisplayStyle.None;
            resumeButton.style.display=view.Outcome==PlayableMatchOutcome.Playing&&!restarting?DisplayStyle.Flex:DisplayStyle.None;
            bool plainPause=menuPaused&&view.Outcome==PlayableMatchOutcome.Playing&&!restarting&&string.IsNullOrEmpty(view.Failure);
            modalCard.Q("match-menu-eyebrow").style.display=plainPause?DisplayStyle.None:DisplayStyle.Flex;
            modalCaption.style.display=plainPause?DisplayStyle.None:DisplayStyle.Flex;modalTitle.style.marginBottom=plainPause?20:8;
            modalTitle.text=!string.IsNullOrEmpty(view.Failure)?"ОШИБКА СИМУЛЯЦИИ":restarting?"НОВЫЙ БОЙ…":view.Outcome==PlayableMatchOutcome.PlayerWon||view.Outcome==PlayableMatchOutcome.TeamWon?"ПОБЕДА":view.Outcome==PlayableMatchOutcome.PlayerLost?(campaignConfiguration!=null?"АРМИЯ ПОТЕРЯНА":"ЦЕНТРЫ ПОТЕРЯНЫ"):"Пауза";
            modalCaption.text=plainPause?"":(!string.IsNullOrEmpty(view.Failure)?"Матч остановлен":restarting?"Подготовка нового матча":view.Outcome==PlayableMatchOutcome.PlayerWon?"Противник побеждён":view.Outcome==PlayableMatchOutcome.PlayerLost?(campaignConfiguration!=null?"Вся боевая армия уничтожена":"Ваши центры уничтожены"):"Бой приостановлен");modalCaption.style.whiteSpace=WhiteSpace.Normal;
            if(!plainPause&&matchSetup!=null)modalCaption.text+="\n"+matchSetup.MatchHumanName+"  /  "+matchSetup.MatchAiName;
            modalTitle.style.color=!string.IsNullOrEmpty(view.Failure)||view.Outcome==PlayableMatchOutcome.PlayerLost?Danger:view.Outcome==PlayableMatchOutcome.PlayerWon?Cyan:Ink;
            UpdateProvingMenu();
            if(menuPaused&&provingGround!=null)modal.BringToFront();
            UpdateLanPauseText();
            if(!lanResumeCatalog&&!lanSignalMap)SyncModalFocus();
            UpdatePostMatch();
            if(provingGround!=null||RemoteMatch)finishMatch.style.display=DisplayStyle.None;
            UpdateResponsiveVisibility();UpdateCampaignHud();
            if(spectator)
            {
                objective.style.display=DisplayStyle.None;creditsLabel.style.display=spectatorPerspective.HasValue?DisplayStyle.Flex:DisplayStyle.None;hudFocusButton.style.display=DisplayStyle.Flex;
                armyComposition.style.display=buildRegion.style.display=commandRegion.style.display=DisplayStyle.None;armyRegion.style.display=inspectionEntityId!=0?DisplayStyle.Flex:DisplayStyle.None;battleRing.style.display=DisplayStyle.None;
                noticeLabel.text="";noticeLabel.style.display=DisplayStyle.None;
                UpdateSpectatorHud();
            }
            else UpdateSpectatorHud();
            RefreshTacticalTeam();
        }
        private void Record(string message){
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(qaDeadlinePath!=null&&message.Contains(" FAIL "))qaFailed=true;
#endif
            actions?.WriteLine((Time.realtimeSinceStartup-started).ToString("F3")+" generation="+generation+" tick="+(view?.Tick??0)+" "+message);actions?.Flush();}
        private void Flush(){metrics?.Flush();actions?.Flush();}
        private void OnApplicationQuit(){ObserveGuestReplay(leaving: true);runtime?.RequestStop();FinishReplayWritesOnQuit();
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(sixPlayerMotion!=null)FlushSixPlayerMotion();
#endif
            Flush();}
        private void OnDestroy(){
            InputSystem.onEvent -= ReadDesktopQuitShortcut;
            Application.wantsToQuit -= WaitForReplayBeforeQuit;
            if(matrixMaterial)Destroy(matrixMaterial);
            if(matrixContactMaterial)Destroy(matrixContactMaterial);
            CloseReplayReader();
            ReleaseReplayLibraryUi();
            replayDownloadLifetime.Cancel();
            replayDownloadLifetime.Dispose();
            lanReplays?.Dispose();
            foreach (var match in backgroundMatches)
            {
                match.Runtime.RequestStop();
                match.Host.Dispose();
                match.Routes.Dispose();
            }
            backgroundMatches.Clear();
            if(localCoordinator==null)runtime?.RequestStop();
            EndAtmosphere();humanOrders.Cancel();humanOrderCallbacks.Clear();humanOrderSenders.Clear();battleCursorVisual?.RemoveFromHierarchy();StopAllCoroutines();SetSystemCursorHidden(false);if(startupLoadingHost)Destroy(startupLoadingHost);if(startupLoadingPanel)Destroy(startupLoadingPanel);DisposeLocalChildren();if(ownedPanelSettings)Destroy(ownedPanelSettings);if(localCoordinator!=null){runtime=null;root?.RemoveFromHierarchy();}if(cameraView!=null)Destroy(cameraView.gameObject);if(padWhiteArrow)Destroy(padWhiteArrow);if(padRedArrow)Destroy(padRedArrow);commandCursor?.Dispose();menuNavigation?.Dispose();DisposeLanConnections();if(nativeMainMenu!=null)Destroy(nativeMainMenu.gameObject);ClearArtilleryEffects();if(artilleryTransparent)Destroy(artilleryTransparent);projectileVisuals.Dispose();if(lobbyTerrain)Destroy(lobbyTerrain);mapTerrain?.Dispose();tacticalFog?.Dispose();tacticalTerrain?.Dispose();world?.Dispose();routeService?.Dispose();routeFrames?.Dispose();preciseFrames?.Dispose();metrics?.Dispose();actions?.Dispose();}
    }
}
