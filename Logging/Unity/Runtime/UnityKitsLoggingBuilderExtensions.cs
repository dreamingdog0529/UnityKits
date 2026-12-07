using System;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging;
using ZLogger;

namespace UnityKits.Logging
{
    public static class UnityKitsLoggingBuilderExtensions
    {
        public static ILoggingBuilder AddRollingFile(
            this ILoggingBuilder builder,
            string logDirectory,
            Action<RollingFileLoggerOptions>? configure = null
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (string.IsNullOrWhiteSpace(logDirectory))
            {
                throw new ArgumentException("Log directory must not be empty or white space.", nameof(logDirectory));
            }

            return builder.AddRollingFile(options =>
            {
                options.LogDirectory = logDirectory;
                configure?.Invoke(options);
            });
        }

        public static ILoggingBuilder AddRollingFile(
            this ILoggingBuilder builder,
            Action<RollingFileLoggerOptions>? configure = null
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new RollingFileLoggerOptions();
            configure?.Invoke(options);

#if UNITY_5_3_OR_NEWER
            if (string.IsNullOrWhiteSpace(options.LogDirectory))
            {
                options.LogDirectory = UnityLoggingPaths.DefaultLogDirectory;
            }
#endif

            if (string.IsNullOrWhiteSpace(options.LogDirectory))
            {
                throw new ArgumentException("LogDirectory must not be empty or white space.", nameof(configure));
            }

            if (options.MaxTotalBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(configure),
                    options.MaxTotalBytes,
                    "MaxTotalBytes must be greater than zero."
                );
            }

            if (options.RollingSizeKB <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(configure),
                    options.RollingSizeKB,
                    "RollingSizeKB must be greater than zero."
                );
            }

            if (string.IsNullOrWhiteSpace(options.FileNamePrefix))
            {
                throw new ArgumentException("FileNamePrefix must not be empty or white space.", nameof(configure));
            }

            var logDirectory = options.LogDirectory!;
            var maxTotalBytes = options.MaxTotalBytes;
            var rollingSizeKB = options.RollingSizeKB;
            var rollingInterval = options.RollingInterval;
            var fileNamePrefix = options.FileNamePrefix;
            var timeProvider = options.TimeProvider;
            var configureZLogger = options.ConfigureZLogger;

            Directory.CreateDirectory(logDirectory);
            LogFileRetention.Prune(logDirectory, maxTotalBytes, fileNamePrefix);

            // グローバル最小レベルはホスト側の責務とするためここでは SetMinimumLevel を変更しない
            builder.AddZLoggerRollingFile(zloggerOptions =>
            {
                zloggerOptions.FilePathSelector = (timestamp, sequenceNumber) =>
                {
                    LogFileRetention.Prune(logDirectory, maxTotalBytes, fileNamePrefix);
                    var fileName = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}-{1:yyyy-MM-dd}_{2:000}.log",
                        fileNamePrefix,
                        timestamp.ToLocalTime(),
                        sequenceNumber
                    );
                    return Path.Combine(logDirectory, fileName);
                };
                zloggerOptions.RollingInterval = rollingInterval;
                zloggerOptions.RollingSizeKB = rollingSizeKB;
                if (timeProvider is not null)
                {
                    zloggerOptions.TimeProvider = timeProvider;
                }

                configureZLogger?.Invoke(zloggerOptions);
            });

            return builder;
        }

        public static ILoggingBuilder AddLogBuffer(
            this ILoggingBuilder builder,
            LogBuffer buffer,
            TimeProvider? timeProvider = null
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (buffer is null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            builder.AddProvider(new LogBufferProvider(buffer, timeProvider));
            return builder;
        }

        public static ILoggingBuilder AddLogLevelFilter(this ILoggingBuilder builder, LogLevelFilter filter)
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (filter is null)
            {
                throw new ArgumentNullException(nameof(filter));
            }

            // MEL 側の既定フロアで動的レベル変更が塞がれないよう Trace まで下げる
            builder.SetMinimumLevel(LogLevel.Trace);
            builder.AddFilter((category, level) => filter.IsEnabled(category, level));
            return builder;
        }
    }
}
