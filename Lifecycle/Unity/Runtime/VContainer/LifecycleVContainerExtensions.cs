using System;
using UnityKits.Lifecycle.Unity;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Lifecycle.VContainer
{
    public static class LifecycleVContainerExtensions
    {
        public static void RegisterLifecycle(this IContainerBuilder builder)
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            builder.Register(_ => new AppLifecycle(), Lifetime.Singleton).AsSelf().As<IAppLifecycle>();
            builder.Register(resolver => new UnityAppLifecycleBridge(resolver.Resolve<AppLifecycle>()), Lifetime.Singleton);
            builder.RegisterBuildCallback(resolver => resolver.Resolve<UnityAppLifecycleBridge>());
        }
    }
}
