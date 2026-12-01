#nullable enable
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
    /// <summary>
    /// ロギング基盤（ZLogger）のテスト。Unity コンソール出力は LogAssert では拾いにくいため、
    /// InMemory プロセッサでの整形済みメッセージと、ローリングファイルへの実書き出しで検証する。
    /// </summary>
    public sealed class UnityKitsLoggerFactoryTests
    {
        [Test]
        public void Create_InMemory_OutputsFormattedMessage()
        {
            var messages = new List<string>();
            InMemoryObservableLogProcessor? processor = null;

            using var factory = UnityKitsLoggerFactory.Create(builder =>
            {
                builder.SetMinimumLevel(LogLevel.Trace);
                builder.AddZLoggerInMemory(p => processor = p);
            });
            Assert.That(processor, Is.Not.Null);
            processor!.MessageReceived += messages.Add;

            var logger = factory.CreateLogger<UnityKitsLoggerFactoryTests>();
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
            using var factory = UnityKitsLoggerFactory.Create(builder =>
            {
                builder.AddZLoggerInMemory();
            });
            var logger = factory.CreateLogger<UnityKitsLoggerFactoryTests>();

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

        [UnityTest]
        public IEnumerator Create_RollingFile_WritesMessageToFile() =>
            UniTask.ToCoroutine(async () =>
            {
                var directory = Path.Combine(Application.temporaryCachePath, "LoggingTests", Guid.NewGuid().ToString("N"));
                var marker = $"rolling-{Guid.NewGuid():N}";

                using (var factory = UnityKitsLoggerFactory.Create(directory))
                {
                    var logger = factory.CreateLogger<UnityKitsLoggerFactoryTests>();
                    logger.LogInformation("Marker {Marker}", marker);
                }

                // ファイル出力は非同期バッファのため、書き出されるまで少し待つ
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
            });
    }
}
