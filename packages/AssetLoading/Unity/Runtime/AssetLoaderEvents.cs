using System;

namespace UnityKits.AssetLoading
{
    /// <summary>
    /// <see cref="IAssetLoader"/> の稼働統計スナップショット。
    /// </summary>
    public readonly struct AssetLoaderStats : IEquatable<AssetLoaderStats>
    {
        public AssetLoaderStats(
            int loadedCount,
            int pendingCount,
            int totalLeaseCount,
            long totalLoads,
            long cacheHits,
            long dedupHits,
            long totalReleases,
            long totalFailures,
            long totalCancellations
        )
        {
            LoadedCount = loadedCount;
            PendingCount = pendingCount;
            TotalLeaseCount = totalLeaseCount;
            TotalLoads = totalLoads;
            CacheHits = cacheHits;
            DedupHits = dedupHits;
            TotalReleases = totalReleases;
            TotalFailures = totalFailures;
            TotalCancellations = totalCancellations;
        }

        public int LoadedCount { get; }

        public int PendingCount { get; }

        public int TotalLeaseCount { get; }

        public long TotalLoads { get; }

        public long CacheHits { get; }

        public long DedupHits { get; }

        public long TotalReleases { get; }

        public long TotalFailures { get; }

        public long TotalCancellations { get; }

        public bool Equals(AssetLoaderStats other)
        {
            return LoadedCount == other.LoadedCount
                && PendingCount == other.PendingCount
                && TotalLeaseCount == other.TotalLeaseCount
                && TotalLoads == other.TotalLoads
                && CacheHits == other.CacheHits
                && DedupHits == other.DedupHits
                && TotalReleases == other.TotalReleases
                && TotalFailures == other.TotalFailures
                && TotalCancellations == other.TotalCancellations;
        }

        public override bool Equals(object? obj)
        {
            return obj is AssetLoaderStats other && Equals(other);
        }

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(LoadedCount);
            hash.Add(PendingCount);
            hash.Add(TotalLeaseCount);
            hash.Add(TotalLoads);
            hash.Add(CacheHits);
            hash.Add(DedupHits);
            hash.Add(TotalReleases);
            hash.Add(TotalFailures);
            hash.Add(TotalCancellations);
            return hash.ToHashCode();
        }

        public static bool operator ==(AssetLoaderStats left, AssetLoaderStats right) => left.Equals(right);

        public static bool operator !=(AssetLoaderStats left, AssetLoaderStats right) => !left.Equals(right);
    }

    /// <summary>
    /// ローダの統計情報と破棄状態を一貫して取得したスナップショット。
    /// </summary>
    public readonly struct AssetLoaderSnapshot : IEquatable<AssetLoaderSnapshot>
    {
        public AssetLoaderSnapshot(AssetLoaderStats stats, bool isDisposed)
        {
            Stats = stats;
            IsDisposed = isDisposed;
        }

        public AssetLoaderStats Stats { get; }

        public bool IsDisposed { get; }

        public bool Equals(AssetLoaderSnapshot other)
        {
            return Stats.Equals(other.Stats) && IsDisposed == other.IsDisposed;
        }

        public override bool Equals(object? obj)
        {
            return obj is AssetLoaderSnapshot other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Stats, IsDisposed);
        }

        public static bool operator ==(AssetLoaderSnapshot left, AssetLoaderSnapshot right) => left.Equals(right);

        public static bool operator !=(AssetLoaderSnapshot left, AssetLoaderSnapshot right) => !left.Equals(right);
    }

    /// <summary>
    /// 読み込み済みキャッシュエントリの観測用スナップショット。
    /// </summary>
    public readonly struct AssetEntrySnapshot : IEquatable<AssetEntrySnapshot>
    {
        public AssetEntrySnapshot(AssetKey key, int leaseCount)
        {
            Key = key;
            LeaseCount = leaseCount;
        }

        public AssetKey Key { get; }

        public int LeaseCount { get; }

        public bool Equals(AssetEntrySnapshot other)
        {
            return Key.Equals(other.Key) && LeaseCount == other.LeaseCount;
        }

        public override bool Equals(object? obj)
        {
            return obj is AssetEntrySnapshot other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Key, LeaseCount);
        }

        public static bool operator ==(AssetEntrySnapshot left, AssetEntrySnapshot right) => left.Equals(right);

        public static bool operator !=(AssetEntrySnapshot left, AssetEntrySnapshot right) => !left.Equals(right);
    }

    /// <summary>
    /// アセットがバックエンドから新たに読み込まれた際のイベント引数。
    /// </summary>
    public readonly struct AssetLoadEvent : IEquatable<AssetLoadEvent>
    {
        public AssetLoadEvent(AssetKey key, int leaseCount)
        {
            Key = key;
            LeaseCount = leaseCount;
        }

        public AssetKey Key { get; }

        public int LeaseCount { get; }

        public bool Equals(AssetLoadEvent other)
        {
            return Key.Equals(other.Key) && LeaseCount == other.LeaseCount;
        }

        public override bool Equals(object? obj)
        {
            return obj is AssetLoadEvent other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Key, LeaseCount);
        }

        public static bool operator ==(AssetLoadEvent left, AssetLoadEvent right) => left.Equals(right);

        public static bool operator !=(AssetLoadEvent left, AssetLoadEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// アセットがバックエンドへ解放された際のイベント引数。
    /// </summary>
    public readonly struct AssetReleaseEvent : IEquatable<AssetReleaseEvent>
    {
        public AssetReleaseEvent(AssetKey key, bool releasedByDispose)
        {
            Key = key;
            ReleasedByDispose = releasedByDispose;
        }

        public AssetKey Key { get; }

        public bool ReleasedByDispose { get; }

        public bool Equals(AssetReleaseEvent other)
        {
            return Key.Equals(other.Key) && ReleasedByDispose == other.ReleasedByDispose;
        }

        public override bool Equals(object? obj)
        {
            return obj is AssetReleaseEvent other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Key, ReleasedByDispose);
        }

        public static bool operator ==(AssetReleaseEvent left, AssetReleaseEvent right) => left.Equals(right);

        public static bool operator !=(AssetReleaseEvent left, AssetReleaseEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// アセット読み込みが例外で失敗した際のイベント引数。
    /// </summary>
    public readonly struct AssetLoadFailureEvent : IEquatable<AssetLoadFailureEvent>
    {
        public AssetLoadFailureEvent(AssetKey key, Exception exception)
        {
            Key = key;
            Exception = exception ?? throw new ArgumentNullException(nameof(exception));
        }

        public AssetKey Key { get; }

        public Exception Exception { get; }

        public bool Equals(AssetLoadFailureEvent other)
        {
            return Key.Equals(other.Key) && ReferenceEquals(Exception, other.Exception);
        }

        public override bool Equals(object? obj)
        {
            return obj is AssetLoadFailureEvent other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Key, Exception);
        }

        public static bool operator ==(AssetLoadFailureEvent left, AssetLoadFailureEvent right) => left.Equals(right);

        public static bool operator !=(AssetLoadFailureEvent left, AssetLoadFailureEvent right) => !left.Equals(right);
    }
}
