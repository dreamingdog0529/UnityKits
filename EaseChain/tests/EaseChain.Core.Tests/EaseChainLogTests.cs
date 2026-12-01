using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace EaseChain.Core.Tests
{
    public sealed class EaseChainLogTests
    {
        [TearDown]
        public void ResetLogger() => EaseChainLog.Current = NullLogger.Instance;

        [Test]
        public void DefaultLogger_IsTheNullLogger()
        {
            Assert.That(EaseChainLog.Current, Is.SameAs(NullLogger.Instance));
        }

        [Test]
        public void InfoWarningError_MapToMelLevels()
        {
            var capture = new CaptureLogger();
            EaseChainLog.Current = capture;

            EaseChainLog.Info("one");
            EaseChainLog.Warning("two");
            EaseChainLog.Error("three");

            Assert.That(capture.Entries.Count, Is.EqualTo(3));
            Assert.That(capture.Entries[0].Level, Is.EqualTo(LogLevel.Information));
            Assert.That(capture.Entries[0].Message, Is.EqualTo("one"));
            Assert.That(capture.Entries[1].Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(capture.Entries[1].Message, Is.EqualTo("two"));
            Assert.That(capture.Entries[2].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(capture.Entries[2].Message, Is.EqualTo("three"));
        }

        [Test]
        public void LogException_ForwardsTheExceptionAsError()
        {
            var capture = new CaptureLogger();
            EaseChainLog.Current = capture;
            var exception = new InvalidOperationException("boom");

            EaseChainLog.LogException(exception);

            Assert.That(capture.Entries.Count, Is.EqualTo(1));
            Assert.That(capture.Entries[0].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(capture.Entries[0].Exception, Is.SameAs(exception));
        }

        [Test]
        public void Configure_InstallsACategoryLoggerAndNullRestoresTheNullLogger()
        {
            var capture = new CaptureLogger();
            var factory = new CaptureLoggerFactory(capture);

            EaseChainLog.Configure(factory);
            EaseChainLog.Warning("via factory");

            Assert.That(factory.Categories, Has.Count.EqualTo(1));
            Assert.That(factory.Categories[0], Is.EqualTo("EaseChain"));
            Assert.That(capture.Entries.Count, Is.EqualTo(1));
            Assert.That(capture.Entries[0].Message, Is.EqualTo("via factory"));

            EaseChainLog.Configure(null);
            Assert.That(EaseChainLog.Current, Is.SameAs(NullLogger.Instance));
        }

        private sealed class CaptureLoggerFactory : ILoggerFactory
        {
            private readonly ILogger _logger;

            public CaptureLoggerFactory(ILogger logger) => _logger = logger;

            public readonly List<string> Categories = new List<string>();

            public ILogger CreateLogger(string categoryName)
            {
                Categories.Add(categoryName);
                return _logger;
            }

            public void AddProvider(ILoggerProvider provider) { }

            public void Dispose() { }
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
