using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace EaseChain.Logging.Tests
{
    public sealed class MelEaseChainLoggerTests
    {
        [TearDown]
        public void ResetLogger() => EaseChainLog.Current = NullEaseChainLogger.Instance;

        [Test]
        public void DefaultLogger_IsTheNullLogger()
        {
            Assert.That(EaseChainLog.Current, Is.SameAs(NullEaseChainLogger.Instance));
        }

        [Test]
        public void InfoWarningError_MapToMelLevels()
        {
            var capture = new CaptureLogger();
            var logger = new MelEaseChainLogger(capture);

            logger.Info("one");
            logger.Warning("two");
            logger.Error("three");

            Assert.That(capture.Entries.Count, Is.EqualTo(3));
            Assert.That(capture.Entries[0].Level, Is.EqualTo(LogLevel.Information));
            Assert.That(capture.Entries[0].Message, Is.EqualTo("one"));
            Assert.That(capture.Entries[1].Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(capture.Entries[2].Level, Is.EqualTo(LogLevel.Error));
        }

        [Test]
        public void LogException_ForwardsTheExceptionAsError()
        {
            var capture = new CaptureLogger();
            var logger = new MelEaseChainLogger(capture);
            var exception = new InvalidOperationException("boom");

            logger.LogException(exception);

            Assert.That(capture.Entries.Count, Is.EqualTo(1));
            Assert.That(capture.Entries[0].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(capture.Entries[0].Exception, Is.SameAs(exception));
        }

        [Test]
        public void Holder_ForwardsToTheInstalledLogger()
        {
            var capture = new CaptureLogger();
            EaseChainLog.Current = new MelEaseChainLogger(capture);

            EaseChainLog.Warning("via holder");

            Assert.That(capture.Entries.Count, Is.EqualTo(1));
            Assert.That(capture.Entries[0].Message, Is.EqualTo("via holder"));
        }

        private sealed class CaptureLogger : ILogger
        {
            public readonly List<(LogLevel Level, string Message, Exception? Exception)> Entries = new();

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception), exception));

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new();

                public void Dispose() { }
            }
        }
    }
}
