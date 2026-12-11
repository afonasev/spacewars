using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Simulation;
using ReplayFrame = Spacewars.Runtime.MatchReplayTimeline.MatchReplayFrame;

namespace Spacewars.Runtime
{
    // One immutable, already visibility-filtered baseline per seat. Runs index only this
    // seat's previous observations. No world IDs or hidden trail samples cross the wire.
    internal sealed class LanFrameBaseline
    {
        internal readonly LanOwnerFrame Frame;
        internal readonly Dictionary<PlayableGroundTrail, int> TrailIndices;

        internal LanFrameBaseline(LanOwnerFrame frame)
        {
            Frame = frame;
            TrailIndices = new Dictionary<PlayableGroundTrail, int>(frame.GroundTrails.Length);
            for (int i = 0; i < frame.GroundTrails.Length; i++)
                TrailIndices.Add(frame.GroundTrails[i], i);
        }
    }

    internal sealed class LanFrameDelta
    {
        public long? BaseSequence;
        public int[] Runs;
        // A live row can reference the exact static layout already carried by this view.
        public int[] SiteLayouts;
        public byte[] NewTrails, Discovery;

        internal static LanOwnerFrame Encode(LanOwnerFrame full, LanFrameBaseline baseline)
        {
            var wire = full.CopyForWire();
            var previous = baseline?.Frame;
            var delta = new LanFrameDelta { BaseSequence = previous?.Sequence };
            wire.Delta = delta;
            wire.GroundTrails = null;
            var runs = new List<int>();
            var additions = new List<PlayableGroundTrail>();
            // Pairs are (offset, length). A negative offset consumes the next new rows.
            foreach (var trail in full.GroundTrails)
            {
                int offset = -1;
                if (baseline == null || !baseline.TrailIndices.TryGetValue(trail, out offset))
                {
                    offset = -1;
                    additions.Add(trail);
                }
                int n = runs.Count;
                if (n > 0 && (offset < 0 ? runs[n-2] < 0 :
                    runs[n-2] >= 0 && runs[n-2] + runs[n-1] == offset))
                    runs[n-1]++;
                else
                {
                    runs.Add(offset);
                    runs.Add(1);
                }
            }
            delta.Runs = runs.ToArray();
            delta.NewTrails = ReplayFrame.PackTrails(additions);
            wire.Vision = full.Vision.CopyForWire();
            if (previous == null || !full.Vision.Discovered.SequenceEqual(previous.Vision.Discovered))
                delta.Discovery = ReplayFrame.PackDiscovery(full.Vision.Discovered);
            wire.Vision.Discovered = null;
            if (full.Sites?.Length > 0)
            {
                var layouts = full.PublicSites.Concat(full.DiscoveredSites).ToArray();
                var indices = full.Sites.Select(row => Array.IndexOf(layouts, row.Site)).ToArray();
                if (indices.Any(index => index >= 0))
                {
                    delta.SiteLayouts = indices;
                    wire.Sites = full.Sites.Select((row, i) => indices[i] < 0 ? row : row.WithLayout(null)).ToArray();
                }
            }
            if (previous != null)
            {
                if (full.Vision.Coverage.AsSpan().SequenceEqual(previous.Vision.Coverage)) wire.Vision.Coverage = null;
                if (full.PublicSites.SequenceEqual(previous.PublicSites)) wire.PublicSites = null;
                if (full.DiscoveredSites.SequenceEqual(previous.DiscoveredSites)) wire.DiscoveredSites = null;
            }
            return wire;
        }

        internal void Restore(LanOwnerFrame frame, LanOwnerFrame baseline)
        {
            if (BaseSequence.HasValue && (baseline == null || BaseSequence != baseline.Sequence ||
                baseline.OwnerId != frame.OwnerId || baseline.Generation != frame.Generation))
                throw new InvalidDataException("Missing seat baseline.");
            if (!BaseSequence.HasValue) baseline = null;
            if (Runs == null || Runs.Length % 2 != 0 || NewTrails == null || frame.Vision == null)
                throw new InvalidDataException("Incomplete frame delta.");
            var additions = ReplayFrame.UnpackTrails(NewTrails, frame.Tick);
            long count = 0;
            for (int i = 1; i < Runs.Length; i += 2)
            {
                if (Runs[i] <= 0 || (count += Runs[i]) > GroundTrailJournal.Capacity)
                    throw new InvalidDataException("Invalid trail run.");
            }
            var restored = new PlayableGroundTrail[(int)count];
            int added = 0, dest = 0;
            for (int i = 0; i < Runs.Length; i += 2)
            {
                int index = Runs[i], length = Runs[i+1];
                var source = index == -1 ? additions : baseline?.GroundTrails;
                if (index == -1) { index = added; added += length; }
                if (source == null || index < 0 || index > source.Length - length)
                    throw new InvalidDataException("Invalid trail offset.");
                Array.Copy(source, index, restored, dest, length);
                dest += length;
            }
            if (added != additions.Length) throw new InvalidDataException("Unused trail rows.");
            frame.GroundTrails = restored;
            frame.Vision.Discovered = Discovery != null ? ReplayFrame.UnpackDiscovery(Discovery) :
                baseline?.Vision.Discovered ?? throw new InvalidDataException("Missing discovery.");
            frame.Vision.Coverage ??= baseline?.Vision.Coverage ?? throw new InvalidDataException("Missing coverage.");
            frame.PublicSites ??= baseline?.PublicSites ?? throw new InvalidDataException("Missing sites.");
            frame.DiscoveredSites ??= baseline?.DiscoveredSites ?? throw new InvalidDataException("Missing discovered sites.");
            if (SiteLayouts != null)
            {
                if (frame.Sites == null || frame.Sites.Length != SiteLayouts.Length)
                    throw new InvalidDataException("Invalid site layout count.");
                var layouts = frame.PublicSites.Concat(frame.DiscoveredSites).ToArray();
                for (int i = 0; i < frame.Sites.Length; i++)
                {
                    int layout = SiteLayouts[i];
                    var row = frame.Sites[i];
                    if (row == null || layout < -1 || layout >= layouts.Length || (layout < 0) != (row.Site != null))
                        throw new InvalidDataException("Invalid site layout reference.");
                    if (layout >= 0) frame.Sites[i] = row.WithLayout(layouts[layout]);
                }
            }
            frame.Delta = null;
        }
    }
}
