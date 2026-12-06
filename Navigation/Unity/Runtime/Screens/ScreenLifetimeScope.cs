using System;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    public abstract class ScreenLifetimeScope : LifetimeScope
    {
        private LifetimeScope? _explicitParent;

        public abstract Type RouteType { get; }

        protected sealed override void Configure(IContainerBuilder builder)
        {
            RegisterScreen(builder);
            ConfigureScreen(builder);
        }

        protected virtual void RegisterScreen(IContainerBuilder builder) { }

        protected virtual void ConfigureScreen(IContainerBuilder builder) { }

        protected override LifetimeScope FindParent()
        {
            if (_explicitParent != null)
                return _explicitParent;

            var scene = gameObject.scene;
            if (!scene.IsValid())
                return null!;

            foreach (var root in scene.GetRootGameObjects())
            {
                var scope = root.GetComponentInChildren<SceneLifetimeScope>(true);
                if (scope != null && scope.Container is not null)
                    return scope;
            }

            return null!;
        }

        internal ScreenLifetimeScope CreateClone(LifetimeScope? parentScope = null)
        {
            if (parentScope != null && gameObject.activeSelf)
            {
                using (LifetimeScope.EnqueueParent(parentScope))
                {
                    return InstantiateAndBuildClone(parentScope);
                }
            }

            return InstantiateAndBuildClone(parentScope);
        }

        private ScreenLifetimeScope InstantiateAndBuildClone(LifetimeScope? parentScope)
        {
            var cloneObject = Instantiate(gameObject, transform.parent);
            var clone = cloneObject.GetComponent<ScreenLifetimeScope>();
            if (parentScope != null)
            {
                clone._explicitParent = parentScope;
            }

            cloneObject.SetActive(true);
            if (clone.Container is null)
            {
                clone.Build();
            }

            return clone;
        }

        internal (Screen Screen, IScreenPresentation Presentation) ResolveScreenAndPresentation()
        {
            var container = Container ?? throw new InvalidOperationException("The screen LifetimeScope container has not been built.");
            var screen = container.Resolve<Screen>();
            var presentation = container.ResolveOrDefault<IScreenPresentation>() ?? new GameObjectScreenPresentation(gameObject);
            return (screen, presentation);
        }

        internal void DestroySelf()
        {
            if (Application.isPlaying)
            {
                Destroy(gameObject);
            }
            else
            {
                DestroyImmediate(gameObject);
            }
        }
    }

    public abstract class ScreenLifetimeScope<TRoute, TScreen> : ScreenLifetimeScope
        where TRoute : ScreenRoute
        where TScreen : Screen<TRoute>
    {
        public sealed override Type RouteType => typeof(TRoute);

        protected sealed override void RegisterScreen(IContainerBuilder builder)
        {
            builder.Register<TScreen>(Lifetime.Singleton).As<Screen>().AsSelf();
        }
    }
}
