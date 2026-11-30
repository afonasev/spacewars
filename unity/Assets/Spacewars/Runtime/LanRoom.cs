using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using Newtonsoft.Json;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal enum LanMessage : byte { Join=1, Room, Reject, Start, Ready, Frame, Command, Receipt, Closed, EditSeat, FrameBundle, Result, Lobby, Surrender, Return, RoutePart, RoutePartReceipt, Pause, PauseState, Heartbeat, Resume, Resumed, Chat, AiChat, DirectDirectory, RouteOffer, HostPing, HostPong, SurrenderResult }

    internal sealed class LanAnnouncement
    {
        public string RoomId, Name, Map, Version;
        public int Port, Free;
        public bool InProgress;
    }

    internal sealed class LanRoomState
    {
        public string Name, Map, MapKey, Error, ResumeSecret;
        public int Seat, Capacity, Revision, InternetDevice;
        public bool Domination;
        public string[] Players;
        public LanLobbySeat[] Roster;
    }

    internal sealed class LanLobbySeat
    {
        public int Id, LocalControl = -1;
        public LanStartSeat Player;
    }

    internal enum LanSeatOperation { Add, Edit, Remove }

    internal sealed class LanSeatRequest
    {
        public LanSeatOperation Operation;
        public int Id, LocalControl, Team, Color;
        public string Name;
        public int? HealthBonus;
        public Spacewars.Simulation.Ai.AiDifficulty? Difficulty;
    }

    internal sealed class LanFrameBundle
    {
        public LanOwnerFrame[] Views;
    }

    internal sealed class LanMatchStart
    {
        public long Generation;
        public int Seat, HostSeat;
        public int[] Seats, Controls;
        public string ProfileId, MapId, MapKey;
        public int ProfileRevision;
        public LanStartSeat[] Roster;
        public bool Domination;
    }

    internal sealed class LanStartSeat
    {
        public string Name;
        public int Team, Color, HealthBonusPercent;
        public bool Human;
        public Spacewars.Simulation.Ai.AiDifficulty Difficulty;

        internal static LanStartSeat From(NativeLobbyParticipant seat) => new LanStartSeat
        {
            Name = seat.Name, Team = seat.Team, Color = seat.Color, HealthBonusPercent = seat.HealthBonusPercent, Human = seat.Human, Difficulty = seat.Difficulty
        };

        internal NativeLobbyParticipant ToParticipant() => new NativeLobbyParticipant
        {
            Name = Name, Team = Team, Color = Color, HealthBonusPercent = HealthBonusPercent, Human = Human, Difficulty = Difficulty
        };
    }

    internal sealed class LanHello
    {
        public string RoomId, Version, Name, ResumeSecret;
        public long Generation;
        public int DirectPort;
    }

    internal sealed class LanRejection
    {
        public string Reason, HostVersion, GuestVersion;
    }

    internal sealed class LanMatchAction
    {
        public long Generation, Sequence;
        public int Seat;
        public bool Value;
    }

    internal sealed class LanHostPing
    {
        public long Generation, Sequence;
    }

    internal sealed class LanChatLine
    {
        internal const int SystemSeat = -1;
        public long Generation, Id, Sequence;
        public int Seat, Channel;
        public string Name, Text;
    }

    internal sealed class LanPauseState
    {
        public long Generation;
        public string Author;
        public int? AuthorColor;
        public double Elapsed;
        public LanWaitingDevice[] Waiting;
    }

    internal sealed class LanWaitingDevice
    {
        public string Id;
        public string[] Names;
        public int? FirstColor;
        public double Elapsed;
    }

    internal static class LanPacket
    {
        internal static string Text(byte[] data) => Encoding.UTF8.GetString(data);
        internal static byte[] Discovery(LanAnnouncement room) => Encoding.UTF8.GetBytes(LanJson.Write(room));
        private const byte Compressed = 0x80;
        private const int MaxDecompressedBytes = 12 * 1024 * 1024;
        internal static LanMessage Kind(byte[] packet) => (LanMessage)(packet[0] & ~Compressed);

        internal static byte[] Encode(LanMessage kind, object body = null, bool compressFrame = false)
        {
            if (body == null) return new[]{(byte)kind};
            var json = Encoding.UTF8.GetBytes(LanJson.Write(body));
            if (kind is LanMessage.Result or LanMessage.FrameBundle || compressFrame && kind == LanMessage.Frame)
            {
                using var output = new MemoryStream();
                output.WriteByte((byte)((byte)kind | Compressed));
                using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, true))
                    deflate.Write(json, 0, json.Length);
                return output.ToArray();
            }
            var bytes = new byte[json.Length + 1];
            bytes[0] = (byte)kind;
            Buffer.BlockCopy(json, 0, bytes, 1, json.Length);
            return bytes;
        }

        internal static T Decode<T>(byte[] data) where T : class
        {
            string json;
            if ((data[0] & Compressed) == 0) json = Encoding.UTF8.GetString(data, 1, data.Length - 1);
            else
            {
                using var input = new MemoryStream(data, 1, data.Length - 1);
                using var deflate = new DeflateStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                var buffer = new byte[8192];
                int count;
                while ((count = deflate.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + count > MaxDecompressedBytes) throw new FormatException("LAN packet exceeds decoded size.");
                    output.Write(buffer, 0, count);
                }
                json = Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
            }
            return LanJson.Read<T>(json) ?? throw new JsonSerializationException("Missing LAN packet body.");
        }
    }

    internal sealed class LanRoomHost : IDisposable
    {
        private const int MaxPending = 8;
        private const double HandshakeSeconds = 10;
        internal const double HeartbeatSeconds = 1, LostAfterSeconds = 5, ExclusionAfterSeconds = 30;
        private readonly LanRoomDiscovery discovery;
        private readonly LanRoomListener listener;
        private readonly InternetRoomPublisher internet;
        private readonly List<Peer> peers = new List<Peer>();
        private readonly NativeLobbyConfiguration setup;
        private readonly LanSeatRoster roster;
        private const string HostDevice = "host";
        private string mapKey;
        private double halfExtent;
        private readonly LanAnnouncement announcement;
        private byte[] listing;
        private PlayableRuntime runtime;
        private PlayableProfile internetMatchProfile;
        private int internetEliminated;
        private long lastFrameSequence = -1;
        private double nextFrame, nextHeartbeat, manualSince;
        private int? manualSeat;
        private long chatId;
        private double? nextCountdownStep;
        private int countdownNumber;
        private int nextDevice;
        private readonly Dictionary<(int, int), byte[]> directKeys = new Dictionary<(int, int), byte[]>();
        private readonly Queue<LanChatLine> localChat = new Queue<LanChatLine>();
        private bool effectivePause = true;
        private bool hostPrepared, admitted, resultSent;
        private LanHostRouteInbox routeInbox;
        private LanAirRouteInbox airRouteInbox;
        internal int InstalledGuestAirSections => airRouteInbox?.Installed ?? 0;
        internal int GuestAirRouteFallbacks => airRouteInbox?.Fallbacks ?? 0;
        internal int RegisteredGuestRoutes => routeInbox?.RegisteredCount ?? 0;
        internal int GuestRouteFallbacks => routeInbox?.FallbackCount ?? 0;
        internal bool ReturnRequested { get; private set; }
#if DEVELOPMENT_BUILD || UNITY_EDITOR
        internal Action<LanMessage, byte[]> PacketSentForEvidence;
        internal Action<LanRoutePart> RoutePartAcceptedForEvidence;
        internal bool HostRouteSearchForEvidence;
#endif

        private sealed class Peer
        {
            internal ILanRoomConnection Link;
            internal double Expires, LastSeen;
            internal double? LostAt;
            internal long PauseSequence, ChatSequence, NextAiChat;
            internal string Membership, InternetToken;
            internal int[] Seats;
            internal int Device, DirectPort;
            internal IPAddress Address;
            internal readonly Dictionary<int, LanCommandAdmission> Commands = new Dictionary<int, LanCommandAdmission>();
            internal readonly Dictionary<long, LanRouteOffer> RouteOffers = new Dictionary<long, LanRouteOffer>();
            internal bool Ready, Rejecting, Excluded;
            internal readonly HashSet<int> DeliveredSurrenders = new();
            internal long NextResult;
        }

        internal LanRoomHost(string version, string name, string map, int capacity, NativeLobbyConfiguration setup, string mapKey = "moss",
            InternetRoomService service = null)
        {
            this.setup = setup;
            this.setup.NetworkRoom = true;
            this.mapKey = mapKey;
            roster = new LanSeatRoster(setup, HostDevice);
            if (service == null)
            {
                listener = new LanRoomListener();
                try { discovery = new LanRoomDiscovery(true); }
                catch { listener.Dispose(); throw; }
            }
            else internet = new InternetRoomPublisher(service);
            announcement = new LanAnnouncement
            {
                RoomId = Guid.NewGuid().ToString("N"), Version = version, Name = name,
                Map = map, Port = internet?.Port ?? listener.Port, Free = capacity - setup.Participants.Count
            };
            Capacity = capacity;
            Refresh();
        }

        internal bool InternetMode => internet != null;
        internal PlayableTeamSignal[] InternetSignals(long generation, int team, long tick) =>
            internet?.Messages.Signals(generation, team, tick) ?? Array.Empty<PlayableTeamSignal>();
        internal bool SendInternetSignal(PlayableCommand command, int seat, int team) =>
            internet?.Send(internet.Messages.Mark(command, seat, team)) == true;
        internal bool Published => internet?.Published ?? true;
        internal string TransportPaths => string.Join(",", peers.Where(peer => peer.Membership != null)
            .Select(peer => (peer.Link as InternetRoomConnection)?.Path ?? "lan"));
        internal long TransportSentBytes => peers.Sum(peer => (peer.Link as InternetRoomConnection)?.SentBytes ?? 0);
        internal long TransportReceivedBytes => peers.Sum(peer => (peer.Link as InternetRoomConnection)?.ReceivedBytes ?? 0);
        internal int Capacity { get; private set; }
        internal string Name => announcement.Name;
        internal string MapKey => mapKey;
        internal NativeLobbyConfiguration Setup => setup.Copy();
        internal LanRoomState Room => RoomFor(HostDevice);
        internal int[] LocalSeats => roster.Ordered.Select((seat, index) => (seat, index))
            .Where(row => row.seat.Device == HostDevice).Select(row => row.index).ToArray();
        internal int[] LocalControls => roster.Ordered.Where(seat => seat.Device == HostDevice).Select(seat => seat.LocalControl).ToArray();
        internal bool CanStart => runtime == null && setup.Participants.Count >= 2;
        internal bool CountingDown => nextCountdownStep.HasValue;
        internal bool Started => admitted;
        internal bool HasMatchGuests => peers.Any(p => p.Membership != null && (!p.Link.Closed || runtime?.Result == null));
        internal LanPauseState PauseState(double now) => new LanPauseState
        {
            Generation = runtime?.Generation ?? 0, Author = manualSeat.HasValue ? setup.Participants[manualSeat.Value].Name : null,
            AuthorColor = manualSeat.HasValue ? setup.Participants[manualSeat.Value].Color : (int?)null,
            Elapsed = manualSeat == null ? 0 : Math.Max(0, now - manualSince),
            Waiting = peers.Where(p => p.LostAt.HasValue).OrderBy(p => p.LostAt.Value).ThenBy(p => p.Seats[0]).Select(p => new LanWaitingDevice
            {
                Id = p.Seats[0].ToString(), FirstColor = setup.Participants[p.Seats[0]].Color, Names = p.Seats.Select(index => setup.Participants[index].Name).ToArray(),
                Elapsed = Math.Max(0, now - p.LostAt.Value)
            }).ToArray()
        };

        internal LanChatLine[] DrainChat()
        {
            var lines = localChat.ToArray();
            localChat.Clear();
            if (internet == null) return lines;
            var internetLines = internet.Messages.DrainChat(runtime?.Generation ?? 0);
            return lines.Length == 0 ? internetLines : internetLines.Concat(lines).ToArray();
        }

        internal bool SendLocalChat(LanChatLine message) => internet == null ? SendChat(HostDevice, null, message) :
            internet.Send(internet.Messages.Chat(message.Generation, message.Seat, message.Channel, message.Text));

        private InternetRoomRights InternetRights()
        {
            var current = runtime?.OfflineFrame;
            var rows = roster.Ordered.Select((item, index) => (item, index));
            var members = new List<InternetRoomMember>();
            void Member(string membership, int device, string token)
            {
                var seats = rows.Where(row => row.item.Device == membership).Select(row => new InternetRoomSeat
                {
                    Seat = runtime == null ? row.item.Id : row.index,
                    Team = row.item.Player.Team, Name = row.item.Player.Name,
                    Active = current?.EliminatedOwners.Contains(OwnerId(row.index)) != true
                }).ToArray();
                if (seats.Length > 0)
                    members.Add(new InternetRoomMember { Device = device, Seats = seats,
                        Token = token });
            }

            Member(HostDevice, 0, null);
            foreach (var peer in peers)
                if (peer.Membership != null && !peer.Excluded) Member(peer.Membership, peer.Device, peer.InternetToken);
            return new InternetRoomRights
            {
                Generation = runtime?.Generation ?? 0, Tick = current?.Tick ?? 0, Members = members.ToArray(),
                HalfExtent = internetMatchProfile?.ArenaHalfExtent ?? 0,
                RepeatRadius = internetMatchProfile?.TeamSignalRepeatRadius ?? 0,
                Lifetime = (long)Math.Round((internetMatchProfile?.TeamSignalLifetimeSeconds ?? 0) * 30),
                Maximum = (int)(internetMatchProfile?.TeamSignalMaximumPerAuthor ?? 0)
            };
        }

        private bool SendChat(string device, Peer peer, LanChatLine request)
        {
            if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > 160 ||
                request.Text.Any(char.IsControl) || peer != null && request.Sequence <= peer.ChatSequence) return false;
            bool lobby = runtime == null;
            var ordered = roster.Ordered;
            int index = lobby ? Array.FindIndex(ordered, row => row.Id == request.Seat) : request.Seat;
            if (index < 0 || index >= ordered.Length || ordered[index].Device != device ||
                request.Generation != (runtime?.Generation ?? 0) ||
                (lobby && request.Channel != -1) ||
                (!lobby && request.Channel != -1 && request.Channel != ordered[index].Player.Team) ||
                (!lobby && runtime.ParticipantView(OwnerId(index))?.OwnerEliminated == true)) return false;
            if (peer != null) peer.ChatSequence = request.Sequence;
            var line = new LanChatLine
            {
                Generation = request.Generation, Id = ++chatId, Seat = lobby ? ordered[index].Id : index, Channel = request.Channel,
                Name = ordered[index].Player.Name, Text = request.Text.Trim()
            };
            BroadcastChat(line, recipient => ordered.Any(row => row.Device == recipient &&
                (line.Channel == -1 || row.Player.Team == line.Channel)));
            return true;
        }

        private void BroadcastChat(LanChatLine line, Func<string, bool> allowed)
        {
            if (allowed(HostDevice))
            {
                if (localChat.Count == 128) localChat.Dequeue();
                localChat.Enqueue(line);
            }
            foreach (var recipient in peers.Where(p => p.Membership != null && !p.Link.Closed && allowed(p.Membership)))
                Send(recipient, LanMessage.Chat, line);
        }

        private void SendLobbyNotice(string text)
        {
            BroadcastChat(new LanChatLine
            {
                Id = ++chatId, Seat = LanChatLine.SystemSeat, Channel = -1, Name = "Матч", Text = text
            }, _ => true);
        }

        internal void RequestStartCountdown(double now)
        {
            if (!CanStart || CountingDown) return;
            countdownNumber = 5;
            nextCountdownStep = now;
            AdvanceStartCountdown(now);
        }

        internal bool AdvanceStartCountdown(double now)
        {
            if (nextCountdownStep is not double due || now < due) return false;
            if (countdownNumber == 0)
            {
                nextCountdownStep = null;
                return true;
            }
            SendLobbyNotice((countdownNumber--).ToString(System.Globalization.CultureInfo.InvariantCulture));
            nextCountdownStep = now + 1;
            return false;
        }

        internal void SetLocalPause(int index, bool value, double now)
        {
            if (!LocalSeats.Contains(index)) return;
            SetPause(index, value, now);
        }

        private void SetPause(int seat, bool value, double now)
        {
            if (!admitted || runtime?.Result != null) return;
            if (value && manualSeat == null)
            {
                manualSeat = seat;
                manualSince = now;
            }
            if (!value) manualSeat = null;
            SyncPause();
            PublishPause(now);
        }

        private void SyncPause()
        {
            bool pause = !admitted || manualSeat != null || MissingGuest;
            if (effectivePause == pause) return;
            effectivePause = pause;
            runtime.RequestPause(pause);
        }
        private void PublishPause(double now)
        {
            var state = PauseState(now);
            foreach (var peer in peers.Where(p => p.Membership != null && !p.Link.Closed && p.Commands.Count > 0))
                Send(peer, LanMessage.PauseState, state);
        }
        internal bool MissingGuest => runtime != null && peers.Any(p => p.Membership != null && (p.Link.Closed || p.LostAt.HasValue));

        internal bool AddBot()
        {
            if (runtime != null || roster.Add(null, -1, null, Capacity) != null) return false;
            Refresh();
            return true;
        }

        internal string EditLocal(LanSeatRequest request) => Edit(HostDevice, request, true);

        internal bool Rename(string name)
        {
            if (runtime != null || string.IsNullOrWhiteSpace(name) || name.Length > 48 || name.Any(char.IsControl))
                return false;
            announcement.Name = name.Trim();
            Refresh();
            return true;
        }

        internal void SetDomination(bool value)
        {
            if (runtime != null || setup.Domination == value) return;
            setup.Domination = value;
            Refresh();
        }

        internal bool ChangeMap(string key, string name, int capacity, Action<NativeLobbyConfiguration> configure)
        {
            if (runtime != null || !roster.TrimBots(capacity)) return false;
            configure(setup);
            Capacity = capacity;
            mapKey = key;
            announcement.Map = name;
            Refresh();
            return true;
        }

        private string Edit(string device, LanSeatRequest request, bool host)
        {
            if (runtime != null) return "Состав уже зафиксирован.";
            var row = roster.Find(request.Id);
            string error;
            switch (request.Operation)
            {
                case LanSeatOperation.Add:
                    error = roster.Add(device, request.LocalControl, request.Name, Capacity);
                    break;
                case LanSeatOperation.Edit:
                    if (request.Name != null && row?.LocalControl != request.LocalControl)
                        return "Можно менять только своё имя.";
                    error = roster.Edit(request.Id, device, host, request.Name, request.Team, request.Color,
                        request.HealthBonus, request.Difficulty);
                    break;
                case LanSeatOperation.Remove:
                    if (host && row?.Device == HostDevice && row.LocalControl == 0)
                        return "Хост должен остаться в комнате.";
                    error = roster.Remove(request.Id, device, host) ? null : "Место недоступно.";
                    break;
                default:
                    return "Изменение недоступно.";
            }
            if (error == null) Refresh();
            return error;
        }

        internal void Begin(PlayableRuntime authority, PlayableProfile profile)
        {
            nextCountdownStep = null;
            runtime = authority;
            internetMatchProfile = internet == null ? null : profile;
            var routePort = authority.NavigationBinding.RoutePort;
            var ordered = roster.Ordered;
            routeInbox = routePort == null ? null : new LanHostRouteInbox(ordered.Select((seat, index) => (seat, index))
                .Where(row => row.seat.Device != null && row.seat.Device != HostDevice).Select(row => OwnerId(row.index)));
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if (HostRouteSearchForEvidence) routeInbox = null;
#endif
            if (routePort != null) routePort.LanRoutes = routeInbox;
            airRouteInbox = routeInbox == null ? null : new LanAirRouteInbox(ordered.Select((seat, index) => (seat, index))
                .Where(row => row.seat.Device != null && row.seat.Device != HostDevice).Select(row => row.index),
                profile.ArenaHalfExtent - profile.HawkRadius);
            authority.BindLanAirRoutes(airRouteInbox);
            announcement.InProgress = true;
            internetEliminated = 0;
            internet?.Changed();
            announcement.Free = 0;
            listing = LanPacket.Discovery(announcement);
            halfExtent = profile.ArenaHalfExtent;
            var finalSetup = runtime.LobbyConfiguration;
            var finalRoster = finalSetup.Participants.Select(LanStartSeat.From).ToArray();
            directKeys.Clear();
            foreach (var peer in peers.Where(p => p.Membership != null))
            {
                peer.Seats = ordered.Select((seat, index) => (seat, index))
                    .Where(row => row.seat.Device == peer.Membership).Select(row => row.index).ToArray();
                foreach (int index in peer.Seats)
                    peer.Commands.Add(index, new LanCommandAdmission(runtime.Generation, index, OwnerId(index)));
                Send(peer, LanMessage.Start, new LanMatchStart { Generation = runtime.Generation, Seat = peer.Seats[0],
                    HostSeat = Array.FindIndex(ordered, seat => seat.Device == HostDevice && seat.LocalControl == 0),
                    Seats = peer.Seats, Controls = peer.Seats.Select(i => ordered[i].LocalControl).ToArray(),
                    ProfileId = profile.ProfileId, ProfileRevision = profile.Revision, MapId = profile.AuthoredMap.Id,
                    MapKey = mapKey, Roster = finalRoster, Domination = finalSetup.Domination });
            }
            PublishDirectDirectory();
        }

        private void PublishDirectDirectory()
        {
            if (runtime == null || internet != null) return;
            var participants = peers.Where(peer => peer.Commands.Count > 0 && !peer.Excluded && peer.DirectPort > 0).ToArray();
            foreach (var peer in participants.Where(peer => !peer.Link.Closed))
            {
                LanDirectPeer Describe(Peer other)
                {
                    var pair = (Math.Min(peer.Device, other.Device), Math.Max(peer.Device, other.Device));
                    if (!directKeys.TryGetValue(pair, out var key))
                    {
                        directKeys[pair] = key = new byte[32];
                        using var random = System.Security.Cryptography.RandomNumberGenerator.Create();
                        random.GetBytes(key);
                    }
                    return new LanDirectPeer
                    {
                        Device = other.Device, Address = other.Address.ToString(), Port = other.DirectPort, Seats = other.Seats, Key = key
                    };
                }
                Send(peer, LanMessage.DirectDirectory, new LanDirectDirectory
                {
                    Generation = runtime.Generation, Device = peer.Device,
                    Peers = participants.Where(other => other != peer).Select(Describe).ToArray()
                });
            }
        }

        internal void MarkHostPrepared() => hostPrepared = true;

        internal void Pump(double now)
        {
            void AddLink(ILanRoomConnection link)
            {
                if (peers.Count >= MaxPending) link.Dispose();
                else peers.Add(new Peer { Link = link, Expires = now + HandshakeSeconds, LastSeen = now });
            }

            discovery?.Reply(listing);
            if (internet != null)
            {
                int eliminated = runtime?.OfflineFrame?.EliminatedOwners.Count ?? 0;
                if (eliminated != internetEliminated)
                {
                    internetEliminated = eliminated;
                    internet.Changed();
                }
                internet.Pump(announcement, now, AddLink, InternetRights);
            }
            for (int i = 0; i < MaxPending; i++)
            {
                var link = internet == null ? listener.Accept() : internet.Accept();
                if (link == null) break;
                AddLink(link);
            }

            bool changed = false;
            for (int i = peers.Count - 1; i >= 0; i--)
            {
                var peer = peers[i];
                if (peer.Link == null) { peers.RemoveAt(i); continue; }
                peer.Link.Pump(data => { peer.LastSeen = now; Receive(peer, data, now); });
                if (peer.Link == null) { peers.RemoveAt(i); continue; }
                if (!peer.Rejecting && now - peer.LastSeen >= LostAfterSeconds) peer.Link.Dispose();
                if (runtime != null && peer.Membership != null && peer.Link.Closed && !peer.LostAt.HasValue)
                    peer.LostAt = now;
                if (peer.Rejecting || peer.Membership == null && now >= peer.Expires) peer.Link.Dispose();
                if (!peer.Link.Closed || (runtime != null && peer.Membership != null)) continue;
                peers.RemoveAt(i);
                foreach (var seat in roster.Ordered.Where(seat => peer.Membership != null && seat.Device == peer.Membership))
                    changed |= roster.Remove(seat.Id, peer.Membership, host: false);
            }
            if (changed) Refresh();

            if (runtime == null)
            {
                if (now >= nextHeartbeat)
                {
                    nextHeartbeat = now + HeartbeatSeconds;
                    foreach (var peer in peers.Where(p => p.Membership != null && !p.Link.Closed))
                        Send(peer, LanMessage.Heartbeat, null);
                }
                return;
            }
            if (!admitted && hostPrepared && peers.Where(p => p.Membership != null).All(p => p.Ready && !p.Link.Closed))
            {
                admitted = true;
            }
            SyncPause();
            if (now >= nextHeartbeat)
            {
                nextHeartbeat = now + HeartbeatSeconds;
                foreach (var peer in peers.Where(p => p.Membership != null && !p.Link.Closed))
                    Send(peer, LanMessage.Heartbeat, null);
                PublishPause(now);
            }
            if (!resultSent && runtime.Result is MatchResult resultRecord)
            {
                resultSent = true;
                var result = LanMatchResult.Project(runtime.Generation, resultRecord);
                foreach (var peer in peers.Where(p => p.Commands.Count > 0 && !p.Link.Closed))
                    Send(peer, LanMessage.Result, result);
            }
            var current = runtime.OfflineFrame;
            if (current == null) return;
            foreach (var peer in peers.Where(p => p.Ready && !p.Link.Closed))
                foreach (var seat in peer.Seats)
                    if (!peer.DeliveredSurrenders.Contains(seat) && runtime.SurrenderResult(OwnerId(seat)) is MatchResult report)
                    {
                        var packet = LanMatchResult.Project(runtime.Generation, report);
                        packet.SurrenderSeat = seat;
                        Send(peer, LanMessage.SurrenderResult, packet);
                        peer.DeliveredSurrenders.Add(seat);
                    }
            if (peers.RemoveAll(peer => (peer.Excluded || peer.Link.Closed && peer.DeliveredSurrenders.Count > 0) &&
                peer.Seats.All(seat => current.EliminatedOwners.Contains(OwnerId(seat)))) > 0)
            {
                SyncPause();
                PublishPause(now);
            }
            foreach (var peer in peers.Where(p => p.Commands.Count > 0 && !p.Link.Closed))
            {
                foreach (var result in current.Receipts.Where(r => r.Ordinal > peer.NextResult))
                {
                    foreach (var admission in peer.Commands.Values)
                    {
                        var response = admission.Complete(result.Receipt);
                        if (response != null) Send(peer, LanMessage.Receipt, response);
                    }
                }
                peer.NextResult = current.ReceiptOrdinal;
                if (routeInbox != null && admitted && peer.Ready && !effectivePause)
                {
                    PublishRouteOffers(peer);
                    PublishAirRouteOffers(peer);
                }
                var communications = peer.Seats.SelectMany(index => runtime.AiCommunications(OwnerId(index)))
                    .Where(message => message.Id > peer.NextAiChat).GroupBy(message => message.Id)
                    .Select(group => group.First()).OrderBy(message => message.Id).ToArray();
                foreach (var message in communications)
                {
                    Send(peer, LanMessage.AiChat, message);
                    peer.NextAiChat = message.Id;
                }
            }
            if (now < nextFrame || current.Sequence == lastFrameSequence) return;
            lastFrameSequence = current.Sequence;
            nextFrame = now + 0.10;
            foreach (var peer in peers.Where(p => p.Commands.Count > 0 && !p.Link.Closed))
            {
                var frames = peer.Seats.Select(index => LanOwnerFrame.Project(current.Views[OwnerId(index)])).ToArray();
                if (frames.Length == 1) Send(peer, LanMessage.Frame, frames[0], replaceable: true);
                else Send(peer, LanMessage.FrameBundle, new LanFrameBundle { Views = frames }, replaceable: true);
            }
        }

        private void Receive(Peer peer, byte[] data, double now)
        {
            if (peer.Rejecting) return;
            if (data.Length > 32 * 1024 || (data[0] & 0x80) != 0) { peer.Link.Dispose(); return; }
            try
            {
                switch (LanPacket.Kind(data))
                {
                    case LanMessage.Join when peer.Membership == null && !peer.Rejecting:
                        Join(peer, LanPacket.Decode<LanHello>(data));
                        break;
                    case LanMessage.Heartbeat when peer.Membership != null && data.Length == 1:
                        break;
                    case LanMessage.HostPing when peer.Membership != null:
                        if (admitted && peer.Ready && !resultSent)
                        {
                            var ping = LanPacket.Decode<LanHostPing>(data);
                            if (ping.Generation == runtime.Generation && ping.Sequence > 0)
                                peer.Link.TrySend(LanPacket.Encode(LanMessage.HostPong, ping));
                        }
                        break;
                    case LanMessage.Resume when peer.Membership == null && !peer.Rejecting:
                        Resume(peer, LanPacket.Decode<LanHello>(data));
                        break;
                    case LanMessage.Pause when peer.Commands.Count > 0:
                        var pause = LanPacket.Decode<LanMatchAction>(data);
                        if (pause.Generation == runtime.Generation && pause.Sequence > peer.PauseSequence &&
                            peer.Commands.ContainsKey(pause.Seat) && !peer.LostAt.HasValue)
                        {
                            peer.PauseSequence = pause.Sequence;
                            SetPause(pause.Seat, pause.Value, now);
                        }
                        break;
                    case LanMessage.Ready when peer.Commands.Count > 0 && data.Length == 1:
                        peer.Ready = true;
                        if (peer.LostAt.HasValue)
                        {
                            peer.LostAt = null;
                            SyncPause();
                            PublishPause(now);
                        }
                        break;
                    case LanMessage.Chat when internet == null && peer.Membership != null && !peer.LostAt.HasValue:
                        SendChat(peer.Membership, peer, LanPacket.Decode<LanChatLine>(data));
                        break;
                    case LanMessage.EditSeat when peer.Membership != null && runtime == null:
                        var error = Edit(peer.Membership, LanPacket.Decode<LanSeatRequest>(data), false);
                        if (error != null) Send(peer, LanMessage.Room, RoomFor(peer.Membership, error));
                        break;
                    case LanMessage.Surrender when peer.Commands.Count > 0:
                        var surrender = LanPacket.Decode<LanMatchAction>(data);
                        if (runtime.Generation == surrender.Generation && peer.Commands.ContainsKey(surrender.Seat))
                            runtime.RequestSurrender(OwnerId(surrender.Seat));
                        break;
                    case LanMessage.Return when peer.Commands.Count > 0:
                        var request = LanPacket.Decode<LanMatchAction>(data);
                        if (runtime.Generation == request.Generation && runtime.Result != null && peer.Commands.ContainsKey(request.Seat))
                            ReturnRequested = true;
                        break;
                    case LanMessage.RoutePart when routeInbox != null && peer.Ready:
                        var part = LanPacket.Decode<LanRoutePart>(data);
                        if (part.Binding != null && peer.Commands.ContainsKey(part.Binding.Seat))
                        {
                            if (!effectivePause && part.Binding.Request < 0 && airRouteInbox != null)
                            {
                                var airReceipt = airRouteInbox.Receive(part, runtime.NavigationGeometry.Revision);
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                                if (airReceipt == null || airReceipt.Status == LanRoutePartStatus.Accepted)
                                    RoutePartAcceptedForEvidence?.Invoke(part);
#endif
                                if (airReceipt != null) Send(peer, LanMessage.RoutePartReceipt, airReceipt);
                                break;
                            }
                            using var pin = runtime.NavigationBinding.RoutePort.PinAdmission();
                            if (!effectivePause && pin.Value != null &&
                                peer.RouteOffers.TryGetValue(part.Binding.Request, out var offer))
                            {
                                var routeReceipt = offer.Receive(part, pin.Value, acceptedPart => AcceptRoutePart(offer, acceptedPart));
                                if (routeReceipt.Status == LanRoutePartStatus.Accepted && !part.Last &&
                                    !routeInbox.CanSendCredit(part.Binding.Request))
                                    offer.DeferredReceipt = routeReceipt;
                                else
                                    Send(peer, LanMessage.RoutePartReceipt, routeReceipt);
                            }
                            else Send(peer, LanMessage.RoutePartReceipt, LanRoutePartReceipt.Stale(part));
                        }
                        break;
                    case LanMessage.Command when peer.Commands.Count > 0:
                        var command = LanPacket.Decode<LanCommand>(data);
                        bool signal = LanCommand.IsSignal(command.Kind);
                        var receipt = peer.Commands.TryGetValue(command.Seat, out var admission)
                            ? admission.Submit(command, admitted && peer.Ready &&
                                (signal ? internet == null : !effectivePause && !MissingGuest) &&
                                Math.Abs(command.X) <= halfExtent && Math.Abs(command.Z) <= halfExtent,
                                value => signal ? runtime.TrySubmitLanSignal(value) : runtime.TrySubmit(value))
                            : new LanCommandResult { Generation = runtime.Generation, Seat = command.Seat, Sequence = command.Sequence, Status = PlayableCommandStatus.InvalidOwner };
                        Send(peer, LanMessage.Receipt, receipt);
                        break;
                    default:
                        peer.Link.Dispose();
                        break;
                }
            }
            catch (JsonException) { peer.Link.Dispose(); }
            catch (ArgumentException) { peer.Link.Dispose(); }
        }

        private void PublishRouteOffers(Peer peer)
        {
            const int capacity = 16;
            using var pin = runtime.NavigationBinding.RoutePort.PinAdmission();
            var admission = pin.Value;
            if (admission == null) return;
            var live = admission.Requests.Select(request => request.Request).ToHashSet();
            routeInbox.PruneRequests(live);
            foreach (long old in peer.RouteOffers.Values.Where(offer => !offer.IsCurrent(admission) ||
                !live.Contains(offer.Binding.Request) && !routeInbox.HasStream(offer.Binding.Request))
                .Select(offer => offer.Binding.Request).ToArray())
            {
                var offer = peer.RouteOffers[old];
                if (offer.DeferredReceipt != null)
                {
                    offer.DeferredReceipt.Status = LanRoutePartStatus.Stale;
                    Send(peer, LanMessage.RoutePartReceipt, offer.DeferredReceipt);
                }
                routeInbox.Retire(old);
                peer.RouteOffers.Remove(old);
            }
            foreach (var offer in peer.RouteOffers.Values)
            {
                if (offer.DeferredReceipt == null || !routeInbox.CanSendCredit(offer.Binding.Request)) continue;
                Send(peer, LanMessage.RoutePartReceipt, offer.DeferredReceipt);
                offer.DeferredReceipt = null;
            }
            foreach (var group in admission.Groups)
            {
                if (peer.RouteOffers.Count >= capacity) break;
                if (group.Origin != PlayableOrderOrigin.Human || group.Kind is not (PlayableCommandKind.Move or PlayableCommandKind.AttackMove))
                    continue;
                int seat = Array.Find(peer.Seats, index => OwnerId(index) == group.OwnerId);
                if (seat == 0) continue;
                foreach (var member in group.Members)
                {
                    if (peer.RouteOffers.Count >= capacity) break;
                    var request = member.PendingRequest;
                    if (request == null || !request.StartLocation.HasValue || !request.GoalLocation.HasValue ||
                        request.MemberIdentity == null || peer.RouteOffers.ContainsKey(request.Request) || !routeInbox.CanOffer(request)) continue;
                    var offer = new LanRouteOffer(group, request, seat);
                    peer.RouteOffers.Add(request.Request, offer);
                    Send(peer, LanMessage.RouteOffer, offer.Binding);
                }
            }
        }

        private void PublishAirRouteOffers(Peer peer)
        {
            if (airRouteInbox == null) return;
            var offers = new List<LanRouteBinding>();
            var receipts = new List<LanRoutePartReceipt>();
            airRouteInbox.Collect(peer.Seats, offers, receipts);
            foreach (var offer in offers) Send(peer, LanMessage.RouteOffer, offer);
            foreach (var receipt in receipts) Send(peer, LanMessage.RoutePartReceipt, receipt);
        }

        private bool AcceptRoutePart(LanRouteOffer offer, LanRoutePart part)
        {
            if (!routeInbox.Accept(offer, part)) return false;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            RoutePartAcceptedForEvidence?.Invoke(part);
#endif
            return true;
        }

#if UNITY_EDITOR
        internal int PortForTests => listener.Port;
        internal void DropPeerLinkForTests(int seat) =>
            peers.Single(peer => peer.Seats.Contains(seat)).Link.Dispose();
#endif

#if UNITY_EDITOR || UNITY_INCLUDE_TESTS || DEVELOPMENT_BUILD
        internal void SuspendInternetForEvidence(bool value)
        {
            if (internet == null) throw new InvalidOperationException("Internet room required.");
            internet.SuspendForEvidence(value);
            if (value)
                foreach (var peer in peers) peer.Link?.Dispose();
        }
#endif

        internal bool Exclude(string device, double now)
        {
            var peer = peers.FirstOrDefault(candidate => candidate.LostAt.HasValue &&
                candidate.Seats[0].ToString() == device && !candidate.Excluded);
            if (peer == null || !peer.Link.Closed || now - peer.LostAt.Value < ExclusionAfterSeconds) return false;
            if (!runtime.RequestLanExclusion(peer.Seats.Select(OwnerId).ToArray())) return false;
            peer.Excluded = true;
            internet?.Changed();
            PublishDirectDirectory();
            return true;
        }

        private void Resume(Peer fresh, LanHello hello)
        {
            if (runtime == null || hello.RoomId != announcement.RoomId || hello.Version != announcement.Version ||
                hello.Generation != runtime.Generation || string.IsNullOrEmpty(hello.ResumeSecret))
            {
                Reject(fresh, new LanRejection { Reason = "Этот матч недоступен." });
                return;
            }
            var previous = peers.FirstOrDefault(peer => peer.Membership == hello.ResumeSecret);
            if (previous == null || previous.Excluded || !previous.LostAt.HasValue || !previous.Link.Closed)
            {
                Reject(fresh, new LanRejection { Reason = "Место возврата недоступно." });
                return;
            }
            previous.Link = fresh.Link;
            previous.LastSeen = fresh.LastSeen;
            previous.Ready = false;
            previous.DeliveredSurrenders.Clear();
            previous.RouteOffers.Clear();
            previous.Address = previous.Link.Remote.Address;
            previous.DirectPort = hello.DirectPort;
            fresh.Link = null;
            lastFrameSequence = -1;
            Send(previous, LanMessage.Resumed, new LanMatchAction { Generation = runtime.Generation });
            PublishDirectDirectory();
            if (runtime.Result is MatchResult result)
                Send(previous, LanMessage.Result, LanMatchResult.Project(runtime.Generation, result));
        }

        private void Join(Peer peer, LanHello hello)
        {
            if (hello.Version != announcement.Version)
                Reject(peer, new LanRejection{Reason="Несовместимые версии", HostVersion=announcement.Version,
                    GuestVersion=hello.Version?.Substring(0, Math.Min(72, hello.Version.Length))});
            else if (runtime != null || hello.RoomId != announcement.RoomId) Reject(peer, new LanRejection{Reason="Комната недоступна."});
            else if (setup.Participants.Count >= Capacity) Reject(peer, new LanRejection{Reason="Все места заняты."});
            else if (string.IsNullOrWhiteSpace(hello.Name) || hello.Name.Length > 24 || hello.Name.Any(char.IsControl))
                Reject(peer, new LanRejection{Reason="Укажите имя до 24 символов."});
            else
            {
                string membership = Guid.NewGuid().ToString("N");
                var error = roster.Add(membership, 0, hello.Name, Capacity);
                if (error != null) Reject(peer, new LanRejection {Reason = error});
                else
                {
                    peer.Membership = membership;
                    peer.Device = ++nextDevice;
                    if (internet != null) peer.InternetToken = InternetRoomCommunications.Token(membership);
                    peer.Address = peer.Link.Remote.Address;
                    peer.DirectPort = hello.DirectPort > 0 && hello.DirectPort <= 65535 ? hello.DirectPort : 0;
                    Refresh();
                }
            }
        }

        private void Send(Peer peer, LanMessage kind, object value, bool replaceable = false)
        {
            var bytes = LanPacket.Encode(kind, value, compressFrame: internet != null);
            if (!peer.Link.TrySend(bytes, replaceable)) peer.Link.Dispose();
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            else PacketSentForEvidence?.Invoke(kind, bytes);
#endif
        }

        private void Reject(Peer peer, LanRejection rejection)
        {
            if (peer.Link is InternetRoomConnection connection)
                connection.Close(LanPacket.Encode(LanMessage.Reject, rejection));
            else Send(peer, LanMessage.Reject, rejection);
            peer.Rejecting = true;
        }

        private void Refresh()
        {
            internet?.Changed();
            announcement.Free = Capacity - setup.Participants.Count;
            listing = LanPacket.Discovery(announcement);
            foreach (var peer in peers.Where(p => p.Membership != null))
            {
                if (roster.Ordered.Any(seat => seat.Device == peer.Membership))
                    Send(peer, LanMessage.Room, RoomFor(peer.Membership));
                else
                {
                    peer.Membership = null;
                    Reject(peer, new LanRejection { Reason = "Хост освободил ваше место." });
                }
            }
            if (CountingDown)
            {
                nextCountdownStep = null;
                SendLobbyNotice("Отсчёт отменён. Комната изменилась.");
            }
        }

        private LanRoomState RoomFor(string device, string error = null)
        {
            var seats = roster.Ordered;
            return new LanRoomState
            {
                Name = Name, Map = announcement.Map, MapKey = mapKey, Domination = setup.Domination, Capacity = Capacity, Revision = roster.Revision,
                ResumeSecret = device == HostDevice ? null : device,
                InternetDevice = internet != null ? peers.FirstOrDefault(peer => peer.Membership == device)?.Device ?? 0 : 0,
                Seat = Array.FindIndex(seats, seat => seat.Device == device), Error = error,
                Players = seats.Select(seat => seat.Player.Name).ToArray(),
                Roster = seats.Select(seat => new LanLobbySeat
                {
                    Id = seat.Id, LocalControl = seat.Device == device ? seat.LocalControl : -1,
                    Player = LanStartSeat.From(seat.Player)
                }).ToArray()
            };
        }

        internal void ReturnToLobby()
        {
            if (runtime == null || !runtime.IsStopped) throw new InvalidOperationException("LAN host is still running.");
            var routePort = runtime.NavigationBinding.RoutePort;
            if (routePort != null) routePort.LanRoutes = null;
            routeInbox = null;
            runtime.BindLanAirRoutes(null);
            airRouteInbox = null;
            runtime = null;
            internetMatchProfile = null;
            announcement.InProgress = false;
            foreach (var peer in peers) peer.DeliveredSurrenders.Clear();
            hostPrepared = admitted = resultSent = ReturnRequested = false;
            effectivePause = true;
            manualSeat = null;
            lastFrameSequence = -1;
            nextFrame = 0;
            var members = peers.Where(peer => peer.Membership != null && !peer.Link.Closed)
                .Select(peer => peer.Membership).ToHashSet();
            foreach (var seat in roster.Ordered.Where(seat => seat.Device != null && seat.Device != HostDevice && !members.Contains(seat.Device)))
                roster.Remove(seat.Id, seat.Device, false);
            foreach (var peer in peers)
            {
                peer.Commands.Clear();
                peer.RouteOffers.Clear();
                peer.Ready = false;
                peer.LostAt = null;
                peer.PauseSequence = peer.ChatSequence = peer.NextAiChat = 0;
                peer.NextResult = 0;
                if (!peer.Link.Closed && peer.Membership != null) Send(peer, LanMessage.Lobby, RoomFor(peer.Membership));
            }
            Refresh();
        }

        internal static string OwnerId(int seat) => seat == 0 ? "player-1" : "foundry-" + (seat + 1);

        public void Dispose()
        {
            runtime?.BindLanAirRoutes(null);
            foreach (var peer in peers)
            {
                var reason = new LanRejection { Reason = "Хост закрыл комнату." };
                if (peer.Link is InternetRoomConnection connection)
                {
                    connection.Close(LanPacket.Encode(LanMessage.Closed, reason));
                    continue;
                }
                if (!peer.Link.Closed)
                {
                    Send(peer, LanMessage.Closed, reason);
                    peer.Link.Pump(_ => { });
                }
                peer.Link.Dispose();
            }
            peers.Clear();
            listener?.Dispose();
            discovery?.Dispose();
            internet?.Dispose();
        }
    }

    internal sealed class LanRoomGuest : IDisposable
    {
        private ILanRoomConnection link;
        private readonly IPEndPoint endpoint;
        private readonly InternetRoomService internet;
        private readonly InternetRoomCommunications messages = new();
        private InternetRoomConnection communications;
        private double nextCommunications;
        private readonly LanDirectChannel direct;
        private readonly LanGuestRoutePlanning routePlanning = new LanGuestRoutePlanning();
        private readonly List<LanDirectMessage> directSignals = new List<LanDirectMessage>();
        private readonly List<PlayableCommand> sentWhileDisconnected = new List<PlayableCommand>();
        private readonly string roomId, version;
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private double seen, nextHeartbeat;
        private double pingSentAt, pingReceivedAt, nextPing;
        private long pingSequence;
        private bool pingPending;
        private int? hostPingMilliseconds;
        private long pauseSequence, chatSequence, lastChat;
        private readonly Queue<LanChatLine> chat = new Queue<LanChatLine>();
        private readonly Queue<AiCommunication> aiChat = new Queue<AiCommunication>();
        private bool reconnecting, resumed, explicitlyClosed;
        private bool refreshFrame;
        internal double? LostAt { get; private set; }
        internal double LostSeconds => LostAt.HasValue ? clock.Elapsed.TotalSeconds - LostAt.Value : 0;
        internal LanPauseState PauseState { get; private set; }
        internal string RoomId => roomId;
        internal bool CanCommunicateWhileWaiting => LostAt.HasValue && !explicitlyClosed &&
            (internet == null ? direct?.Available == true : InternetCommunicationsReady);
        internal bool CanReconnect => Start != null && link.Closed && !explicitlyClosed;
        private readonly List<PlayableCommandReceipt> receipts = new List<PlayableCommandReceipt>();
        internal LanRoomState Room { get; private set; }
        internal LanMatchStart Start { get; private set; }
        internal LanOwnerFrame[] Frames { get; private set; }
        internal LanOwnerFrame Frame => Frames?[0];
        internal string Failure { get; private set; }
        internal LanMatchResult Result { get; private set; }
        internal readonly Dictionary<int, LanMatchResult> SurrenderResults = new();
        internal bool Connected => !link.Closed;
        internal int? HostPingMilliseconds => !link.Closed && !reconnecting && Start != null && Result == null
            && clock.Elapsed.TotalSeconds - pingReceivedAt < LanRoomHost.LostAfterSeconds
            ? hostPingMilliseconds : null;
        internal bool InternetCommunicationsReady => communications?.Path != null && !communications.Closed;
        internal bool InternetMode => internet != null;
        internal PlayableTeamSignal[] InternetSignals(long generation, int team, long tick) => messages.Signals(generation, team, tick);
        internal string TransportPath => (link as InternetRoomConnection)?.Path ?? (internet == null ? "lan" : null);
        internal long TransportSentBytes => (link as InternetRoomConnection)?.SentBytes ?? 0;
        internal long TransportReceivedBytes => (link as InternetRoomConnection)?.ReceivedBytes ?? 0;

        internal LanRoomGuest(IPEndPoint endpoint, string roomId, string version, string name, InternetRoomService internet = null)
        {
            this.internet = internet;
            this.endpoint = endpoint; this.roomId = roomId; this.version = version;
            if (internet == null) direct = new LanDirectChannel();
            try { link = internet == null ? LanRoomConnection.Connect(endpoint) : internet.Connect(roomId, resume: false); }
            catch { direct?.Dispose(); throw; }
            link.TrySend(LanPacket.Encode(LanMessage.Join, new LanHello
                { RoomId = roomId, Version = version, Name = name, DirectPort = direct?.Port ?? 0 }));
        }

        internal bool Edit(LanSeatRequest request) => Start == null && link.TrySend(LanPacket.Encode(LanMessage.EditSeat, request));

        internal bool Chat(long generation, int seat, int channel, string text)
        {
            if (internet != null) return SendInternetMessage(messages.Chat(generation, seat, channel, text));
            if (link.Closed && Start != null && LostAt.HasValue && !explicitlyClosed &&
                Start.Seats.Contains(seat) && (channel == -1 || Start.Roster[seat].Team == channel))
            {
                var message = new LanDirectMessage { Seat = seat, Team = channel, Text = text };
                if (direct == null || !direct.Send(message, recipient => channel == -1 || Start.Roster[recipient].Team == channel)) return false;
                return ReceiveDirect(message);
            }
            return !reconnecting && link.TrySend(LanPacket.Encode(LanMessage.Chat, new LanChatLine
            {
                Generation = generation, Seat = seat, Channel = channel, Text = text, Sequence = ++chatSequence
            }));
        }

        private bool SendInternetMessage(object message) => !explicitlyClosed && communications?.Path != null &&
            communications.TrySend(Encoding.UTF8.GetBytes(LanJson.Write(message)));

        private void PumpInternetCommunications(double now)
        {
            if (internet == null || explicitlyClosed || Room?.InternetDevice is not > 0) return;
            if (communications == null || communications.Closed)
            {
                if (now < nextCommunications) return;
                nextCommunications = now + 1;
                communications = internet.Communicate(roomId, Room.InternetDevice,
                    InternetRoomCommunications.Token(Room.ResumeSecret));
            }
            communications.Pump(data => messages.Receive(Newtonsoft.Json.Linq.JObject.Parse(LanPacket.Text(data))));
            if (now >= nextCommunications && communications.Path != null && !communications.Closed)
            {
                nextCommunications = now + 2;
                communications.TrySend(Encoding.UTF8.GetBytes("{\"op\":\"heartbeat\"}"));
            }
        }

        private bool ReceiveDirect(LanDirectMessage message)
        {
            if (Start == null || !LostAt.HasValue || explicitlyClosed || message.Seat < 0 || message.Seat >= Start.Roster.Length ||
                !Start.Roster[message.Seat].Human ||
                (message.Team != -1 && (Start.Roster[message.Seat].Team != message.Team ||
                !Start.Seats.Any(seat => Start.Roster[seat].Team == message.Team)))) return false;
            if (message.Signal.HasValue)
            {
                if (message.Team == -1 || Frame == null || message.Tick < 0 || message.Tick > Frame.Tick ||
                    double.IsNaN(message.Point.X) || double.IsNaN(message.Point.Z) ||
                    Math.Abs(message.Point.X) > Frame.Vision.HalfWidth || Math.Abs(message.Point.Z) > Frame.Vision.HalfDepth ||
                    !Enum.IsDefined(typeof(TeamSignalKind), message.Signal.Value)) return false;
                if (directSignals.Count >= 64) directSignals.RemoveAt(0);
                directSignals.Add(message);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(message.Text) || message.Text.Length > 160 || message.Text.Any(char.IsControl)) return false;
                if (chat.Count == 128) chat.Dequeue();
                chat.Enqueue(new LanChatLine { Generation = Start.Generation, Seat = message.Seat,
                    Name = Start.Roster[message.Seat].Name, Channel = message.Team, Text = message.Text.Trim() });
            }
            return true;
        }

        internal PlayableTeamSignal[] DirectSignals(int team, long tick, long lifetime)
        {
            directSignals.RemoveAll(message => message.Tick + lifetime <= tick);
            return directSignals.Where(message => message.Team == team).Select(message =>
                new PlayableTeamSignal(long.MinValue + ((long)message.Device << 32) + message.Sequence,
                    (PlayableOwner)message.Seat, message.Signal.Value, message.Point, message.Tick, message.Tick + lifetime)).ToArray();
        }

        internal LanChatLine[] DrainChat()
        {
            var lines = chat.ToArray();
            chat.Clear();
            if (internet == null) return lines;
            var internetLines = messages.DrainChat(Start?.Generation ?? 0);
            return lines.Length == 0 ? internetLines : internetLines.Concat(lines).ToArray();
        }

        internal AiCommunication[] DrainAiChat()
        {
            var messages = aiChat.ToArray();
            aiChat.Clear();
            return messages;
        }

        internal bool Pause(string owner, bool value)
        {
            int index = Start == null ? -1 : Array.FindIndex(Start.Seats, seat => LanRoomHost.OwnerId(seat) == owner);
            return index >= 0 && !reconnecting && link.TrySend(LanPacket.Encode(LanMessage.Pause, new LanMatchAction
            {
                Generation = Start.Generation, Seat = Start.Seats[index], Value = value, Sequence = ++pauseSequence
            }));
        }

        internal bool Reconnect(IPEndPoint discovered = null)
        {
            if (!CanReconnect || string.IsNullOrEmpty(Room?.ResumeSecret)) return false;
            link = internet == null ? LanRoomConnection.Connect(discovered ?? endpoint) : internet.Connect(roomId, resume: true);
            seen = clock.Elapsed.TotalSeconds;
            ResetHostPing();
            reconnecting = true;
            resumed = false;
            refreshFrame = true;
            Failure = null;
            link.TrySend(LanPacket.Encode(LanMessage.Resume, new LanHello
            {
                RoomId = roomId, Version = version, Generation = Start.Generation, ResumeSecret = Room.ResumeSecret, DirectPort = direct?.Port ?? 0
            }));
            return true;
        }

        internal bool Surrender(string owner) => SendAction(LanMessage.Surrender, owner);
        internal bool Return() => Start != null && SendAction(LanMessage.Return, LanRoomHost.OwnerId(Start.Seat));
        private bool SendAction(LanMessage kind, string owner)
        {
            int index = Start == null ? -1 : Array.FindIndex(Start.Seats, seat => LanRoomHost.OwnerId(seat) == owner);
            return index >= 0 && link.TrySend(LanPacket.Encode(kind, new LanMatchAction
                { Generation = Start.Generation, Seat = Start.Seats[index] }));
        }

        internal void Ready() => link.TrySend(LanPacket.Encode(LanMessage.Ready));

        internal PlayableCommandSubmitResult Submit(PlayableCommand order)
        {
            int index = Start == null ? -1 : Array.FindIndex(Start.Seats, seat => LanRoomHost.OwnerId(seat) == order.PlayerId);
            if (index < 0) return new PlayableCommandSubmitResult(PlayableCommandStatus.InvalidOwner);
            if (internet != null && LanCommand.IsSignal(order.Kind))
            {
                int author = Start.Seats[index];
                bool allowed = order.Generation == Start.Generation && order.EntityIds.Count == 0 &&
                    Frames?[index].OwnerEliminated == false;
                bool accepted = allowed && SendInternetMessage(messages.Mark(order, author, Start.Roster[author].Team));
                return new PlayableCommandSubmitResult(accepted ? PlayableCommandStatus.Accepted : PlayableCommandStatus.Rejected);
            }
            if (link.Closed && LostAt.HasValue && !explicitlyClosed && LanCommand.IsSignal(order.Kind) && Frame != null)
            {
                int seat = Start.Seats[index];
                if (Frames[index].OwnerEliminated || sentWhileDisconnected.Count >= 32)
                    return new PlayableCommandSubmitResult(PlayableCommandStatus.Rejected);
                var message = new LanDirectMessage
                {
                    Tick = Frame.Tick, Seat = seat, Team = Start.Roster[seat].Team, Point = order.Target,
                    Signal = order.Kind == PlayableCommandKind.SignalAttack ? TeamSignalKind.Attack :
                        order.Kind == PlayableCommandKind.SignalDefend ? TeamSignalKind.Defend : TeamSignalKind.Recon
                };
                if (direct?.Send(message, recipient => Start.Roster[recipient].Team == message.Team) == true && ReceiveDirect(message))
                {
                    sentWhileDisconnected.Add(order);
                    return new PlayableCommandSubmitResult(PlayableCommandStatus.Accepted);
                }
            }
            bool sent = !reconnecting && link.TrySend(LanPacket.Encode(LanMessage.Command, LanCommand.From(order, Start.Seats[index])));
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if (sent) CommandSentForEvidence?.Invoke(order);
#endif
            if (sent && order.Mode == PlayableOrderMode.Replace &&
                order.Kind is (PlayableCommandKind.Stop or PlayableCommandKind.Hold or PlayableCommandKind.Move or
                    PlayableCommandKind.AttackMove or PlayableCommandKind.Attack or PlayableCommandKind.Follow))
                routePlanning.Supersede(Start.Seats[index], order.EntityIds);
            return new PlayableCommandSubmitResult(sent ? PlayableCommandStatus.Accepted : PlayableCommandStatus.Overflow);
        }

#if DEVELOPMENT_BUILD || UNITY_EDITOR
        internal Action<PlayableCommand> CommandSentForEvidence;
#endif
#if DEVELOPMENT_BUILD || UNITY_EDITOR
        internal Func<LanRoutePart, bool> AllowRoutePartForEvidence;
#endif

        internal void PlanRoutes(Func<int, PlayableSnapshot> observe)
        {
            if (!Connected || reconnecting || Start == null || Frame?.Paused != false) return;
            routePlanning.Pump(observe, part =>
            {
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                if (AllowRoutePartForEvidence?.Invoke(part) == false) return false;
#endif
                return link.TrySend(LanPacket.Encode(LanMessage.RoutePart, part));
            });
        }

        internal PlayableCommandReceipt[] DrainReceipts()
        {
            var current = receipts.ToArray();
            receipts.Clear();
            return current;
        }

        private void ResetHostPing()
        {
            hostPingMilliseconds = null;
            pingPending = false;
            nextPing = 0;
        }

        private void PumpHostPing(bool measure, double now)
        {
            if (!measure || link.Closed || reconnecting || Frame == null || Result != null)
            {
                ResetHostPing();
                return;
            }
            if (now < nextPing || pingPending && now - pingSentAt < LanRoomHost.LostAfterSeconds) return;
            nextPing = now + LanRoomHost.HeartbeatSeconds;
            pingSentAt = now;
            pingPending = link.TrySend(LanPacket.Encode(LanMessage.HostPing,
                new LanHostPing { Generation = Start.Generation, Sequence = ++pingSequence }));
        }

        internal void Pump(bool measureHostPing = false)
        {
            double now = clock.Elapsed.TotalSeconds;
            link.Pump(data => { seen = now; Receive(data); });
            if (!link.Closed && now - seen >= LanRoomHost.LostAfterSeconds) link.Dispose();
            if (!link.Closed && Room != null && now >= nextHeartbeat)
            {
                nextHeartbeat = now + LanRoomHost.HeartbeatSeconds;
                link.TrySend(LanPacket.Encode(LanMessage.Heartbeat));
            }
            PumpHostPing(measureHostPing, clock.Elapsed.TotalSeconds);
            direct?.Pump(ReceiveDirect);
            PumpInternetCommunications(now);
            if (link.Closed)
            {
                routePlanning.Reset();
                if (Failure == null) Failure = Start == null ? "Связь с комнатой потеряна." : "Ждём хоста";
                if (!LostAt.HasValue) LostAt = now;
            }
        }

        private void Receive(byte[] data)
        {
            try
            {
                switch (LanPacket.Kind(data))
                {
                    case LanMessage.Room when Start == null:
                        Room = LanPacket.Decode<LanRoomState>(data);
                        break;
                    case LanMessage.Start when Room != null && Start == null:
                        var start = LanPacket.Decode<LanMatchStart>(data);
                        if (start.Seat != Room.Seat || start.Generation <= 0 || start.Roster == null || start.Roster.Length > 8 ||
                            start.Seat < 1 || start.Seat >= start.Roster.Length || start.Seats == null || start.Controls == null ||
                            start.Seats.Length < 1 || start.Seats.Length > 4 || start.Controls.Length != start.Seats.Length ||
                            start.Seats[0] != start.Seat || start.Seats.Distinct().Count() != start.Seats.Length ||
                            start.Seats.Any(seat => seat < 1 || seat >= start.Roster.Length || !start.Roster[seat].Human))
                            throw new FormatException();
                        Start = start;
                        break;
                    case LanMessage.Frame when Start != null:
                        SetFrames(new[]{LanPacket.Decode<LanOwnerFrame>(data)});
                        break;
                    case LanMessage.FrameBundle when Start != null:
                        SetFrames(LanPacket.Decode<LanFrameBundle>(data).Views);
                        break;
                    case LanMessage.RouteOffer when Start != null:
                        var binding = LanPacket.Decode<LanRouteBinding>(data);
                        if (binding.Generation == Start.Generation && binding.Request != 0 && Start.Seats.Contains(binding.Seat))
                            routePlanning.Offer(binding);
                        break;
                    case LanMessage.RoutePartReceipt when Start != null:
                        routePlanning.Acknowledge(LanPacket.Decode<LanRoutePartReceipt>(data));
                        break;
                    case LanMessage.Receipt when Start != null:
                        var result = LanPacket.Decode<LanCommandResult>(data);
                        if (Start.Seats.Contains(result.Seat) && result.Generation == Start.Generation &&
                            result.Status != PlayableCommandStatus.Accepted && receipts.Count < 256)
                            receipts.Add(new PlayableCommandReceipt(result.Sequence, result.AppliedTick, result.Status,
                                null, 0, LanRoomHost.OwnerId(result.Seat)));
                        break;
                    case LanMessage.Chat when Room != null:
                        var line = LanPacket.Decode<LanChatLine>(data);
                        if (line.Generation == (Start?.Generation ?? 0) && line.Id > lastChat)
                        {
                            lastChat = line.Id;
                            if (chat.Count == 128) chat.Dequeue();
                            chat.Enqueue(line);
                        }
                        break;
                    case LanMessage.AiChat when Start != null:
                        var ai = LanPacket.Decode<AiCommunication>(data);
                        if (ai.Generation == Start.Generation)
                        {
                            if (aiChat.Count == 64) aiChat.Dequeue();
                            aiChat.Enqueue(ai);
                        }
                        break;
                    case LanMessage.DirectDirectory when Start != null:
                        var directory = LanPacket.Decode<LanDirectDirectory>(data);
                        if (directory.Generation == Start.Generation && directory.Peers != null &&
                            directory.Peers.All(peer => peer.Seats != null && peer.Seats.All(seat => seat >= 0 && seat < Start.Roster.Length)))
                            direct?.Update(directory);
                        break;
                    case LanMessage.Heartbeat when Room != null && data.Length == 1:
                        break;
                    case LanMessage.HostPong:
                        if (!pingPending || reconnecting || Start == null || Result != null) break;
                        var pong = LanPacket.Decode<LanHostPing>(data);
                        if (pong.Generation != Start.Generation || pong.Sequence != pingSequence) break;
                        pingPending = false;
                        double receivedAt = clock.Elapsed.TotalSeconds;
                        double elapsed = receivedAt - pingSentAt;
                        if (elapsed >= LanRoomHost.LostAfterSeconds) break;
                        pingReceivedAt = receivedAt;
                        hostPingMilliseconds = (int)Math.Round(elapsed * 1000, MidpointRounding.AwayFromZero);
                        break;
                    case LanMessage.PauseState when Start != null:
                        var state = LanPacket.Decode<LanPauseState>(data);
                        if (state.Generation == Start.Generation) PauseState = state;
                        break;
                    case LanMessage.Resumed when reconnecting && Start != null:
                        var reply = LanPacket.Decode<LanMatchAction>(data);
                        if (reply.Generation == Start.Generation) resumed = true;
                        break;
                    case LanMessage.SurrenderResult when Start != null:
                        var personal = LanPacket.Decode<LanMatchResult>(data);
                        if (personal.Generation == Start.Generation) SurrenderResults[personal.SurrenderSeat] = personal;
                        break;
                    case LanMessage.Result when Start != null:
                        var resultRecord = LanPacket.Decode<LanMatchResult>(data);
                        if (resultRecord.Generation == Start.Generation) Result = resultRecord;
                        break;
                    case LanMessage.Lobby when Start != null:
                        Room = LanPacket.Decode<LanRoomState>(data);
                        Start = null;
                        Frames = null;
                        Result = null;
                        SurrenderResults.Clear();
                        PauseState = null;
                        ResetHostPing();
                        pauseSequence = chatSequence = 0;
                        chat.Clear();
                        aiChat.Clear();
                        direct?.Reset();
                        routePlanning.Reset();
                        directSignals.Clear();
                        sentWhileDisconnected.Clear();
                        receipts.Clear();
                        break;
                    case LanMessage.Reject:
                    case LanMessage.Closed:
                        var rejection = LanPacket.Decode<LanRejection>(data);
                        explicitlyClosed = LanPacket.Kind(data) == LanMessage.Closed;
                        Failure = rejection.HostVersion == null ? rejection.Reason :
                            rejection.Reason + ". У вас " + rejection.GuestVersion + ", у хоста " + rejection.HostVersion + ".";
                        link.Dispose();
                        break;
                    default:
                        link.Dispose();
                        break;
                }
            }
            catch (JsonException) { link.Dispose(); }
            catch (FormatException) { link.Dispose(); }
            catch (InvalidDataException) { link.Dispose(); }
        }

        private void SetFrames(LanOwnerFrame[] supplied)
        {
            if (supplied == null || supplied.Length != Start.Seats.Length || supplied.Any(frame => frame == null)) return;
            var frames = supplied.OrderBy(frame => frame.Owner).ToArray();
            for (int i = 0; i < frames.Length; i++)
                if (frames[i].Generation != Start.Generation || (int)frames[i].Owner != Start.Seats[i] ||
                    frames[i].OwnerId != LanRoomHost.OwnerId(Start.Seats[i]) || frames[i].Tick != frames[0].Tick ||
                    frames[i].Sequence != frames[0].Sequence || frames[i].Paused != frames[0].Paused) return;
            if (Frame == null || frames[0].Sequence > Frame.Sequence || refreshFrame && resumed) Frames = frames;
            if (refreshFrame && resumed)
            {
                refreshFrame = reconnecting = resumed = false;
                LostAt = null;
                Failure = null;
                Ready();
                foreach (var signal in sentWhileDisconnected) Submit(signal);
                sentWhileDisconnected.Clear();
            }
        }

#if UNITY_EDITOR || UNITY_INCLUDE_TESTS || DEVELOPMENT_BUILD
        internal void DropLinkForTests() => link.Dispose();
#endif
        public void Dispose() { link.Dispose(); communications?.Dispose(); direct?.Dispose(); routePlanning.Dispose(); }
    }
}
