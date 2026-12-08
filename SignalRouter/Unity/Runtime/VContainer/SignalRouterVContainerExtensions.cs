using System;
using UnityKits.SignalRouter.Unity;
using VContainer;
using VContainer.Unity;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// <see cref="UnitySignalHost"/> と <see cref="SignalHost"/> 向けの VContainer 登録拡張を提供する。
    /// </summary>
    public static class SignalRouterVContainerExtensions
    {
        /// <summary>
        /// <see cref="UnitySignalHost"/>、<see cref="SignalHost"/> とフレームのエントリーポイントをシングルトンとして登録する。
        /// </summary>
        /// <param name="builder">VContainer のビルダー。</param>
        /// <param name="configure"><see cref="UnitySignalHostBuilder"/> を構成する任意のデリゲート。</param>
        /// <returns>チェーン用の <see cref="IContainerBuilder"/> を返す。</returns>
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
