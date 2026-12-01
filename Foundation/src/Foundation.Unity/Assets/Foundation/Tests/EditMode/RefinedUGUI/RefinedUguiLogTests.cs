using System;
using System.Collections.Generic;
using NUnit.Framework;
using RefinedUGUI;

namespace RefinedUGUI.Tests
{
    public sealed class RefinedUguiLogTests
    {
        private IRefinedUguiLogger _original = null!;

        [SetUp]
        public void Capture() => _original = RefinedUguiLog.Current;

        [TearDown]
        public void Restore() => RefinedUguiLog.Current = _original;

        [Test]
        public void Default_IsInstalledAndNotTheNullLogger()
        {
            Assert.That(RefinedUguiLog.Current, Is.Not.Null);
            Assert.That(RefinedUguiLog.Current, Is.Not.SameAs(NullRefinedUguiLogger.Instance));
        }

        [Test]
        public void NullLogger_SwallowsEverything()
        {
            RefinedUguiLog.Current = NullRefinedUguiLogger.Instance;

            Assert.DoesNotThrow(() =>
            {
                RefinedUguiLog.Info("info");
                RefinedUguiLog.Warning("warning");
                RefinedUguiLog.Error("error");
                RefinedUguiLog.LogException(new InvalidOperationException("boom"));
            });
        }

        [Test]
        public void InstalledLogger_ReceivesCalls()
        {
            var capture = new CaptureLogger();
            RefinedUguiLog.Current = capture;

            RefinedUguiLog.Info("one");
            RefinedUguiLog.Warning("two");
            RefinedUguiLog.Error("three");
            RefinedUguiLog.LogException(new InvalidOperationException("boom"));

            Assert.That(capture.Messages, Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(capture.Exceptions.Count, Is.EqualTo(1));
        }

        private sealed class CaptureLogger : IRefinedUguiLogger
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
