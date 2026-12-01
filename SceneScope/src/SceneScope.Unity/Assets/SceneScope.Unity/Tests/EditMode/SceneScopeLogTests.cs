using System;
using System.Collections.Generic;
using NUnit.Framework;
using SceneScope;

namespace SceneScope.Tests.EditMode
{
    public sealed class SceneScopeLogTests
    {
        private ISceneScopeLogger _original = null!;

        [SetUp]
        public void Capture() => _original = SceneScopeLog.Current;

        [TearDown]
        public void Restore() => SceneScopeLog.Current = _original;

        [Test]
        public void Default_IsInstalledAndNotTheNullLogger()
        {
            Assert.That(SceneScopeLog.Current, Is.Not.Null);
            Assert.That(SceneScopeLog.Current, Is.Not.SameAs(NullSceneScopeLogger.Instance));
        }

        [Test]
        public void NullLogger_SwallowsEverything()
        {
            SceneScopeLog.Current = NullSceneScopeLogger.Instance;

            Assert.DoesNotThrow(() =>
            {
                SceneScopeLog.Info("info");
                SceneScopeLog.Warning("warning");
                SceneScopeLog.Error("error");
                SceneScopeLog.LogException(new InvalidOperationException("boom"));
            });
        }

        [Test]
        public void InstalledLogger_ReceivesCalls()
        {
            var capture = new CaptureLogger();
            SceneScopeLog.Current = capture;

            SceneScopeLog.Info("one");
            SceneScopeLog.Warning("two");
            SceneScopeLog.Error("three");
            SceneScopeLog.LogException(new InvalidOperationException("boom"));

            Assert.That(capture.Messages, Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(capture.Exceptions.Count, Is.EqualTo(1));
        }

        private sealed class CaptureLogger : ISceneScopeLogger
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
