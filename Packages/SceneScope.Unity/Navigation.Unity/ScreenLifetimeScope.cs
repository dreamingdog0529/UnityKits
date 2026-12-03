using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace UnityKits.SceneScope.Navigation.Unity
{
    public abstract class ScreenLifetimeScope : LifetimeScope
    {
        private ScopeDefinition? _definition;

        public abstract Type ScreenRouteType { get; }

        public virtual RouteEntryOperations AllowedOperations => RouteEntryOperations.Push | RouteEntryOperations.Replace | RouteEntryOperations.Reset | RouteEntryOperations.Invoke;

        public virtual LowerPresentationPolicy LowerScreenPolicy => LowerPresentationPolicy.Preserve;

        public virtual ScreenInstancePolicy InstancePolicy => ScreenInstancePolicy.Single;

        public ScreenDefinition Definition => _definition ??= new ScopeDefinition(this);

        protected override LifetimeScope FindParent()
        {
            var scene = gameObject.scene;
            if (!scene.IsValid())
                return null!;

            foreach (var root in scene.GetRootGameObjects())
            {
                var scope = root.GetComponentInChildren<SceneLifetimeScope>(true);
                if (scope != null && scope.Container != null)
                    return scope;
            }

            return null!;
        }

        internal abstract CreatedScreen CreateScreen();

        internal ScreenLifetimeScope CreateClone()
        {
            var cloneObject = Instantiate(gameObject, transform.parent);
            cloneObject.SetActive(true);
            return cloneObject.GetComponent<ScreenLifetimeScope>();
        }

        internal void DestroySelf() => Destroy(gameObject);

        private sealed class ScopeDefinition : ScreenDefinition
        {
            private readonly ScreenLifetimeScope _template;

            public ScopeDefinition(ScreenLifetimeScope template) => _template = template;

            public override Type ScreenRouteType => _template.ScreenRouteType;

            public override RouteEntryOperations AllowedOperations => _template.AllowedOperations;

            public override LowerPresentationPolicy LowerScreenPolicy => _template.LowerScreenPolicy;

            public override ScreenInstancePolicy InstancePolicy => _template.InstancePolicy;

            protected override UniTask<CreatedScreen> CreateAsync(CancellationToken cancellationToken)
            {
                var clone = _template.CreateClone();
                try
                {
                    return UniTask.FromResult(clone.CreateScreen());
                }
                catch
                {
                    clone.DestroySelf();
                    throw;
                }
            }
        }
    }

    public abstract class ScreenLifetimeScope<TRoute> : ScreenLifetimeScope
        where TRoute : ScreenRoute
    {
        public sealed override Type ScreenRouteType => typeof(TRoute);

        internal sealed override CreatedScreen CreateScreen()
        {
            var container = Container ?? throw new InvalidOperationException("画面のスコープがまだ構築されていない");
            var handler = container.Resolve<IScreenLifecycleHandler<TRoute>>();
            var presentation = container.ResolveOrDefault<IScreenPresentation>();
            return CreatedScreen.Create(handler, presentation, DestroySelf);
        }
    }

    public abstract class ScreenLifetimeScope<TRoute, TResult> : ScreenLifetimeScope
        where TRoute : ScreenRoute<TResult>
    {
        public sealed override Type ScreenRouteType => typeof(TRoute);

        internal sealed override CreatedScreen CreateScreen()
        {
            var container = Container ?? throw new InvalidOperationException("画面のスコープがまだ構築されていない");
            var handler = container.Resolve<IScreenLifecycleHandler<TRoute, TResult>>();
            var presentation = container.ResolveOrDefault<IScreenPresentation>();
            return CreatedScreen.Create(handler, presentation, DestroySelf);
        }
    }
}
