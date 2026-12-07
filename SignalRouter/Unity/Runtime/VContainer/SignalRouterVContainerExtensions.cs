using System;
using UnityKits.SignalRouter.Unity;
using VContainer;
using VContainer.Unity;

namespace UnityKits.SignalRouter
{
    public static class SignalRouterVContainerExtensions
    {
        public static IContainerBuilder RegisterSignalRouter(
            this IContainerBuilder builder,
            Action<UnitySignalHostBuilder>? configure = null
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            builder.Register(
                _ =>
                {
                    var hostBuilder = UnitySignalHost.Create();
                    configure?.Invoke(hostBuilder);
                    return hostBuilder.Build();
                },
                Lifetime.Singleton
            );
            builder.Register(resolver => resolver.Resolve<UnitySignalHost>().Host, Lifetime.Singleton);
            builder.RegisterEntryPoint<SignalRouterEntryPoint>(Lifetime.Singleton);
            return builder;
        }
    }
}
