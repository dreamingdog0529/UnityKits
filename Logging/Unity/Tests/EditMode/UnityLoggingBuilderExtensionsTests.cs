using System;
using System.IO;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Logging.Unity;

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
        public void AddUnityRollingFile_WithCustomDirectory_PrunesOldFiles()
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
                    builder.AddUnityRollingFile(options => options.WithLogDirectory(directory).WithMaxTotalBytes(250))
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
    }
}
