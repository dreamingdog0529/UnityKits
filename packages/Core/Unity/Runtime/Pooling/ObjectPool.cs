#pragma warning disable CS1591
using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;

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

        public void Rent<TState>(TState state, Action<T, TState> action)
        {
            if (action is null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            using var handle = Rent();
            action(handle.Value, state);
        }

        public TResult Rent<TState, TResult>(TState state, Func<T, TState, TResult> func)
        {
            if (func is null)
            {
                throw new ArgumentNullException(nameof(func));
            }

            using var handle = Rent();
            return func(handle.Value, state);
        }

        public void Prewarm(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "Prewarm count must be non-negative.");
            }

            ThrowIfDisposed();

            var target = Math.Min(count, MaxCapacity);
            var created = false;
            try
            {
                while (_inactive.Count < target)
                {
                    _inactive.Push(new PoolSlot<T>(this, CreateItem()));
                    created = true;
                }
            }
            finally
            {
                if (created)
                {
                    NotifyStatsChanged();
                }
            }
        }

        public void Clear()
        {
            ThrowIfDisposed();

            var destroyed = 0;
            try
            {
                ClearCore(ref destroyed);
            }
            finally
            {
                if (destroyed > 0)
                {
                    NotifyStatsChanged();
                }
            }
        }

        public void TrimExcess(int maxInactive)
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
            List<Exception>? exceptions = null;
            try
            {
                while (_inactive.Count > maxInactive)
                {
                    var slot = _inactive.Pop();
                    destroyed++;
                    try
                    {
                        DestroySlot(slot);
                    }
                    catch (Exception ex)
                    {
                        exceptions ??= new List<Exception>();
                        exceptions.Add(ex);
                    }
                }

                ThrowIfAny(exceptions);
            }
            finally
            {
                if (destroyed > 0)
                {
                    NotifyStatsChanged();
                }
            }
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
                ClearCore(ref destroyed);
            }
            finally
            {
                try
                {
                    if (_policy is IDisposable disposablePolicy)
                    {
                        disposablePolicy.Dispose();
                    }
                }
                finally
                {
                    if (destroyed > 0)
                    {
                        NotifyStatsChanged();
                    }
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
                try
                {
                    _policy.OnReturn(item);
                }
                catch
                {
                    DestroySlot(slot);
                    throw;
                }

                if (!_disposed && _inactive.Count < MaxCapacity)
                {
                    _inactive.Push(slot);
                    Returned?.Invoke(item);
                }
                else
                {
                    try
                    {
                        Returned?.Invoke(item);
                    }
                    finally
                    {
                        DestroySlot(slot);
                    }
                }
            }
            finally
            {
                NotifyStatsChanged();
            }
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

            _countActive++;
            try
            {
                _policy.OnRent(slot.Item);
            }
            catch
            {
                _countActive--;
                try
                {
                    DestroySlot(slot);
                }
                finally
                {
                    NotifyStatsChanged();
                }

                throw;
            }

            if (_disposed)
            {
                _countActive--;
                try
                {
                    DestroySlot(slot);
                }
                finally
                {
                    NotifyStatsChanged();
                }

                throw new ObjectDisposedException(nameof(ObjectPool<T>));
            }

            _totalRented++;
            if (_countActive > _peakActive)
            {
                _peakActive = _countActive;
            }

            var item = slot.Item;
            var generation = slot.Generation;
            var handle = new PooledHandle<T>(slot, generation);
            try
            {
                Rented?.Invoke(item);
                NotifyStatsChanged();
            }
            catch
            {
                RollbackRentedSlot(slot, generation);
                throw;
            }

            return handle;
        }

        private void RollbackRentedSlot(PoolSlot<T> slot, uint generation)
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
                try
                {
                    DestroySlot(slot);
                }
                catch
                {
                    // Preserve the original exception from Rented/StatsChanged.
                }

                TryNotifyStatsChanged();
                return;
            }

            if (!_disposed && _inactive.Count < MaxCapacity)
            {
                _inactive.Push(slot);
            }
            else
            {
                try
                {
                    DestroySlot(slot);
                }
                catch
                {
                    // Preserve the original exception from Rented/StatsChanged.
                }
            }

            TryNotifyStatsChanged();
        }

        private void ClearCore(ref int destroyed)
        {
            List<Exception>? exceptions = null;
            while (_inactive.Count > 0)
            {
                var slot = _inactive.Pop();
                destroyed++;
                try
                {
                    DestroySlot(slot);
                }
                catch (Exception ex)
                {
                    exceptions ??= new List<Exception>();
                    exceptions.Add(ex);
                }
            }

            ThrowIfAny(exceptions);
        }

        private static void ThrowIfAny(List<Exception>? exceptions)
        {
            if (exceptions is null || exceptions.Count == 0)
            {
                return;
            }

            if (exceptions.Count == 1)
            {
                ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
            }

            throw new AggregateException(exceptions);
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

        private void TryNotifyStatsChanged()
        {
            try
            {
                NotifyStatsChanged();
            }
            catch
            {
                // Preserve the original exception during rollback.
            }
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
