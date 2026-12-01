using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;
using SignalRouter.Kernel;

namespace SignalRouter.LoggingBridge.Tests
{
    public sealed class MelKernelLoggerTests
    {
        [Test]
        public void InfoWarningError_MapToMelLevels()
        {
            var capture = new CaptureLogger();
            var logger = new MelKernelLogger(capture);

            logger.Info("one");
            logger.Warning("two");
            logger.Error("three");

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
            var logger = new MelKernelLogger(capture);
            var exception = new InvalidOperationException("boom");

            logger.LogException(exception);

            Assert.That(capture.Entries.Count, Is.EqualTo(1));
            Assert.That(capture.Entries[0].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(capture.Entries[0].Exception, Is.SameAs(exception));
        }

        [Test]
        public void KernelOptions_DefaultLoggerIsTheNullLogger()
        {
            var options = CreateOptions();

            Assert.That(options.Logger, Is.SameAs(NullKernelLogger.Instance));
        }

        [Test]
        public void KernelOptions_KeepsTheSuppliedLogger()
        {
            var logger = new MelKernelLogger(new CaptureLogger());
            var options = CreateOptions(logger);

            Assert.That(options.Logger, Is.SameAs(logger));
        }

        private static KernelOptions CreateOptions(IKernelLogger? logger = null)
        {
            var domain = new SecurityDomainId("record-domain");
            var bindings = ValueArray<PrincipalDomainBinding>.From(new[] { new PrincipalDomainBinding(Principal.WellKnownKinds.TestHarness, domain) });
            return new KernelOptions(new SystemClock(), new byte[] { 1 }, bindings, domain, logger: logger);
        }

        private sealed class SystemClock : IMonotonicClock
        {
            public long Now => 0;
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
