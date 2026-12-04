using System;
using System.Collections.Generic;
using System.Linq;
namespace Spacewars.Simulation
{
    // Anonymous ground impressions: no owner, entity ID, destination or hidden route.
    public sealed class PlayableGroundTrail
    {
        public const int DefaultLifetimeSeconds=60;
        public const int DefaultLifetimeTicks=DefaultLifetimeSeconds*30;
        public NavPoint From{get;} public NavPoint To{get;}
        public double Heading{get;} public double Distance{get;} public long Tick{get;}
        public PlayableEntityKind Kind{get;}
        // Transient anonymous source association for coherent presentation. Never
        // an entity/owner id, never part of public sample values or saved state.
        internal readonly long Source;
        public PlayableGroundTrail(NavPoint from,NavPoint to,double heading,double distance,long tick,PlayableEntityKind kind)
        {From=from;To=to;Heading=heading;Distance=distance;Tick=tick;Kind=kind;}
        internal PlayableGroundTrail(NavPoint from,NavPoint to,double heading,double distance,long tick,PlayableEntityKind kind,long source):this(from,to,heading,distance,tick,kind){Source=source;}
    }
    public sealed class GroundTrailJournal
    {
        // Defensive storage ceiling, not a gameplay/art control. Supports >430 moving
        // vehicles at ten samples/s for the full lifetime; normal roster bounds are lower.
        public const int Capacity=262144;
        readonly Queue<PlayableGroundTrail> samples=new Queue<PlayableGroundTrail>();
        sealed class Cursor{public NavPoint Position;public double Distance;public long Tick,Source;public bool WasMoving;}
        readonly Dictionary<int,Cursor> cursors=new Dictionary<int,Cursor>();
        long nextSource;
        private PlayableGroundTrail[] detachedHistory;
        sealed class SourceComparer:IEqualityComparer<PlayableGroundTrail>
        {
            public bool Equals(PlayableGroundTrail a,PlayableGroundTrail b)=>ReferenceEquals(a,b)||a!=null&&b!=null&&a.Source!=0&&a.Source==b.Source;
            public int GetHashCode(PlayableGroundTrail sample)=>sample.Source==0?System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(sample):sample.Source.GetHashCode();
        }
        // Methods/comparer expose no numeric source tag in serialised snapshots.
        public static IEqualityComparer<PlayableGroundTrail> BySource{get;}=new SourceComparer();
        public static bool HasSource(PlayableGroundTrail sample)=>sample!=null&&sample.Source!=0;
        public int Count=>samples.Count;
        public void Expire(long tick,int lifetimeTicks=PlayableGroundTrail.DefaultLifetimeTicks){if(lifetimeTicks<1)throw new ArgumentOutOfRangeException(nameof(lifetimeTicks));while(samples.Count>0&&tick-samples.Peek().Tick>=lifetimeTicks){samples.Dequeue();detachedHistory=null;}}
        public void Observe(int id,PlayableEntityKind kind,NavPoint from,NavPoint to,double heading,long tick)
        {
            if(!cursors.TryGetValue(id,out var c))cursors[id]=c=new Cursor{Position=from,Tick=tick-1,Source=++nextSource};
            double dx=to.X-c.Position.X,dz=to.Z-c.Position.Z,length=Math.Sqrt(dx*dx+dz*dz);
            // First displacement is immediate; steady motion is sampled at 10 Hz.
            // A final stopped sample closes any remaining distance.
            bool stopped=from.Equals(to),starting=!stopped&&!c.WasMoving;
            c.WasMoving=!stopped;
            if(!starting&&tick-c.Tick<3&&!stopped)return;
            if(length>1e-7&&length<10){detachedHistory=null;samples.Enqueue(new PlayableGroundTrail(c.Position,to,heading,c.Distance,tick,kind,c.Source));c.Distance+=length;}
            c.Position=to;c.Tick=tick;
            while(samples.Count>Capacity)samples.Dequeue();
        }
        public void RemoveMissing(ISet<int> alive){foreach(var id in cursors.Keys.Where(id=>!alive.Contains(id)).ToArray())cursors.Remove(id);}
#if UNITY_INCLUDE_TESTS
        [ThreadStatic] internal static bool DisableEndpointReuseForTests;
        [ThreadStatic] internal static long VisibilityQueriesForTests;
#endif
        private static bool VisiblePoint(TeamVisionSnapshot vision,NavPoint point)
        {
#if UNITY_INCLUDE_TESTS
            VisibilityQueriesForTests++;
#endif
            return vision.IsVisible(point);
        }
        // Detached by the authority. Only immutable frame consumers may share this array.
        internal PlayableGroundTrail[] CaptureHistory(long tick, int lifetimeTicks)
        {
            Expire(tick, lifetimeTicks);
            return detachedHistory ??= samples.ToArray();
        }

        public PlayableGroundTrail[] Visible(long tick,TeamVisionSnapshot vision=null,int lifetimeTicks=PlayableGroundTrail.DefaultLifetimeTicks)
        {
            Expire(tick,lifetimeTicks);
            return vision == null ? samples.ToArray() : FilterVisible(samples, vision);
        }

        internal static PlayableGroundTrail[] FilterVisible(IEnumerable<PlayableGroundTrail> samples, TeamVisionSnapshot vision)
        {
            if (vision == null) throw new ArgumentNullException(nameof(vision));
            // Endpoints + midpoint prevent disclosing an invisible segment. Pixel fog also
            // clips contact-strip edges in the renderer, separately for every local view.
#if UNITY_INCLUDE_TESTS
            if(DisableEndpointReuseForTests)return samples.Where(s=>VisiblePoint(vision,s.From)&&VisiblePoint(vision,s.To)&&VisiblePoint(vision,new NavPoint((s.From.X+s.To.X)*.5,(s.From.Z+s.To.Z)*.5))).ToArray();
#endif
            // A source's adjacent segments commonly share an exact endpoint.
            // Cache only within this call and immutable vision; anonymous source
            // identity alone never authorizes reuse at a different position.
            if (samples is IReadOnlyCollection<PlayableGroundTrail> rows && rows.Count >= 256) vision.PrepareBulkVisibility();
            int lastSource=-1;
            bool Visible(NavPoint point){
#if UNITY_INCLUDE_TESTS
                VisibilityQueriesForTests++;
#endif
                return vision.IsVisible(point,ref lastSource);
            }
            var endpoints=new Dictionary<long,(NavPoint Point,bool Visible)>();
            var result=new List<PlayableGroundTrail>();
            foreach(var s in samples){
                bool from=s.Source!=0&&endpoints.TryGetValue(s.Source,out var prior)&&prior.Point.Equals(s.From)?prior.Visible:Visible(s.From);
                if(!from)continue;
                bool to=Visible(s.To);if(s.Source!=0)endpoints[s.Source]=(s.To,to);
                if(to&&Visible(new NavPoint((s.From.X+s.To.X)*.5,(s.From.Z+s.To.Z)*.5)))result.Add(s);
            }
            return result.ToArray();
        }
    }
}
