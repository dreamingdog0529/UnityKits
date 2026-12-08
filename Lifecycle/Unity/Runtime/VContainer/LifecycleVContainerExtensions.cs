using System;
using VContainer;

namespace UnityKits.Lifecycle.VContainer
{
    /// <summary>VContainer へライフサイクル関連の型を登録する拡張メソッド群</summary>
    public static class LifecycleVContainerExtensions
    {
        /// <summary>
        /// <see cref="AppLifecycle"/>（<see cref="IAppLifecycle"/> および具象型自身）と <see cref="UnityAppLifecycleBridge"/> を Singleton 登録し、コンテナ構築時にブリッジを起動
        /// </summary>
        /// <remarks>
        /// <see cref="UnityAppLifecycleBridge"/> が具象型 <see cref="AppLifecycle"/> への状態通知を必要とするため <c>AsSelf()</c> でも登録
        /// </remarks>
        /// <param name="builder">登録先のコンテナビルダー</param>
        /// <param name="configure">生成直後の <see cref="AppLifecycle"/> を初期構成する任意コールバック</param>
        /// <returns>メソッドチェーン用のコンテナビルダー</returns>
        /// <exception cref="ArgumentNullException"><paramref name="builder"/> が <see langword="null"/> の場合</exception>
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
