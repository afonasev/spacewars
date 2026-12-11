using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;
using static Spacewars.Runtime.WorldWire;
namespace Spacewars.Runtime
{
    public enum LegacyAiProfileFormat { Current, BeforeExpansionSelection }
    public sealed partial class PlayableAuthorityTick
    {
        private const int PendingBarrierAuthorityVersion=15;
        private OfflineMatchConfiguration savedConfiguration;
        private string SourceIdentity=>savedConfiguration?.SourceIdentity??PlayableAiOpeningComposition.SourceIdentity;
        internal PlayableDomain Domain=>domain;
        internal AiAuthorityScheduler Scheduler=>scheduler;
        internal long PublicationSequence=>sequence;
        internal IEnumerable<KeyValuePair<string,long>> HumanWatermarks=>humans;
        // Authority caller owns route quiescence. Outstanding external jobs explicitly refuse capture.
        public byte[] CaptureBytes()=>CaptureBytes(sequence,id=>humans.TryGetValue(id,out var value)?value:0);
        internal byte[] CaptureBytes(long publication,Func<string,long> human)
        {using(var state=CaptureWorldState(publication,human))return state.Encode();}
        internal PlayableWorldState CaptureWorldState(long publication,Func<string,long> human)
        {
            domain.CaptureCombatMotionBoundary();
            domain.Navigation.ValidateTickQuantumBoundary(domain.Tick,asynchronousRoutes);
            var state=domain.CaptureWorldState(seed,SourceIdentity);
            try{state.SetAiCapture(w=>{
                w.Write(0x41495331);bool retry=barrierPhase==RouteBarrierPhase.MaintenancePending;w.Write(retry?PendingBarrierAuthorityVersion:AiStateWire.Version);String(w,EffectiveRouteDeliveryPolicy);w.Write(publication);if(retry)w.Write((byte)barrierPhase);else w.Write(AwaitingRoutes);
                WorldWire.Array(w,domain.OwnerIds.OrderBy(x=>x,StringComparer.Ordinal).ToArray(),id=>{String(w,id);w.Write(human(id));});
                scheduler.WriteState(w,domain);
            });return state;}catch{state.Dispose();throw;}
        }
        public static PlayableAuthorityTick RestoreBytes(byte[] bytes,OfflineMatchConfiguration config,AiProfile aiProfile=null)
        {
            if(config==null)throw new ArgumentNullException(nameof(config));
            return RestoreBytes(bytes,config.Profile,config.Seed,config.SourceIdentity,config,aiProfile??AiProfile.Initial,config.Roster.Where(p=>p.Control==OfflineControl.Ai).Select(p=>p.Id));
        }
        public static PlayableAuthorityTick ImportLegacyNavigationV8(byte[] bytes,OfflineMatchConfiguration config,NavigationV8Format format,AiProfile aiProfile=null)
        {
            if(config==null)throw new ArgumentNullException(nameof(config));
            if(format!=NavigationV8Format.A5Arrival&&format!=NavigationV8Format.MainInstalledLayout)throw new ArgumentException("Explicit navigation v8 import format required.",nameof(format));
            return RestoreWithNavigationFormat(bytes,config.Profile,config.Seed,config.SourceIdentity,config,aiProfile??AiProfile.Initial,config.Roster.Where(p=>p.Control==OfflineControl.Ai).Select(p=>p.Id),format);
        }
        public static PlayableAuthorityTick ImportLegacyCheckpoint(byte[] bytes,OfflineMatchConfiguration config,NavigationV8Format navigationFormat,LegacyTransactionProfileFormat transactionFormat,AiProfile aiProfile=null,LegacyAiProfileFormat aiFormat=LegacyAiProfileFormat.Current)
        {
            if(config==null)throw new ArgumentNullException(nameof(config));
            if(navigationFormat!=NavigationV8Format.Unspecified&&navigationFormat!=NavigationV8Format.A5Arrival&&navigationFormat!=NavigationV8Format.MainInstalledLayout)throw new ArgumentException("Unknown navigation import format.",nameof(navigationFormat));
            if(aiFormat!=LegacyAiProfileFormat.Current&&aiFormat!=LegacyAiProfileFormat.BeforeExpansionSelection)throw new ArgumentException("Unknown AI import format.",nameof(aiFormat));
            if(aiFormat!=LegacyAiProfileFormat.Current&&aiProfile==null)throw new ArgumentNullException(nameof(aiProfile),"Legacy AI migration requires the target profile with both expansion values.");
            return RestoreWithNavigationFormat(bytes,config.Profile,config.Seed,config.SourceIdentity,config,aiProfile??AiProfile.Initial,config.Roster.Where(p=>p.Control==OfflineControl.Ai).Select(p=>p.Id),navigationFormat,transactionFormat,legacyAiHash:aiFormat==LegacyAiProfileFormat.BeforeExpansionSelection?aiProfile.BeforeExpansionSelectionHash:null);
        }
        internal static PlayableAuthorityTick RestoreBytes(byte[] bytes,PlayableProfile profile,int seed,string source,OfflineMatchConfiguration config,AiProfile ai,IEnumerable<string> owners,NavigationRetentionBudget navigationBudget=null)
        =>RestoreWithNavigationFormat(bytes,profile,seed,source,config,ai,owners,NavigationV8Format.Unspecified,navigationBudget:navigationBudget);
        private static PlayableAuthorityTick RestoreWithNavigationFormat(byte[] bytes,PlayableProfile profile,int seed,string source,OfflineMatchConfiguration config,AiProfile ai,IEnumerable<string> owners,NavigationV8Format format,LegacyTransactionProfileFormat transactionFormat=LegacyTransactionProfileFormat.Current,NavigationRetentionBudget navigationBudget=null,string legacyAiHash=null)
        {
            var state=PlayableWorldState.Decode(bytes);
            AiStateWire.Require(state.AiAuthority.Length>0,"missing live AI authority section");
            var d=PlayableDomain.RestoreWithNavigationFormat(bytes,profile,seed,source,config,format,true,navigationBudget,transactionFormat:transactionFormat);
            bool complete=false;try{var restored=Unpack(state.AiAuthority,r=>{
                AiStateWire.Require(r.ReadInt32()==0x41495331,"unsupported authority schema");int version=r.ReadInt32();AiStateWire.Require(version==AiStateWire.Version||version==PendingBarrierAuthorityVersion,"unsupported authority schema");
                string policy=String(r);AiStateWire.Require(policy==RouteDeliveryPolicy||policy==AccruedRouteDeliveryPolicy||policy==AsyncRouteDeliveryPolicy||policy==LegacyRouteDeliveryPolicy||policy==LegacyAsyncRouteDeliveryPolicy,"unsupported route policy");
                long publication=r.ReadInt64();var phase=version==AiStateWire.Version?(Boolean(r)?RouteBarrierPhase.WaitingForRoutes:RouteBarrierPhase.Idle):(RouteBarrierPhase)r.ReadByte();AiStateWire.Require(publication>=0&&(version!=PendingBarrierAuthorityVersion||phase==RouteBarrierPhase.MaintenancePending),"publication sequence/barrier phase");
                AiStateWire.Require((policy!=AccruedRouteDeliveryPolicy&&policy!=AsyncRouteDeliveryPolicy&&policy!=LegacyAsyncRouteDeliveryPolicy)||phase==RouteBarrierPhase.Idle,"asynchronous policy cannot freeze a tick");
                var h=WorldWire.Array(r,()=>new KeyValuePair<string,long>(String(r),r.ReadInt64()));
                AiStateWire.Require(h.Select(p=>p.Key).SequenceEqual(d.OwnerIds.OrderBy(x=>x,StringComparer.Ordinal))&&h.All(p=>p.Value>=0),"human watermarks");
                var scheduler=AiAuthorityScheduler.ReadState(r,profile,ai,state.Generation,seed,state.Tick,owners,legacyAiHash);
                foreach(var owner in scheduler.Owners)owner.RestoreCheckpointBudget(d);
                var result=new PlayableAuthorityTick(d,scheduler,seed,config,policy==AccruedRouteDeliveryPolicy||policy==AsyncRouteDeliveryPolicy||policy==LegacyAsyncRouteDeliveryPolicy){sequence=publication,barrierPhase=phase,tickQuanta=policy==RouteDeliveryPolicy||policy==AccruedRouteDeliveryPolicy||policy==AsyncRouteDeliveryPolicy};
                AiStateWire.Require(d.Navigation.AccruedCreditsEnabled==(policy==AccruedRouteDeliveryPolicy),"saved authority mode differs from host/bank");
                result.SetRouteDeliveryPolicy(policy==AccruedRouteDeliveryPolicy||policy==AsyncRouteDeliveryPolicy||policy==LegacyAsyncRouteDeliveryPolicy);
                d.Navigation.ValidateTickQuantumBoundary(state.Tick,policy==AccruedRouteDeliveryPolicy||policy==AsyncRouteDeliveryPolicy||policy==LegacyAsyncRouteDeliveryPolicy);
                foreach(var pair in h)result.humans.Add(pair.Key,pair.Value);
                result.Latest=d.PlayerSnapshot(publication,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,seed);
                return result;
            });complete=true;return restored;}finally{if(!complete)d.Navigation.DestroyNavigationAuthority();}
        }
        // Revision changes use the same barrier as commands. Host tuning runs simply do not call this API.
        public string ApplyProfile(PlayableProfile gameplay,AiProfile ai=null)
        {
            if(AwaitingRoutes)return "Navigation barrier in progress.";
            if(gameplay==null)throw new ArgumentNullException(nameof(gameplay));
            var error=domain.ValidateAuthorityBalance(gameplay,true);if(error!=null)return error;
            foreach(var owner in scheduler.Owners)owner.ReconcileBudget(domain);
            domain.ApplyBalance(gameplay);scheduler.Rebind(gameplay);if(ai!=null)scheduler.Rebind(ai);return null;
        }
        public void Stop(){domain.Navigation.RoutePort.CancelResultPreparation();domain.GroundReplay?.Dispose();domain.GroundReplay=null;domain.StopCombatMotionAuthority();scheduler.Stop(domain.Tick);PerformanceProfile.Flush();}
    }
    public sealed partial class PlayableRuntime
    {
        private TaskCompletionSource<byte[]> captureRequest;
        // Trusted local save API. Bytes include all owners' private state; never transport in ParticipantView.
        public Task<byte[]> RequestCaptureBytes()
        {
            lock(gate){if(stopping!=0||stopped!=0)throw new InvalidOperationException("Runtime stopped.");
                if(captureRequest!=null)throw new InvalidOperationException("Capture already pending.");
                captureRequest=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);PresentationChanged();Signal();return captureRequest.Task;}
        }
        internal Action BeforeCaptureSerialization;
        private void CompleteCapture()
        {
            TaskCompletionSource<byte[]> request;
            bool capturedPause,capturedMenuPause;long accepted,ordinal;int capturedOutstanding;
            PlayableCommandReceipt[] queued,history;OfflineReceipt[] offline;
            Dictionary<string,long> watermarks;
            lock(gate){
                if(captureRequest==null)return;
                request=captureRequest;
                if(inbox.Count!=0||humanActions.Count!=0||campaignTutorialControls.Count!=0||finishRequested!=0||requestedSurrenders.Count!=0||requestedLanExclusions.Count!=0||requestedBalance!=null||requestedAiProfile!=null){
                    captureRequest=null;aiScheduler.HoldReviewForCapture=false;
                    request.SetException(new InvalidOperationException("Capture requires an empty command/profile/tutorial ingress barrier."));return;}
                aiScheduler.HoldReviewForCapture=true;
                if(!aiScheduler.ReviewIdle || !domain.ObservedPathsReadyForCapture)return;
                aiScheduler.HoldReviewForCapture=false;
                captureRequest=null;
                capturedPause=paused!=0;capturedMenuPause=menuPaused!=0;accepted=lastAcceptedSequence;capturedOutstanding=outstanding;ordinal=receiptOrdinal;
                queued=receipts.ToArray();history=receiptHistory.ToArray();offline=offlineReceipts.ToArray();
                watermarks=offlineConfiguration==null?new Dictionary<string,long>{{PlayableDomain.PlayerId,lastAcceptedSequence}}:new Dictionary<string,long>(acceptedByOwner);
            }
            // The single authority is stationary during serialization. Later ingress
            // belongs after this checkpoint; do not read its live watermarks or ledger.
            try{
                byte[] bytes;
                aiScheduler.SettleReviewForCapture(domain,id=>watermarks.TryGetValue(id,out var value)?value:0,capturedPause);
                var port=domain.Navigation.RoutePort;
                using(port.AcquireCapture(()=>IsStopRequested)){
                    BeforeCaptureSerialization?.Invoke();
                    if(IsStopRequested)throw new OperationCanceledException("Capture stopped before serialization.");
                    using(var state=authorityTick.CaptureWorldState(snapshotSequence,id=>watermarks.TryGetValue(id,out var value)?value:0)){
                        state.SetTransportCapture(w=>{
                            bool activeRecast = domain.Navigation.HasActiveRecastQuery;
                            w.Write(activeRecast ? 6 : 5);w.Write(capturedMenuPause);w.Write(capturedPause);w.Write(accepted);w.Write(capturedOutstanding);w.Write(ordinal);
                            WorldWire.Array(w,queued,x=>WorldWire.Write(w,x));WorldWire.Array(w,history,x=>WorldWire.Write(w,x));
                            WorldWire.Array(w,offline,x=>{w.Write(x.Ordinal);WorldWire.Write(w,x.Receipt);});domain.WriteObservedPathState(w);w.Write(aiScheduler.NextReviewOwnerForCapture);
                            if (activeRecast) domain.Navigation.WriteActiveRecastQueries(w);
                        });bytes=state.Encode();
                    }
                    port.ThrowIfHostFailed();
                    if(IsStopRequested)throw new OperationCanceledException("Capture stopped during serialization.");
                }
                request.TrySetResult(bytes);
            }catch(OperationCanceledException){request.TrySetCanceled();}
            catch(Exception ex){request.TrySetException(ex);}
        }
        public static PlayableRuntime RestoreBytes(byte[] bytes,PlayableProfile profile,int expectedSeed,AiProfile aiProfile=null,bool autonomousOwnerAi=true,bool autonomousEnemyAi=true,bool humanControlledPlayer=false)
        {
            var ai=aiProfile??AiProfile.Initial;var owners=new List<string>();
            if(autonomousOwnerAi&&!humanControlledPlayer)owners.Add(PlayableDomain.PlayerId);if(autonomousOwnerAi&&autonomousEnemyAi)owners.Add("enemy-1");
            return new PlayableRuntime(PlayableAuthorityTick.RestoreBytes(bytes,profile,expectedSeed,PlayableAiOpeningComposition.SourceIdentity,null,ai,owners),bytes,ai,null);
        }
        public static PlayableRuntime RestoreBytes(byte[] bytes,OfflineMatchConfiguration config,AiProfile aiProfile=null)
        {var ai=aiProfile??AiProfile.Initial;return new PlayableRuntime(PlayableAuthorityTick.RestoreBytes(bytes,config,ai),bytes,ai,config);}
        internal static PlayableRuntime RestoreLobbyBytes(byte[] bytes, PlayableProfile profile,
            NativeLobbyConfiguration lobby, AiProfile ai)
        {
            var error = lobby.Validate(profile, true, true);
            if(error!=null)throw new ArgumentException(error,nameof(lobby));
            var configuration = NativeLobbyMatch.Create(profile, lobby);
            return new PlayableRuntime(PlayableAuthorityTick.RestoreBytes(bytes,configuration,ai),
                bytes,ai,configuration,lobby:lobby);
        }
#if UNITY_INCLUDE_TESTS
        // Install a per-domain rendezvous before the real authority can deliver a saved action.
        // A synthetic paused envelope would instead legitimately cancel that action.
        internal static PlayableRuntime RestoreBytesForTests(byte[] bytes,OfflineMatchConfiguration config,Action<PlayableDomain> beforeStart)
        {var ai=AiProfile.Initial;return new PlayableRuntime(PlayableAuthorityTick.RestoreBytes(bytes,config,ai),bytes,ai,config,beforeStart);}
        internal static PlayableRuntime RestoreBytesForTests(byte[] bytes,OfflineMatchConfiguration config,AiProfile ai,Action<PlayableRuntime> beforeRuntimeStart)
        {if(ai==null)throw new ArgumentNullException(nameof(ai));return new PlayableRuntime(PlayableAuthorityTick.RestoreBytes(bytes,config,ai),bytes,ai,config,beforeRuntimeStart:beforeRuntimeStart);}
        // Exact restored envelope, including transport, before any authority tick.
        // Reuse the ordinary serializer; do not manufacture pause/transport state.
        internal byte[] CaptureBeforeStartForTests()
        {
            if((worker.ThreadState&ThreadState.Unstarted)==0)throw new InvalidOperationException("Prestart capture requires an unstarted runtime.");
            var capture=RequestCaptureBytes();CompleteCapture();return capture.GetAwaiter().GetResult();
        }
#endif
        private PlayableRuntime(PlayableAuthorityTick restored,byte[] bytes,AiProfile ai,OfflineMatchConfiguration config
#if UNITY_INCLUDE_TESTS
            ,Action<PlayableDomain> beforeStart=null,Action<PlayableRuntime> beforeRuntimeStart=null
#endif
            ,NativeLobbyConfiguration lobby=null
        )
        {
            var state=PlayableWorldState.Decode(bytes);AiStateWire.Require(state.RuntimeTransport.Length>0,"missing runtime transport state");
            domain=restored.Domain;aiScheduler=restored.Scheduler;authorityTick=restored;offlineConfiguration=config;
            lobbyConfiguration=lobby?.Copy();
            if(domain.ProvingOpeningPending){provingGroundStart=2;provingResetSetup=domain.CaptureProvingSetup();}
            if(config?.CampaignOpening==true&&domain.CampaignNeedsCheckpoint){campaignCheckpoint=(byte[])bytes.Clone();campaignCheckpointStage=domain.CampaignCheckpointStage;}
            seed=state.Seed;Generation=state.Generation;snapshotSequence=restored.PublicationSequence;NativeAiProfile=ai;NativeAiCatalog=AiRosterCatalog.Initial;
            ownerAi=aiScheduler.Owners.SingleOrDefault(o=>o.OwnerId==PlayableDomain.PlayerId);enemyAi=aiScheduler.Owners.SingleOrDefault(o=>o.OwnerId=="enemy-1");
            openingCompositionAuthority=new PlayableAiOpeningCompositionAuthority();openingCompositionAuthority.Initialize(seed,PlayableDomain.PlayerId,aiProfile:ai);OpeningComposition=ownerAi?.Checkpoint.Opening??PlayableAiOpeningComposition.Initialize(seed,PlayableDomain.PlayerId,aiProfile:ai);
            EnemyAiConfig=new AiOwnerConfig("enemy-1",enemyAi?.Checkpoint.Difficulty??AiDifficulty.Fighter,seed,ai);
            Unpack(state.RuntimeTransport,r=>{
                int schema=r.ReadInt32();AiStateWire.Require(schema==1||schema==2||schema==3||schema==4||schema==5||schema==6,"unsupported runtime schema");
                if(schema==1){bool effective=Boolean(r);campaignTutorialPauseHeld=domain.CampaignTutorialPauseHeld?1:0;menuPaused=effective&&campaignTutorialPauseHeld==0?1:0;paused=effective?1:0;}
                else{menuPaused=Boolean(r)?1:0;bool effective=Boolean(r);campaignTutorialPauseHeld=domain.CampaignTutorialPauseHeld?1:0;AiStateWire.Require(effective==(menuPaused!=0||campaignTutorialPauseHeld!=0),"runtime pause ownership mismatch");paused=effective?1:0;}
                lastAcceptedSequence=r.ReadInt64();outstanding=r.ReadInt32();receiptOrdinal=r.ReadInt64();
                receipts.Clear();foreach(var receipt in WorldWire.Array(r,()=>ReadPlayableCommandReceipt(r)))receipts.Enqueue(receipt);
                receiptHistory.AddRange(WorldWire.Array(r,()=>ReadPlayableCommandReceipt(r)));
                offlineReceipts.AddRange(WorldWire.Array(r,()=>new OfflineReceipt(r.ReadInt64(),ReadPlayableCommandReceipt(r))));
                if(schema>=3)domain.ReadObservedPathState(r,schema>=4);
                if(schema>=5)aiScheduler.RestoreReviewCursor(r.ReadInt32());
                if(schema>=6)domain.Navigation.ReadActiveRecastQueries(r, domain.RoutingProfile);
                AiStateWire.Require(lastAcceptedSequence>=0&&outstanding>=0&&outstanding<=MaxOutstandingCommands&&outstanding==receipts.Count(x=>x.Status!=PlayableCommandStatus.Accepted)+domain.CaptureRallyIntents().Count(i=>restored.HumanWatermarks.Any(h=>h.Value>0&&domain.OwnerFor(h.Key)==i.Owner&&i.Sequence<=h.Value))&&receiptHistory.Count<=512&&offlineReceipts.Count<=512&&receiptOrdinal>=0&&receipts.Concat(receiptHistory).All(x=>x!=null&&x.Sequence>0&&x.AppliedTick<=state.Tick),"runtime receipt ledger");return true;
            });
            foreach(var p in restored.HumanWatermarks)acceptedByOwner.Add(p.Key,p.Value);
            aiCheckpoint=ownerAi?.Checkpoint;enemyAiCheckpoint=enemyAi?.Checkpoint;matchResult=domain.Result;
            PublishNavigationBinding();latest=domain.PlayerSnapshot(snapshotSequence,paused!=0?RuntimeStatus.Paused:RuntimeStatus.Running,paused!=0,Metrics(0,0),null,seed);PublishParticipantViews(latest.Status,null);
            InitializeJournal(domain.RoutingProfile,true);worker=new Thread(Loop){IsBackground=true,Name="Spacewars.Restored.SharedAuthority"};
#if UNITY_INCLUDE_TESTS
            beforeStart?.Invoke(domain);
            beforeRuntimeStart?.Invoke(this);
#endif
            worker.Start();
        }
    }
}
