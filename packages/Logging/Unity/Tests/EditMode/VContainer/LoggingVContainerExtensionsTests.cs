using System;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using VContainer;

namespace UnityKits.Logging.Tests
{
    public sealed class LoggingVContainerExtensionsTests
    {
        [Test]
        public void RegisterLogging_ResolvesLoggerForAnyCategory_AndReturnsBuilder()
        {
            var builder = new ContainerBuilder();
            var returned = builder.RegisterLogging(options => options.WithoutRollingFile());
            Assert.That(returned, Is.SameAs(builder));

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
            builder.RegisterLogging(options => options.WithoutRollingFile());
            builder.Register<LoggerConsumer>(Lifetime.Transient);
            using var container = builder.Build();

            var consumer = container.Resolve<LoggerConsumer>();

            Assert.That(consumer.Logger, Is.Not.Null);
        }

        [Test]
        public void RegisterLogging_FluentOptions_ConfigureLevelCategoryBufferAndBuilders()
        {
            var firstBuilderCalled = false;
            var secondBuilderCalled = false;
            var builder = new ContainerBuilder();
            builder.RegisterLogging(options =>
                options
                    .WithMinimumLevel(LogLevel.Warning)
                    .WithCategoryLevel(typeof(LoggingVContainerExtensionsTests).Namespace!, LogLevel.Debug)
                    .WithBufferCapacity(2)
                    .WithoutRollingFile()
                    .WithBuilder(_ => firstBuilderCalled = true)
                    .WithBuilder(_ => secondBuilderCalled = true)
            );
            using var container = builder.Build();

            var buffer = container.Resolve<LogBuffer>();
            var logger = container.Resolve<ILogger<LoggingVContainerExtensionsTests>>();
            logger.LogTrace("ignored");
            logger.LogDebug("1");
            logger.LogInformation("2");
            logger.LogWarning("3");

            Assert.That(firstBuilderCalled, Is.True);
            Assert.That(secondBuilderCalled, Is.True);
            Assert.That(buffer.Capacity, Is.EqualTo(2));
            var snapshot = buffer.GetSnapshot();
            Assert.That(snapshot.Count, Is.EqualTo(2));
            Assert.That(snapshot[0].Message, Is.EqualTo("2"));
            Assert.That(snapshot[1].Message, Is.EqualTo("3"));
        }

        [Test]
        public void RegisterLogging_FilterResolvedFromContainerControlsLevel()
        {
            var builder = new ContainerBuilder();
            builder.RegisterLogging(options => options.WithoutRollingFile());
            using var container = builder.Build();

            container.Resolve<LogLevelFilter>().MinimumLevel = LogLevel.Error;
            var logger = container.Resolve<ILogger<LoggingVContainerExtensionsTests>>();
            logger.LogWarning("入らない");
            logger.LogError("入る");

            var snapshot = container.Resolve<LogBuffer>().GetSnapshot();
            Assert.That(snapshot.Count, Is.EqualTo(1));
            Assert.That(snapshot[0].Message, Is.EqualTo("入る"));
        }

        [Test]
        public void RegisterLogging_WithRollingFile_WritesLogToSpecifiedDirectory()
        {
            var directory = CreateTempDirectory();
            var marker = $"vcontainer-rolling-{Guid.NewGuid():N}";

            try
            {
                var builder = new ContainerBuilder();
                builder.RegisterLogging(options =>
                    options
                        .WithMinimumLevel(LogLevel.Information)
                        .WithRollingFile(rolling => rolling.WithLogDirectory(directory).WithFileNamePrefix("vc-test"))
                );

                using (var container = builder.Build())
                {
                    var logger = container.Resolve<ILogger<LoggingVContainerExtensionsTests>>();
                    logger.LogInformation("Marker {Marker}", marker);
                }

                var files = Directory.GetFiles(directory, "vc-test-*.log");
                Assert.That(files.Length, Is.GreaterThanOrEqualTo(1));

                var content = ReadAllTextShared(files[0]);
                Assert.That(content, Does.Contain(marker));
            }
            finally
            {
                DeleteDirectoryIfExists(directory);
            }
        }

        [Test]
        public void RegisterLogging_TimeProviderPrecedence_UsesRollingFileOverrideOrFallsBackToOptions()
        {
            var directory = CreateTempDirectory();
            var bufferTime = new FixedTimeProvider(new DateTimeOffset(2026, 5, 1, 10, 20, 30, TimeSpan.Zero));
            var rollingOverrideTime = new FixedTimeProvider(new DateTimeOffset(2026, 12, 24, 1, 2, 3, TimeSpan.Zero));

            try
            {
                var builder = new ContainerBuilder();
                builder.RegisterLogging(options =>
                    options
                        .WithTimeProvider(bufferTime)
                        .WithRollingFile(rolling =>
                            rolling
                                .WithLogDirectory(directory)
                                .WithFileNamePrefix("override")
                                .WithTimeProvider(rollingOverrideTime)
                        )
                );

                using (var container = builder.Build())
                {
                    var logger = container.Resolve<ILogger<LoggingVContainerExtensionsTests>>();
                    logger.LogInformation("with override");

                    var snapshot = container.Resolve<LogBuffer>().GetSnapshot();
                    Assert.That(snapshot.Count, Is.EqualTo(1));
                    Assert.That(snapshot[0].Timestamp, Is.EqualTo(bufferTime.GetUtcNow()));
                }

                Assert.That(Directory.GetFiles(directory, "override-2026-12-24_*.log").Length, Is.EqualTo(1));

                var fallbackBuilder = new ContainerBuilder();
                fallbackBuilder.RegisterLogging(options =>
                    options
                        .WithTimeProvider(bufferTime)
                        .WithRollingFile(rolling => rolling.WithLogDirectory(directory).WithFileNamePrefix("fallback"))
                );

                using (var container = fallbackBuilder.Build())
                {
                    var logger = container.Resolve<ILogger<LoggingVContainerExtensionsTests>>();
                    logger.LogInformation("without override");

                    var snapshot = container.Resolve<LogBuffer>().GetSnapshot();
                    Assert.That(snapshot.Count, Is.EqualTo(1));
                    Assert.That(snapshot[0].Timestamp, Is.EqualTo(bufferTime.GetUtcNow()));
                }

                Assert.That(Directory.GetFiles(directory, "fallback-2026-05-01_*.log").Length, Is.EqualTo(1));
            }
            finally
            {
                DeleteDirectoryIfExists(directory);
            }
        }

        [Test]
        public void RegisterLogging_InvalidLimitsAndRollingOptions_Throws()
        {
            var capacityBuilder = new ContainerBuilder();
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                capacityBuilder.RegisterLogging(options => options.BufferCapacity = 0)
            );

            var retentionBuilder = new ContainerBuilder();
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                retentionBuilder.RegisterLogging(options => options.RollingFile.MaxTotalBytes = 0)
            );

            var rollingSizeBuilder = new ContainerBuilder();
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                rollingSizeBuilder.RegisterLogging(options => options.RollingFile.RollingSizeKB = 0)
            );

            var emptyPrefixBuilder = new ContainerBuilder();
            Assert.Throws<ArgumentException>(() =>
                emptyPrefixBuilder.RegisterLogging(options => options.RollingFile.FileNamePrefix = "   ")
            );

            var invalidCharPrefixBuilder = new ContainerBuilder();
            Assert.Throws<ArgumentException>(() =>
                invalidCharPrefixBuilder.RegisterLogging(options => options.RollingFile.FileNamePrefix = "bad/prefix")
            );

            var whitespaceDirBuilder = new ContainerBuilder();
            Assert.Throws<ArgumentException>(() =>
                whitespaceDirBuilder.RegisterLogging(options => options.RollingFile.LogDirectory = "   ")
            );
        }

        [Test]
        public void RegisterLogging_NullBuilder_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => ((IContainerBuilder)null!).RegisterLogging());
        }

        [Test]
        public void RegisterLogging_WithoutRollingFile_SkipsRollingValidation_AndWithRollingFileReEnablesIt()
        {
            var disabledBuilder = new ContainerBuilder();
            Assert.DoesNotThrow(() =>
                disabledBuilder.RegisterLogging(options =>
                {
                    options.RollingFile.MaxTotalBytes = 0;
                    options.RollingFile.LogDirectory = "   ";
                    options.WithoutRollingFile();
                })
            );

            using (var container = disabledBuilder.Build())
            {
                var logger = container.Resolve<ILogger<LoggingVContainerExtensionsTests>>();
                logger.LogInformation("buffer only");
                Assert.That(container.Resolve<LogBuffer>().Count, Is.EqualTo(1));
            }

            var directory = CreateTempDirectory();
            try
            {
                var reEnabledBuilder = new ContainerBuilder();
                reEnabledBuilder.RegisterLogging(options =>
                    options
                        .WithoutRollingFile()
                        .WithRollingFile(rolling => rolling.WithLogDirectory(directory).WithFileNamePrefix("reenabled"))
                );

                using (var container = reEnabledBuilder.Build())
                {
                    var logger = container.Resolve<ILogger<LoggingVContainerExtensionsTests>>();
                    logger.LogInformation("re-enabled rolling");
                }

                Assert.That(Directory.GetFiles(directory, "reenabled-*.log").Length, Is.GreaterThanOrEqualTo(1));
            }
            finally
            {
                DeleteDirectoryIfExists(directory);
            }
        }

        private static string CreateTempDirectory()
        {
            var directory = Path.Combine(
                Path.GetTempPath(),
                "UnityKitsLoggingVContainerTests",
                Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(directory);
            return directory;
        }

        private static string ReadAllTextShared(string path)
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete
            );
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        private static void DeleteDirectoryIfExists(string directory)
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        private sealed class LoggerConsumer
        {
            public LoggerConsumer(ILogger<LoggerConsumer> logger) => Logger = logger;

            public ILogger<LoggerConsumer> Logger { get; }
        }

        private sealed class FixedTimeProvider : TimeProvider
        {
            private readonly DateTimeOffset _utcNow;

            public FixedTimeProvider(DateTimeOffset utcNow) => _utcNow = utcNow;

            public override DateTimeOffset GetUtcNow() => _utcNow;

            public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        }
    }
}
