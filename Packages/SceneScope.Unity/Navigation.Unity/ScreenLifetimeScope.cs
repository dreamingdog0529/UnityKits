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

        public virtual RouteEntryOperations Operations => RouteEntryOperations.Push | RouteEntryOperations.Replace | RouteEntryOperations.Reset | RouteEntryOperations.Invoke;

        public virtual LowerPresentationPolicy LowerPolicy => LowerPresentationPolicy.Preserve;

        public virtual ScreenInstancePolicy InstancePolicy => ScreenInstancePolicy.Single;

        public ScreenDefinition Definition => _definition ??= new ScopeDefinition(this);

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

            public override RouteEntryOperations Operations => _template.Operations;

            public override LowerPresentationPolicy LowerPolicy => _template.LowerPolicy;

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
