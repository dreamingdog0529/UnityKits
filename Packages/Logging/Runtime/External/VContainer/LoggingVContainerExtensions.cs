#if LOGGING_VCONTAINER_SUPPORT

using System;
using Microsoft.Extensions.Logging;
using VContainer;

namespace UnityKits.Logging
{
    public static class LoggingVContainerExtensions
    {
        public static void RegisterLogging(this IContainerBuilder builder, Action<LoggingOptions>? configure = null)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));

            var options = new LoggingOptions();
            configure?.Invoke(options);

            if (options.BufferCapacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(configure), options.BufferCapacity, "BufferCapacity must be greater than zero.");
            if (options.RollingFile.MaxTotalBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(configure), options.RollingFile.MaxTotalBytes, "MaxTotalBytes must be greater than zero.");

            var minimumLevel = options.MinimumLevel;
            var bufferCapacity = options.BufferCapacity;
            var logDirectory = options.RollingFile.LogDirectory;
            var maxTotalBytes = options.RollingFile.MaxTotalBytes;
            var configureBuilder = options.ConfigureBuilder;

            builder.Register<LogLevelFilter>(_ => new LogLevelFilter(minimumLevel), Lifetime.Singleton);
            builder.Register<LogBuffer>(_ => new LogBuffer(bufferCapacity), Lifetime.Singleton);
            builder.Register<ILoggerFactory>(
                resolver =>
                    LoggerFactory.Create(logging =>
                    {
                        logging.AddLogLevelFilter(resolver.Resolve<LogLevelFilter>());
                        logging.AddLogBuffer(resolver.Resolve<LogBuffer>());
                        logging.AddRollingFile(rolling =>
                        {
                            rolling.LogDirectory = logDirectory;
                            rolling.MaxTotalBytes = maxTotalBytes;
                        });
                        configureBuilder?.Invoke(logging);
                    }),
                Lifetime.Singleton
            );
            builder.Register(typeof(ILogger<>), (resolver, categoryType) => CreateLogger(resolver.Resolve<ILoggerFactory>(), categoryType), Lifetime.Singleton);
        }

        private static object CreateLogger(ILoggerFactory factory, Type categoryType) => Activator.CreateInstance(typeof(Logger<>).MakeGenericType(categoryType), factory)!;
    }
}

#endif
