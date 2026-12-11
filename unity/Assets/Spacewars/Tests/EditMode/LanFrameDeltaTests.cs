using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class LanFrameDeltaTests
    {
        private static PlayableGroundTrail Trail(int tick) => new PlayableGroundTrail(new NavPoint(tick, 0),
            new NavPoint(tick + .5, 0), 0, tick, tick, PlayableEntityKind.Tank);

        private static LanOwnerFrame Frame(int tick, params PlayableGroundTrail[] trails) => new LanOwnerFrame
        {
            OwnerId = "player-1", Generation = 7, Tick = tick, Sequence = tick,
            GroundTrails = trails, Vision = new LanVisionFrame { Coverage = new byte[] {1,2}, Discovered = new long[] {5,6,7} },
            PublicSites = Array.Empty<TerritorySite>(), DiscoveredSites = Array.Empty<TerritorySite>()
        };

        private static LanOwnerFrame RoundTrip(LanOwnerFrame current, LanFrameBaseline source, LanOwnerFrame received)
        {
            var wire = LanFrameDelta.Encode(current, source);
            var copy = LanPacket.Decode<LanOwnerFrame>(LanPacket.Encode(LanMessage.Frame, wire, true));
            copy.Delta.Restore(copy, received);
            return copy;
        }

        [Test]
        public void SkippedFrameAndChangingVisibilityReuseOnlyMatchingSeatRows()
        {
            var originals = Enumerable.Range(1,5).Select(Trail).ToArray();
            var first = Frame(5, originals);
            var baseline = new LanFrameBaseline(first);
            var guest = RoundTrip(first, null, null);
            var next = Frame(9, originals[1], originals[2], originals[4], Trail(8));
            var delta = LanFrameDelta.Encode(next, baseline);
            CollectionAssert.AreEqual(new[]{1,2,4,1,-1,1},delta.Delta.Runs);
            Assert.AreEqual(24,delta.Delta.NewTrails.Length);
            Assert.IsNull(delta.PublicSites);
            Assert.IsNull(delta.Vision.Coverage);
            var restored = RoundTrip(next, baseline, guest);
            Assert.AreSame(guest.GroundTrails[1],restored.GroundTrails[0]);
            Assert.AreSame(guest.GroundTrails[4],restored.GroundTrails[2]);
            CollectionAssert.AreEqual(new long[]{2,3,5,8},restored.GroundTrails.Select(row=>row.Tick));
            Assert.AreSame(guest.Vision.Discovered,restored.Vision.Discovered);
            Assert.Throws<InvalidDataException>(()=>RoundTrip(next,baseline,null));
            guest.OwnerId="foundry-2";
            Assert.Throws<InvalidDataException>(()=>RoundTrip(next,baseline,guest));
        }

        [Test]
        public void LiveSiteUsesTheAlreadyTransmittedLayoutAndKeepsCurrentMineState()
        {
            var site = new TerritorySite(1, PlayableBuildingKind.Mine, new NavPoint(2, 4), Array.Empty<TerritorySlot>());
            var full = Frame(4);
            full.PublicSites = new[] { site };
            full.Sites = new[] { new TerritorySiteSnapshot(site, null, PlayableOwner.Player, 1, false, 17, true,
                controlledSeconds: 2, mineReserve: 85, mineReserveCapacity: 100) };
            var wire = LanFrameDelta.Encode(full, null);
            Assert.IsNull(wire.Sites[0].Site);
            var received = RoundTrip(full, null, null);
            var row = received.Sites.Single();
            Assert.AreSame(received.PublicSites.Single(), row.Site);
            Assert.AreEqual(17, row.CenterId);
            Assert.AreEqual(85, row.MineReserve);
        }

        [Test]
        public void EmptyHistoryAndChangedFogReplaceTheBaseline()
        {
            var first=Frame(3,Trail(2));
            var guest=RoundTrip(first,null,null);
            var next=Frame(8);
            next.Vision.Coverage=Array.Empty<byte>();
            next.Vision.Discovered=Array.Empty<long>();
            var restored=RoundTrip(next,new LanFrameBaseline(first),guest);
            Assert.IsEmpty(restored.GroundTrails);
            Assert.IsEmpty(restored.Vision.Coverage);
            Assert.IsEmpty(restored.Vision.Discovered);
        }
    }
}
