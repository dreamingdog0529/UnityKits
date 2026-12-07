using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;

namespace UnityKits.Logging.R3.Tests
{
    public sealed class LoggingR3ExtensionsTests
    {
        private static readonly string[] _expectedMessages = { "first", "second" };
        private static readonly LogLevel[] _expectedReplayedLevels = { LogLevel.Warning, LogLevel.Error };
        private static readonly LogLevel[] _expectedLiveLevels = { LogLevel.Error };

        private static LogEntry Entry(string message) =>
            new(DateTimeOffset.UnixEpoch, LogLevel.Information, "Example", message);

        [Test]
        public void ObserveAdded_ReceivesEntriesUntilDisposed()
        {
            var buffer = new LogBuffer();
            var received = new List<string>();

            using (buffer.ObserveAdded().Subscribe(entry => received.Add(entry.Message)))
            {
                buffer.Add(Entry("first"));
                buffer.Add(Entry("second"));
            }

            buffer.Add(Entry("third"));

            Assert.That(received, Is.EqualTo(_expectedMessages));
        }

        [Test]
        public void ObserveCleared_ReceivesEventsUntilDisposed()
        {
            var buffer = new LogBuffer();
            var count = 0;

            using (buffer.ObserveCleared().Subscribe(_ => count++))
            {
                buffer.Clear();
            }

            buffer.Clear();

            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void ObserveMinimumLevel_RespectsReplayCurrentAndUnsubscribes()
        {
            var filter = new LogLevelFilter(LogLevel.Warning);
            var replayed = new List<LogLevel>();
            var liveOnly = new List<LogLevel>();

            using (filter.ObserveMinimumLevel(replayCurrent: true).Subscribe(replayed.Add))
            using (filter.ObserveMinimumLevel(replayCurrent: false).Subscribe(liveOnly.Add))
            {
                filter.SetMinimumLevel(LogLevel.Error);
            }

            filter.SetMinimumLevel(LogLevel.Debug);

            Assert.That(replayed, Is.EqualTo(_expectedReplayedLevels));
            Assert.That(liveOnly, Is.EqualTo(_expectedLiveLevels));
        }

        [Test]
        public void ObserveChanged_ReceivesGlobalAndCategoryChanges()
        {
            var filter = new LogLevelFilter(LogLevel.Trace);
            var count = 0;

            using (filter.ObserveChanged().Subscribe(_ => count++))
            {
                filter.SetMinimumLevel(LogLevel.Information);
                filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
                filter.RemoveCategoryLevel("Example.Audio");
            }

            filter.SetMinimumLevel(LogLevel.Warning);

            Assert.That(count, Is.EqualTo(3));
        }

        [Test]
        public void ExtensionMethods_NullArguments_ThrowArgumentNullException()
        {
            LogBuffer? nullBuffer = null;
            LogLevelFilter? nullFilter = null;

            Assert.Throws<ArgumentNullException>(() => nullBuffer!.ObserveAdded());
            Assert.Throws<ArgumentNullException>(() => nullBuffer!.ObserveCleared());
            Assert.Throws<ArgumentNullException>(() => nullFilter!.ObserveMinimumLevel());
            Assert.Throws<ArgumentNullException>(() => nullFilter!.ObserveChanged());
        }
    }
}
