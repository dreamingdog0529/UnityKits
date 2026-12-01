#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Assets
{
    /// <inheritdoc cref="IAssetLoader"/>
    public sealed class AssetLoader : ISceneAssetLoader, ISharedAssetLoader
    {
        private readonly IAssetBackend _backend;
        private readonly Dictionary<(string Address, Type Type), Entry> _entries = new();
        private readonly Dictionary<(string Address, Type Type), PendingLoad> _pending = new();
        private bool _disposed;

        public AssetLoader(IAssetBackend backend)
        {
            if (backend is null)
                throw new ArgumentNullException(nameof(backend));
            _backend = backend;
        }

        public int LoadedCount => _entries.Count;

        public async UniTask<T> LoadAsync<T>(string address, CancellationToken cancellation = default)
            where T : UnityEngine.Object
        {
            var entry = await GetOrLoadEntryAsync<T>(address, forLease: false, cancellation);
            return (T)entry.Handle.Asset;
        }

        public async UniTask<IAssetLease<T>> AcquireAsync<T>(string address, CancellationToken cancellation = default)
            where T : UnityEngine.Object
        {
            var entry = await GetOrLoadEntryAsync<T>(address, forLease: true, cancellation);
            return new AssetLease<T>(this, entry);
        }

        public bool Release<T>(string address)
            where T : UnityEngine.Object
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(address))
                throw new ArgumentException("Address must not be empty", nameof(address));

            var key = (address, typeof(T));
            if (!_entries.TryGetValue(key, out var entry))
                return false;
            if (!entry.CacheHeld)
                return false;

            entry.CacheHeld = false;
            ReleaseIfUnreferenced(entry);
            return true;
        }

        public void ReleaseAll()
        {
            ThrowIfDisposed();
            ReleaseAllCore();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            // リースが残っているアセットも含め、このローダが発行した所有は全てここで終わる
            foreach (var entry in _entries.Values)
                ReleaseEntry(entry);
            _entries.Clear();
        }

        private async UniTask<Entry> GetOrLoadEntryAsync<T>(string address, bool forLease, CancellationToken cancellation)
            where T : UnityEngine.Object
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(address))
                throw new ArgumentException("Address must not be empty", nameof(address));

            var key = (address, typeof(T));
            if (_entries.TryGetValue(key, out var cached))
            {
                if (forLease)
                    cached.LeaseCount++;
                else
                    cached.CacheHeld = true;
                return cached;
            }

            var created = false;
            if (!_pending.TryGetValue(key, out var pending))
            {
                // 同じ組の同時ロードが実ロードを重ねないよう、進行中のロードを完了ソース経由で共有する
                pending = new PendingLoad();
                _pending[key] = pending;
                created = true;
            }

            // 所有はロードの完了を待つ側が相乗りした時点で予約する。完了後に数えると、
            // 先に再開した待機者がリースを破棄した時点で、まだ再開していない待機者の分まで解放されてしまう。
            // ロード開始より前に予約するのも同じ理由で、バックエンドが同期的に完了すると
            // 開始したその場でエントリが作られ、予約が間に合わなくなる
            if (forLease)
                pending.ReservedLeases++;
            else
                pending.CacheHoldReserved = true;

            if (created)
                RunLoadAsync<T>(address, key, pending, cancellation).Forget();

            try
            {
                return await pending.Source.Task;
            }
            finally
            {
                // 失敗した待機者の再試行が新しいロードを登録した後に、古い待機者の後片付けが
                // それを消してしまわないよう、自分が待ったロードが登録中のものと一致するときだけ外す
                if (_pending.TryGetValue(key, out var current) && ReferenceEquals(current, pending))
                    _pending.Remove(key);
            }
        }

        private async UniTaskVoid RunLoadAsync<T>(string address, (string Address, Type Type) key, PendingLoad pending, CancellationToken cancellation)
            where T : UnityEngine.Object
        {
            try
            {
                var handle = await _backend.LoadAsync<T>(address, cancellation);

                // ロード中に破棄された場合は、キャッシュせずその場で解放する
                if (_disposed)
                {
                    handle.Dispose();
                    pending.Source.TrySetException(new ObjectDisposedException(nameof(AssetLoader)));
                    return;
                }

                var entry = new Entry(key, handle) { LeaseCount = pending.ReservedLeases, CacheHeld = pending.CacheHoldReserved };
                _entries[key] = entry;
                pending.Source.TrySetResult(entry);
            }
            catch (Exception exception)
            {
                pending.Source.TrySetException(exception);
            }
        }

        private void ReleaseAllCore()
        {
            // 解放で辞書から外れることがあるため、走査はコピーに対して行う
            foreach (var entry in new List<Entry>(_entries.Values))
            {
                entry.CacheHeld = false;
                ReleaseIfUnreferenced(entry);
            }
        }

        private void ReleaseLease(Entry entry)
        {
            if (entry.HandleReleased)
                return;

            entry.LeaseCount--;
            ReleaseIfUnreferenced(entry);
        }

        private void ReleaseIfUnreferenced(Entry entry)
        {
            if (entry.HandleReleased)
                return;
            if (entry.LeaseCount > 0 || entry.CacheHeld)
                return;

            _entries.Remove(entry.Key);
            ReleaseEntry(entry);
        }

        private static void ReleaseEntry(Entry entry)
        {
            if (entry.HandleReleased)
                return;

            entry.HandleReleased = true;
            entry.Handle.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(AssetLoader));
        }

        private sealed class PendingLoad
        {
            public UniTaskCompletionSource<Entry> Source { get; } = new();
            public int ReservedLeases { get; set; }
            public bool CacheHoldReserved { get; set; }
        }

        private sealed class Entry
        {
            public Entry((string Address, Type Type) key, IAssetHandle handle)
            {
                Key = key;
                Handle = handle;
            }

            public (string Address, Type Type) Key { get; }
            public IAssetHandle Handle { get; }
            public int LeaseCount { get; set; }
            public bool CacheHeld { get; set; }
            public bool HandleReleased { get; set; }
        }

        private sealed class AssetLease<T> : IAssetLease<T>
            where T : UnityEngine.Object
        {
            private readonly AssetLoader _owner;
            private Entry? _entry;

            public AssetLease(AssetLoader owner, Entry entry)
            {
                _owner = owner;
                _entry = entry;
            }

            public T Asset
            {
                get
                {
                    if (_entry is not { } entry || entry.HandleReleased)
                    {
                        throw new ObjectDisposedException(nameof(AssetLease<T>));
                    }

                    return (T)entry.Handle.Asset;
                }
            }

            public void Dispose()
            {
                if (_entry is not { } entry)
                    return;

                _entry = null;
                _owner.ReleaseLease(entry);
            }
        }
    }
}
