using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityKits.Graphics;

namespace UnityKits.Graphics.Tests
{
    public sealed class GraphicsLogTests
    {
        private IGraphicsLogger _original = null!;

        [SetUp]
        public void Capture() => _original = GraphicsLog.Current;

        [TearDown]
        public void Restore() => GraphicsLog.Current = _original;

        [Test]
        public void Default_IsInstalledAndNotTheNullLogger()
        {
            Assert.That(GraphicsLog.Current, Is.Not.Null);
            Assert.That(GraphicsLog.Current, Is.Not.SameAs(NullGraphicsLogger.Instance));
        }

        [Test]
        public void NullLogger_SwallowsEverything()
        {
            GraphicsLog.Current = NullGraphicsLogger.Instance;

            Assert.DoesNotThrow(() =>
            {
                GraphicsLog.Info("info");
                GraphicsLog.Warning("warning");
                GraphicsLog.Error("error");
                GraphicsLog.LogException(new InvalidOperationException("boom"));
            });
        }

        [Test]
        public void InstalledLogger_ReceivesCalls()
        {
            var capture = new CaptureLogger();
            GraphicsLog.Current = capture;

            GraphicsLog.Info("one");
            GraphicsLog.Warning("two");
            GraphicsLog.Error("three");
            GraphicsLog.LogException(new InvalidOperationException("boom"));

            Assert.That(capture.Messages, Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(capture.Exceptions.Count, Is.EqualTo(1));
        }

        private sealed class CaptureLogger : IGraphicsLogger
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
