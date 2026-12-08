using System;
using System.Collections;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Logging.Tests
{
    public sealed class UnityLoggingPlayModeTests
    {
        [UnityTest]
        public IEnumerator AddRollingFile_WritesMessageToFile()
        {
            var directory = Path.Combine(
                Application.temporaryCachePath,
                "LoggingPlayModeTests",
                Guid.NewGuid().ToString("N")
            );
            var marker = $"rolling-{Guid.NewGuid():N}";

            try
            {
                using (
                    var factory = LoggerFactory.Create(builder =>
                        builder
                            .SetMinimumLevel(LogLevel.Trace)
                            .AddRollingFile(options => options.WithLogDirectory(directory))
                    )
                )
                {
                    var logger = factory.CreateLogger<UnityLoggingPlayModeTests>();
                    logger.LogInformation("Marker {Marker}", marker);
                }

                string? found = null;
                var wait = new WaitForSecondsRealtime(0.1f);
                for (var i = 0; i < 50 && found is null; i++)
                {
                    if (Directory.Exists(directory))
                    {
                        foreach (var file in Directory.GetFiles(directory, "*.log"))
                        {
                            var text = TryReadAllTextShared(file);
                            if (text is not null && text.Contains(marker))
                            {
                                found = text;
                                break;
                            }
                        }
                    }

                    if (found is null)
                    {
                        yield return wait;
                    }
                }

                Assert.That(found, Is.Not.Null, "ログファイルにマーカー文字列が書き出されませんでした");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        private static string? TryReadAllTextShared(string path)
        {
            try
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
            catch (IOException)
            {
                return null;
            }
        }
    }
}
