using System;
using System.Collections.Generic;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    // Bit 0 is the public overview; the remaining bits are the recorded owner views.
    // Pool identical rows without copying hidden launch, marker or endpoint fields between seats.
    internal sealed class ReplayCombatSample
    {
        public long Tick;
        public Rows<PlayableProjectileSnapshot> Shots;
        public Rows<PlayableImpactSnapshot> Impacts;
        public Rows<PlayableSoundEvent> Sounds;

        internal sealed class Rows<T>
        {
            public T[] Values;
            public int[] Views;

            internal void Select(int mask, List<T> result)
            {
                for (int i = 0; i < Values.Length; i++)
                    if ((Views[i] & mask) != 0) result.Add(Values[i]);
            }
        }

        private sealed class Pool<TKey,T>
        {
            private readonly Dictionary<TKey,int> index = new Dictionary<TKey,int>();
            private readonly List<T> values = new List<T>();
            private readonly List<int> views = new List<int>();

            internal void Add(TKey key, T value, int mask)
            {
                if (index.TryGetValue(key, out int i)) views[i] |= mask;
                else
                {
                    index.Add(key, values.Count);
                    values.Add(value);
                    views.Add(mask);
                }
            }

            internal Rows<T> Finish() => values.Count == 0 ? null :
                new Rows<T> { Values = values.ToArray(), Views = views.ToArray() };
        }

        internal static ReplayCombatSample Capture(long tick, PlayableProjectileSnapshot[] overview,
            PlayableImpactSnapshot[] impacts, PlayableSoundEvent[] sounds, PlayableSnapshot[] players)
        {
            var shots = new Pool<(int, int, int, bool, bool, bool), PlayableProjectileSnapshot>();
            var hits = new Pool<(int, int), PlayableImpactSnapshot>();
            var events = new Pool<(long, int?), PlayableSoundEvent>();
            void Add(int mask, IReadOnlyList<PlayableProjectileSnapshot> projectiles,
                IReadOnlyList<PlayableImpactSnapshot> blasts, IReadOnlyList<PlayableSoundEvent> observed)
            {
                foreach (var p in projectiles)
                    shots.Add((p.Id, p.OwnerId, p.TargetId, p.Visible, p.Marker != null, p.Launch != null), p, mask);
                foreach (var hit in blasts) hits.Add((hit.Id, hit.VisibleMask), hit, mask);
                foreach (var e in observed)
                    if (e.Tick == tick) events.Add((e.Id, e.ShkvalDamagedUnits), e, mask);
            }

            Add(1, overview, impacts, sounds);
            for (int i = 0; i < players.Length; i++)
                Add(2 << i, players[i].Projectiles, players[i].Impacts, players[i].Sounds);
            return new ReplayCombatSample { Tick = tick, Shots = shots.Finish(), Impacts = hits.Finish(), Sounds = events.Finish() };
        }
    }
}
