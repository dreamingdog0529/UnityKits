using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace UnityKits.AssetLoading
{
    /// <summary>
    /// 読み込んだアセットの保持権を表す参照カウント付きリース。
    /// </summary>
    public sealed class AssetLease<T> : IDisposable
        where T : class
    {
        private readonly AssetLoader _owner;
        private AssetLoader.Entry? _entry;
        private T? _asset;

        internal AssetLease(AssetLoader owner, AssetLoader.Entry entry, T asset)
        {
            _owner = owner;
            _entry = entry;
            _asset = asset;
            Address = entry.Key.Address;
        }

        public string Address { get; }

        public bool IsValid => Volatile.Read(ref _entry) is { Released: false };

        public T Asset
        {
            get
            {
                var entry = Volatile.Read(ref _entry);
                var asset = Volatile.Read(ref _asset);
                if (entry is not { Released: false } || asset is null)
                {
                    throw new ObjectDisposedException(nameof(AssetLease<T>));
                }

                return asset;
            }
        }

        public bool TryGetAsset([NotNullWhen(true)] out T? asset)
        {
            var entry = Volatile.Read(ref _entry);
            var localAsset = Volatile.Read(ref _asset);
            if (entry is { Released: false } && localAsset is not null)
            {
                asset = localAsset;
                return true;
            }

            asset = null;
            return false;
        }

        /// <summary>
        /// 同一キャッシュエントリの参照カウントを増やし、独立して破棄可能な新しいリースを発行する。
        /// </summary>
        public AssetLease<T> Retain()
        {
            var entry = Volatile.Read(ref _entry);
            var asset = Volatile.Read(ref _asset);
            if (entry is not { Released: false } || asset is null)
            {
                throw new ObjectDisposedException(nameof(AssetLease<T>));
            }

            return _owner.RetainEntry<T>(entry, asset);
        }

        public void Dispose()
        {
            var entry = Interlocked.Exchange(ref _entry, null);
            if (entry is null)
            {
                return;
            }

            Volatile.Write(ref _asset, null);
            _owner.ReleaseLease(entry);
        }
    }

    /// <summary>
    /// 複数の <see cref="AssetLease{T}"/> をまとめて保持・一括解放するグループ。
    /// </summary>
    public sealed class AssetLeaseGroup<T> : IReadOnlyList<AssetLease<T>>, IDisposable
        where T : class
    {
        private readonly AssetLease<T>[] _leases;
        private int _disposed;

        internal AssetLeaseGroup(AssetLease<T>[] leases)
        {
            _leases = leases;
        }

        public int Count => _leases.Length;

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public AssetLease<T> this[int index] => _leases[index];

        public IEnumerator<AssetLease<T>> GetEnumerator()
        {
            return ((IEnumerable<AssetLease<T>>)_leases).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return _leases.GetEnumerator();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            List<Exception>? exceptions = null;
            for (var i = _leases.Length - 1; i >= 0; i--)
            {
                try
                {
                    _leases[i].Dispose();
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
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
                }

                throw new AggregateException(exceptions);
            }
        }
    }
}
