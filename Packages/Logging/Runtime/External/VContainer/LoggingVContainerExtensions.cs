#if LOGGING_VCONTAINER_SUPPORT

using System;
using Microsoft.Extensions.Logging;
using VContainer;

namespace UnityKits.Logging
{
    public static class LoggingVContainerExtensions
    {
        public static void RegisterLogging(this IContainerBuilder builder, LogLevel minimumLevel = LogLevel.Trace)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));

            builder.Register<RuntimeLogLevelFilter>(_ => new RuntimeLogLevelFilter(minimumLevel), Lifetime.Singleton);
            builder.Register<LogBuffer>(_ => new LogBuffer(), Lifetime.Singleton);
            builder.Register<ILoggerFactory>(resolver => UnityKitsLoggerFactory.CreateDefault(resolver.Resolve<RuntimeLogLevelFilter>(), resolver.Resolve<LogBuffer>()), Lifetime.Singleton);
            builder.Register(typeof(ILogger<>), (resolver, categoryType) => CreateLogger(resolver.Resolve<ILoggerFactory>(), categoryType), Lifetime.Singleton);
        }

        private static object CreateLogger(ILoggerFactory factory, Type categoryType) => Activator.CreateInstance(typeof(Logger<>).MakeGenericType(categoryType), factory)!;
    }
}

#endif
