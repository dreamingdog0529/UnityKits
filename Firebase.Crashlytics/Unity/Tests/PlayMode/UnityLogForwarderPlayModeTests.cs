using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Firebase.Crashlytics.Unity;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class UnityLogForwarderPlayModeTests
    {
        [UnityTest]
        public IEnumerator ForwardsLogMessage()
        {
            var reporter = new RecordingCrashReporter();
            using var forwarder = new UnityLogForwarder(reporter);
            var marker = "crashlytics-playmode-" + Guid.NewGuid().ToString("N");

            UnityEngine.Debug.Log(marker);

            yield return WaitUntil(() => IndexOfLog(reporter, marker) >= 0);
            Assert.That(IndexOfLog(reporter, marker), Is.GreaterThanOrEqualTo(0));
        }

        [UnityTest]
        public IEnumerator ForwardsStackTraceAfterError()
        {
            var reporter = new RecordingCrashReporter();
            using var forwarder = new UnityLogForwarder(reporter);
            var marker = "crashlytics-playmode-error-" + Guid.NewGuid().ToString("N");

            LogAssert.Expect(LogType.Error, marker);
            UnityEngine.Debug.LogError(marker);

            yield return WaitUntil(() => HasStackTraceAfter(reporter, marker));
            Assert.That(HasStackTraceAfter(reporter, marker), Is.True);
        }

        [UnityTest]
        public IEnumerator Options_SkipsInfoLogsWhenDisabled()
        {
            var reporter = new RecordingCrashReporter();
            var options = new UnityLogForwarderOptions().WithInfoLogs(false);
            using var forwarder = new UnityLogForwarder(reporter, options);
            var infoMarker = "crashlytics-info-skip-" + Guid.NewGuid().ToString("N");
            var warnMarker = "crashlytics-warn-keep-" + Guid.NewGuid().ToString("N");

            UnityEngine.Debug.Log(infoMarker);
            UnityEngine.Debug.LogWarning(warnMarker);

            yield return WaitUntil(() => IndexOfLog(reporter, warnMarker) >= 0);
            Assert.That(IndexOfLog(reporter, infoMarker), Is.EqualTo(-1));
            Assert.That(IndexOfLog(reporter, warnMarker), Is.GreaterThanOrEqualTo(0));
        }

        [UnityTest]
        public IEnumerator StopsForwardingAfterDispose()
        {
            var reporter = new RecordingCrashReporter();
            var forwarder = new UnityLogForwarder(reporter);
            forwarder.Dispose();
            var marker = "crashlytics-playmode-disposed-" + Guid.NewGuid().ToString("N");

            UnityEngine.Debug.Log(marker);

            var deadline = Time.realtimeSinceStartup + 0.5f;
            while (Time.realtimeSinceStartup < deadline)
                yield return null;

            Assert.That(IndexOfLog(reporter, marker), Is.EqualTo(-1));
        }

        private static int IndexOfLog(RecordingCrashReporter reporter, string marker)
        {
            var logs = reporter.GetLogs();
            for (var i = 0; i < logs.Count; i++)
            {
                if (logs[i] == marker)
                    return i;
            }

            return -1;
        }

        private static bool HasStackTraceAfter(RecordingCrashReporter reporter, string marker)
        {
            var index = IndexOfLog(reporter, marker);
            if (index < 0)
                return false;

            var logs = reporter.GetLogs();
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

        private sealed class RecordingCrashReporter : ICrashReporter
        {
            private readonly object _gate = new();
            private readonly List<string> _logs = new();

            public bool CollectionEnabled { get; set; } = true;

            public bool ReportUncaughtExceptionsAsFatal { get; set; }

            public event Action<bool>? CollectionEnabledChanged
            {
                add { }
                remove { }
            }

            public event Action<bool>? ReportUncaughtExceptionsAsFatalChanged
            {
                add { }
                remove { }
            }

            public IReadOnlyList<string> GetLogs()
            {
                lock (_gate)
                    return _logs.ToArray();
            }

            public ICrashReporter Log(string message)
            {
                lock (_gate)
                    _logs.Add(message);
                return this;
            }

            public ICrashReporter RecordException(Exception exception) => this;

            public ICrashReporter SetCustomKey(string key, string value) => this;

            public ICrashReporter SetUserId(string? userId) => this;
        }
    }
}
