using System;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    public abstract class ScreenLifetimeScope : LifetimeScope
    {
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

        internal ScreenLifetimeScope CreateClone()
        {
            var cloneObject = Instantiate(gameObject, transform.parent);
            cloneObject.SetActive(true);
            var clone = cloneObject.GetComponent<ScreenLifetimeScope>();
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
