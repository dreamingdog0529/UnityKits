using System;
using System.Threading;

namespace Foundation.Pooling
{
    /// <summary>
    /// <see cref="ObjectPool{T}"/> から借りたオブジェクトのリース。
    /// Dispose でプールへ返す。2 回 Dispose しても返却は 1 回だけ。
    /// Dispose したあとは <see cref="Value"/> を使わないこと。
    /// </summary>
    /// <typeparam name="T">借りたオブジェクトの型。</typeparam>
    public sealed class PooledObjectLease<T> : IDisposable
        where T : class
    {
        private ObjectPool<T>? _pool;

        internal PooledObjectLease(ObjectPool<T> pool, T value)
        {
            _pool = pool;
            Value = value;
        }

        /// <summary>借りているオブジェクト。</summary>
        public T Value { get; }

        public void Dispose()
        {
            ObjectPool<T>? pool = Interlocked.Exchange(ref _pool, null);
            pool?.Return(Value);
        }
    }
}
