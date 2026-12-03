using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed class LanMatchResult
    {
        public long Generation, Tick;
        public int SurrenderSeat;
        public double Duration;
        public int? WinnerTeam;
        public bool Manual, Domination;
        public MatchVictoryReason? VictoryReason;
        public LanResultFact[] Facts;

        internal static LanMatchResult Project(long generation, MatchResult result) => new LanMatchResult
        {
            Generation = generation, Tick = result.Tick, Duration = result.Duration, WinnerTeam = result.WinnerTeam,
            Manual = result.Manual, Domination = result.Domination, VictoryReason = result.VictoryReason,
            Facts = result.Facts.Where(fact => fact.Kind != MatchFactKind.AiDecision).Select(LanResultFact.Project).ToArray()
        };

        internal LanMatchResult Through(long tick) => new LanMatchResult
        {
            Generation = Generation, Tick = tick, Duration = PlayableRuntime.MatchSecondsAt(tick),
            Domination = Domination, Facts = Facts.Where(fact => fact.Tick <= tick).ToArray()
        };

        internal MatchResult Materialize(PlayableProfile profile, NativeLobbyConfiguration roster)
        {
            var facts = Facts.Select(fact => fact.Materialize()).ToArray();
            var players = roster.Participants.Select((player, slot) => new MatchResultPlayer(slot, (PlayableOwner)slot,
                player.Team, LanRoomHost.OwnerId(slot), roster.ParticipantName(slot), !player.Human, null, facts,
                profile.CopyData().matchScoreEarnedCreditsDivisor)).ToArray();
            return new MatchResult(Tick, Duration, 0, profile.ProfileId, WinnerTeam, Manual, players,
                facts, profile.DisplayName, profile, VictoryReason, Domination);
        }
    }

    internal sealed class LanResultFact
    {
        public long Tick, Sequence;
        public double Seconds, Value;
        public PlayableOwner Owner;
        public MatchFactKind Kind;
        public int EntityKind;
        public string Name;

        internal static LanResultFact Project(MatchFact fact) => new LanResultFact
        {
            Tick = fact.Tick, Sequence = fact.Sequence, Seconds = fact.Seconds, Value = fact.Value, Owner = fact.Owner,
            Kind = fact.Kind, EntityKind = fact.EntityKind, Name = fact.Name
        };

        internal MatchFact Materialize() => new MatchFact(Tick, Sequence, Seconds, Owner, Kind, Value, EntityKind, Name);
    }
}
