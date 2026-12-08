using System;
using System.IO;
using NUnit.Framework;

namespace UnityKits.Logging.Tests
{
    public sealed class LogFileRetentionTests
    {
        private string _directory = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "UnityKitsLoggingTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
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
        public void Prune_SameLastWriteTime_BreaksTiesByOrdinalFileName()
        {
            var first = CreateLogFile("app-2026-01-01_000.log", 100, day: 1);
            var second = CreateLogFile("app-2026-01-01_001.log", 100, day: 1);
            var third = CreateLogFile("app-2026-01-01_002.log", 100, day: 1);

            LogFileRetention.Prune(_directory, maxTotalBytes: 150);

            Assert.That(File.Exists(first), Is.False);
            Assert.That(File.Exists(second), Is.False);
            Assert.That(File.Exists(third), Is.True);
        }

        [Test]
        public void Prune_SameLastWriteTime_BreaksTiesByNumericSequenceNumber()
        {
            var older = CreateLogFile("app-2026-12-08_999.log", 100, day: 8);
            var newer = CreateLogFile("app-2026-12-08_1000.log", 100, day: 8);

            LogFileRetention.Prune(_directory, maxTotalBytes: 150);

            Assert.That(File.Exists(older), Is.False);
            Assert.That(File.Exists(newer), Is.True);
        }

        [Test]
        public void Prune_OverlappingPrefixAndNonZLoggerFiles_AreNotDeleted()
        {
            var overlappingPrefix = CreateLogFile("app-net-2026-12-08_000.log", 500, day: 1);
            var backupFile = CreateLogFile("app-backup.log", 500, day: 1);
            var invalidDate = CreateLogFile("app-notadate_000.log", 500, day: 1);
            var invalidSeq = CreateLogFile("app-2026-12-08_abc.log", 500, day: 1);
            var appOld = CreateLogFile("app-2026-12-08_000.log", 100, day: 2);
            var appNew = CreateLogFile("app-2026-12-08_001.log", 100, day: 3);

            LogFileRetention.Prune(_directory, maxTotalBytes: 150, fileNamePrefix: "app");

            Assert.That(File.Exists(overlappingPrefix), Is.True);
            Assert.That(File.Exists(backupFile), Is.True);
            Assert.That(File.Exists(invalidDate), Is.True);
            Assert.That(File.Exists(invalidSeq), Is.True);
            Assert.That(File.Exists(appOld), Is.False);
            Assert.That(File.Exists(appNew), Is.True);
        }

        [Test]
        public void Prune_LockedOldestFile_DoesNotThrowAndContinuesToNextOldest()
        {
            var first = CreateLogFile("app-2026-01-01_000.log", 100, day: 1);
            var second = CreateLogFile("app-2026-01-02_000.log", 100, day: 2);
            var third = CreateLogFile("app-2026-01-03_000.log", 100, day: 3);

            using (new FileStream(first, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.DoesNotThrow(() => LogFileRetention.Prune(_directory, maxTotalBytes: 150));
            }

            Assert.That(File.Exists(second), Is.False);
            Assert.That(File.Exists(third), Is.True);
            if (OperatingSystem.IsWindows())
            {
                Assert.That(File.Exists(first), Is.True);
            }
        }

        [Test]
        public void Prune_SymbolicLink_IsExcludedAndTargetIsNotDeleted()
        {
            var outsideDir = Path.Combine(Path.GetTempPath(), "UnityKitsLoggingTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outsideDir);
            try
            {
                var outsideTarget = Path.Combine(outsideDir, "secret.log");
                File.WriteAllBytes(outsideTarget, new byte[500]);

                var symlinkPath = Path.Combine(_directory, "app-2026-01-01_000.log");
                try
                {
                    File.CreateSymbolicLink(symlinkPath, outsideTarget);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Assert.Ignore($"Symbolic links are not supported in this environment: {ex.Message}");
                    return;
                }

                var realOld = CreateLogFile("app-2026-01-02_000.log", 100, day: 2);
                var realNew = CreateLogFile("app-2026-01-03_000.log", 100, day: 3);

                LogFileRetention.Prune(_directory, maxTotalBytes: 100);

                Assert.That(File.Exists(outsideTarget), Is.True);
                Assert.That(File.Exists(symlinkPath), Is.True);
                Assert.That(File.Exists(realOld), Is.False);
                Assert.That(File.Exists(realNew), Is.True);
            }
            finally
            {
                if (Directory.Exists(outsideDir))
                {
                    Directory.Delete(outsideDir, recursive: true);
                }
            }
        }

        [Test]
        public void Prune_NonMatchingFiles_AreNotDeleted()
        {
            var otherLog = CreateLogFile("other.log", 500, day: 1);
            var bareAppLog = CreateLogFile("app.log", 500, day: 1);
            var textFile = CreateLogFile("app-2026-01-01_000.txt", 500, day: 1);
            var otherPrefix = CreateLogFile("other-2026-01-01_000.log", 500, day: 1);
            var appNew = CreateLogFile("app-2026-01-02_000.log", 100, day: 2);

            LogFileRetention.Prune(_directory, maxTotalBytes: 50);

            Assert.That(File.Exists(otherLog), Is.True);
            Assert.That(File.Exists(bareAppLog), Is.True);
            Assert.That(File.Exists(textFile), Is.True);
            Assert.That(File.Exists(otherPrefix), Is.True);
            Assert.That(File.Exists(appNew), Is.True);
        }

        [Test]
        public void Prune_InvalidArguments_ThrowExpectedExceptions()
        {
            Assert.Throws<ArgumentNullException>(() => LogFileRetention.Prune(null!, 100));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(string.Empty, 100));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune("   ", 100));

            Assert.Throws<ArgumentNullException>(() => LogFileRetention.Prune(_directory, 100, null!));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, string.Empty));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "   "));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "../x"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "a/b"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "a\\b"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "*"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "?"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "a.b"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, ".."));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "a:b"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "a<b"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "a>b"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "a\"b"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "a|b"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "a\tb"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, " app "));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, " app"));
            Assert.Throws<ArgumentException>(() => LogFileRetention.Prune(_directory, 100, "app "));
        }

        [Test]
        public void Prune_EmptyDirectory_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => LogFileRetention.Prune(_directory, maxTotalBytes: 100));
            Assert.That(Directory.GetFiles(_directory), Is.Empty);
        }

        [TestCase(0L)]
        [TestCase(-1L)]
        public void Prune_NonPositiveMaxTotalBytes_KeepsLatestSingleFile(long maxTotalBytes)
        {
            var oldest = CreateLogFile("app-2026-01-01_000.log", 100, day: 1);
            var middle = CreateLogFile("app-2026-01-02_000.log", 100, day: 2);
            var latest = CreateLogFile("app-2026-01-03_000.log", 100, day: 3);

            LogFileRetention.Prune(_directory, maxTotalBytes);

            Assert.That(File.Exists(oldest), Is.False);
            Assert.That(File.Exists(middle), Is.False);
            Assert.That(File.Exists(latest), Is.True);
        }

        [Test]
        public void Prune_SingleFileOverCap_KeepsTheFile()
        {
            var only = CreateLogFile("app-2026-01-01_000.log", 1000, day: 1);

            LogFileRetention.Prune(_directory, maxTotalBytes: 100);

            Assert.That(File.Exists(only), Is.True);
        }

        [Test]
        public void Prune_RespectsCustomFileNamePrefix()
        {
            var appLog = CreateLogFile("app-2026-01-01_000.log", 1000, day: 1);
            var gameOld = CreateLogFile("game-2026-01-01_000.log", 200, day: 1);
            var gameNew = CreateLogFile("game-2026-01-02_000.log", 200, day: 2);

            LogFileRetention.Prune(_directory, maxTotalBytes: 250, fileNamePrefix: "game");

            Assert.That(File.Exists(appLog), Is.True);
            Assert.That(File.Exists(gameOld), Is.False);
            Assert.That(File.Exists(gameNew), Is.True);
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
