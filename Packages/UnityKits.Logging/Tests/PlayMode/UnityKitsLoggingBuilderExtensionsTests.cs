using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Logging;
using ZLogger;

namespace UnityKits.Logging.Tests
{
    // Unity コンソール出力は LogAssert では拾いにくいため、InMemory プロセッサとローリングファイルへの実書き出しで検証する
    public sealed class UnityKitsLoggingBuilderExtensionsTests
    {
        [Test]
        public void Create_InMemory_OutputsFormattedMessage()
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
            logger.LogInformation("Hello, {Name}!", name);
            logger.LogError(new InvalidOperationException("boom"), "Failed: {Value}", 42);

            Assert.That(messages.Count, Is.EqualTo(2));
            Assert.That(messages[0], Does.Contain("Hello, World!"));
            Assert.That(messages[1], Does.Contain("Failed: 42"));
            Assert.That(messages[1], Does.Contain("boom"));
        }

        [Test]
        public void Create_ForTests_DoesNotThrowOnAnyLevel()
        {
            using var factory = LoggerFactory.Create(builder =>
            {
                builder.AddZLoggerInMemory();
            });
            var logger = factory.CreateLogger<UnityKitsLoggingBuilderExtensionsTests>();

            Assert.DoesNotThrow(() =>
            {
                logger.LogTrace("trace {Value}", 1);
                logger.LogDebug("debug {Value}", 2);
                logger.LogInformation("info {Value}", 3);
                logger.LogWarning("warning {Value}", 4);
                logger.LogError("error {Value}", 5);
                logger.LogCritical("critical {Value}", 6);
            });
        }

        [Test]
        public void AddLogBufferAndFilter_DynamicallyFiltersAndCapturesException()
        {
            using var filter = new LogLevelFilter(LogLevel.Warning);
            using var buffer = new LogBuffer();
            var expectedException = new InvalidOperationException("boom");

            using (var factory = LoggerFactory.Create(builder => builder.AddLogLevelFilter(filter).AddLogBuffer(buffer)))
            {
                var logger = factory.CreateLogger("Example.Audio");
                logger.LogInformation("ignored");
                logger.LogWarning("first");

                filter.SetCategoryLevel("Example.Audio", LogLevel.Debug);
                logger.LogDebug("second");
                logger.LogError(expectedException, "third");
            }

            var snapshot = buffer.GetSnapshot();
            Assert.That(snapshot.Count, Is.EqualTo(3));
            Assert.That(snapshot[0].Message, Is.EqualTo("first"));
            Assert.That(snapshot[1].Message, Is.EqualTo("second"));
            Assert.That(snapshot[2].Message, Is.EqualTo("third"));
            Assert.That(snapshot[2].Exception, Is.SameAs(expectedException));
        }

        [Test]
        public void AddRollingFile_NonPositiveMaxTotalBytes_ThrowsArgumentOutOfRangeException()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LoggerFactory.Create(builder => builder.AddRollingFile(options => options.MaxTotalBytes = 0)));
            Assert.Throws<ArgumentOutOfRangeException>(() => LoggerFactory.Create(builder => builder.AddRollingFile(options => options.MaxTotalBytes = -1)));
        }

        [UnityTest]
        public IEnumerator AddRollingFile_WritesMessageToFile() =>
            UniTask.ToCoroutine(async () =>
            {
                var directory = Path.Combine(Application.temporaryCachePath, "LoggingTests", Guid.NewGuid().ToString("N"));
                var marker = $"rolling-{Guid.NewGuid():N}";

                try
                {
                    using (var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddRollingFile(options => options.LogDirectory = directory)))
                    {
                        var logger = factory.CreateLogger<UnityKitsLoggingBuilderExtensionsTests>();
                        logger.LogInformation("Marker {Marker}", marker);
                    }

                    string? found = null;
                    for (var i = 0; i < 50 && found == null; i++)
                    {
                        foreach (var file in Directory.GetFiles(directory, "*.log"))
                        {
                            var text = File.ReadAllText(file);
                            if (text.Contains(marker))
                                found = text;
                        }

                        if (found == null)
                            await UniTask.Delay(100);
                    }

                    Assert.That(found, Is.Not.Null, "ログファイルにマーカー文字列が書き出されませんでした");
                }
                finally
                {
                    if (Directory.Exists(directory))
                        Directory.Delete(directory, recursive: true);
                }
            });

        [Test]
        public void AddRollingFile_PrunesOldFilesUsingConfiguredMaxTotalBytes()
        {
            var directory = Path.Combine(Application.temporaryCachePath, "LoggingTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                var oldest = Path.Combine(directory, "app-2026-01-01_000.log");
                var newest = Path.Combine(directory, "app-2026-01-02_000.log");
                File.WriteAllBytes(oldest, new byte[200]);
                File.WriteAllBytes(newest, new byte[200]);
                File.SetLastWriteTimeUtc(oldest, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                File.SetLastWriteTimeUtc(newest, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));

                using var factory = LoggerFactory.Create(builder =>
                    builder.AddRollingFile(options =>
                    {
                        options.LogDirectory = directory;
                        options.MaxTotalBytes = 250;
                    })
                );

                Assert.That(File.Exists(oldest), Is.False);
                Assert.That(File.Exists(newest), Is.True);
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }
    }
}
