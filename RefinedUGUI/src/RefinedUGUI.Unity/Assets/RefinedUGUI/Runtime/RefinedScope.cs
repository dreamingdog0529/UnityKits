using System.Collections.Generic;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace UnityKits.RefinedUGUI
{
    public class RefinedScope : LifetimeScope
    {
        private readonly HashSet<MonoBehaviour> _injectedComponents = new();

        private bool _destroyed;

        protected sealed override void Configure(IContainerBuilder builder)
        {
            builder.Register<RefinedScope>(_ => this, Lifetime.Scoped);
            ConfigureScope(builder);
        }

        protected virtual void ConfigureScope(IContainerBuilder builder) { }

        protected override LifetimeScope FindParent()
        {
            var ancestor = transform.parent;
            while (ancestor != null)
            {
                if (ancestor.TryGetComponent(out LifetimeScope scope))
                    return scope;

                ancestor = ancestor.parent;
            }

            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                foreach (var scope in root.GetComponentsInChildren<LifetimeScope>(true))
                {
                    if (scope != this && scope is not RefinedScope)
                        return scope;
                }
            }

            return null;
        }

        protected override void Awake()
        {
            base.Awake();
            InjectSubtree();
        }

        protected override void OnDestroy()
        {
            _destroyed = true;
            base.OnDestroy();
        }

        public void InjectSubtree()
        {
            if (_destroyed || Container == null)
                return;

            _injectedComponents.RemoveWhere(static injected => injected == null);
            InjectSubtree(transform, true);
        }

        internal static RefinedScope FindNearest(Transform transform)
        {
            var current = transform;
            while (current != null)
            {
                if (current.TryGetComponent(out RefinedScope scope))
                    return scope;

                current = current.parent;
            }

            return null;
        }

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void OnTransformChildrenChanged()
        {
            InjectSubtree();
        }
#pragma warning restore UNT0021

        private void InjectSubtree(Transform node, bool isScopeRoot)
        {
            if (!isScopeRoot && node.TryGetComponent(out RefinedScope _))
                return;

            foreach (var behaviour in node.gameObject.GetComponents<MonoBehaviour>())
            {
                if (behaviour != null && _injectedComponents.Add(behaviour))
                {
                    Container.Inject(behaviour);
                }
            }

            for (var i = 0; i < node.childCount; i++)
            {
                InjectSubtree(node.GetChild(i), false);
            }
        }
    }
}
