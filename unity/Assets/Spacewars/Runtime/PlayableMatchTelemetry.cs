using System;
using System.Collections.Generic;
using System.Threading;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    public sealed partial class PlayableRuntime
    {
        Action<MatchResult, IReadOnlyList<MatchFact>, double, Exception> reportMatchTelemetry;
        Action discardMatchTelemetry;

        public static Action<Exception> TelemetryRuntimeFailure;

        public OfflineMatchConfiguration MatchConfiguration => offlineConfiguration;

        // The lobby attaches the observer before it unpauses the ordinary match.
        public void ObserveMatchTelemetry(
            Action<MatchResult, IReadOnlyList<MatchFact>, double, Exception> report, Action discard)
        {
            discardMatchTelemetry = discard;
            Volatile.Write(ref reportMatchTelemetry, report);
        }

        void ExcludeMatchTelemetry()
        {
            Interlocked.Exchange(ref reportMatchTelemetry, null);
            try { Interlocked.Exchange(ref discardMatchTelemetry, null)?.Invoke(); }
            catch { /* Observation cannot change the simulation. */ }
        }

        void PublishMatchResult()
        {
            var result = domain.Result;
            Volatile.Write(ref matchResult, result);
            if (result != null) CompleteMatchTelemetry(null);
        }

        void CompleteMatchTelemetry(Exception failure)
        {
            var callback = Interlocked.Exchange(ref reportMatchTelemetry, null);
            if (callback == null) return;
            Interlocked.Exchange(ref discardMatchTelemetry, null);
            var result = domain.Result;
            try
            {
                callback(result, result?.Facts ?? domain.ObservedMatchFacts,
                    result?.Duration ?? domain.ObservedMatchDuration, failure);
            }
            catch { /* Observation cannot change the simulation. */ }
        }
    }
}
