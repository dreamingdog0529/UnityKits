using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using ZLogger;

namespace UnityKits.Logging.Tests
{
    public sealed class LogBufferTests
    {
        private static LogEntry Entry(
            string message,
            LogLevel level = LogLevel.Information,
            Exception? exception = null,
            EventId eventId = default
        ) => new(DateTimeOffset.UnixEpoch, level, "Category", message, exception, eventId);

        [Test]
        public void Constructor_NonPositiveCapacity_ThrowsArgumentOutOfRangeException()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new LogBuffer(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new LogBuffer(-1));
        }

        [Test]
        public void CapacityOne_OverwritesOldestAndPreservesLatest()
        {
            var buffer = new LogBuffer(capacity: 1);

            buffer.Add(Entry("first"));
            buffer.Add(Entry("second"));

            var snapshot = buffer.GetSnapshot();
            Assert.That(buffer.Count, Is.EqualTo(1));
            Assert.That(snapshot.Count, Is.EqualTo(1));
            Assert.That(snapshot[0].Message, Is.EqualTo("second"));
            Assert.That(buffer.TryGetLatest(out var latest), Is.True);
            Assert.That(latest.Message, Is.EqualTo("second"));
        }

        [Test]
        public void GetSnapshot_ReturnsEntriesInOrderAdded()
        {
            var buffer = new LogBuffer();
            buffer.Add(Entry("1"));
            buffer.Add(Entry("2"));

            var snapshot = buffer.GetSnapshot();

            Assert.That(snapshot.Count, Is.EqualTo(2));
            Assert.That(snapshot[0].Message, Is.EqualTo("1"));
            Assert.That(snapshot[1].Message, Is.EqualTo("2"));
        }

        [Test]
        public void Add_BeyondCapacity_DropsOldest()
        {
            var buffer = new LogBuffer(capacity: 3);
            for (var i = 1; i <= 5; i++)
            {
                buffer.Add(Entry(i.ToString(CultureInfo.InvariantCulture)));
            }

            var snapshot = buffer.GetSnapshot();

            Assert.That(buffer.Count, Is.EqualTo(3));
            Assert.That(snapshot[0].Message, Is.EqualTo("3"));
            Assert.That(snapshot[1].Message, Is.EqualTo("4"));
            Assert.That(snapshot[2].Message, Is.EqualTo("5"));
        }

        [Test]
        public void Added_NotifiesEachEntry()
        {
            var buffer = new LogBuffer();
            var received = new List<LogEntry>();
            buffer.Added += received.Add;

            buffer.Add(Entry("a"));
            buffer.Add(Entry("b"));

            Assert.That(received.Count, Is.EqualTo(2));
            Assert.That(received[1].Message, Is.EqualTo("b"));
        }

        [Test]
        public void Clear_EmptiesBufferAllowsReuseAndNotifiesCleared()
        {
            var buffer = new LogBuffer(capacity: 2);
            var clearedCount = 0;
            buffer.Cleared += () => clearedCount++;
            buffer.Add(Entry("a"));

            buffer.Clear();

            Assert.That(buffer.Count, Is.EqualTo(0));
            Assert.That(buffer.GetSnapshot(), Is.Empty);
            Assert.That(buffer.TryGetLatest(out _), Is.False);
            Assert.That(clearedCount, Is.EqualTo(1));

            buffer.Add(Entry("after-clear"));
            Assert.That(buffer.Count, Is.EqualTo(1));
            Assert.That(buffer.GetSnapshot()[0].Message, Is.EqualTo("after-clear"));
            Assert.That(buffer.TryGetLatest(out var latest), Is.True);
            Assert.That(latest.Message, Is.EqualTo("after-clear"));
        }

        [Test]
        public void TryGetLatest_ReturnsLatestEntry()
        {
            var buffer = new LogBuffer();
            Assert.That(buffer.TryGetLatest(out _), Is.False);

            buffer.Add(Entry("first"));
            buffer.Add(Entry("second"));

            Assert.That(buffer.TryGetLatest(out var latest), Is.True);
            Assert.That(latest.Message, Is.EqualTo("second"));
        }

        [Test]
        public void CountByLevel_AndFilteredSnapshot_ReturnExpectedEntries()
        {
            var buffer = new LogBuffer();
            buffer.Add(Entry("trace", LogLevel.Trace));
            buffer.Add(Entry("info", LogLevel.Information));
            buffer.Add(Entry("warn1", LogLevel.Warning));
            buffer.Add(Entry("warn2", LogLevel.Warning));
            buffer.Add(Entry("error", LogLevel.Error));

            Assert.That(buffer.CountByLevel(LogLevel.Warning), Is.EqualTo(2));
            Assert.That(buffer.CountByLevel(LogLevel.Error), Is.EqualTo(1));
            Assert.That(buffer.CountByLevel(LogLevel.Critical), Is.EqualTo(0));

            var warningsAndAbove = buffer.GetSnapshot(LogLevel.Warning);
            Assert.That(warningsAndAbove.Count, Is.EqualTo(3));
            Assert.That(warningsAndAbove[0].Message, Is.EqualTo("warn1"));
            Assert.That(warningsAndAbove[2].Message, Is.EqualTo("error"));

            Assert.That(buffer.GetSnapshot(LogLevel.None), Is.Empty);
        }

        [Test]
        public void LogLevelNoneEntries_AreExcludedConsistentlyByGetSnapshotFormatSnapshotAndWriteTo()
        {
            var buffer = new LogBuffer();
            buffer.Add(Entry("hidden-none", LogLevel.None));
            buffer.Add(Entry("visible-trace", LogLevel.Trace));

            var filtered = buffer.GetSnapshot(LogLevel.Trace);
            var formatted = buffer.FormatSnapshot(LogLevel.Trace);
            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            buffer.WriteTo(writer, LogLevel.Trace);

            Assert.That(filtered.Count, Is.EqualTo(1));
            Assert.That(filtered[0].Message, Is.EqualTo("visible-trace"));
            Assert.That(formatted, Does.Not.Contain("hidden-none"));
            Assert.That(formatted, Does.Contain("[Trace] Category: visible-trace"));
            Assert.That(writer.ToString(), Is.EqualTo(formatted));
        }

        [Test]
        public void FormatSnapshot_AndWriteTo_IncludeMessageAndException()
        {
            var buffer = new LogBuffer();
            buffer.Add(Entry("ok", LogLevel.Information));
            buffer.Add(Entry("boom", LogLevel.Error, new InvalidOperationException("details")));

            var formatted = buffer.FormatSnapshot(LogLevel.Error);

            Assert.That(formatted, Does.Not.Contain("ok"));
            Assert.That(formatted, Does.Contain("[Error] Category: boom"));
            Assert.That(formatted, Does.Contain("InvalidOperationException"));
            Assert.That(formatted, Does.Contain("details"));

            Assert.Throws<ArgumentNullException>(() => buffer.WriteTo(null!));
        }

        [Test]
        public void CopySnapshotTo_ClearsDestinationAndCopiesOldestToNewest()
        {
            var buffer = new LogBuffer(capacity: 3);
            buffer.Add(Entry("1"));
            buffer.Add(Entry("2"));
            buffer.Add(Entry("3"));
            buffer.Add(Entry("4"));

            var destination = new List<LogEntry> { Entry("stale") };
            buffer.CopySnapshotTo(destination);

            Assert.That(destination.Count, Is.EqualTo(3));
            Assert.That(destination[0].Message, Is.EqualTo("2"));
            Assert.That(destination[1].Message, Is.EqualTo("3"));
            Assert.That(destination[2].Message, Is.EqualTo("4"));
            Assert.Throws<ArgumentNullException>(() => buffer.CopySnapshotTo(null!));
        }

        [Test]
        public void LogEntry_NormalizesNullCategoryAndMessage_AndPreservesExceptionAndEventId()
        {
            var exception = new InvalidOperationException("boom");
            var eventId = new EventId(42, "SaveFailed");
            var entry = new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Error, null, null, exception, eventId);

            Assert.That(entry.Category, Is.EqualTo(string.Empty));
            Assert.That(entry.Message, Is.EqualTo(string.Empty));
            Assert.That(entry.Exception, Is.SameAs(exception));
            Assert.That(entry.EventId, Is.EqualTo(eventId));
        }

        [Test]
        public void LogEntry_DefaultInstance_NormalizesNulls_AndImplementsEquatable()
        {
            LogEntry defaultEntry = default;
            var equivalentDefault = new LogEntry(default, LogLevel.Trace, null, null);

            Assert.That(defaultEntry.Category, Is.EqualTo(string.Empty));
            Assert.That(defaultEntry.Message, Is.EqualTo(string.Empty));
            Assert.That(defaultEntry.Exception, Is.Null);
            Assert.That(defaultEntry.EventId, Is.EqualTo(default(EventId)));
            Assert.That(defaultEntry.Equals(equivalentDefault), Is.True);
            Assert.That(defaultEntry == equivalentDefault, Is.True);
            Assert.That(defaultEntry != equivalentDefault, Is.False);
            Assert.That(defaultEntry.GetHashCode(), Is.EqualTo(equivalentDefault.GetHashCode()));

            var exception = new InvalidOperationException("boom");
            var eventId = new EventId(12, "Evt");
            var a = new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Error, "Cat", "Msg", exception, eventId);
            var b = new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Error, "Cat", "Msg", exception, eventId);
            var diffTimestamp = new LogEntry(
                DateTimeOffset.UnixEpoch.AddSeconds(1),
                LogLevel.Error,
                "Cat",
                "Msg",
                exception,
                eventId
            );
            var diffLevel = new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Warning, "Cat", "Msg", exception, eventId);
            var diffCategory = new LogEntry(
                DateTimeOffset.UnixEpoch,
                LogLevel.Error,
                "Other",
                "Msg",
                exception,
                eventId
            );
            var diffMessage = new LogEntry(
                DateTimeOffset.UnixEpoch,
                LogLevel.Error,
                "Cat",
                "Other",
                exception,
                eventId
            );
            var diffException = new LogEntry(
                DateTimeOffset.UnixEpoch,
                LogLevel.Error,
                "Cat",
                "Msg",
                new InvalidOperationException("other"),
                eventId
            );
            var diffEventId = new LogEntry(
                DateTimeOffset.UnixEpoch,
                LogLevel.Error,
                "Cat",
                "Msg",
                exception,
                new EventId(13, "Evt")
            );

            Assert.That(a.Equals(b), Is.True);
            Assert.That(a.Equals((object)b), Is.True);
            Assert.That(a == b, Is.True);
            Assert.That(a != b, Is.False);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));

            Assert.That(a.Equals((object?)"not-an-entry"), Is.False);
            Assert.That(a != diffTimestamp, Is.True);
            Assert.That(a != diffLevel, Is.True);
            Assert.That(a != diffCategory, Is.True);
            Assert.That(a != diffMessage, Is.True);
            Assert.That(a != diffException, Is.True);
            Assert.That(a != diffEventId, Is.True);
        }

        [Test]
        public void GetSnapshot_UndefinedLogLevel_ReturnsEmptyAndExcludesUndefinedEntries()
        {
            var buffer = new LogBuffer();
            buffer.Add(Entry("neg", (LogLevel)(-1)));
            buffer.Add(Entry("valid", LogLevel.Information));
            buffer.Add(Entry("over", (LogLevel)7));

            var filtered = buffer.GetSnapshot(LogLevel.Trace);
            Assert.That(filtered.Count, Is.EqualTo(1));
            Assert.That(filtered[0].Message, Is.EqualTo("valid"));

            Assert.That(buffer.GetSnapshot((LogLevel)(-1)), Is.Empty);
            Assert.That(buffer.GetSnapshot((LogLevel)7), Is.Empty);
        }

        [Test]
        public void LogBufferProvider_NullFormatterOrNullFormattedMessage_HandlesEdgeCases()
        {
            var buffer = new LogBuffer();
            var exception = new InvalidOperationException("boom");

            using (var provider = new LogBufferProvider(buffer))
            {
                var logger = provider.CreateLogger("Example.NullFormatter");
                logger.Log(LogLevel.Information, default, "ignored", null, null!);
                logger.Log(LogLevel.Error, default, "kept-null-formatter", exception, null!);
                logger.Log(LogLevel.Information, default, "ignored", null, static (_, _) => null!);
                logger.Log(LogLevel.Error, default, "kept-null-result", exception, static (_, _) => null!);
            }

            var snapshot = buffer.GetSnapshot();
            Assert.That(snapshot.Count, Is.EqualTo(2));
            Assert.That(snapshot[0].Message, Is.EqualTo(string.Empty));
            Assert.That(snapshot[0].Exception, Is.SameAs(exception));
            Assert.That(snapshot[1].Message, Is.EqualTo(string.Empty));
            Assert.That(snapshot[1].Exception, Is.SameAs(exception));
        }

        [Test]
        public void LogBufferProvider_CapturesTimestampEventIdAndException_AndHandlesEdgeCases()
        {
            Assert.Throws<ArgumentNullException>(() => new LogBufferProvider(null!));

            var buffer = new LogBuffer();
            var fixedTime = new FixedTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 30, 0, TimeSpan.Zero));
            var exception = new InvalidOperationException("boom");
            var eventId = new EventId(7, "AudioError");

            using (var provider = new LogBufferProvider(buffer, fixedTime))
            {
                var logger = provider.CreateLogger("Example.Category");
                using (var scope = logger.BeginScope("scope"))
                {
                    Assert.That(scope, Is.Not.Null);
                }

                Assert.That(logger.IsEnabled(LogLevel.None), Is.False);
                logger.Log(LogLevel.None, eventId, "ignored", null, static (s, _) => s);
                logger.Log(LogLevel.Information, eventId, string.Empty, null, static (s, _) => s);
                logger.Log(LogLevel.Error, eventId, string.Empty, exception, static (s, _) => s);
                logger.ZLogError(eventId, exception, $"failed");
            }

            buffer.Add(Entry("still-alive"));
            var snapshot = buffer.GetSnapshot();

            Assert.That(snapshot.Count, Is.EqualTo(3));
            Assert.That(snapshot[0].Message, Is.EqualTo(string.Empty));
            Assert.That(snapshot[0].Exception, Is.SameAs(exception));
            Assert.That(snapshot[1].Category, Is.EqualTo("Example.Category"));
            Assert.That(snapshot[1].Message, Is.EqualTo("failed"));
            Assert.That(snapshot[1].Exception, Is.SameAs(exception));
            Assert.That(snapshot[1].EventId, Is.EqualTo(eventId));
            Assert.That(snapshot[1].Timestamp.ToUniversalTime(), Is.EqualTo(fixedTime.GetUtcNow()));
            Assert.That(snapshot[2].Message, Is.EqualTo("still-alive"));
        }

        [Test]
        public void Events_FireOutsideLock_AndIsolateSubscriberExceptions()
        {
            var buffer = new LogBuffer();
            var addedOutsideLock = false;
            var clearedOutsideLock = false;
            var addedSecondCount = 0;
            var clearedSecondCount = 0;

            buffer.Added += _ =>
            {
                var task = Task.Run(() => buffer.Count);
                addedOutsideLock = task.Wait(TimeSpan.FromSeconds(5));
                throw new InvalidOperationException("added-boom");
            };
            buffer.Added += _ => addedSecondCount++;

            buffer.Cleared += () =>
            {
                var task = Task.Run(() => buffer.Count);
                clearedOutsideLock = task.Wait(TimeSpan.FromSeconds(5));
                throw new InvalidOperationException("cleared-boom");
            };
            buffer.Cleared += () => clearedSecondCount++;

            using var provider = new LogBufferProvider(buffer);
            var logger = provider.CreateLogger("Example");

            Assert.DoesNotThrow(() => logger.ZLogInformation($"hello"));
            Assert.DoesNotThrow(() => buffer.Clear());
            Assert.That(addedOutsideLock, Is.True);
            Assert.That(clearedOutsideLock, Is.True);
            Assert.That(addedSecondCount, Is.EqualTo(1));
            Assert.That(clearedSecondCount, Is.EqualTo(1));
        }

        [Test]
        public void ConcurrentWritesAndReads_DoNotThrowOrExceedCapacity()
        {
            var buffer = new LogBuffer(capacity: 32);
            var tasks = new Task[6];

            for (var t = 0; t < tasks.Length; t++)
            {
                var workerId = t;
                tasks[t] = Task.Run(() =>
                {
                    for (var i = 0; i < 300; i++)
                    {
                        if (workerId % 2 == 0)
                        {
                            if (i % 50 == 49)
                            {
                                buffer.Clear();
                            }
                            else
                            {
                                buffer.Add(Entry($"w{workerId}-{i}", LogLevel.Warning));
                            }
                        }
                        else
                        {
                            _ = buffer.GetSnapshot();
                            _ = buffer.CountByLevel(LogLevel.Warning);
                            _ = buffer.TryGetLatest(out _);
                            _ = buffer.FormatSnapshot(LogLevel.Warning);
                        }
                    }
                });
            }

            Assert.DoesNotThrow(() => Task.WaitAll(tasks));
            Assert.That(buffer.Count, Is.LessThanOrEqualTo(buffer.Capacity));
        }

        private sealed class FixedTimeProvider : TimeProvider
        {
            private readonly DateTimeOffset _utcNow;

            public FixedTimeProvider(DateTimeOffset utcNow)
            {
                _utcNow = utcNow;
            }

            public override DateTimeOffset GetUtcNow() => _utcNow;
        }
    }
}
