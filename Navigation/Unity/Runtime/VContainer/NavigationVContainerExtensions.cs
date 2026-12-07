using System;
using Microsoft.Extensions.Logging;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.VContainer
{
    public static class NavigationVContainerExtensions
    {
        public static IContainerBuilder RegisterNavigation(
            this IContainerBuilder builder,
            LifetimeScope rootScope,
            SceneLoadOptions defaultOptions = default
        )
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (rootScope == null)
                throw new ArgumentNullException(nameof(rootScope));

            builder
                .Register(_ => new VContainerSceneBackend(rootScope), Lifetime.Singleton)
                .As<ISceneBackend>()
                .AsSelf();
            builder
                .Register(
                    resolver => new SceneNavigator(
                        resolver.Resolve<ISceneBackend>(),
                        defaultOptions,
                        resolver.ResolveOrDefault<ILogger<SceneNavigator>>()
                    ),
                    Lifetime.Singleton
                )
                .As<ISceneNavigator>()
                .AsSelf();

            return builder;
        }

        public static IContainerBuilder RegisterNavigation(
            this IContainerBuilder builder,
            ISceneBackend backend,
            SceneLoadOptions defaultOptions = default
        )
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (backend is null)
                throw new ArgumentNullException(nameof(backend));

            builder.RegisterInstance(backend).As<ISceneBackend>();
            builder
                .Register(
                    resolver => new SceneNavigator(
                        resolver.Resolve<ISceneBackend>(),
                        defaultOptions,
                        resolver.ResolveOrDefault<ILogger<SceneNavigator>>()
                    ),
                    Lifetime.Singleton
                )
                .As<ISceneNavigator>()
                .AsSelf();

            return builder;
        }
    }
}
