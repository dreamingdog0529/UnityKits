using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.AssetLoading
{
    /// <summary>
    /// 参照カウントと共有キャッシュ、同時読み込みの重複排除を備えたアセットローダ。
    /// </summary>
    public sealed class AssetLoader : IAssetLoader
    {
        private readonly object _gate = new();
        private readonly IAssetBackend _backend;
        private readonly Func<object, bool>? _isNullAsset;
        private readonly Dictionary<AssetKey, Entry> _entries = new();
        private readonly Dictionary<AssetKey, PendingLoad> _pending = new();
        private bool _disposed;
        private int _totalLeaseCount;
        private long _totalLoads;
        private long _cacheHits;
        private long _dedupHits;
        private long _totalReleases;
        private long _totalFailures;
        private long _totalCancellations;

#if UNITY_5_3_OR_NEWER
        public AssetLoader()
            : this(AddressablesAssetBackend.Default) { }
#endif

        public AssetLoader(IAssetBackend backend, Func<object, bool>? isNullAsset = null)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _isNullAsset = isNullAsset;
        }

        public int LoadedCount
        {
            get
            {
                lock (_gate)
                {
                    return _entries.Count;
                }
            }
        }

        public int PendingCount
        {
            get
            {
                lock (_gate)
                {
                    return _pending.Count;
                }
            }
        }

        public bool IsDisposed
        {
            get
            {
                lock (_gate)
                {
                    return _disposed;
                }
            }
        }

        public event Action<AssetLoaderStats>? StatsChanged;

        public event Action<AssetLoadEvent>? AssetLoaded;

        public event Action<AssetReleaseEvent>? AssetReleased;

        public event Action<AssetLoadFailureEvent>? LoadFailed;

        public AssetLoaderStats GetStats()
        {
            lock (_gate)
            {
                return GetStatsLocked();
            }
        }

        public IReadOnlyList<AssetEntrySnapshot> GetLoadedEntries()
        {
            lock (_gate)
            {
                if (_entries.Count == 0)
                {
                    return Array.Empty<AssetEntrySnapshot>();
                }

                var list = new List<AssetEntrySnapshot>(_entries.Count);
                foreach (var entry in _entries.Values)
                {
                    list.Add(new AssetEntrySnapshot(entry.Key, entry.LeaseCount));
                }

                return list;
            }
        }

        public void CopyLoadedEntries(List<AssetEntrySnapshot> destination)
        {
            if (destination is null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            lock (_gate)
            {
                destination.Clear();
                foreach (var entry in _entries.Values)
                {
                    destination.Add(new AssetEntrySnapshot(entry.Key, entry.LeaseCount));
                }
            }
        }

        public bool IsLoaded<T>(string address)
            where T : class
        {
            ValidateAddress(address);
            lock (_gate)
            {
                return !_disposed && _entries.ContainsKey(new AssetKey(address, typeof(T)));
            }
        }

        public bool IsPending<T>(string address)
            where T : class
        {
            ValidateAddress(address);
            lock (_gate)
            {
                return !_disposed && _pending.ContainsKey(new AssetKey(address, typeof(T)));
            }
        }

        public bool TryAcquireCached<T>(string address, [NotNullWhen(true)] out AssetLease<T>? lease)
            where T : class
        {
            ValidateAddress(address);
            var key = new AssetKey(address, typeof(T));

            Entry? invalidatedEntry = null;
            AssetLoaderStats statsSnapshot = default;
            AssetLease<T>? acquired = null;

            lock (_gate)
            {
                ThrowIfDisposedLocked();
                if (_entries.TryGetValue(key, out var cached))
                {
                    var typed = (Entry<T>)cached;
                    if (IsNullAsset(typed.Asset))
                    {
                        _entries.Remove(key);
                        _totalLeaseCount -= cached.LeaseCount;
                        cached.Released = true;
                        _totalReleases++;
                        invalidatedEntry = cached;
                        statsSnapshot = GetStatsLocked();
                    }
                    else
                    {
                        cached.LeaseCount++;
                        _totalLeaseCount++;
                        _cacheHits++;
                        acquired = new AssetLease<T>(this, cached, typed.Asset);
                        statsSnapshot = GetStatsLocked();
                    }
                }
            }

            if (invalidatedEntry is not null)
            {
                InvokeReleaseAndEvents(invalidatedEntry, releasedByDispose: false);
                RaiseStatsChanged(statsSnapshot);
                lease = null;
                return false;
            }

            if (acquired is not null)
            {
                try
                {
                    RaiseStatsChanged(statsSnapshot);
                }
                catch
                {
                    try
                    {
                        acquired.Dispose();
                    }
                    catch
                    {
                        // 元のイベント例外を優先して送出する
                    }

                    throw;
                }

                lease = acquired;
                return true;
            }

            lease = null;
            return false;
        }

        public ValueTask<AssetLease<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
            where T : class
        {
            ValidateAddress(address);

            if (cancellationToken.IsCancellationRequested)
            {
                AssetLoaderStats cancelStats;
                lock (_gate)
                {
                    ThrowIfDisposedLocked();
                    _totalCancellations++;
                    cancelStats = GetStatsLocked();
                }

                RaiseStatsChanged(cancelStats);
                return new ValueTask<AssetLease<T>>(Task.FromCanceled<AssetLease<T>>(cancellationToken));
            }

            var key = new AssetKey(address, typeof(T));
            Entry? invalidatedEntry = null;
            AssetLease<T>? cachedLease = null;
            PendingLoad<T>? pending = null;
            PendingLoad<T>.Waiter? waiter = null;
            var created = false;
            AssetLoaderStats statsSnapshot;

            lock (_gate)
            {
                ThrowIfDisposedLocked();

                if (_entries.TryGetValue(key, out var cached))
                {
                    var typed = (Entry<T>)cached;
                    if (IsNullAsset(typed.Asset))
                    {
                        _entries.Remove(key);
                        _totalLeaseCount -= cached.LeaseCount;
                        cached.Released = true;
                        _totalReleases++;
                        invalidatedEntry = cached;
                    }
                    else
                    {
                        cached.LeaseCount++;
                        _totalLeaseCount++;
                        _cacheHits++;
                        cachedLease = new AssetLease<T>(this, cached, typed.Asset);
                        statsSnapshot = GetStatsLocked();
                        goto AfterLock;
                    }
                }

                if (_pending.TryGetValue(key, out var existing))
                {
                    pending = (PendingLoad<T>)existing;
                    _dedupHits++;
                }
                else
                {
                    pending = new PendingLoad<T>(this, key);
                    _pending[key] = pending;
                    _totalLoads++;
                    created = true;
                }

                // 待機者の登録をバックエンド起動より先に行わないと、同期完了するバックエンドで
                // 完了通知とリース枠の予約が間に合わなくなる
                waiter = pending.AddWaiterLocked(cancellationToken);
                statsSnapshot = GetStatsLocked();
            }

            AfterLock:
            if (invalidatedEntry is not null)
            {
                InvokeReleaseAndEvents(invalidatedEntry, releasedByDispose: false);
            }

            if (cachedLease is not null)
            {
                try
                {
                    RaiseStatsChanged(statsSnapshot);
                }
                catch
                {
                    try
                    {
                        cachedLease.Dispose();
                    }
                    catch
                    {
                        // 元のイベント例外を優先して送出する
                    }

                    throw;
                }

                return new ValueTask<AssetLease<T>>(cachedLease);
            }

            pending!.RegisterWaiterCancellation(waiter!);
            try
            {
                RaiseStatsChanged(statsSnapshot);
            }
            finally
            {
                if (created)
                {
                    if (pending.IsCompleted)
                    {
                        pending.Dispose();
                    }
                    else
                    {
                        _ = RunLoadAsync(address, pending);
                    }
                }
            }

            return new ValueTask<AssetLease<T>>(waiter!.Source.Task);
        }

        public async ValueTask<AssetLeaseGroup<T>> LoadManyAsync<T>(
            IEnumerable<string> addresses,
            CancellationToken cancellationToken = default
        )
            where T : class
        {
            ThrowIfDisposed();
            if (addresses is null)
            {
                throw new ArgumentNullException(nameof(addresses));
            }

            var initialCapacity =
                addresses is ICollection<string> collection ? collection.Count
                : addresses is IReadOnlyCollection<string> readOnlyCollection ? readOnlyCollection.Count
                : 0;
            var addressList = initialCapacity > 0 ? new List<string>(initialCapacity) : new List<string>();
            foreach (var address in addresses)
            {
                ValidateAddress(address);
                addressList.Add(address);
            }

            if (addressList.Count == 0)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    AssetLoaderStats cancelStats;
                    lock (_gate)
                    {
                        ThrowIfDisposedLocked();
                        _totalCancellations++;
                        cancelStats = GetStatsLocked();
                    }

                    RaiseStatsChanged(cancelStats);
                    cancellationToken.ThrowIfCancellationRequested();
                }

                return new AssetLeaseGroup<T>(Array.Empty<AssetLease<T>>());
            }

            var leases = new AssetLease<T>[addressList.Count];
            List<(int Index, Task<AssetLease<T>> Task)>? pending = null;

            try
            {
                for (var i = 0; i < addressList.Count; i++)
                {
                    var loadTask = LoadAsync<T>(addressList[i], cancellationToken);
                    if (loadTask.IsCompletedSuccessfully)
                    {
                        leases[i] = loadTask.Result;
                    }
                    else
                    {
                        (pending ??= new List<(int, Task<AssetLease<T>>)>(addressList.Count - i)).Add(
                            (i, loadTask.AsTask())
                        );
                    }
                }

                if (pending is not null)
                {
                    var tasks = new Task<AssetLease<T>>[pending.Count];
                    for (var i = 0; i < pending.Count; i++)
                    {
                        tasks[i] = pending[i].Task;
                    }

                    await Task.WhenAll(tasks);

                    for (var i = 0; i < pending.Count; i++)
                    {
                        leases[pending[i].Index] = pending[i].Task.Result;
                    }
                }

                return new AssetLeaseGroup<T>(leases);
            }
            catch
            {
                // 一部成功したリースがあれば確実に解放してリークを防ぐ
                for (var i = 0; i < leases.Length; i++)
                {
                    if (leases[i] is { } lease)
                    {
                        try
                        {
                            lease.Dispose();
                        }
                        catch
                        {
                            // ロールバック中に元の失敗例外を上書きしない
                        }
                    }
                }

                if (pending is not null)
                {
                    for (var i = 0; i < pending.Count; i++)
                    {
                        var task = pending[i].Task;
                        if (task.Status == TaskStatus.RanToCompletion)
                        {
                            try
                            {
                                task.Result.Dispose();
                            }
                            catch
                            {
                                // ロールバック中に元の失敗例外を上書きしない
                            }
                        }
                        else if (!task.IsCompleted)
                        {
                            _ = task.ContinueWith(
                                static completed =>
                                {
                                    if (completed.Status == TaskStatus.RanToCompletion)
                                    {
                                        try
                                        {
                                            completed.Result.Dispose();
                                        }
                                        catch
                                        {
                                            // 後発完了のロールバック解放で未観測例外を残さない
                                        }
                                    }
                                    else
                                    {
                                        _ = completed.Exception;
                                    }
                                },
                                CancellationToken.None,
                                TaskContinuationOptions.ExecuteSynchronously,
                                TaskScheduler.Default
                            );
                        }
                    }
                }

                throw;
            }
        }

        public async ValueTask UseAsync<T>(
            string address,
            Action<T> action,
            CancellationToken cancellationToken = default
        )
            where T : class
        {
            if (action is null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            using var lease = await LoadAsync<T>(address, cancellationToken);
            action(lease.Asset);
        }

        public async ValueTask<TResult> UseAsync<T, TResult>(
            string address,
            Func<T, TResult> func,
            CancellationToken cancellationToken = default
        )
            where T : class
        {
            if (func is null)
            {
                throw new ArgumentNullException(nameof(func));
            }

            using var lease = await LoadAsync<T>(address, cancellationToken);
            return func(lease.Asset);
        }

        public void Dispose()
        {
            Entry[]? entriesToRelease = null;
            PendingLoad[]? pendingsToCancel = null;
            AssetLoaderStats statsSnapshot = default;
            var changed = false;

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;

                if (_entries.Count > 0)
                {
                    entriesToRelease = new Entry[_entries.Count];
                    _entries.Values.CopyTo(entriesToRelease, 0);
                    _entries.Clear();
                    _totalLeaseCount = 0;
                    for (var i = 0; i < entriesToRelease.Length; i++)
                    {
                        entriesToRelease[i].Released = true;
                        _totalReleases++;
                    }

                    changed = true;
                }

                if (_pending.Count > 0)
                {
                    pendingsToCancel = new PendingLoad[_pending.Count];
                    _pending.Values.CopyTo(pendingsToCancel, 0);
                    _pending.Clear();
                    changed = true;
                }

                if (changed)
                {
                    statsSnapshot = GetStatsLocked();
                }
            }

            List<Exception>? exceptions = null;

            if (entriesToRelease is not null)
            {
                for (var i = 0; i < entriesToRelease.Length; i++)
                {
                    try
                    {
                        InvokeReleaseAndEvents(entriesToRelease[i], releasedByDispose: true);
                    }
                    catch (Exception exception)
                    {
                        (exceptions ??= new List<Exception>()).Add(exception);
                    }
                }
            }

            if (pendingsToCancel is not null)
            {
                for (var i = 0; i < pendingsToCancel.Length; i++)
                {
                    try
                    {
                        pendingsToCancel[i].CancelForDispose();
                    }
                    catch (Exception exception)
                    {
                        (exceptions ??= new List<Exception>()).Add(exception);
                    }
                }
            }

            if (changed)
            {
                try
                {
                    RaiseStatsChanged(statsSnapshot);
                }
                catch (Exception exception)
                {
                    (exceptions ??= new List<Exception>()).Add(exception);
                }
            }

            if (exceptions is not null)
            {
                if (exceptions.Count == 1)
                {
                    ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
                }

                throw new AggregateException(exceptions);
            }
        }

        internal AssetLease<T> RetainEntry<T>(Entry entry, T asset)
            where T : class
        {
            AssetLoaderStats statsSnapshot;
            AssetLease<T> retained;
            lock (_gate)
            {
                if (_disposed || entry.Released)
                {
                    throw new ObjectDisposedException(nameof(AssetLease<T>));
                }

                entry.LeaseCount++;
                _totalLeaseCount++;
                retained = new AssetLease<T>(this, entry, asset);
                statsSnapshot = GetStatsLocked();
            }

            try
            {
                RaiseStatsChanged(statsSnapshot);
            }
            catch
            {
                try
                {
                    retained.Dispose();
                }
                catch
                {
                    // 元のイベント例外を優先して送出する
                }

                throw;
            }

            return retained;
        }

        internal void ReleaseLease(Entry entry)
        {
            var shouldRelease = false;
            AssetLoaderStats statsSnapshot;

            lock (_gate)
            {
                if (entry.Released)
                {
                    return;
                }

                entry.LeaseCount--;
                _totalLeaseCount--;
                if (entry.LeaseCount <= 0)
                {
                    entry.Released = true;
                    _entries.Remove(entry.Key);
                    _totalReleases++;
                    shouldRelease = true;
                }

                statsSnapshot = GetStatsLocked();
            }

            if (shouldRelease)
            {
                try
                {
                    InvokeReleaseAndEvents(entry, releasedByDispose: false);
                }
                finally
                {
                    RaiseStatsChanged(statsSnapshot);
                }
            }
            else
            {
                RaiseStatsChanged(statsSnapshot);
            }
        }

        private async Task RunLoadAsync<T>(string address, PendingLoad<T> pending)
            where T : class
        {
            try
            {
                var loaded = await _backend.LoadAsync<T>(address, pending.Token);

                if (IsDisposed || pending.IsCompleted)
                {
                    loaded.Release();
                    return;
                }

                if (IsNullAsset(loaded.Asset))
                {
                    loaded.Release();
                    pending.CompleteException(
                        new InvalidOperationException($"Asset backend returned a null asset for address '{address}'.")
                    );
                    return;
                }

                pending.CompleteSuccess(loaded);
            }
            catch (Exception exception)
            {
                pending.CompleteException(exception);
            }
            finally
            {
                // バックエンドがトークンを保持したまま登録を行う可能性があるため、
                // キャンセル時点ではなくバックエンド完了後に内部 CTS を破棄する
                pending.Dispose();
            }
        }

        private bool IsNullAsset<T>(T asset)
            where T : class
        {
            if (asset is null)
            {
                return true;
            }
#if UNITY_5_3_OR_NEWER
            if (asset is UnityEngine.Object unityObject && unityObject == null)
            {
                return true;
            }
#endif
            return _isNullAsset is not null && _isNullAsset(asset);
        }

        private void RemovePendingLocked(AssetKey key, PendingLoad pending)
        {
            // 再試行で同じキーへ新しいロードが登録された後に古い側がそれを消さないよう、参照一致のときだけ外す
            if (_pending.TryGetValue(key, out var current) && ReferenceEquals(current, pending))
            {
                _pending.Remove(key);
            }
        }

        private void InvokeReleaseAndEvents(Entry entry, bool releasedByDispose)
        {
            entry.Release();
            AssetReleased?.Invoke(new AssetReleaseEvent(entry.Key, releasedByDispose));
        }

        private AssetLoaderStats GetStatsLocked()
        {
            return new AssetLoaderStats(
                loadedCount: _entries.Count,
                pendingCount: _pending.Count,
                totalLeaseCount: _totalLeaseCount,
                totalLoads: _totalLoads,
                cacheHits: _cacheHits,
                dedupHits: _dedupHits,
                totalReleases: _totalReleases,
                totalFailures: _totalFailures,
                totalCancellations: _totalCancellations
            );
        }

        private void RaiseStatsChanged(AssetLoaderStats stats)
        {
            StatsChanged?.Invoke(stats);
        }

        private void RaiseAssetLoaded(AssetKey key, int leaseCount)
        {
            AssetLoaded?.Invoke(new AssetLoadEvent(key, leaseCount));
        }

        private void RaiseLoadFailed(AssetKey key, Exception exception)
        {
            LoadFailed?.Invoke(new AssetLoadFailureEvent(key, exception));
        }

        private void ThrowIfDisposed()
        {
            lock (_gate)
            {
                ThrowIfDisposedLocked();
            }
        }

        private void ThrowIfDisposedLocked()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(AssetLoader));
            }
        }

        private static void ValidateAddress(string address)
        {
            if (address is null)
            {
                throw new ArgumentNullException(nameof(address));
            }

            if (string.IsNullOrWhiteSpace(address))
            {
                throw new ArgumentException("Address must not be empty or whitespace.", nameof(address));
            }
        }

        internal abstract class Entry
        {
            protected Entry(AssetKey key)
            {
                Key = key;
            }

            public AssetKey Key { get; }

            public int LeaseCount { get; set; }

            public bool Released { get; set; }

            public abstract void Release();
        }

        private sealed class Entry<T> : Entry
            where T : class
        {
            private readonly LoadedAsset<T> _loaded;

            public Entry(AssetKey key, LoadedAsset<T> loaded)
                : base(key)
            {
                _loaded = loaded;
            }

            public T Asset => _loaded.Asset;

            public override void Release()
            {
                _loaded.Release();
            }
        }

        private abstract class PendingLoad
        {
            public abstract void CancelForDispose();
        }

        private sealed class PendingLoad<T> : PendingLoad, IDisposable
            where T : class
        {
            private readonly AssetLoader _owner;
            private readonly AssetKey _key;
            private readonly List<Waiter> _waiters = new();

            // 呼び出し元のトークンを直接渡すと先頭待機者のキャンセルで合流した待機者まで巻き込まれるため、
            // エントリ専属の CTS を介して全員離脱またはローダ破棄のときだけバックエンドを止める
            private readonly CancellationTokenSource _cts = new();
            private bool _completed;
            private bool _ctsCanceled;
            private bool _ctsCancelInProgress;
            private bool _ctsDisposeRequested;
            private bool _ctsDisposed;

            public PendingLoad(AssetLoader owner, AssetKey key)
            {
                _owner = owner;
                _key = key;
            }

            public bool IsCompleted
            {
                get
                {
                    lock (_owner._gate)
                    {
                        return _completed;
                    }
                }
            }

            public CancellationToken Token => _cts.Token;

            public Waiter AddWaiterLocked(CancellationToken cancellationToken)
            {
                var source = new TaskCompletionSource<AssetLease<T>>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var waiter = new Waiter(this, source, cancellationToken);
                _waiters.Add(waiter);
                return waiter;
            }

            public void RegisterWaiterCancellation(Waiter waiter)
            {
                if (!waiter.Token.CanBeCanceled)
                {
                    return;
                }

                var registration = waiter.Token.Register(static state => ((Waiter)state!).Cancel(), waiter);
                var disposeNow = false;
                lock (_owner._gate)
                {
                    if (waiter.Settled)
                    {
                        disposeNow = true;
                    }
                    else
                    {
                        waiter.Registration = registration;
                    }
                }

                if (disposeNow)
                {
                    registration.Dispose();
                }
            }

            public void CompleteSuccess(LoadedAsset<T> loaded)
            {
                Waiter[]? settledWaiters;
                AssetLease<T>[]? leases;
                AssetLoaderStats statsSnapshot;

                lock (_owner._gate)
                {
                    if (_completed || _owner._disposed)
                    {
                        settledWaiters = null;
                        leases = null;
                        statsSnapshot = default;
                    }
                    else
                    {
                        _completed = true;
                        _owner.RemovePendingLocked(_key, this);

                        var waiterCount = _waiters.Count;
                        if (waiterCount == 0)
                        {
                            settledWaiters = Array.Empty<Waiter>();
                            leases = Array.Empty<AssetLease<T>>();
                            statsSnapshot = _owner.GetStatsLocked();
                        }
                        else
                        {
                            var entry = new Entry<T>(_key, loaded) { LeaseCount = waiterCount };
                            _owner._entries[_key] = entry;
                            _owner._totalLeaseCount += waiterCount;

                            settledWaiters = _waiters.ToArray();
                            leases = new AssetLease<T>[waiterCount];
                            for (var i = 0; i < waiterCount; i++)
                            {
                                settledWaiters[i].Settled = true;
                                leases[i] = new AssetLease<T>(_owner, entry, loaded.Asset);
                            }

                            _waiters.Clear();
                            statsSnapshot = _owner.GetStatsLocked();
                        }
                    }
                }

                if (settledWaiters is null)
                {
                    loaded.Release();
                    return;
                }

                if (settledWaiters.Length == 0)
                {
                    loaded.Release();
                    _owner.RaiseStatsChanged(statsSnapshot);
                    return;
                }

                for (var i = 0; i < settledWaiters.Length; i++)
                {
                    settledWaiters[i].DisposeRegistration();
                    settledWaiters[i].Source.TrySetResult(leases![i]);
                }

                _owner.RaiseAssetLoaded(_key, settledWaiters.Length);
                _owner.RaiseStatsChanged(statsSnapshot);
            }

            public void CompleteException(Exception exception)
            {
                Waiter[]? settledWaiters;
                AssetLoaderStats statsSnapshot;
                var canceledException = exception as OperationCanceledException;

                lock (_owner._gate)
                {
                    if (_completed)
                    {
                        return;
                    }

                    _completed = true;
                    _owner.RemovePendingLocked(_key, this);

                    settledWaiters = _waiters.ToArray();
                    for (var i = 0; i < settledWaiters.Length; i++)
                    {
                        settledWaiters[i].Settled = true;
                    }

                    _waiters.Clear();

                    if (canceledException is not null)
                    {
                        _owner._totalCancellations += settledWaiters.Length > 0 ? settledWaiters.Length : 1;
                    }
                    else
                    {
                        _owner._totalFailures++;
                    }

                    statsSnapshot = _owner.GetStatsLocked();
                }

                for (var i = 0; i < settledWaiters.Length; i++)
                {
                    settledWaiters[i].DisposeRegistration();
                    if (canceledException is not null)
                    {
                        settledWaiters[i].Source.TrySetCanceled(canceledException.CancellationToken);
                    }
                    else
                    {
                        settledWaiters[i].Source.TrySetException(exception);
                    }
                }

                if (canceledException is null)
                {
                    _owner.RaiseLoadFailed(_key, exception);
                }

                _owner.RaiseStatsChanged(statsSnapshot);
            }

            public override void CancelForDispose()
            {
                Waiter[] settledWaiters;
                var shouldCancelCts = false;

                lock (_owner._gate)
                {
                    if (_completed)
                    {
                        return;
                    }

                    _completed = true;
                    _owner.RemovePendingLocked(_key, this);

                    settledWaiters = _waiters.ToArray();
                    for (var i = 0; i < settledWaiters.Length; i++)
                    {
                        settledWaiters[i].Settled = true;
                    }

                    _waiters.Clear();
                    shouldCancelCts = BeginCancelInternalCtsLocked();
                }

                for (var i = 0; i < settledWaiters.Length; i++)
                {
                    settledWaiters[i].DisposeRegistration();
                }

                if (shouldCancelCts)
                {
                    ExecuteCancelInternalCts();
                }

                var disposedException = new ObjectDisposedException(nameof(AssetLoader));
                for (var i = 0; i < settledWaiters.Length; i++)
                {
                    settledWaiters[i].Source.TrySetException(disposedException);
                }
            }

            public void Dispose()
            {
                var disposeNow = false;
                lock (_owner._gate)
                {
                    if (_ctsDisposed)
                    {
                        return;
                    }

                    if (_ctsCancelInProgress)
                    {
                        _ctsDisposeRequested = true;
                        return;
                    }

                    _ctsDisposed = true;
                    disposeNow = true;
                }

                if (disposeNow)
                {
                    _cts.Dispose();
                }
            }

            private void OnWaiterCanceled(Waiter waiter, CancellationToken token)
            {
                var shouldCancelCts = false;
                AssetLoaderStats statsSnapshot;

                lock (_owner._gate)
                {
                    if (_completed || waiter.Settled)
                    {
                        return;
                    }

                    waiter.Settled = true;
                    _waiters.Remove(waiter);
                    _owner._totalCancellations++;

                    if (_waiters.Count == 0)
                    {
                        _completed = true;
                        _owner.RemovePendingLocked(_key, this);
                        shouldCancelCts = BeginCancelInternalCtsLocked();
                    }

                    statsSnapshot = _owner.GetStatsLocked();
                }

                waiter.DisposeRegistration();

                if (shouldCancelCts)
                {
                    ExecuteCancelInternalCts();
                }

                waiter.Source.TrySetCanceled(token);
                _owner.RaiseStatsChanged(statsSnapshot);
            }

            private bool BeginCancelInternalCtsLocked()
            {
                if (_ctsCanceled || _ctsDisposed)
                {
                    return false;
                }

                _ctsCanceled = true;
                _ctsCancelInProgress = true;
                return true;
            }

            private void ExecuteCancelInternalCts()
            {
                try
                {
                    _cts.Cancel();
                }
                finally
                {
                    var disposeNow = false;
                    lock (_owner._gate)
                    {
                        _ctsCancelInProgress = false;
                        if (_ctsDisposeRequested && !_ctsDisposed)
                        {
                            _ctsDisposed = true;
                            disposeNow = true;
                        }
                    }

                    if (disposeNow)
                    {
                        _cts.Dispose();
                    }
                }
            }

            internal sealed class Waiter
            {
                private readonly PendingLoad<T> _pending;
                private CancellationTokenRegistration _registration;

                public Waiter(
                    PendingLoad<T> pending,
                    TaskCompletionSource<AssetLease<T>> source,
                    CancellationToken token
                )
                {
                    _pending = pending;
                    Source = source;
                    Token = token;
                }

                public TaskCompletionSource<AssetLease<T>> Source { get; }

                public CancellationToken Token { get; }

                public CancellationTokenRegistration Registration
                {
                    set => _registration = value;
                }

                public bool Settled { get; set; }

                public void DisposeRegistration()
                {
                    var registration = _registration;
                    _registration = default;
                    registration.Dispose();
                }

                public void Cancel()
                {
                    _pending.OnWaiterCanceled(this, Token);
                }
            }
        }
    }
}
