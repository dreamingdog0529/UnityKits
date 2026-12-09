using System;
using UnityKits.Debug.Signals;
using UnityKits.Debug.Unity;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Debug.VContainer
{
    public static class DebugVContainerExtensions
    {
        public static IContainerBuilder RegisterDebug(
            this IContainerBuilder builder,
            Action<UnityDebugHostBuilder>? configure = null
        )
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));

            builder.Register<DebugSectionRegistry>(Lifetime.Singleton);
            builder.Register<DebugControlRegistry>(Lifetime.Singleton);
            builder.Register(
                r => new DebugHub(r.Resolve<DebugSectionRegistry>(), r.Resolve<DebugControlRegistry>()),
                Lifetime.Singleton
            );
            builder.Register(
                r =>
                {
                    var hostBuilder = UnityDebugHost.Create().WithDebugHub(r.Resolve<DebugHub>());
                    configure?.Invoke(hostBuilder);
                    return hostBuilder.Build();
                },
                Lifetime.Singleton
            );
            // SignalHost は UnityDebugHost が唯一所有し Dispose するため、
            // VContainer の IDisposable 追跡対象にならない Lifetime.Transient で同一インスタンスを転送する。
            builder.Register(r => r.Resolve<UnityDebugHost>().Signals, Lifetime.Transient);
            builder.RegisterEntryPoint<DebugHostEntryPoint>(Lifetime.Singleton);
            return builder;
        }
    }
}
