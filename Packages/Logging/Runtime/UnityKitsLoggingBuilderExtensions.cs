using System;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging;
using UnityEngine;
using ZLogger;
using ZLogger.Providers;

namespace UnityKits.Logging
{
    public static class UnityKitsLoggingBuilderExtensions
    {
        private const string DefaultLogDirectoryName = "Logs";
        private const string RollingFileNameFormat = "app-{0:yyyy-MM-dd}_{1:000}.log";
        private const int RollingSizeKB = 1024;

        public static ILoggingBuilder AddRollingFile(this ILoggingBuilder builder, Action<RollingFileLoggerOptions>? configure = null)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));

            var options = new RollingFileLoggerOptions();
            configure?.Invoke(options);

            if (options.MaxTotalBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(configure), options.MaxTotalBytes, "MaxTotalBytes must be greater than zero.");

            var logDirectory = string.IsNullOrWhiteSpace(options.LogDirectory) ? Path.Combine(Application.persistentDataPath, DefaultLogDirectoryName) : options.LogDirectory!;
            var maxTotalBytes = options.MaxTotalBytes;

            Directory.CreateDirectory(logDirectory);
            LogFileRetention.Prune(logDirectory, maxTotalBytes);

            // グローバル最小レベルはホスト側の責務とするためここでは SetMinimumLevel を変更しない
            builder.AddZLoggerRollingFile(zloggerOptions =>
            {
                zloggerOptions.FilePathSelector = (timestamp, sequenceNumber) =>
                {
                    LogFileRetention.Prune(logDirectory, maxTotalBytes);
                    return Path.Combine(logDirectory, string.Format(CultureInfo.InvariantCulture, RollingFileNameFormat, timestamp.ToLocalTime(), sequenceNumber));
                };
                zloggerOptions.RollingInterval = RollingInterval.Day;
                zloggerOptions.RollingSizeKB = RollingSizeKB;
            });

            return builder;
        }

        public static ILoggingBuilder AddLogBuffer(this ILoggingBuilder builder, LogBuffer buffer)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (buffer is null)
                throw new ArgumentNullException(nameof(buffer));

            builder.AddProvider(new LogBufferProvider(buffer));
            return builder;
        }

        public static ILoggingBuilder AddLogLevelFilter(this ILoggingBuilder builder, LogLevelFilter filter)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (filter is null)
                throw new ArgumentNullException(nameof(filter));

            // MEL 側の既定フロアで動的レベル変更が塞がれないよう Trace まで下げる
            builder.SetMinimumLevel(LogLevel.Trace);
            builder.AddFilter((category, level) => filter.IsEnabled(category, level));
            return builder;
        }
    }
}
