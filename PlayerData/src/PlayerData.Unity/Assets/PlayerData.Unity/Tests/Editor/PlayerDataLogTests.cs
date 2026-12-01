using System;
using System.Collections.Generic;
using NUnit.Framework;
using PlayerData.Unity;

namespace PlayerData.Unity.Editor.Tests
{
    public sealed class PlayerDataLogTests
    {
        private IPlayerDataLogger _original = null!;

        [SetUp]
        public void Capture() => _original = PlayerDataLog.Current;

        [TearDown]
        public void Restore() => PlayerDataLog.Current = _original;

        [Test]
        public void Default_IsInstalledAndNotTheNullLogger()
        {
            Assert.That(PlayerDataLog.Current, Is.Not.Null);
            Assert.That(PlayerDataLog.Current, Is.Not.SameAs(NullPlayerDataLogger.Instance));
        }

        [Test]
        public void NullLogger_SwallowsEverything()
        {
            PlayerDataLog.Current = NullPlayerDataLogger.Instance;

            Assert.DoesNotThrow(() =>
            {
                PlayerDataLog.Info("info");
                PlayerDataLog.Warning("warning");
                PlayerDataLog.Error("error");
                PlayerDataLog.LogException(new InvalidOperationException("boom"));
            });
        }

        [Test]
        public void InstalledLogger_ReceivesCalls()
        {
            var capture = new CaptureLogger();
            PlayerDataLog.Current = capture;

            PlayerDataLog.Info("one");
            PlayerDataLog.Warning("two");
            PlayerDataLog.Error("three");
            PlayerDataLog.LogException(new InvalidOperationException("boom"));

            Assert.That(capture.Messages, Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(capture.Exceptions.Count, Is.EqualTo(1));
        }

        private sealed class CaptureLogger : IPlayerDataLogger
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
