using System;
using UnityEngine;
using UnityKits.Pooling.Unity;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Pooling.VContainer
{
    public static class VContainerPrefabPoolPolicy
    {
        public static VContainerPrefabPoolPolicyBuilder<T> For<T>(IObjectResolver resolver, T prefab)
            where T : Component
        {
            if (resolver is null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            if (prefab == null)
            {
                throw new ArgumentNullException(nameof(prefab));
            }

            return new VContainerPrefabPoolPolicyBuilder<T>(resolver, prefab);
        }
    }

    public sealed class VContainerPrefabPoolPolicyBuilder<T>
        where T : Component
    {
        private readonly IObjectResolver _resolver;
        private readonly T _prefab;
        private Transform? _activeParent;
        private Transform? _inactiveParent;
        private bool _resetAnimators = true;
        private string? _inactiveRootName;

        internal VContainerPrefabPoolPolicyBuilder(IObjectResolver resolver, T prefab)
        {
            _resolver = resolver;
            _prefab = prefab;
        }

        public VContainerPrefabPoolPolicyBuilder<T> WithActiveParent(Transform? activeParent)
        {
            _activeParent = activeParent;
            return this;
        }

        public VContainerPrefabPoolPolicyBuilder<T> WithInactiveParent(Transform? inactiveParent)
        {
            _inactiveParent = inactiveParent;
            return this;
        }

        public VContainerPrefabPoolPolicyBuilder<T> WithResetAnimators(bool resetAnimators = true)
        {
            _resetAnimators = resetAnimators;
            return this;
        }

        public VContainerPrefabPoolPolicyBuilder<T> WithInactiveRootName(string inactiveRootName)
        {
            if (string.IsNullOrWhiteSpace(inactiveRootName))
            {
                throw new ArgumentException(
                    "Inactive root name must not be empty or whitespace.",
                    nameof(inactiveRootName)
                );
            }

            _inactiveRootName = inactiveRootName;
            return this;
        }

        public VContainerPrefabPoolPolicy<T> Build()
        {
            return new VContainerPrefabPoolPolicy<T>(
                _resolver,
                _prefab,
                _activeParent,
                _inactiveParent,
                _resetAnimators,
                _inactiveRootName
            );
        }

        public ObjectPoolBuilder<T> CreatePool()
        {
            return ObjectPool.Create<T>(Build());
        }
    }

    public sealed class VContainerPrefabPoolPolicy<T> : PrefabPoolPolicy<T>
        where T : Component
    {
        private readonly IObjectResolver _resolver;

        public VContainerPrefabPoolPolicy(
            IObjectResolver resolver,
            T prefab,
            Transform? activeParent = null,
            Transform? inactiveParent = null,
            bool resetAnimators = true,
            string? inactiveRootName = null
        )
            : base(prefab, activeParent, inactiveParent, resetAnimators, inactiveRootName)
        {
            _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        }

        protected override T InstantiatePrefab(T prefab, Transform parent)
        {
            return _resolver.Instantiate(prefab, parent);
        }
    }
}
