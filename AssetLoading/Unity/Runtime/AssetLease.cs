using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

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

        public bool IsValid => _entry is { Released: false };

        public T Asset
        {
            get
            {
                if (_entry is not { Released: false })
                {
                    throw new ObjectDisposedException(nameof(AssetLease<T>));
                }

                return _asset!;
            }
        }

        public bool TryGetAsset([NotNullWhen(true)] out T? asset)
        {
            if (_entry is { Released: false })
            {
                asset = _asset!;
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
            if (_entry is not { Released: false } entry)
            {
                throw new ObjectDisposedException(nameof(AssetLease<T>));
            }

            return _owner.RetainEntry<T>(entry, _asset!);
        }

        public void Dispose()
        {
            if (_entry is not { } entry)
            {
                return;
            }

            _entry = null;
            _asset = null;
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
        private bool _disposed;

        internal AssetLeaseGroup(AssetLease<T>[] leases)
        {
            _leases = leases;
        }

        public int Count => _leases.Length;

        public bool IsDisposed => _disposed;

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
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (var i = _leases.Length - 1; i >= 0; i--)
            {
                _leases[i].Dispose();
            }
        }
    }
}
