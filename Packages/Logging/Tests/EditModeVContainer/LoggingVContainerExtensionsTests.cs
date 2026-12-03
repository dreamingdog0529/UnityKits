using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityKits.Logging;
using VContainer;

namespace UnityKits.Logging.Tests
{
    public sealed class LoggingVContainerExtensionsTests
    {
        [Test]
        public void RegisterLogging_ResolvesLoggerForAnyCategory()
        {
            var builder = new ContainerBuilder();
            builder.RegisterLogging();
            using var container = builder.Build();

            var first = container.Resolve<ILogger<LoggingVContainerExtensionsTests>>();
            var second = container.Resolve<ILogger<LogBuffer>>();

            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
            Assert.That(container.Resolve<ILogger<LoggingVContainerExtensionsTests>>(), Is.SameAs(first));
        }

        [Test]
        public void RegisterLogging_InjectsLoggerIntoConsumer()
        {
            var builder = new ContainerBuilder();
            builder.RegisterLogging();
            builder.Register<LoggerConsumer>(Lifetime.Transient);
            using var container = builder.Build();

            var consumer = container.Resolve<LoggerConsumer>();

            Assert.That(consumer.Logger, Is.Not.Null);
        }

        [Test]
        public void RegisterLogging_LoggerWritesIntoSharedBuffer()
        {
            var builder = new ContainerBuilder();
            builder.RegisterLogging(LogLevel.Warning);
            using var container = builder.Build();

            var logger = container.Resolve<ILogger<LoggingVContainerExtensionsTests>>();
            logger.LogInformation("入らない");
            logger.LogWarning("入る");

            var buffer = container.Resolve<LogBuffer>();
            var snapshot = buffer.Snapshot();
            Assert.That(snapshot.Count, Is.EqualTo(1));
            Assert.That(snapshot[0].Message, Is.EqualTo("入る"));
            Assert.That(snapshot[0].Category, Is.EqualTo(typeof(LoggingVContainerExtensionsTests).FullName));
        }

        [Test]
        public void RegisterLogging_FilterResolvedFromContainerControlsLevel()
        {
            var builder = new ContainerBuilder();
            builder.RegisterLogging();
            using var container = builder.Build();

            container.Resolve<RuntimeLogLevelFilter>().SetMinimumLevel(LogLevel.Error);
            var logger = container.Resolve<ILogger<LoggingVContainerExtensionsTests>>();
            logger.LogWarning("入らない");
            logger.LogError("入る");

            var snapshot = container.Resolve<LogBuffer>().Snapshot();
            Assert.That(snapshot.Count, Is.EqualTo(1));
            Assert.That(snapshot[0].Message, Is.EqualTo("入る"));
        }

        private sealed class LoggerConsumer
        {
            public LoggerConsumer(ILogger<LoggerConsumer> logger) => Logger = logger;

            public ILogger<LoggerConsumer> Logger { get; }
        }
    }
}
