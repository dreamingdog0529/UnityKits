#nullable enable
using System;
using System.IO;
using NUnit.Framework;
using UnityKits.Logging;

namespace UnityKits.Logging.Tests
{
    /// <summary>ローリングファイルログの総保持量上限のテスト</summary>
    public sealed class LogFileRetentionTests
    {
        private string _directory = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "LoggingTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }

        [Test]
        public void Prune_WithinCap_DeletesNothing()
        {
            var first = CreateLogFile("app-2026-01-01_000.log", 100, day: 1);
            var second = CreateLogFile("app-2026-01-02_000.log", 100, day: 2);

            LogFileRetention.Prune(_directory, maxTotalBytes: 200);

            Assert.That(File.Exists(first), Is.True);
            Assert.That(File.Exists(second), Is.True);
        }

        [Test]
        public void Prune_OverCap_DeletesOldestUntilWithinCap()
        {
            var paths = new string[5];
            for (var i = 0; i < paths.Length; i++)
            {
                paths[i] = CreateLogFile($"app-2026-01-0{i + 1}_000.log", 100, day: i + 1);
            }

            LogFileRetention.Prune(_directory, maxTotalBytes: 250);

            Assert.That(File.Exists(paths[0]), Is.False);
            Assert.That(File.Exists(paths[1]), Is.False);
            Assert.That(File.Exists(paths[2]), Is.False);
            Assert.That(File.Exists(paths[3]), Is.True);
            Assert.That(File.Exists(paths[4]), Is.True);
        }

        [Test]
        public void Prune_SingleFileOverCap_KeepsTheFile()
        {
            var only = CreateLogFile("app-2026-01-01_000.log", 1000, day: 1);

            LogFileRetention.Prune(_directory, maxTotalBytes: 100);

            Assert.That(File.Exists(only), Is.True);
        }

        [Test]
        public void Prune_IgnoresFilesThatAreNotRollingLogs()
        {
            var otherLog = Path.Combine(_directory, "other.log");
            File.WriteAllBytes(otherLog, new byte[1000]);
            var textFile = Path.Combine(_directory, "app-notes.txt");
            File.WriteAllBytes(textFile, new byte[1000]);
            var rolling = CreateLogFile("app-2026-01-01_000.log", 100, day: 1);

            LogFileRetention.Prune(_directory, maxTotalBytes: 10);

            Assert.That(File.Exists(otherLog), Is.True);
            Assert.That(File.Exists(textFile), Is.True);
            Assert.That(File.Exists(rolling), Is.True);
        }

        [Test]
        public void Prune_MissingDirectory_DoesNotThrow()
        {
            var missing = Path.Combine(_directory, "missing");

            Assert.DoesNotThrow(() => LogFileRetention.Prune(missing, maxTotalBytes: 100));
        }

        private string CreateLogFile(string name, int sizeBytes, int day)
        {
            var path = Path.Combine(_directory, name);
            File.WriteAllBytes(path, new byte[sizeBytes]);
            File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc));
            return path;
        }
    }
}
