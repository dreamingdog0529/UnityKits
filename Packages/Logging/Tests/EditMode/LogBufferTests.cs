using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;
using UnityKits.Logging;

namespace UnityKits.Logging.Tests
{
    public sealed class LogBufferTests
    {
        private static LogEntry Entry(string message, Exception exception = null) => new(DateTimeOffset.UnixEpoch, LogLevel.Information, "Category", message, exception);

        [Test]
        public void Constructor_NonPositiveCapacity_ThrowsArgumentOutOfRangeException()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new LogBuffer(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new LogBuffer(-1));
        }

        [Test]
        public void GetSnapshot_ReturnsEntriesInOrderAdded()
        {
            using var buffer = new LogBuffer();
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
            using var buffer = new LogBuffer(capacity: 3);
            for (var i = 1; i <= 5; i++)
                buffer.Add(Entry(i.ToString()));

            var snapshot = buffer.GetSnapshot();

            Assert.That(buffer.Count, Is.EqualTo(3));
            Assert.That(snapshot[0].Message, Is.EqualTo("3"));
            Assert.That(snapshot[2].Message, Is.EqualTo("5"));
        }

        [Test]
        public void Added_NotifiesEachEntry()
        {
            using var buffer = new LogBuffer();
            var received = new List<LogEntry>();
            using var subscription = buffer.Added.Subscribe(received.Add);

            buffer.Add(Entry("a"));
            buffer.Add(Entry("b"));

            Assert.That(received.Count, Is.EqualTo(2));
            Assert.That(received[1].Message, Is.EqualTo("b"));
        }

        [Test]
        public void Clear_EmptiesBufferAndNotifiesCleared()
        {
            using var buffer = new LogBuffer();
            var clearedCount = 0;
            using var subscription = buffer.Cleared.Subscribe(_ => clearedCount++);
            buffer.Add(Entry("a"));

            buffer.Clear();

            Assert.That(buffer.Count, Is.EqualTo(0));
            Assert.That(buffer.GetSnapshot(), Is.Empty);
            Assert.That(clearedCount, Is.EqualTo(1));
        }

        [Test]
        public void Dispose_SuppressesFurtherAddsAndClearNotifications()
        {
            var buffer = new LogBuffer();
            var addedCount = 0;
            var clearedCount = 0;
            using var addedSub = buffer.Added.Subscribe(_ => addedCount++);
            using var clearedSub = buffer.Cleared.Subscribe(_ => clearedCount++);
            buffer.Add(Entry("before"));

            buffer.Dispose();
            buffer.Add(Entry("after"));
            buffer.Clear();

            Assert.That(buffer.Count, Is.EqualTo(1));
            Assert.That(addedCount, Is.EqualTo(1));
            Assert.That(clearedCount, Is.EqualTo(0));
        }

        [Test]
        public void LogEntry_PreservesExceptionReference()
        {
            var exception = new InvalidOperationException("boom");
            var withException = new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Error, "Category", "failed", exception);
            var withoutException = new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Information, "Category", "ok");

            Assert.That(withException.Exception, Is.SameAs(exception));
            Assert.That(withoutException.Exception, Is.Null);
        }

        [Test]
        public void LogBufferProvider_LogsExceptionReferenceAndDoesNotDisposeBuffer()
        {
            using var buffer = new LogBuffer();
            var exception = new InvalidOperationException("boom");

            using (var provider = new LogBufferProvider(buffer))
            {
                var logger = provider.CreateLogger("Example.Category");
                logger.LogError(exception, "failed");
            }

            buffer.Add(Entry("still-alive"));
            var snapshot = buffer.GetSnapshot();

            Assert.That(snapshot.Count, Is.EqualTo(2));
            Assert.That(snapshot[0].Category, Is.EqualTo("Example.Category"));
            Assert.That(snapshot[0].Message, Is.EqualTo("failed"));
            Assert.That(snapshot[0].Exception, Is.SameAs(exception));
            Assert.That(snapshot[1].Message, Is.EqualTo("still-alive"));
        }
    }
}
