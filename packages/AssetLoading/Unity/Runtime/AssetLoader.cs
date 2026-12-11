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
        private readonly Queue<AssetLoaderStats> _statsQueue = new();
        private bool _drainingStats;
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

        public AssetLoaderSnapshot CaptureSnapshot(List<AssetEntrySnapshot> destination)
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

                return new AssetLoaderSnapshot(GetStatsLocked(), _disposed);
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
                        EnqueueStatsChangedLocked();
                    }
                    else
                    {
                        cached.LeaseCount++;
                        _totalLeaseCount++;
                        _cacheHits++;
                        acquired = new AssetLease<T>(this, cached, typed.Asset);
                        EnqueueStatsChangedLocked();
                    }
                }
            }

            if (invalidatedEntry is not null)
            {
                try
                {
                    InvokeReleaseAndEvents(invalidatedEntry, releasedByDispose: false);
                }
                finally
                {
                    DrainStatsChanged();
                }

                lease = null;
                return false;
            }

            if (acquired is not null)
            {
                try
                {
                    DrainStatsChanged();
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
            var key = new AssetKey(address, typeof(T));

            while (true)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    lock (_gate)
                    {
                        ThrowIfDisposedLocked();
                        _totalCancellations++;
                        EnqueueStatsChangedLocked();
                    }

                    DrainStatsChanged();
                    return new ValueTask<AssetLease<T>>(Task.FromCanceled<AssetLease<T>>(cancellationToken));
                }

                Entry? invalidatedEntry = null;
                AssetLease<T>? cachedLease = null;
                PendingLoad<T>? pending = null;
                PendingLoad<T>.Waiter? waiter = null;
                var created = false;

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
                            EnqueueStatsChangedLocked();
                        }
                        else
                        {
                            cached.LeaseCount++;
                            _totalLeaseCount++;
                            _cacheHits++;
                            cachedLease = new AssetLease<T>(this, cached, typed.Asset);
                            EnqueueStatsChangedLocked();
                        }
                    }
                    else
                    {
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
                        EnqueueStatsChangedLocked();
                    }
                }

                if (invalidatedEntry is not null)
                {
                    // 無効化解放で例外が起きても未起動 PendingLoad を残さないため、登録と分離して先に解放する
                    try
                    {
                        InvokeReleaseAndEvents(invalidatedEntry, releasedByDispose: false);
                    }
                    finally
                    {
                        DrainStatsChanged();
                    }

                    continue;
                }

                if (cachedLease is not null)
                {
                    try
                    {
                        DrainStatsChanged();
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

                try
                {
                    pending!.RegisterWaiterCancellation(waiter!);
                    DrainStatsChanged();
                }
                catch
                {
                    pending!.RollbackWaiterOnStatsFailure(waiter!);
                    throw;
                }
                finally
                {
                    if (created)
                    {
                        if (pending!.IsCompleted)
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

            var callerSyncContext = SynchronizationContext.Current;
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

            if (cancellationToken.IsCancellationRequested)
            {
                lock (_gate)
                {
                    ThrowIfDisposedLocked();
                    _totalCancellations++;
                    EnqueueStatsChangedLocked();
                }

                DrainStatsChanged();
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (addressList.Count == 0)
            {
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
                    var rollbackSyncContext = SynchronizationContext.Current ?? callerSyncContext;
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
                        else if (task.IsFaulted)
                        {
                            _ = task.Exception;
                        }
                        else if (!task.IsCompleted)
                        {
                            if (rollbackSyncContext is not null)
                            {
                                _ = task.ContinueWith(
                                    static (completed, state) =>
                                    {
                                        if (completed.Status == TaskStatus.RanToCompletion)
                                        {
                                            var deferredLease = completed.Result;
                                            try
                                            {
                                                ((SynchronizationContext)state!).Post(
                                                    static leaseObj =>
                                                    {
                                                        try
                                                        {
                                                            ((AssetLease<T>)leaseObj!).Dispose();
                                                        }
                                                        catch
                                                        {
                                                            // 後発完了のロールバック解放で未観測例外を残さない
                                                        }
                                                    },
                                                    deferredLease
                                                );
                                            }
                                            catch
                                            {
                                                try
                                                {
                                                    deferredLease.Dispose();
                                                }
                                                catch
                                                {
                                                    // 後発完了のロールバック解放で未観測例外を残さない
                                                }
                                            }
                                        }
                                        else
                                        {
                                            _ = completed.Exception;
                                        }
                                    },
                                    rollbackSyncContext,
                                    CancellationToken.None,
                                    TaskContinuationOptions.ExecuteSynchronously,
                                    TaskScheduler.Default
                                );
                            }
                            else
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
                    EnqueueStatsChangedLocked();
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
                    DrainStatsChanged();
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
                EnqueueStatsChangedLocked();
            }

            try
            {
                DrainStatsChanged();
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

                EnqueueStatsChangedLocked();
            }

            if (shouldRelease)
            {
                try
                {
                    InvokeReleaseAndEvents(entry, releasedByDispose: false);
                }
                finally
                {
                    DrainStatsChanged();
                }
            }
            else
            {
                DrainStatsChanged();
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
                    try
                    {
                        loaded.Release();
                    }
                    catch
                    {
                        // fire-and-forget 経路で破棄後解放例外が未観測タスク例外にならないように隔離する
                    }

                    return;
                }

                if (IsNullAsset(loaded.Asset))
                {
                    try
                    {
                        loaded.Release();
                    }
                    catch
                    {
                        // null 解放例外より null 返却エラーの通知を優先する
                    }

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

        private void EnqueueStatsChangedLocked()
        {
            if (StatsChanged is not null)
            {
                _statsQueue.Enqueue(GetStatsLocked());
            }
        }

        private void DrainStatsChanged()
        {
            lock (_gate)
            {
                if (_drainingStats || _statsQueue.Count == 0)
                {
                    return;
                }

                _drainingStats = true;
            }

            Exception? firstException = null;
            while (true)
            {
                AssetLoaderStats next;
                lock (_gate)
                {
                    if (_statsQueue.Count == 0)
                    {
                        _drainingStats = false;
                        break;
                    }

                    next = _statsQueue.Dequeue();
                }

                try
                {
                    StatsChanged?.Invoke(next);
                }
                catch (Exception exception)
                {
                    firstException ??= exception;
                }
            }

            if (firstException is not null)
            {
                ExceptionDispatchInfo.Capture(firstException).Throw();
            }
        }

        private void DrainStatsChangedSafe()
        {
            try
            {
                DrainStatsChanged();
            }
            catch
            {
                // fire-and-forget 経路で統計通知ハンドラ例外が未観測タスク例外にならないように隔離する
            }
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
            private volatile bool _released;

            protected Entry(AssetKey key)
            {
                Key = key;
            }

            public AssetKey Key { get; }

            public int LeaseCount { get; set; }

            public bool Released
            {
                get => _released;
                set => _released = value;
            }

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

            public void RollbackWaiterOnStatsFailure(Waiter waiter)
            {
                var shouldCancelCts = false;
                var removed = false;
                CancellationTokenRegistration registration = default;

                lock (_owner._gate)
                {
                    if (!_completed && !waiter.Settled)
                    {
                        waiter.Settled = true;
                        _waiters.Remove(waiter);
                        removed = true;
                        registration = waiter.TakeRegistrationLocked();

                        if (_waiters.Count == 0)
                        {
                            _completed = true;
                            _owner.RemovePendingLocked(_key, this);
                            shouldCancelCts = BeginCancelInternalCtsLocked();
                        }

                        _owner.EnqueueStatsChangedLocked();
                    }
                }

                registration.Dispose();

                if (shouldCancelCts)
                {
                    try
                    {
                        ExecuteCancelInternalCts();
                    }
                    catch
                    {
                        // 元のイベント例外を優先して送出する
                    }
                }

                if (removed)
                {
                    waiter.Source.TrySetCanceled(waiter.Token);
                    _owner.DrainStatsChangedSafe();
                }
                else if (
                    !waiter.Source.TrySetCanceled(waiter.Token)
                    && waiter.Source.Task.Status == TaskStatus.RanToCompletion
                )
                {
                    try
                    {
                        waiter.Source.Task.Result.Dispose();
                    }
                    catch
                    {
                        // 元のイベント例外を優先して送出する
                    }
                }
            }

            public void CompleteSuccess(LoadedAsset<T> loaded)
            {
                Waiter[]? settledWaiters;
                AssetLease<T>[]? leases;
                CancellationTokenRegistration[]? registrations;

                lock (_owner._gate)
                {
                    if (_completed || _owner._disposed)
                    {
                        settledWaiters = null;
                        leases = null;
                        registrations = null;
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
                            registrations = Array.Empty<CancellationTokenRegistration>();
                            _owner.EnqueueStatsChangedLocked();
                        }
                        else
                        {
                            var entry = new Entry<T>(_key, loaded) { LeaseCount = waiterCount };
                            _owner._entries[_key] = entry;
                            _owner._totalLeaseCount += waiterCount;

                            settledWaiters = _waiters.ToArray();
                            leases = new AssetLease<T>[waiterCount];
                            registrations = new CancellationTokenRegistration[waiterCount];
                            for (var i = 0; i < waiterCount; i++)
                            {
                                settledWaiters[i].Settled = true;
                                registrations[i] = settledWaiters[i].TakeRegistrationLocked();
                                leases[i] = new AssetLease<T>(_owner, entry, loaded.Asset);
                            }

                            _waiters.Clear();
                            _owner.EnqueueStatsChangedLocked();
                        }
                    }
                }

                if (settledWaiters is null)
                {
                    try
                    {
                        loaded.Release();
                    }
                    catch
                    {
                        // fire-and-forget 経路で破棄後解放例外が未観測タスク例外にならないように隔離する
                    }

                    return;
                }

                if (settledWaiters.Length == 0)
                {
                    try
                    {
                        loaded.Release();
                    }
                    catch
                    {
                        // fire-and-forget 経路で解放例外が統計通知や未観測タスク例外へ波及しないように隔離する
                    }
                    finally
                    {
                        _owner.DrainStatsChangedSafe();
                    }

                    return;
                }

                for (var i = 0; i < settledWaiters.Length; i++)
                {
                    registrations![i].Dispose();
                    if (!settledWaiters[i].Source.TrySetResult(leases![i]))
                    {
                        try
                        {
                            leases![i].Dispose();
                        }
                        catch
                        {
                            // fire-and-forget 経路で放棄リース解放例外が未観測タスク例外にならないように隔離する
                        }
                    }
                }

                try
                {
                    _owner.RaiseAssetLoaded(_key, settledWaiters.Length);
                }
                catch
                {
                    // fire-and-forget 経路でイベント例外が統計通知や未観測タスク例外へ波及しないように隔離する
                }

                _owner.DrainStatsChangedSafe();
            }

            public void CompleteException(Exception exception)
            {
                Waiter[]? settledWaiters;
                CancellationTokenRegistration[]? registrations;
                var canceledException = exception as OperationCanceledException;

                lock (_owner._gate)
                {
                    if (_completed || _owner._disposed)
                    {
                        return;
                    }

                    _completed = true;
                    _owner.RemovePendingLocked(_key, this);

                    settledWaiters = _waiters.ToArray();
                    registrations = new CancellationTokenRegistration[settledWaiters.Length];
                    for (var i = 0; i < settledWaiters.Length; i++)
                    {
                        settledWaiters[i].Settled = true;
                        registrations[i] = settledWaiters[i].TakeRegistrationLocked();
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

                    _owner.EnqueueStatsChangedLocked();
                }

                for (var i = 0; i < settledWaiters.Length; i++)
                {
                    registrations[i].Dispose();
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
                    try
                    {
                        _owner.RaiseLoadFailed(_key, exception);
                    }
                    catch
                    {
                        // fire-and-forget 経路でイベント例外が統計通知や未観測タスク例外へ波及しないように隔離する
                    }
                }

                _owner.DrainStatsChangedSafe();
            }

            public override void CancelForDispose()
            {
                Waiter[] settledWaiters;
                CancellationTokenRegistration[] registrations;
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
                    registrations = new CancellationTokenRegistration[settledWaiters.Length];
                    for (var i = 0; i < settledWaiters.Length; i++)
                    {
                        settledWaiters[i].Settled = true;
                        registrations[i] = settledWaiters[i].TakeRegistrationLocked();
                    }

                    _waiters.Clear();
                    shouldCancelCts = BeginCancelInternalCtsLocked();
                }

                for (var i = 0; i < registrations.Length; i++)
                {
                    registrations[i].Dispose();
                }

                try
                {
                    if (shouldCancelCts)
                    {
                        ExecuteCancelInternalCts();
                    }
                }
                finally
                {
                    var disposedException = new ObjectDisposedException(nameof(AssetLoader));
                    for (var i = 0; i < settledWaiters.Length; i++)
                    {
                        settledWaiters[i].Source.TrySetException(disposedException);
                    }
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
                CancellationTokenRegistration registration;

                lock (_owner._gate)
                {
                    if (_completed || waiter.Settled)
                    {
                        return;
                    }

                    waiter.Settled = true;
                    registration = waiter.TakeRegistrationLocked();
                    _waiters.Remove(waiter);
                    _owner._totalCancellations++;

                    if (_waiters.Count == 0)
                    {
                        _completed = true;
                        _owner.RemovePendingLocked(_key, this);
                        shouldCancelCts = BeginCancelInternalCtsLocked();
                    }

                    _owner.EnqueueStatsChangedLocked();
                }

                registration.Dispose();

                try
                {
                    if (shouldCancelCts)
                    {
                        ExecuteCancelInternalCts();
                    }
                }
                finally
                {
                    waiter.Source.TrySetCanceled(token);
                    _owner.DrainStatsChanged();
                }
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

                public CancellationTokenRegistration TakeRegistrationLocked()
                {
                    var registration = _registration;
                    _registration = default;
                    return registration;
                }

                public void Cancel()
                {
                    _pending.OnWaiterCanceled(this, Token);
                }
            }
        }
    }
}
