using System;
using System.Threading;
using Microsoft.Extensions.ObjectPool;

namespace UnityKits.Foundation.Pooling
{
    public sealed class PooledObjectLease<T> : IDisposable
        where T : class
    {
        private ObjectPool<T>? _pool;

        internal PooledObjectLease(ObjectPool<T> pool, T value)
        {
            _pool = pool;
            Value = value;
        }

        public T Value { get; }

        public void Dispose()
        {
            ObjectPool<T>? pool = Interlocked.Exchange(ref _pool, null);
            pool?.Return(Value);
        }
    }
}
