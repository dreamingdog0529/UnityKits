using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.AssetLoading
{
    /// <summary>
    /// 参照カウントと共有キャッシュでアセットを読み込むローダの契約。
    /// </summary>
    public interface IAssetLoader : IDisposable
    {
        int LoadedCount { get; }

        int PendingCount { get; }

        bool IsDisposed { get; }

        event Action<AssetLoaderStats>? StatsChanged;

        event Action<AssetLoadEvent>? AssetLoaded;

        event Action<AssetReleaseEvent>? AssetReleased;

        event Action<AssetLoadFailureEvent>? LoadFailed;

        AssetLoaderStats GetStats();

        AssetLoaderSnapshot CaptureSnapshot(List<AssetEntrySnapshot> destination);

        IReadOnlyList<AssetEntrySnapshot> GetLoadedEntries();

        void CopyLoadedEntries(List<AssetEntrySnapshot> destination);

        bool IsLoaded<T>(string address)
            where T : class;

        bool IsPending<T>(string address)
            where T : class;

        bool TryAcquireCached<T>(string address, [NotNullWhen(true)] out AssetLease<T>? lease)
            where T : class;

        ValueTask<AssetLease<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
            where T : class;

        ValueTask<AssetLeaseGroup<T>> LoadManyAsync<T>(
            IEnumerable<string> addresses,
            CancellationToken cancellationToken = default
        )
            where T : class;

        ValueTask UseAsync<T>(string address, Action<T> action, CancellationToken cancellationToken = default)
            where T : class;

        ValueTask<TResult> UseAsync<T, TResult>(
            string address,
            Func<T, TResult> func,
            CancellationToken cancellationToken = default
        )
            where T : class;
    }
}
