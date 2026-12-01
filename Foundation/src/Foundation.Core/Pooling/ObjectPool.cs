using System;
using System.Threading;

namespace Foundation.Pooling
{
    /// <summary>
    /// Microsoft.Extensions.ObjectPool の DefaultObjectPool と同じ設計のプール。
    /// 保持する数には上限があり、上限を超えた返却は（ポリシーの後始末を受けたうえで）
    /// 捨てられる。スレッドセーフ。
    /// </summary>
    /// <typeparam name="T">プールするオブジェクトの型。</typeparam>
    public sealed class ObjectPool<T>
        where T : class
    {
        // Microsoft.Extensions.ObjectPool の既定（ProcessorCount * 2 - 1）と同じ倍率。
        private const int DefaultRetainedPerProcessor = 2;

        private readonly IPooledObjectPolicy<T> _policy;
        private readonly T?[] _items;
        private T? _firstItem;

        /// <summary>保持上限は ProcessorCount * 2 - 1 になる。</summary>
        public ObjectPool(IPooledObjectPolicy<T> policy)
            : this(policy, Environment.ProcessorCount * DefaultRetainedPerProcessor - 1) { }

        public ObjectPool(IPooledObjectPolicy<T> policy, int maximumRetained)
        {
            Throw.IfArgumentNull(policy);

            if (maximumRetained <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maximumRetained),
                    maximumRetained,
                    "Maximum retained must be a positive number."
                );
            }

            _policy = policy;
            _items = new T?[maximumRetained - 1];
        }

        /// <summary>プールに保持できる最大の数。</summary>
        public int MaximumRetained => _items.Length + 1;

        /// <summary>プールから 1 つ取る。空ならポリシーが新しく作る。</summary>
        public T Get()
        {
            T? item = _firstItem;
            if (item == null || Interlocked.CompareExchange(ref _firstItem, null, item) != item)
            {
                lock (_items)
                {
                    for (int i = 0; i < _items.Length; i++)
                    {
                        item = _items[i];
                        if (item != null)
                        {
                            _items[i] = null;
                            return item;
                        }
                    }
                }

                item = _policy.Create();
            }

            return item;
        }

        /// <summary>
        /// オブジェクトをプールへ返す。まずポリシーの後始末が走り、
        /// ポリシーが false を返したものと、上限を超えたものは残らない。
        /// </summary>
        public void Return(T obj)
        {
            Throw.IfArgumentNull(obj);

            if (!_policy.Return(obj))
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _firstItem, obj, null) == null)
            {
                return;
            }

            lock (_items)
            {
                for (int i = 0; i < _items.Length; i++)
                {
                    if (_items[i] == null)
                    {
                        _items[i] = obj;
                        return;
                    }
                }
            }
        }

        /// <summary>
        /// 返却し忘れと二重返却を防ぐリースとして 1 つ取る。
        /// リースを Dispose するとオブジェクトがプールへ戻る。
        /// </summary>
        public PooledObjectLease<T> Lease()
        {
            return new PooledObjectLease<T>(this, Get());
        }
    }
}
