#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;
using UnityKits.Logging;

namespace UnityKits.Logging.Tests
{
    /// <summary>ログのリングバッファのテスト</summary>
    public sealed class LogBufferTests
    {
        private static LogEntry Entry(string message) => new(DateTimeOffset.UnixEpoch, LogLevel.Information, "Category", message, null);

        [Test]
        public void Snapshot_ReturnsEntriesInOrderAdded()
        {
            using var buffer = new LogBuffer();
            buffer.Add(Entry("1"));
            buffer.Add(Entry("2"));

            var snapshot = buffer.Snapshot();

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

            var snapshot = buffer.Snapshot();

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
        public void Clear_EmptiesBuffer()
        {
            using var buffer = new LogBuffer();
            buffer.Add(Entry("a"));

            buffer.Clear();

            Assert.That(buffer.Count, Is.EqualTo(0));
            Assert.That(buffer.Snapshot(), Is.Empty);
        }
    }
}
