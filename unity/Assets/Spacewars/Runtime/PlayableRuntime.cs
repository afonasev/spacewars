using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    // Sole background authority. Transport capacity is a technical memory bound, not an army cap.
    public sealed partial class PlayableRuntime : IDisposable
    {
        public const int MaxOutstandingCommands=256;
        private const double TickSeconds=1d/30d;
        private sealed class Pending { public PlayableCommand Command; public double Submitted; public bool DuringPause; }
        private readonly object gate=new object();
        private readonly Queue<Pending> inbox=new Queue<Pending>();
        private readonly Queue<PlayableCommandReceipt> receipts=new Queue<PlayableCommandReceipt>();
        private readonly List<PlayableCommandReceipt> receiptHistory=new List<PlayableCommandReceipt>();
        private readonly AutoResetEvent wake=new AutoResetEvent(false);
        private readonly AutoResetEvent commandResolutionAvailable=new AutoResetEvent(false);
        private WaitHandle[] commandResolutionWaitHandles;
        private Action resetCommandResolutionSignal,commandResolutionSignal;
        private Func<bool> awaitCommandResolution;
        private Func<bool> commandPreparationCancelled;
        private int waitingCommandResolution;
        private int waitingCommandHost;
        internal bool WaitingForCommandResolution=>Volatile.Read(ref waitingCommandResolution)!=0;
        private void SignalCommandResolution(){try{commandResolutionAvailable.Set();}catch(ObjectDisposedException){}}
        private void ResetCommandResolution(){commandResolutionAvailable.Reset();}
        private bool WaitForCommandResolution()
        {
            commandResolutionWaitHandles??=new WaitHandle[]{commandResolutionAvailable,wake};
            Volatile.Write(ref waitingCommandResolution,1);
            try{
                while(Volatile.Read(ref stopping)==0){
                    if(Volatile.Read(ref routeFailure) is Exception error)throw new InvalidOperationException("Certified route worker failed.",error);
                    int signalled=WaitHandle.WaitAny(commandResolutionWaitHandles);
                    if(Volatile.Read(ref stopping)!=0)return false;
                    if(Volatile.Read(ref routeFailure) is Exception wakeError)throw new InvalidOperationException("Certified route worker failed.",wakeError);
                    if(signalled==0)return true;
                    // Submit/pause/capture may signal the normal runtime wake. They
                    // do not make scope admission available or replay the command.
                }
                return false;
            }finally{Volatile.Write(ref waitingCommandResolution,0);}
        }
        private bool NeedsCommandHostBoundary(PlayableCommand command)
            =>(command.Origin==PlayableOrderOrigin.Human||command.Origin==PlayableOrderOrigin.Ai)&&
                (PlayableDomain.UsesPreparedTacticalCommand(command.Kind)||PlayableDomain.IsAlliedOrderCommand(command.Kind))&&
                (domain.Navigation.HasCertifiedHost||domain.Navigation.AccruedCreditsEnabled);
        private bool TryPrepareQueuedCommand(PlayableCommand command,bool isPaused,out IDisposable boundary)
        {
            boundary=null;
            if(!domain.NonblockingNavigationPreparation||isPaused||!NeedsCommandHostBoundary(command)){
                Volatile.Write(ref waitingCommandHost,0);domain.Navigation.RoutePort.CancelCommandPreparation();return true;
            }
            Volatile.Write(ref waitingCommandHost,1);commandPreparationCancelled??=()=>IsStopRequested;
            try{boundary=domain.Navigation.RoutePort.TryAcquireCommandPreparation(commandPreparationCancelled);}
            catch(OperationCanceledException)when(IsStopRequested){return false;}
            if(boundary==null)return false;
            Volatile.Write(ref waitingCommandHost,0);return true;
        }
        private PlayableCommandStatus ApplySettledCommand(PlayableCommand command,out string message,bool hostBoundaryHeld=false)
        {
            var nav=domain.Navigation;resetCommandResolutionSignal??=ResetCommandResolution;commandResolutionSignal??=SignalCommandResolution;awaitCommandResolution??=WaitForCommandResolution;
            nav.ResetCommandResolutionSignal=resetCommandResolutionSignal;nav.CommandResolutionSignal=commandResolutionSignal;nav.AwaitCommandResolution=awaitCommandResolution;nav.CommandAdmissionStopped=false;
            IDisposable stableSource=null;
            try{
                // A queued human or AI group command captures its original source once. A real
                // host operation (including scope resolution) must finish before
                // that capture, and cannot restart until this body has returned.
                // No runtime/transport/budget mutex is held while awaiting ACK.
                if(!hostBoundaryHeld&&NeedsCommandHostBoundary(command)){
                    commandPreparationCancelled??=()=>IsStopRequested;
                    try{stableSource=nav.RoutePort.AcquireCapture(commandPreparationCancelled);}
                    catch(OperationCanceledException)when(IsStopRequested){message="Runtime stopped.";return PlayableCommandStatus.Cancelled;}
                }
                if(IsStopRequested){message="Runtime stopped.";return PlayableCommandStatus.Cancelled;}
                var status=domain.ApplyWithoutHumanStatistics(command,out message);
                if(nav.CommandAdmissionStopped&&status==PlayableCommandStatus.Overflow){message="Runtime stopped.";return PlayableCommandStatus.Cancelled;}
                return status;
            }finally{
                stableSource?.Dispose();
                nav.PhysicalHostBudget.ClearCommandResolutionWake(commandResolutionSignal);
                nav.ResetCommandResolutionSignal=nav.CommandResolutionSignal=null;nav.AwaitCommandResolution=null;nav.CommandAdmissionStopped=false;
            }
        }
        private readonly Thread worker;
        private NavMotionExecutor motionExecutor;
        private readonly PlayableDomain domain;
        private readonly PlayableAiOpeningCompositionAuthority openingCompositionAuthority;
        private readonly PlayableAiOwnerLoop ownerAi;
        private readonly PlayableAiOwnerLoop enemyAi;
        private readonly AiAuthorityScheduler aiScheduler;
        private readonly PlayableAuthorityTick authorityTick;
        private readonly int seed;
        public int MatchSeed=>seed;
        private PlayableSnapshot latest;
        private int requestedWrecksEnabled=1,appliedWrecksEnabled=1;
        public bool UnitWrecksEnabled=>Volatile.Read(ref appliedWrecksEnabled)!=0;
        public void RequestUnitWrecksEnabled(bool enabled)
        {
            if(IsStopRequested)return;
            if(Interlocked.Exchange(ref requestedWrecksEnabled,enabled?1:0)!=(enabled?1:0))Signal();
        }
        private void ApplyRequestedWreckRule()
        {
            int desired=Volatile.Read(ref requestedWrecksEnabled);
            if(desired==Volatile.Read(ref appliedWrecksEnabled)||!domain.TrySetUnitWrecksEnabled(desired!=0))return;
            Volatile.Write(ref appliedWrecksEnabled,desired);PresentationChanged();
        }
        private PlayableProfile requestedBalance;
        private AiProfile requestedAiProfile;
        private int requestedBalanceBase;
        private string completedBalanceStatus;
        private string balanceApplyStatus;
        public string BalanceApplyStatus {get{lock(gate)return balanceApplyStatus;}}
        public string RequestBalance(PlayableProfile candidate,long generation,int expectedRevision)
        {
            lock(gate){if(stopping!=0||stopped!=0)return "Матч остановлен.";
                if(candidate==null||generation!=Generation||latest==null||latest.ProfileRevision!=expectedRevision)return "Матч или ревизия изменились.";
                if(requestedBalance!=null||requestedAiProfile!=null)return "Предыдущее применение ещё ожидает продолжения.";
                requestedBalance=candidate;requestedBalanceBase=expectedRevision;balanceApplyStatus="Применение после продолжения";}
            PresentationChanged();Signal();return null;
        }
        public string RequestAiProfile(AiProfile candidate,long generation,int expectedRevision)
        {
            lock(gate){if(stopping!=0||stopped!=0)return "Матч остановлен.";
                if(candidate==null||generation!=Generation||NativeAiProfile.Revision!=expectedRevision)return "Матч или AI ревизия изменились.";
                if(requestedBalance!=null||requestedAiProfile!=null)return "Предыдущее применение ещё ожидает продолжения.";
                if(candidate.Revision==NativeAiProfile.Revision&&candidate.Hash!=NativeAiProfile.Hash)return "Номер текущей AI ревизии уже занят.";
                requestedAiProfile=candidate;balanceApplyStatus="Применение после продолжения";}
            PresentationChanged();Signal();return null;
        }
        private void ApplyRequestedBalance(bool isPaused)
        {
            if(isPaused)return;PlayableProfile next;int expected;lock(gate){next=requestedBalance;expected=requestedBalanceBase;}if(next==null){AiProfile requested;lock(gate)requested=requestedAiProfile;if(requested==null)return;
                if (requested.Hash != NativeAiProfile.Hash) ExcludeMatchTelemetry();
                aiScheduler.Rebind(requested);NativeAiProfile=requested;EnemyAiConfig=new AiOwnerConfig(EnemyAiConfig.OwnerId,EnemyAiConfig.Difficulty,seed,requested);
                completedBalanceStatus="Применена AI ревизия "+requested.Revision;return;}
            var error=expected!=domain.CurrentBalanceRevision?"Ревизия матча изменилась; повторите применение.":domain.ValidateBalance(next);
            if(error==null){foreach(var owner in aiScheduler.Owners)owner.ReconcileBudget(domain);if(domain.TryApplyBalance(next)){ExcludeMatchTelemetry();aiScheduler.Rebind(next);}else error=PlayableDomain.BalancePreparationRefusedMessage;}
            completedBalanceStatus=error??("Применена ревизия "+next.DisplayName+" · "+next.Revision);
        }
        private NavGeometry navigationGeometry;
        private PlayableRouteBinding navigationBinding;
        public PlayableRouteBinding NavigationBinding=>Volatile.Read(ref navigationBinding);
        private void PublishNavigationBinding(){Volatile.Write(ref navigationBinding,authorityTick.NavigationBinding);Volatile.Write(ref navigationGeometry,domain.Geometry);}
        private int stopping,stopped,paused,menuPaused,campaignTutorialPauseHeld,outstanding,errors;
        private int finishRequested,provingGroundStart;
        private readonly Queue<string> requestedSurrenders=new();
        private readonly Queue<string[]> requestedLanExclusions=new();
        internal bool RequestLanExclusion(string[] owners)
        {
            lock(gate)
            {
                if(stopping!=0||stopped!=0||latest?.Outcome!=PlayableMatchOutcome.Playing||owners.Length==0||
                    owners.Any(owner=>offlineConfiguration?.Roster.Any(p=>p.Id==owner&&p.Control==OfflineControl.Human)!=true))
                    return false;
                requestedLanExclusions.Enqueue((string[])owners.Clone());
            }
            Signal();
            return true;
        }
        public bool RequestSurrender(string ownerId)
        {
            lock(gate)
            {
                if(stopping!=0||stopped!=0||latest?.Outcome!=PlayableMatchOutcome.Playing||SoloLocalLobby||
                    offlineConfiguration?.Roster.Any(p=>p.Id==ownerId&&p.Control==OfflineControl.Human)!=true)return false;
                if(!requestedSurrenders.Contains(ownerId))requestedSurrenders.Enqueue(ownerId);
            }
            Signal();
            return true;
        }
        public bool StartProvingGroundBattle()
        {
            lock(gate){if(offlineConfiguration?.ProvingGround==null||stopping!=0||stopped!=0||provingGroundStart!=0)return false;
                provingGroundStart=1;}
            Signal();return true;
        }
        private readonly Dictionary<string,int> humanActions=new Dictionary<string,int>();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, MatchResult> surrenderResults = new();
        internal MatchResult SurrenderResult(string owner) => surrenderResults.TryGetValue(owner, out var result) ? result : null;
        private MatchResult matchResult;
        public MatchResult Result=>Volatile.Read(ref matchResult);
        public IReadOnlyList<AiDefeat> AiDefeats=>domain.AiDefeats;
        public void RecordHumanAction(string ownerId){lock(gate){if(stopping==0&&stopped==0&&paused==0&&latest?.Outcome==PlayableMatchOutcome.Playing&&(offlineConfiguration==null?ownerId==PlayableDomain.PlayerId:offlineConfiguration.Roster.Any(p=>p.Id==ownerId&&p.Control==OfflineControl.Human)))humanActions[ownerId]=checked((humanActions.TryGetValue(ownerId,out var count)?count:0)+1);}Signal();}
        public void RequestFinish(){lock(gate){if(stopping==0&&stopped==0)finishRequested=1;}Signal();}
        private void ApplyMatchActions(bool isPaused)
        {
            DrainCampaignTutorialControls();
            bool startGround=false;lock(gate){if(provingGroundStart==1&&!authorityTick.AwaitingRoutes){provingGroundStart=2;startGround=true;}}
            if(startGround){ApplyProvingGroundEdits(false);ApplyCommands(false);Volatile.Write(ref provingResetSetup,domain.CaptureProvingSetup());domain.StartProvingGroundBattle();RequestPause(false);PresentationChanged();}
            KeyValuePair<string,int>[] actions;bool finish;
            lock(gate){actions=humanActions.OrderBy(x=>x.Key,StringComparer.Ordinal).ToArray();humanActions.Clear();finish=finishRequested!=0;finishRequested=0;}
            if(actions.Length!=0||finish)PresentationChanged();
            foreach(var row in actions)for(int i=0;i<row.Value;i++)domain.RecordHumanAction(row.Key);
            if(!authorityTick.AwaitingRoutes)
            {
                string[] exits;string[][] exclusions;
                lock(gate)
                {
                    exits=requestedSurrenders.ToArray();requestedSurrenders.Clear();
                    exclusions=requestedLanExclusions.ToArray();requestedLanExclusions.Clear();
                }
                foreach(var device in exclusions)
                    if(!domain.RemoveLanDevice(device))
                        lock(gate){requestedLanExclusions.Enqueue(device);}
                foreach(var owner in exits)
                    if(!domain.Surrender(owner))
                        lock(gate){if(!requestedSurrenders.Contains(owner))requestedSurrenders.Enqueue(owner);}
                    else if (lobbyConfiguration?.NetworkRoom == true && !surrenderResults.ContainsKey(owner))
                        surrenderResults.TryAdd(owner, domain.Result ?? domain.CaptureResult());
                if(exits.Length!=0||exclusions.Length!=0)PresentationChanged();
            }
            if(finish)domain.FinishManually();
            PublishMatchResult();
        }
        private long snapshotSequence,lastAcceptedSequence;
        private long presentationRevision,lastPublishedRevision=-1;
        private bool lastPublishedPause;
        private long barrierPolls,barrierReuses,barrierPublications;
        public long BarrierPolls=>Interlocked.Read(ref barrierPolls);
        public long BarrierPayloadReuses=>Interlocked.Read(ref barrierReuses);
        public long BarrierPayloadPublications=>Interlocked.Read(ref barrierPublications);
        private long payloadBuildTicks;
        private int diagnosticUnits,diagnosticBuildings;
        // Aggregate counts for trusted diagnostics, never owner/AI observation.
        public int DiagnosticGlobalUnits=>Volatile.Read(ref diagnosticUnits);
        public int DiagnosticGlobalBuildings=>Volatile.Read(ref diagnosticBuildings);
        public double PayloadBuildElapsedMilliseconds=>Interlocked.Read(ref payloadBuildTicks)*1000d/Stopwatch.Frequency;
        private void PresentationChanged()=>Interlocked.Increment(ref presentationRevision);
        private double lastCommandLatency,lastCpu,maxCpu;
        private int missedDeadlines;
        // Ordinary Player: human owns the first army; native AI owns the opponent.
        public static PlayableRuntime CreateHumanMatch(PlayableProfile profile,long generation,int seed)=>new PlayableRuntime(profile,generation,seed,humanControlledPlayer:true);
        private NativeLobbyConfiguration lobbyConfiguration;
        public NativeLobbyConfiguration LobbyConfiguration => lobbyConfiguration?.Copy();
        public static PlayableRuntime CreateLobbyMatch(PlayableProfile profile,long generation,NativeLobbyConfiguration setup,bool startPaused=false,AiProfile aiProfile=null)
            =>CreateLobbyMatch(profile,generation,setup,startPaused,aiProfile,null);

        internal static PlayableRuntime CreateLobbyMatch(PlayableProfile profile,long generation,NativeLobbyConfiguration setup,bool startPaused,AiProfile aiProfile,PlayableAiOpening? forcedAiOpening,IReadOnlyList<PlayableAiOpening> seatOpenings=null)
        {
            if(setup==null)throw new ArgumentNullException(nameof(setup));setup=setup.Copy();
            if(profile.AuthoredMap is ThermalRiftMap||profile.AuthoredMap is DeafMirrorMap||profile.AuthoredMap is AntennaCityMap||profile.AuthoredMap is CrimsonGroveMap||profile.AuthoredMap is WhiteMeridianMap||profile.AuthoredMap is BasaltCrownMap||profile.AuthoredMap is MossHighlandMap)setup.InitializeParticipants();
            var error=setup.Validate(profile,true,true);
            if(error!=null)throw new ArgumentException(error,nameof(setup));
            if(profile.AuthoredMap is ThreeCrossingsMap || profile.AuthoredMap is ThermalRiftMap || profile.AuthoredMap is NereidaMap){
                setup.InitializeParticipants();
                int matchSeed=setup.ResolveSeed();setup.HasExplicitSeed=true;setup.ExplicitSeed=matchSeed;
            }
            if (seatOpenings != null && (forcedAiOpening.HasValue || !setup.Spectator ||
                seatOpenings.Count != setup.Participants.Count ||
                seatOpenings.Any(opening => !AiOpeningCatalog.Pool(aiProfile??AiProfile.Initial).Any(plan=>plan.Opening==opening))))
                throw new ArgumentException("Provide one supported opening per seat in an all-bot lobby.", nameof(seatOpenings));
            setup.PrepareMatchNames();
            PlayableRuntime runtime;
            if(setup.Participants!=null)
            {
                var difficulties=setup.Participants.Where(p=>!p.Human).Select(p=>p.Difficulty).ToArray();
                var openings=seatOpenings?.Select(opening=>(PlayableAiOpening?)opening).ToArray();
                if(openings==null&&forcedAiOpening.HasValue)
                    openings=Enumerable.Repeat(forcedAiOpening,difficulties.Length).ToArray();
                runtime=new PlayableRuntime(NativeLobbyMatch.Create(profile,setup),generation,startPaused,setup.Difficulty,difficulties,setup.Spectator,aiProfile,openings);
            }
            else if(forcedAiOpening.HasValue)throw new ArgumentException("A forced opening requires explicit lobby participants.",nameof(setup));
            else if(profile.AuthoredMap is FoundryMap foundry)
            {
                runtime=new PlayableRuntime(foundry.Configuration(profile,setup.ResolveSeed(),humanId:"player-1"),generation,startPaused,setup.Difficulty,aiProfile:aiProfile);
            }
            else runtime=new PlayableRuntime(profile,generation,setup.ResolveSeed(),humanControlledPlayer:true,startPaused:startPaused,aiDifficulty:setup.Difficulty,aiProfile:aiProfile);
            runtime.lobbyConfiguration=setup.Copy();
            return runtime;
        }

        public PlayableRuntime(PlayableProfile profile,long generation,int seed,bool autonomousOwnerAi=true,bool autonomousEnemyAi=true,bool humanControlledPlayer=false,bool startPaused=false,AiProfile aiProfile=null,AiDifficulty aiDifficulty=AiDifficulty.Fighter,bool spectator=false,AiDifficulty? firstAiDifficulty=null)
        {
            if(profile==null)throw new ArgumentNullException(nameof(profile));
            if(generation<1)throw new ArgumentOutOfRangeException(nameof(generation));
            localSpectator=spectator;
            NativeAiProfile=aiProfile??AiProfile.Initial;NativeAiCatalog=AiRosterCatalog.Initial;
            EnemyAiConfig=new AiOwnerConfig("enemy-1",aiDifficulty,seed,NativeAiProfile);
            this.seed=seed;Generation=generation;paused=menuPaused=startPaused?1:0;
            bool runEnemyAi=autonomousOwnerAi&&autonomousEnemyAi;
            domain=TwoOwnerDiagnosticAdapter.Create(profile,generation,patrol:!runEnemyAi);
            openingCompositionAuthority=new PlayableAiOpeningCompositionAuthority();OpeningComposition=openingCompositionAuthority.Initialize(seed,PlayableDomain.PlayerId,aiProfile:NativeAiProfile,difficulty:firstAiDifficulty??aiDifficulty);
            if(autonomousOwnerAi&&!humanControlledPlayer){ownerAi=new PlayableAiOwnerLoop(profile,OpeningComposition,generation,audit:null,aiProfile:NativeAiProfile,aiDifficulty:firstAiDifficulty??aiDifficulty);aiCheckpoint=ownerAi.Checkpoint;}
            if(runEnemyAi){enemyAi=new PlayableAiOwnerLoop(profile,PlayableAiOpeningComposition.Initialize(seed,"enemy-1",aiProfile:NativeAiProfile,difficulty:aiDifficulty),generation,audit:null,aiProfile:NativeAiProfile,aiDifficulty:aiDifficulty);enemyAiCheckpoint=enemyAi.Checkpoint;}
            aiScheduler=new AiAuthorityScheduler(new[]{ownerAi,enemyAi});
            authorityTick=new PlayableAuthorityTick(domain,aiScheduler,seed);
            PublishNavigationBinding();
            latest=domain.PlayerSnapshot(0,RuntimeStatus.Starting,startPaused,Metrics(0,0),null,seed);
            PublishParticipantViews(RuntimeStatus.Starting,null);
            domain.CaptureStartingRouteViews();
            InitializeJournal(profile);worker=new Thread(Loop){IsBackground=true,Name="Spacewars.Playable.MatchRuntime"};worker.Start();
        }
        private readonly OfflineMatchConfiguration offlineConfiguration;
        private PresentationFrames publishedViews;
        private PresentationWorker presentationWorker;
        private long receiptOrdinal;
        private readonly List<OfflineReceipt> offlineReceipts=new List<OfflineReceipt>();
        public OfflinePresentationFrame OfflineFrame=>Volatile.Read(ref publishedViews)?.Offline??throw new InvalidOperationException("Not a configured offline runtime.");
        private readonly Dictionary<string,long> acceptedByOwner=new Dictionary<string,long>();
        public PlayableRuntime(OfflineMatchConfiguration configuration,long generation,bool startPaused=false,AiDifficulty aiDifficulty=AiDifficulty.Fighter,AiDifficulty[] participantDifficulties=null,bool spectator=false,AiProfile aiProfile=null)
            :this(configuration,generation,startPaused,aiDifficulty,participantDifficulties,spectator,aiProfile,null){}

#if UNITY_INCLUDE_TESTS
        internal static PlayableRuntime CreateWithOpeningForTests(OfflineMatchConfiguration configuration,
            long generation, AiDifficulty difficulty, AiProfile profile, PlayableAiOpening opening)
        {
            var openings = configuration.Roster.Where(p => p.Control == OfflineControl.Ai)
                .Select(_ => (PlayableAiOpening?)opening).ToArray();
            return new PlayableRuntime(configuration, generation, startPaused: true, difficulty, null,
                spectator: false, profile, openings);
        }
#endif
        private PlayableRuntime(OfflineMatchConfiguration configuration,long generation,bool startPaused,AiDifficulty aiDifficulty,AiDifficulty[] participantDifficulties,bool spectator,AiProfile aiProfile,PlayableAiOpening?[] forcedOpenings)
        {
            localSpectator=spectator;offlineConfiguration=configuration??throw new ArgumentNullException(nameof(configuration));if(generation<1)throw new ArgumentOutOfRangeException(nameof(generation));
            seed=configuration.Seed;Generation=generation;paused=menuPaused=startPaused?1:0;domain=new PlayableDomain(configuration.Profile,generation,configuration);
            NativeAiProfile=aiProfile??AiProfile.Initial;NativeAiCatalog=AiRosterCatalog.Initial;EnemyAiConfig=new AiOwnerConfig(configuration.Roster.FirstOrDefault(p=>p.Control==OfflineControl.Ai)?.Id??"enemy-1",aiDifficulty,seed,NativeAiProfile);
            aiScheduler=new AiAuthorityScheduler(configuration.Roster.Where(p=>p.Control==OfflineControl.Ai).Select((p,i)=>{
                var difficulty=participantDifficulties==null?aiDifficulty:participantDifficulties[i];
                return new PlayableAiOwnerLoop(configuration.Profile,PlayableAiOpeningComposition.Initialize(seed,p.Id,aiProfile:NativeAiProfile,forcedOpening:forcedOpenings?[i],difficulty:difficulty),generation,null,NativeAiProfile,difficulty);
            }));
            authorityTick=new PlayableAuthorityTick(domain,aiScheduler,seed,configuration,asynchronousRoutes:true);authorityTick.EnableAccruedCredits();
            PublishNavigationBinding();latest=domain.PlayerSnapshot(0,RuntimeStatus.Starting,startPaused,Metrics(0,0),null,seed);PublishParticipantViews(RuntimeStatus.Starting,null);
            domain.CaptureStartingRouteViews();
            InitializeJournal(configuration.Profile);worker=new Thread(Loop){IsBackground=true,Name="Spacewars.Offline.SharedAuthority"};worker.Start();
        }
        public PlayableSnapshot ParticipantView(string ownerId)
        {
            var views=Volatile.Read(ref publishedViews)?.Offline?.Views;if(views==null||!views.TryGetValue(ownerId,out var view))throw new ArgumentException("No gameplay perspective for this participant.");return view;
        }
        internal PlayableSpectatorFrame NetworkObserverFrame => lobbyConfiguration?.NetworkObservers == true ? Volatile.Read(ref publishedViews)?.Spectator : null;
        private bool HasSpectator => lobbyConfiguration?.NetworkObservers == true || localSpectator ||
            ObservingAfterLocalDefeat || offlineConfiguration?.Spectators.Count > 0;
        private bool CanReusePrimaryView => aiScheduler.Owners.Count == 0 && matchJournal == null;
        private void PublishParticipantViews(RuntimeStatus status,string failure,bool? publicationPaused=null,PlayableSnapshot currentPlayer=null,PlayableDomain.ProjectionScope projection=null)
        {
            using var publicationTiming=PerformanceProfile.Measure(ProfileStage.RuntimePublish);
            long began=Stopwatch.GetTimestamp();
            Volatile.Write(ref diagnosticUnits,domain.DiagnosticUnitCount);Volatile.Write(ref diagnosticBuildings,domain.DiagnosticBuildingCount);
            try{PublishParticipantViewsCore(status,failure,publicationPaused,currentPlayer,projection);}
            finally{Interlocked.Add(ref payloadBuildTicks,Stopwatch.GetTimestamp()-began);}
        }
        private void PublishParticipantViewsCore(RuntimeStatus status,string failure,bool? publicationPaused,PlayableSnapshot currentPlayer,PlayableDomain.ProjectionScope projection)
        {
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            PublishPerformanceQueues();
#endif
            PublishProvingGroundCosts();
            Volatile.Write(ref botCameraActivities,domain.BotCameraActivities);
            bool framePaused=publicationPaused??(Volatile.Read(ref paused)!=0);
            var capture = Volatile.Read(ref replayCapture);
            var replayResult = Result;
            bool replayTerminal = status is RuntimeStatus.Stopped or RuntimeStatus.Failed ||
                replayResult != null && domain.Tick >= replayResult.Tick;
            bool record = capture?.WantsFrame(domain.Tick, replayTerminal, offlineConfiguration?.Roster.Count ?? 2) == true;
            bool spectator = HasSpectator;
            bool includesOverview = spectator || record;
            if (!includesOverview && offlineConfiguration == null) {
                if (currentPlayer != null && presentationWorker != null)
                    presentationWorker.Submit(new PresentationInput(Array.Empty<PlayableSnapshot>(),null,
                        Array.Empty<PlayableGroundTrail>(),null,null,0,currentPlayer));
                return;
            }
            using var participantTiming = PerformanceProfile.Measure(ProfileStage.ParticipantViews);
            var metrics = Metrics(lastCpu,0);
            // Without an AI review or journal callback there was no intervening world writer.
            // Only reuse the ordinary owner's exact publication, never the observer overview.
            bool reusePlayer = (!includesOverview || projection != null) && currentPlayer != null && CanReusePrimaryView &&
                currentPlayer.Sequence == snapshotSequence && currentPlayer.Tick == domain.Tick &&
                currentPlayer.Status == status && currentPlayer.Paused == framePaused;
            int ownerCount = offlineConfiguration?.Roster.Count ?? 2;
            var views = new PlayableSnapshot[ownerCount];
            PlayableSnapshot overview = null;
            // Participant views read the same world here, including on ticks between replay frames.
            using (reusePlayer && projection != null ? projection.Enter() : domain.BeginProjectionBatch(includesOverview)) {
                bool visionPrepared = false;
                for (int i = 0; i < ownerCount; i++)
                {
                    if (reusePlayer && (PlayableOwner)i == PlayableOwner.Player)
                        views[i] = currentPlayer.WithFrameMetrics(metrics);
                    else
                    {
                        views[i] = domain.CapturePresentationView(snapshotSequence,status,framePaused,metrics,failure,seed,
                            (PlayableOwner)i,visionPrepared:visionPrepared);
                        // No authority writer runs between these synchronous captures.
                        visionPrepared = true;
                    }
                }
                if (includesOverview) overview = domain.CapturePresentationView(snapshotSequence,status,framePaused,metrics,failure,seed,
                    PlayableOwner.Player,true,visionPrepared);
            }
            OfflineReceipt[] history = null;
            long ordinal = 0;
            if (offlineConfiguration != null) lock (gate) {
                history = offlineReceipts.ToArray();
                ordinal = receiptOrdinal;
            }
            var motion = Volatile.Read(ref lanMotionHistories);
            if (motion != null)
                foreach (var view in views)
                    if (motion.TryGetValue(view.OwnerId, out var historyForSeat)) historyForSeat.Record(view);
            var trails = domain.CapturePresentationTrails();
            var completedOwner = reusePlayer ? currentPlayer.Owner : (PlayableOwner?)null;
            if (record)
            {
                if (replayResult == null && (replayTerminal || capture.NeedsCheckpoint(domain.Tick)))
                    replayResult = domain.CaptureResult();
                capture.Submit(new PresentationInput(views, overview, trails, completedOwner, null, 0), replayResult, replayTerminal);
            }
            var input = new PresentationInput(views, spectator ? overview : null, trails,
                completedOwner, history, ordinal, currentPlayer);
            if (presentationWorker == null) CompletePresentation(input);
            else presentationWorker.Submit(input);
        }
        // Trusted local route service only; never a map/HUD or network view.
        public NavGeometry NavigationGeometry=>Volatile.Read(ref navigationGeometry);
        private Dictionary<string, LanMotionHistory> lanMotionHistories;
        internal void BindLanMotion(Dictionary<string, LanMotionHistory> histories) =>
            Volatile.Write(ref lanMotionHistories, histories);
        internal void BindLanAirRoutes(LanAirRouteInbox inbox) => domain.BindLanAirRoutes(inbox);
        // Explicit presentation capability; no all-team events enter owner snapshots or AI input.
        public AiCommunication[] AiCommunications(string viewerId)
        {
            var messages=aiScheduler.Communications;
            if(AuthorizesSpectator(viewerId))return messages.Where(e => !e.AlliedOrder).ToArray();
            var roster=Latest.Participants;var viewer=roster.FirstOrDefault(p=>p.Id==viewerId);
            if(viewer==null)return Array.Empty<AiCommunication>();
            var current = Volatile.Read(ref publishedViews)?.Offline?.Views;
            bool receivesOrders = viewer.Control == OfflineControl.Human && current != null &&
                current.TryGetValue(viewerId, out var participantView) && !participantView.OwnerEliminated;
            return messages.Where(e => e.Team == viewer.Team && (!e.AlliedOrder || receivesOrders)).ToArray();
        }
        // Opt-in detached telemetry, available only through the local spectator capability.
        public string[] AiCommunicationDiagnostics(string viewerId)=>AuthorizesSpectator(viewerId)?(string[])aiScheduler.CommunicationDiagnostics.Clone():Array.Empty<string>();
        public PlayableSnapshot Latest=>Volatile.Read(ref latest);
        public PlayableAiOpeningCompositionAuthority OpeningCompositionAuthority=>openingCompositionAuthority;
        public PlayableAiOpeningCompositionState OpeningComposition{get;}
        public PlayableAiOwnerCheckpoint AiCheckpoint=>ownerAi==null?null:Volatile.Read(ref aiCheckpoint);
        private PlayableAiOwnerCheckpoint aiCheckpoint;
        // Authority diagnostic only. Enemy policy state must never reach player presentation.
        internal PlayableAiOwnerCheckpoint EnemyAiCheckpoint=>enemyAi==null?null:Volatile.Read(ref enemyAiCheckpoint);
        private PlayableAiOwnerCheckpoint enemyAiCheckpoint;
        public AiProfile NativeAiProfile {get;private set;}
        public AiRosterCatalog NativeAiCatalog {get;}
        public AiOwnerConfig EnemyAiConfig {get;private set;}
        public long Generation{get;}
        private int preparationComplete;
        public bool IsPrepared=>Volatile.Read(ref preparationComplete)!=0;
        public bool IsStopRequested=>Volatile.Read(ref stopping)!=0;
        private Exception routeFailure;
        public void ReportRouteFailure(Exception failure){Volatile.Write(ref routeFailure,failure??throw new ArgumentNullException(nameof(failure)));Signal();}
        public bool IsStopped=>Volatile.Read(ref stopped)!=0;
        public NavMailbox<NavigationRequest> Requests=>domain.Navigation.Requests;
        public NavMailbox<NavigationAnswer> Answers=>domain.Navigation.Answers;
        public PlayableCommandSubmitResult TrySubmit(PlayableCommand command)
        {
            // This is the human ingress. It cannot impersonate a trusted AI adapter.
            if(command!=null&&(command.Origin!=PlayableOrderOrigin.Unknown&&command.Origin!=PlayableOrderOrigin.Human||command.Source!=null||command.JobId!=0||command.ActionId!=0))return new PlayableCommandSubmitResult(PlayableCommandStatus.Rejected);
            var human=command?.AsHuman();var result=Submit(human);
            if(matchJournal!=null&&human!=null&&!result.Accepted){JournalCommand(human);JournalReceipt(new PlayableCommandReceipt(human.Sequence,Latest?.Tick??0,result.Status,"Ingress rejected",0,human.PlayerId));}
            return result;
        }
        internal PlayableCommandSubmitResult TrySubmitAi(PlayableCommand command)
        {
            if(command==null||command.Origin!=PlayableOrderOrigin.Ai)return new PlayableCommandSubmitResult(PlayableCommandStatus.Rejected);
            return Submit(command);
        }
        internal PlayableCommandSubmitResult TrySubmitLanSignal(PlayableCommand command)
        {
            if(command==null||!LanCommand.IsSignal(command.Kind)||command.EntityIds.Count!=0||lobbyConfiguration?.NetworkRoom!=true)
                return new PlayableCommandSubmitResult(PlayableCommandStatus.Rejected);
            return Submit(command.AsHuman(),duringPause:true);
        }
        private PlayableCommandSubmitResult Submit(PlayableCommand command,bool provingEditor=false,bool duringPause=false)
        {
            lock(gate)
            {
                if(stopping!=0||stopped!=0)return new PlayableCommandSubmitResult(PlayableCommandStatus.Stopped);
                if(command==null)return new PlayableCommandSubmitResult(PlayableCommandStatus.InvalidEntity);
                if(provingEditor&&(offlineConfiguration?.ProvingGround==null||provingGroundStart!=0))return new PlayableCommandSubmitResult(PlayableCommandStatus.Rejected);
                if(localSpectator&&command.Origin!=PlayableOrderOrigin.Ai)return new PlayableCommandSubmitResult(PlayableCommandStatus.InvalidOwner);
                if(command.SchemaVersion!=PlayableCommand.CurrentSchemaVersion||command.Sequence<=0||(offlineConfiguration==null?command.Sequence<=lastAcceptedSequence:acceptedByOwner.TryGetValue(command.PlayerId??"",out var prior)&&command.Sequence<=prior))return new PlayableCommandSubmitResult(PlayableCommandStatus.InvalidSequence);
                if(command.Generation!=Generation)return new PlayableCommandSubmitResult(PlayableCommandStatus.StaleGeneration);
                if(offlineConfiguration==null?command.PlayerId!=PlayableDomain.PlayerId:!offlineConfiguration.Roster.Any(p=>p.Id==command.PlayerId&&(command.Origin==PlayableOrderOrigin.Ai?p.Control==OfflineControl.Ai:p.Control==OfflineControl.Human||provingEditor&&p.Control==OfflineControl.Scenario)))return new PlayableCommandSubmitResult(PlayableCommandStatus.InvalidOwner);
                if(paused!=0&&!duringPause)return new PlayableCommandSubmitResult(PlayableCommandStatus.Rejected);
                if(outstanding>=MaxOutstandingCommands)return new PlayableCommandSubmitResult(PlayableCommandStatus.Overflow);
                lastAcceptedSequence=Math.Max(lastAcceptedSequence,command.Sequence);if(offlineConfiguration!=null)acceptedByOwner[command.PlayerId]=command.Sequence;outstanding++;
                inbox.Enqueue(new Pending{Command=command,Submitted=Timestamp(),DuringPause=duringPause});OriginalGroupDiagnostics.Accepted(command,(int)PlayableCommandStatus.Accepted);
                if(command.Origin==PlayableOrderOrigin.Human&&Enum.IsDefined(typeof(PlayableCommandKind),command.Kind)&&command.Kind!=PlayableCommandKind.Restart&&latest?.Outcome==PlayableMatchOutcome.Playing)humanActions[command.PlayerId]=checked((humanActions.TryGetValue(command.PlayerId,out var actions)?actions:0)+1);
            }
            JournalCommand(command);PresentationChanged();Signal();return new PlayableCommandSubmitResult(PlayableCommandStatus.Accepted);
        }
        // Offline receipts and the transport queue are appended under the same lock.
        // An older visual frame may acknowledge only its prefix of that queue.
        internal void AcknowledgeOfflineReceipts(long throughOrdinal)
        {
            lock (gate) {
                long drained = receiptOrdinal - receipts.Count;
                while (drained < throughOrdinal && receipts.Count > 0) {
                    if (receipts.Dequeue().Status != PlayableCommandStatus.Accepted) outstanding--;
                    drained++;
                }
            }
        }
        public IReadOnlyList<PlayableCommandReceipt> DrainReceipts(){lock(gate){var result=receipts.ToArray();receipts.Clear();outstanding-=result.Count(r=>r.Status!=PlayableCommandStatus.Accepted);return result;}}
        // Non-destructive diagnostic read: adapter consumers must not steal presentation receipts.
        public IReadOnlyList<PlayableCommandReceipt> ReceiptsAfter(long sequence){lock(gate)return receiptHistory.Where(r=>r.Sequence>sequence).ToArray();}
        public void RequestPause(bool pause){bool changed;lock(gate){if(stopping!=0||stopped!=0)return;menuPaused=pause?1:0;int effective=menuPaused!=0||campaignTutorialPauseHeld!=0?1:0;changed=paused!=effective;Volatile.Write(ref paused,effective);}if(changed)PresentationChanged();Signal();}
        public void RequestStop(){lock(gate)Volatile.Write(ref stopping,1);Signal();NavigationBinding?.RoutePort?.CancelCommandPreparation();NavigationBinding?.RoutePort?.SignalHost();}
        public void Dispose()=>RequestStop();
        private void Loop()
        {
            string failure=null;Exception primaryFailure=null;
            try
            {
                presentationWorker = new PresentationWorker(CompletePresentation);
                domain.PrepareStartingCombatGeometry(()=>IsStopRequested);
                // Crossings' first public route raster is pure derived work. Prepare it
                // before the match clock and keep the lobby loading until it is ready.
                if(domain.Tick==0&&domain.RoutingProfile.AuthoredMap is ThreeCrossingsMap){
                    authorityTick.PrepareStartupExecution(()=>IsStopRequested);
                    authorityTick.PrepareNavigationViews(()=>IsStopRequested);
                }
                if(domain.RoutingProfile.UsesRecastGroundRoutes)NavigationBinding.RoutePort.PrepareRecastStartup(domain.RoutingProfile,()=>IsStopRequested);
#if ENABLE_MONO
                if (domain.RoutingProfile.UsesRecastGroundRoutes && domain.Navigation.AccruedCreditsEnabled)
                    PlayableAuthorityTick.PrepareMovementCode(()=>IsStopRequested);
#endif
                domain.BackgroundDecisionProjections=true;
                if(aiScheduler.Owners.Count>0){
                    domain.EnableAsyncObservedPaths();
                    aiScheduler.EnableBackgroundReviews();
                }
                bool parallelMotion=domain.NonblockingNavigationPreparation&&Environment.ProcessorCount>1;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                parallelMotion&=Environment.GetEnvironmentVariable("SPACEWARS_SERIAL_CROWD_SELECT")!="1";
#endif
                if(parallelMotion){
                    motionExecutor=new NavMotionExecutor(Math.Min(3,Environment.ProcessorCount-1));NavMotionExecutor.Current=motionExecutor;
                }
                Volatile.Write(ref preparationComplete,1);
                var clock=Stopwatch.StartNew();var pacing=new PlayableRuntimePacing(TickSeconds,localSpectator||domain.NonblockingNavigationPreparation);double lastAt=0;
                domain.NavigationResultPreparationCancelled=()=>IsStopRequested;
                while(Volatile.Read(ref stopping)==0)
                {
                    if(Volatile.Read(ref routeFailure) is Exception routeError)throw new InvalidOperationException("Certified route worker failed.",routeError);
                    double now=clock.Elapsed.TotalSeconds;
                    ApplyMatchActions(Volatile.Read(ref paused)!=0);
                    bool isPaused=Volatile.Read(ref paused)!=0;
                    double wait=pacing.WaitSeconds(now,Volatile.Read(ref spectatorSpeed),isPaused);
                    if(wait>0){
                        if (!isPaused && !authorityTick.AwaitingRoutes && TryApplyUnitOrdersBetweenTicks())
                            continue;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                        long sleepAt=earlyScoutProbe!=null?Stopwatch.GetTimestamp():0;
#endif
                        wake.WaitOne((int)Math.Min(20,Math.Ceiling(wait*1000)));
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                        if(sleepAt!=0)earlyScoutProbe.Sleep((Stopwatch.GetTimestamp()-sleepAt)*1000d/Stopwatch.Frequency);
#endif
                        continue;}
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    PerformanceProfile.BeginBattleTick();
#endif
                    var timer=Stopwatch.StartNew();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    earlyScoutProbe?.BeginTick();
                    long probeAllocated=earlyScoutProbe!=null?GC.GetAllocatedBytesForCurrentThread():0;
#endif
                    // Pause may park a fixed route barrier. The geometry transaction
                    // still validates its own physical-host boundary and can safely retry.
                    if(isPaused||!authorityTick.AwaitingRoutes)ApplyRequestedWreckRule();
                    if(!authorityTick.AwaitingRoutes){ApplyProvingGroundEdits(isPaused);ApplyRequestedBalance(isPaused);domain.SetRallyPaused(isPaused);ApplyCommands(isPaused);}
                    ApplyMatchActions(isPaused);isPaused=Volatile.Read(ref paused)!=0;
                    // Publish command-generated geometry before main-thread service admission.
                    PublishNavigationBinding();
                    long revision=Volatile.Read(ref presentationRevision);
                    bool publishWaiting=!authorityTick.AwaitingRoutes||revision!=lastPublishedRevision||isPaused!=lastPublishedPause;
                    var primaryProjection = publishWaiting && HasSpectator && CanReusePrimaryView
                        ? new PlayableDomain.ProjectionScope(domain,includesOverview:true) : null;
                    if(!authorityTick.TryAdvance(isPaused,snapshotSequence+1,LastHumanSequenceFor,
                        ()=>Metrics(lastCpu,lastAt==0?0:(now-lastAt)*1000),out var snapshot,publishWaiting,deferRows:presentationWorker!=null,projection:primaryProjection))
                    {
                        PublishNavigationBinding();
                        Interlocked.Increment(ref barrierPolls);
                        if(snapshot!=null){
                            if(ownerAi!=null)Volatile.Write(ref aiCheckpoint,aiScheduler.CheckpointFor(ownerAi.OwnerId));
                            if(enemyAi!=null)Volatile.Write(ref enemyAiCheckpoint,aiScheduler.CheckpointFor(enemyAi.OwnerId));
                            JournalCapture(isPaused);snapshotSequence++;PublishParticipantViews(RuntimeStatus.Running,null,isPaused,snapshot,primaryProjection);Volatile.Write(ref latest,snapshot);
                            lastPublishedRevision=revision;lastPublishedPause=isPaused;Interlocked.Increment(ref barrierPublications);
                        }else Interlocked.Increment(ref barrierReuses);
                        MaintainCampaignCheckpoint();CompleteCapture();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                        earlyScoutProbe?.Barrier(timer.Elapsed.TotalMilliseconds);
#endif
                        wake.WaitOne(1);continue;
                    }
                    JournalCapture(isPaused);snapshotSequence++;
                    PublishMatchResult();
                    PublishRallyReceipts();
                    if(ownerAi!=null)Volatile.Write(ref aiCheckpoint,aiScheduler.CheckpointFor(ownerAi.OwnerId));
                    if(enemyAi!=null)Volatile.Write(ref enemyAiCheckpoint,aiScheduler.CheckpointFor(enemyAi.OwnerId));
                    PublishParticipantViews(snapshot.Status,null,isPaused,snapshot,primaryProjection);lastPublishedRevision=revision;lastPublishedPause=isPaused;PublishNavigationBinding();Volatile.Write(ref latest,snapshot);if(completedBalanceStatus!=null){lock(gate){balanceApplyStatus=completedBalanceStatus;requestedBalance=null;requestedAiProfile=null;completedBalanceStatus=null;}}lastCpu=timer.Elapsed.TotalMilliseconds;maxCpu=Math.Max(maxCpu,lastCpu);if(lastCpu>TickSeconds*1000)missedDeadlines++;lastAt=now;MaintainCampaignCheckpoint();CompleteCapture();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    PerformanceProfile.EndBattleTick(Generation,snapshot.Tick,DiagnosticGlobalUnits);
#endif
                    pacing.Complete(clock.Elapsed.TotalSeconds);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    earlyScoutProbe?.Tick(domain,timer.Elapsed.TotalMilliseconds,GC.GetAllocatedBytesForCurrentThread()-probeAllocated);
#endif
                }
            }
            catch(OperationCanceledException)when(IsStopRequested){}
            catch(Exception ex){JournalException(ex);primaryFailure=ex;failure=PlayableDomain.TacticalFailureText(ex);Interlocked.Increment(ref errors);}
            finally
            {
                void TerminalAttempt(Action action){try{action();}catch(Exception error){JournalException(error);
                    if(primaryFailure==null){primaryFailure=error;Interlocked.Increment(ref errors);}else PlayableDomain.PreserveTacticalSecondary(primaryFailure,error);
                    failure=PlayableDomain.TacticalFailureText(primaryFailure);
                }}
                try{
                    var publisher = presentationWorker;
                    presentationWorker = null;
                    TerminalAttempt(()=>publisher?.Dispose());
                    NavMotionExecutor.Current=null;TerminalAttempt(()=>motionExecutor?.Dispose());
                    TerminalAttempt(domain.StopCombatMotionAuthority);
                    TerminalAttempt(domain.StopObservedPaths);
                    TerminalAttempt(()=>NavigationBinding?.RoutePort?.CancelCommandPreparation());
                    TerminalAttempt(()=>NavigationBinding?.RoutePort?.CancelCommandPreparation(scheduledAi:true));
                    TerminalAttempt(domain.CancelAllRally);TerminalAttempt(PublishRallyReceipts);
                    TerminalAttempt(()=>{aiScheduler.Stop(domain.Tick);if(ownerAi!=null)Volatile.Write(ref aiCheckpoint,aiScheduler.CheckpointFor(ownerAi.OwnerId));});
                    TerminalAttempt(()=>{if(enemyAi!=null)Volatile.Write(ref enemyAiCheckpoint,aiScheduler.CheckpointFor(enemyAi.OwnerId));});
                    TerminalAttempt(()=>{lock(gate){
                        stopping=1;captureRequest?.TrySetException(new InvalidOperationException("Runtime stopped before capture."));captureRequest=null;
                        bool commandFailed=failure!=null&&Volatile.Read(ref waitingCommandHost)!=0;
                        while(inbox.Count>0){var p=inbox.Dequeue();RecordReceipt(new PlayableCommandReceipt(p.Command.Sequence,domain.Tick,commandFailed?PlayableCommandStatus.Rejected:PlayableCommandStatus.Cancelled,commandFailed?"Command failed.":"Runtime stopped.",0,p.Command.PlayerId));commandFailed=false;}
                    }});
                    TerminalAttempt(()=>NavigationBinding?.RoutePort?.SignalHost());
                    TerminalAttempt(()=>Volatile.Write(ref latest,domain.PlayerSnapshot(++snapshotSequence,failure==null?RuntimeStatus.Stopped:RuntimeStatus.Failed,paused!=0,Metrics(lastCpu,0),failure,seed)));
                    TerminalAttempt(()=>PublishParticipantViews(failure==null?RuntimeStatus.Stopped:RuntimeStatus.Failed,failure));
                    TerminalAttempt(PerformanceProfile.Flush);
                }finally{Volatile.Read(ref replayCapture)?.Close();CompleteMatchTelemetry(primaryFailure);JournalComplete();domain.FlushMovementDelayEvidence();Volatile.Write(ref stopped,1);TerminalAttempt(commandResolutionAvailable.Dispose);TerminalAttempt(wake.Dispose);}
            }
        }
        // Human unit orders can commit on the authority thread while it waits for the next step.
        // Account the upcoming tick once; normal advancement uses the same watermark.
        private bool TryApplyUnitOrdersBetweenTicks()
        {
            lock(gate)
            {
                if(inbox.Count==0 || !IsHumanUnitOrder(inbox.Peek().Command) || requestedBalance!=null ||
                    requestedAiProfile!=null || provingEdits.Count!=0 || requestedWrecksEnabled!=appliedWrecksEnabled)
                    return false;
            }
            var nav=domain.Navigation;
            if(!nav.AccruedCreditsEnabled)return false;
            var batch=ApplyCommands(false,unitOrdersOnly:true);
            if(!batch.Routes)return batch.Applied>0;
            var routing=domain.RoutingProfile;
            nav.AccountAccruedCredit(domain.Tick+1,routing.NavigationRequestsPerFrame,routing.Revision,routing.MaxAccruedCredits,domain);
            return true;
        }

        private static bool IsHumanUnitOrder(PlayableCommand command)
            => command.Origin==PlayableOrderOrigin.Human &&
               (PlayableDomain.UsesPreparedTacticalCommand(command.Kind)||command.Kind==PlayableCommandKind.RepairTarget);

        private (int Applied,bool Routes) ApplyCommands(bool isPaused,bool unitOrdersOnly=false)
        {
            int applied=0;bool routes=false;
            int count;lock(gate)count=inbox.Count;
            for(int i=0;i<count&&Volatile.Read(ref stopping)==0;i++)
            {
                Pending p;lock(gate)p=inbox.Peek();
                if(unitOrdersOnly&&!IsHumanUnitOrder(p.Command))break;
                // An accepted intent stays in the bounded FIFO inbox until
                // its host boundary is available. No command body is replayed.
                if(!TryPrepareQueuedCommand(p.Command,isPaused&&!p.DuringPause,out var boundary))break;
                lock(gate)inbox.Dequeue();
                double latency=(Timestamp()-p.Submitted)*1000;lastCommandLatency=latency;
                PlayableCommandStatus status;string message;
                try {using(boundary){if(isPaused&&!p.DuringPause){status=PlayableCommandStatus.Rejected;message="Paused.";}else status=ApplySettledCommand(p.Command,out message,boundary!=null);}}
                catch(PlayableDomain.TacticalCommitFailure error){if(error.Phase==PlayableDomain.TacticalCommitPhase.Committed)RecordReceipt(new PlayableCommandReceipt(p.Command.Sequence,domain.Tick,PlayableCommandStatus.Applied,"Order committed; postcommit failure.",latency,p.Command.PlayerId));System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.Original).Throw();throw;}
                catch {RecordReceipt(new PlayableCommandReceipt(p.Command.Sequence,domain.Tick,PlayableCommandStatus.Rejected,"Command failed.",latency,p.Command.PlayerId));throw;}
                try{OnCampaignCommandApplied(p.Command,status);}catch{RecordReceipt(new PlayableCommandReceipt(p.Command.Sequence,domain.Tick,status,message,latency,p.Command.PlayerId));throw;}
                RecordReceipt(new PlayableCommandReceipt(p.Command.Sequence,domain.Tick,status,message,latency,p.Command.PlayerId));
                routes|=p.Command.Kind is PlayableCommandKind.Move or PlayableCommandKind.AttackMove;
                applied++;
            }
            return (applied,routes);
        }
        private void PublishRallyReceipts()
        {
            foreach (var receipt in domain.DrainRallyReceipts())
            {
                // Producer rallies scheduled by the owner AI never entered
                // the external inbox. Their terminal result belongs in the
                // match journal without consuming an outstanding command.
                if (offlineConfiguration?.Roster.Any(p => p.Id == receipt.OwnerId && p.Control == OfflineControl.Ai) == true)
                    JournalReceipt(receipt);
                else
                    RecordReceipt(receipt);
            }
        }
        private void RecordReceipt(PlayableCommandReceipt receipt){JournalReceipt(receipt);OriginalGroupDiagnostics.Receipt(receipt,domain.Navigation.OriginalDiagnosticOperation,domain.Navigation.OriginalDiagnosticQuantum);PresentationChanged();lock(gate){receipts.Enqueue(receipt);
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            qaPerformanceReceipts?.Receipt(receipt,domain.Navigation.CommandAdmissionForQa(receipt.Sequence));
#endif
            receiptHistory.Add(receipt);if(receiptHistory.Count>512)receiptHistory.RemoveAt(0);
            if(offlineConfiguration!=null){offlineReceipts.Add(new OfflineReceipt(++receiptOrdinal,receipt));if(offlineReceipts.Count>512)offlineReceipts.RemoveAt(0);}
        }}
        private long LastHumanSequenceFor(string owner){lock(gate)return offlineConfiguration!=null?(acceptedByOwner.TryGetValue(owner,out var value)?value:0):owner==PlayableDomain.PlayerId?lastAcceptedSequence:0;}
        private PlayableRuntimeMetrics Metrics(double cpu,double interval){int backlog;lock(gate)backlog=inbox.Count;return new PlayableRuntimeMetrics(cpu,interval,lastCommandLatency,backlog,Volatile.Read(ref errors),domain.Navigation.PendingCount,missedDeadlines,maxCpu);}
        private static double Timestamp()=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
        private void Signal(){try{wake.Set();}catch(ObjectDisposedException){}}
    }
}
