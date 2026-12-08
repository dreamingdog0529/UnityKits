using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using ZLogger;
using ZLogger.Providers;

namespace UnityKits.Logging.Tests
{
    public sealed class UnityKitsLoggingBuilderExtensionsTests
    {
        [Test]
        public void ZLoggerInMemory_OutputsFormattedMessage()
        {
            var messages = new List<string>();
            InMemoryObservableLogProcessor? processor = null;

            using var factory = LoggerFactory.Create(builder =>
            {
                builder.SetMinimumLevel(LogLevel.Trace);
                builder.AddZLoggerInMemory(p => processor = p);
            });
            Assert.That(processor, Is.Not.Null);
            processor!.MessageReceived += messages.Add;

            var logger = factory.CreateLogger<UnityKitsLoggingBuilderExtensionsTests>();
            var name = "World";
            var value = 42;
            logger.ZLogInformation($"Hello, {name}!");
            logger.ZLogError(new InvalidOperationException("boom"), $"Failed: {value}");

            Assert.That(messages.Count, Is.EqualTo(2));
            Assert.That(messages[0], Does.Contain("Hello, World!"));
            Assert.That(messages[1], Does.Contain("Failed: 42"));
            Assert.That(messages[1], Does.Contain("boom"));
        }

        [Test]
        public void AddLogBufferAndFilter_DynamicallyFiltersAndCapturesEventIdAndException()
        {
            var filter = new LogLevelFilter(LogLevel.Warning);
            var buffer = new LogBuffer();
            var expectedException = new InvalidOperationException("boom");
            var expectedEventId = new EventId(100, "AudioFailure");

            using (
                var factory = LoggerFactory.Create(builder => builder.AddLogLevelFilter(filter).AddLogBuffer(buffer))
            )
            {
                var logger = factory.CreateLogger("Example.Audio");
                logger.ZLogInformation($"ignored");
                logger.ZLogWarning($"first");

                filter.SetCategoryLevel("Example.Audio", LogLevel.Debug);
                logger.ZLogDebug($"second");
                logger.ZLogError(expectedEventId, expectedException, $"third");
            }

            var snapshot = buffer.GetSnapshot();
            Assert.That(snapshot.Count, Is.EqualTo(3));
            Assert.That(snapshot[0].Message, Is.EqualTo("first"));
            Assert.That(snapshot[1].Message, Is.EqualTo("second"));
            Assert.That(snapshot[2].Message, Is.EqualTo("third"));
            Assert.That(snapshot[2].Exception, Is.SameAs(expectedException));
            Assert.That(snapshot[2].EventId, Is.EqualTo(expectedEventId));
        }

        [Test]
        public void AddRollingFile_InvalidOptions_ThrowsWithoutCreatingDirectory()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "UnityKitsLoggingTests", Guid.NewGuid().ToString("N"));
            try
            {
                Assert.Throws<ArgumentException>(() =>
                    LoggerFactory.Create(builder => builder.AddRollingFile(options => { }))
                );
                Assert.Throws<ArgumentNullException>(() =>
                    LoggerFactory.Create(builder => builder.AddRollingFile((string)null!))
                );
                Assert.Throws<ArgumentException>(() => LoggerFactory.Create(builder => builder.AddRollingFile("   ")));
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    LoggerFactory.Create(builder =>
                        builder.AddRollingFile(tempDir, options => options.MaxTotalBytes = 0)
                    )
                );
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    LoggerFactory.Create(builder =>
                        builder.AddRollingFile(tempDir, options => options.RollingSizeKB = 0)
                    )
                );
                Assert.Throws<ArgumentNullException>(() =>
                    LoggerFactory.Create(builder =>
                        builder.AddRollingFile(tempDir, options => options.FileNamePrefix = null!)
                    )
                );
                Assert.Throws<ArgumentException>(() =>
                    LoggerFactory.Create(builder =>
                        builder.AddRollingFile(tempDir, options => options.FileNamePrefix = " ")
                    )
                );
                Assert.Throws<ArgumentException>(() =>
                    LoggerFactory.Create(builder =>
                        builder.AddRollingFile(tempDir, options => options.WithFileNamePrefix("../escape"))
                    )
                );
                Assert.Throws<ArgumentException>(() =>
                    LoggerFactory.Create(builder =>
                        builder.AddRollingFile(tempDir, options => options.WithFileNamePrefix("a/b"))
                    )
                );
                Assert.Throws<ArgumentException>(() =>
                    LoggerFactory.Create(builder =>
                        builder.AddRollingFile(tempDir, options => options.WithFileNamePrefix("a.b"))
                    )
                );
                Assert.Throws<ArgumentException>(() =>
                    LoggerFactory.Create(builder =>
                        builder.AddRollingFile(tempDir, options => options.WithFileNamePrefix("a*b"))
                    )
                );
                Assert.Throws<ArgumentException>(() =>
                    LoggerFactory.Create(builder =>
                        builder.AddRollingFile(tempDir, options => options.WithFileNamePrefix("a?b"))
                    )
                );

                Assert.That(Directory.Exists(tempDir), Is.False);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        [Test]
        public async Task AddRollingFile_WritesMessageWithCustomPrefixAndPrunesOldFiles()
        {
            var directory = Path.Combine(Path.GetTempPath(), "UnityKitsLoggingTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var marker = $"rolling-{Guid.NewGuid():N}";

            try
            {
                var oldest = Path.Combine(directory, "game-2026-01-01_000.log");
                var newest = Path.Combine(directory, "game-2026-01-02_000.log");
                File.WriteAllBytes(oldest, new byte[200]);
                File.WriteAllBytes(newest, new byte[200]);
                File.SetLastWriteTimeUtc(oldest, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                File.SetLastWriteTimeUtc(newest, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));

                var zloggerConfigured = false;
                using (
                    var factory = LoggerFactory.Create(builder =>
                        builder
                            .SetMinimumLevel(LogLevel.Trace)
                            .AddRollingFile(directory, options =>
                                options
                                    .WithFileNamePrefix("game")
                                    .WithMaxTotalBytes(250)
                                    .WithRollingSizeKB(512)
                                    .WithRollingInterval(RollingInterval.Day)
                                    .WithZLogger(_ => zloggerConfigured = true)
                            )
                    )
                )
                {
                    var logger = factory.CreateLogger<UnityKitsLoggingBuilderExtensionsTests>();
                    logger.ZLogInformation($"Marker {marker}");
                }

                Assert.That(zloggerConfigured, Is.True);
                Assert.That(File.Exists(oldest), Is.False);
                Assert.That(File.Exists(newest), Is.True);

                var found = await WaitForLogContentAsync(directory, "game-*.log", marker, TimeSpan.FromSeconds(5));
                Assert.That(found, Is.Not.Null);
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        [Test]
        public async Task AddRollingFile_SmallRollingSizeKB_RollsOverAndPrunesViaFilePathSelector()
        {
            var directory = Path.Combine(Path.GetTempPath(), "UnityKitsLoggingTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                var fixedTime = new FixedTimeProvider(
                    new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero),
                    TimeZoneInfo.Utc
                );
                var payload = new string('X', 600);

                using (
                    var factory = LoggerFactory.Create(builder =>
                        builder
                            .SetMinimumLevel(LogLevel.Trace)
                            .AddRollingFile(directory, options =>
                                options
                                    .WithFileNamePrefix("roll")
                                    .WithRollingSizeKB(1)
                                    .WithMaxTotalBytes(2200)
                                    .WithRollingInterval(RollingInterval.Day)
                                    .WithTimeProvider(fixedTime)
                            )
                    )
                )
                {
                    var logger = factory.CreateLogger<UnityKitsLoggingBuilderExtensionsTests>();
                    for (var batch = 0; batch < 6; batch++)
                    {
                        for (var i = 0; i < 3; i++)
                        {
                            logger.ZLogInformation($"Batch {batch:00}-{i:00}: {payload}");
                        }

                        await Task.Delay(30);
                    }
                }

                var files = Directory.GetFiles(directory, "roll-2026-12-08_*.log");
                Assert.That(files.Length, Is.GreaterThanOrEqualTo(1));
                Assert.That(File.Exists(Path.Combine(directory, "roll-2026-12-08_000.log")), Is.False);
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        [Test]
        public async Task AddRollingFile_HourlyIntervalAndCustomLocalTimeZone_FormatsExpectedFileName()
        {
            var directory = Path.Combine(Path.GetTempPath(), "UnityKitsLoggingTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var marker = $"tz-{Guid.NewGuid():N}";

            try
            {
                var customZone = TimeZoneInfo.CreateCustomTimeZone(
                    "TestPlus9",
                    TimeSpan.FromHours(9),
                    "Test+9",
                    "Test+9"
                );
                // 2026-12-07 20:15 UTC == 2026-12-08 05:15 +09:00
                var fixedTime = new FixedTimeProvider(
                    new DateTimeOffset(2026, 12, 7, 20, 15, 0, TimeSpan.Zero),
                    customZone
                );

                using (
                    var factory = LoggerFactory.Create(builder =>
                        builder
                            .SetMinimumLevel(LogLevel.Trace)
                            .AddRollingFile(directory, options =>
                                options
                                    .WithFileNamePrefix("hourly")
                                    .WithRollingInterval(RollingInterval.Hour)
                                    .WithTimeProvider(fixedTime)
                            )
                    )
                )
                {
                    var logger = factory.CreateLogger<UnityKitsLoggingBuilderExtensionsTests>();
                    logger.ZLogInformation($"Marker {marker}");
                }

                var expectedPath = Path.Combine(directory, "hourly-2026-12-08_05_000.log");
                Assert.That(File.Exists(expectedPath), Is.True);

                var found = await WaitForLogContentAsync(
                    directory,
                    "hourly-2026-12-08_05_*.log",
                    marker,
                    TimeSpan.FromSeconds(5)
                );
                Assert.That(found, Is.Not.Null);
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        private static async Task<string?> WaitForLogContentAsync(
            string directory,
            string searchPattern,
            string marker,
            TimeSpan timeout
        )
        {
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < timeout)
            {
                foreach (var file in Directory.GetFiles(directory, searchPattern))
                {
                    try
                    {
                        using var stream = new FileStream(
                            file,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.ReadWrite | FileShare.Delete
                        );
                        using var reader = new StreamReader(stream);
                        var text = await reader.ReadToEndAsync();
                        if (text.Contains(marker, StringComparison.Ordinal))
                        {
                            return text;
                        }
                    }
                    catch (IOException)
                    {
                        // 書き込み中のロック競合はリトライする
                    }
                }

                await Task.Delay(25);
            }

            return null;
        }

        private sealed class FixedTimeProvider : TimeProvider
        {
            private readonly DateTimeOffset _utcNow;
            private readonly TimeZoneInfo _localTimeZone;

            public FixedTimeProvider(DateTimeOffset utcNow, TimeZoneInfo localTimeZone)
            {
                _utcNow = utcNow;
                _localTimeZone = localTimeZone;
            }

            public override DateTimeOffset GetUtcNow() => _utcNow;

            public override TimeZoneInfo LocalTimeZone => _localTimeZone;
        }
    }
}
