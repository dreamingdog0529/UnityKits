using System;
using System.Threading;

namespace UnityKits.Foundation.Pooling
{
    public sealed class ObjectPool<T>
        where T : class
    {
        private const int DefaultRetainedPerProcessor = 2;

        private readonly IPooledObjectPolicy<T> _policy;
        private readonly T?[] _items;
        private T? _firstItem;

        public ObjectPool(IPooledObjectPolicy<T> policy)
            : this(policy, Environment.ProcessorCount * DefaultRetainedPerProcessor - 1) { }

        public ObjectPool(IPooledObjectPolicy<T> policy, int maximumRetained)
        {
            Throw.IfArgumentNull(policy);

            if (maximumRetained <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumRetained), maximumRetained, "Maximum retained must be a positive number.");
            }

            _policy = policy;
            _items = new T?[maximumRetained - 1];
        }

        public int MaximumRetained => _items.Length + 1;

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

        public PooledObjectLease<T> Lease()
        {
            return new PooledObjectLease<T>(this, Get());
        }
    }
}
