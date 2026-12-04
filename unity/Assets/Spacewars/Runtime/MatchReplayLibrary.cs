using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed class MatchReplayLibrary
    {
        private const int Version = 1;
        private const int MaxTitleLength = 100;
        private readonly string directory;
        private readonly string indexPath;
        private readonly object gate = new object();

        internal sealed class Participant
        {
            public string Name;
            public int Team, Color, Handicap, Difficulty;
            public string Id;
            public OfflineControl Control;
        }

        internal sealed class Recording
        {
            public Guid Id;
            public DateTimeOffset StartedAt;
            public string MapId, MapRevision, MapName;
            public Participant[] Players;
            public long LastTick;
            public long? CutoffTick;
            public bool LeftEarly, Interrupted, LiveStatistics;
            public string ProfileLabel, MatchMapIdentity;
            public PlayableProfileData Balance;
            public bool Domination;
            internal Recording Through(long recordedTick, long requestedTick, bool live = false)
            {
                long exactTick = live ? requestedTick : Math.Min(requestedTick, CutoffTick ?? LastTick);
                if (!live && exactTick == (CutoffTick ?? LastTick) && recordedTick == LastTick) return this;
                var copy = (Recording)MemberwiseClone();
                copy.CutoffTick = exactTick;
                copy.LastTick = recordedTick;
                copy.LeftEarly = true;
                copy.Statistics = Statistics?.Through(exactTick);
                return copy;
            }

            public LanMatchResult Statistics;
        }

        internal sealed class Entry
        {
            public Recording Match;
            public string Title;
            public bool Saved;
        }

        private sealed class Index
        {
            public int Format = Version;
            public Guid? Last;
            public List<Entry> Entries = new List<Entry>();
        }

        internal string StorageDirectory => directory;

        internal MatchReplayLibrary(string directory)
        {
            this.directory = directory ?? throw new ArgumentNullException(nameof(directory));
            indexPath = Path.Combine(directory, "library.json");
        }

        internal (Entry[] Entries, Guid? Last) Read()
        {
            lock (gate)
            {
                var index = ReadIndex();
                return (index.Entries.OrderByDescending(row => row.Match.StartedAt)
                    .ThenByDescending(row => row.Match.Id == index.Last)
                    .ThenBy(row => row.Match.Id).ToArray(), index.Last);
            }
        }

        internal void Import(Recording match, Stream recording, bool keep = false)
        {
            if (match == null || match.Id == Guid.Empty || match.Players == null || match.Players.Length < 2 ||
                match.Players.Length > 8 || match.Players.Any(player => player == null || player.Team < 1) ||
                string.IsNullOrWhiteSpace(match.MapName))
                throw new ArgumentException("Invalid match replay metadata.", nameof(match));

            lock (gate)
            {
                var index = ReadIndex();
                if (index.Entries.Any(entry => entry.Match.Id == match.Id)) return;
                var previous = index.Last.HasValue
                    ? index.Entries.Find(row => row.Match.Id == index.Last.Value)
                    : null;
                bool newer = previous == null || match.StartedAt >= previous.Match.StartedAt;
                if (!newer && !keep) return;
                Directory.CreateDirectory(directory);
                string timeline = TimelinePath(match.Id);
                string temporary = timeline + ".new";
                try
                {
                    using (var file = new FileStream(temporary, FileMode.Create, FileAccess.ReadWrite))
                    {
                        recording.CopyTo(file);
                        file.Position = 0;
                        using var reader = new MatchReplayTimeline(file);
                        if (reader.Count == 0 || reader.LastTick != match.LastTick)
                            throw new InvalidDataException("Replay duration differs from the timeline.");
                        file.Flush();
                    }
                    ReplaceFile(temporary, timeline);

                    if (newer) index.Last = match.Id;
                    index.Entries.Add(new Entry { Match = match, Title = DefaultTitle(match), Saved = keep });
                    bool replace = newer && previous != null && !previous.Saved;
                    if (replace) index.Entries.Remove(previous);
                    WriteIndex(index);
                    if (replace) DeleteTimeline(previous.Match.Id);
                }
                finally
                {
                    File.Delete(temporary);
                }
            }
        }

        internal void RemoveAutomaticBefore(DateTimeOffset latest)
        {
            lock (gate)
            {
                var index = ReadIndex();
                var last = index.Entries.Find(row => row.Match.Id == index.Last);
                if (last == null || last.Saved || last.Match.StartedAt >= latest) return;
                index.Last = null;
                index.Entries.Remove(last);
                WriteIndex(index);
                DeleteTimeline(last.Match.Id);
            }
        }

        internal bool Save(Guid id) => Update(id, null);

        internal bool Rename(Guid id, string title)
        {
            title = ValidTitle(title);
            return title != null && Update(id, title);
        }

        internal static string ValidTitle(string title)
        {
            title = title?.Trim();
            return string.IsNullOrEmpty(title) || title.Length > MaxTitleLength || title.Any(char.IsControl) ? null : title;
        }

        private bool Update(Guid id, string title)
        {
            lock (gate)
            {
                var index = ReadIndex();
                var entry = index.Entries.Find(row => row.Match.Id == id);
                if (entry == null) return false;
                entry.Saved = true;
                if (title != null) entry.Title = title;
                WriteIndex(index);
                return true;
            }
        }

        internal bool Delete(Guid id)
        {
            lock (gate)
            {
                var index = ReadIndex();
                if (index.Entries.RemoveAll(row => row.Match.Id == id) == 0) return false;
                if (index.Last == id) index.Last = null;
                WriteIndex(index);
                DeleteTimeline(id);
                return true;
            }
        }

        internal Stream Open(Guid id)
        {
            lock (gate)
            {
                if (!ReadIndex().Entries.Any(row => row.Match.Id == id))
                    throw new FileNotFoundException("Replay is no longer in the library.");
                return new FileStream(TimelinePath(id), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            }
        }

        internal Recording CopyMatch(Guid id, long lastVisibleTick, Stream destination)
        {
            if (lastVisibleTick < 0) throw new ArgumentOutOfRangeException(nameof(lastVisibleTick));
            Recording match;
            Stream source;
            lock (gate)
            {
                var entry = ReadIndex().Entries.Find(row => row.Match.Id == id);
                if (entry == null) throw new FileNotFoundException("Replay is no longer in the library.");
                match = entry.Match;
                source = new FileStream(TimelinePath(id), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            }

            using (source)
            {
                using var timeline = new MatchReplayTimeline(source);
                long actualTick = timeline.CopyThrough(destination, lastVisibleTick);
                return match.Through(actualTick, lastVisibleTick);
            }
        }

        internal static string DefaultTitle(Recording match)
        {
            var teamSizes = match.Players.GroupBy(player => player.Team)
                .OrderBy(team => team.Key).Select(team => team.Count());
            return $"{match.MapName} — {string.Join("×", teamSizes)}";
        }

        private string TimelinePath(Guid id) => Path.Combine(directory, id.ToString("N") + ".swr");

        private Index ReadIndex()
        {
            if (!File.Exists(indexPath)) return new Index();
            var index = ReplayMetadata.DecodeLibrary<Index>(File.ReadAllBytes(indexPath));
            if (index?.Format != Version || index.Entries == null)
                throw new InvalidDataException("Unsupported replay library index.");
            return index;
        }

        private void WriteIndex(Index index) => ReplayFiles.Write(indexPath, ReplayMetadata.EncodeLibrary(index));

        private static void ReplaceFile(string temporary, string target)
        {
            if (File.Exists(target)) File.Replace(temporary, target, null);
            else File.Move(temporary, target);
        }

        private void DeleteTimeline(Guid id)
        {
            try { File.Delete(TimelinePath(id)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
