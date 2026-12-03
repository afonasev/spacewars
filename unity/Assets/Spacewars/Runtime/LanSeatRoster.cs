using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    internal sealed class LanSeatRoster
    {
        internal const int DeviceLimit = 4;
        private readonly NativeLobbyConfiguration setup;
        private readonly Dictionary<NativeLobbyParticipant, Seat> seats = new Dictionary<NativeLobbyParticipant, Seat>();
        internal const int SpectatorLimit = 8;
        private readonly List<Seat> spectators = new List<Seat>();
        internal bool AllowSpectators { get; }
        internal bool HasSpectatorSpace => AllowSpectators && spectators.Count < SpectatorLimit;
        internal IEnumerable<Seat> Members => Ordered.Concat(spectators);
        internal Seat Spectator(string device) => spectators.FirstOrDefault(row => row.Device == device);
        private int nextId;
        internal int Revision { get; private set; }

        internal sealed class Seat
        {
            internal int Id;
            internal string Device;
            internal int LocalControl;
            internal NativeLobbyParticipant Player;
        }

        internal LanSeatRoster(NativeLobbyConfiguration draft, string host, bool allowSpectators = true)
        {
            setup = draft;
            AllowSpectators = allowSpectators;
            foreach (var participant in draft.Participants)
                Bind(participant, participant.Human ? host : null, participant.DeviceId);
        }

        private void Bind(NativeLobbyParticipant participant, string device, int localControl)
        {
            seats.Add(participant, new Seat { Id = ++nextId, Device = device, LocalControl = localControl, Player = participant });
            Revision++;
        }

        internal Seat[] Ordered => setup.Participants.Select(player => seats[player]).ToArray();
        internal Seat Find(int id) => Members.FirstOrDefault(seat => seat.Id == id);

        internal string Join(string device, string name, int capacity)
        {
            if (setup.Participants.Count < capacity) return Add(device, 0, name, capacity);
            if (!HasSpectatorSpace || !ValidName(name)) return "Все места заняты.";
            spectators.Add(new Seat { Id = ++nextId, Device = device, LocalControl = 0,
                Player = new NativeLobbyParticipant { Human = true, Name = name.Trim(), Team = 0, Color = -1 } });
            Revision++;
            return null;
        }

        internal string ChangeRole(int id, string device, bool host, int team, int capacity)
        {
            var seat = Find(id);
            if (seat == null || !seat.Player.Human || !host && seat.Device != device) return "Место недоступно.";
            if (team == 0)
            {
                if (!HasSpectatorSpace || spectators.Contains(seat) || Ordered.Count(row => row.Device == seat.Device) != 1)
                    return "Переход в зрители недоступен.";
                setup.Participants.Remove(seat.Player);
                seats.Remove(seat.Player);
                seat.Player.Team = 0;
                seat.Player.Color = -1;
                seat.Player.HealthBonusPercent = 0;
                spectators.Add(seat);
            }
            else
            {
                if (team < 1 || team > 8 || !spectators.Contains(seat) || setup.Participants.Count >= capacity)
                    return "Игровое место недоступно.";
                spectators.Remove(seat);
                seat.Player.Color = Enumerable.Range(0, NativeLobbyConfiguration.ColorHex.Length)
                    .First(color => setup.Participants.All(player => player.Color != color));
                seat.Player.Team = team;
                seats.Add(seat.Player, seat);
                setup.Participants.Add(seat.Player);
            }
            Revision++;
            return null;
        }

        internal string Add(string device, int localControl, string name, int capacity)
        {
            if (device != null && Spectator(device) != null) return "На устройстве уже есть зритель.";
            if (setup.Participants.Count >= capacity) return "Все места заняты.";
            var same = seats.Values.Where(seat => seat.Device == device).ToArray();
            if (device != null && (localControl < 0 || localControl >= DeviceLimit || same.Length >= DeviceLimit ||
                same.Any(seat => seat.LocalControl == localControl))) return "Устройство управления уже занято.";
            if (device != null && !ValidName(name)) return "Укажите имя до 24 символов.";
            int teamLimit = setup.DeafMirror || setup.Foundry || setup.WhiteMeridian || setup.ThermalRift || setup.Nereida ? 2 : 8;
            var team = Enumerable.Range(1, teamLimit)
                .OrderBy(candidate => setup.Participants.Count(player => player.Team == candidate))
                .First();
            var color = Enumerable.Range(0, NativeLobbyConfiguration.ColorHex.Length).First(candidate =>
                setup.Participants.All(player => player.Color != candidate));
            var participant = new NativeLobbyParticipant { Name = device == null ? "ИИ" : name.Trim(),
                Human = device != null, Team = team, Color = color, DeviceId = -1 };
            setup.Participants.Add(participant);
            Bind(participant, device, localControl);
            return null;
        }

        internal string Edit(int id, string device, bool host, string name, int team, int color,
            int? healthBonus = null, AiDifficulty? difficulty = null)
        {
            var seat = Find(id);
            if (seat == null || !host && seat.Device != device) return "Место недоступно.";
            var player = seat.Player;
            if (name != null && (seat.Device != device || !ValidName(name))) return "Можно менять только своё имя.";
            if (spectators.Contains(seat))
            {
                if (name == null || team != 0 || color != -1) return "Место недоступно.";
                player.Name = name.Trim();
                Revision++;
                return null;
            }
            if (team < 1 || team > 8 || color < 0 || color >= NativeLobbyConfiguration.ColorHex.Length)
                return "Выберите команду и цвет.";
            if (setup.Participants.Any(other => other != player && other.Color == color)) return "Цвет уже занят.";
            if (healthBonus.HasValue && (!host || Array.IndexOf(NativeLobbyConfiguration.HealthBonusOptions, healthBonus.Value) < 0))
                return "Бонус здоровья меняет хост.";
            if (difficulty.HasValue && (!host || seat.Player.Human || !Enum.IsDefined(typeof(AiDifficulty), difficulty.Value)))
                return "Сложность бота меняет хост.";

            if (name != null) player.Name = name.Trim();
            if (healthBonus.HasValue) player.HealthBonusPercent = healthBonus.Value;
            if (difficulty.HasValue) player.Difficulty = difficulty.Value;
            player.Team = team;
            player.Color = color;
            Revision++;
            return null;
        }

        internal bool Remove(int id, string device, bool host)
        {
            var seat = Find(id);
            if (seat == null || !host && seat.Device != device) return false;
            spectators.Remove(seat);
            setup.Participants.Remove(seat.Player);
            seats.Remove(seat.Player);
            Revision++;
            return true;
        }

        internal bool TrimBots(int capacity)
        {
            if (setup.Participants.Count(seat => seat.Human) > capacity) return false;
            foreach (var seat in Ordered.Reverse().Where(seat => !seat.Player.Human)
                .Take(Math.Max(0, setup.Participants.Count - capacity)))
                Remove(seat.Id, null, host: true);
            return true;
        }

        private static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 24 && !name.Any(char.IsControl);
    }
}
