using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private LanReplayTransfer lanReplays;
        private ReplayTicketStore replayTickets;
        private ReplayTicket guestReplayTicket;
        private long guestReplayPersistedTick;
        private double nextReplayDownload;
        private Task<bool> replayDownloads;
        private readonly CancellationTokenSource replayDownloadLifetime = new CancellationTokenSource();
        private bool resumedReplayUploads;
        private string ReplayNetworkDirectory
        {
            get
            {
#if UNITY_EDITOR
                if (Application.isBatchMode)
                    return Path.Combine(replayLibrary?.StorageDirectory ?? Application.temporaryCachePath, "NetworkReplayFixtures");
#endif
                return Application.persistentDataPath;
            }
        }

        private string ReplayOutboxDirectory => Path.Combine(ReplayNetworkDirectory, "ReplayOutbox");
        private static void LogReplayTransferError(Exception error) => Debug.LogWarning("Интернет-архив повторов: " + error.Message);

        private string LanReplayRoot => Path.Combine(ReplayNetworkDirectory, "LanReplayHost");
        private ReplayTicketStore LocalReplayTickets => replayTickets ??=
            new ReplayTicketStore(Path.Combine(ReplayNetworkDirectory, "ReplayTickets"));

        private void RestoreLanReplayTransfer()
        {
            if (!resumedReplayUploads)
            {
                resumedReplayUploads = true;
                ReplayUploadOutbox.Resume(ReplayOutboxDirectory, ReadInternetRoomService(), LogReplayTransferError);
            }
            if (lanReplays == null && File.Exists(Path.Combine(LanReplayRoot, "host.pfx")))
                EnsureLanReplayTransfer();
        }

        private LanReplayTransfer EnsureLanReplayTransfer()
        {
            if (lanReplays != null) return lanReplays;
            try { return lanReplays = new LanReplayTransfer(LanReplayRoot); }
            catch (Exception error) when (InternetRoomService.NetworkError(error) || error is UnauthorizedAccessException)
            {
                Debug.LogWarning("LAN-повторы недоступны: " + error.Message);
                return null;
            }
        }

        private void ObserveGuestReplay(bool leaving = false)
        {
            var guest = lanGuest;
            var start = guest?.Start;
            if (start == null || start.ReplayId == Guid.Empty || !InternetRoomService.IsPin(start.ReplayToken)) return;
            if (!guest.InternetMode && (!InternetRoomService.IsPin(start.ReplayPin) || start.ReplayPort < 1 || start.ReplayPort > 65535))
                return;
            if (guestReplayTicket?.Id != start.ReplayId)
            {
                // A restart while still admitted can reuse the retained ticket.
                guestReplayTicket = LocalReplayTickets.Read().FirstOrDefault(ticket => ticket.Id == start.ReplayId) ??
                    new ReplayTicket
                    {
                        Id = start.ReplayId, Token = start.ReplayToken, Internet = guest.InternetMode,
                        Port = start.ReplayPort, Pin = start.ReplayPin, Address = guest.ReplayAddress,
                        Metadata = new MatchReplayLibrary.Recording
                        {
                            Id = start.ReplayId, StartedAt = DateTimeOffset.UtcNow, MapId = start.MapId,
                            MapName = LanMaps.FirstOrDefault(map => map.Key == start.MapKey)?.Name ?? start.MapId,
                            Players = start.Roster.Select(player => new MatchReplayLibrary.Participant
                            {
                                Name = player.Name, Team = player.Team, Color = player.Color,
                                Handicap = player.HealthBonusPercent
                            }).ToArray()
                        }
                    };
                guestReplayTicket.Left = false;
                guestReplayPersistedTick = -30;
            }
            long tick = guest.Result?.Tick ?? guest.Frame?.Tick ?? guestReplayTicket.LastTick;
            guestReplayTicket.LastTick = Math.Max(guestReplayTicket.LastTick, tick);
            if (leaving && guest.Result == null)
            {
                guestReplayTicket.Left = true;
                nextReplayDownload = 0;
            }
            if (leaving || guestReplayTicket.LastTick - guestReplayPersistedTick >= 30 ||
                guest.Result != null && guestReplayPersistedTick < guestReplayTicket.LastTick)
            {
                guestReplayTicket.Metadata.LastTick = guestReplayTicket.LastTick;
                LocalReplayTickets.Save(guestReplayTicket);
                guestReplayPersistedTick = guestReplayTicket.LastTick;
            }
        }

        private void AddRemoteReplaySaveButton(PostMatchResultsView results)
        {
            var ticket = guestReplayTicket;
            results.AddReplaySaveAction(() =>
            {
                ticket.Pinned = true;
                if (!LocalReplays.Save(ticket.Id)) LocalReplayTickets.Save(ticket);
                nextReplayDownload = 0;
            });
        }

        private ReplayTicket[] RetainLatestAutomaticReplay()
        {
            var pending = LocalReplayTickets.Read();
            if (pending.Length == 0) return pending;
            var (entries, last) = LocalReplays.Read();
            DateTimeOffset installed = entries.FirstOrDefault(entry => entry.Match.Id == last)?.Match.StartedAt
                ?? DateTimeOffset.MinValue;
            DateTimeOffset awaiting = pending.Where(ticket => entries.All(entry => entry.Match.Id != ticket.Id))
                .Select(ticket => ticket.Metadata?.StartedAt ?? DateTimeOffset.MinValue)
                .DefaultIfEmpty(DateTimeOffset.MinValue).Max();
            if (awaiting > installed) LocalReplays.RemoveAutomaticBefore(awaiting);
            return LocalReplayTickets.RemoveAutomaticBefore(awaiting > installed ? awaiting : installed);
        }

        private void PumpReplayDownloads()
        {
            if (localCoordinator != null || replayPlayback != null || !inLobby) return;
            if (replayDownloads != null)
            {
                if (!replayDownloads.IsCompleted) return;
                bool changed = replayDownloads.Status == TaskStatus.RanToCompletion && replayDownloads.Result;
                if (replayDownloads.IsFaulted)
                    Debug.LogWarning("Загрузка повторов: " + replayDownloads.Exception.GetBaseException().Message);
                replayDownloads = null;
                if (changed && replayScreen != null && !replayEditOpen) ShowReplayLibrary();
            }

            double now = Time.realtimeSinceStartupAsDouble;
            if (now < nextReplayDownload) return;
            nextReplayDownload = now + 8;
            var tickets = LocalReplayTickets;
            ReplayTicket[] pending;
            try { pending = RetainLatestAutomaticReplay(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException)
            {
                Debug.LogWarning("Библиотека повторов: " + error.Message);
                return;
            }
            if (pending.Any(ticket => ticket.Left)) nextReplayDownload = now + 1;
            if (pending.Length == 0) return;
            var library = LocalReplays;
            string temporary = Application.temporaryCachePath;
            var internet = ReadInternetRoomService();
            var cancellation = replayDownloadLifetime.Token;
            replayDownloads = Task.Run(() => DownloadReplays(pending, tickets, library, internet, temporary, cancellation));
        }

        private static bool ReplayTicketExpired(ReplayTicket ticket) => ticket.Internet && ticket.Metadata != null &&
            ticket.Metadata.StartedAt <= DateTimeOffset.UtcNow.AddDays(-90);

        private static async Task<bool> DownloadReplays(ReplayTicket[] pending, ReplayTicketStore tickets,
            MatchReplayLibrary library, InternetRoomService internet, string temporary, CancellationToken cancellation)
        {
            bool changed = false;
            foreach (var ticket in pending.OrderByDescending(row => row.Metadata?.StartedAt))
            {
                if (cancellation.IsCancellationRequested) break;
                try
                {
                    if (ReplayTicketExpired(ticket) || ticket.Internet && internet == null) continue;
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                    limit.CancelAfter(TimeSpan.FromMinutes(5));
                    using var copy = ReplayFiles.Spool(temporary);
                    var metadata = ticket.Internet
                        ? await InternetReplayTransfer.Download(internet, ticket, copy, limit.Token).ConfigureAwait(false)
                        : await LanReplayTransfer.Download(ticket, copy, limit.Token).ConfigureAwait(false);
                    if (metadata == null) continue;
                    copy.Position = 0;
                    changed |= tickets.Consume(ticket.Id, ticket.LastTick, current =>
                    {
                        library.Import(metadata, copy, keep: current.Pinned);
                        if (current.Title != null) library.Rename(current.Id, current.Title);
                    });
                }
                catch (Exception error) when (InternetRoomService.NetworkError(error) ||
                    error is UnauthorizedAccessException or ArgumentException) { }
            }
            return changed;
        }
    }
}
