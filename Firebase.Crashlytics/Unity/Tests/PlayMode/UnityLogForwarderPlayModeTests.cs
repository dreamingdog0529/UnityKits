using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class UnityLogForwarderPlayModeTests
    {
        [UnityTest]
        public IEnumerator ForwardsLogMessage()
        {
            var reporter = new FakeCrashReporter();
            using var forwarder = new UnityLogForwarder(reporter);
            var marker = "crashlytics-playmode-" + Guid.NewGuid().ToString("N");

            Debug.Log(marker);

            yield return WaitUntil(() => IndexOfLog(reporter, marker) >= 0);
            Assert.That(IndexOfLog(reporter, marker), Is.GreaterThanOrEqualTo(0), "転送されたログにマーカーが含まれていない");
        }

        [UnityTest]
        public IEnumerator ForwardsStackTraceAfterError()
        {
            var reporter = new FakeCrashReporter();
            using var forwarder = new UnityLogForwarder(reporter);
            var marker = "crashlytics-playmode-error-" + Guid.NewGuid().ToString("N");

            LogAssert.Expect(LogType.Error, marker);
            Debug.LogError(marker);

            yield return WaitUntil(() => HasStackTraceAfter(reporter, marker));
            Assert.That(HasStackTraceAfter(reporter, marker), Is.True, "エラーの後にスタックトレースが転送されていない");
        }

        [UnityTest]
        public IEnumerator StopsForwardingAfterDispose()
        {
            var reporter = new FakeCrashReporter();
            var forwarder = new UnityLogForwarder(reporter);
            forwarder.Dispose();
            var marker = "crashlytics-playmode-disposed-" + Guid.NewGuid().ToString("N");

            Debug.Log(marker);

            var deadline = Time.realtimeSinceStartup + 1f;
            while (Time.realtimeSinceStartup < deadline)
                yield return null;

            Assert.That(IndexOfLog(reporter, marker), Is.EqualTo(-1), "Dispose 後もログが転送されている");
        }

        private static int IndexOfLog(FakeCrashReporter reporter, string marker)
        {
            var logs = reporter.Logs;
            for (var i = 0; i < logs.Count; i++)
            {
                if (logs[i] == marker)
                    return i;
            }

            return -1;
        }

        private static bool HasStackTraceAfter(FakeCrashReporter reporter, string marker)
        {
            var index = IndexOfLog(reporter, marker);
            if (index < 0)
                return false;

            var logs = reporter.Logs;
            for (var i = index + 1; i < logs.Count; i++)
            {
                if (logs[i].Contains("UnityLogForwarderPlayModeTests"))
                    return true;
            }

            return false;
        }

        private static IEnumerator WaitUntil(Func<bool> condition)
        {
            var deadline = Time.realtimeSinceStartup + 10f;
            while (!condition() && Time.realtimeSinceStartup < deadline)
                yield return null;
        }
    }
}
