using System;
using System.Collections.Generic;

namespace UnityKits.Pooling
{
    public sealed class ObjectPool<T> : IDisposable
        where T : class
    {
        public const int DefaultMaxCapacity = 128;

        private readonly IPooledObjectPolicy<T> _policy;
        private readonly Stack<PoolSlot<T>> _inactive = new();
        private int _countActive;
        private bool _disposed;

        public ObjectPool(IPooledObjectPolicy<T> policy, int maxCapacity = DefaultMaxCapacity)
        {
            _policy = policy ?? throw new ArgumentNullException(nameof(policy));
            if (maxCapacity < 0)
                throw new ArgumentOutOfRangeException(nameof(maxCapacity));

            MaxCapacity = maxCapacity;
        }

        public int CountInactive => _inactive.Count;

        public int CountActive => _countActive;

        public int MaxCapacity { get; }

        public PooledHandle<T> Rent()
        {
            ThrowIfDisposed();

            PoolSlot<T> slot;
            if (_inactive.Count > 0)
            {
                slot = _inactive.Pop();
            }
            else
            {
                slot = new PoolSlot<T>(this, CreateItem());
            }

            try
            {
                _policy.OnRent(slot.Item);
            }
            catch
            {
                _policy.OnDestroy(slot.Item);
                slot.Item = null!;
                throw;
            }

            _countActive++;
            return new PooledHandle<T>(slot, slot.Generation);
        }

        public void Prewarm(int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count));

            ThrowIfDisposed();

            var target = Math.Min(count, MaxCapacity);
            while (_inactive.Count < target)
                _inactive.Push(new PoolSlot<T>(this, CreateItem()));
        }

        public void Clear()
        {
            ThrowIfDisposed();
            ClearCore();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            try
            {
                ClearCore();
            }
            finally
            {
                if (_policy is IDisposable disposablePolicy)
                    disposablePolicy.Dispose();
            }
        }

        internal void Return(PoolSlot<T> slot, uint generation)
        {
            if (slot.Generation != generation)
                return;

            slot.AdvanceGeneration();
            _countActive--;

            try
            {
                _policy.OnReturn(slot.Item);
            }
            catch
            {
                _policy.OnDestroy(slot.Item);
                slot.Item = null!;
                throw;
            }

            if (!_disposed && _inactive.Count < MaxCapacity)
            {
                _inactive.Push(slot);
            }
            else
            {
                _policy.OnDestroy(slot.Item);
                slot.Item = null!;
            }
        }

        private void ClearCore()
        {
            while (_inactive.Count > 0)
            {
                var slot = _inactive.Pop();
                _policy.OnDestroy(slot.Item);
                slot.Item = null!;
            }
        }

        private T CreateItem()
        {
            var item = _policy.Create();
            if (item == null)
                throw new InvalidOperationException("The policy returned null from Create.");

            return item;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(ObjectPool<T>));
        }
    }
}
