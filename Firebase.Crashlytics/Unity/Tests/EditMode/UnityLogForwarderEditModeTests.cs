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
