using System;
using VContainer;

namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// VContainer へ <see cref="MotionRegistry"/> を登録するための Fluent ビルダー。
    /// </summary>
    public sealed class MotionRegistryRegistrationBuilder
    {
        private readonly Options _options;

        internal MotionRegistryRegistrationBuilder(Options options)
        {
            _options = options;
        }

        /// <summary>
        /// 非アクティブエントリの自動回収を開始する初期しきい値を設定する。
        /// </summary>
        public MotionRegistryRegistrationBuilder WithInitialSweepThreshold(int threshold)
        {
            if (threshold < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(threshold),
                    threshold,
                    "Initial sweep threshold must be at least 1."
                );
            }

            _options.InitialSweepThreshold = threshold;
            return this;
        }

        /// <summary>
        /// コールバックからの再入置換を許容する最大深さを設定する。
        /// </summary>
        public MotionRegistryRegistrationBuilder WithMaxReentrancyDepth(int maxDepth)
        {
            if (maxDepth < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDepth),
                    maxDepth,
                    "Max reentrancy depth must be at least 1."
                );
            }

            _options.MaxReentrancyDepth = maxDepth;
            return this;
        }

        /// <summary>
        /// 生成された <see cref="MotionRegistry"/> に対して追加の初期化処理を登録する。
        /// </summary>
        public MotionRegistryRegistrationBuilder Configure(Action<MotionRegistry> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _options.Configure += configure;
            return this;
        }

        internal sealed class Options
        {
            public int? InitialSweepThreshold;
            public int? MaxReentrancyDepth;
            public Action<MotionRegistry>? Configure;
        }
    }

    /// <summary>
    /// VContainer の <see cref="IContainerBuilder"/> へ <see cref="MotionRegistry"/> を登録する拡張メソッド群。
    /// </summary>
    public static class MotionRegistryVContainerExtensions
    {
        /// <summary>
        /// <see cref="MotionRegistry"/> をコンテナへ登録し、Fluent に設定できるビルダーを返す。
        /// スコープ破棄時には <see cref="MotionRegistry.Dispose"/> が自動的に呼ばれ、登録中のアクティブモーションがキャンセルされる。
        /// </summary>
        public static MotionRegistryRegistrationBuilder RegisterMotionRegistry(
            this IContainerBuilder builder,
            Lifetime lifetime = Lifetime.Singleton
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new MotionRegistryRegistrationBuilder.Options();
            builder
                .Register(
                    _ =>
                    {
                        MotionRegistryBuilder factory = MotionRegistry.Create();
                        if (options.InitialSweepThreshold.HasValue)
                        {
                            factory.WithInitialSweepThreshold(options.InitialSweepThreshold.Value);
                        }

                        if (options.MaxReentrancyDepth.HasValue)
                        {
                            factory.WithMaxReentrancyDepth(options.MaxReentrancyDepth.Value);
                        }

                        MotionRegistry registry = factory.Build();
                        options.Configure?.Invoke(registry);
                        return registry;
                    },
                    lifetime
                )
                .AsSelf()
                .As<IMotionSlotRegistryDiagnostics>();

            return new MotionRegistryRegistrationBuilder(options);
        }
    }
}
