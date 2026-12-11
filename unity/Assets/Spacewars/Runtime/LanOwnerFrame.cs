using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    // This list is the wire boundary. Geometry, simulation snapshots, AI data,
    // debug failures and other owners' views have no field in this contract.
    internal sealed class LanMarkReceipt
    {
        byte[] sent;
        long version, acknowledged;
        internal void Prepare(LanOwnerFrame frame)
        {
            if (!ReferenceEquals(sent, frame.BattleMarks))
            {
                sent=frame.BattleMarks; version=frame.Sequence; acknowledged=0;
            }
            if (sent == null) return;
            frame.MarkVersion=version;
            if (version == acknowledged) frame.BattleMarks=null;
        }
        internal void Acknowledge(long received) { if (version == received) acknowledged=received; }
    }

    internal sealed class LanOwnerFrame
    {
        public long Generation, Sequence, Tick;
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)]
        public bool OfferBaseline;
        public LanFrameDelta Delta;
        [JsonIgnore] internal PlayableSnapshot Prepared;
        internal LanOwnerFrame CopyForWire() => (LanOwnerFrame)MemberwiseClone();
        public int Credits, HomeSiteId, Team, RelayTransferRecipients;
        public double ExactCredits, IncomePerSecond, SettledIncome;
        public string OwnerId;
        public PlayableOwner Owner;
        public bool Paused, OwnerEliminated, Failed;
        public RuntimeStatus Status;
        public PlayableMatchOutcome Outcome;
        public LanVisionFrame Vision;
        public PlayableEntitySnapshot[] Entities;
        public Dictionary<int, float[]> Motion;
        public JObject[] Buildings;
        public PlayableProjectileSnapshot[] Projectiles;
        public TerritorySiteSnapshot[] Sites;
        public TerritorySite[] PublicSites, DiscoveredSites;
        public KnownRelay[] MapRelayControl;
        public PlayableResearchAvailabilitySnapshot[] ResearchAvailability;
        public PlayableResearchOrderSnapshot[] Research;
        public PlayablePopulationSnapshot Population;
        public PlayableMatchEvent[] Events;
        public PlayableImpactSnapshot[] Impacts;
        public PlayableSoundEvent[] Sounds;
        public PlayableIncomeEvent[] IncomeEvents;
        public byte[] BattleMarks;
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)]
        public long MarkVersion;
        BattleMarkView decodedMarks;
        internal void ReuseBattleMarks(LanOwnerFrame previous)
        {
            BattleMarks=previous.BattleMarks; decodedMarks=previous.DecodeMarks();
        }
        internal void RestoreReplayMarks(BattleMarkView marks) { decodedMarks=marks; }
        internal BattleMarkView DecodeMarks() => decodedMarks ??= BattleMarkView.Unpack(BattleMarks);
        public PlayableGroundTrail[] GroundTrails;
        public PlayableBuildingDestruction[] BuildingDestructions;
        public PlayableWreckSnapshot[] Wrecks;
        public PlayableArtillerySupportSnapshot[] ArtillerySupport;
        public OrbitalMineSnapshot[] Mines;
        public OrbitalMineBlastSnapshot[] MineBlasts;
        public OrbitalScanSnapshot[] Scans;
        public OrbitalScanLine[] ScanLines;
        public OrbitalScanTriangle[] ScanTriangles;
        public OrbitalEscalationSnapshot Orbital;
        public PlayableTeamSignal[] Signals;
        public PlayableAlliedOrder[] AlliedOrders;
        public PlayableDominationSnapshot? Domination;
        public Dictionary<PlayableOwner, double> RelayRecipientIncome;

        internal static LanOwnerFrame Project(PlayableSnapshot view) => Project(view, includeHeadquarters: false);

        internal static LanOwnerFrame ProjectReplay(PlayableSnapshot view, bool includeBattleMarks=true, bool includeHistory=true) =>
            Project(view, includeHeadquarters: true, includeSharedRows: false, includeBattleMarks: includeBattleMarks, includeHistory: includeHistory);

        private static LanOwnerFrame Project(PlayableSnapshot view, bool includeHeadquarters, bool includeSharedRows = true, bool includeBattleMarks = true, bool includeHistory = true)
        {
            if (view.Vision == null) throw new ArgumentException("LAN needs a participant observation.", nameof(view));
            var serializer = LanJson.Serializer();
            return new LanOwnerFrame
            {
                Generation = view.Generation, Sequence = view.Sequence, Tick = view.Tick,
                Credits = view.Credits, ExactCredits = view.ExactCredits, IncomePerSecond = view.IncomePerSecond,
                SettledIncome = view.SettledIncome, HomeSiteId = view.HomeSiteId, Team = view.Team,
                OwnerId = view.OwnerId, Owner = view.Owner, OwnerEliminated = view.OwnerEliminated, Paused = view.Paused,
                Status = view.Status, Outcome = view.Outcome, Failed = !string.IsNullOrEmpty(view.Failure),
                Vision = includeSharedRows ? LanVisionFrame.Project(view.Vision) : null,
                Entities = includeSharedRows ? view.Entities.ToArray() : null,
                Buildings = view.Buildings.Select(b => EncodeBuilding(b, view.Owner, serializer)).ToArray(),
                Projectiles = view.Projectiles.ToArray(), Sites = view.Sites.ToArray(),
                // The authored positions are public, but which headquarters
                // slots are active can depend on the host's private seed.
                PublicSites = view.PublicSites.Where(site => includeHeadquarters || site.Kind != PlayableBuildingKind.Headquarters).ToArray(),
                DiscoveredSites = view.DiscoveredSites.ToArray(),
                MapRelayControl = view.MapRelayControl.ToArray(), ResearchAvailability = view.ResearchAvailability.ToArray(),
                Research = view.OwnerResearch.ToArray(), Population = view.Population,
                Events = view.MatchEvents.ToArray(), Impacts = view.Impacts.ToArray(), Sounds = includeHistory ? view.Sounds.ToArray() : null,
                IncomeEvents = view.IncomeEvents.ToArray(), GroundTrails = includeHistory ? view.GroundTrails.ToArray() : null, BattleMarks = includeBattleMarks ? view.BattleMarks.Pack() : null,
                BuildingDestructions = view.BuildingDestructions.ToArray(), Wrecks = view.Wrecks.ToArray(),
                ArtillerySupport = view.ArtillerySupport.ToArray(), Mines = view.Mines.ToArray(), MineBlasts = view.MineBlasts.ToArray(),
                Scans = view.OrbitalScans.ToArray(), ScanLines = view.ScanLines.ToArray(), ScanTriangles = view.ScanTriangles.ToArray(),
                Orbital = view.Orbital, Signals = view.TeamSignals.ToArray(), AlliedOrders = view.AlliedOrders.ToArray(), Domination = view.Domination,
                RelayTransferRecipients = view.RelayTransferRecipients,
                RelayRecipientIncome = view.RelayRecipientIncome.ToDictionary(pair => pair.Key, pair => pair.Value)
            };
        }

        // The ordinary view is already filtered. Keep the private building
        // extension bound to its exact owner at the serialization boundary too.
        private static JObject EncodeBuilding(PlayableBuildingSnapshot building, PlayableOwner owner, JsonSerializer serializer)
        {
            var row = JObject.FromObject(building, serializer);
            var privateState = building.Owner == owner ? row["PrivateState"] as JObject : null;
            row.Remove("PrivateState");
            row.Remove("ProductionProgress");
            row.Remove("QueueCount");
            row.Remove("Rally");
            row["includePrivateState"] = privateState != null;
            if (privateState != null)
                foreach (var field in privateState.Properties()) row[field.Name] = field.Value.DeepClone();
            return row;
        }

        internal PlayableSnapshot Materialize(PlayableProfile profile, OfflineParticipant[] roster, NavGeometry publicGeometry = null)
            => Materialize(profile, roster, publicGeometry, seed: 0);

        internal PlayableSnapshot MaterializeReplay(PlayableProfile profile, OfflineParticipant[] roster, int seed)
            => Materialize(profile, roster, null, seed);

        private PlayableSnapshot Materialize(PlayableProfile profile, OfflineParticipant[] roster, NavGeometry publicGeometry, int seed)
        {
            var serializer = LanJson.Serializer();
            return new PlayableSnapshot(profile.ProfileId, profile.Revision, Generation, seed, Sequence, Tick, Status,
                Paused, Outcome, Credits, publicGeometry, Entities, Buildings.Select(row => row.ToObject<PlayableBuildingSnapshot>(serializer)).ToArray(),
                Projectiles, new PlayableRuntimeMetrics(0, 0, 0, 0, Failed ? 1 : 0), Failed ? "Хост сообщил об ошибке матча." : null,
                Sites, IncomePerSecond, Vision.Materialize(), DiscoveredSites, Population, Impacts,
                ResearchAvailability, Research, artillerySupport: ArtillerySupport, owner: Owner, exactCredits: ExactCredits,
                ownerId: OwnerId, team: Team, participants: roster, activeProfile: profile, homeSiteId: HomeSiteId,
                ownerEliminated: OwnerEliminated, settledIncome: SettledIncome, sounds: Sounds, incomeEvents: IncomeEvents,
                groundTrails: GroundTrails, buildingDestructions: BuildingDestructions, wrecks: Wrecks, publicSites: PublicSites,
                mapRelayControl: MapRelayControl, relayTransferRecipients: RelayTransferRecipients,
                relayRecipientIncome: RelayRecipientIncome, domination: Domination)
                .WithBattleMarks(DecodeMarks()).WithMines(Mines, MineBlasts).WithOrbital(Orbital).WithOrbitalScans(Scans).WithScanLines(ScanLines, ScanTriangles)
                .WithMatchEvents(Events).WithTeamSignals(Signals).WithAlliedOrders(AlliedOrders);
        }
    }

    internal sealed class LanVisionFrame
    {
        public int Team;
        public long Revision, FogRevision;
        public double HalfWidth, HalfDepth, CellSize;
        public VisionSource[] Sources;
        public long[] Discovered;
        public byte[] Coverage;
        public KnownBuilding[] Buildings;
        public KnownRelay[] Relays;

        internal LanVisionFrame CopyForWire() => (LanVisionFrame)MemberwiseClone();

        internal static LanVisionFrame Project(TeamVisionSnapshot view) => new LanVisionFrame
        {
            Team = view.Team, Revision = view.Revision, FogRevision = view.FogRevision,
            HalfWidth = view.HalfWidth, HalfDepth = view.HalfDepth, CellSize = view.CellSize,
            Sources = view.Sources.ToArray(), Discovered = view.DiscoveredCells.ToArray(), Coverage = view.Coverage.ToArray(),
            Buildings = view.KnownBuildings.ToArray(), Relays = view.KnownRelays.ToArray()
        };

        internal TeamVisionSnapshot Materialize() => new TeamVisionSnapshot(Team, Revision, FogRevision,
            HalfWidth, HalfDepth, CellSize, Sources, Discovered, Coverage, Buildings, Relays);
    }

    internal static class LanJson
    {
        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            ContractResolver = new ViewContract(), MaxDepth = 40, TypeNameHandling = TypeNameHandling.None,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore, NullValueHandling = NullValueHandling.Ignore,
            Converters = { new ShkvalCellsConverter() },
        };

        internal static JsonSerializer Serializer() => JsonSerializer.Create(Settings);
        internal static string Write(object value) => JsonConvert.SerializeObject(value, Settings);
        internal static T Read<T>(string json) => JsonConvert.DeserializeObject<T>(json, Settings);

        private sealed class ShkvalCellsConverter : JsonConverter<ShkvalCellsSnapshot>
        {
            public override void WriteJson(JsonWriter writer, ShkvalCellsSnapshot cells, JsonSerializer serializer) =>
                serializer.Serialize(writer, Enumerable.Range(0, 4).Select(index => cells.Remaining(index)).ToArray());

            public override ShkvalCellsSnapshot ReadJson(JsonReader reader, Type objectType, ShkvalCellsSnapshot existing,
                bool hasExistingValue, JsonSerializer serializer)
            {
                var cells = serializer.Deserialize<double[]>(reader);
                if (cells == null || cells.Length != 4) throw new JsonSerializationException("Invalid visible Shkval reload state.");
                return new ShkvalCellsSnapshot(cells);
            }
        }

        private sealed class ViewContract : DefaultContractResolver
        {
            protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization mode)
            {
                var property = base.CreateProperty(member, mode);
                // Numeric value types such as NavPoint expose public readonly fields.
                if (member is FieldInfo field && field.IsPublic && field.IsInitOnly) property.Writable = true;
                return property;
            }

            protected override JsonObjectContract CreateObjectContract(Type type)
            {
                var contract = base.CreateObjectContract(type);
                if (type == typeof(TerritorySite))
                    UseConstructor(contract, type.GetConstructor(new[]{typeof(int), typeof(PlayableBuildingKind), typeof(NavPoint), typeof(TerritorySlot[])}));
                if (type == typeof(PlayableSpatialCompletion))
                    UseConstructor(contract, type.GetConstructor(new[]{typeof(PlayableOrderStamp), typeof(long), typeof(long), typeof(NavLocation), typeof(NavLocation), typeof(long), typeof(long)}),
                        ("original", "OriginalLocation"), ("assigned", "AssignedLocation"));
                if (type == typeof(OrbitalEscalationSnapshot))
                    UseConstructor(contract, type.GetConstructors()[0], ("pending", "PendingLevel"), ("common", "CommonRemaining"));
                // The wire carries both timer values, while the simulation constructor takes an untransmitted speed.
                if (type == typeof(OrbitalAbilitySnapshot))
                    contract.DefaultCreator = () => new OrbitalAbilitySnapshot(0, 0, 0, 1);
                if (type == typeof(PlayableBuildingLifecycleSnapshot))
                    UseConstructor(contract, type.GetConstructors()[0], ("waiting", "WaitingForCredits"),
                        ("saleBlocked", "SaleBlockedReason"), ("repairBlocked", "RepairBlockedReason"));
                if (type == typeof(PlayableRepairTowerSnapshot))
                    UseConstructor(contract, type.GetConstructors()[0], ("target", "TargetId"));
                if (type == typeof(OrbitalScanTriangle))
                    UseConstructor(contract, type.GetConstructors().OrderByDescending(item => item.GetParameters().Length).First());
                if (type == typeof(PlayableTeamSignal))
                    UseConstructor(contract, type.GetConstructors()[0], ("created", "CreatedTick"), ("expires", "ExpiresTick"));
                return contract;
            }

            private void UseConstructor(JsonObjectContract contract, ConstructorInfo constructor, params (string parameter, string member)[] aliases)
            {
                contract.OverrideCreator = values => constructor.Invoke(values);
                contract.CreatorParameters.Clear();
                foreach (var parameter in CreateConstructorParameters(constructor, contract.Properties))
                {
                    foreach (var alias in aliases)
                        if (parameter.PropertyName == alias.parameter) parameter.PropertyName = alias.member;
                    contract.CreatorParameters.Add(parameter);
                }
            }
        }
    }
}
