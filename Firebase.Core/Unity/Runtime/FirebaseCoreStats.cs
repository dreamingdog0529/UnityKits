using System;

namespace UnityKits.Firebase.Core
{
    public readonly struct FirebaseCoreStats : IEquatable<FirebaseCoreStats>
    {
        public FirebaseCoreStats(
            FirebaseInitState state,
            int totalRuns,
            int totalDependencyCheckAttempts,
            int dedupHits,
            int cacheHits,
            int totalFailures,
            FirebaseInitResult? lastResult
        )
        {
            State = state;
            TotalRuns = totalRuns;
            TotalDependencyCheckAttempts = totalDependencyCheckAttempts;
            DedupHits = dedupHits;
            CacheHits = cacheHits;
            TotalFailures = totalFailures;
            LastResult = lastResult;
        }

        public FirebaseInitState State { get; }

        public bool IsReady => State == FirebaseInitState.Ready;

        public int TotalRuns { get; }

        public int TotalDependencyCheckAttempts { get; }

        public int DedupHits { get; }

        public int CacheHits { get; }

        public int TotalFailures { get; }

        public FirebaseInitResult? LastResult { get; }

        public bool Equals(FirebaseCoreStats other) =>
            State == other.State
            && TotalRuns == other.TotalRuns
            && TotalDependencyCheckAttempts == other.TotalDependencyCheckAttempts
            && DedupHits == other.DedupHits
            && CacheHits == other.CacheHits
            && TotalFailures == other.TotalFailures
            && Nullable.Equals(LastResult, other.LastResult);

        public override bool Equals(object? obj) => obj is FirebaseCoreStats other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(
                State,
                TotalRuns,
                TotalDependencyCheckAttempts,
                DedupHits,
                CacheHits,
                TotalFailures,
                LastResult
            );

        public static bool operator ==(FirebaseCoreStats left, FirebaseCoreStats right) => left.Equals(right);

        public static bool operator !=(FirebaseCoreStats left, FirebaseCoreStats right) => !left.Equals(right);
    }
}
