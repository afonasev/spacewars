using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Spacewars.Simulation;
using static Spacewars.Runtime.WorldWire;
namespace Spacewars.Runtime
{
    // Primitive envelope; each section has an explicit positional binary schema in
    // WorldWire/PlayableWorldRecords. There are no serialized engine objects/jobs.
    public sealed class PlayableWorldState : IDisposable
    {
        public const int CurrentVersion=32;
        public int Version=CurrentVersion,Seed;
        public long Generation,Tick;
        public string SourceIdentity;
        public byte[] Binding,Domain,Navigation,Participants,AiAuthority=System.Array.Empty<byte>(),RuntimeTransport=System.Array.Empty<byte>();
        public byte[][] Vision;
        internal NavigationSessionState CaptureNavigation;
        internal NavigationCaptureBytes CaptureDomain,CaptureNavigationBytes,CaptureAi,CaptureTransport,CaptureBinding,CaptureParticipants;
        internal NavigationCaptureVision CaptureVision;
        private NavigationRetentionBudget CaptureBudget=>CaptureNavigation?.CaptureBudget;
        internal void SetAiCapture(Action<BinaryWriter> write)
        {var output=WorldWire.PackOwned(write,CaptureBudget);var old=CaptureAi;CaptureAi=output;AiAuthority=output.Bytes;old?.Dispose();}
        internal void SetTransportCapture(Action<BinaryWriter> write)
        {var output=WorldWire.PackOwned(write,CaptureBudget);var old=CaptureTransport;CaptureTransport=output;RuntimeTransport=output.Bytes;old?.Dispose();}
        public void Dispose()
        {
            if(CaptureDomain!=null)Domain=null;if(CaptureNavigationBytes!=null)Navigation=null;
            if(CaptureAi!=null)AiAuthority=null;if(CaptureTransport!=null)RuntimeTransport=null;
            CaptureDomain?.Dispose();CaptureDomain=null;CaptureNavigationBytes?.Dispose();CaptureNavigationBytes=null;
            CaptureAi?.Dispose();CaptureAi=null;CaptureTransport?.Dispose();CaptureTransport=null;
            if(CaptureBinding!=null)Binding=null;if(CaptureParticipants!=null)Participants=null;if(CaptureVision!=null)Vision=null;
            CaptureBinding?.Dispose();CaptureBinding=null;CaptureParticipants?.Dispose();CaptureParticipants=null;CaptureVision?.Dispose();CaptureVision=null;
            CaptureNavigation?.Dispose();CaptureNavigation=null;
        }
        private void WriteEnvelope(BinaryWriter w)
        {
            w.Write(0x53575731);w.Write(Version);w.Write(Seed);w.Write(Generation);w.Write(Tick);String(w,SourceIdentity);
            Bytes(w,Binding);Bytes(w,Participants??System.Array.Empty<byte>());Bytes(w,Domain);Bytes(w,Navigation);Bytes(w,AiAuthority);Bytes(w,RuntimeTransport);Array(w,Vision,x=>Bytes(w,x));
        }
        public byte[] Encode()
        {
            if(CaptureBudget==null){
                var payload=WorldWire.Pack(WriteEnvelope);
                if(payload.Length>MaxBytes-32)throw new ArgumentException("World exceeds byte limit.");
                var result=new byte[payload.Length+32];Buffer.BlockCopy(payload,0,result,0,payload.Length);
                using(var h=SHA256.Create())Buffer.BlockCopy(h.ComputeHash(payload),0,result,payload.Length,32);
                return result;
            }
            int payloadLength=EnvelopePayloadLength();
            using(var result=NavigationCaptureBytes.CreateOwned(checked(payloadLength+32),CaptureBudget,reservation=>{
                var bytes=new byte[payloadLength+32];
                // The final owner has already paid for this backing. Keep the
                // admitted stream type so String/section SHA scratch stays paid.
                using(var stream=new NavigationCaptureStream(reservation,bytes,payloadLength))
                using(var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true)){
                    WriteEnvelope(writer);writer.Flush();
                    if(stream.Position!=payloadLength)throw new ArgumentException("World envelope length changed during encoding.");
                }
                using(NavStorageScratch.Reserve(reservation,512))using(var h=SHA256.Create())
                    Buffer.BlockCopy(h.ComputeHash(bytes,0,payloadLength),0,bytes,payloadLength,32);
                return bytes;
            }))return result.TransferPublic();
        }
        // Exact positional v9 envelope size, over already captured primitives.
        // This is not a second serialization pass and invokes no writer callbacks.
        private int EnvelopePayloadLength()
        {
            int text=SourceIdentity==null?0:System.Text.Encoding.UTF8.GetByteCount(SourceIdentity);
            if(text>MaxBytes||Vision==null||Vision.Length>MaxItems)throw new ArgumentException("Invalid world envelope fields.");
            long Section(byte[] value){if(value==null||value.Length>MaxBytes)throw new ArgumentException("Invalid section.");return checked(4L+value.Length+32);}
            long length=checked(4L+4+4+8+8+4+text+
                Section(Binding)+Section(Participants??System.Array.Empty<byte>())+Section(Domain)+Section(Navigation)+Section(AiAuthority)+Section(RuntimeTransport)+4);
            foreach(var section in Vision)length=checked(length+Section(section));
            if(length>MaxBytes-32)throw new ArgumentException("World exceeds byte limit.");
            return checked((int)length);
        }

        public static PlayableWorldState Decode(byte[] bytes)=>Decode(bytes,null);
        internal static PlayableWorldState Decode(byte[] bytes,NavigationDecodeTransaction transaction)=>Decode(bytes,transaction,null);
        // Only private world restoration may end Navigation-section input before
        // BODY hydration. General admitted Decode keeps every section outer-owned.
        internal static PlayableWorldState DecodeForRestore(byte[] bytes,NavigationDecodeTransaction transaction,NavigationDecodeTransaction navigationInput)
        {
            if(transaction==null||navigationInput==null||!ReferenceEquals(transaction.Budget,navigationInput.Budget))throw new ArgumentException("Private Navigation input requires the outer ledger.");
            return Decode(bytes,transaction,navigationInput);
        }
        private static PlayableWorldState Decode(byte[] bytes,NavigationDecodeTransaction transaction,NavigationDecodeTransaction navigationInput)
        {
            if(bytes==null||bytes.Length<32||bytes.Length>MaxBytes)throw new ArgumentException("Invalid world envelope length.");
            // The defensive input is needed only until digest/parsing finishes.
            // Sections/DTOs stay owned by the original outer transaction, so the
            // complete envelope does not overlap later BODY reconstruction.
            using var input=transaction==null?null:new NavigationDecodeTransaction(transaction.Budget);
            var privateBytes=input==null?(byte[])bytes.Clone():input.Array(bytes.Length,()=>(byte[])bytes.Clone());
            int payloadLength=privateBytes.Length-32;
            using(var h=SHA256.Create()){
                var digest=h.ComputeHash(privateBytes,0,payloadLength);
                for(int i=0;i<digest.Length;i++)if(digest[i]!=privateBytes[payloadLength+i])
                    throw new ArgumentException("World envelope digest mismatch.");
            }
            return WorldWire.UnpackPrivate(privateBytes,0,payloadLength,r=>{
                if(r.ReadInt32()!=0x53575731)throw new ArgumentException("Invalid world magic.");
                var s=Record(r,()=>new PlayableWorldState{Version=r.ReadInt32(),Seed=r.ReadInt32(),Generation=r.ReadInt64(),Tick=r.ReadInt64(),SourceIdentity=String(r),Binding=Bytes(r),Participants=Bytes(r),Domain=Bytes(r),Navigation=Bytes(r,navigationInput),AiAuthority=Bytes(r),RuntimeTransport=Bytes(r),Vision=Array(r,()=>Bytes(r))});
                if(s.Version!=CurrentVersion||s.Generation<1||s.Tick<0||string.IsNullOrWhiteSpace(s.SourceIdentity)||s.Vision.Length>8)throw new ArgumentException("Unsupported world envelope.");return s;
            },transaction);
        }
        // Each section includes SHA256 to reject accidental corruption before hydration.
        private static void Bytes(BinaryWriter w,byte[] value){if(value==null||value.Length>MaxBytes)throw new ArgumentException("Invalid section.");w.Write(value.Length);w.Write(value);
            var reservation=(w.BaseStream as NavigationCaptureStream)?.Reservation;
            using(reservation==null?null:NavStorageScratch.Reserve(reservation,512))using(var h=SHA256.Create())w.Write(h.ComputeHash(value));}
        private static byte[] Bytes(BinaryReader r)=>Bytes(r,null);
        private static byte[] Bytes(BinaryReader r,NavigationDecodeTransaction byteOwner){int n=r.ReadInt32();if(n<0||n>MaxBytes||n>r.BaseStream.Length-r.BaseStream.Position-32)throw new ArgumentException("Invalid section size.");var b=byteOwner==null?WorldWire.PrivateBytes(r,n):byteOwner.Array(n,()=>r.ReadBytes(n));var hash=WorldWire.PrivateBytes(r,32);using(var h=SHA256.Create())if(!h.ComputeHash(b).SequenceEqual(hash))throw new ArgumentException("World section digest mismatch.");return b;}
    }
    internal sealed partial class PlayableDomain
    {
        private void WriteRallyProgress(BinaryWriter writer,RallyWork work)
        {
            WorldWire.Write(writer,work.Intent);
            if(work.Geometry!=null&&!ReferenceEquals(work.Geometry,Geometry))throw new InvalidOperationException("Rally geometry is outside current boundary.");
            // The serial prefix remains representable in the historical checkpoint format.
            int first=System.Array.FindIndex(work.Lanes,l=>!l.Complete);
            if(first<0)throw new InvalidOperationException("Completed rally still pending.");
            var lane=work.Lanes[first];
            if((lane.Request==0||lane.ProbeKey==work.Intent.Building)&&work.Lanes.Skip(first+1).All(l=>l.Matches(default))){
                writer.Write(first);writer.Write(lane.Candidate);writer.Write(work.Geometry!=null);writer.Write(lane.Request);
                return;
            }
            writer.Write(-1);writer.Write(work.Geometry!=null);
            foreach(var item in work.Lanes){
                writer.Write(item.Complete);writer.Write(item.Candidate);writer.Write(item.Request);
            }
        }

        private void ReadRallyProgress(BinaryReader reader,long generation,NavGeometry geometry,NavigationRequest[] requests)
        {
            var intent=ReadPlayableRallyIntentState(reader);
            if(intent==null||intent.Generation!=generation||intent.Sequence<1||RallyProducer(intent.Building,intent.Owner)==null||rallyWork.ContainsKey(intent.Building))
                throw new ArgumentException("Invalid rally intent.");
            var work=new RallyWork{Intent=intent};
            int first=reader.ReadInt32();
            void Bind(int index,bool legacy){
                ref var lane=ref work.Lanes[index];
                if(lane.Candidate<0||lane.Candidate>FactoryExitCandidates(buildings[intent.Building],RallyKinds[index]).Length||
                    lane.Request<0||lane.Complete&&(lane.Request!=0||work.Geometry==null))throw new ArgumentException("Invalid rally progress.");
                if(lane.Request==0)return;
                long sequence=lane.Request;
                var bound=requests.SingleOrDefault(x=>x.Request==sequence&&x.Session==generation);
                int key=RallyProbeKey(intent.Building,index);
                if(bound==null||work.Geometry==null||bound.Order!=intent.Sequence||!bound.Goal.Equals(work.Target)||
                    (work.Location.HasValue&&!work.Location.Equals(bound.GoalLocation))||
                    (bound.Entity!=-intent.Building&&(legacy||bound.Entity!=-key)))throw new ArgumentException("Invalid rally request binding.");
                lane.ProbeKey=-bound.Entity;
            }
            if(first==-1){
                work.Geometry=Boolean(reader)?geometry:null;
                for(int i=0;i<work.Lanes.Length;i++){
                    work.Lanes[i]=new RallyLane{Complete=Boolean(reader),Candidate=reader.ReadInt32(),Request=reader.ReadInt64()};
                    Bind(i,false);
                }
                if(work.Lanes.All(l=>l.Complete))throw new ArgumentException("Invalid terminal rally.");
            }else{
                if(first<0||first>=work.Lanes.Length)throw new ArgumentException("Invalid rally kind.");
                for(int i=0;i<first;i++)work.Lanes[i].Complete=true;
                work.Lanes[first].Candidate=reader.ReadInt32();work.Geometry=Boolean(reader)?geometry:null;
                work.Lanes[first].Request=reader.ReadInt64();Bind(first,true);
            }
            for(int i=0;i<work.Lanes.Length;i++){
                var lane=work.Lanes[i];
                if(lane.Request==0)continue;
                if(work.Lanes.Take(i).Any(l=>l.ProbeKey==lane.ProbeKey)||
                    rallyWork.Values.Any(w=>w.Lanes.Any(l=>l.ProbeKey==lane.ProbeKey)))
                    throw new ArgumentException("Duplicate rally probe binding.");
            }
            rallyWork.Add(intent.Building,work);
        }

        // Caller owns authority and has returned externally executing routes to the
        // mailboxes. This technical barrier does not invoke SetRallyPaused/reset.
        internal byte[] CaptureWorldBytes(int seed,string sourceIdentity)
        {using(var state=CaptureWorldState(seed,sourceIdentity))return state.Encode();}
        // Build detached sections once; callers append their sections before final encoding.
        internal PlayableWorldState CaptureWorldState(int seed,string sourceIdentity)
        {
            navigation.AssertMotionQuiescent();AssertAirQuiescent();
            ValidateDomainLocationValues();
            var nav=navigation.CaptureOwnedState();
            var state=new PlayableWorldState{CaptureNavigation=nav};
            try{
            state.CaptureDomain=WorldWire.PackOwned(w=>{
                bool breacherTerms=termProfiles.Values.Any(p=>p.HasCustomBreacherTerms);
                bool typedTerms=breacherTerms||termProfiles.Values.Any(p=>p.TypedCombat);
                bool cruiserTerms=typedTerms||termProfiles.Values.Any(p=>p.HasCustomLeviathanTerms);
                bool unitLabTerms=cruiserTerms||termProfiles.Values.Any(p=>p.HasIndependentNewUnitTerms);
                bool iglaTerms=unitLabTerms||termProfiles.Values.Any(p=>p.HasCustomIglaTerms);
                bool engagementTerms=iglaTerms||termProfiles.Values.Any(p=>p.HasCustomCerberusEngagementRange);
                bool cerberusTerms=engagementTerms||termProfiles.Values.Any(p=>p.HasCustomCerberusTerms);
                bool dominationTerms=cerberusTerms||termProfiles.Values.Any(p=>p.HasCustomDominationTerms);
                bool rocketTerms=dominationTerms||termProfiles.Values.Any(p=>p.HasCustomExplorerRocketTerms);
                bool skatTerms=rocketTerms||termProfiles.Values.Any(p=>p.HasCustomSkatTerms);
                bool relayTransferTerms=skatTerms||termProfiles.Values.Any(p=>p.RelayTransferIncomeGap!=PlayableProfile.DefaultRelayTransferIncomeGap);
                bool independentTerms=relayTransferTerms||termProfiles.Values.Any(p=>p.UsesIndependentLabStats);
                bool mineClearanceTerms=independentTerms||termProfiles.Values.Any(p=>p.MineEnemyClearanceTankBodies!=OrbitalMinePlacement.DefaultTankBodies);
                bool accruedTerms=mineClearanceTerms||termProfiles.Values.Any(p=>p.HasAccruedCreditExtension);
                bool crowdTerms=accruedTerms||termProfiles.Values.Any(p=>!p.Navigation.HasCrowdV1Defaults);
                if(crowdTerms){w.Write(-1);w.Write(breacherTerms?15:typedTerms?14:cruiserTerms?13:unitLabTerms?12:iglaTerms?11:engagementTerms?10:cerberusTerms?9:dominationTerms?8:rocketTerms?7:skatTerms?6:relayTransferTerms?5:independentTerms?4:mineClearanceTerms?3:accruedTerms?2:1);}w.Write(termProfiles.Count);
                foreach(var entry in termProfiles.OrderBy(x=>x.Key)){w.Write(entry.Key);String(w,entry.Value.DisplayName);var data=entry.Value.CopyData();foreach(var descriptor in PlayableProfileMetadata.PreCrowdFields.Concat(OrbitalProfileMetadata.Fields))Number(w,descriptor.Read(data));foreach(var descriptor in PlayableProfileMetadata.WreckFields.Concat(PlayableProfileMetadata.HawkFields).Concat(PlayableProfileMetadata.FactoryFields).Concat(PlayableProfileMetadata.TankReverseFields))Number(w,descriptor.Read(data));if(crowdTerms)foreach(var descriptor in PlayableProfileMetadata.CrowdFields)Number(w,descriptor.Read(data));if(accruedTerms){w.Write(entry.Value.HasAccruedCreditExtension);if(entry.Value.HasAccruedCreditExtension)w.Write(entry.Value.MaxAccruedCredits);}if(mineClearanceTerms)Number(w,entry.Value.MineEnemyClearanceTankBodies);
                    if(independentTerms)
                    {
                        w.Write(entry.Value.UsesIndependentLabStats);
                        if(entry.Value.UsesIndependentLabStats)
                            foreach(var field in PlayableProfileMetadata.IndependentLabFields)Number(w,field.Read(data));
                    }
                    if(relayTransferTerms)Number(w,entry.Value.RelayTransferIncomeGap);
                    if(skatTerms)foreach(var field in PlayableProfileMetadata.SkatFields) Number(w,field.Read(data));
                    if(rocketTerms)foreach(var field in PlayableProfileMetadata.ExplorerRocketFields) Number(w,field.Read(data));
                    if(iglaTerms)foreach(var field in PlayableProfileMetadata.IglaFields)Number(w,field.Read(data));
                    if(engagementTerms)Number(w,data.cerberusEngagementRange);
                    if(cerberusTerms)foreach(var field in PlayableProfileMetadata.CerberusFields) Number(w,field.Read(data));
                    if(dominationTerms)foreach(var field in PlayableProfileMetadata.DominationFields) Number(w,field.Read(data));
                    if(unitLabTerms)foreach(var field in PlayableProfileMetadata.NewUnitTermFields) Number(w,field.Read(data));
                    if(cruiserTerms)foreach(var field in PlayableProfileMetadata.LeviathanFields)Number(w,field.Read(data));
                    if(breacherTerms)foreach(var field in PlayableProfileMetadata.BreacherFields)Number(w,field.Read(data));
                    if(typedTerms){w.Write(data.typedCombat);if(data.typedCombat)foreach(var field in PlayableProfileMetadata.TypedCombatFields)Number(w,field.Read(data));}
                }
                w.Write(scriptedEnemyPatrol);w.Write(WinnerTeam.HasValue);if(WinnerTeam.HasValue)w.Write(WinnerTeam.Value);Array(w,eliminated.OrderBy(x=>(int)x).ToArray(),x=>w.Write((int)x));w.Write(offlineSequences.Count);foreach(var pair in offlineSequences){w.Write((int)pair.Key);w.Write(pair.Value);}w.Write(ownerCredits.Count);foreach(var pair in ownerCredits){w.Write((int)pair.Key);Number(w,pair.Value);}
                w.Write(nextAiSequence);w.Write(nextOrderRevision);w.Write(nextId);w.Write(nextProjectile);w.Write(nextProductionSequence);w.Write(nextResearchSequence);w.Write(Tick);
                w.Write(settledIncome.Count);foreach(var row in settledIncome.OrderBy(x=>(int)x.Key)){w.Write((int)row.Key);Number(w,row.Value);}
                Number(w,credits);Number(w,enemyCredits);Number(w,incomeClock);Number(w,elapsed);w.Write((int)Outcome);
                Array(w,units.Values.ToArray(),x=>WriteRecord(w,x));Array(w,buildings.Values.ToArray(),x=>WriteRecord(w,x));Array(w,projectiles.ToArray(),x=>WriteRecord(w,x));
                w.Write(research.Count);foreach(var row in research){w.Write((int)row.Key);Array(w,row.Value.ToArray(),x=>WriteRecord(w,x));}
                w.Write(sites.Count);foreach(var row in sites){var s=row.Value;w.Write(row.Key);w.Write(s.Claimant.HasValue);if(s.Claimant.HasValue)w.Write((int)s.Claimant.Value);w.Write(s.Locked.HasValue);if(s.Locked.HasValue)w.Write((int)s.Locked.Value);Number(w,s.Progress);w.Write(s.Contested);w.Write(s.CenterId);w.Write(s.Rallies.Count);foreach(var rally in s.Rallies.OrderBy(x=>x.Key)){bool layered=s.RallySurfaces.TryGetValue(rally.Key,out var surface);w.Write(layered?~rally.Key:rally.Key);WorldWire.Write(w,rally.Value);if(layered)String(w,surface);}if(s.Site.Kind==PlayableBuildingKind.RelayTower)Number(w,s.ControlledSeconds);}
                Array(w,centerDamage.Values.ToArray(),x=>WorldWire.Write(w,x));Array(w,impacts.ToArray(),x=>WorldWire.Write(w,x));
                w.Write(rallyPaused);w.Write(rallyWork.Count);
                foreach(var row in rallyWork)WriteRallyProgress(w,row.Value);
                Array(w,rallyReceipts.ToArray(),x=>WorldWire.Write(w,x));
                foreach(var layout in new[]{units.CaptureLayout(),buildings.CaptureLayout(),centerDamage.CaptureLayout(),rallyWork.CaptureLayout()})Array(w,layout,i=>w.Write(i));
                if(DominationEnabled)WriteDominationState(w);
                WriteMatchHistory(w);WriteSpatialCompletionExtension(w);WriteTacticalQueueExtension(w);WriteWreckScheduling(w);
                w.Write(0x494E4331);Array(w,incomeEvents.ToArray(),e=>{w.Write(e.Tick);w.Write(e.BuildingId);w.Write((int)e.Owner);w.Write((int)e.Kind);Number(w,e.Position.X);Number(w,e.Position.Z);Number(w,e.Amount);});
            WriteCampaignState(w);WriteBattleMarks(w);WriteBuildingDestructions(w);WriteTeamSignals(w);WriteWrecks(w);WriteShkvalLaunches(w);WriteDefaultCombat(w);WriteOrbital(w);WriteShkvalDamage(w);WriteShkvalBlastTerms(w);WriteMines(w);WriteLingeringVision(w);WriteMineReserves(w);WriteProvingOpening(w);WriteDirectProjectileLaunches(w);WriteFlameHits(w);WriteAirMotionSources(w);WriteProjectileWarheads(w);WriteAlliedOrders(w);
            },nav.CaptureBudget);
            state.Domain=state.CaptureDomain.Bytes;
            state.CaptureNavigationBytes=WorldWire.PackOwned(w=>{WorldWire.WriteOwnedWorldNavigation(w,nav);w.Flush();nav.ReleasePrivateSerializedOutputs();},nav.CaptureBudget);state.Navigation=state.CaptureNavigationBytes.Bytes;
            state.Seed=seed;state.Generation=navigation.Generation;state.Tick=Tick;state.SourceIdentity=sourceIdentity;
            state.CaptureBinding=WorldWire.BindingOwned(profile,nav.CaptureBudget);state.Binding=state.CaptureBinding.Bytes;
            if(offline==null)state.Participants=System.Array.Empty<byte>();
            else{state.CaptureParticipants=OfflineConfigurationWire.BindingOwned(offline,profile,nav.CaptureBudget);state.Participants=state.CaptureParticipants.Bytes;}
            state.CaptureVision=NavigationCaptureVision.CreateOwned(visions.Count,nav.CaptureBudget,output=>{
                int index=0;foreach(var vision in visions.Values){var bytes=WorldWire.PackOwned(w=>WorldWire.Write(w,vision.CaptureState()),nav.CaptureBudget);try{output.Set(index++,bytes);}catch{bytes.Dispose();throw;}}
            });state.Vision=state.CaptureVision.Bytes;return state;
            }catch{state.Dispose();throw;}
        }
        internal static PlayableDomain RestoreWorldBytes(byte[] bytes,PlayableProfile profile,int expectedSeed,string expectedSourceIdentity)=>RestoreConfiguredWorldBytes(bytes,profile,expectedSeed,expectedSourceIdentity,null);
        internal static PlayableDomain RestoreWorldBytesAdmitted(byte[] bytes,PlayableProfile profile,int expectedSeed,string expectedSourceIdentity,NavigationRetentionBudget budget)
            =>RestoreConfiguredWorldBytes(bytes,profile,expectedSeed,expectedSourceIdentity,null,false,budget);
        internal static PlayableDomain RestoreConfiguredWorldBytes(byte[] bytes,PlayableProfile profile,int expectedSeed,string expectedSourceIdentity,OfflineMatchConfiguration configuration,bool allowAiAuthority=false,NavigationRetentionBudget navigationBudget=null)
        =>RestoreWithNavigationFormat(bytes,profile,expectedSeed,expectedSourceIdentity,configuration,NavigationV8Format.Unspecified,allowAiAuthority,navigationBudget);
        internal static PlayableDomain RestoreWithNavigationFormat(byte[] bytes,PlayableProfile profile,int expectedSeed,string expectedSourceIdentity,OfflineMatchConfiguration configuration,NavigationV8Format legacyFormat,bool allowAiAuthority=false,NavigationRetentionBudget navigationBudget=null,LegacyTransactionProfileFormat transactionFormat=LegacyTransactionProfileFormat.Current)
        {
            if(transactionFormat!=LegacyTransactionProfileFormat.Current&&transactionFormat!=LegacyTransactionProfileFormat.Original254)throw new ArgumentException("Unknown transaction profile import format.",nameof(transactionFormat));
            // Decode independently and hydrate only a detached candidate. No worker,
            // starter units, genesis ticks, route calls or policy callbacks are started.
            using var transaction=new NavigationDecodeTransaction(navigationBudget);
            using var navigationInput=new NavigationDecodeTransaction(transaction.Budget);
            var state=PlayableWorldState.DecodeForRestore(bytes,transaction,navigationInput);
            if(state.AiAuthority.Length>0&&!allowAiAuthority)throw new ArgumentException("Live AI world requires the authority restore API.");
            bool legacyQueue=profile.Navigation.HasCrowdV1Defaults&&state.Binding.SequenceEqual(WorldWire.Binding(profile,true));
            bool legacyMarch=legacyQueue||profile.Navigation.HasCrowdV1Defaults&&state.Binding.SequenceEqual(WorldWire.BindingLegacyMarch(profile));
            if(legacyQueue&&profile.UnitOrderQueueLimit!=64)throw new ArgumentException("Legacy world requires default absent queue metadata.");
            if(state.Seed!=expectedSeed||state.SourceIdentity!=expectedSourceIdentity||!legacyMarch&&!state.Binding.SequenceEqual(WorldWire.Binding(profile)))throw new ArgumentException("World source/profile/map binding mismatch.");
            if(!state.Participants.SequenceEqual(configuration==null?System.Array.Empty<byte>():OfflineConfigurationWire.Binding(configuration,profile,legacyQueue,legacyMarch)))throw new ArgumentException("World roster/map assignment binding mismatch.");
            var nav=UnpackPrivate(state.Navigation,0,state.Navigation.Length,r=>ReadNavigationSessionState(r,legacyFormat),transaction);
            // The section reader and trailing-data check have finished. Its DTO
            // and private Host BODY owner belong to the original outer scope.
            state.Navigation=null;navigationInput.Dispose();
            nav.RestoreBudget=transaction.Budget;
            if(nav==null||nav.Generation!=state.Generation||nav.Geometry==null)throw new ArgumentException("Invalid world navigation binding.");
            PlayableDomain detached=null;bool complete=false;
            try{
            NavigationSession.DecodeDetachedHostAuthority(nav,transaction,out nav.PreparedHost,out nav.PreparedAuthority,out nav.AdmissionPublicationIdentity);nav.HostPrepared=true;
            if(nav.PreparedHost?.AccruedCredits==true)NavigationAccruedCredits.Validate(nav.PreparedBank,nav.PreparedHost,state.Generation,nav.RequestSequence,state.Tick);
            bool bodyValidatedPrivateNavigation=nav.PreparedAuthority?.HasCatalog==true;
            var geometry=nav.PreparedAuthority?.Geometry.Facade??transaction.Record(()=>new NavGeometry(nav.Geometry.HalfExtent,nav.Geometry.Obstacles,nav.Geometry.Revision));
            var candidate=UnpackPrivate(state.Domain,0,state.Domain.Length,r=>{
                int termCount=r.ReadInt32();bool crowdTerms=termCount==-1;int termVersion=0;
                if(crowdTerms){termVersion=r.ReadInt32();if(transactionFormat!=LegacyTransactionProfileFormat.Current||legacyQueue||legacyMarch||(termVersion<1||termVersion>15))throw new ArgumentException("Invalid crowd term registry version/format.");termCount=r.ReadInt32();}
                if(termCount<1||termCount>10000)throw new ArgumentException("Invalid term registry.");
                var termRows=new System.Collections.Generic.Dictionary<int,PlayableProfile>();
                for(int i=0;i<termCount;i++){int revision=r.ReadInt32();string name=String(r);var data=profile.CopyData();data.ResetCrowdMotionV1();data.navigationMaxAccruedCredits=0;data.orbitalMineEnemyClearanceTankBodies=OrbitalMinePlacement.DefaultTankBodies;data.independentLabStatsVersion=0;data.relayTransferIncomeGap=PlayableProfile.DefaultRelayTransferIncomeGap;data.groupCorridorMaximumExcessPercent=0;data.revision=revision;if(legacyQueue)data.unitOrderQueueLimit=64;foreach(var descriptor in transactionFormat==LegacyTransactionProfileFormat.Original254?LegacyTransactionProfileCodec.Fields:legacyQueue?LegacyQueueCodec.Fields:legacyMarch?LegacyMarchCodec.Fields:PlayableProfileMetadata.PreCrowdFields.Concat(OrbitalProfileMetadata.Fields))descriptor.Write(data,Number(r));foreach(var descriptor in PlayableProfileMetadata.WreckFields.Concat(PlayableProfileMetadata.HawkFields).Concat(PlayableProfileMetadata.FactoryFields).Concat(PlayableProfileMetadata.TankReverseFields))descriptor.Write(data,Number(r));if(crowdTerms)foreach(var descriptor in PlayableProfileMetadata.CrowdFields)descriptor.Write(data,Number(r));if(termVersion>=2&&Boolean(r)){int cap=r.ReadInt32();PlayableProfileMetadata.AccruedCreditField.Write(data,cap);}if(termVersion>=3)OrbitalProfileMetadata.MineEnemyClearanceField.Write(data,Number(r));
                    if(termVersion>=4&&Boolean(r))
                    {
                        data.independentLabStatsVersion=1;
                        foreach(var field in PlayableProfileMetadata.IndependentLabFields)field.Write(data,Number(r));
                    }
                    if(termVersion>=5)PlayableProfileMetadata.RelayTransferIncomeGapField.Write(data,Number(r));
                    if(termVersion>=6)foreach(var field in PlayableProfileMetadata.SkatFields) field.Write(data,Number(r));
                    if(termVersion>=7)foreach(var field in PlayableProfileMetadata.ExplorerRocketFields) field.Write(data,Number(r));
                    if(termVersion>=11)foreach(var field in PlayableProfileMetadata.IglaFields)field.Write(data,Number(r));
                    data.cerberusEngagementRange=termVersion>=10?Number(r):PlayableProfile.DefaultCerberusEngagementRange;
                    if(termVersion>=9)foreach(var field in PlayableProfileMetadata.CerberusFields) field.Write(data,Number(r));
                    if(termVersion>=8)foreach(var field in PlayableProfileMetadata.DominationFields) field.Write(data,Number(r));
                    PlayableProfileMetadata.ResetNewUnitTerms(data);
                    if(termVersion>=12)foreach(var field in PlayableProfileMetadata.NewUnitTermFields)field.Write(data,Number(r));
                    if(termVersion>=13)foreach(var field in PlayableProfileMetadata.LeviathanFields)field.Write(data,Number(r));
                    if(termVersion>=15)foreach(var field in PlayableProfileMetadata.BreacherFields)field.Write(data,Number(r));
                    data.typedCombat=termVersion>=14&&Boolean(r);
                    if(data.typedCombat)foreach(var field in PlayableProfileMetadata.TypedCombatFields)field.Write(data,Number(r));
                    var bound=PlayableProfile.Create(data,profile.AuthoredMap,name);if(termRows.ContainsKey(revision)||NativeBalanceFields.ValidateLiveDifference(profile,bound)!=null)throw new ArgumentException("Invalid transaction profile.");termRows.Add(revision,bound);}
                if(termVersion==14&&!termRows.Values.Any(p=>p.TypedCombat)||termVersion==13&&!termRows.Values.Any(p=>p.HasCustomLeviathanTerms)||
                    termVersion==1&&!termRows.Values.Any(p=>!p.Navigation.HasCrowdV1Defaults)||
                    termVersion==2&&!termRows.Values.Any(p=>p.HasAccruedCreditExtension)||
                    termVersion==3&&!termRows.Values.Any(p=>p.MineEnemyClearanceTankBodies!=OrbitalMinePlacement.DefaultTankBodies)||
                    termVersion==4&&!termRows.Values.Any(p=>p.UsesIndependentLabStats)||
                    termVersion==5&&!termRows.Values.Any(p=>p.RelayTransferIncomeGap!=PlayableProfile.DefaultRelayTransferIncomeGap)||
                    termVersion==6&&!termRows.Values.Any(p=>p.HasCustomSkatTerms)||
                    termVersion==8&&!termRows.Values.Any(p=>p.HasCustomDominationTerms)||
                    termVersion==12&&!termRows.Values.Any(p=>p.HasIndependentNewUnitTerms))throw new ArgumentException("Redundant default crowd term registry extension.");
                if(!termRows.TryGetValue(profile.Revision,out var currentTerms)||!WorldWire.Binding(currentTerms).SequenceEqual(WorldWire.Binding(profile)))throw new ArgumentException("Current transaction profile mismatch.");
                bool patrol=Boolean(r);var d=new PlayableDomain(profile,state.Generation,patrol,true,geometry,configuration,transaction.Budget,nav.PreparedAuthority){Tick=state.Tick};detached=d;foreach(var term in termRows)d.termProfiles[term.Key]=term.Key==profile.Revision?profile:term.Value;
                if(configuration!=null&&patrol)throw new ArgumentException("Offline world cannot enable diagnostic patrol.");
                d.WinnerTeam=Boolean(r)?(int?)r.ReadInt32():null;foreach(var owner in Array(r,()=>EnumValue<PlayableOwner>(r)))if(!d.HasOwner(owner)||!d.eliminated.Add(owner))throw new ArgumentException("Invalid eliminated roster.");int sequences=r.ReadInt32();if(sequences<0||sequences>d.ownerCredits.Count)throw new ArgumentException("Invalid command watermarks.");for(int i=0;i<sequences;i++){var owner=EnumValue<PlayableOwner>(r);long sequence=r.ReadInt64();if(configuration==null||!d.HasOwner(owner)||sequence<1||d.offlineSequences.ContainsKey(owner))throw new ArgumentException("Invalid owner command watermark.");d.offlineSequences.Add(owner,sequence);}int accounts=r.ReadInt32();if(accounts!=d.ownerCredits.Count)throw new ArgumentException("Invalid owner accounts.");d.ownerCredits.Clear();for(int i=0;i<accounts;i++){var owner=EnumValue<PlayableOwner>(r);if(!d.HasOwner(owner)||d.ownerCredits.ContainsKey(owner))throw new ArgumentException("Invalid account owner.");d.ownerCredits.Add(owner,Number(r));}
                d.nextAiSequence=r.ReadInt64();if(d.nextAiSequence<1)throw new ArgumentException("Invalid AI sequence allocator.");d.nextOrderRevision=r.ReadInt64();d.nextId=r.ReadInt32();d.nextProjectile=r.ReadInt32();d.nextProductionSequence=r.ReadInt64();d.nextResearchSequence=r.ReadInt64();if(r.ReadInt64()!=state.Tick)throw new ArgumentException("Domain/envelope tick binding mismatch.");
                int incomeCount=r.ReadInt32();if(incomeCount<0||incomeCount>d.Owners.Count())throw new ArgumentException("Invalid income owner count.");for(int i=0;i<incomeCount;i++){var owner=EnumValue<PlayableOwner>(r);var total=Number(r);if(!d.HasOwner(owner)||total<0||d.settledIncome.ContainsKey(owner))throw new ArgumentException("Invalid settled income owner/value.");d.settledIncome.Add(owner,total);}
                d.credits=Number(r);d.enemyCredits=Number(r);d.incomeClock=Number(r);d.elapsed=Number(r);d.Outcome=EnumValue<PlayableMatchOutcome>(r);
                foreach(var u in Array(r,()=>ReadUnit(r))){if(u==null||d.units.ContainsKey(u.Id))throw new ArgumentException("Duplicate/null world unit.");d.units.Add(u.Id,u);}
                foreach(var b in Array(r,()=>ReadBuilding(r))){if(b==null||d.buildings.ContainsKey(b.Id))throw new ArgumentException("Duplicate/null world building.");d.buildings.Add(b.Id,b);}
                d.projectiles.AddRange(Array(r,()=>ReadProjectile(r)));
                int owners=r.ReadInt32();if(owners<0||owners>d.ownerCredits.Count)throw new ArgumentException("Invalid research owners.");for(int i=0;i<owners;i++){var owner=EnumValue<PlayableOwner>(r);if(!d.HasOwner(owner)||d.research.ContainsKey(owner))throw new ArgumentException("Duplicate research owner.");d.research.Add(owner,Array(r,()=>ReadResearchOrder(r)).ToList());}
                int sites=r.ReadInt32();if(sites!=d.sites.Count)throw new ArgumentException("Invalid site count.");var seen=new System.Collections.Generic.HashSet<int>();for(int i=0;i<sites;i++){int id=r.ReadInt32();if(!seen.Add(id)||!d.sites.TryGetValue(id,out var s))throw new ArgumentException("Invalid territory identity.");s.Claimant=Boolean(r)?(PlayableOwner?)EnumValue<PlayableOwner>(r):null;s.Locked=Boolean(r)?(PlayableOwner?)EnumValue<PlayableOwner>(r):null;s.Progress=Number(r);s.Contested=Boolean(r);s.CenterId=r.ReadInt32();int rallyCount=r.ReadInt32();if(rallyCount<0||rallyCount>s.Site.Slots.Count+1)throw new ArgumentException("Invalid pad rally count.");for(int j=0;j<rallyCount;j++){int slot=r.ReadInt32();var point=ReadPoint(r);if(slot<0){slot=~slot;string surface=String(r);if(!d.navigation.Crowd.ValidLocation(new NavLocation(point,surface),0))throw new ArgumentException("Invalid pad surface.");s.RallySurfaces.Add(slot,surface);}if(slot<0||slot!=0&&!s.Site.Slots.Any(x=>x.Id==slot)||s.Rallies.ContainsKey(slot))throw new ArgumentException("Invalid pad rally identity.");s.Rallies.Add(slot,point);}if(s.Site.Kind==PlayableBuildingKind.RelayTower)s.ControlledSeconds=Number(r);}
                foreach(var damage in Array(r,()=>ReadPlayableCenterDamageSnapshot(r))){if(damage==null)throw new ArgumentException("Null damage fact.");d.centerDamage.Add(damage.CenterId+":"+damage.AttackerId,damage);}
                d.impacts.AddRange(Array(r,()=>ReadPlayableImpactSnapshot(r)));
                d.rallyPaused=Boolean(r);int count=r.ReadInt32();if(count<0||count>d.buildings.Count)throw new ArgumentException("Invalid rally count.");
                var restoredRequests=d.navigation.RestoreWorldState(nav);
                d.navigation.Crowd.ProductionEscape=d.GroundProductionEscape;
                for(int i=0;i<count;i++){
                    d.ReadRallyProgress(r,state.Generation,geometry,restoredRequests);
                }
                d.rallyReceipts.AddRange(Array(r,()=>ReadPlayableCommandReceipt(r)));
                d.units.RestoreLayout(Array(r,()=>r.ReadInt32()));d.buildings.RestoreLayout(Array(r,()=>r.ReadInt32()));d.centerDamage.RestoreLayout(Array(r,()=>r.ReadInt32()));d.rallyWork.RestoreLayout(Array(r,()=>r.ReadInt32()));if(d.DominationEnabled)d.ReadDominationState(r);d.ReadMatchHistory(r);d.ReadSpatialCompletionExtension(r);d.ReadTacticalQueueExtension(r,legacyQueue);d.ReadWreckScheduling(r);
                if(r.BaseStream.Position<r.BaseStream.Length)
                {
                    if(r.ReadInt32()!=0x494E4331)throw new ArgumentException("Invalid income presentation extension.");
                    d.incomeEvents.AddRange(Array(r,()=>Record(r,()=>new PlayableIncomeEvent(r.ReadInt64(),r.ReadInt32(),EnumValue<PlayableOwner>(r),EnumValue<PlayableBuildingKind>(r),new NavPoint(Number(r),Number(r)),Number(r)))));
                    foreach(var e in d.incomeEvents)if(e.Tick<0||e.Tick>d.Tick||e.BuildingId<=0||!d.HasOwner(e.Owner)||e.Amount<=0)throw new ArgumentException("Invalid income event.");
                }
                d.ReadCampaignState(r);d.ReadBattleMarks(r);d.ReadBuildingDestructions(r);d.ReadTeamSignals(r);d.ReadWrecks(r);d.ReadShkvalLaunches(r);d.ReadDefaultCombat(r);d.ReadOrbital(r);d.ReadShkvalDamage(r);d.ReadShkvalBlastTerms(r);d.ReadMines(r);d.ReadLingeringVision(r);d.ReadMineReserves(r);d.ReadProvingOpening(r);d.ReadDirectProjectileLaunches(r);d.ReadFlameHits(r);d.ReadAirMotionSources(r,transaction);d.ReadProjectileWarheads(r);d.ReadAlliedOrders(r);return d;
            },transaction);
            foreach(var section in state.Vision){var v=UnpackPrivate(section,0,section.Length,ReadPlayableVisionState,transaction);if(v==null||!candidate.Owners.Any(x=>candidate.TeamOf(x)==v.Team)||candidate.visions.ContainsKey(v.Team))throw new ArgumentException("Invalid world vision binding.");var next=new PlayableVision(v.Team,profile.ArenaHalfExtent,profile.ArenaHalfExtent,profile.VisionCellSize,profile.FogEdgeFeather);next.RestoreState(v);candidate.visions.Add(v.Team,next);}
            foreach(var vision in candidate.visions.Values.Select(x=>x.CaptureState()))foreach(var relay in vision.KnownRelays)
                if(!candidate.sites.TryGetValue(relay.SiteId,out var site)||site.Site.Kind!=PlayableBuildingKind.RelayTower||relay.Owner.HasValue&&!candidate.HasOwner(relay.Owner.Value))throw new ArgumentException("Invalid remembered relay binding.");
            foreach(var v in candidate.visions.Values.Select(x=>x.CaptureState()))foreach(var known in v.KnownBuildings)if(!candidate.HasOwner(known.Owner)||known.Team!=candidate.TeamOf(known.Owner)||known.Team==v.Team||known.Id>=candidate.nextId)throw new ArgumentException("Invalid remembered building binding.");
            // RestoreWorldState has authenticated every consumed catalog field and
            // installed its exact maps before these cross-domain checks run.
            var validationNavigation=bodyValidatedPrivateNavigation?nav:null;
            candidate.ValidateWorld(validationNavigation);candidate.ValidateGroupOrders();candidate.ValidateSpatialCompletions(validationNavigation);candidate.ValidateTacticalQueues(validationNavigation);candidate.ValidateDomainLocationValues();complete=true;return candidate;
            }finally{nav.PreparedBank?.Release();nav.PreparedBank=null;nav.PreparedTraffic?.Release();nav.PreparedTraffic=null;nav.PreparedHost?.Release();nav.PreparedAuthority?.Release();nav.PreparedHost=null;nav.PreparedAuthority=null;if(!complete)detached?.DestroyOwnedNavigation();}
        }
        private bool HasValidCenterOwner(SiteState site, Building building)
        {
            if (site.Locked == building.Owner) return true;
            // Natural elimination clears the capture but keeps a materialized mine in its slot.
            return building.Kind == PlayableBuildingKind.Mine && building.Phase != ConstructionPhase.Pending &&
                eliminated.Contains(building.Owner) && !site.Locked.HasValue && !site.Claimant.HasValue &&
                site.Progress == 0 && !site.Contested;
        }

        private void ValidateWorld(NavigationSessionState privateNavigation)
        {
            void Require(bool condition,string reason){if(!condition)throw new ArgumentException("Invalid world: "+reason);}
            bool Ref(int id)=>id>=0&&id<nextId;
            Require(ownerCredits.Count==Owners.Count()&&ownerCredits.All(x=>HasOwner(x.Key)&&x.Value>=0),"owner economy");
            if(offline?.CampaignOpening==true)ValidateCampaignState();
            else if(offline!=null){var alive=Owners.Where(x=>!eliminated.Contains(x)).Select(TeamOf).Distinct().ToArray();Require(Outcome==PlayableMatchOutcome.ManuallyFinished?(matchManual&&WinnerTeam==null):Outcome==PlayableMatchOutcome.Playing?(WinnerTeam==null&&(alive.Length!=1||offline.Roster.Select(x=>x.Team).Distinct().Count()==1)):Outcome==PlayableMatchOutcome.TeamWon&&offline.Roster.Select(x=>x.Team).Distinct().Count()>1&&(dominationVictory?DominationEnabled&&WinnerTeam==leadTeam&&alive.Contains(leadTeam)&&dominationScore>=profile.DominationTarget:alive.Length==1&&WinnerTeam==alive[0]),"team result");Require(units.Values.Where(x=>eliminated.Contains(x.Owner)).All(x=>x.Target==0&&!x.HasAttackMove&&x.CurrentOrder==null)&&buildings.Values.Where(x=>eliminated.Contains(x.Owner)).All(x=>x.Orders.Count==0&&!x.RepeatTank&&x.Repair==null&&x.Phase!=ConstructionPhase.Pending),"eliminated inert actors");}

            Require(nextAiSequence>offlineSequences.Values.DefaultIfEmpty(0).Max(),"authority sequence watermark");
            Require(nextOrderRevision>0&&nextId>0&&nextProjectile>0&&nextProductionSequence>0&&nextResearchSequence>0&&credits>=0&&enemyCredits>=0&&incomeClock>=-1e-9&&incomeClock<1+1e-9&&elapsed>=0,"allocators/economy");
            var ids=new System.Collections.Generic.HashSet<int>();
            foreach(var u in units.Values){Require(u.Id>0&&u.Id<nextId&&ids.Add(u.Id)&&u.Health>0&&u.Health<=RestorableUnitHealthLimit(u.Owner,u.Kind)+1e-9&&TryActor(u.Id,out _),"unit identity/health/crowd");Require(Ref(u.Target)&&Ref(u.BurstTarget)&&u.Reload>=0&&u.Repath>=0&&u.StoppedSeconds>=0&&u.BurstDelay>=0&&u.HawkBurstReload>=0&&(u.Kind!=PlayableEntityKind.Hawk||u.BurstRemaining==0||u.HawkBurstReload>0)&&u.BurstRemaining>=0&&u.BurstRemaining<=u.BurstSize&&u.BurstSequence>=0&&u.BurstSpread>=0,"combat continuation");
                // Proving recipes retain scenario lineage, but the live research
                // toggles own their upgrades instead of an authored unit override.
                bool proving=offline?.ProvingGround!=null;
                Require(u.ScenarioIndex>=-1&&u.AuthoredUpgrade.HasValue==(!proving&&u.ScenarioIndex>=0),"scenario lineage");
                if(u.ScenarioIndex>=0)
                {
                    Require(offline!=null&&u.ScenarioIndex<offline.ScenarioUnits.Count,"scenario source index");
                    var authored=offline.ScenarioUnits[u.ScenarioIndex];
                    Require((authored.LogicalPlayer==offline.Roster[(int)u.Owner].LogicalPlayer||CampaignTransferred(u))&&
                        authored.Kind==u.Kind&&(proving||authored.Upgraded==u.AuthoredUpgrade.Value)&&
                        units.Values.Count(x=>x.ScenarioIndex==u.ScenarioIndex)==1,"authored variant binding");
                }
                Require(PlayableUnitRules.Aircraft(u.Kind)==(u.Air!=null),"air kind binding");if(u.Kind==PlayableEntityKind.Skat)Require(u.DroneRepair.Target>=0&&u.DroneRepair.Target<nextId&&u.DroneRepair.BeamTarget>=0&&u.DroneRepair.BeamTarget<nextId&&(!u.DroneRepair.Returning||u.DroneRepair.Detour),"repair drone continuation");TryActor(u.Id,out var n);Require(n.Id==u.Id&&HasOwner(u.Owner)&&n.Team==TeamOf(u.Owner)&&n.CanYield==(u.Kind==PlayableEntityKind.Tank)&&n.ReverseDistance==(u.Kind==PlayableEntityKind.Tank?profile.TankReverseDistance:0)&&n.ReverseSpeedRatio==(u.Kind==PlayableEntityKind.Tank?profile.TankReverseSpeedRatio:0)&&n.ReverseConeRadians==(u.Kind==PlayableEntityKind.Tank?profile.TankReverseConeRadians:0)&&n.Radius==PlayableUnitRules.Radius(profile,u.Kind)&&n.TurnSpeed==PlayableUnitRules.Turn(profile,u.Kind)&&n.Speed==PlayableUnitRules.Speed(profile,u.Kind,UnitChassis(u)),"typed crowd binding");
                if(u.LastOrder!=null){var o=u.LastOrder;Require(o.UnitId==u.Id&&o.Owner==u.Owner&&o.Generation==navigation.Generation&&o.Revision>0&&o.Revision<nextOrderRevision&&o.Sequence>0&&o.Tick>=0&&o.Tick<=Tick&&Enum.IsDefined(typeof(PlayableOrderOrigin),o.Origin)&&Enum.IsDefined(typeof(PlayableCommandKind),o.Kind),"order provenance binding");Require(o.Origin==PlayableOrderOrigin.Ai?!string.IsNullOrWhiteSpace(o.Source)&&o.JobId>0&&o.ActionId>0:o.Source==null&&o.JobId==0&&o.ActionId==0,"order origin correlation");Require(o.Kind==PlayableCommandKind.Hold||o.Kind==PlayableCommandKind.Stop||o.Kind==PlayableCommandKind.Move||o.Kind==PlayableCommandKind.AttackMove||o.Kind==PlayableCommandKind.Attack||o.Kind==PlayableCommandKind.Follow||o.Kind==PlayableCommandKind.RepairTarget&&u.Kind==PlayableEntityKind.Skat,"tactical order provenance");}
                if(u.CurrentOrder!=null){var o=u.CurrentOrder;Require(o.UnitId==u.Id&&o.Owner==u.Owner&&o.Generation==navigation.Generation&&o.CommandSequence>0&&o.IssuedTick>=0&&o.IssuedTick<=Tick&&Ref(o.TargetId),"tactical binding");if(o.Kind==PlayableTacticalOrderKind.Follow)Require(o.TargetId>0&&o.TargetId!=u.Id&&!buildings.ContainsKey(o.TargetId),"Follow leader identity");}}
            Require(navigation.Crowd.Units.Count==units.Values.Count(u=>u.Air==null),"foreign crowd actor");
            var productionIds=new System.Collections.Generic.HashSet<long>();var slots=new System.Collections.Generic.HashSet<string>();
            foreach(var b in buildings.Values){
                Require(HasOwner(b.Owner)&&b.Id>0&&b.Id<nextId&&ids.Add(b.Id)&&sites.TryGetValue(b.SiteId,out _)&&b.TermsRevision>0&&b.PaidCost==TerritoryRules.Cost(Terms(b.TermsRevision),b.Kind)&&b.Health>=0&&HasRestorableBuildingHealth(b)&&b.Build>=0&&b.Build<=TerritoryRules.Duration(Terms(b.TermsRevision),b.Kind)&&b.Ready==(b.Phase==ConstructionPhase.Ready)&&b.RetryAt>=0&&b.Orders.Count<=MaximumProductionOrders,"building identity/health/payment");
                var site=sites[b.SiteId];Require(slots.Add(b.SiteId+":"+b.SlotId)&&b.SlotId>=0&&(b.SlotId<=site.Site.Slots.Count||TerritoryRules.DefenseSlot(b.SlotId)&&site.Site.DefenseSlots(profile).Any(x=>x.Id==b.SlotId)),"slot binding");
                if(b.SlotId==0)Require(b.ParentId==0&&b.Kind==site.Site.Kind&&site.CenterId==b.Id&&HasValidCenterOwner(site,b)&&b.Position.Equals(site.Site.Position),"center binding");
                else{Require(TerritoryRules.DefenseSlot(b.SlotId)==(TerritoryRules.Defensive(b.Kind)),"defense slot kind");Require(buildings.TryGetValue(b.ParentId,out var parent)&&parent.SiteId==b.SiteId&&parent.SlotId==0&&parent.Owner==b.Owner&&b.Position.Equals((TerritoryRules.DefenseSlot(b.SlotId)?site.Site.DefenseSlots(profile).Single(x=>x.Id==b.SlotId):site.Site.Slots[b.SlotId-1]).Position)&&(b.Heading==TerritoryRules.BuildingHeading||((b.Kind==PlayableBuildingKind.ExperimentalWorkshop||b.Kind==PlayableBuildingKind.Factory&&b.LaunchPhase>FactoryReleaseRules.Closed)&&b.Heading==site.Site.Slots[b.SlotId-1].Heading)),"parent/slot binding");}
                if(b.Gauss!=null)Require(b.Kind==PlayableBuildingKind.GaussTower&&b.Weapon!=null&&b.Gauss.VisibleSeconds>=0&&b.Gauss.Targets.Length==b.Gauss.Damage.Length&&b.Gauss.Next>=0&&b.Gauss.Next<=b.Gauss.Targets.Length&&b.Gauss.Targets.All(id=>id>0)&&b.Gauss.Targets.Distinct().Count()==b.Gauss.Targets.Length&&b.Gauss.Damage.All(x=>x>=0),"gauss continuation");
                if(b.Healing!=null)Require(b.Kind==PlayableBuildingKind.RepairTower&&b.Healing.Target>=0&&Math.Abs(b.Healing.Pitch)<=Math.PI/2+1e-9,"repair tower continuation");
                if(b.Weapon!=null)Require(TerritoryRules.ArmedDefense(b.Kind)&&b.Weapon.Target>=0&&b.Weapon.Remaining>=0&&b.Weapon.Remaining<=b.Weapon.BurstSize&&b.Weapon.BurstSize>=0&&b.Weapon.BurstSpread>=0&&b.Weapon.BurstSequence>=0&&b.Weapon.ShotSequence>=0&&b.Weapon.Reload>=0&&b.Weapon.Delay>=0&&Math.Abs(b.Weapon.Pitch)<=Math.PI/2+1e-9,"turret continuation");
                Require(b.LastDamageTime==null||(b.LastDamageTime>=0&&b.LastDamageTime<=elapsed),"damage clock");foreach(int id in b.Evacuated)Require(id>0&&id<nextId,"evacuation reference");
                Require(b.Orders.Count(o=>o.IsUpgrade)<=1&&!(b.ProducerUpgrade!=null&&b.Orders.Any(o=>o.IsUpgrade)),"duplicate producer upgrade");
                for(int i=0;i<b.Orders.Count;i++)
                {
                    var o=b.Orders[i];
                    Require(o!=null&&(PlayableUnitRules.Produces(b.Kind,o.Kind)||
                        PlayableUnitRules.RequiresTierThree(o.Kind)&&(PlayableUnitRules.Aircraft(o.Kind)?b.Kind==PlayableBuildingKind.Hangar:b.Kind==PlayableBuildingKind.Factory))&&b.Ready&&b.Sale==null&&o.Id>0&&o.Id<nextProductionSequence&&productionIds.Add(o.Id)&&o.Remaining>=0&&o.Remaining<=o.Duration&&(!o.Active||i==0),"production order identity");
                    if(o.IsUpgrade)
                        Require(o.PopulationCost==0&&o.SpeedMultiplier==1&&o.SpeedRevision==0&&(o.Active?o.TermsRevision>0&&o.PaidCost==Terms(o.TermsRevision).ProducerUpgradeCost(b.Kind)&&o.Duration==ActionDuration(Terms(o.TermsRevision).ProducerUpgradeSeconds(b.Kind)):o.TermsRevision==0&&o.PaidCost==0&&o.Duration==0&&o.Remaining==0),"producer upgrade payment");
                    else
                    {
                        Require(o.TermsRevision>0&&o.PaidCost==PlayableUnitRules.Cost(Terms(o.TermsRevision),o.Kind)&&o.PopulationCost==PlayableUnitRules.Population(Terms(o.TermsRevision),o.Kind),"production payment/capacity");
                        Require(o.Active?o.SpeedRevision>0&&o.SpeedMultiplier==(b.ProducerUpgrade?.Complete==true?Terms(o.SpeedRevision).UpgradedProducerSpeedMultiplier:1):o.SpeedRevision==0&&o.SpeedMultiplier==1,"production speed binding");
                        Require(o.Duration==ActionDuration(PlayableUnitRules.Duration(Terms(o.TermsRevision),o.Kind))/o.SpeedMultiplier,"production duration binding");
                    }
                }
                if(b.ProducerUpgrade!=null)
                {
                    var u=b.ProducerUpgrade;
                    Require((b.Kind==PlayableBuildingKind.Factory||b.Kind==PlayableBuildingKind.Hangar)&&b.Ready&&u.TermsRevision>0&&u.PaidCost==Terms(u.TermsRevision).ProducerUpgradeCost(b.Kind)&&u.Duration==ActionDuration(Terms(u.TermsRevision).ProducerUpgradeSeconds(b.Kind))&&u.Complete&&u.Elapsed==u.Duration,"completed producer upgrade binding");
                }
                if(b.Upgrade!=null){var u=b.Upgrade;Require(b.Kind==PlayableBuildingKind.Refinery&&b.Ready&&u.TermsRevision>0&&u.PaidCost==Terms(u.TermsRevision).RefineryUpgradeCost&&u.Duration==Terms(u.TermsRevision).RefineryUpgradeSeconds&&u.Elapsed>=0&&u.Elapsed<=u.Duration&&u.Complete==(u.Elapsed==u.Duration),"refinery binding");}
                if(b.Sale!=null)Require(b.Repair==null&&b.Orders.Count==0&&b.Sale.Elapsed>=0&&b.Sale.Elapsed<b.Sale.Duration&&b.Sale.TermsRevision>0&&b.Sale.Duration==Terms(b.Sale.TermsRevision).BuildingSaleDemolitionSec,"sale settlement");
                if(b.Repair!=null){var r=b.Repair;var repairProfile=Terms(r.TermsRevision);double max=TerritoryRules.Health(repairProfile,b.Kind);Require(b.Ready&&r.MissingHealth>0&&r.MissingHealth<=max&&r.TermsRevision>0&&r.TotalCost==TerritoryRules.Cost(repairProfile,b.Kind)*repairProfile.BuildingRepairCostRatio*(r.MissingHealth/max)&&r.Duration==repairProfile.BuildingRepairDurationSec*(r.MissingHealth/max)&&r.PaidSeconds>=0&&r.PaidSeconds<r.Duration&&r.SettlementElapsed>=0&&r.SettlementElapsed<1+1e-9,"repair settlement");}
            }
            Require(!buildings.Values.Any(b=>b.Kind==PlayableBuildingKind.RelayTower),"relays are not buildings");
            foreach(var s in sites.Values.Where(s=>s.Site.Kind==PlayableBuildingKind.RelayTower))Require(s.CenterId==0&&s.Rallies.Count==0&&s.ControlledSeconds>=0&&!double.IsNaN(s.ControlledSeconds)&&!double.IsInfinity(s.ControlledSeconds)&&(!s.Locked.HasValue||s.Claimant==s.Locked&&s.Progress>0),"relay control binding");
            foreach(var s in sites.Values)Require((!s.Claimant.HasValue||HasOwner(s.Claimant.Value))&&(!s.Locked.HasValue||HasOwner(s.Locked.Value))&&s.Progress>=0&&s.Progress<=1&&(s.CenterId==0||(buildings.TryGetValue(s.CenterId,out var b)&&b.SlotId==0&&b.SiteId==s.Site.Id&&HasValidCenterOwner(s,b))),"territory binding");
            var researchIds=new System.Collections.Generic.HashSet<long>();
            foreach(var pair in research)
            {
                Require(pair.Value.All(o=>o!=null)&&pair.Value.GroupBy(o=>o.CenterId).All(g=>g.Count(o=>!o.Complete)<=MaximumResearchOrders&&g.Count(o=>o.Active)<=1)&&pair.Value.Where(o=>!PlayableResearchRules.Local(o.Kind)).Select(o=>o.Kind).Distinct().Count()==pair.Value.Count(o=>!PlayableResearchRules.Local(o.Kind))&&pair.Value.Where(o=>PlayableResearchRules.Local(o.Kind)).Select(o=>o.CenterId).Distinct().Count()==pair.Value.Count(o=>PlayableResearchRules.Local(o.Kind)),"research capacity/kind");
                long previous=0;
                foreach(var o in pair.Value)
                {
                    Require(Enum.IsDefined(typeof(PlayableResearchKind),o.Kind)&&o.Id>previous&&o.Id<nextResearchSequence&&researchIds.Add(o.Id)&&o.CenterId>0&&o.CenterId<nextId,"research identity/order");previous=o.Id;
                    if(PlayableResearchRules.Local(o.Kind))Require(buildings.TryGetValue(o.CenterId,out var localCenter)&&localCenter.Kind==PlayableBuildingKind.ScientificCenter&&localCenter.Owner==pair.Key,"local center upgrade binding");
                    if(o.Complete)Require(!o.Active&&o.PaidCost>=0&&o.Duration>0&&o.Elapsed==o.Duration,"completed research terms");
                    else if(o.Active)Require(ReadyResearchCenter(o.CenterId,pair.Key)&&o.PaidCost>=0&&o.Duration>0&&o.Elapsed>=0&&o.Elapsed<o.Duration,"active research terms/center");
                    else Require(o.PaidCost==0&&o.Duration==0&&o.Elapsed==0,"unpaid waiting research");
                    if(!o.Complete&&buildings.TryGetValue(o.CenterId,out var center))Require(center.Owner==pair.Key&&center.Kind==PlayableBuildingKind.ScientificCenter,"research owner/history");
                }
            }
            // Capacity is enforced when admitting production, not on restored totals:
            // Control Hack may legally raise living + already paid reservations above it.
            // Population is derived from the validated live actors and production orders.
            using var validationCapture=privateNavigation==null?navigation.CaptureOwnedState():null;
            var navState=privateNavigation??validationCapture;
            foreach(var order in navState.Orders)Require(order.Entity>0&&Ref(order.Entity),"navigation order reference");
            foreach(var request in navState.Requests){Require(request.Entity!=0&&request.Entity!=int.MinValue&&
                (Ref(Math.Abs(request.Entity))||request.Entity<0&&Ref((-request.Entity-1)/RallyKinds.Length+1)),"navigation request reference");Require(profile.Navigation.MatchesWireValues(request.ProfileValues,true),"navigation effective profile binding");}
            foreach(var point in navState.Reservations.Concat(navState.RetainedGoals))Require(units.ContainsKey(point.Entity),"navigation live intent binding");
            foreach(int index in navState.PendingRequestIndices)Require(units.ContainsKey(navState.Requests[index].Entity),"pending actor binding");
            foreach(int index in navState.ProbeRequestIndices){var req=navState.Requests[index];Require(rallyWork.Values.Any(work=>work.Lanes.Any(l=>l.Request==req.Request&&l.ProbeKey==-req.Entity)),"rally probe binding");}
            var shots=new System.Collections.Generic.HashSet<int>();foreach(var p in projectiles){Require(p!=null&&HasOwner(p.Faction)&&p.Id>0&&p.Id<nextProjectile&&shots.Add(p.Id)&&p.Owner>0&&Ref(p.Owner)&&Ref(p.Target)&&p.Damage>0,"projectile identity");if(p.Hawk!=null){Require((p.Kind==PlayableEntityKind.Hawk||p.Kind==PlayableEntityKind.Explorer)&&p.Spatial&&p.Hawk.Target==p.Target&&p.Hawk.RemainingLife>0&&p.Hawk.Position.Ground.Equals(p.Position)&&p.Hawk.Position.Y==p.Height,"hawk flight");}else if(p.Rocket!=null){var r=p.Rocket;Require(p.Kind==PlayableEntityKind.Shkval&&r.Flight!=null&&r.Elapsed>=0&&r.Elapsed<r.Flight.Duration&&r.Radius==Terms(p.TermsRevision).ShkvalProjectileRadius&&(!r.UsesBlastUpgrade||r.Launch!=null)&&r.BlastRadius==(r.UsesBlastUpgrade?PlayableUnitRules.ShkvalBlastRadius(Terms(p.TermsRevision),r.Launch.Upgraded):Terms(p.TermsRevision).ShkvalBlastRadius)&&r.MarkerStartRadius==Terms(p.TermsRevision).ShkvalMarkerStartRadius&&r.MarkerOpacity==Terms(p.TermsRevision).ShkvalMarkerOpacity&&r.BuildingHeight==Terms(p.TermsRevision).ShkvalBuildingCollisionHeight&&r.Predicted.Progress>=0&&r.Predicted.Progress<=1&&Ref(r.Predicted.BuildingId),"rocket flight");}else Require(p.Speed>0&&p.Radius>=0&&p.Remaining>0,"shell flight");}
            foreach(var d in centerDamage.Values)Require(d.Generation==navigation.Generation&&d.Tick>=0&&d.Tick<=Tick&&d.Damage>0&&d.AttackerId>0&&Ref(d.AttackerId)&&d.CenterId>0&&Ref(d.CenterId)&&(!buildings.TryGetValue(d.CenterId,out var b)||(b.Owner==d.Owner&&TerritoryRules.Center(b.Kind))),"center damage fact");
            foreach(var i in impacts)Require(i!=null&&HasOwner(i.Owner)&&i.Id>0&&i.Id<nextProjectile&&i.Tick>=0&&i.Tick<=Tick&&i.Radius>0&&i.VisibleMask>=0&&i.VisibleMask<=(1<<ownerCredits.Count)-1,"impact fact");
            foreach(var receipt in rallyReceipts)Require(receipt!=null&&receipt.Sequence>0&&receipt.AppliedTick>=0&&receipt.AppliedTick<=Tick&&receipt.Status!=PlayableCommandStatus.Accepted,"rally terminal receipt");
            var obstacles=new System.Collections.Generic.List<NavObstacle>(StaticObstacles());foreach(var b in buildings.Values)if(b.Phase!=ConstructionPhase.Pending){double r=BuildingRadius(b.Kind);obstacles.Add(new NavObstacle(b.Position.X-r,b.Position.Z-r,b.Position.X+r,b.Position.Z+r));}
            Require(Geometry.HalfExtent==profile.ArenaHalfExtent&&obstacles.Count==Geometry.Obstacles.Count&&obstacles.Select((o,i)=>o.GeometryEquals(Geometry.Obstacles[i])).All(x=>x),"saved building geometry");
        }
    }
}
