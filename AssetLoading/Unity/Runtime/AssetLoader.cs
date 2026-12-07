using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.AssetLoading
{
    /// <summary>
    /// 参照カウントと共有キャッシュ、同時読み込みの重複排除を備えたアセットローダ。
    /// </summary>
    public sealed class AssetLoader : IAssetLoader
    {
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

        public int LoadedCount => _entries.Count;

        public int PendingCount => _pending.Count;

        public bool IsDisposed => _disposed;

        public event Action<AssetLoaderStats>? StatsChanged;

        public event Action<AssetLoadEvent>? AssetLoaded;

        public event Action<AssetReleaseEvent>? AssetReleased;

        public event Action<AssetLoadFailureEvent>? LoadFailed;

        public AssetLoaderStats GetStats()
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

        public IReadOnlyList<AssetEntrySnapshot> GetLoadedEntries()
        {
            if (_entries.Count == 0)
            {
                return Array.Empty<AssetEntrySnapshot>();
            }

            var list = new List<AssetEntrySnapshot>(_entries.Count);
            CopyLoadedEntries(list);
            return list;
        }

        public void CopyLoadedEntries(List<AssetEntrySnapshot> destination)
        {
            if (destination is null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            destination.Clear();
            foreach (var entry in _entries.Values)
            {
                destination.Add(new AssetEntrySnapshot(entry.Key, entry.LeaseCount));
            }
        }

        public bool IsLoaded<T>(string address)
            where T : class
        {
            ValidateAddress(address);
            return !_disposed && _entries.ContainsKey(new AssetKey(address, typeof(T)));
        }

        public bool IsPending<T>(string address)
            where T : class
        {
            ValidateAddress(address);
            return !_disposed && _pending.ContainsKey(new AssetKey(address, typeof(T)));
        }

        public bool TryAcquireCached<T>(string address, [NotNullWhen(true)] out AssetLease<T>? lease)
            where T : class
        {
            ThrowIfDisposed();
            ValidateAddress(address);

            var key = new AssetKey(address, typeof(T));
            if (_entries.TryGetValue(key, out var cached))
            {
                cached.LeaseCount++;
                _totalLeaseCount++;
                _cacheHits++;
                RaiseStatsChanged();
                lease = new AssetLease<T>(this, cached, ((Entry<T>)cached).Asset);
                return true;
            }

            lease = null;
            return false;
        }

        public ValueTask<AssetLease<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
            where T : class
        {
            ThrowIfDisposed();
            ValidateAddress(address);

            if (cancellationToken.IsCancellationRequested)
            {
                _totalCancellations++;
                RaiseStatsChanged();
                return new ValueTask<AssetLease<T>>(Task.FromCanceled<AssetLease<T>>(cancellationToken));
            }

            var key = new AssetKey(address, typeof(T));
            if (_entries.TryGetValue(key, out var cached))
            {
                cached.LeaseCount++;
                _totalLeaseCount++;
                _cacheHits++;
                RaiseStatsChanged();
                return new ValueTask<AssetLease<T>>(new AssetLease<T>(this, cached, ((Entry<T>)cached).Asset));
            }

            var created = false;
            PendingLoad<T> pending;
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
            var task = pending.AddWaiter(cancellationToken);
            RaiseStatsChanged();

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

            return new ValueTask<AssetLease<T>>(task);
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

            var addressList = new List<string>();
            foreach (var address in addresses)
            {
                ValidateAddress(address);
                addressList.Add(address);
            }

            if (addressList.Count == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return new AssetLeaseGroup<T>(Array.Empty<AssetLease<T>>());
            }

            var tasks = new Task<AssetLease<T>>[addressList.Count];
            for (var i = 0; i < addressList.Count; i++)
            {
                tasks[i] = LoadAsync<T>(addressList[i], cancellationToken).AsTask();
            }

            try
            {
                var leases = await Task.WhenAll(tasks).ConfigureAwait(false);
                return new AssetLeaseGroup<T>(leases);
            }
            catch
            {
                // 一部成功したリースがあれば確実に解放してリークを防ぐ
                for (var i = 0; i < tasks.Length; i++)
                {
                    var task = tasks[i];
                    if (task.Status == TaskStatus.RanToCompletion)
                    {
                        task.Result.Dispose();
                    }
                    else if (!task.IsCompleted)
                    {
                        _ = task.ContinueWith(
                            static completed =>
                            {
                                if (completed.Status == TaskStatus.RanToCompletion)
                                {
                                    completed.Result.Dispose();
                                }
                            },
                            CancellationToken.None,
                            TaskContinuationOptions.ExecuteSynchronously,
                            TaskScheduler.Default
                        );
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

            using var lease = await LoadAsync<T>(address, cancellationToken).ConfigureAwait(false);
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

            using var lease = await LoadAsync<T>(address, cancellationToken).ConfigureAwait(false);
            return func(lease.Asset);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var changed = false;

            if (_entries.Count > 0)
            {
                var entries = new Entry[_entries.Count];
                _entries.Values.CopyTo(entries, 0);
                _entries.Clear();
                _totalLeaseCount = 0;
                changed = true;
                for (var i = 0; i < entries.Length; i++)
                {
                    ReleaseEntry(entries[i], releasedByDispose: true);
                }
            }

            if (_pending.Count > 0)
            {
                var pendings = new PendingLoad[_pending.Count];
                _pending.Values.CopyTo(pendings, 0);
                _pending.Clear();
                changed = true;
                for (var i = 0; i < pendings.Length; i++)
                {
                    pendings[i].CancelForDispose();
                }
            }

            if (changed)
            {
                RaiseStatsChanged();
            }
        }

        internal AssetLease<T> RetainEntry<T>(Entry entry, T asset)
            where T : class
        {
            entry.LeaseCount++;
            _totalLeaseCount++;
            RaiseStatsChanged();
            return new AssetLease<T>(this, entry, asset);
        }

        internal void ReleaseLease(Entry entry)
        {
            if (entry.Released)
            {
                return;
            }

            entry.LeaseCount--;
            _totalLeaseCount--;
            if (entry.LeaseCount > 0)
            {
                RaiseStatsChanged();
                return;
            }

            _entries.Remove(entry.Key);
            ReleaseEntry(entry, releasedByDispose: false);
            RaiseStatsChanged();
        }

        private async Task RunLoadAsync<T>(string address, PendingLoad<T> pending)
            where T : class
        {
            try
            {
                var loaded = await _backend.LoadAsync<T>(address, pending.Token).ConfigureAwait(false);

                if (_disposed || pending.IsCompleted)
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

        private void RemovePending(AssetKey key, PendingLoad pending)
        {
            // 再試行で同じキーへ新しいロードが登録された後に古い側がそれを消さないよう、参照一致のときだけ外す
            if (_pending.TryGetValue(key, out var current) && ReferenceEquals(current, pending))
            {
                _pending.Remove(key);
            }
        }

        private void ReleaseEntry(Entry entry, bool releasedByDispose)
        {
            if (entry.Released)
            {
                return;
            }

            entry.Released = true;
            _totalReleases++;
            entry.Release();
            AssetReleased?.Invoke(new AssetReleaseEvent(entry.Key, releasedByDispose));
        }

        private void RaiseStatsChanged()
        {
            StatsChanged?.Invoke(GetStats());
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
            private bool _ctsDisposed;

            public PendingLoad(AssetLoader owner, AssetKey key)
            {
                _owner = owner;
                _key = key;
            }

            public bool IsCompleted => _completed;

            public CancellationToken Token => _cts.Token;

            public Task<AssetLease<T>> AddWaiter(CancellationToken cancellationToken)
            {
                var source = new TaskCompletionSource<AssetLease<T>>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var waiter = new Waiter(this, source, cancellationToken);
                _waiters.Add(waiter);

                if (cancellationToken.CanBeCanceled)
                {
                    var registration = cancellationToken.Register(static state => ((Waiter)state!).Cancel(), waiter);
                    if (waiter.Settled)
                    {
                        registration.Dispose();
                    }
                    else
                    {
                        waiter.Registration = registration;
                    }
                }

                return source.Task;
            }

            public void CompleteSuccess(LoadedAsset<T> loaded)
            {
                if (_completed)
                {
                    loaded.Release();
                    return;
                }

                _completed = true;
                _owner.RemovePending(_key, this);

                var waiterCount = _waiters.Count;
                if (waiterCount == 0)
                {
                    loaded.Release();
                    _owner.RaiseStatsChanged();
                    return;
                }

                var entry = new Entry<T>(_key, loaded) { LeaseCount = waiterCount };
                _owner._entries[_key] = entry;
                _owner._totalLeaseCount += waiterCount;

                for (var i = 0; i < waiterCount; i++)
                {
                    var waiter = _waiters[i];
                    waiter.Settled = true;
                    waiter.Registration.Dispose();
                }

                _owner.RaiseAssetLoaded(_key, waiterCount);
                _owner.RaiseStatsChanged();

                for (var i = 0; i < waiterCount; i++)
                {
                    _waiters[i].Source.TrySetResult(new AssetLease<T>(_owner, entry, loaded.Asset));
                }

                _waiters.Clear();
            }

            public void CompleteException(Exception exception)
            {
                if (_completed)
                {
                    return;
                }

                _completed = true;
                _owner.RemovePending(_key, this);

                var waiterCount = _waiters.Count;
                for (var i = 0; i < waiterCount; i++)
                {
                    var waiter = _waiters[i];
                    waiter.Settled = true;
                    waiter.Registration.Dispose();
                }

                var canceledException = exception as OperationCanceledException;
                if (canceledException is not null)
                {
                    _owner._totalCancellations++;
                }
                else
                {
                    _owner._totalFailures++;
                    _owner.RaiseLoadFailed(_key, exception);
                }

                _owner.RaiseStatsChanged();

                for (var i = 0; i < waiterCount; i++)
                {
                    if (canceledException is not null)
                    {
                        _waiters[i].Source.TrySetCanceled(canceledException.CancellationToken);
                    }
                    else
                    {
                        _waiters[i].Source.TrySetException(exception);
                    }
                }

                _waiters.Clear();
            }

            public override void CancelForDispose()
            {
                if (_completed)
                {
                    return;
                }

                _completed = true;
                _owner.RemovePending(_key, this);

                var waiterCount = _waiters.Count;
                for (var i = 0; i < waiterCount; i++)
                {
                    var waiter = _waiters[i];
                    waiter.Settled = true;
                    waiter.Registration.Dispose();
                }

                CancelInternalCts();

                var disposedException = new ObjectDisposedException(nameof(AssetLoader));
                for (var i = 0; i < waiterCount; i++)
                {
                    _waiters[i].Source.TrySetException(disposedException);
                }

                _waiters.Clear();
            }

            public void Dispose()
            {
                if (_ctsDisposed)
                {
                    return;
                }

                _ctsDisposed = true;
                _cts.Dispose();
            }

            private void OnWaiterCanceled(Waiter waiter, CancellationToken token)
            {
                if (_completed || waiter.Settled)
                {
                    return;
                }

                waiter.Settled = true;
                _waiters.Remove(waiter);
                waiter.Registration.Dispose();
                _owner._totalCancellations++;

                if (_waiters.Count == 0)
                {
                    _completed = true;
                    _owner.RemovePending(_key, this);
                    CancelInternalCts();
                }

                _owner.RaiseStatsChanged();
                waiter.Source.TrySetCanceled(token);
            }

            private void CancelInternalCts()
            {
                if (_ctsCanceled || _ctsDisposed)
                {
                    return;
                }

                _ctsCanceled = true;
                _cts.Cancel();
            }

            private sealed class Waiter
            {
                private readonly PendingLoad<T> _pending;
                private readonly CancellationToken _token;

                public Waiter(
                    PendingLoad<T> pending,
                    TaskCompletionSource<AssetLease<T>> source,
                    CancellationToken token
                )
                {
                    _pending = pending;
                    Source = source;
                    _token = token;
                }

                public TaskCompletionSource<AssetLease<T>> Source { get; }

                public CancellationTokenRegistration Registration { get; set; }

                public bool Settled { get; set; }

                public void Cancel()
                {
                    _pending.OnWaiterCanceled(this, _token);
                }
            }
        }
    }
}
