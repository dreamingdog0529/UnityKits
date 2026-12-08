using System;
using System.Collections.Generic;
using UnityEngine;
using VContainer;

namespace UnityKits.Pooling.VContainer
{
    public static class PoolingVContainerExtensions
    {
        public static ObjectPoolRegistrationBuilder<T> RegisterObjectPool<T>(
            this IContainerBuilder builder,
            IPooledObjectPolicy<T> policy,
            Lifetime lifetime = Lifetime.Singleton
        )
            where T : class
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (policy is null)
            {
                throw new ArgumentNullException(nameof(policy));
            }

            if (lifetime != Lifetime.Singleton)
            {
                throw new ArgumentException(
                    "RegisterObjectPool with a pre-created policy instance only supports Lifetime.Singleton. Use the policyFactory overload for Scoped or Transient lifetimes.",
                    nameof(lifetime)
                );
            }

            return builder.RegisterObjectPool(_ => policy, lifetime);
        }

        public static ObjectPoolRegistrationBuilder<T> RegisterObjectPool<T>(
            this IContainerBuilder builder,
            Func<IObjectResolver, IPooledObjectPolicy<T>> policyFactory,
            Lifetime lifetime = Lifetime.Singleton
        )
            where T : class
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (policyFactory is null)
            {
                throw new ArgumentNullException(nameof(policyFactory));
            }

            var options = new ObjectPoolRegistrationOptions<T>();
            builder.Register(
                resolver =>
                {
                    var policy = policyFactory(resolver);
                    return options.CreatePool(policy);
                },
                lifetime
            );

            return new ObjectPoolRegistrationBuilder<T>(options);
        }

        public static PrefabPoolRegistrationBuilder<T> RegisterPrefabPool<T>(
            this IContainerBuilder builder,
            T prefab,
            Lifetime lifetime = Lifetime.Singleton
        )
            where T : Component
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (prefab == null)
            {
                throw new ArgumentNullException(nameof(prefab));
            }

            var options = new PrefabPoolRegistrationOptions<T>(prefab);
            builder.Register(resolver => options.CreatePool(resolver), lifetime);
            return new PrefabPoolRegistrationBuilder<T>(options);
        }
    }

    public sealed class ObjectPoolRegistrationBuilder<T>
        where T : class
    {
        private readonly ObjectPoolRegistrationOptions<T> _options;

        internal ObjectPoolRegistrationBuilder(ObjectPoolRegistrationOptions<T> options)
        {
            _options = options;
        }

        public ObjectPoolRegistrationBuilder<T> WithMaxCapacity(int maxCapacity)
        {
            _options.SetMaxCapacity(maxCapacity);
            return this;
        }

        public ObjectPoolRegistrationBuilder<T> WithMaxActive(int maxActive)
        {
            _options.SetMaxActive(maxActive);
            return this;
        }

        public ObjectPoolRegistrationBuilder<T> WithPrewarm(int count)
        {
            _options.SetPrewarm(count);
            return this;
        }

        public ObjectPoolRegistrationBuilder<T> Configure(Action<ObjectPool<T>> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _options.AddConfigure(configure);
            return this;
        }
    }

    public sealed class PrefabPoolRegistrationBuilder<T>
        where T : Component
    {
        private readonly PrefabPoolRegistrationOptions<T> _options;

        internal PrefabPoolRegistrationBuilder(PrefabPoolRegistrationOptions<T> options)
        {
            _options = options;
        }

        public PrefabPoolRegistrationBuilder<T> WithActiveParent(Transform? activeParent)
        {
            _options.ActiveParent = activeParent;
            return this;
        }

        public PrefabPoolRegistrationBuilder<T> WithInactiveParent(Transform? inactiveParent)
        {
            _options.InactiveParent = inactiveParent;
            return this;
        }

        public PrefabPoolRegistrationBuilder<T> WithResetAnimators(bool resetAnimators = true)
        {
            _options.ResetAnimators = resetAnimators;
            return this;
        }

        public PrefabPoolRegistrationBuilder<T> WithInactiveRootName(string inactiveRootName)
        {
            if (inactiveRootName is null)
            {
                throw new ArgumentNullException(nameof(inactiveRootName));
            }

            if (string.IsNullOrWhiteSpace(inactiveRootName))
            {
                throw new ArgumentException(
                    "Inactive root name must not be empty or whitespace.",
                    nameof(inactiveRootName)
                );
            }

            _options.InactiveRootName = inactiveRootName;
            return this;
        }

        public PrefabPoolRegistrationBuilder<T> WithMaxCapacity(int maxCapacity)
        {
            _options.PoolOptions.SetMaxCapacity(maxCapacity);
            return this;
        }

        public PrefabPoolRegistrationBuilder<T> WithMaxActive(int maxActive)
        {
            _options.PoolOptions.SetMaxActive(maxActive);
            return this;
        }

        public PrefabPoolRegistrationBuilder<T> WithPrewarm(int count)
        {
            _options.PoolOptions.SetPrewarm(count);
            return this;
        }

        public PrefabPoolRegistrationBuilder<T> Configure(Action<ObjectPool<T>> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _options.PoolOptions.AddConfigure(configure);
            return this;
        }
    }

    internal sealed class ObjectPoolRegistrationOptions<T>
        where T : class
    {
        private List<Action<ObjectPool<T>>>? _configurers;

        public int MaxCapacity { get; private set; } = ObjectPool<T>.DefaultMaxCapacity;

        public int MaxActive { get; private set; } = ObjectPool<T>.UnboundedMaxActive;

        public int PrewarmCount { get; private set; }

        public void SetMaxCapacity(int maxCapacity)
        {
            if (maxCapacity < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxCapacity),
                    maxCapacity,
                    "Max capacity must be non-negative."
                );
            }

            MaxCapacity = maxCapacity;
        }

        public void SetMaxActive(int maxActive)
        {
            if (maxActive < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxActive),
                    maxActive,
                    "Max active count must be at least 1."
                );
            }

            MaxActive = maxActive;
        }

        public void SetPrewarm(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "Prewarm count must be non-negative.");
            }

            PrewarmCount = count;
        }

        public void AddConfigure(Action<ObjectPool<T>> configure)
        {
            _configurers ??= new List<Action<ObjectPool<T>>>(2);
            _configurers.Add(configure);
        }

        public ObjectPool<T> CreatePool(IPooledObjectPolicy<T> policy)
        {
            var pool = new ObjectPool<T>(policy, MaxCapacity, MaxActive);
            try
            {
                if (PrewarmCount > 0)
                {
                    pool.Prewarm(PrewarmCount);
                }

                if (_configurers is not null)
                {
                    for (var i = 0; i < _configurers.Count; i++)
                    {
                        _configurers[i](pool);
                    }
                }

                return pool;
            }
            catch
            {
                pool.Dispose();
                throw;
            }
        }
    }

    internal sealed class PrefabPoolRegistrationOptions<T>
        where T : Component
    {
        private readonly T _prefab;

        public PrefabPoolRegistrationOptions(T prefab)
        {
            _prefab = prefab;
        }

        public Transform? ActiveParent { get; set; }

        public Transform? InactiveParent { get; set; }

        public bool ResetAnimators { get; set; } = true;

        public string? InactiveRootName { get; set; }

        public ObjectPoolRegistrationOptions<T> PoolOptions { get; } = new();

        public ObjectPool<T> CreatePool(IObjectResolver resolver)
        {
            var policy = new VContainerPrefabPoolPolicy<T>(
                resolver,
                _prefab,
                ActiveParent,
                InactiveParent,
                ResetAnimators,
                InactiveRootName
            );
            try
            {
                return PoolOptions.CreatePool(policy);
            }
            catch
            {
                policy.Dispose();
                throw;
            }
        }
    }
}
