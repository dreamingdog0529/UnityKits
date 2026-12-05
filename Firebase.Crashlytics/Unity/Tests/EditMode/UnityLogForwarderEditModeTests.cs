using System;
using System.Threading;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class UnityLogForwarderEditModeTests
    {
        [Test]
        public void Constructor_RejectsNullReporter()
        {
            Assert.Throws<ArgumentNullException>(() => new UnityLogForwarder(null!));
        }

        [Test]
        public void ForwardsLogMessage()
        {
            var reporter = new FakeCrashReporter();
            using var forwarder = new UnityLogForwarder(reporter);
            var marker = "crashlytics-editmode-" + Guid.NewGuid().ToString("N");

            Debug.Log(marker);

            Assert.That(WaitUntil(() => ContainsLog(reporter, marker)), Is.True, "転送されたログにマーカーが含まれていない");
        }

        [Test]
        public void ReporterThatLogsWhileForwarding_IsNotForwardedAgain()
        {
            var reporter = new SelfLoggingReporter();
            using var forwarder = new UnityLogForwarder(reporter);
            var marker = "crashlytics-editmode-reentrant-" + Guid.NewGuid().ToString("N");

            Debug.Log(marker);

            Assert.That(WaitUntil(() => reporter.LogCalls >= 1), Is.True, "ログが転送されていない");
            var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(500);
            while (DateTime.UtcNow < deadline)
            {
                if (reporter.LogCalls > 1)
                    break;
                Thread.Sleep(10);
            }

            Assert.That(reporter.LogCalls, Is.EqualTo(1), "転送中のログが拾い直されている");
        }

        private sealed class SelfLoggingReporter : ICrashReporter
        {
            public int LogCalls;

            public bool CollectionEnabled { get; set; } = true;

            public bool ReportUncaughtExceptionsAsFatal { get; set; }

            public void Log(string message)
            {
                LogCalls++;
                Debug.Log("echo:" + message);
            }

            public void RecordException(Exception exception) { }

            public void SetCustomKey(string key, string value) { }

            public void SetUserId(string? userId) { }
        }

        private static bool ContainsLog(FakeCrashReporter reporter, string marker)
        {
            foreach (var log in reporter.Logs)
            {
                if (log == marker)
                    return true;
            }

            return false;
        }

        private static bool WaitUntil(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                if (condition())
                    return true;

                Thread.Sleep(10);
            }

            return condition();
        }
    }
}
