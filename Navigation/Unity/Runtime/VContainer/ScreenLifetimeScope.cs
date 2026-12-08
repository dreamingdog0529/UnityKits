using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityKits.Navigation.Unity;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.VContainer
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
            try
            {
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
            catch
            {
                clone.DestroySelf();
                throw;
            }
        }

        internal (Screen Screen, IScreenPresentation Presentation) ResolveScreenAndPresentation()
        {
            var container = Container
                ?? throw new InvalidOperationException("The screen LifetimeScope container has not been built.");
            var screen = container.Resolve<Screen>();
            var presentation = container.ResolveOrDefault<IScreenPresentation>()
                ?? new GameObjectScreenPresentation(gameObject);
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

    public static class ScreenRegistrationVContainerExtensions
    {
        public static ScreenRegistration FromScope(ScreenLifetimeScope template, LifetimeScope? parentScope = null)
        {
            if (template == null)
                throw new ArgumentNullException(nameof(template));

            var routeType = template.RouteType;
            if (routeType is null || !typeof(ScreenRoute).IsAssignableFrom(routeType))
            {
                throw new ArgumentException(
                    $"The route type '{routeType?.FullName ?? "null"}' must derive from {nameof(ScreenRoute)}.",
                    nameof(template)
                );
            }

            return ScreenRegistration.Create(routeType, _ =>
            {
                var clone = template.CreateClone(parentScope);
                try
                {
                    var (screen, presentation) = clone.ResolveScreenAndPresentation();
                    return new ValueTask<(Screen, IScreenPresentation?, Action?)>(
                        (screen, presentation, clone.DestroySelf)
                    );
                }
                catch
                {
                    clone.DestroySelf();
                    throw;
                }
            });
        }

        public static ScreenNavigatorBuilder AddScope(
            this ScreenNavigatorBuilder builder,
            ScreenLifetimeScope template,
            LifetimeScope? parentScope = null
        )
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));

            return builder.Add(FromScope(template, parentScope));
        }
    }
}
