using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
namespace Spacewars.Tests.EditMode
{
    public sealed class PlayableWorldRestoreTests
    {
        private static readonly Type D=typeof(PlayableRuntime).Assembly.GetType("Spacewars.Runtime.PlayableDomain",true);
        private const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
        private const int Seed=19092026;
        private const string Source="native-domain-world-v1:c77962dd:source:96a32f63:ai-release-c569e3a03045";
        private static object Call(object d,string name,params object[] args)=>D.GetMethod(name,F).Invoke(d,args);
        private static object New(PlayableProfile p)=>Activator.CreateInstance(D,F,null,new object[]{p,71L,false},null);
        private static byte[] Bytes(object d)=>(byte[])Call(d,"CaptureWorldBytes",Seed,Source);
        private static object Restore(byte[] bytes,PlayableProfile p)=>(object)D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,p,Seed,Source});
        private static NavigationSession Nav(object d)=>(NavigationSession)D.GetProperty("Navigation",F).GetValue(d);
        private static IDictionary Buildings(object d)=>(IDictionary)D.GetField("buildings",F).GetValue(d);
        private static IDictionary Units(object d)=>(IDictionary)D.GetField("units",F).GetValue(d);
        private static PlayableSnapshot View(object d,PlayableOwner owner)=>(PlayableSnapshot)Call(d,"PlayerSnapshot",1L,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,Seed,owner);
        private static PlayableCommandStatus Send(object d,long sequence,PlayableCommandKind kind,int id,PlayableOwner owner=PlayableOwner.Player,NavPoint target=default(NavPoint),int victim=0,PlayableResearchKind research=PlayableResearchKind.TankChassis,long order=0)
            =>(PlayableCommandStatus)Call(d,"Apply",new PlayableCommand(71,sequence,owner==PlayableOwner.Player?"player-1":"enemy-1",kind,new[]{id},target,targetId:victim,researchKind:research,productionOrderId:order),null);
        private static int Build(object d,PlayableBuildingKind kind,int slot,PlayableOwner owner,bool ready=true,CertifiedWorldRoutes routes=null)
        {
            int site=owner==PlayableOwner.Player?1:2;
            Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"BuildAt",site,slot,kind,site,owner,null));
            int id=Buildings(d).Values.Cast<object>().Select(b=>new{Id=(int)b.GetType().GetField("Id").GetValue(b),Site=(int)b.GetType().GetField("SiteId").GetValue(b),Slot=(int)b.GetType().GetField("SlotId").GetValue(b)}).Single(b=>b.Site==site&&b.Slot==slot).Id;
            if(ready){for(int tick=0;tick<1800&&!((bool)Buildings(d)[id].GetType().GetField("Ready").GetValue(Buildings(d)[id]));tick++){Call(d,"AdvanceFoundations");Call(d,"AdvanceBuildings",100d);if(routes==null)Deliver(d,tick);else routes.Deliver((PlayableDomain)d,tick);Call(d,"Step",1d/30);}Assert.True((bool)Buildings(d)[id].GetType().GetField("Ready").GetValue(Buildings(d)[id]),"Seeded producer must actually finish evacuation and construction.");}
            return id;
        }
        private static void Deliver(object d,int tick)
        {
            // Explicit async-answer schedule: work completes only on labelled ticks.
            if(tick%3!=0)return;
            var nav=Nav(d);while(nav.Requests.TryDequeue(out var r))Assert.True(nav.Answers.TryEnqueue(new NavigationAnswer(r,new SharedFlowRouter(r.Geometry,r.Profile).FindPath(r.Start,r.Goal))));
        }
        private sealed class CertifiedWorldRoutes : IDisposable
        {
            private readonly Dictionary<PlayableDomain,Spacewars.Presentation.UnityHostRouteService> hosts=
                new Dictionary<PlayableDomain,Spacewars.Presentation.UnityHostRouteService>();

            private readonly long nativeBaseline=CertifiedHostContinuationTests.RecastWorkerNativeBytes();

            internal void VerifyOwnership(int tick)
            {
                var sessions=hosts.Keys.Select(world=>world.Navigation).ToArray();
                foreach(var session in sessions)_=session.RoutePort;
                long reachable=sessions.Sum(CertifiedHostContinuationTests.RecastWorkerManagedAndSessionBytes)
                    +CertifiedHostContinuationTests.RecastWorkerNativeBytes()-nativeBaseline;
                Assert.AreEqual(reachable,sessions.Sum(session=>session.PhysicalHostBudget.PhysicalBytes),
                    "independent reachable and native ownership tick "+tick);
            }

            internal void Add(PlayableDomain world) =>
                hosts.Add(world,new Spacewars.Presentation.UnityHostRouteService());

            internal void Deliver(PlayableDomain world,int tick)
            {
                if(tick%3!=0)return; // Keep the original labelled-tick answer schedule.
                var nav=world.Navigation;
                for(int pump=0;pump<20000&&nav.PendingCount>0;pump++)
                {
                    hosts[world].Service(new PlayableRouteBinding(world.Geometry,world.RoutingProfile,
                        nav.Admission,nav.RoutePort),8);
                    nav.ApplyResults();
                }
                Assert.Zero(nav.PendingCount,"Current native routes must settle on the scheduled delivery tick.");
            }

            internal void Remove(PlayableDomain world)
            {
                hosts[world].Dispose();
                hosts.Remove(world);
                var navigation=world.Navigation;
                navigation.ReleaseCommittedHostRoot();
                world.DestroyOwnedNavigation();
                Assert.Zero(navigation.PhysicalHostBudget.PhysicalBytes);
                Assert.Zero(navigation.PhysicalHostBudget.HeldBytes);
                Assert.Zero(navigation.PhysicalHostBudget.ActiveScopes);
            }

            public void Dispose()
            {
                foreach(var world in hosts.Keys.ToArray())Remove(world);
            }
        }
        // Independent oracle: reads actual private authority fields, never CaptureWorldBytes
        // or DTOs. New fields are included by default. Only explicitly classified cache,
        // synchronization, transient presentation and wall-clock diagnostic fields below are excluded.
        private static readonly Dictionary<string,string> Exclusions=new Dictionary<string,string>{
            {"PlayableDomain.soundJournal","Transient observer audio feed intentionally empty after cold restore; dedicated checkpoint test proves byte independence"},
            {"PlayableDomain.nextSoundEvent","Transient audio ID sequence belongs to the non-persisted feed, never gameplay/RNG"},
            {"PlayableDomain.soundMotion","Transient sound motion baseline re-seeded after restore; no navigation authority"},
            {"PlayableDomain.soundProductionLimits","Transient audio restriction edge baseline, never production authority"},
            {"PlayableDomain.groundTrails","Transient presentation decals are not restored"},
            {"PlayableDomain.groundTrailAlive","Scratch actor set cleared before collecting ground trails"},
            {"PlayableDomain.matchEvents","Transient notification feed starts fresh on restore"},
            {"PlayableDomain.nextMatchEvent","Sequence belongs to the transient notification feed"},
            {"PlayableDomain.botCameraActivities","Transient presentation hint published from applied orders and restarted on restore"},
            {"PlayableDomain.lifecycleWork","Scratch list cleared before each lifecycle tick"},
            {"NavCrowd.StorageSource","Session back-reference asserted by BindSession; the same session is traversed through the domain"},
            {"NavCrowd.spatial","Derived spatial index rebuilt from units"},
            {"NavigationSession.admission","Derived immutable publication rebuilt from groups, pending requests, geometry and profile"},
            {"NavCrowd.unitView","Read-only view of orderedUnits"},
            {"NavCrowd.<NeighborCandidates>k__BackingField","Per-step diagnostic metric"},
            {"NavCrowd.<RepairCpuMs>k__BackingField","Wall-clock solver CPU metric"},
            {"NavUnit.routeView","Read-only view of route"},
            {"NavGeometry.obstacleView","Read-only view of obstacles"},
            {"PlayableVision.cached","Derived immutable fog projection cache"},
            {"PlayableVision.snapshotCells","Derived immutable projection of the independently compared discovered cells"},
            {"PlayableVision.snapshotCoverage","Derived immutable projection of the independently compared coverage"},
            {"PlayableVision.refreshInput","Scratch vision input cleared on refresh"},
            {"PlayableVision.lastRefreshSources","Derived refresh cache; actual sources and discovery remain compared"},
            {"PlayableVision.lastRefreshBuildings","Derived refresh cache; actual known buildings remain compared"},
            {"PlayableDomain.visionInputProfile","Derived input binding used to skip redundant vision refresh"},
            {"PlayableDomain.visionUnitInputs","Derived vision input read set; actual units remain compared"},
            {"PlayableDomain.visionBuildingInputs","Derived vision input read set; actual buildings remain compared"},
            {"PlayableDomain.visionInputTeams","Derived vision input read set; actual visions remain compared"},
            {"PlayableDomain.visionRelayOwners","Derived vision input read set; actual territory and relay knowledge remain compared"},
            {"PlayableDomain.orbitalProfile","Cache key for the current profile's orbital parameters"},
            {"PlayableDomain.orbitalData","Lazy copy of parameters already compared in the current profile"},
            {"PlayableDomain.publicApproachViews","Derived memo of public route candidates; Foundry compares fresh owner projections and continued world bytes"},
            {"PlayableDomain.publicGeographyProfile","Cache key for public geography built from the current profile"},
            {"PlayableDomain.publicIntelEnvelopes","Derived public geography; compared through the owner projection"},
            {"PlayableDomain.publicObjectivesByOwner","Derived public objectives; compared through the owner projection"},
            {"PlayableDomain.targetSpatialIndex","Derived combat-phase broad phase; cache-neutral current capture and hot/cold target continuation qualified by PlayableTargetSpatialIndexTests"},
            {"PlayableDomain.observedPathPool","Derived observer route cache; full route proof outputs and saved execution state remain compared"},
            {"PlayableDomain.airAuthority","Rebound process-local Air bridge; independently validate both aliases before walking durable motion sources"},
            {"PlayableDomain.combatAirMotionAuthority","Rebound process-local Air bridge; durable Air sources remain included"},
            {"PlayableDomain.combatMotionAuthority","Rebound process-local ground bridge; durable Native sources remain included"},
            {"PlayableDomain.airThread","Rebound process-local thread identity; durable Air sources remain included"},
            {"NavigationSession.motionAuthority","Rebound process-local Native bridge; independently validate its Domain alias"},
            {"NavigationSession.motionAuthorityThread","Rebound process-local thread identity; durable Native sources remain included"},
            {"NavigationSession.certifiedHost","Attached host service, native cache and handles are process-local; committedHostRoot, mailboxes and registrations remain independently traversed"},
            {"NavigationSession.recastStartup","Process-local Recast preparation shares native map/query handles with the host; typed installed corridors, requests and committed source are still traversed"},
            {"NavigationSession.certifiedHostAttachmentIdentity","Local host replacement fence; the committed host and live request bindings remain compared"},
            {"NavigationSession.<QualifiedEntryPreparations>k__BackingField","Route preparation work counter verified by the certified host fixture"},
            {"NavigationSession.motionProofMemo","Derived memo for transcript tail reuse; saved sources and exact continuation remain compared"},
            {"NavigationSession.<MotionProofHits>k__BackingField","Process-local memo hit counter"},
            {"NavigationSession.boundedAdmission","Weak cache key for the immutable admission lists; the current admission owners remain compared"},
            {"NavigationSession.admissionPublicationBytes","Derived byte bound of the current admission lists"},
            {"NavigationSession.rowAnswerBound","Derived Ready installation byte bound; the live host rows remain compared"},
            {"NavigationSession.deliveredAnswerBound","Derived Ready installation byte bound; the delivered host rows remain compared"},
            {"PlayableDomain.activeAttackerTargets","Derived before firing from persisted current and last-fired targets"},
            {"PlayableDomain.activeAttackVictims","Derived membership of activeAttackerTargets values"},
            {"PlayableDomain.contactSpatialIndex","Derived broad phase rebuilt from actors and buildings before contact queries"},
            {"NavigationAuthorityGroup.MemberParentIdentity","Process-local candidate provenance points at the prior VersionIdentity; neither is serialized or used by future live edits"},
            {"NavigationAuthorityGroup.ChangedMemberIndex","Local delta capability paired with excluded MemberParentIdentity/versionIdentity; cold publication rebuilds full owners and fresh capability, all member values/roles/layout remain visited"},
            {"NavigationSession.<LastNavigationStepPath>k__BackingField","Per-step diagnostic marker; never persisted or read by navigation decisions"},
            {"NavigationSession.<LastOwnedMovementNullReason>k__BackingField","Per-step diagnostic reason, reset before the next navigation step"},
            {"NavigationSession.<LastTrafficDispatchStage>k__BackingField","Per-step diagnostic marker, reset before the next navigation step"},
            {"NavigationSession.barrierPayloadRevision","Session-local observation stamp for exact-root guarded preparation; cold restore installs a fresh stamp, payload and owner roles remain included"},
            {"NavigationAuthorityGroup.versionIdentity","Process-local COW version birth token; primitive preflight49 forbids allocation-history IDs and restores fresh mutation tokens"},
            {"NavigationLiveGroup.installToken","Consumed private installation capability; PhaseLive and exact Session/ledger ownership remain checked"},
            {"NavigationLiveGroup.generation","Local observed-write generation reseeded with cold live owner; immutable group/member values remain included"},
            {"NavigationSession.authorityOperationIdentity","Local preparation/source guard reseeded on cold restore; durable admissionPublicationIdentity remains included"},
            {"NavigationHostRoot.released","Creator-handle release flag; retained root remains live and independent ownership walk requires positive references"},
            {"NavigationAuthorityOwners.released","Creator handle retirement; retained references and exact session aliases are checked independently"},
            {"NavigationMotionSources.ownerReleased","Creator handle retirement; retained sources, operation watermark and exact records remain traversed"},
            {"NavigationHostRequest.released","Creator-handle release flag; transport/mailbox/BODY owning references and aliases are independently checked"},
            {"NavOwnedStorage.CaptureEpoch","PhysicalIndex.Begin/Complete traversal stamp, absent from physical payload"},
            {"NavOwnedStorage.CaptureId","PhysicalIndex per-encode alias index; owner aliases remain independently visited"},
            {"NavOwnedStorage.CaptureTag","PhysicalIndex per-encode dispatch stamp"},
            {"NavigationRetentionBudget.sequence","Admission token birth history; persisted gameplay publication identity remains included"},
            {"NavigationRetentionBudget.peak","Allocation-history peak, independent unique reachable ledger is verified separately"},
            {"NavigationRetentionBudget.resolvedScopes","Completed preparation count, not saved execution work"},
            {"NavigationRetentionBudget.captureEpoch","Physical capture lane generation, not saved payload"},
            {"NavigationRetentionBudget.<AuthorityPublicationBound>k__BackingField","Derived admission bound refreshed before opening physical host work"},
            {"NavigationRetentionBudget.<LiveActorBound>k__BackingField","Derived crowd count refreshed before opening physical host work"},
            {"NavigationRetentionBudget.liveHeadroom","Derived installation reservation floor refreshed from live owners before opening physical host work"},
            {"NavigationSession.<OwnedCapturePublications>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedCaptureObservationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedCapturePublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<OwnedProbePublications>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedProbePublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedProbeTakeAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<OwnedProbeAnswerPublications>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedProbeAnswerPublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<OwnedRebindPublications>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedRebindPublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedLeaseReleaseAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedArrivalPruneAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedPhysicalCompletionAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedHeldMaintenancePublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<OwnedResultBatchPublications>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedResultBatchPublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedBarrierHandoffAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<OwnedArrivalRetryPublications>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedArrivalRetryPublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<OwnedReadyPublications>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedReadyPublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<OwnedIngressPublications>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedIngressPublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<OwnedOrdinaryFailurePublications>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedOrdinaryFailurePublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"PlayableDomain.<FriendlyApproachChecksForTests>k__BackingField","QA-only geometry work counter; restored gameplay facts are compared independently"},
            {"PlayableDomain.<PublicApproachBuildsForTests>k__BackingField","QA-only geometry preparation counter; not used by match decisions"},
            {"PlayableDomain.researchAvailabilityMemo","Derivative projection cache; restored owner research options are compared independently"},
            {"NavigationSession.<OwnedDiscardPublications>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedDiscardPublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedStaleIngressAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<OwnedMovementPublications>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"},
            {"NavigationSession.<LastOwnedMovementPublicationAllocatedBytes>k__BackingField","Explicit QA publication/allocation measurement; covered by owned-publication focused fixtures"}
        };
        // Capture traversal stamps and explicitly named QA measurements do not
        // form a persisted gameplay checkpoint. Keep unknown fields included.
        private static bool ExcludeField(FieldInfo field)
        {
            var owner=field.DeclaringType;string name=owner.Name;int generic=name.IndexOf('`');if(generic>=0)name=name.Substring(0,generic);
            // These audited exact flags retire a creator handle, not the live facade.
            // Positive references, payload and owner aliases remain in the independent walk.
            return field.Name=="released"&&(owner==typeof(NavGeometry.OwnedBuffers)||owner==typeof(NavPolygon.OwnedBuffers)||owner==typeof(NavigationHostProvider)||owner==typeof(NavigationHostCorridor)||owner==typeof(NavTypedLeg)||owner==typeof(NavTypedRoute)||owner==typeof(NavigationAuthorityMember)||owner==typeof(NavigationAuthorityGroup)||owner==typeof(NavigationHostAnswer))||Exclusions.ContainsKey(name+"."+field.Name)||owner.IsGenericType&&owner.GetGenericTypeDefinition()==typeof(NavMailbox<>)&&field.Name=="gate";
        }
        // Cache immutable reflection metadata only. Every field value is still read
        // independently for each authority and tick; no state/digest is cached.
        private static readonly Dictionary<Type,FieldInfo[]> AuthorityFieldCache=new Dictionary<Type,FieldInfo[]>(),PublicFieldCache=new Dictionary<Type,FieldInfo[]>();
        private static readonly Dictionary<Type,PropertyInfo[]> PropertyCache=new Dictionary<Type,PropertyInfo[]>();
        private static FieldInfo[] Fields(Type type,bool authority){var cache=authority?AuthorityFieldCache:PublicFieldCache;lock(cache){if(!cache.TryGetValue(type,out var fields)){fields=type.GetFields(BindingFlags.Public|BindingFlags.Instance|(authority?BindingFlags.NonPublic:0)).OrderBy(f=>f.Name).ToArray();cache.Add(type,fields);}return fields;}}
        private static PropertyInfo[] Properties(Type type){lock(PropertyCache){if(!PropertyCache.TryGetValue(type,out var props)){props=type.GetProperties(BindingFlags.Public|BindingFlags.Instance).Where(x=>x.GetIndexParameters().Length==0).OrderBy(x=>x.Name).ToArray();PropertyCache.Add(type,props);}return props;}}
        private static bool RestoreRestartsProjection(Type type,string property)
            =>type==typeof(PlayableSnapshot)&&(property==nameof(PlayableSnapshot.GroundTrails)||property==nameof(PlayableSnapshot.MatchEvents));
        internal static string Facts(object value,bool authority=false)
        {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(FactBytes(value,authority)));
        }
        // Cached bytes are only BinaryWriter's immutable type/member name encoding.
        // Mutable field values, ordering and alias IDs are still visited every time.
        private static readonly Dictionary<string,byte[]> EncodedNames=new Dictionary<string,byte[]>();
        private static byte[] NameBytes(string name)
        {
            lock(EncodedNames){if(!EncodedNames.TryGetValue(name,out var bytes)){
                using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream)){writer.Write(name);writer.Flush();bytes=stream.ToArray();}
                EncodedNames.Add(name,bytes);
            }return bytes;}
        }
        private sealed class Reader
        {
            internal byte[] Name; internal string MemberName;internal Func<object,object> Read; internal bool Ordered;
        }
        private sealed class Description
        {
            internal byte[] Name; internal Reader[] Authority,Projection;
        }
        private static bool OrderedByKey(Type type,string member)
            =>type==typeof(PlayableVision)&&member=="known"||type==typeof(NavCrowd)&&member=="units"||
                type==typeof(PlayableDomain)&&(member=="orbital"||member=="visions");
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type,Description> Descriptions=new System.Collections.Concurrent.ConcurrentDictionary<Type,Description>();
        private static Description Describe(Type type)=>Descriptions.GetOrAdd(type,t=>{
            Func<MemberInfo,Reader> reader=member=>{
                var value=System.Linq.Expressions.Expression.Parameter(typeof(object),"value");
                var target=System.Linq.Expressions.Expression.Convert(value,t);
                var access=member is FieldInfo field?System.Linq.Expressions.Expression.Field(target,field):(System.Linq.Expressions.Expression)System.Linq.Expressions.Expression.Property(target,(PropertyInfo)member);
                return new Reader{MemberName=member.Name,Name=NameBytes(member.Name),Read=System.Linq.Expressions.Expression.Lambda<Func<object,object>>(System.Linq.Expressions.Expression.Convert(access,typeof(object)),value).Compile(),Ordered=OrderedByKey(t,member.Name)};
            };
            return new Description{Name=NameBytes(t.FullName),Authority=Fields(t,true).Where(field=>!ExcludeField(field)).Select(field=>reader(field)).ToArray(),Projection=Properties(t).Where(prop=>!(t==typeof(PlayableSnapshot)&&prop.Name==nameof(PlayableSnapshot.Sounds))).Select(prop=>reader(prop)).Concat(Fields(t,false).Select(field=>reader(field))).ToArray()};
        });
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type,byte[]> TypeNames=new System.Collections.Concurrent.ConcurrentDictionary<Type,byte[]>();
        private static byte[] TypeName(Type type)=>TypeNames.GetOrAdd(type,t=>NameBytes(t.FullName));
        private sealed class FactReferenceIdentity:IEqualityComparer<object>
        {
            internal static readonly FactReferenceIdentity Instance=new FactReferenceIdentity();
            public new bool Equals(object a,object b)=>ReferenceEquals(a,b);
            public int GetHashCode(object value)=>System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        }
        private static bool FactOwnsExactFacade(NavOwnedStorage owner,object facade)
            =>owner is NavDeclarationStorage declaration&&ReferenceEquals(declaration.Facade,facade)||owner is NavLiveUnitStorage unit&&ReferenceEquals(unit.Unit,facade)||owner is NavigationHostAnswer answer&&ReferenceEquals(answer.Answer,facade)||owner is NavGeometry.OwnedBuffers geometry&&ReferenceEquals(geometry.Facade,facade)||owner is NavPolygon.OwnedBuffers polygon&&ReferenceEquals(polygon.Facade,facade)
                ||owner is NavigationSession.NavigationLiveArrivalAttempt attempt&&ReferenceEquals(attempt.Record,facade)
                ||owner is NavigationSession.NavigationLiveArrivalProvider provider&&ReferenceEquals(provider.Record,facade)
                ||owner is NavigationSession.NavigationLiveArrivalLease lease&&ReferenceEquals(lease.Record,facade);
        private static void ValidateLiveArrivalFacade(INavStorageFacade facade)
        {
            NavOwnedStorage owner;object record;
            if(facade is NavigationSession.ArrivalAttempt attempt){owner=attempt.StorageOwner;record=attempt.StorageOwner?.Record;}
            else if(facade is NavigationSession.ArrivalProviderRecord provider){owner=provider.StorageOwner;record=provider.StorageOwner?.Record;}
            else if(facade is ArrivalProviderLease lease){owner=lease.StorageOwner;record=lease.StorageOwner?.Record;}
            else return;
            if(owner==null)return; // Legacy managed records are not trusted owned backreferences.
            Assert.Greater(owner.References,0,"Live arrival record requires a positive owner");
            Assert.AreSame(owner,facade.StorageRoot);Assert.AreSame(facade,record,"Live arrival owner must point at this exact Record");
        }
        private static void ValidateMetadataFacade(INavMetadataFacade facade)
        {
            var owner=facade.StorageRoot;if(owner==null)return; // Public authoring/profile values remain plain values.
            var expected=facade is NavClearanceProfile?NavMetadataRole.Clearance:facade is NavGraphProfile?NavMetadataRole.GraphProfile:facade is NavRouteSubscription?NavMetadataRole.Subscription:facade is NavGraphCompileLimits?NavMetadataRole.CompileLimits:0;
            Assert.AreNotEqual(0,(int)expected,"Unknown concrete metadata facade");Assert.AreEqual(expected,facade.MetadataRole,"Metadata typed role");
            Assert.Greater(owner.References,0,"Metadata facade requires a live owner");object field=null;
            if(owner is NavGraphMetadata aggregate){
                switch(expected){case NavMetadataRole.Clearance:field=aggregate.Clearance;break;case NavMetadataRole.GraphProfile:field=aggregate.Profile;break;case NavMetadataRole.CompileLimits:field=aggregate.Limits;break;}
            }else if(owner is NavDeclarationStorage storage&&storage.Facade is NavScheduledRequest recipe){
                switch(expected){case NavMetadataRole.Clearance:field=recipe.Clearance;break;case NavMetadataRole.GraphProfile:field=recipe.Profile;break;case NavMetadataRole.Subscription:field=recipe.Subscription;break;case NavMetadataRole.CompileLimits:field=recipe.Limits;break;}
            }else if(owner is NavDeclarationStorage standalone&&standalone.Facade is NavRouteSubscription subscription&&expected==NavMetadataRole.Subscription)field=subscription;
            Assert.AreSame(facade,field,"Metadata facade must be its live owner's reference-exact typed field");
        }
        private static bool ValidateFootprintCache(TerrainLocations locations)
        {
            var type=typeof(TerrainLocations);var cache=(IDictionary)type.GetField("footprints",F).GetValue(locations);var fifo=(IEnumerable)type.GetField("footprintOrder",F).GetValue(locations);
            Assert.AreEqual(cache==null,fifo==null,"Derived footprint cache and FIFO must have the same enabled mode");
            if(cache==null)return false;
            var keys=fifo.Cast<object>().ToArray();Assert.AreEqual(cache.Count,keys.Length);Assert.LessOrEqual(keys.Length,4096);
            var unique=new HashSet<object>();var uncached=type.GetMethod("UncachedFootprintOwner",F);
            foreach(var key in keys){
                Assert.True(unique.Add(key),"Derived footprint FIFO duplicate");Assert.True(cache.Contains(key),"Derived footprint FIFO must cover exactly the dictionary");
                var keyType=key.GetType();double x=(double)keyType.GetField("x",F).GetValue(key),z=(double)keyType.GetField("z",F).GetValue(key),r=(double)keyType.GetField("r",F).GetValue(key);
                Assert.AreEqual((int)uncached.Invoke(locations,new object[]{new NavPoint(x,z),r}),(int)cache[key],"Every cached owner, including a negative result, must match the uncached query");
            }
            return true;
        }
        [Test] public void IndependentOracleValidatesDerivedFootprintCacheWithoutDroppingGeometryOrMode()
        {
            var map=ThreeCrossingsMap.Default;var locations=(TerrainLocations)typeof(ThreeCrossingsMap).GetField("locations",F).GetValue(map);
            var before=FactBytes(locations,true);Assert.True(map.TryLocate(new NavPoint(-20,18),.58,out _));Assert.False(map.TryLocate(new NavPoint(-20,18),-1,out _));
            CollectionAssert.AreEqual(before,FactBytes(locations,true));CollectionAssert.AreEqual(FactBytes(locations,true,false),FactBytes(locations,true));
            var cache=(IDictionary)typeof(TerrainLocations).GetField("footprints",F).GetValue(locations);Assert.AreEqual(2,cache.Count);var key=cache.Keys.Cast<object>().First(k=>(int)cache[k]>=0);int original=(int)cache[key];
            cache[key]=original+1;Assert.Throws<AssertionException>(()=>FactBytes(locations,true));cache[key]=original;
            var fifo=typeof(TerrainLocations).GetField("footprintOrder",F).GetValue(locations);var fifoType=fifo.GetType();var first=fifoType.GetMethod("Dequeue").Invoke(fifo,null);fifoType.GetMethod("Enqueue").Invoke(fifo,new[]{cache.Keys.Cast<object>().First(k=>!k.Equals(first))});
            Assert.Throws<AssertionException>(()=>FactBytes(locations,true));fifoType.GetMethod("Clear").Invoke(fifo,null);foreach(var k in cache.Keys)fifoType.GetMethod("Enqueue").Invoke(fifo,new[]{k});
            var changed=new TerrainLocations(new NavGeometry(20,Array.Empty<NavObstacle>(),1),Array.Empty<MapSupport>(),Array.Empty<NavSurfaceTransition>());
            Assert.False(before.SequenceEqual(FactBytes(changed,true)),"Declared geometry and support state remain included");
            var mode=typeof(TerrainLocations).GetField("footprintOrder",F);mode.SetValue(changed,null);Assert.Throws<AssertionException>(()=>FactBytes(changed,true));
        }
        private sealed class FactCycle{public FactCycle Next;}
        [Test] public void IndependentOracleOwnedFacadeBackrefPreservesValuesAliasesAndManagedCycleDiagnostics()
        {
            var budget=new NavigationRetentionBudget();Assert.True(budget.TryOpenScope(NavigationPreparationKind.Admission,1,1,out var scope));NavigationProfile first=null,second=null;NavLiveUnitStorage unit=null;NavGeometry ownedGeometry=null;NavPolygon ownedPolygon=null;
            try{
                first=NavigationProfile.CopyOwned(PlayableProfile.Default.Navigation,scope.OwnedReservation());var data=PlayableProfile.Default.CopyData();data.revision++;data.tankSpeed*=1.1;second=NavigationProfile.CopyOwned(PlayableProfile.Create(data).Navigation,scope.OwnedReservation());
                foreach(var value in new object[]{first,first.StorageRoot,second,second.StorageRoot})CollectionAssert.AreEqual(FactBytes(value,true,false),FactBytes(value,true,true));
                CollectionAssert.AreNotEqual(FactBytes(first,true),FactBytes(second,true));
                unit=NavLiveUnitStorage.CreateOwned(1,new NavPoint(-2,0),1,1,1,scope.OwnedReservation());foreach(var value in new object[]{unit,unit.Unit})CollectionAssert.AreEqual(FactBytes(value,true,false),FactBytes(value,true,true));var priorUnit=FactBytes(unit.Unit,true);unit.Unit.Team++;CollectionAssert.AreNotEqual(priorUnit,FactBytes(unit.Unit,true));
                ownedPolygon=NavPolygon.CreateOwned(new[]{new NavPoint(-1,-1),new NavPoint(1,-1),new NavPoint(1,1),new NavPoint(-1,1)},scope.OwnedReservation());ownedGeometry=NavGeometry.CopyOwned(new NavGeometry(20,new[]{new NavObstacle(ownedPolygon)},1),scope.OwnedReservation());foreach(var value in new object[]{ownedPolygon,ownedPolygon.StorageRoot,ownedGeometry,ownedGeometry.StorageRoot})CollectionAssert.AreEqual(FactBytes(value,true,false),FactBytes(value,true,true));
                var geometry=new NavGeometry(20,Array.Empty<NavObstacle>(),1);var a=new NavigationRequest(1,1,1,1,PlayableProfile.Default.Navigation,geometry,new NavPoint(-2,0),new NavPoint(2,0));var b=new NavigationRequest(1,1,1,1,PlayableProfile.Default.Navigation,geometry,new NavPoint(-2,0),new NavPoint(2,0));
                CollectionAssert.AreNotEqual(FactBytes(new[]{a,a},true),FactBytes(new[]{a,b},true));
                var left=new AuthoritySlotMap<int,int>();var right=new AuthoritySlotMap<int,int>();foreach(var map in new[]{left,right}){map.Add(1,10);map.Add(2,20);}left.Remove(1);left.Remove(2);right.Remove(2);right.Remove(1);CollectionAssert.AreNotEqual(FactBytes(left,true),FactBytes(right,true));
                var cycle=new FactCycle();cycle.Next=cycle;StringAssert.Contains("reference cycle",Assert.Throws<InvalidOperationException>(()=>FactBytes(cycle,true)).Message);
            }finally{first?.StorageRoot.Release();second?.StorageRoot.Release();unit?.Release();ownedGeometry?.StorageRoot.Release();ownedPolygon?.StorageRoot.Release();scope.Discard();}Assert.Zero(budget.PhysicalBytes);Assert.Zero(budget.HeldBytes);Assert.Zero(budget.ActiveScopes);
        }
        [Test] public void IndependentOraclePackedHostLifecycleIgnoresOnlyCreatorRetirement()
        {
            var budget=new NavigationRetentionBudget();Assert.True(budget.TryOpenScope(NavigationPreparationKind.Admission,1,1,out var scope));
            NavigationHostRoot root=null;
            try{
                root=NavigationHostRoot.CreateOwned(scope.OwnedReservation());
                var lifecycle=typeof(NavigationHostRoot).GetField("lifecycle",F);byte original=(byte)lifecycle.GetValue(root);int refs=root.References;
                var before=ExactOracle(root);
                try{
                    lifecycle.SetValue(root,(byte)(original^2));CollectionAssert.AreEqual(before,ExactOracle(root));Assert.AreEqual(refs,root.References);
                    foreach(byte bit in new byte[]{1,4,8,16,32,64,128}){
                        lifecycle.SetValue(root,(byte)(original^bit));CollectionAssert.AreNotEqual(before,ExactOracle(root),"Retain noncreator lifecycle bit "+bit);
                    }
                }finally{lifecycle.SetValue(root,original);}
                var epoch=typeof(NavigationHostRoot).GetField("<Epoch>k__BackingField",F);var oldEpoch=epoch.GetValue(root);
                try{epoch.SetValue(root,(long)oldEpoch+1);CollectionAssert.AreNotEqual(before,ExactOracle(root),"Host metadata remains visible");}finally{epoch.SetValue(root,oldEpoch);}
                var delivered=typeof(NavigationHostRoot).GetField("<Delivered>k__BackingField",F);var prior=root.Delivered;root.Requests.Retain();
                try{delivered.SetValue(root,root.Requests);CollectionAssert.AreNotEqual(before,ExactOracle(root),"Owned payload aliases remain visible");}finally{delivered.SetValue(root,prior);root.Requests.Release();}
                CollectionAssert.AreEqual(before,ExactOracle(root));Assert.AreEqual(refs,root.References);
                var references=typeof(NavOwnedStorage).GetField("references",F);
                try{references.SetValue(root,0);Assert.Throws<AssertionException>(()=>FactBytes(root,true));}finally{references.SetValue(root,refs);}
                CollectionAssert.AreEqual(before,ExactOracle(root));
            }finally{root?.ReleaseStorage();scope.Discard();}
            Assert.Zero(budget.PhysicalBytes);Assert.Zero(budget.HeldBytes);Assert.Zero(budget.ActiveScopes);
        }
        private sealed class WrongRoleMetadataFacade:INavMetadataFacade
        {
            internal NavOwnedStorage Owner;public NavOwnedStorage StorageRoot=>Owner;public NavMetadataRole MetadataRole=>NavMetadataRole.GraphProfile;
        }
        [Test] public void IndependentOracleMetadataBackrefsValidateExactOwnersRolesAndPayload()
        {
            var budget=new NavigationRetentionBudget();Assert.True(budget.TryOpenScope(NavigationPreparationKind.Reconstruction,1,1,out var scope));
            var c=new NavClearanceProfile("ground",1,"ground",1,.25);var p=new NavGraphProfile(new string('c',64),"distance",1,1);var limits=new NavGraphCompileLimits(64,64,256);
            NavGraphMetadata a=null,b=null;LayeredNavigationProvider provider=null;NavScheduledRequest recipe=null;NavRouteSubscription standalone=null;
            try{
                a=NavGraphMetadata.CopyOwned(c,p,limits,scope.OwnedReservation());b=NavGraphMetadata.CopyOwned(c,p,limits,scope.OwnedReservation());
                foreach(var value in new object[]{a,a.Clearance,a.Profile,a.Limits})ExactOracle(value);
                CollectionAssert.AreNotEqual(ExactOracle(new object[]{a.Clearance,a.Clearance}),ExactOracle(new object[]{a.Clearance,b.Clearance}),"Distinct equal owners retain distinct aliases");
                CollectionAssert.AreNotEqual(ExactOracle(new object[]{a.Clearance,a.Profile}),ExactOracle(new object[]{a.Profile,a.Clearance}),"Roles remain distinct");
                var fake=new NavClearanceProfile(c.Id,c.Revision,c.MobilityClass,c.MobilityRevision,c.Radius){MetadataOwner=a};Assert.Throws<AssertionException>(()=>FactBytes(fake,true));
                foreach(var plain in new object[]{c,p,limits})ExactOracle(plain);
                var ownedFacts=ExactOracle(a);
                try{a.Clearance.MetadataOwner=null;CollectionAssert.AreNotEqual(ownedFacts,ExactOracle(a),"Losing an owned graph backreference remains visible");}finally{a.Clearance.MetadataOwner=a;}
                try{a.Clearance.MetadataOwner=b;Assert.Throws<AssertionException>(()=>FactBytes(a.Clearance,true));}finally{a.Clearance.MetadataOwner=a;}
                Assert.Throws<AssertionException>(()=>FactBytes(new WrongRoleMetadataFacade{Owner=a},true));
                var refs=typeof(NavOwnedStorage).GetField("references",F);int priorRefs=a.References;
                try{refs.SetValue(a,0);Assert.Throws<AssertionException>(()=>FactBytes(a.Clearance,true));}finally{refs.SetValue(a,priorRefs);}
                var radius=typeof(NavClearanceProfile).GetField("<Radius>k__BackingField",F);var before=ExactOracle(a);var prior=radius.GetValue(a.Clearance);
                try{radius.SetValue(a.Clearance,.5d);CollectionAssert.AreNotEqual(before,ExactOracle(a),"Metadata payload remains visible");}finally{radius.SetValue(a.Clearance,prior);}
                var input=NavigationAdmission.CertifiedFlatProvider(new NavGeometry(2,Array.Empty<NavObstacle>(),1));provider=LayeredNavigationProvider.CopyOwned(input,scope.OwnedReservation());
                var origin=new NavLocation(new NavPoint(-1,0),"flat");var goal=new NavLocation(new NavPoint(1,0),"flat");var sub=new NavRouteSubscription(1,1,1,1,0,1,1,0,1,1,1,origin,goal,null);
                recipe=NavScheduledRequest.CopyOwned(new NavScheduledRequest(input,c,p,limits,null,sub,64,true),provider,scope.OwnedReservation());
                foreach(var value in new object[]{recipe,recipe.Clearance,recipe.Profile,recipe.Subscription,recipe.Limits})ExactOracle(value);
                standalone=NavRouteSubscription.CopyOwned(sub,scope.OwnedReservation());ExactOracle(standalone);ExactOracle(standalone.MetadataOwner);
                var cycle=new FactCycle();cycle.Next=cycle;StringAssert.Contains("reference cycle",Assert.Throws<InvalidOperationException>(()=>FactBytes(cycle,true)).Message);
            }finally{standalone?.MetadataOwner.Release();recipe?.StorageRoot.Release();provider?.StorageRoot.Release();a?.Release();b?.Release();scope.Discard();}
            Assert.Zero(budget.PhysicalBytes);Assert.Zero(budget.HeldBytes);Assert.Zero(budget.ActiveScopes);
        }
        [Test] public void IndependentOracleMailboxRotationRetainsPayloadAliasesAndChecksBacking()
        {
            var a=new NavigationSession(1,new NavGeometry(20,Array.Empty<NavObstacle>(),1),PlayableProfile.Default.Navigation);var b=new NavigationSession(1,new NavGeometry(20,Array.Empty<NavObstacle>(),1),PlayableProfile.Default.Navigation);
            try{
                foreach(var nav in new[]{a,b}){nav.Crowd.Add(1,new NavPoint(-5,0));Assert.True(nav.Move(1,new NavPoint(5,0)));Assert.True(nav.Requests.TryDequeue(out var request));Assert.True(nav.Requests.TryEnqueue(request));}
                Assert.True(a.Requests.TryDequeue(out var extra));Assert.True(a.Requests.TryEnqueue(extra));var left=FactBytes(a,true);var right=FactBytes(b,true);int diff=Enumerable.Range(0,Math.Min(left.Length,right.Length)).FirstOrDefault(i=>left[i]!=right[i]);if(!left.SequenceEqual(right))TestContext.WriteLine("MAILBOX_FIRST_DIFF="+diff+" left="+Encoding.UTF8.GetString(left,Math.Max(0,diff-180),Math.Min(360,left.Length-Math.Max(0,diff-180)))+" right="+Encoding.UTF8.GetString(right,Math.Max(0,diff-180),Math.Min(360,right.Length-Math.Max(0,diff-180))));CollectionAssert.AreEqual(left,right,"same logical FIFO/owner aliases after different ring rotation");CollectionAssert.AreEqual(FactBytes(a,true,false),FactBytes(a,true,true));
                var owners=(NavOwnedStorage[])typeof(NavMailbox<NavigationRequest>).GetField("slotOwners",F).GetValue(a.Requests);int head=(int)typeof(NavMailbox<NavigationRequest>).GetField("head",F).GetValue(a.Requests);var owner=owners[head];Assert.NotNull(owner);try{owners[head]=null;Assert.Throws<AssertionException>(()=>FactBytes(a,true));}finally{owners[head]=owner;}
                foreach(var box in new object[]{a.Requests,a.Answers})foreach(var name in new[]{"authorityGate","validateEnqueue","acceptedEnqueue","publicTake","ownerSelector"}){var field=box.GetType().GetField(name,F);var prior=field.GetValue(box);try{field.SetValue(box,name=="authorityGate"?new object():prior==null?(box is NavMailbox<NavigationAnswer>?(object)(Action<NavigationAnswer>)(_=>{}):(object)(Action<NavigationRequest>)(_=>{})):null);Assert.Throws<AssertionException>(()=>FactBytes(a,true),name);}finally{field.SetValue(box,prior);}}
                Assert.AreEqual(NavigationStorageOwnershipTests.UniqueWithSession(a),a.PhysicalHostBudget.PhysicalBytes);Assert.AreEqual(NavigationStorageOwnershipTests.UniqueWithSession(b),b.PhysicalHostBudget.PhysicalBytes);
            }finally{a.DestroyNavigationAuthority();b.DestroyNavigationAuthority();Assert.Zero(a.PhysicalHostBudget.PhysicalBytes);Assert.Zero(b.PhysicalHostBudget.PhysicalBytes);}
        }
        [Test] public void IndependentOracleCommandSlotsPreserveFreeOrderAndValidateActualHashChains()
        {
            var budget=new NavigationRetentionBudget();Assert.True(budget.TryOpenScope(NavigationPreparationKind.Admission,1,1,out var scope));NavigationCommandSlots<int,long> a=null,b=null;
            try{
                a=NavigationCommandSlots<int,long>.CreateOwned(4,scope.OwnedReservation());b=NavigationCommandSlots<int,long>.CreateOwned(4,scope.OwnedReservation());foreach(var map in new[]{a,b}){map.AddPreparing(1,10);map.AddPreparing(2,20);}a.Remove(1);a.Remove(2);b.Remove(2);b.Remove(1);
                CollectionAssert.AreNotEqual(FactBytes(a,true),FactBytes(b,true),"identical empty values must preserve free LIFO");CollectionAssert.AreEqual(FactBytes(a,true,false),FactBytes(a,true,true));a.AddPreparing(3,30);b.AddPreparing(3,30);CollectionAssert.AreEqual(a.ToArray(),b.ToArray());CollectionAssert.AreNotEqual(FactBytes(a,true),FactBytes(b,true),"same values occupy different authoritative slots");
                var buckets=(int[])typeof(NavigationCommandSlots<int,long>).GetField("buckets",F).GetValue(a);int original=buckets[0];try{buckets[0]=buckets[3];Assert.Throws<AssertionException>(()=>FactBytes(a,true));}finally{buckets[0]=original;}
            }finally{a?.ReleaseOwner();b?.ReleaseOwner();scope.Discard();}Assert.Zero(budget.PhysicalBytes);Assert.Zero(budget.HeldBytes);Assert.Zero(budget.ActiveScopes);
        }
        private sealed class MailboxFacts
        {
            internal object Mailbox,Retention;internal Array Items,Retained,Slots;internal int Head,Count,Capacity;
        }
        internal static byte[] FactBytes(object value,bool authority=false,bool cachedNames=true,IDictionary<long,string> positions=null,bool restoreProjection=false)
        {
            var identities=new Dictionary<object,int>(FactReferenceIdentity.Instance);var active=new HashSet<object>(FactReferenceIdentity.Instance);var path=new List<string>();
            var mailboxes=new Dictionary<object,MailboxFacts>(FactReferenceIdentity.Instance);var boundArrays=new Dictionary<object,string>(FactReferenceIdentity.Instance);var transports=new Dictionary<object,NavigationHostRequest[]>(FactReferenceIdentity.Instance);var linkedRequests=new HashSet<object>(FactReferenceIdentity.Instance);
            using(var memory=new MemoryStream())using(var writer=new BinaryWriter(memory)){
                object Read(object target,string field)=>target.GetType().GetField(field,F|BindingFlags.Public).GetValue(target);
                void ValidateCombatBridges(PlayableDomain domain)
                {
                    void Validate(object domainAlias,object authorityAlias,string ownersField)
                    {
                        Assert.AreSame(domainAlias,authorityAlias,"Authority and Domain must share one motion bridge");
                        if(domainAlias==null)return; // Cold restore rebinds on first authority delivery.
                        Assert.AreSame(domain,Read(domainAlias,"domain"));
                        var bridgeOwners=(Func<IReadOnlyList<PlayableAiOwnerLoop>>)Read(domainAlias,ownersField);
                        var domainOwners=(Func<IReadOnlyList<PlayableAiOwnerLoop>>)Read(domain,"combatExecutionOwners");
                        CollectionAssert.AreEqual(domainOwners(),bridgeOwners(),"Bridge owners are the actual live scheduler owners");
                    }
                    Validate(Read(domain,"combatAirMotionAuthority"),Read(domain,"airAuthority"),"owners");
                    Validate(Read(domain,"combatMotionAuthority"),Read(domain.Navigation,"motionAuthority"),"currentOwners");
                }
                void BindMailbox(object box,NavigationSession session,bool answers){
                    if(mailboxes.ContainsKey(box))return;
                    var c=new MailboxFacts{Mailbox=box,Items=(Array)Read(box,"items"),Slots=(Array)Read(box,"slotOwners"),Retention=Read(box,"retention"),Head=(int)Read(box,"head"),Count=(int)Read(box,"count"),Capacity=(int)Read(box,"capacity")};
                    Assert.AreSame(Read(session,"transportGate"),Read(box,"authorityGate"),"mailbox authority gate");
                    var transport=Read(session,"transportOwner");
                    void Binding(string field,string method){var callback=Read(box,field) as Delegate;if(method==null){Assert.Null(callback,field);return;}Assert.NotNull(callback,field);Assert.AreEqual(1,callback.GetInvocationList().Length,field);Assert.AreSame(transport,callback.Target,field);Assert.AreEqual(typeof(NavigationTransportOwner).GetMethod(method,F|BindingFlags.Public),callback.Method,field);}
                    Binding("validateEnqueue",answers?"ValidateAnswer":"Validate");Binding("acceptedEnqueue",answers?"AcceptAnswer":null);Binding("publicTake",answers?null:"Transfer");
                    var selector=Read(box,"ownerSelector") as Delegate;Assert.NotNull(selector);Assert.AreEqual(1,selector.GetInvocationList().Length);var selectorMethod=selector.Method;Assert.True(selectorMethod.Name.StartsWith("<InitializeAnswerRetention>",StringComparison.Ordinal));var declaring=selectorMethod.DeclaringType;while(declaring!=null&&declaring!=typeof(NavigationSession))declaring=declaring.DeclaringType;Assert.AreEqual(typeof(NavigationSession),declaring);Assert.AreEqual(typeof(NavOwnedStorage),selectorMethod.ReturnType);var parameters=selectorMethod.GetParameters();Assert.AreEqual(1,parameters.Length);Assert.AreEqual(answers?typeof(NavigationAnswer):typeof(NavigationRequest),parameters[0].ParameterType);
                    Assert.That(c.Capacity,Is.InRange(1,4096));Assert.That(c.Count,Is.InRange(0,c.Capacity));Assert.That(c.Head,Is.InRange(0,c.Capacity-1));Assert.Zero((int)Read(box,"transferThread"));Assert.True(c.Items.Length==0&&c.Count==0||c.Items.Length==c.Capacity);
                    if(c.Retention!=null){c.Retained=(Array)Read(c.Retention,"Owners");Assert.AreEqual(c.Capacity,c.Retained.Length);boundArrays[c.Retained]="retained-mailbox-owners";if(answers){var backing=Read(c.Retention,"backing") as NavigationAnswerMailboxBacking;Assert.NotNull(backing);Assert.AreSame(c.Items,backing.Items);}}
                    if(c.Slots!=null){Assert.AreEqual(c.Capacity,c.Slots.Length);boundArrays[c.Slots]="controlled-mailbox-owners";}
                    if(!answers&&Read(session,"groupCommandBacking") is NavigationCommandAuthority command){Assert.AreSame(command.Mailbox,c.Items);Assert.AreSame(command.MailboxOwners,c.Slots);}
                    boundArrays[c.Items]="logical-mailbox-items";mailboxes.Add(box,c);
                }
                void BindSession(NavigationSession session){
                    BindMailbox(session.Requests,session,false);BindMailbox(session.Answers,session,true);
                    Assert.AreSame(session,session.Crowd.StorageSource,"Crowd storage must stay bound to its current session");
                    if(restoreProjection&&Read(session,"groupCommandBacking") is NavigationCommandAuthority backing&&backing.CrowdNames!=null)
                    {
                        var names=backing.CrowdNames;
                        Assert.True(names.BelongsTo(session.PhysicalHostBudget));
                        CollectionAssert.AreEqual(session.Crowd.Units.Select(unit=>unit.Id).OrderBy(id=>id).ToArray(),names.Keys);
                        foreach(var name in names.Names)
                            if(name.Owner!=null)Assert.True(name.Owner.BelongsTo(session.PhysicalHostBudget));
                    }
                    if(Read(session,"authorityOwners") is NavigationAuthorityOwners root)
                    {
                        Assert.Greater(root.References,0,"The session must retain its live authority owner");
                        Assert.AreSame(Read(session,"geometry"),root.Geometry.Facade);
                        Assert.AreSame(Read(session,"navigationGeometry"),root.NavigationGeometry.Facade);
                        Assert.AreSame(Read(session,"profile"),root.Profile.Facade);
                    }
                    if(Read(session,"groups") is NavigationCommandSlots<long,GroupOrderState> ownedGroups)foreach(var group in ownedGroups){Assert.True(ownedGroups.OwnerFor(group.Key) is NavigationLiveGroup);var live=(NavigationLiveGroup)ownedGroups.OwnerFor(group.Key);Assert.True(live.BelongsToSession(session));Assert.Greater(live.References,0);}
                    var transport=(NavigationTransportOwner)Read(session,"transportOwner");if(transport==null||transports.ContainsKey(transport))return;var rows=new List<NavigationHostRequest>();var seen=new HashSet<object>(FactReferenceIdentity.Instance);NavigationHostRequest prior=null;
                    for(var row=(NavigationHostRequest)Read(transport,"first");row!=null;row=row.TransportNext){Assert.True(seen.Add(row),"transport cycle");Assert.AreSame(transport,row.TransportOwner);Assert.AreSame(prior,row.TransportPrevious);Assert.True(row.TransportExternal||row.TransportAnswers>0);Assert.Greater(row.References,0);rows.Add(row);linkedRequests.Add(row);prior=row;}
                    transports.Add(transport,rows.OrderBy(row=>row.Request.Session).ThenBy(row=>row.Request.Request).ThenBy(row=>row.Request.Entity).ToArray());
                }
                void Mailbox(MailboxFacts c){
                    writer.Write(c.Capacity);writer.Write(c.Items.Length);writer.Write((bool)Read(c.Mailbox,"closed"));writer.Write(c.Count);writer.Write(c.Retention!=null);writer.Write(c.Slots!=null);Visit(c.Retention);
                    var occupied=new bool[c.Capacity];for(int i=0;i<c.Count;i++){int slot=(c.Head+i)%c.Capacity;occupied[slot]=true;var item=c.Items.GetValue(slot);NavOwnedStorage expected=item is NavigationRequest request?request.StorageOwner:item is NavigationAnswer answer?answer.StorageOwner??(NavOwnedStorage)answer.Request.StorageOwner:null;var retained=c.Retained?.GetValue(slot);var owned=c.Slots?.GetValue(slot);if(c.Retained!=null)Assert.AreSame(expected,retained);if(c.Slots!=null)Assert.AreSame(expected,owned);Visit(item);Visit(retained);Visit(owned);}
                    for(int i=0;i<c.Capacity;i++)if(!occupied[i]){
                        if(i<c.Items.Length&&c.Items.GetValue(i)!=null)Assert.Fail("Unoccupied mailbox item at "+i);
                        if(c.Retained?.GetValue(i)!=null)Assert.Fail("Unoccupied mailbox retention at "+i);
                        if(c.Slots?.GetValue(i)!=null)Assert.Fail("Unoccupied mailbox slot has an owner at "+i);
                    }
                }
                void Slots(object value){
                    var keys=(Array)Read(value,"keys");var values=(Array)Read(value,"values");var edges=(Array)Read(value,"edges");var live=(bool[])Read(value,"live");var free=(int[])Read(value,"free");var next=(int[])Read(value,"next");var buckets=(int[])Read(value,"buckets");int length=(int)Read(value,"length"),count=(int)Read(value,"count"),freeCount=(int)Read(value,"freeCount"),capacity=keys.Length;bool reference=(bool)Read(value,"referenceKeys");
                    foreach(var array in new Array[]{values,edges,live,free,next,buckets})Assert.AreEqual(capacity,array.Length);Assert.That(length,Is.InRange(0,capacity));Assert.That(count,Is.InRange(0,length));Assert.AreEqual(length-count,freeCount);writer.Write(((NavOwnedStorage)value).StorageBytes);writer.Write(capacity);writer.Write(length);writer.Write(count);writer.Write(reference);
                    var holes=new bool[length];for(int i=0;i<freeCount;i++){int slot=free[i];Assert.That(slot,Is.InRange(0,length-1));Assert.False(live[slot]);Assert.False(holes[slot]);holes[slot]=true;writer.Write(slot);}
                    object emptyKey=keys.GetType().GetElementType().IsValueType?Activator.CreateInstance(keys.GetType().GetElementType()):null,emptyValue=values.GetType().GetElementType().IsValueType?Activator.CreateInstance(values.GetType().GetElementType()):null;
                    int occupied=0;
                    for(int i=0;i<capacity;i++){
                        writer.Write(live[i]);
                        if(live[i]){
                            if(i>=length)Assert.Fail("Live command slot outside the allocated prefix: "+i);
                            occupied++;
                            Visit(keys.GetValue(i));Visit(values.GetValue(i));Visit(edges.GetValue(i));
                        }else{
                            if(i<length&&!holes[i])Assert.Fail("Untracked free command slot at "+i);
                            if(!Equals(emptyKey,keys.GetValue(i))||!Equals(emptyValue,values.GetValue(i))||edges.GetValue(i)!=null)
                                Assert.Fail("Free command slot retains payload at "+i);
                        }
                    }
                    Assert.AreEqual(count,occupied);
                    var indexed=new bool[length];var unique=new HashSet<object>(reference?FactReferenceIdentity.Instance:EqualityComparer<object>.Default);for(int b=0;b<capacity;b++)for(int at=buckets[b];at>=0;at=next[at]){Assert.Less(at,length);Assert.True(live[at]);Assert.False(indexed[at],"hash chain duplicate/cycle");indexed[at]=true;var key=keys.GetValue(at);Assert.True(unique.Add(key));int hash=reference?System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key):key.GetHashCode();Assert.AreEqual(b,(hash&int.MaxValue)%capacity);}for(int i=0;i<length;i++)Assert.AreEqual(live[i],indexed[i]);
                }
                void Name(string name){if(cachedNames)writer.Write(NameBytes(name));else writer.Write(name);}
                void Visit(object v){
                    if(positions!=null)positions[memory.Position]=string.Join(" -> ",path);
                    if(v==null){VisitValue(v);return;}
                    var type=v.GetType();
                    if(authority&&v is INavMetadataFacade metadata)ValidateMetadataFacade(metadata);
                    if(authority&&v is INavStorageFacade liveFacade)ValidateLiveArrivalFacade(liveFacade);
                    if(v is IntPtr||v is UIntPtr||v is System.Reflection.Pointer||type.IsPointer)throw new InvalidOperationException("Independent oracle native pointer: "+string.Join(" -> ",path)+" -> "+type.FullName);
                    if(path.Count>128)throw new InvalidOperationException("Independent oracle traversal depth: "+string.Join(" -> ",path));
                    bool track=!type.IsValueType&&!(v is string)&&!identities.ContainsKey(v);
                    // Owned metadata was independently matched to its exact live field/role above.
                    if(track&&active.Contains(v)&&v is INavStorageFacade facade&&facade.StorageRoot is NavOwnedStorage root&&(FactOwnsExactFacade(root,v)||authority&&v is INavMetadataFacade)&&identities.TryGetValue(root,out int ownerId)){
                        if(cachedNames)writer.Write(TypeName(type));else writer.Write(type.FullName);writer.Write("owner-facade-backref");writer.Write(ownerId);if(authority&&v is INavMetadataFacade typedMetadata)writer.Write((int)typedMetadata.MetadataRole);return;
                    }
                    if(track&&!active.Add(v))throw new InvalidOperationException("Independent oracle reference cycle: "+string.Join(" -> ",path)+" -> "+type.FullName);
                    path.Add(type.FullName);try{VisitValue(v);}finally{path.RemoveAt(path.Count-1);if(track)active.Remove(v);}
                }
                void VisitValue(object v){
                    if(v==null){writer.Write("null");return;}
                    if(authority&&v is NavigationHostRoot retainedHost)Assert.Greater(retainedHost.References,0,"Retained host root requires positive references");
                    var t=v.GetType();if(cachedNames)writer.Write(TypeName(t));else Name(t.FullName);
                    if(v is string str){writer.Write(str);return;}if(v is double number){writer.Write(number);return;}
                    if(v is int integer){writer.Write(integer);return;}if(v is long wide){writer.Write(wide);return;}if(v is bool flag){writer.Write(flag);return;}if(v is byte octet){writer.Write(octet);return;}if(v is sbyte signedByte){writer.Write(signedByte);return;}if(v is short narrow){writer.Write(narrow);return;}if(v is ushort unsignedNarrow){writer.Write(unsignedNarrow);return;}if(v is uint unsigned){writer.Write(unsigned);return;}if(v is ulong unsignedWide){writer.Write(unsignedWide);return;}if(v is float single){writer.Write(single);return;}if(v is decimal precise){writer.Write(precise);return;}if(v is char character){writer.Write(character);return;}
                    if(t.IsEnum){writer.Write(Convert.ToInt32(v));return;}
                    if(v is IEnumerable<byte> raw){var bytes=v as byte[]??raw.ToArray();writer.Write(bytes.Length);writer.Write(bytes);return;}
                    // Geometry/request and session/port ownership aliases are operational authority. Others
                    // are values or views; profile object aliases do not change execution.
                    // Owned storage is an identity graph as well. Runtime transport
                    // links may cycle; read each owner once and retain alias IDs.
                    if(authority&&(v is NavGeometry||v is NavigationRequest||v is NavOwnedStorage||v is NavigationSession||v is NavigationRoutePort||v is NavCrowd)){if(identities.TryGetValue(v,out var identity)){writer.Write(identity);return;}writer.Write(identities.Count);identities.Add(v,identities.Count);}
                    if(authority&&v is NavigationSession session)BindSession(session);
                    if(authority&&v is NavigationMotionSources sources)
                        Assert.Greater(sources.References,0,"Live Native motion sources must remain retained");
                    if(authority&&restoreProjection&&v is NavigationCrowdNameBacking liveNames)
                    {
                        // This mutable live backing is rebuilt from the actor names.
                        // BODY owner aliases are visited on the saved actors themselves.
                        Assert.Greater(liveNames.References,0);
                        Assert.AreEqual(liveNames.Keys.Length*3,liveNames.Names.Length);
                        writer.Write(liveNames.StorageBytes);
                        Visit(liveNames.Keys);
                        for(int i=0;i<liveNames.Names.Length;i++)
                        {
                            var name=liveNames.Names[i];
                            string resolved=name.Resolve();
                            // The first slot is the surface at the last backing
                            // refresh. Motion may cross a portal before the next
                            // refresh. The actor's actual surface is visited above
                            // through the live crowd and also in the BODY graph.
                            if(i%3==0)continue;
                            writer.Write((int)name.Role);
                            writer.Write(name.Index);
                            path.Add("actor "+liveNames.Keys[i/3]+(i%3==1?" goal":" failed goal"));
                            try{Visit(resolved);}finally{path.RemoveAt(path.Count-1);}
                        }
                        return;
                    }
                    if(authority&&v is PlayableDomain domain)ValidateCombatBridges(domain);
                    if(authority&&mailboxes.TryGetValue(v,out var mailbox)){Mailbox(mailbox);return;}
                    if(authority&&v is Array bound&&boundArrays.TryGetValue(bound,out string role)){writer.Write(role);writer.Write(bound.Length);return;}
                    if(authority&&v is NavigationTransportOwner transport&&transports.TryGetValue(transport,out var transferred)){writer.Write(transport.StorageBytes);writer.Write(transferred.Length);foreach(var row in transferred)Visit(row);return;}
                    if(authority&&t.IsGenericType&&t.GetGenericTypeDefinition()==typeof(NavigationCommandSlots<,>)){Slots(v);return;}
                    if(authority&&v is NavigationLiveProbeAnswers fifo){writer.Write(fifo.StorageBytes);writer.Write(fifo.Capacity);writer.Write(fifo.Count);for(int i=0;i<fifo.Count;i++)Visit(fifo.ReceiptAt(i));Visit(fifo.EmptyReset);Assert.Null(fifo.RetiredNext);var owners=(Array)Read(fifo,"owners");for(int i=fifo.Count;i<owners.Length;i++)Assert.Null(owners.GetValue(i));return;}
                    if(authority&&t.IsGenericType&&t.GetGenericTypeDefinition()==typeof(AuthoritySlotMap<,>)){
                        // Independent reflection over actual allocation state, never its
                        // CaptureLayout helper. The key->slot index is derived lookup.
                        Visit(t.GetField("slots",F).GetValue(v));Visit(t.GetField("free",F).GetValue(v));
                        var lookup=(IDictionary)t.GetField("index",F).GetValue(v);writer.Write(lookup.Count);
                        foreach(var key in lookup.Keys.Cast<object>().OrderBy(x=>Convert.ToString(x,CultureInfo.InvariantCulture),StringComparer.Ordinal)){Visit(key);Visit(lookup[key]);}return;
                    }
                    if(authority&&v is TerrainLocations terrainLocations){
                        bool enabled=ValidateFootprintCache(terrainLocations);
                        foreach(var field in Fields(t,true)){if(ExcludeField(field))continue;Name(field.Name);
                            if(field.Name=="footprints"||field.Name=="footprintOrder"){writer.Write("validated-pure-footprint-cache");writer.Write(enabled);continue;}
                            path.Add(field.Name);try{Visit(field.GetValue(v));}finally{path.RemoveAt(path.Count-1);}
                        }return;
                    }
                    if(cachedNames&&v is double[] doubles){writer.Write(doubles.Length);var name=TypeName(typeof(double));foreach(double item in doubles){writer.Write(name);writer.Write(item);}return;}
                    if(cachedNames&&v is int[] integers){writer.Write(integers.Length);var name=TypeName(typeof(int));foreach(int item in integers){writer.Write(name);writer.Write(item);}return;}
                    if(v is IEnumerable rows){var items=rows.Cast<object>().ToArray();if(t.IsGenericType&&t.GetGenericTypeDefinition()==typeof(HashSet<>))items=items.OrderBy(x=>Convert.ToString(x,CultureInfo.InvariantCulture)).ToArray();writer.Write(items.Length);foreach(var row in items)Visit(row);return;}
                    if(cachedNames){foreach(var reader in authority?Describe(t).Authority:Describe(t).Projection){
                        if(!authority&&restoreProjection&&RestoreRestartsProjection(t,reader.MemberName))continue;
                        if(authority&&restoreProjection&&t==typeof(NavigationRetentionBudget)&&reader.MemberName=="physical")continue;
                        writer.Write(reader.Name);if(linkedRequests.Contains(v)&&(reader.MemberName=="TransportNext"||reader.MemberName=="TransportPrevious")){writer.Write("validated-transport-link");continue;}var item=reader.Read(v);
                        // Same creator-handle rule as NavigationHostRoot.released above;
                        // packed lifecycle retains every policy and unknown bit except 2.
                        if(authority&&t==typeof(NavigationHostRoot)&&reader.MemberName=="lifecycle")item=(byte)((byte)item&~2);
                        path.Add(reader.MemberName);try{
                        if(authority&&reader.Ordered){var dictionary=(IDictionary)item;foreach(object knownKey in dictionary.Keys.Cast<object>().OrderBy(x=>Convert.ToInt32(x,CultureInfo.InvariantCulture))){Visit(knownKey);Visit(dictionary[knownKey]);}}else Visit(item);
                        }finally{path.RemoveAt(path.Count-1);}
                    }return;}
                    if(authority){foreach(var f in Fields(t,true)){
                        if(ExcludeField(f)||restoreProjection&&t==typeof(NavigationRetentionBudget)&&f.Name=="physical")continue;
                        Name(f.Name);if(linkedRequests.Contains(v)&&(f.Name=="TransportNext"||f.Name=="TransportPrevious")){writer.Write("validated-transport-link");continue;}var item=f.GetValue(v);
                        if(f.DeclaringType==typeof(NavigationHostRoot)&&f.Name=="lifecycle")item=(byte)((byte)item&~2);
                        path.Add(f.Name);try{
                        // Vision memory and crowd lookup tables do not use insertion order for decisions;
                        // all mutable facts/counters are still read independently.
                        if(OrderedByKey(t,f.Name)){var dictionary=(IDictionary)item;foreach(object knownKey in dictionary.Keys.Cast<object>().OrderBy(x=>Convert.ToInt32(x,CultureInfo.InvariantCulture))){Visit(knownKey);Visit(dictionary[knownKey]);}}else Visit(item);
                        }finally{path.RemoveAt(path.Count-1);}
                    }}else{
                        foreach(var prop in Properties(t)){
                            if(t==typeof(PlayableSnapshot)&&prop.Name==nameof(PlayableSnapshot.Sounds))continue;
                            if(restoreProjection&&RestoreRestartsProjection(t,prop.Name))continue;
                            Name(prop.Name);Visit(prop.GetValue(v));
                        }
                        foreach(var f in Fields(t,false)){Name(f.Name);Visit(f.GetValue(v));}
                    }
                }
                Visit(value);writer.Flush();return memory.ToArray();
            }
        }
        private static NavigationSession OracleSession(long generation=71)
            =>new NavigationSession(generation,new NavGeometry(20,Array.Empty<NavObstacle>(),1),new NavigationProfile());
        private static byte[] ExactOracle(object value)
        {
            var cached=FactBytes(value,true,true);
            CollectionAssert.AreEqual(FactBytes(value,true,false),cached,"Immutable metadata caches must preserve every byte");
            return cached;
        }
        [Test,Timeout(10000)] public void IndependentOracleTerminatesActualSessionPortCycleAndMatchesSeparateAllocations()
        {
            var a=OracleSession();var b=OracleSession();
            Assert.AreSame(a.RoutePort,a.RoutePort);Assert.AreNotSame(a.RoutePort,b.RoutePort);
            Assert.AreSame(a,typeof(NavigationRoutePort).GetField("session",F).GetValue(a.RoutePort));
            CollectionAssert.AreEqual(ExactOracle(a),ExactOracle(b));
            CollectionAssert.AreEqual(ExactOracle(a.RoutePort),ExactOracle(b.RoutePort));
            CollectionAssert.AreEqual(ExactOracle(new object[]{a,a.RoutePort,a}),ExactOracle(new object[]{b,b.RoutePort,b}));
        }
        [Test,Timeout(10000)] public void IndependentOracleDistinguishesPortBoundToOtherSameValuedSession()
        {
            var a=OracleSession();var b=OracleSession();var other=OracleSession();
            var ownA=a.RoutePort;var ownB=b.RoutePort;var otherPort=other.RoutePort;
            CollectionAssert.AreEqual(ExactOracle(a),ExactOracle(other),"Owners have equal values before corrupting ownership");
            typeof(NavigationSession).GetField("routePort",F).SetValue(b,otherPort);
            CollectionAssert.AreNotEqual(ExactOracle(a),ExactOracle(b),"A port referring to another equal-valued session must differ");
            CollectionAssert.AreNotEqual(ExactOracle(new object[]{a,ownA}),ExactOracle(new object[]{b,ownB}),"Repeated port aliases must retain ownership");
        }
        [Test,Timeout(10000)] public void IndependentOracleReadsIncludedSessionStateThroughPortAfterMutation()
        {
            var a=OracleSession();var port=a.RoutePort;var before=ExactOracle(port);
            typeof(NavigationSession).GetField("requestSequence",F).SetValue(a,17L);
            CollectionAssert.AreNotEqual(before,ExactOracle(port),"Session private sequence remains included through the backreference");
            before=ExactOracle(port);a.Crowd.Add(42,new NavPoint(1,2));
            CollectionAssert.AreNotEqual(before,ExactOracle(port),"First session definition must include crowd state");
            before=ExactOracle(port);Assert.True(a.Move(42,new NavPoint(4,2)));
            CollectionAssert.AreNotEqual(before,ExactOracle(port),"Pending request and mailbox state remain included");
            var differentGeneration=OracleSession(72);var otherPort=differentGeneration.RoutePort;
            CollectionAssert.AreNotEqual(ExactOracle(OracleSession()),ExactOracle(differentGeneration));
        }
        [Test] public void IndependentOracleRetainsGeometryAndRequestReferenceAliases()
        {
            var geometry=new NavGeometry(20,Array.Empty<NavObstacle>(),1);
            var duplicate=new NavGeometry(20,Array.Empty<NavObstacle>(),1);var profile=new NavigationProfile();
            CollectionAssert.AreEqual(ExactOracle(geometry),ExactOracle(duplicate));
            CollectionAssert.AreNotEqual(ExactOracle(new[]{geometry,geometry}),ExactOracle(new[]{geometry,duplicate}));
            NavigationRequest Request()=>new NavigationRequest(71,1,42,1,profile,geometry,new NavPoint(1,2),new NavPoint(4,2));
            var request=Request();var other=Request();CollectionAssert.AreEqual(ExactOracle(request),ExactOracle(other));
            CollectionAssert.AreNotEqual(ExactOracle(new[]{request,request}),ExactOracle(new[]{request,other}));
        }
        private sealed class ReferenceIdentityComparer : IEqualityComparer<object>
        {
            internal static readonly ReferenceIdentityComparer Instance=new ReferenceIdentityComparer();
            public new bool Equals(object a,object b)=>ReferenceEquals(a,b);
            public int GetHashCode(object value)=>System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        }
        private static void Equal(object a,object b,int tick,bool projections=true,Action<int> verifyOwnership=null)
        {
            foreach(var domain in new[]{a,b}){
                var navigation=Nav(domain);
                // Capture materializes the lazy host facade. Compare its live binding on both sides.
                _=navigation.RoutePort;
                if(verifyOwnership==null)
                    Assert.AreEqual(NavigationStorageOwnershipTests.UniqueWithSession(navigation),navigation.PhysicalHostBudget.PhysicalBytes,"independent reachable ownership tick "+tick);
                Assert.Zero(navigation.PhysicalHostBudget.HeldBytes);Assert.Zero(navigation.PhysicalHostBudget.ActiveScopes);
            }
            verifyOwnership?.Invoke(tick);
            // A cold session rebuilds its native worker cache lazily. The caller
            // accounts for those bytes separately from the persisted facts.
            bool separateWorkerOwnership=verifyOwnership!=null;
            var leftFacts=FactBytes(a,true,restoreProjection:separateWorkerOwnership);
            var rightFacts=FactBytes(b,true,restoreProjection:separateWorkerOwnership);
            if(!leftFacts.AsSpan().SequenceEqual(rightFacts)){
                string Hash(byte[] facts){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(facts));}
                var actual=Hash(leftFacts);var restored=Hash(rightFacts);
                int first=0;while(first<Math.Min(leftFacts.Length,rightFacts.Length)&&leftFacts[first]==rightFacts[first])first++;string Around(byte[] facts){int start=Math.Max(0,first-180);return start>=facts.Length?"<end>":Encoding.UTF8.GetString(facts,start,Math.Min(360,facts.Length-start));}TestContext.WriteLine("PRIMARY root fact byte="+first+" left="+Around(leftFacts)+" right="+Around(rightFacts));
                string Diff(object x,object y,string path,int depth){if(depth>4||x==null||y==null||x.GetType()!=y.GetType())return path;var type=x.GetType();if(type.IsPrimitive||type.IsEnum||x is string||x is decimal)return path+" ("+Convert.ToString(x,CultureInfo.InvariantCulture)+" -> "+Convert.ToString(y,CultureInfo.InvariantCulture)+")";if(x is IEnumerable)return path+" [ordered collection]";var changed=new List<string>();foreach(var f in Fields(type,true)){if(ExcludeField(f))continue;var l=f.GetValue(x);var r=f.GetValue(y);try{if(Facts(l,true)!=Facts(r,true))changed.Add(Diff(l,r,path+"."+f.Name,depth+1));}catch(InvalidOperationException diagnostic){changed.Add(path+"."+f.Name+" [diagnostic unavailable: "+diagnostic.Message+"]");}}return changed.Count==0?path+" [reference aliases]":string.Join("; ",changed);}
                TestContext.WriteLine("PRIMARY independent authority mismatch before capture tick="+tick+" actual="+actual+" restored="+restored);
                var diagnostic=Diff(a,b,"domain",0); // Capture itself can publish admission and traversal stamps.
                var byteEqual=Bytes(a).SequenceEqual(Bytes(b));TestContext.WriteLine("PRIMARY independent authority mismatch tick="+tick+" byteEqual="+byteEqual+" actual="+actual+" restored="+restored+" preCaptureFields="+diagnostic);
                Assert.Fail("Independent authority mismatch tick="+tick+" byteEqual="+byteEqual+" actual="+actual+" restored="+restored+" preCaptureFields="+diagnostic);
            }
            ExactByteAssert.AreEqual(Bytes(a),Bytes(b),"complete authority bytes at suffix tick "+tick);
            if(projections)foreach(PlayableOwner owner in new[]{PlayableOwner.Player,PlayableOwner.Enemy})
                ExactByteAssert.AreEqual(FactBytes(View(a,owner),restoreProjection:true),FactBytes(View(b,owner),restoreProjection:true),"fog projection "+owner+" tick "+tick);
        }
        private static void Suffix(object a,object b,int ticks=600,CertifiedWorldRoutes routes=null)
        {
            Action<int> ownership=routes==null?null:routes.VerifyOwnership;
            void Service(object world,int tick)
            {
                if(routes==null)Deliver(world,tick);
                else routes.Deliver((PlayableDomain)world,tick);
            }
            Equal(a,b,-1,verifyOwnership:ownership);
            for(int i=0;i<ticks;i++)
            {
                Service(a,i);Service(b,i);Call(a,"Step",1d/30);Call(b,"Step",1d/30);
                Equal(a,b,i,verifyOwnership:ownership);
            }
            var recaptured=(PlayableDomain)Restore(Bytes(b),((PlayableDomain)b).RoutingProfile);
            routes?.Add(recaptured);
            Equal(b,recaptured,ticks,verifyOwnership:ownership);
        }
        [Test] public void SlotMapMatchesUnityDictionaryMutationOrderAndRepeatedHydration()
        {
            var expected=new Dictionary<int,string>();var actual=new AuthoritySlotMap<int,string>();var rng=new Random(19092026);
            for(int step=0;step<2400;step++){
                int key=rng.Next(120),operation=rng.Next(10);string value="value-"+step;
                if(operation<5){expected[key]=value;actual[key]=value;}
                else if(operation<8)Assert.AreEqual(expected.Remove(key),actual.Remove(key));
                else if(operation==8&&!expected.ContainsKey(key)){expected.Add(key,value);actual.Add(key,value);}
                else if(step%79==0){expected.Clear();actual.Clear();}
                CollectionAssert.AreEqual(expected.ToArray(),actual.ToArray(),"framework order step "+step);
                if(step%17==0){var b=new AuthoritySlotMap<int,string>();foreach(var row in actual)b.Add(row.Key,row.Value);var layout=actual.CaptureLayout();b.RestoreLayout(layout);Assert.AreEqual(Facts(actual,true),Facts(b,true));Array.Clear(layout,0,layout.Length);actual=b;}
            }
            IDictionary nongeneric=actual;nongeneric[999]="fixture";Assert.AreEqual("fixture",nongeneric[999]);nongeneric.Remove(999);
            foreach(int key in actual.Keys.ToArray()){actual.Remove(key);expected.Remove(key);}Assert.Zero(actual.Count);Assert.Greater(actual.CaptureLayout()[0],0);
            actual.Add(1000,"after-empty");expected.Add(1000,"after-empty");CollectionAssert.AreEqual(expected.ToArray(),actual.ToArray());
            actual.Clear();CollectionAssert.AreEqual(new[]{0},actual.CaptureLayout());
        }
        [Test] public void IndependentOracleDistinguishesFreeStackAndMalformedLayoutsFailBeforeMutation()
        {
            var a=new AuthoritySlotMap<int,string>();var b=new AuthoritySlotMap<int,string>();
            for(int i=0;i<3;i++){a.Add(i,"v");b.Add(i,"v");}a.Remove(0);a.Remove(1);b.Remove(1);b.Remove(0);
            CollectionAssert.AreEqual(a.ToArray(),b.ToArray());Assert.AreNotEqual(Facts(a,true),Facts(b,true),"same live enumeration must not hide future insertion order");
            string before=Facts(a,true);foreach(var layout in new[]{new[]{3,0,0},new[]{3,-1,0},new[]{3,0,3},new[]{262145},new[]{2,0,1},Array.Empty<int>()}){Assert.Throws<ArgumentException>(()=>a.RestoreLayout(layout));Assert.AreEqual(before,Facts(a,true));}
            a.Add(8,"a");b.Add(8,"a");a.Add(9,"b");b.Add(9,"b");CollectionAssert.AreNotEqual(a.ToArray(),b.ToArray());
        }
        [Test] public void EntityChurnAndMultipleRallyCancellationKeepFutureExecutionOrder()
        {
            var p=PlayableProfile.Default;var a=New(p);Call(a,"AddCredits",PlayableOwner.Player,100000d);
            int first=Build(a,PlayableBuildingKind.Factory,1,PlayableOwner.Player),second=Build(a,PlayableBuildingKind.Factory,2,PlayableOwner.Player);
            NavPoint Free(PlayableEntityKind kind)=>Enumerable.Range(-40,81).SelectMany(x=>Enumerable.Range(-40,81).Select(z=>new NavPoint(x,z))).First(point=>Nav(a).Crowd.CanPlace(point,PlayableUnitRules.Radius(p,kind)));
            int removed=(int)Call(a,"SpawnUnit",Free(PlayableEntityKind.Tank),PlayableOwner.Player,PlayableEntityKind.Tank);Call(a,"Damage",removed,100000);
            Call(a,"Damage",first,100000);
            int collapseTicks=(int)Math.Ceiling(p.BuildingDestructionSeconds*30);
            for(int tick=0;tick<collapseTicks;tick++){Deliver(a,tick);Call(a,"Step",1d/30);}
            int replacement=Build(a,PlayableBuildingKind.Factory,1,PlayableOwner.Player);
            Call(a,"SpawnUnit",Free(PlayableEntityKind.Explorer),PlayableOwner.Player,PlayableEntityKind.Explorer);
            Assert.AreEqual(PlayableCommandStatus.Accepted,Send(a,20,PlayableCommandKind.SetRally,second,target:new NavPoint(-35,-35)));
            Assert.AreEqual(PlayableCommandStatus.Accepted,Send(a,21,PlayableCommandKind.SetRally,replacement,target:new NavPoint(-34,-35)));
            var b=Restore(Bytes(a),p);Equal(a,b,-1);Call(a,"CancelAllRally");Call(b,"CancelAllRally");Equal(a,b,0);
            var receipts=(PlayableCommandReceipt[])Call(a,"DrainRallyReceipts");var restored=(PlayableCommandReceipt[])Call(b,"DrainRallyReceipts");Assert.AreEqual(Facts(receipts),Facts(restored));Assert.AreEqual(2,receipts.Length);
            for(int i=0;i<600;i++){Deliver(a,i);Deliver(b,i);Call(a,"Step",1d/30);Call(b,"Step",1d/30);Equal(a,b,i);}
        }
        [Test] public void DetachedEmptyConstructorHasNoStarterSpawnsOrGenesisTicks()
        {
            var p=PlayableProfile.Default;var empty=Activator.CreateInstance(D,F,null,new object[]{p,71L,false,true,new NavGeometry(p.ArenaHalfExtent,PlayableMap.StaticObstacles(p),1)},null);
            Assert.Zero(Units(empty).Count);Assert.Zero(Buildings(empty).Count);Assert.Zero(Nav(empty).Crowd.Units.Count);Assert.Zero((long)D.GetProperty("Tick",F).GetValue(empty));Assert.AreEqual(1,D.GetField("nextId",F).GetValue(empty));
            Assert.Zero(((ICollection)D.GetField("projectiles",F).GetValue(empty)).Count);Assert.Zero(((IDictionary)D.GetField("visions",F).GetValue(empty)).Count);Assert.Zero(Nav(empty).Requests.Count);Assert.Zero(Nav(empty).Answers.Count);
        }
        [Test]
        public void ExplorerYieldEligibilitySurvivesExistingWorldSaveFields()
        {
            var profile=PlayableProfile.Default;
            var original=New(profile);
            var originalCrowd=Nav(original).Crowd;
            var explorer=originalCrowd.Units.First(unit=>originalCrowd.AllowsExplorerYield(unit.Id));
            var goal=new NavPoint(explorer.Position.X,explorer.Position.Z-3);
            Assert.AreEqual(PlayableCommandStatus.Applied,
                ((PlayableDomain)original).Apply(new PlayableCommand(71,1,"player-1",PlayableCommandKind.Move,new[]{explorer.Id},goal).AsHuman(),out _));
            var navigation=Nav(original);
            var kernel=new CertifiedRouteKernel();
            try
            {
                var binding=new PlayableRouteBinding(((PlayableDomain)original).Geometry,profile,navigation.Admission,navigation.RoutePort);
                for(int pump=0;pump<80&&navigation.IsPending(explorer.Id);pump++)
                {
                    kernel.Pump(binding,8);
                    navigation.ApplyResults();
                }
                Assert.False(navigation.IsPending(explorer.Id));
                Assert.True(explorer.Moving);
            }
            finally
            {
                kernel.Clear();
            }
            Assert.True(originalCrowd.AllowsMovingTurn(explorer.Id));
            var bytes=Bytes(original);
            var restored=Restore(bytes,profile);
            try
            {
                CollectionAssert.AreEqual(bytes,Bytes(restored));
                var restoredCrowd=Nav(restored).Crowd;
                Assert.True(restoredCrowd.TryGet(explorer.Id,out var saved));
                Assert.True(restoredCrowd.AllowsMovingTurn(saved.Id));
                Assert.False(saved.CanYield);
                Assert.True(restoredCrowd.AllowsExplorerYield(saved.Id));
                Assert.False(restoredCrowd.AllowsExplorerYield(int.MaxValue));
            }
            finally
            {
                Call(original,"DestroyOwnedNavigation");
                Call(restored,"DestroyOwnedNavigation");
            }
        }

        [TestCase(false)][TestCase(true)] public void IndependentBytesReconstructWithoutGenesisAndContinueEveryTick(bool authored)
        {
            var p=authored?PlayableProfile.ThreeCrossingsDefault:PlayableProfile.Default;var a=New(p);
            for(int i=0;i<47;i++){Deliver(a,i);Call(a,"Step",1d/30);}
            var bytes=Bytes(a);var b=Restore(bytes,p);Array.Clear(bytes,0,bytes.Length);Equal(a,b,-1);
            for(int i=0;i<600;i++){Deliver(a,i);Deliver(b,i);Call(a,"Step",1d/30);Call(b,"Step",1d/30);Equal(a,b,i);}
            Equal(b,Restore(Bytes(b),p),600);
        }
        // The finite 12000-tick proof includes expensive full-field every-tick oracles.
        // This is a test infrastructure watchdog, not a gameplay/performance budget.
        [Test,Timeout(1200000)] public void AuthoredPaidQueuesResearchFoundationUpgradeRepairSaleRallySettleAcrossBytes()
        {
            var p=PlayableProfile.ThreeCrossingsDefault;var a=(PlayableDomain)New(p);using var routes=new CertifiedWorldRoutes();routes.Add(a);foreach(PlayableOwner owner in new[]{PlayableOwner.Player,PlayableOwner.Enemy})Call(a,"AddCredits",owner,100000d);
            int factory=Build(a,PlayableBuildingKind.Factory,1,PlayableOwner.Player),science=Build(a,PlayableBuildingKind.ScientificCenter,2,PlayableOwner.Player),refinery=Build(a,PlayableBuildingKind.Refinery,3,PlayableOwner.Player),repair=Build(a,PlayableBuildingKind.Factory,4,PlayableOwner.Player),sale=Build(a,PlayableBuildingKind.Factory,5,PlayableOwner.Player);
            int enemyFactory=Build(a,PlayableBuildingKind.Factory,1,PlayableOwner.Enemy),enemyScience=Build(a,PlayableBuildingKind.ScientificCenter,2,PlayableOwner.Enemy);Build(a,PlayableBuildingKind.Refinery,3,PlayableOwner.Enemy);
            long seq=1;
            var centerUpgrade=PlayableResearchKind.ScientificCenterUpgrade;
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(a,seq++,PlayableCommandKind.QueueResearch,science,research:centerUpgrade));
            Call(a,"AdvanceResearch",PlayableResearchRules.Duration(p,centerUpgrade)+1);
            Assert.True(View(a,PlayableOwner.Player).Buildings.Single(b=>b.Id==science).PrivateState.Research.Single(r=>r.Kind==centerUpgrade).Complete);
            Call(a,"Damage",repair,17);for(int tick=0;tick<(p.BuildingRepairCombatLockoutSec+1)*30;tick++){routes.Deliver(a,tick);Call(a,"Step",1d/30);}
            foreach(var f in new[]{factory,enemyFactory})foreach(var kind in new[]{PlayableCommandKind.QueueTank,PlayableCommandKind.QueueExplorer,PlayableCommandKind.QueueShkval})Assert.AreEqual(PlayableCommandStatus.Applied,Send(a,seq++,kind,f,f==factory?PlayableOwner.Player:PlayableOwner.Enemy));
            var initialResearch=new[]{PlayableResearchKind.TankChassis,PlayableResearchKind.ExplorerAssaultGuns,PlayableResearchKind.ShkvalGuidance};
            foreach(PlayableOwner owner in new[]{PlayableOwner.Player,PlayableOwner.Enemy})foreach(var kind in initialResearch)
                Assert.AreEqual(PlayableCommandStatus.Applied,Send(a,seq++,PlayableCommandKind.QueueResearch,owner==PlayableOwner.Player?science:enemyScience,owner,research:kind),kind.ToString());
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(a,seq++,PlayableCommandKind.UpgradeRefinery,refinery));
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(a,seq++,PlayableCommandKind.StartBuildingRepair,repair));Assert.AreEqual(PlayableCommandStatus.Applied,Send(a,seq++,PlayableCommandKind.SellBuilding,sale));
            var site=TerritoryRules.Sites(p).Single(s=>s.Id==2);var blocker=(int)Call(a,"SpawnUnit",site.Slots[3].Position,PlayableOwner.Enemy,PlayableEntityKind.Explorer);
            int pending=Build(a,PlayableBuildingKind.Factory,4,PlayableOwner.Enemy,false);
            Assert.AreEqual(PlayableCommandStatus.Accepted,Send(a,seq++,PlayableCommandKind.SetRally,factory,target:new NavPoint(-35,-35)));
            Assert.AreEqual(PlayableCommandStatus.Accepted,Send(a,seq++,PlayableCommandKind.SetRally,enemyFactory,PlayableOwner.Enemy,new NavPoint(35,35)));
            Call(a,"Step",1d/30);Call(a,"Step",1d/30); // fractional clock, active production, blocked foundation, active probe
            var initial=View(a,PlayableOwner.Player);Assert.AreEqual(3,initial.Buildings.Single(x=>x.Id==factory).PrivateState.Orders.Count);Assert.True(initial.Buildings.Single(x=>x.Id==factory).PrivateState.Orders[0].Active);Assert.AreEqual(3,initial.Buildings.Single(x=>x.Id==science).PrivateState.Research.Count(r=>!r.Complete));Assert.NotNull(initial.Buildings.Single(x=>x.Id==factory).PrivateState.PendingRally);
            Assert.True(initial.Buildings.Single(x=>x.Id==refinery).PrivateState.Upgrade.Active);Assert.True(initial.Buildings.Single(x=>x.Id==repair).PrivateState.Lifecycle.Repairing);Assert.True(initial.Buildings.Single(x=>x.Id==sale).PrivateState.Lifecycle.Selling);Assert.AreEqual(ConstructionPhase.Pending,View(a,PlayableOwner.Enemy).Buildings.Single(x=>x.Id==pending).Phase);
            var b=(PlayableDomain)Restore(Bytes(a),p);routes.Add(b);Equal(a,b,-1,verifyOwnership:routes.VerifyOwnership);
            int settledAt=-1;for(int tick=0;tick<12000;tick++){
                if(tick==5){foreach(var d in new[]{a,b})Assert.AreEqual(PlayableCommandStatus.Applied,Send(d,seq,PlayableCommandKind.Hold,blocker,PlayableOwner.Enemy));seq++;}
                if(tick==8){foreach(var d in new[]{a,b})Assert.AreEqual(PlayableCommandStatus.Applied,Send(d,seq,PlayableCommandKind.Move,blocker,PlayableOwner.Enemy,new NavPoint(35,35)));seq++;}
                routes.Deliver(a,tick);routes.Deliver(b,tick);Call(a,"Step",1d/30);Call(b,"Step",1d/30);Equal(a,b,tick,verifyOwnership:routes.VerifyOwnership);
                if(tick==0||tick==3||tick==600)
                {
                    var coldBytes=Bytes(b);
                    routes.Remove(b);
                    b=(PlayableDomain)Restore(coldBytes,p);
                    routes.Add(b);
                    Equal(a,b,tick,verifyOwnership:routes.VerifyOwnership);
                }
                var own=View(a,PlayableOwner.Player);var enemy=View(a,PlayableOwner.Enemy);
                bool settled=own.Buildings.Where(x=>x.Owner==PlayableOwner.Player).All(x=>x.PrivateState.Orders.Count==0&&x.PrivateState.Research.All(r=>r.Complete)&&!x.PrivateState.Lifecycle.Repairing&&!x.PrivateState.Lifecycle.Selling&&(x.PrivateState.Upgrade?.Active!=true)&&!x.PrivateState.PendingRally.HasValue)&&enemy.Buildings.Where(x=>x.Owner==PlayableOwner.Enemy).All(x=>x.Phase==ConstructionPhase.Ready&&x.PrivateState.Orders.Count==0&&x.PrivateState.Research.All(r=>r.Complete))&&Nav(a).PendingCount==0;
                if(tick%600==0)
                {
                    var lifecycle=own.Buildings.Where(x=>x.Owner==PlayableOwner.Player)
                        .Concat(enemy.Buildings.Where(x=>x.Owner==PlayableOwner.Enemy))
                        .Where(x=>x.Phase!=ConstructionPhase.Ready||x.PrivateState.Orders.Count>0||
                            x.PrivateState.Research.Any(r=>!r.Complete)||x.PrivateState.Lifecycle.Repairing||
                            x.PrivateState.Lifecycle.Selling||x.PrivateState.Upgrade?.Active==true||
                            x.PrivateState.PendingRally.HasValue)
                        .Select(x=>$"{x.Id}:{x.Phase}/p{x.PrivateState.Orders.Count}/r{x.PrivateState.Research.Count(r=>!r.Complete)}/"+
                            $"repair={x.PrivateState.Lifecycle.Repairing}/sale={x.PrivateState.Lifecycle.Selling}/"+
                            $"upgrade={x.PrivateState.Upgrade?.Active}/rally={x.PrivateState.PendingRally.HasValue}");
                    TestContext.Progress.WriteLine($"SAVE_LIFECYCLE tick={tick} routes={Nav(a).PendingCount} {string.Join(" ",lifecycle)}");
                }
                if(tick>=600&&settled){settledAt=tick;break;}
            }
            TestContext.WriteLine("seed="+Seed+" profile="+p.ProfileId+"@"+p.Revision+" map="+p.AuthoredMap.Id+"@"+p.AuthoredMap.Revision+" settledSuffixTick="+settledAt);
            Assert.GreaterOrEqual(settledAt,600,"Continue until every seeded pending lifecycle settles, not only 600 ticks.");
            Assert.False(Buildings(a).Contains(sale));Assert.True(View(a,PlayableOwner.Enemy).Buildings.Single(x=>x.Id==pending).Phase==ConstructionPhase.Ready);Assert.AreEqual(p.FactoryHealth,View(a,PlayableOwner.Player).Buildings.Single(x=>x.Id==repair).Health);
            var settledClone=(PlayableDomain)Restore(Bytes(a),p);
            routes.Add(settledClone);
            Equal(a,settledClone,settledAt,verifyOwnership:routes.VerifyOwnership);
        }
        [Test] public void HeldBodyChangeBeforeCaptureReplansAtSameSuffixTick()
        {
            var p=PlayableProfile.Default;var a=(PlayableDomain)New(p);using var routes=new CertifiedWorldRoutes();routes.Add(a);
            int mover=(int)Call(a,"SpawnUnit",new NavPoint(-10,10),PlayableOwner.Player,PlayableEntityKind.Explorer),
                held=(int)Call(a,"SpawnUnit",new NavPoint(-7,10),PlayableOwner.Player,PlayableEntityKind.Tank);
            Assert.True(Nav(a).Move(mover,new NavPoint(-4,10)));
            routes.Deliver(a,0);
            Assert.True(Nav(a).Crowd.Units.Single(u=>u.Id==mover).Moving,"The first route must be installed before HOLD.");
            Call(a,"Step",1d/30);
            Nav(a).Stop(held,true);
            Assert.True(Nav(a).Crowd.Units.Single(u=>u.Id==held).Held);
            var b=(PlayableDomain)Restore(Bytes(a),p);routes.Add(b);
            long before=Nav(a).CaptureState().RequestSequence;
            Assert.True(Nav(a).PrepareDeliveryBarrier());
            Assert.True(Nav(b).PrepareDeliveryBarrier());
            Suffix(a,b,routes:routes);
            Assert.Greater(Nav(a).CaptureState().RequestSequence,before);
        }
        [Test] public void RegisteredRouteWorldWirePreservesCertifiedWorkThroughColdRestore()
        {
            var data=PlayableProfile.Default.CopyData();
            data.groundRouteBackend=0;
            var p=PlayableProfile.Create(data);
            var a=(PlayableDomain)New(p);
            var originalHost=new CertifiedRouteKernel();
            var restoredHost=new CertifiedRouteKernel();
            PlayableDomain b=null;
            try
            {
                int id=(int)Call(a,"SpawnUnit",new NavPoint(-10,10),PlayableOwner.Player,PlayableEntityKind.Explorer);
                var nav=a.Navigation;
                Assert.True(nav.Move(id,new NavPoint(-5,10)));
                originalHost.PauseAtPhysicalBoundary=()=>nav.RegisteredRouteCount>0;
                var binding=new PlayableRouteBinding(a.Geometry,p,nav.Admission,nav.RoutePort);
                for(int pump=0;pump<2000&&nav.RegisteredRouteCount==0;pump++)originalHost.Pump(binding,4);
                originalHost.PauseAtPhysicalBoundary=null;
                Assert.AreEqual(1,nav.RegisteredRouteCount,"A real worker must register the pending route before capture.");

                var bytes=Bytes(a);
                b=(PlayableDomain)Restore(bytes,p);
                var replay=b.Navigation;
                Assert.AreEqual(1,replay.RegisteredRouteCount);
                Assert.AreEqual(0,replay.Requests.Count);
                Assert.AreEqual(Facts(nav.Admission),Facts(replay.Admission),
                    "Complete immutable admission including ordered members, typed endpoints, profile, geometry, HOLD and probes");
                CollectionAssert.AreEqual(bytes,Bytes(b));

                for(int pump=0;pump<4000&&(nav.PendingCount>0||replay.PendingCount>0);pump++)
                {
                    originalHost.Pump(new PlayableRouteBinding(a.Geometry,p,nav.Admission,nav.RoutePort),4);
                    restoredHost.Pump(new PlayableRouteBinding(b.Geometry,p,replay.Admission,replay.RoutePort),4);
                    nav.ApplyResults();replay.ApplyResults();
                }
                Assert.Zero(nav.PendingCount);
                Assert.Zero(replay.PendingCount);
                Assert.AreEqual(1,nav.AppliedResults);
                Assert.AreEqual(nav.AppliedResults,replay.AppliedResults);
                Call(a,"Step",1d/30);Call(b,"Step",1d/30);
                CollectionAssert.AreEqual(Bytes(a),Bytes(b),"Exact continuation from registered work.");
            }
            finally
            {
                originalHost.Clear();restoredHost.Clear();
                a.Navigation.ReleaseCommittedHostRoot();a.DestroyOwnedNavigation();
                if(b!=null){b.Navigation.ReleaseCommittedHostRoot();b.DestroyOwnedNavigation();}
            }
        }
        [Test] public void SellingCenterCascadesToUnfinishedChildrenWithoutNormalization()
        {
            var p=PlayableProfile.Default;var a=New(p);Call(a,"AddCredits",PlayableOwner.Player,10000d);int child=Build(a,PlayableBuildingKind.Factory,1,PlayableOwner.Player,false);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(a,1,PlayableCommandKind.SellBuilding,1));Call(a,"Step",1d/30);
            Assert.True(Buildings(a).Contains(child));Assert.False((bool)Buildings(a)[child].GetType().GetField("Ready").GetValue(Buildings(a)[child]));Suffix(a,Restore(Bytes(a),p));
        }
        [Test] public void RallyCandidateProgressProbeAnswersAndUnreadTerminalReceiptsRebind()
        {
            var p=PlayableProfile.Default;var a=New(p);Call(a,"AddCredits",PlayableOwner.Player,10000d);int f=Build(a,PlayableBuildingKind.Factory,1,PlayableOwner.Player);
            Assert.AreEqual(PlayableCommandStatus.Accepted,Send(a,1,PlayableCommandKind.SetRally,f,target:new NavPoint(-8,10)));Call(a,"AdvanceRally");Assert.True(Nav(a).Requests.TryDequeue(out var first));
            Nav(a).Answers.TryEnqueue(new NavigationAnswer(first,new NavPoint[0]));Nav(a).ApplyResults();
            var b=Restore(Bytes(a),p);Equal(a,b,-1);Call(a,"AdvanceRally");Call(b,"AdvanceRally");Equal(a,b,0);
            var work=((IDictionary)D.GetField("rallyWork",F).GetValue(a))[f];var lanes=(PlayableDomain.RallyLane[])work.GetType().GetField("Lanes").GetValue(work);Assert.AreEqual(1,lanes[0].Candidate);
            b=Restore(Bytes(b),p);for(int tick=0;tick<600;tick++){Deliver(a,tick);Deliver(b,tick);Call(a,"Step",1d/30);Call(b,"Step",1d/30);Equal(a,b,tick);}
            var receiptsA=(PlayableCommandReceipt[])Call(a,"DrainRallyReceipts");var receiptsB=(PlayableCommandReceipt[])Call(b,"DrainRallyReceipts");Assert.IsNotEmpty(receiptsA);Assert.AreEqual(Facts(receiptsA),Facts(receiptsB));Equal(a,Restore(Bytes(b),p),600);
        }
        [Test] public void StaleGeometryAnswerAndPendingReplacementKeepReferenceBindings()
        {
            var p=PlayableProfile.Default;var a=(PlayableDomain)New(p);using var routes=new CertifiedWorldRoutes();routes.Add(a);
            int mover=(int)Call(a,"SpawnUnit",new NavPoint(-10,10),PlayableOwner.Player,PlayableEntityKind.Explorer);
            Assert.True(Nav(a).Move(mover,new NavPoint(-4,10)));
            Assert.True(Nav(a).Requests.TryDequeue(out var old));
            Call(a,"AddCredits",PlayableOwner.Player,10000d);
            Build(a,PlayableBuildingKind.Factory,1,PlayableOwner.Player,routes:routes);
            Assert.True(Nav(a).Answers.TryEnqueue(new NavigationAnswer(old,new[]{old.Goal})));
            var b=(PlayableDomain)Restore(Bytes(a),p);routes.Add(b);
            Suffix(a,b,routes:routes);
            Assert.GreaterOrEqual(Nav(a).RejectedResults,1);
        }
        [Test] public void ActiveBurstsAndRocketOutlivingSourceContinueExactly()
        {
            var p=PlayableProfile.Default;var a=New(p);foreach(int id in Units(a).Keys.Cast<int>().ToArray()){Nav(a).Remove(id);Units(a).Remove(id);}
            int rocket=(int)Call(a,"SpawnUnit",new NavPoint(-12,0),PlayableOwner.Player,PlayableEntityKind.Shkval);int enemy=(int)Call(a,"SpawnUnit",new NavPoint(-4,0),PlayableOwner.Enemy,PlayableEntityKind.Tank);
            Units(a)[enemy].GetType().GetField("Reload").SetValue(Units(a)[enemy],999d);
            for(int i=0;i<55;i++)Call(a,"Step",1d/30);
            Assert.True(View(a,PlayableOwner.Player).Projectiles.Any(x=>x.Kind==PlayableEntityKind.Shkval));Call(a,"Damage",rocket,999);
            int explorer=(int)Call(a,"SpawnUnit",new NavPoint(-10,2),PlayableOwner.Player,PlayableEntityKind.Explorer);Call(a,"Step",1d/30);
            Assert.Greater((int)Units(a)[explorer].GetType().GetField("BurstRemaining").GetValue(Units(a)[explorer]),0);
            Suffix(a,Restore(Bytes(a),p));
        }
        [Test] public void RememberedUnseenBuildingAndRemovedCenterDamageFactSurvive()
        {
            var p=PlayableProfile.Default;var a=New(p);Call(a,"AddCredits",PlayableOwner.Enemy,10000d);int enemyFactory=Build(a,PlayableBuildingKind.Factory,1,PlayableOwner.Enemy);
            int scout=(int)Call(a,"SpawnUnit",new NavPoint(17,7),PlayableOwner.Player,PlayableEntityKind.Explorer);Call(a,"RefreshVision");Call(a,"Damage",scout,999);
            Call(a,"RefreshVision");Assert.True(View(a,PlayableOwner.Player).Vision.KnownBuildings.Any(x=>x.Id==enemyFactory));
            // Confirmed damage may outlive a sold center; this is raw authority, not a live target.
            int attacker=(int)Call(a,"SpawnUnit",new NavPoint(-15,-10),PlayableOwner.Enemy,PlayableEntityKind.Tank);Call(a,"DamageFromProjectile",1,3,attacker);Call(a,"Step",p.BuildingSaleCombatLockoutSec+1);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(a,99,PlayableCommandKind.SellBuilding,1));
            Call(a,"AdvanceBuildingLifecycle",p.BuildingSaleDemolitionSec+1);Call(a,"RefreshVision");
            Assert.False(Buildings(a).Contains(1));Assert.Greater(((IDictionary)D.GetField("centerDamage",F).GetValue(a)).Count,0);
            Suffix(a,Restore(Bytes(a),p));
        }
        private static int TransactionRegistryBytes(byte[] domain)
        {
            using(var stream=new MemoryStream(domain))using(var reader=new BinaryReader(stream))
            {
                int count=reader.ReadInt32();Assert.Greater(count,0);
                var fields=PlayableProfileMetadata.PreCrowdFields.Concat(OrbitalProfileMetadata.Fields)
                    .Concat(PlayableProfileMetadata.WreckFields).Concat(PlayableProfileMetadata.HawkFields)
                    .Concat(PlayableProfileMetadata.FactoryFields).Concat(PlayableProfileMetadata.TankReverseFields);
                for(int i=0;i<count;i++)
                {
                    Assert.Greater(reader.ReadInt32(),0);
                    int nameBytes=reader.ReadInt32();
                    Assert.GreaterOrEqual(nameBytes,0);
                    Assert.AreEqual(nameBytes,reader.ReadBytes(nameBytes).Length);
                    foreach(var field in fields)reader.ReadDouble();
                }
                return (int)stream.Position;
            }
        }
        [Test] public void RejectsCorruptSchemaIdsPaymentCapacityAndBindingsWithoutLiveMutation()
        {
            var p=PlayableProfile.Default;var a=New(p);byte[] original=Bytes(a);
            foreach(int offset in new[]{0,4,8,12,20,original.Length-1}){var bad=(byte[])original.Clone();bad[offset]^=1;Assert.Throws<ArgumentException>(()=>PlayableWorldState.Decode(bad));}
            var corrupted=(byte[])original.Clone();corrupted[corrupted.Length/2]^=1;Assert.Throws<ArgumentException>(()=>PlayableWorldState.Decode(corrupted));
            var state=PlayableWorldState.Decode(original);state.Version=1;Assert.Throws<ArgumentException>(()=>PlayableWorldState.Decode(state.Encode()));
            state=PlayableWorldState.Decode(original);state.Generation++;AssertRestoreRejected(state.Encode(),p);
            state=PlayableWorldState.Decode(original);state.Tick++;AssertRestoreRejected(state.Encode(),p);
            state=PlayableWorldState.Decode(original);state.Seed++;AssertRestoreRejected(state.Encode(),p);
            state=PlayableWorldState.Decode(original);state.SourceIdentity+="changed";AssertRestoreRejected(state.Encode(),p);
            state=PlayableWorldState.Decode(original);state.Binding[5]^=1;AssertRestoreRejected(state.Encode(),p);
            state=PlayableWorldState.Decode(original);BitConverter.GetBytes(-1).CopyTo(state.Domain,state.Domain.Length-4);AssertRestoreRejected(state.Encode(),p); // malformed final rally slot layout
            state=PlayableWorldState.Decode(original);Assert.AreEqual(PlayableWorldState.CurrentVersion,state.Version);int prefix=TransactionRegistryBytes(state.Domain);Assert.AreEqual((int)D.GetField("nextId",F).GetValue(a),BitConverter.ToInt32(state.Domain,prefix+54),"current allocator offset");BitConverter.GetBytes(1).CopyTo(state.Domain,prefix+54);AssertRestoreRejected(state.Encode(),p); // current next entity collides
            state=PlayableWorldState.Decode(original);Assert.AreEqual((long)D.GetField("nextAiSequence",F).GetValue(a),BitConverter.ToInt64(state.Domain,prefix+38),"current AI allocator offset");BitConverter.GetBytes(0L).CopyTo(state.Domain,prefix+38);AssertRestoreRejected(state.Encode(),p);
            state=PlayableWorldState.Decode(original);int incomeCount=BitConverter.ToInt32(state.Domain,prefix+86);Assert.Zero(incomeCount,"cold current settlement table");int creditOffset=prefix+90+incomeCount*12;Assert.AreEqual((double)D.GetField("credits",F).GetValue(a),BitConverter.ToDouble(state.Domain,creditOffset),"current diagnostic credit offset");BitConverter.GetBytes(-1d).CopyTo(state.Domain,creditOffset);AssertRestoreRejected(state.Encode(),p); // current negative diagnostic credit balance
            state=PlayableWorldState.Decode(original);Assert.AreEqual(p.StartingCredits,BitConverter.ToDouble(state.Domain,prefix+18),"current owner account offset");BitConverter.GetBytes(-1d).CopyTo(state.Domain,prefix+18);AssertRestoreRejected(state.Encode(),p); // current negative owner account
            state=PlayableWorldState.Decode(original);BitConverter.GetBytes(-1).CopyTo(state.Domain,prefix+86);AssertRestoreRejected(state.Encode(),p); // invalid settled-income count
            var income=(System.Collections.Generic.IDictionary<PlayableOwner,double>)D.GetField("settledIncome",F).GetValue(a);
            income.Add(PlayableOwner.Player,-1d);AssertRestoreRejected(Bytes(a),p);income[PlayableOwner.Player]=0d;
            state=PlayableWorldState.Decode(Bytes(a));Assert.AreEqual(1,BitConverter.ToInt32(state.Domain,prefix+86));Assert.AreEqual((int)PlayableOwner.Player,BitConverter.ToInt32(state.Domain,prefix+90));
            BitConverter.GetBytes((int)PlayableOwner.Player+100).CopyTo(state.Domain,prefix+90);AssertRestoreRejected(state.Encode(),p); // foreign income owner
            income.Clear();
            Call(a,"AddCredits",PlayableOwner.Player,10000d);int f=Build(a,PlayableBuildingKind.Factory,1,PlayableOwner.Player);Send(a,1,PlayableCommandKind.QueueTank,f);
            var order=((IList)Buildings(a)[f].GetType().GetField("Orders").GetValue(Buildings(a)[f]))[0];order.GetType().GetField("PaidCost").SetValue(order,1);AssertRestoreRejected(Bytes(a),p);
            order.GetType().GetField("PaidCost").SetValue(order,p.TankCreditCost);
            var orders=(IList)Buildings(a)[f].GetType().GetField("Orders").GetValue(Buildings(a)[f]);
            for(int i=0;i<6;i++){var extra=Activator.CreateInstance(order.GetType());foreach(var field in order.GetType().GetFields())field.SetValue(extra,field.GetValue(order));extra.GetType().GetField("Id").SetValue(extra,2L+i);orders.Add(extra);}D.GetField("nextProductionSequence",F).SetValue(a,8L);AssertRestoreRejected(Bytes(a),p);
            var decoded=PlayableWorldState.Decode(original);var independent=Restore(decoded.Encode(),p);Array.Clear(decoded.Domain,0,decoded.Domain.Length);Array.Clear(decoded.Navigation,0,decoded.Navigation.Length);foreach(var vision in decoded.Vision)Array.Clear(vision,0,vision.Length);ExactByteAssert.AreEqual(original,Bytes(independent),"Decoded arrays cannot mutate hydrated authority.");
            ExactByteAssert.AreEqual(original,Bytes(Restore(original,p)),"Valid source bytes remain reusable after failed candidates.");
        }
        [TestCase(false)]
        [TestCase(true)]
        public void ResearchWireRejectsOldVersionAndPreservesSaleOrDestructionRules(bool destroyed)
        {
            var p=PlayableProfile.Default;var a=New(p);Call(a,"AddCredits",PlayableOwner.Player,10000d);
            Build(a,PlayableBuildingKind.Factory,2,PlayableOwner.Player);
            int center=Build(a,PlayableBuildingKind.ScientificCenter,1,PlayableOwner.Player);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(a,1,PlayableCommandKind.QueueResearch,center,research:PlayableResearchKind.TankChassis));
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(a,2,PlayableCommandKind.QueueResearch,center,research:PlayableResearchKind.ExplorerAssaultGuns));
            var research=(IDictionary)D.GetField("research",F).GetValue(a);
            var queue=(IList)research[PlayableOwner.Player];var waiting=queue[1];var duration=waiting.GetType().GetField("Duration");var preferred=waiting.GetType().GetField("CenterId");
            duration.SetValue(waiting,1d);AssertRestoreRejected(Bytes(a),p);duration.SetValue(waiting,0d);
            preferred.SetValue(waiting,999999);AssertRestoreRejected(Bytes(a),p);preferred.SetValue(waiting,center);
            var old=PlayableWorldState.Decode(Bytes(a));old.Version=2;Assert.Throws<ArgumentException>(()=>PlayableWorldState.Decode(old.Encode()));
            if(destroyed)
                Call(a,"Damage",center,(int)p.ScienceHealth+1);
            else
            {
                Assert.AreEqual(PlayableCommandStatus.Applied,Send(a,3,PlayableCommandKind.SellBuilding,center));
                int saleTicks=(int)Math.Ceiling(p.BuildingSaleDemolitionSec*30)+1;
                for(int tick=0;tick<saleTicks;tick++){Deliver(a,tick);Call(a,"Step",1d/30);}
            }
            Assert.False(Buildings(a).Contains(center));
            var sourceBytes=Bytes(a);var detached=Restore(sourceBytes,p);ExactByteAssert.AreEqual(sourceBytes,Bytes(detached));
            var orders=View(detached,PlayableOwner.Player).OwnerResearch;
            if(destroyed)
                Assert.IsEmpty(orders,"Destroying the center clears all unfinished research.");
            else
            {
                Assert.AreEqual(1,orders.Count);
                Assert.False(orders[0].Active);
                Assert.AreEqual(center,orders[0].CenterId);
            }
        }
        private static void AssertRestoreRejected(byte[] bytes,PlayableProfile p){var e=Assert.Throws<TargetInvocationException>(()=>Restore(bytes,p));Assert.IsInstanceOf<ArgumentException>(e.InnerException);}
        [Test] public void BindingCoversEveryEffectivePrimitiveProfileProperty()
        {
            var wire=typeof(PlayableRuntime).Assembly.GetType("Spacewars.Runtime.WorldWire",true);var binding=wire.GetMethod("Binding",BindingFlags.Static|BindingFlags.NonPublic);
            foreach(var prop in typeof(PlayableProfile).GetProperties(BindingFlags.Public|BindingFlags.Instance).Where(x=>x.GetSetMethod(true)!=null&&(x.PropertyType==typeof(double)||x.PropertyType==typeof(int)||x.PropertyType==typeof(bool)||x.PropertyType==typeof(string)))){
                var profile=PlayableProfile.Default;var before=(byte[])binding.Invoke(null,new object[]{profile,false});var value=prop.GetValue(profile);object altered=prop.PropertyType==typeof(double)?(object)((double)value+.001):prop.PropertyType==typeof(int)?(object)((int)value+1):prop.PropertyType==typeof(bool)?(object)!(bool)value:(object)((string)value+":changed");
                if(prop.Name==nameof(PlayableProfile.SkatWreckChancePercent))
                {
                    var edited=profile.CopyData();
                    edited.skatWreckChancePercent=(double)altered;
                    profile=PlayableProfile.Create(edited);
                }
                else prop.SetValue(profile,altered);
                Assert.False(before.SequenceEqual((byte[])binding.Invoke(null,new object[]{profile,false})),"Wire identity must cover effective profile field "+prop.Name);
            }
        }
        [Test] public void CircleWireRetainsExactBoundsAtNonRepresentableMidpoint()
        {
            var t=typeof(PlayableRuntime).Assembly.GetType("Spacewars.Runtime.WorldWire",true);var write=t.GetMethod("Write",BindingFlags.Static|BindingFlags.NonPublic,null,new[]{typeof(BinaryWriter),typeof(NavObstacle)},null);var read=t.GetMethod("ReadObstacle",BindingFlags.Static|BindingFlags.NonPublic);
            foreach(double x in new[]{.1,-.1,1e-10,12.3456789}){
                var o=new NavObstacle(new NavPoint(x,-.2),.3);using(var m=new MemoryStream()){using(var w=new BinaryWriter(m,System.Text.Encoding.UTF8,true))write.Invoke(null,new object[]{w,o});m.Position=0;using(var r=new BinaryReader(m)){var restored=(NavObstacle)read.Invoke(null,new object[]{r});Assert.True(o.GeometryEquals(restored));Assert.AreEqual(o.MinX,restored.MinX);Assert.AreEqual(o.CircleCenter,restored.CircleCenter);}}
            }
        }
    }
}
