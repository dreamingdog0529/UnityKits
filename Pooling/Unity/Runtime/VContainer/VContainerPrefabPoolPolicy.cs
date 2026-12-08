using System;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Pooling.VContainer
{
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
            : base(ValidateArgs(resolver, prefab), activeParent, inactiveParent, resetAnimators, inactiveRootName)
        {
            _resolver = resolver;
        }

        protected override T InstantiatePrefab(T prefab, Transform parent)
        {
            return _resolver.Instantiate(prefab, parent);
        }

        private static T ValidateArgs(IObjectResolver resolver, T prefab)
        {
            if (resolver is null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            if (prefab == null)
            {
                throw new ArgumentNullException(nameof(prefab));
            }

            return prefab;
        }
    }
}
