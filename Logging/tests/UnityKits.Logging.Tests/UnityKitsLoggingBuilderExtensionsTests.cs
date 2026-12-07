using System;
using System.Collections.Generic;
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
        public void AddRollingFile_InvalidOptions_Throws()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "UnityKitsLoggingTests", Guid.NewGuid().ToString("N"));
            Assert.Throws<ArgumentException>(() =>
                LoggerFactory.Create(builder => builder.AddRollingFile(options => { }))
            );
            Assert.Throws<ArgumentException>(() => LoggerFactory.Create(builder => builder.AddRollingFile("   ")));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                LoggerFactory.Create(builder => builder.AddRollingFile(tempDir, options => options.MaxTotalBytes = 0))
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                LoggerFactory.Create(builder => builder.AddRollingFile(tempDir, options => options.RollingSizeKB = 0))
            );
            Assert.Throws<ArgumentException>(() =>
                LoggerFactory.Create(builder =>
                    builder.AddRollingFile(tempDir, options => options.FileNamePrefix = " ")
                )
            );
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

                string? found = null;
                for (var i = 0; i < 50 && found is null; i++)
                {
                    foreach (var file in Directory.GetFiles(directory, "game-*.log"))
                    {
                        var text = File.ReadAllText(file);
                        if (text.Contains(marker, StringComparison.Ordinal))
                        {
                            found = text;
                            break;
                        }
                    }

                    if (found is null)
                    {
                        await Task.Delay(50);
                    }
                }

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
    }
}
