using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Spacewars.Runtime
{
    internal sealed class NetworkReplaySession
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, string> tokens = new Dictionary<string, string>();
        private readonly Dictionary<string, long> cutoffs = new Dictionary<string, long>();
        private readonly Dictionary<string, long> personalCutoffs = new Dictionary<string, long>();
        internal readonly LanReplayTransfer Lan;
        internal readonly InternetRoomService Internet;
        internal readonly string Room, Secret;
        internal Guid Id { get; }

        internal NetworkReplaySession(Guid id, IEnumerable<string> peers, LanReplayTransfer lan, InternetRoomPublisher internet, string room,
            InternetRoomService lanArchive)
        {
            Id = id;
            Lan = lan;
            Internet = internet?.ReplayService ?? lanArchive;
            Secret = internet?.ReplaySecret ?? (lanArchive == null ? null : NewToken());
            Room = room;
            foreach (var peer in peers) tokens.Add(peer, NewToken());
            tokens.Add("host", NewToken());
        }

        internal string For(string membership) => tokens.TryGetValue(membership, out var token) ? token : null;
        internal string[] Tokens => tokens.Values.ToArray();

        internal void Depart(string membership, long tick)
        {
            if (For(membership) is string token)
            {
                lock (gate) cutoffs[token] = Math.Max(0, tick);
                QueueInternetCutoff(token, Math.Max(0, tick));
            }
        }

        internal void Resume(string membership)
        {
            if (For(membership) is string token)
            {
                lock (gate) cutoffs.Remove(token);
                QueueInternetCutoff(token, null);
            }
        }

        internal long? PersonalCutoff(string token, long tick, bool left)
        {
            if (!tokens.ContainsValue(token)) throw new InvalidDataException("Unknown replay participant.");
            lock (gate)
            {
                if (left)
                    personalCutoffs[token] = personalCutoffs.TryGetValue(token, out var previous) ? Math.Min(tick, previous) : tick;
                return Cutoffs().TryGetValue(token, out var cutoff) ? cutoff : (long?)null;
            }
        }

        internal Dictionary<string, long> Cutoffs()
        {
            lock (gate)
            {
                var recorded = new Dictionary<string, long>(cutoffs);
                foreach (var departure in personalCutoffs)
                    recorded[departure.Key] = recorded.TryGetValue(departure.Key, out var hostTick)
                        ? Math.Min(hostTick, departure.Value) : departure.Value;
                return recorded;
            }
        }

        private Task internetCutoffs = Task.CompletedTask;

        private void QueueInternetCutoff(string member, long? tick)
        {
            if (Internet == null || Lan != null) return;
            lock (gate)
                internetCutoffs = internetCutoffs.ContinueWith(_ => UpdateCutoff(member, tick),
                    CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }

        private async Task UpdateCutoff(string member, long? tick)
        {
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                using var wire = await Internet.Open(new { op = "replay-cutoff", replay = Id.ToString("N"),
                    secret = Secret, member, tick }, limit.Token).ConfigureAwait(false);
                using var abort = limit.Token.Register(wire.Dispose);
                await wire.ReadControl(limit.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (InternetRoomService.NetworkError(error)) { }
        }

        private static string NewToken()
        {
            var bytes = new byte[32];
            using var rng = RandomNumberGenerator.Create();
            rng.GetBytes(bytes);
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }
    }

    internal sealed class ReplayTicketStore
    {
        private readonly string directory;
        private readonly object gate = new object();

        internal ReplayTicketStore(string directory) => this.directory = directory;

        private string TicketPath(Guid id) => Path.Combine(directory, id.ToString("N") + ".json");

        internal void Save(ReplayTicket ticket)
        {
            lock (gate)
            {
                string path = TicketPath(ticket.Id);
                var existing = File.Exists(path) ? ReadTicket(path) : null;
                if (existing != null)
                {
                    ticket.Pinned |= existing.Pinned;
                    ticket.Title ??= existing.Title;
                }
                ReplayFiles.Write(path, LanJson.Write(ticket));
            }
        }

        internal bool Rename(Guid id, string title)
        {
            title = MatchReplayLibrary.ValidTitle(title);
            if (title == null) return false;
            lock (gate)
            {
                string path = TicketPath(id);
                var ticket = File.Exists(path) ? ReadTicket(path) : null;
                if (ticket == null) return false;
                ticket.Title = title;
                ticket.Pinned = true;
                ReplayFiles.Write(path, LanJson.Write(ticket));
                return true;
            }
        }

        internal ReplayTicket[] Read()
        {
            lock (gate)
            {
                if (!Directory.Exists(directory)) return Array.Empty<ReplayTicket>();
                return Directory.EnumerateFiles(directory, "*.json").Select(ReadTicket)
                    .Where(ticket => ticket != null).ToArray();
            }
        }

        internal ReplayTicket[] RemoveAutomaticBefore(DateTimeOffset latest)
        {
            lock (gate)
            {
                var pending = Read();
                var replaced = pending.Where(ticket => !ticket.Pinned &&
                    ticket.Metadata?.StartedAt < latest).ToArray();
                foreach (var ticket in replaced) File.Delete(TicketPath(ticket.Id));
                return pending.Except(replaced).ToArray();
            }
        }

        private static ReplayTicket ReadTicket(string path)
        {
            try
            {
                var ticket = LanJson.Read<ReplayTicket>(File.ReadAllText(path));
                return ticket != null && ticket.Id != Guid.Empty && InternetRoomService.IsPin(ticket.Token) &&
                    ticket.LastTick >= 0 ? ticket : null;
            }
            catch (Exception error) when (InternetRoomService.NetworkError(error) || error is UnauthorizedAccessException)
            {
                return null;
            }
        }

        internal bool Consume(Guid id, long lastTick, Action<ReplayTicket> persist)
        {
            lock (gate)
            {
                string path = TicketPath(id);
                if (!File.Exists(path)) return false;
                var ticket = ReadTicket(path);
                if (ticket == null || ticket.LastTick != lastTick) return false;
                persist(ticket);
                File.Delete(path);
                return true;
            }
        }

        internal bool Remove(Guid id)
        {
            lock (gate)
            {
                string path = TicketPath(id);
                bool present = File.Exists(path);
                File.Delete(path);
                return present;
            }
        }
    }
}
