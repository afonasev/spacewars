using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;
using UnityEngine;

namespace Spacewars.Presentation
{
    internal sealed class LocalMatchSaveLibrary
    {
        private const int Version = 2;
        private const int MaximumHeaderBytes = 1024 * 1024;
        private const string Extension = ".swsave";
        private readonly string directory;

        [Serializable]
        internal sealed class Header
        {
            public int Format, WorldFormat;
            public string Kind, MapId, MapName, MapRevision, ProfileLabel, PayloadHash, ReplayHash;
            public int WorldBytes;
            public long Tick, SavedUtcTicks, ReplayBytes;
            public NativeLobbyConfiguration Lobby;
            public PlayableProfileData Profile;
            public AiProfileData Ai;
        }

        internal sealed class Slot
        {
            internal Guid Id;
            internal Header Metadata;
            internal bool CanLoad => Metadata != null && (Metadata.Format is 1 or Version) &&
                Metadata.WorldFormat == PlayableWorldState.CurrentVersion && Metadata.Kind == "local-match";
        }

        internal sealed class LoadedSave : IDisposable
        {
            internal readonly Header Metadata;
            internal readonly byte[] World;
            private FileStream replayPrefix;

            internal LoadedSave(Header metadata, byte[] world, FileStream replayPrefix)
            {
                Metadata = metadata;
                World = world;
                this.replayPrefix = replayPrefix;
            }

            internal FileStream TakeReplayPrefix()
            {
                var prefix = replayPrefix;
                replayPrefix = null;
                return prefix;
            }

            public void Dispose() => TakeReplayPrefix()?.Dispose();
        }

        internal LocalMatchSaveLibrary(string directory) => this.directory = directory;

        internal Slot[] List()
        {
            if (!Directory.Exists(directory)) return Array.Empty<Slot>();
            return Directory.EnumerateFiles(directory, "*" + Extension)
                .Select(file => Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id) ? ReadSlot(id) : null)
                .Where(slot => slot != null)
                .OrderByDescending(slot => slot.Metadata?.SavedUtcTicks ?? 0)
                .ThenBy(slot => slot.Id).ToArray();
        }

        private Slot ReadSlot(Guid id)
        {
            var slot = new Slot { Id = id };
            try
            {
                using var stream = File.OpenRead(PathFor(id));
                using var reader = new BinaryReader(stream, Encoding.UTF8);
                slot.Metadata = ReadHeader(reader);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                // A failed slot remains visible and does not hide the rest of the library.
            }
            return slot;
        }

        internal LoadedSave Load(Guid id, string replaySpoolDirectory = null)
        {
            using var stream = File.OpenRead(PathFor(id));
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            var header = ReadHeader(reader);
            if (!(new Slot { Metadata = header }).CanLoad)
                throw new InvalidDataException("Unsupported save format.");
            var world = reader.ReadBytes(header.Format == 1
                ? checked((int)(stream.Length - stream.Position)) : header.WorldBytes);
            if (!string.Equals(header.PayloadHash, Hash(world), StringComparison.Ordinal))
                throw new InvalidDataException("Save data checksum mismatch.");
            if (header.Format == 1 || replaySpoolDirectory == null) return new LoadedSave(header, world, null);

            var replay = ReplayFiles.Spool(replaySpoolDirectory);
            try
            {
                stream.CopyTo(replay);
                if (replay.Length != header.ReplayBytes || !string.Equals(header.ReplayHash, Hash(replay), StringComparison.Ordinal))
                    throw new InvalidDataException("Save replay checksum mismatch.");
                ValidateReplayBoundary(replay, header.Tick);
                return new LoadedSave(header, world, replay);
            }
            catch
            {
                replay.Dispose();
                throw;
            }
        }

        internal void Save(Guid? replace, Header metadata, byte[] world, Stream replay)
        {
            if (world == null || world.Length == 0) throw new InvalidDataException("Empty world state.");
            using (var state = PlayableWorldState.Decode(world))
            {
                if (state.Version != PlayableWorldState.CurrentVersion || state.Seed != metadata.Lobby.ExplicitSeed)
                    throw new InvalidDataException("Unexpected world version or seed.");
                metadata.WorldFormat = state.Version;
                metadata.Tick = state.Tick;
            }
            ValidateReplayBoundary(replay, metadata.Tick);
            metadata.WorldBytes = world.Length;
            metadata.ReplayBytes = replay.Length;
            metadata.ReplayHash = Hash(replay);
            metadata.SavedUtcTicks = DateTime.UtcNow.Ticks;
            metadata.Kind = "local-match";
            metadata.Format = Version;
            metadata.PayloadHash = Hash(world);
            var header = Encoding.UTF8.GetBytes(JsonUtility.ToJson(metadata));
            if (header.Length > MaximumHeaderBytes) throw new InvalidDataException("Save header is too large.");

            Directory.CreateDirectory(directory);
            string destination = PathFor(replace ?? Guid.NewGuid());
            string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(stream, Encoding.UTF8))
                {
                    writer.Write(header.Length);
                    writer.Write(header);
                    writer.Write(world);
                    writer.Flush();
                    replay.CopyTo(stream);
                    stream.Flush(flushToDisk: true);
                }
                if (replace.HasValue) File.Replace(temporary, destination, null);
                else File.Move(temporary, destination);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static Header ReadHeader(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (length <= 0 || length > MaximumHeaderBytes || length >= remaining)
                throw new InvalidDataException("Invalid save header length.");
            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new InvalidDataException("Incomplete save header.");
            var header = JsonUtility.FromJson<Header>(Encoding.UTF8.GetString(bytes));
            if (header == null || header.Tick < 0 || header.SavedUtcTicks <= 0 || header.SavedUtcTicks > DateTime.MaxValue.Ticks ||
                string.IsNullOrEmpty(header.MapName) || header.Lobby?.Participants == null ||
                header.Lobby.Participants.Any(seat => seat == null) ||
                header.Lobby.NetworkRoom || header.Lobby.Participants.Count(seat => seat.Human) != 1 ||
                header.Profile == null || header.Ai == null)
                throw new InvalidDataException("Invalid save metadata.");
            long payload = remaining - length;
            if (header.Format == 1 && payload > WorldWire.MaxBytes ||
                header.Format == Version && (header.WorldBytes <= 0 || header.WorldBytes > WorldWire.MaxBytes ||
                    header.ReplayBytes <= 0 || payload - header.WorldBytes != header.ReplayBytes))
                throw new InvalidDataException("Invalid save section lengths.");
            return header;
        }

        private static void ValidateReplayBoundary(Stream replay, long tick)
        {
            if (replay == null) throw new InvalidDataException("Save has no replay prefix.");
            replay.Position = 0;
            using var timeline = new MatchReplayTimeline(replay);
            if (timeline.Count == 0 || timeline.LastTick != tick)
                throw new InvalidDataException("Replay does not end at the save tick.");
            replay.Position = 0;
        }

        private static string Hash(Stream stream)
        {
            using var hash = SHA256.Create();
            stream.Position = 0;
            var digest = hash.ComputeHash(stream);
            stream.Position = 0;
            return Convert.ToBase64String(digest);
        }

        private static string Hash(byte[] bytes)
        {
            using var hash = SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(bytes));
        }

        private string PathFor(Guid id) => Path.Combine(directory, id.ToString("N") + Extension);
    }
}
