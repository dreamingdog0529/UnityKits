using System;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging;
using UnityEngine;
using ZLogger;
using ZLogger.Providers;

namespace UnityKits.Logging
{
    public static class UnityKitsLoggerFactory
    {
        public static ILoggerFactory CreateDefault() => Create(Path.Combine(Application.persistentDataPath, "Logs"));

        public static ILoggerFactory CreateDefault(RuntimeLogLevelFilter filter, LogBuffer buffer) => Create(Path.Combine(Application.persistentDataPath, "Logs"), filter, buffer);

        public static ILoggerFactory Create(string logDirectory) => Create(logDirectory, new RuntimeLogLevelFilter(), new LogBuffer());

        public static ILoggerFactory Create(string logDirectory, RuntimeLogLevelFilter filter, LogBuffer buffer, Action<ILoggingBuilder>? configureProviders = null)
        {
            if (logDirectory is null)
                throw new ArgumentNullException(nameof(logDirectory));
            if (filter is null)
                throw new ArgumentNullException(nameof(filter));
            if (buffer is null)
                throw new ArgumentNullException(nameof(buffer));
            Directory.CreateDirectory(logDirectory);
            LogFileRetention.Prune(logDirectory);

            return LoggerFactory.Create(builder =>
            {
                builder.SetMinimumLevel(LogLevel.Trace);
                builder.AddFilter((category, level) => filter.IsEnabled(category ?? string.Empty, level));
                builder.AddProvider(new LogBufferProvider(buffer));
                configureProviders?.Invoke(builder);
                builder.AddZLoggerRollingFile(options =>
                {
                    options.FilePathSelector = (timestamp, sequenceNumber) =>
                    {
                        LogFileRetention.Prune(logDirectory);
                        return Path.Combine(logDirectory, string.Format(CultureInfo.InvariantCulture, "app-{0:yyyy-MM-dd}_{1:000}.log", timestamp.ToLocalTime(), sequenceNumber));
                    };
                    options.RollingInterval = RollingInterval.Day;
                    options.RollingSizeKB = 1024;
                });
            });
        }

        public static ILoggerFactory Create(Action<ILoggingBuilder> configure)
        {
            if (configure is null)
                throw new ArgumentNullException(nameof(configure));
            return LoggerFactory.Create(configure);
        }
    }
}
