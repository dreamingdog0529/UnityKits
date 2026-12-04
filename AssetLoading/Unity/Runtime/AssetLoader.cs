using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.AssetLoading
{
    public sealed class AssetLoader : IDisposable
    {
        private readonly IAssetBackend _backend;
        private readonly Dictionary<AssetKey, Entry> _entries = new();
        private readonly Dictionary<AssetKey, PendingLoad> _pending = new();
        private bool _disposed;

        public AssetLoader(IAssetBackend? backend = null)
        {
            _backend = backend ?? AddressablesAssetBackend.Default;
        }

        public int LoadedCount => _entries.Count;

        public UniTask<AssetLease<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
            where T : UnityEngine.Object
        {
            ThrowIfDisposed();
            ValidateAddress(address);

            if (cancellationToken.IsCancellationRequested)
                return UniTask.FromCanceled<AssetLease<T>>(cancellationToken);

            var key = new AssetKey(address, typeof(T));
            if (_entries.TryGetValue(key, out var cached))
            {
                cached.LeaseCount++;
                return UniTask.FromResult(new AssetLease<T>(this, cached, ((Entry<T>)cached).Asset));
            }

            var created = false;
            PendingLoad<T> pending;
            if (_pending.TryGetValue(key, out var existing))
            {
                pending = (PendingLoad<T>)existing;
            }
            else
            {
                pending = new PendingLoad<T>(this, key);
                _pending[key] = pending;
                created = true;
            }

            // 待機者の登録をバックエンド起動より先に行わないと、同期完了するバックエンドで
            // 完了通知とリース枠の予約が間に合わなくなる
            var task = pending.AddWaiter(cancellationToken);

            if (created)
            {
                if (pending.IsCompleted)
                {
                    pending.DisposeCancellation();
                }
                else
                {
                    RunLoadAsync(address, pending).Forget();
                }
            }

            return task;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            if (_entries.Count > 0)
            {
                var entries = new Entry[_entries.Count];
                _entries.Values.CopyTo(entries, 0);
                _entries.Clear();
                for (var i = 0; i < entries.Length; i++)
                    ReleaseEntry(entries[i]);
            }

            if (_pending.Count > 0)
            {
                var pendings = new PendingLoad[_pending.Count];
                _pending.Values.CopyTo(pendings, 0);
                _pending.Clear();
                for (var i = 0; i < pendings.Length; i++)
                    pendings[i].CancelForDispose();
            }
        }

        internal void ReleaseLease(Entry entry)
        {
            if (entry.Released)
                return;

            entry.LeaseCount--;
            if (entry.LeaseCount > 0)
                return;

            _entries.Remove(entry.Key);
            ReleaseEntry(entry);
        }

        private async UniTaskVoid RunLoadAsync<T>(string address, PendingLoad<T> pending)
            where T : UnityEngine.Object
        {
            try
            {
                var loaded = await _backend.LoadAsync<T>(address, pending.Token);

                if (_disposed || pending.IsCompleted)
                {
                    loaded.Release();
                    return;
                }

                if (loaded.Asset == null)
                {
                    loaded.Release();
                    pending.CompleteException(new InvalidOperationException($"Asset backend returned a null asset for address '{address}'."));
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
                pending.DisposeCancellation();
            }
        }

        private void RemovePending(AssetKey key, PendingLoad pending)
        {
            // 再試行で同じキーへ新しいロードが登録された後に古い側がそれを消さないよう、参照一致のときだけ外す
            if (_pending.TryGetValue(key, out var current) && ReferenceEquals(current, pending))
                _pending.Remove(key);
        }

        private static void ReleaseEntry(Entry entry)
        {
            if (entry.Released)
                return;

            entry.Released = true;
            entry.Release();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(AssetLoader));
        }

        private static void ValidateAddress(string address)
        {
            if (address is null)
                throw new ArgumentNullException(nameof(address));
            if (string.IsNullOrWhiteSpace(address))
                throw new ArgumentException("Address must not be empty or whitespace.", nameof(address));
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
            where T : UnityEngine.Object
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

        private sealed class PendingLoad<T> : PendingLoad
            where T : UnityEngine.Object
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

            public UniTask<AssetLease<T>> AddWaiter(CancellationToken cancellationToken)
            {
                var source = new UniTaskCompletionSource<AssetLease<T>>();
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
                    return;
                }

                var entry = new Entry<T>(_key, loaded) { LeaseCount = waiterCount };
                _owner._entries[_key] = entry;

                for (var i = 0; i < waiterCount; i++)
                {
                    var waiter = _waiters[i];
                    waiter.Settled = true;
                    waiter.Registration.Dispose();
                }

                for (var i = 0; i < waiterCount; i++)
                    _waiters[i].Source.TrySetResult(new AssetLease<T>(_owner, entry, loaded.Asset));

                _waiters.Clear();
            }

            public void CompleteException(Exception exception)
            {
                if (_completed)
                    return;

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
                for (var i = 0; i < waiterCount; i++)
                {
                    if (canceledException is not null)
                        _waiters[i].Source.TrySetCanceled(canceledException.CancellationToken);
                    else
                        _waiters[i].Source.TrySetException(exception);
                }

                _waiters.Clear();
            }

            public override void CancelForDispose()
            {
                if (_completed)
                    return;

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
                    _waiters[i].Source.TrySetException(disposedException);

                _waiters.Clear();
            }

            public void DisposeCancellation()
            {
                if (_ctsDisposed)
                    return;

                _ctsDisposed = true;
                _cts.Dispose();
            }

            private void OnWaiterCanceled(Waiter waiter, CancellationToken token)
            {
                if (_completed || waiter.Settled)
                    return;

                waiter.Settled = true;
                _waiters.Remove(waiter);
                waiter.Registration.Dispose();

                if (_waiters.Count == 0)
                {
                    _completed = true;
                    _owner.RemovePending(_key, this);
                    CancelInternalCts();
                }

                waiter.Source.TrySetCanceled(token);
            }

            private void CancelInternalCts()
            {
                if (_ctsCanceled || _ctsDisposed)
                    return;

                _ctsCanceled = true;
                _cts.Cancel();
            }

            private sealed class Waiter
            {
                private readonly PendingLoad<T> _pending;
                private readonly CancellationToken _token;

                public Waiter(PendingLoad<T> pending, UniTaskCompletionSource<AssetLease<T>> source, CancellationToken token)
                {
                    _pending = pending;
                    Source = source;
                    _token = token;
                }

                public UniTaskCompletionSource<AssetLease<T>> Source { get; }
                public CancellationTokenRegistration Registration { get; set; }
                public bool Settled { get; set; }

                public void Cancel()
                {
                    _pending.OnWaiterCanceled(this, _token);
                }
            }
        }

        internal readonly struct AssetKey : IEquatable<AssetKey>
        {
            public AssetKey(string address, Type type)
            {
                Address = address;
                Type = type;
            }

            public string Address { get; }
            public Type Type { get; }

            public bool Equals(AssetKey other)
            {
                return Type == other.Type && string.Equals(Address, other.Address, StringComparison.Ordinal);
            }

            public override bool Equals(object? obj)
            {
                return obj is AssetKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(StringComparer.Ordinal.GetHashCode(Address), Type);
            }
        }
    }
}
