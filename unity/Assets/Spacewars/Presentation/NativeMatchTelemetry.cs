using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Presentation
{
    internal sealed class NativeMatchTelemetry
    {
        const int TimelineLimit = 64_000;
        static readonly Regex RelayId = new(@"^Вышка связи №(\d+)$", RegexOptions.CultureInvariant);
        // These codes are part of wire schema v1, independent of enum ordinals.
        static readonly MatchFactKind[] EventKinds = {
            MatchFactKind.BuildingCompleted, MatchFactKind.UnitCompleted, MatchFactKind.ResearchCompleted,
            MatchFactKind.RefineryUpgradeCompleted, MatchFactKind.RelayCaptured, MatchFactKind.RelayNeutralized,
            MatchFactKind.RelayTransferredIn, MatchFactKind.RelayTransferredOut, MatchFactKind.BuildingOrdered,
            MatchFactKind.UnitOrdered, MatchFactKind.ResearchOrdered, MatchFactKind.RefineryUpgradeOrdered,
            MatchFactKind.UnitDestroyed, MatchFactKind.BuildingDestroyed, MatchFactKind.BuildingLost,
            MatchFactKind.BuildingSold, MatchFactKind.PlayerLeft, MatchFactKind.PlayerDefeated, MatchFactKind.UnitLost
        };

        readonly string id = Guid.NewGuid().ToString("N");
        readonly long started = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        readonly JObject summary;
        readonly int epoch = NativeTelemetry.MatchEpoch;

        internal NativeMatchTelemetry(OfflineMatchConfiguration config, NativeLobbyConfiguration lobby, string profile)
        {
            var players = new JArray();
            for (int i = 0; i < config.Roster.Count; i++)
            {
                var player = config.Roster[i];
                bool human = player.Control == OfflineControl.Human;
                var difficulty = lobby.Participants == null ? lobby.Difficulty : lobby.Participants[i].Difficulty;
                players.Add(new JObject
                {
                    ["slot"] = i, ["team"] = player.Team, ["human"] = human,
                    ["difficulty"] = human ? JValue.CreateNull() : new JValue((int)difficulty),
                    ["handicap"] = player.HealthBonusPercent, ["units"] = new JObject()
                });
            }
            summary = new JObject
            {
                ["map"] = config.MapIdentity, ["profile"] = profile, ["revision"] = config.Profile.Revision,
                ["mode"] = config.Domination ? "Domination" : "Destruction", ["seconds"] = 0,
                ["winner"] = null, ["reason"] = "Interrupted", ["players"] = players, ["timeline"] = null
            };
        }

        internal void Start()
        {
            NativeTelemetry.Put(Record((JObject)summary.DeepClone()), epoch, true);
        }

        internal void Discard() => NativeTelemetry.DiscardMatch(id, epoch);

        internal void Finish(MatchResult result, IReadOnlyList<MatchFact> facts, double seconds, Exception failure)
        {
            Finish(result?.WinnerTeam, result?.VictoryReason, facts, seconds, failure != null);
        }

        private void Finish(int? winner, MatchVictoryReason? reason, IReadOnlyList<MatchFact> facts, double seconds, bool interrupted)
        {
            if (epoch < 0 || NativeTelemetry.MatchEpoch != epoch) return;
            var players = (JArray)summary["players"];
            var data = (JObject)summary.DeepClone();
            var counts = Enumerable.Range(0, players.Count).Select(_ => new Dictionary<int, int>()).ToArray();
            foreach (var fact in facts)
            {
                int slot = (int)fact.Owner;
                if (fact.Kind != MatchFactKind.UnitCompleted || slot < 0 || slot >= counts.Length)
                    continue;
                counts[slot].TryGetValue(fact.EntityKind, out int count);
                counts[slot][fact.EntityKind] = count + 1;
            }
            for (int i = 0; i < counts.Length; i++)
                data["players"][i]["units"] = JObject.FromObject(counts[i]);

            data["seconds"] = (int)Math.Floor(seconds);
            data["winner"] = winner.HasValue ? new JValue(winner.Value) : JValue.CreateNull();
            data["reason"] = winner.HasValue && reason.HasValue
                ? reason.Value.ToString() : interrupted ? "Interrupted" : "Left";
            data["timeline"] = EncodeTimeline(facts, players.Count);
            NativeTelemetry.Put(Record(data), epoch);
        }

        JObject Record(JObject data) => NativeTelemetry.Record(id, started, "match", data);

        internal static string EncodeTimeline(IReadOnlyList<MatchFact> facts, int slots)
        {
            using var buffer = new MemoryStream();
            using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, true))
            using (var text = new StreamWriter(gzip))
            using (var json = new JsonTextWriter(text))
            {
                json.WriteStartObject();
                json.WritePropertyName("v");
                json.WriteValue(1);
                json.WritePropertyName("events");
                json.WriteStartArray();
                int events = 0;
                foreach (var fact in facts)
                {
                    int slot = (int)fact.Owner;
                    int kind = Array.IndexOf(EventKinds, fact.Kind);
                    if (kind < 0 || slot < 0 || slot >= slots) continue;
                    int entity = fact.EntityKind;
                    if (kind >= 4 && kind <= 7)
                    {
                        var match = RelayId.Match(fact.Name);
                        if (match.Success && int.TryParse(match.Groups[1].Value, out int relay))
                            entity = relay;
                    }
                    json.WriteStartArray();
                    json.WriteValue((int)Math.Floor(fact.Seconds));
                    json.WriteValue(slot);
                    json.WriteValue(kind);
                    json.WriteValue(entity);
                    json.WriteEndArray();
                    if (++events % 256 == 0)
                    {
                        json.Flush();
                        if (buffer.Length > TimelineLimit)
                            return null;
                    }
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            return buffer.Length <= TimelineLimit ? Convert.ToBase64String(buffer.ToArray()) : null;
        }
    }
}
