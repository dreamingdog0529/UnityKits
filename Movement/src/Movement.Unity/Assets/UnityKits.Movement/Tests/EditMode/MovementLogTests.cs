using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityKits.Movement;

namespace UnityKits.Movement.Tests
{
    public sealed class MovementLogTests
    {
        private IMovementLogger _original = null!;

        [SetUp]
        public void Capture() => _original = MovementLog.Current;

        [TearDown]
        public void Restore() => MovementLog.Current = _original;

        [Test]
        public void Default_IsInstalledAndNotTheNullLogger()
        {
            Assert.That(MovementLog.Current, Is.Not.Null);
            Assert.That(MovementLog.Current, Is.Not.SameAs(NullMovementLogger.Instance));
        }

        [Test]
        public void NullLogger_SwallowsEverything()
        {
            MovementLog.Current = NullMovementLogger.Instance;

            Assert.DoesNotThrow(() =>
            {
                MovementLog.Info("info");
                MovementLog.Warning("warning");
                MovementLog.Error("error");
                MovementLog.LogException(new InvalidOperationException("boom"));
            });
        }

        [Test]
        public void InstalledLogger_ReceivesCalls()
        {
            var capture = new CaptureLogger();
            MovementLog.Current = capture;

            MovementLog.Info("one");
            MovementLog.Warning("two");
            MovementLog.Error("three");
            MovementLog.LogException(new InvalidOperationException("boom"));

            Assert.That(capture.Messages, Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(capture.Exceptions.Count, Is.EqualTo(1));
        }

        private sealed class CaptureLogger : IMovementLogger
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
