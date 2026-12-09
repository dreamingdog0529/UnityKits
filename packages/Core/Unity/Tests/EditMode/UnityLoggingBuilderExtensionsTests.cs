using System;
using System.IO;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Logging.Tests
{
    public sealed class UnityLoggingBuilderExtensionsTests
    {
        [Test]
        public void DefaultLogDirectory_IsUnderPersistentDataPath()
        {
            var expected = Path.Combine(Application.persistentDataPath, UnityLoggingPaths.DefaultLogDirectoryName);
            Assert.That(UnityLoggingPaths.DefaultLogDirectory, Is.EqualTo(expected));
        }

        [Test]
        public void AddRollingFile_WithCustomDirectory_PrunesOldFiles()
        {
            var directory = Path.Combine(
                Application.temporaryCachePath,
                "UnityKitsLoggingEditMode",
                Guid.NewGuid().ToString("N")
            );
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
                    builder.AddRollingFile(options => options.WithLogDirectory(directory).WithMaxTotalBytes(250))
                );

                Assert.That(File.Exists(oldest), Is.False);
                Assert.That(File.Exists(newest), Is.True);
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
        public void AddRollingFile_WhenLogDirectoryIsNull_FallsBackToDefaultLogDirectory()
        {
            var prefix = $"utfallback{Guid.NewGuid():N}";
            var marker = $"default-dir-marker-{Guid.NewGuid():N}";
            var defaultDirectory = UnityLoggingPaths.DefaultLogDirectory;

            try
            {
                using (
                    var factory = LoggerFactory.Create(builder =>
                        builder
                            .SetMinimumLevel(LogLevel.Information)
                            .AddRollingFile(options => options.WithFileNamePrefix(prefix))
                    )
                )
                {
                    var logger = factory.CreateLogger<UnityLoggingBuilderExtensionsTests>();
                    logger.LogInformation("Marker {Marker}", marker);
                }

                Assert.That(Directory.Exists(defaultDirectory), Is.True);
                var files = Directory.GetFiles(defaultDirectory, $"{prefix}-*.log");
                Assert.That(files.Length, Is.GreaterThanOrEqualTo(1));

                var content = File.ReadAllText(files[0]);
                Assert.That(content, Does.Contain(marker));
            }
            finally
            {
                if (Directory.Exists(defaultDirectory))
                {
                    foreach (var file in Directory.GetFiles(defaultDirectory, $"{prefix}-*.log"))
                    {
                        File.Delete(file);
                    }
                }
            }
        }

        [Test]
        public void AddRollingFile_WhenLogDirectoryIsWhitespace_ThrowsArgumentExceptionWithoutFallback()
        {
            Assert.Throws<ArgumentException>(() =>
                LoggerFactory.Create(builder => builder.AddRollingFile(options => options.LogDirectory = "   "))
            );
        }
    }
}
