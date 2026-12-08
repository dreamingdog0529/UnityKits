using System;
using UnityKits.SignalRouter.Unity;
using VContainer;
using VContainer.Unity;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// Provides VContainer registration extensions for <see cref="UnitySignalHost"/> and <see cref="SignalHost"/>.
    /// </summary>
    public static class SignalRouterVContainerExtensions
    {
        /// <summary>
        /// Registers <see cref="UnitySignalHost"/>, <see cref="SignalHost"/>, and the frame entry point as singletons.
        /// </summary>
        /// <param name="builder">The VContainer builder.</param>
        /// <param name="configure">An optional delegate to configure <see cref="UnitySignalHostBuilder"/>.</param>
        /// <returns>The <see cref="IContainerBuilder"/> for chaining.</returns>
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
