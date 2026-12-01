using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityKits.Time;

namespace UnityKits.Time.Tests
{
    public sealed class TimeLogTests
    {
        private ITimeLogger _original = null!;

        [SetUp]
        public void Capture() => _original = TimeLog.Current;

        [TearDown]
        public void Restore() => TimeLog.Current = _original;

        [Test]
        public void Default_IsInstalledAndNotTheNullLogger()
        {
            Assert.That(TimeLog.Current, Is.Not.Null);
            Assert.That(TimeLog.Current, Is.Not.SameAs(NullTimeLogger.Instance));
        }

        [Test]
        public void NullLogger_SwallowsEverything()
        {
            TimeLog.Current = NullTimeLogger.Instance;

            Assert.DoesNotThrow(() =>
            {
                TimeLog.Info("info");
                TimeLog.Warning("warning");
                TimeLog.Error("error");
                TimeLog.LogException(new InvalidOperationException("boom"));
            });
        }

        [Test]
        public void InstalledLogger_ReceivesCalls()
        {
            var capture = new CaptureLogger();
            TimeLog.Current = capture;

            TimeLog.Info("one");
            TimeLog.Warning("two");
            TimeLog.Error("three");
            TimeLog.LogException(new InvalidOperationException("boom"));

            Assert.That(capture.Messages, Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(capture.Exceptions.Count, Is.EqualTo(1));
        }

        private sealed class CaptureLogger : ITimeLogger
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
