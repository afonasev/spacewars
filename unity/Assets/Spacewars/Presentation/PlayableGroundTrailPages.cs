using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableWorld
    {
        // Dense histories share vertex arrays across neighboring journal entries.
        // Fixed-size pages can be reclaimed as the sliding history expires.
        private sealed class TrailPage
        {
            internal readonly TrailGeometry Geometry = new TrailGeometry();
            internal int Entries, Live;
        }

        private sealed class PagedTrail
        {
            internal TrailPage Page;
            internal int First, End, SoftContacts;
            internal long Epoch;
            internal TrailSightBounds Sight;
        }

        private readonly struct TrailSightBounds
        {
            internal readonly NavPoint Min, Max;
            internal readonly bool Finite;

            internal TrailSightBounds(Vector2 min, Vector2 max, bool finite)
            {
                Min = new NavPoint(min.x, min.y);
                Max = new NavPoint(max.x, max.y);
                Finite = finite;
            }
        }

        private const int TrailEntriesPerPage = 128;
        // Dense views can exceed both the individual-buffer cache and the old
        // 32K paged budget. Keep their static contacts in shared arrays, with
        // 128K retained quads total across both caches per world.
        private const int TrailPagedQuadLimit = 3 * TrailGeometryQuadLimit;
        private readonly Dictionary<PlayableGroundTrail, PagedTrail> pagedTrails = new();
        private TrailPage openTrailPage;
        private int pagedQuads, pagedEntries, trailVisionSource;

        private bool TryAddPagedTrail(PlayableGroundTrail sample, PlayableSnapshot view, long potentialQuads)
        {
            // Reserve against the existing journal and geometry ceilings before
            // tessellating. Oversized segments still use the exact streaming path.
            if (pagedEntries >= GroundTrailJournal.Capacity || potentialQuads > TrailPagedQuadLimit - pagedQuads)
                return false;
            if (openTrailPage == null || openTrailPage.Entries == TrailEntriesPerPage)
                openTrailPage = new TrailPage();
            var page = openTrailPage;
            int first = page.Geometry.Centers.Count;
            int previousSoftContacts = page.Geometry.SoftContacts;
            BuildTrail(sample, view, page.Geometry);
            int end = page.Geometry.Centers.Count;
            int softContacts = page.Geometry.SoftContacts - previousSoftContacts;
            var min = Vector2.positiveInfinity;
            var max = Vector2.negativeInfinity;
            bool finite = true;
            for (int i = first * 4; i < end * 4; i++)
            {
                var vertex = page.Geometry.PadPoints[i];
                var xz = new Vector2(vertex.x, vertex.z);
                min = Vector2.Min(min, xz);
                max = Vector2.Max(max, xz);
                finite &= FiniteTrailPoint(vertex);
            }
            // A page can contain positions of many vehicles. Test fog against
            // the individual sample that will actually be drawn.
            var sight = new TrailSightBounds(min, max, finite);
            pagedQuads += end - first;
            pagedEntries++;
            page.Entries++;
            page.Live++;
            pagedTrails.Add(sample, new PagedTrail { Page = page, First = first, End = end,
                SoftContacts = softContacts, Epoch = trailGeometryEpoch, Sight = sight });
            DrawTrailRange(page.Geometry, first, end, softContacts, view, sight);
            return true;
        }

        private void RetireTrailPages()
        {
            trailGeometryRetired.Clear();
            foreach (var pair in pagedTrails)
                if (pair.Value.Epoch != trailGeometryEpoch) trailGeometryRetired.Add(pair.Key);
            foreach (var sample in trailGeometryRetired)
            {
                var page = pagedTrails[sample].Page;
                pagedTrails.Remove(sample);
                if (--page.Live != 0) continue;
                pagedQuads -= page.Geometry.Centers.Count;
                pagedEntries -= page.Entries;
                if (openTrailPage == page) openTrailPage = null;
            }
        }

        private void ClearTrailPages()
        {
            pagedTrails.Clear();
            openTrailPage = null;
            pagedEntries = pagedQuads = 0;
        }
    }
}
