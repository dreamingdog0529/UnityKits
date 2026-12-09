using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;

namespace UnityKits.Logging.Tests
{
    public sealed class LoggingR3UnityTests
    {
        private static readonly DateTimeOffset FixedTimestamp = new(2026, 4, 1, 12, 34, 56, TimeSpan.FromHours(9));

        [Test]
        public void ObserveAdded_EmitsEntriesUntilDisposed()
        {
            var buffer = new LogBuffer();
            var received = new List<LogEntry>();

            var subscription = buffer.ObserveAdded().Subscribe(entry => received.Add(entry));

            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "Unity.R3", "first"));
            buffer.Add(new LogEntry(FixedTimestamp.AddSeconds(1), LogLevel.Warning, "Unity.R3", "second"));

            subscription.Dispose();
            buffer.Add(new LogEntry(FixedTimestamp.AddSeconds(2), LogLevel.Error, "Unity.R3", "after-dispose"));

            Assert.That(received.Count, Is.EqualTo(2));
            Assert.That(received[0].Message, Is.EqualTo("first"));
            Assert.That(received[1].Message, Is.EqualTo("second"));
        }

        [Test]
        public void ObserveCleared_EmitsUnitOnClearUntilDisposed()
        {
            var buffer = new LogBuffer();
            var clearCount = 0;

            var subscription = buffer.ObserveCleared().Subscribe(_ => clearCount++);

            buffer.Clear();
            buffer.Clear();

            subscription.Dispose();
            buffer.Clear();

            Assert.That(clearCount, Is.EqualTo(2));
        }

        [Test]
        public void ObserveMinimumLevel_ReplaysCurrentAndEmitsUpdatesUntilDisposed()
        {
            var filter = new LogLevelFilter(LogLevel.Information);
            var replayReceived = new List<LogLevel>();
            var liveReceived = new List<LogLevel>();

            var replaySubscription = filter
                .ObserveMinimumLevel(replayCurrent: true)
                .Subscribe(level => replayReceived.Add(level));
            var liveSubscription = filter
                .ObserveMinimumLevel(replayCurrent: false)
                .Subscribe(level => liveReceived.Add(level));

            filter.MinimumLevel = LogLevel.Warning;
            filter.MinimumLevel = LogLevel.Error;

            replaySubscription.Dispose();
            liveSubscription.Dispose();
            filter.MinimumLevel = LogLevel.Critical;

            Assert.That(replayReceived, Is.EqualTo(new[] { LogLevel.Information, LogLevel.Warning, LogLevel.Error }));
            Assert.That(liveReceived, Is.EqualTo(new[] { LogLevel.Warning, LogLevel.Error }));
        }
    }
}
