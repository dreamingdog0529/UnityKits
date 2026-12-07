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
