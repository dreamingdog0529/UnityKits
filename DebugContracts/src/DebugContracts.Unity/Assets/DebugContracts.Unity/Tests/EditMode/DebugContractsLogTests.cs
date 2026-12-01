using System;
using System.Collections.Generic;
using DebugContracts;
using NUnit.Framework;

namespace DebugContracts.Tests
{
    public sealed class DebugContractsLogTests
    {
        private IDebugContractsLogger _original = null!;

        [SetUp]
        public void Capture() => _original = DebugContractsLog.Current;

        [TearDown]
        public void Restore() => DebugContractsLog.Current = _original;

        [Test]
        public void Default_IsInstalledAndNotTheNullLogger()
        {
            Assert.That(DebugContractsLog.Current, Is.Not.Null);
            Assert.That(DebugContractsLog.Current, Is.Not.SameAs(NullDebugContractsLogger.Instance));
        }

        [Test]
        public void NullLogger_SwallowsEverything()
        {
            DebugContractsLog.Current = NullDebugContractsLogger.Instance;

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

            DebugContractsLog.Info("one");
            DebugContractsLog.Warning("two");
            DebugContractsLog.Error("three");
            DebugContractsLog.LogException(new InvalidOperationException("boom"));

            Assert.That(capture.Messages, Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(capture.Exceptions.Count, Is.EqualTo(1));
        }

        private sealed class CaptureLogger : IDebugContractsLogger
        {
            public readonly List<string> Messages = new List<string>();
            public readonly List<Exception> Exceptions = new List<Exception>();

            public void Info(string message) => Messages.Add(message);

            public void Warning(string message) => Messages.Add(message);

            public void Error(string message) => Messages.Add(message);

            public void LogException(Exception exception) => Exceptions.Add(exception);
        }
    }
}
