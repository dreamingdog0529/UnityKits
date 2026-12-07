using System;
using System.Collections.Generic;
using System.Globalization;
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
        public void GetSnapshot_ReturnsEntriesInOrderAdded()
        {
            var buffer = new LogBuffer();
            buffer.Add(Entry("1")).Add(Entry("2"));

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
        public void Clear_EmptiesBufferAndNotifiesCleared()
        {
            var buffer = new LogBuffer();
            var clearedCount = 0;
            buffer.Cleared += () => clearedCount++;
            buffer.Add(Entry("a"));

            var returned = buffer.Clear();

            Assert.That(returned, Is.SameAs(buffer));
            Assert.That(buffer.Count, Is.EqualTo(0));
            Assert.That(buffer.GetSnapshot(), Is.Empty);
            Assert.That(buffer.TryGetLatest(out _), Is.False);
            Assert.That(clearedCount, Is.EqualTo(1));
        }

        [Test]
        public void TryGetLatest_ReturnsLatestEntry()
        {
            var buffer = new LogBuffer();
            Assert.That(buffer.TryGetLatest(out _), Is.False);

            buffer.Add(Entry("first")).Add(Entry("second"));

            Assert.That(buffer.TryGetLatest(out var latest), Is.True);
            Assert.That(latest.Message, Is.EqualTo("second"));
        }

        [Test]
        public void CountByLevel_AndFilteredSnapshot_ReturnExpectedEntries()
        {
            var buffer = new LogBuffer();
            buffer
                .Add(Entry("trace", LogLevel.Trace))
                .Add(Entry("info", LogLevel.Information))
                .Add(Entry("warn1", LogLevel.Warning))
                .Add(Entry("warn2", LogLevel.Warning))
                .Add(Entry("error", LogLevel.Error));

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
        public void FormatSnapshot_AndWriteTo_IncludeMessageAndException()
        {
            var buffer = new LogBuffer();
            buffer
                .Add(Entry("ok", LogLevel.Information))
                .Add(Entry("boom", LogLevel.Error, new InvalidOperationException("details")));

            var formatted = buffer.FormatSnapshot(LogLevel.Error);

            Assert.That(formatted, Does.Not.Contain("ok"));
            Assert.That(formatted, Does.Contain("[Error] Category: boom"));
            Assert.That(formatted, Does.Contain("InvalidOperationException"));
            Assert.That(formatted, Does.Contain("details"));

            Assert.Throws<ArgumentNullException>(() => buffer.WriteTo(null!));
        }

        [Test]
        public void LogEntry_PreservesExceptionAndEventId()
        {
            var exception = new InvalidOperationException("boom");
            var eventId = new EventId(42, "SaveFailed");
            var entry = new LogEntry(
                DateTimeOffset.UnixEpoch,
                LogLevel.Error,
                "Category",
                "failed",
                exception,
                eventId
            );

            Assert.That(entry.Exception, Is.SameAs(exception));
            Assert.That(entry.EventId, Is.EqualTo(eventId));
        }

        [Test]
        public void LogBufferProvider_CapturesTimestampEventIdAndException_AndDoesNotDisposeBuffer()
        {
            var buffer = new LogBuffer();
            var fixedTime = new FixedTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 30, 0, TimeSpan.Zero));
            var exception = new InvalidOperationException("boom");
            var eventId = new EventId(7, "AudioError");

            using (var provider = new LogBufferProvider(buffer, fixedTime))
            {
                var logger = provider.CreateLogger("Example.Category");
                logger.ZLogError(eventId, exception, $"failed");
            }

            buffer.Add(Entry("still-alive"));
            var snapshot = buffer.GetSnapshot();

            Assert.That(snapshot.Count, Is.EqualTo(2));
            Assert.That(snapshot[0].Category, Is.EqualTo("Example.Category"));
            Assert.That(snapshot[0].Message, Is.EqualTo("failed"));
            Assert.That(snapshot[0].Exception, Is.SameAs(exception));
            Assert.That(snapshot[0].EventId, Is.EqualTo(eventId));
            Assert.That(snapshot[0].Timestamp.ToUniversalTime(), Is.EqualTo(fixedTime.GetUtcNow()));
            Assert.That(snapshot[1].Message, Is.EqualTo("still-alive"));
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
