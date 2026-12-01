#nullable enable
using System;
using System.Collections.Generic;
using DebugContracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace DebugContracts.Tests
{
    public sealed class DebugContractsLogTests
    {
        private ILogger _original = null!;

        [SetUp]
        public void Capture() => _original = DebugContractsLog.Current;

        [TearDown]
        public void Restore() => DebugContractsLog.Current = _original;

        [Test]
        public void Default_IsTheNullLogger()
        {
            Assert.That(DebugContractsLog.Current, Is.SameAs(NullLogger.Instance));
        }

        [Test]
        public void NullLogger_SwallowsEverything()
        {
            DebugContractsLog.Current = NullLogger.Instance;

            Assert.DoesNotThrow(() =>
            {
                DebugContractsLog.Info("info");
                DebugContractsLog.Warning("warning");
                DebugContractsLog.Error("error");
                DebugContractsLog.LogException(new InvalidOperationException("boom"));
            });
        }

        [Test]
        public void InstalledLogger_ReceivesCalls()
        {
            var capture = new CaptureLogger();
            DebugContractsLog.Current = capture;
            var exception = new InvalidOperationException("boom");

            DebugContractsLog.Info("one");
            DebugContractsLog.Warning("two");
            DebugContractsLog.Error("three");
            DebugContractsLog.LogException(exception);

            Assert.That(capture.Entries.Count, Is.EqualTo(4));
            Assert.That(capture.Entries[0].Level, Is.EqualTo(LogLevel.Information));
            Assert.That(capture.Entries[0].Message, Is.EqualTo("one"));
            Assert.That(capture.Entries[1].Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(capture.Entries[2].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(capture.Entries[3].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(capture.Entries[3].Exception, Is.SameAs(exception));
        }

        private sealed class CaptureLogger : ILogger
        {
            public readonly List<(LogLevel Level, string Message, Exception? Exception)> Entries = new List<(LogLevel Level, string Message, Exception? Exception)>();

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception), exception));

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new NullScope();

                public void Dispose() { }
            }
        }
    }
}
