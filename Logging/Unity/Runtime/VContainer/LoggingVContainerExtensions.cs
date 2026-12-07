using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityKits.Logging.Unity;
using VContainer;

namespace UnityKits.Logging
{
    public static class LoggingVContainerExtensions
    {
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
                    nameof(configure),
                    options.BufferCapacity,
                    "BufferCapacity must be greater than zero."
                );
            }

            if (options.EnableRollingFile)
            {
                if (options.RollingFile.MaxTotalBytes <= 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(configure),
                        options.RollingFile.MaxTotalBytes,
                        "MaxTotalBytes must be greater than zero."
                    );
                }

                if (options.RollingFile.RollingSizeKB <= 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(configure),
                        options.RollingFile.RollingSizeKB,
                        "RollingSizeKB must be greater than zero."
                    );
                }

                if (string.IsNullOrWhiteSpace(options.RollingFile.FileNamePrefix))
                {
                    throw new ArgumentException("FileNamePrefix must not be empty or white space.", nameof(configure));
                }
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
                            logging.AddUnityRollingFile(rolling =>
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

        private static object CreateLogger(ILoggerFactory factory, Type categoryType) =>
            Activator.CreateInstance(typeof(Logger<>).MakeGenericType(categoryType), factory)!;
    }
}
