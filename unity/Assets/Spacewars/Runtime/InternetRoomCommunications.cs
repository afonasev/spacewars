using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed class InternetRoomRights
    {
        public long Generation, Tick, Lifetime;
        public int Maximum;
        public double HalfExtent, RepeatRadius;
        public InternetRoomMember[] Members;
    }

    internal sealed class InternetRoomMember
    {
        public int Device;
        public string Token;
        public InternetRoomSeat[] Seats;
    }

    internal sealed class InternetRoomSeat
    {
        public int Seat, Team;
        public string Name;
        public bool Active;
    }

    internal sealed class InternetRoomCommunications
    {
        private sealed class Signal
        {
            public long Id, Tick, Expires;
            public int Seat, Team;
            public TeamSignalKind Kind;
            public double X, Z;
        }

        private readonly Queue<LanChatLine> chat = new();
        private long sequence, signalGeneration;
        private Signal[] signals = Array.Empty<Signal>();

        internal static string Token(string membership)
        {
            using var hash = SHA256.Create();
            var input = Encoding.UTF8.GetBytes("Spacewars Internet communications:" + membership);
            return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
        }

        internal object Chat(long generation, int seat, int team, string text) =>
            new { op = "say", Generation = generation, Seat = seat, Team = team, Sequence = ++sequence, Text = text };

        internal object Mark(PlayableCommand command, int seat, int team) => new
        {
            op = "say", Generation = command.Generation, Seat = seat, Team = team, Sequence = ++sequence,
            Signal = command.Kind == PlayableCommandKind.SignalAttack ? 0 :
                command.Kind == PlayableCommandKind.SignalDefend ? 1 : 2,
            X = command.Target.X, Z = command.Target.Z
        };

        internal void Receive(JObject message)
        {
            if (message["chat"]?.ToObject<LanChatLine>() is LanChatLine line)
            {
                if (chat.Count >= 128) chat.Dequeue();
                chat.Enqueue(line);
            }
            if (message["signals"]?.ToObject<Signal[]>() is Signal[] current)
            {
                signalGeneration = (long)message["generation"];
                signals = current;
            }
        }

        internal LanChatLine[] DrainChat(long generation)
        {
            var lines = chat.Where(line => line.Generation == generation).ToArray();
            chat.Clear();
            return lines;
        }

        internal PlayableTeamSignal[] Signals(long generation, int team, long tick) =>
            generation != signalGeneration ? Array.Empty<PlayableTeamSignal>() :
            signals.Where(record => record.Team == team && record.Expires > tick)
                .Select(record => new PlayableTeamSignal(long.MinValue + record.Id, (PlayableOwner)record.Seat,
                    record.Kind, new NavPoint(record.X, record.Z), record.Tick, record.Expires)).ToArray();
    }
}
