#pragma warning disable CS1591
using System;

namespace UnityKits.Pooling
{
    public static class ObjectPool
    {
        public static ObjectPoolBuilder<T> Create<T>(IPooledObjectPolicy<T> policy)
            where T : class
        {
            if (policy is null)
            {
                throw new ArgumentNullException(nameof(policy));
            }

            return new ObjectPoolBuilder<T>(policy);
        }

        public static ObjectPoolBuilder<T> Create<T>(Func<T> factory)
            where T : class
        {
            if (factory is null)
            {
                throw new ArgumentNullException(nameof(factory));
            }

            return new ObjectPoolBuilder<T>(factory);
        }

        public static ObjectPoolBuilder<T> Create<T>()
            where T : class, new()
        {
            return new ObjectPoolBuilder<T>(static () => new T());
        }
    }

    public sealed class ObjectPoolBuilder<T>
        where T : class
    {
        private readonly IPooledObjectPolicy<T>? _policy;
        private readonly Func<T>? _factory;
        private Action<T>? _onRent;
        private Action<T>? _onReturn;
        private Action<T>? _onDestroy;
        private int _maxCapacity = ObjectPool<T>.DefaultMaxCapacity;
        private int _maxActive = ObjectPool<T>.UnboundedMaxActive;
        private int _prewarmCount;

        internal ObjectPoolBuilder(IPooledObjectPolicy<T> policy)
        {
            _policy = policy;
        }

        internal ObjectPoolBuilder(Func<T> factory)
        {
            _factory = factory;
        }

        public ObjectPoolBuilder<T> WithMaxCapacity(int maxCapacity)
        {
            if (maxCapacity < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxCapacity),
                    maxCapacity,
                    "Max capacity must be non-negative."
                );
            }

            _maxCapacity = maxCapacity;
            return this;
        }

        public ObjectPoolBuilder<T> WithMaxActive(int maxActive)
        {
            if (maxActive < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxActive),
                    maxActive,
                    "Max active count must be at least 1."
                );
            }

            _maxActive = maxActive;
            return this;
        }

        public ObjectPoolBuilder<T> WithPrewarm(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "Prewarm count must be non-negative.");
            }

            _prewarmCount = count;
            return this;
        }

        public ObjectPoolBuilder<T> OnRent(Action<T> onRent)
        {
            if (onRent is null)
            {
                throw new ArgumentNullException(nameof(onRent));
            }

            _onRent += onRent;
            return this;
        }

        public ObjectPoolBuilder<T> OnReturn(Action<T> onReturn)
        {
            if (onReturn is null)
            {
                throw new ArgumentNullException(nameof(onReturn));
            }

            _onReturn += onReturn;
            return this;
        }

        public ObjectPoolBuilder<T> OnDestroy(Action<T> onDestroy)
        {
            if (onDestroy is null)
            {
                throw new ArgumentNullException(nameof(onDestroy));
            }

            _onDestroy += onDestroy;
            return this;
        }

        public ObjectPool<T> Build()
        {
            IPooledObjectPolicy<T> effectivePolicy;
            if (_policy is not null)
            {
                effectivePolicy =
                    _onRent is null && _onReturn is null && _onDestroy is null
                        ? _policy
                        : new CallbackWrappingPolicy<T>(_policy, _onRent, _onReturn, _onDestroy);
            }
            else
            {
                effectivePolicy = new DelegatePooledObjectPolicy<T>(_factory!, _onRent, _onReturn, _onDestroy);
            }

            var pool = new ObjectPool<T>(effectivePolicy, _maxCapacity, _maxActive);
            if (_prewarmCount > 0)
            {
                try
                {
                    pool.Prewarm(_prewarmCount);
                }
                catch
                {
                    pool.Dispose();
                    throw;
                }
            }

            return pool;
        }
    }
}
