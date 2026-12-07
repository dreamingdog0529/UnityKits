using System;
using VContainer;

namespace UnityKits.Lifecycle.VContainer
{
    public static class LifecycleVContainerExtensions
    {
        public static IContainerBuilder RegisterLifecycle(
            this IContainerBuilder builder,
            Action<AppLifecycle>? configure = null
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            builder
                .Register(
                    _ =>
                    {
                        var lifecycle = new AppLifecycle();
                        configure?.Invoke(lifecycle);
                        return lifecycle;
                    },
                    Lifetime.Singleton
                )
                .AsSelf()
                .As<IAppLifecycle>();
            builder.Register(
                resolver => new UnityAppLifecycleBridge(resolver.Resolve<AppLifecycle>()),
                Lifetime.Singleton
            );
            builder.RegisterBuildCallback(resolver => resolver.Resolve<UnityAppLifecycleBridge>());

            return builder;
        }
    }
}
