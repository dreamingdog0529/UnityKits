using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using VContainer;

namespace UnityKits.Logging
{
    /// <summary>
    /// VContainer の <see cref="IContainerBuilder"/> へロギング基盤を登録する拡張メソッド群。
    /// </summary>
    public static class LoggingVContainerExtensions
    {
        /// <summary>
        /// <see cref="LogLevelFilter"/>、<see cref="LogBuffer"/>、<see cref="ILoggerFactory"/>、およびオープンジェネリック <see cref="ILogger{TCategoryName}"/> を Singleton 登録します。
        /// </summary>
        /// <param name="builder">登録先の VContainer ビルダー。</param>
        /// <param name="configure">ロギング構成を行う任意のデリゲート。</param>
        /// <returns>チェーン呼び出し用の <paramref name="builder"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="builder"/> が <see langword="null"/> の場合、またはローリングファイル有効時に <see cref="RollingFileLoggerOptions.FileNamePrefix"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException"><see cref="LoggingOptions.BufferCapacity"/> やローリングファイル容量設定が 0 以下の場合。</exception>
        /// <exception cref="ArgumentException">ローリングファイル有効時に <see cref="RollingFileLoggerOptions.LogDirectory"/> が空白文字のみ、または <see cref="RollingFileLoggerOptions.FileNamePrefix"/> が不正な場合。</exception>
        /// <remarks>
        /// ローリングファイル有効時に <see cref="RollingFileLoggerOptions.LogDirectory"/> が <see langword="null"/> の場合、Unity 環境では <see cref="ILoggerFactory"/> 解決時に既定パス（<c>UnityLoggingPaths.DefaultLogDirectory</c>）へ補完されます。
        /// また、オープンジェネリック <see cref="ILogger{TCategoryName}"/> の生成には <see cref="Activator.CreateInstance(Type, object[])"/> を用いるため、IL2CPP 環境では値型カテゴリに対して AOT 制約があり、参照型カテゴリでの利用を前提とします。
        /// </remarks>
        public static IContainerBuilder RegisterLogging(
            this IContainerBuilder builder,
            Action<LoggingOptions>? configure = null
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new LoggingOptions();
            configure?.Invoke(options);

            if (options.BufferCapacity <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options.BufferCapacity),
                    options.BufferCapacity,
                    "BufferCapacity must be greater than zero."
                );
            }

            if (options.EnableRollingFile)
            {
                options.RollingFile.Validate(allowEmptyDirectory: true);
            }

            var minimumLevel = options.MinimumLevel;
            var categoryLevels = new Dictionary<string, LogLevel>(options.CategoryLevels, StringComparer.Ordinal);
            var bufferCapacity = options.BufferCapacity;
            var enableRollingFile = options.EnableRollingFile;
            var logDirectory = options.RollingFile.LogDirectory;
            var maxTotalBytes = options.RollingFile.MaxTotalBytes;
            var rollingSizeKB = options.RollingFile.RollingSizeKB;
            var rollingInterval = options.RollingFile.RollingInterval;
            var fileNamePrefix = options.RollingFile.FileNamePrefix;
            var rollingTimeProvider = options.RollingFile.TimeProvider ?? options.TimeProvider;
            var configureZLogger = options.RollingFile.ConfigureZLogger;
            var bufferTimeProvider = options.TimeProvider;
            var configureBuilder = options.ConfigureBuilder;

            builder.Register<LogLevelFilter>(
                _ =>
                {
                    var filter = new LogLevelFilter(minimumLevel);
                    foreach (var pair in categoryLevels)
                    {
                        filter.SetCategoryLevel(pair.Key, pair.Value);
                    }

                    return filter;
                },
                Lifetime.Singleton
            );
            builder.Register<LogBuffer>(_ => new LogBuffer(bufferCapacity), Lifetime.Singleton);
            builder.Register<ILoggerFactory>(
                resolver =>
                    LoggerFactory.Create(logging =>
                    {
                        logging.AddLogLevelFilter(resolver.Resolve<LogLevelFilter>());
                        logging.AddLogBuffer(resolver.Resolve<LogBuffer>(), bufferTimeProvider);
                        if (enableRollingFile)
                        {
                            logging.AddRollingFile(rolling =>
                            {
                                rolling.LogDirectory = logDirectory;
                                rolling.MaxTotalBytes = maxTotalBytes;
                                rolling.RollingSizeKB = rollingSizeKB;
                                rolling.RollingInterval = rollingInterval;
                                rolling.FileNamePrefix = fileNamePrefix;
                                if (rollingTimeProvider is not null)
                                {
                                    rolling.TimeProvider = rollingTimeProvider;
                                }

                                rolling.ConfigureZLogger = configureZLogger;
                            });
                        }

                        configureBuilder?.Invoke(logging);
                    }),
                Lifetime.Singleton
            );
            builder.Register(
                typeof(ILogger<>),
                (resolver, categoryType) => CreateLogger(resolver.Resolve<ILoggerFactory>(), categoryType),
                Lifetime.Singleton
            );

            return builder;
        }

        // IL2CPP の AOT 環境では値型カテゴリに対して MakeGenericType が実行時失敗する制約があるため、参照型カテゴリでの利用を前提とする
        private static object CreateLogger(ILoggerFactory factory, Type categoryType) =>
            Activator.CreateInstance(typeof(Logger<>).MakeGenericType(categoryType), factory)!;
    }
}
