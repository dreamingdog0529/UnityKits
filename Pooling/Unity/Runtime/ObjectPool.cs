using System;
using System.Collections.Generic;

namespace UnityKits.Pooling
{
    public sealed class ObjectPool<T> : IDisposable
        where T : class
    {
        public const int DefaultMaxCapacity = 128;
        public const int UnboundedMaxActive = int.MaxValue;

        private readonly IPooledObjectPolicy<T> _policy;
        private readonly Stack<PoolSlot<T>> _inactive = new();
        private int _countActive;
        private int _peakActive;
        private long _totalRented;
        private long _totalCreated;
        private long _totalDestroyed;
        private bool _disposed;

        public ObjectPool(
            IPooledObjectPolicy<T> policy,
            int maxCapacity = DefaultMaxCapacity,
            int maxActive = UnboundedMaxActive
        )
        {
            _policy = policy ?? throw new ArgumentNullException(nameof(policy));
            if (maxCapacity < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxCapacity),
                    maxCapacity,
                    "Max capacity must be non-negative."
                );
            }

            if (maxActive < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxActive),
                    maxActive,
                    "Max active count must be at least 1."
                );
            }

            MaxCapacity = maxCapacity;
            MaxActive = maxActive;
        }

        public int CountInactive => _inactive.Count;

        public int CountActive => _countActive;

        public int CountAll => _countActive + _inactive.Count;

        public int MaxCapacity { get; }

        public int MaxActive { get; }

        public int PeakActive => _peakActive;

        public long TotalRented => _totalRented;

        public long TotalCreated => _totalCreated;

        public long TotalDestroyed => _totalDestroyed;

        public bool IsDisposed => _disposed;

        public event Action<PoolStats>? StatsChanged;

        public event Action<T>? Rented;

        public event Action<T>? Returned;

        public PoolStats GetStats()
        {
            return new PoolStats(
                _countActive,
                _inactive.Count,
                MaxCapacity,
                MaxActive,
                _peakActive,
                _totalRented,
                _totalCreated,
                _totalDestroyed
            );
        }

        public PooledHandle<T> Rent()
        {
            ThrowIfDisposed();

            if (_countActive >= MaxActive)
            {
                throw new InvalidOperationException(
                    $"ObjectPool<{typeof(T).Name}> reached its maximum active limit ({MaxActive})."
                );
            }

            return RentCore();
        }

        public bool TryRent(out PooledHandle<T> handle)
        {
            if (_disposed || _countActive >= MaxActive)
            {
                handle = default;
                return false;
            }

            handle = RentCore();
            return true;
        }

        public void Rent(Action<T> action)
        {
            if (action is null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            using var handle = Rent();
            action(handle.Value);
        }

        public TResult Rent<TResult>(Func<T, TResult> func)
        {
            if (func is null)
            {
                throw new ArgumentNullException(nameof(func));
            }

            using var handle = Rent();
            return func(handle.Value);
        }

        public ObjectPool<T> Prewarm(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "Prewarm count must be non-negative.");
            }

            ThrowIfDisposed();

            var target = Math.Min(count, MaxCapacity);
            var created = false;
            while (_inactive.Count < target)
            {
                _inactive.Push(new PoolSlot<T>(this, CreateItem()));
                created = true;
            }

            if (created)
            {
                NotifyStatsChanged();
            }

            return this;
        }

        public ObjectPool<T> Clear()
        {
            ThrowIfDisposed();

            if (ClearCore() > 0)
            {
                NotifyStatsChanged();
            }

            return this;
        }

        public ObjectPool<T> TrimExcess(int maxInactive)
        {
            if (maxInactive < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxInactive),
                    maxInactive,
                    "Max inactive count must be non-negative."
                );
            }

            ThrowIfDisposed();

            var destroyed = 0;
            try
            {
                while (_inactive.Count > maxInactive)
                {
                    var slot = _inactive.Pop();
                    DestroySlot(slot);
                    destroyed++;
                }
            }
            finally
            {
                if (destroyed > 0)
                {
                    NotifyStatsChanged();
                }
            }

            return this;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var destroyed = 0;
            try
            {
                destroyed = ClearCore();
            }
            finally
            {
                if (_policy is IDisposable disposablePolicy)
                {
                    disposablePolicy.Dispose();
                }

                if (destroyed > 0)
                {
                    NotifyStatsChanged();
                }
            }
        }

        internal void Return(PoolSlot<T> slot, uint generation)
        {
            if (slot.Generation != generation)
            {
                return;
            }

            slot.AdvanceGeneration();
            _countActive--;
            var item = slot.Item;

            try
            {
                _policy.OnReturn(item);
            }
            catch
            {
                DestroySlot(slot);
                NotifyStatsChanged();
                throw;
            }

            if (!_disposed && _inactive.Count < MaxCapacity)
            {
                _inactive.Push(slot);
            }
            else
            {
                DestroySlot(slot);
            }

            Returned?.Invoke(item);
            NotifyStatsChanged();
        }

        private PooledHandle<T> RentCore()
        {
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
                DestroySlot(slot);
                NotifyStatsChanged();
                throw;
            }

            _countActive++;
            _totalRented++;
            if (_countActive > _peakActive)
            {
                _peakActive = _countActive;
            }

            var item = slot.Item;
            var handle = new PooledHandle<T>(slot, slot.Generation);
            Rented?.Invoke(item);
            NotifyStatsChanged();
            return handle;
        }

        private int ClearCore()
        {
            var destroyed = 0;
            while (_inactive.Count > 0)
            {
                var slot = _inactive.Pop();
                DestroySlot(slot);
                destroyed++;
            }

            return destroyed;
        }

        private T CreateItem()
        {
            var item = _policy.Create();
            if (item is null)
            {
                throw new InvalidOperationException("The policy returned null from Create.");
            }

            _totalCreated++;
            return item;
        }

        private void DestroySlot(PoolSlot<T> slot)
        {
            var item = slot.Item;
            slot.Item = null!;
            _totalDestroyed++;
            _policy.OnDestroy(item);
        }

        private void NotifyStatsChanged()
        {
            StatsChanged?.Invoke(GetStats());
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(ObjectPool<T>));
            }
        }
    }
}
