using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class UnityLogForwarderEditModeTests
    {
        [Test]
        public void Constructor_NullReporter_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new UnityLogForwarder(null!));
        }

        [Test]
        public void Dispose_IsIdempotent()
        {
            var forwarder = new UnityLogForwarder(NullCrashReporter.Instance);

            Assert.DoesNotThrow(() =>
            {
                forwarder.Dispose();
                forwarder.Dispose();
            });
        }

        [Test]
        public void Options_Properties_SetFlags()
        {
            var options = new UnityLogForwarderOptions
            {
                IncludeInfoLogs = false,
                IncludeWarnings = false,
                IncludeStackTraceOnErrors = false,
            };

            Assert.That(options.IncludeInfoLogs, Is.False);
            Assert.That(options.IncludeWarnings, Is.False);
            Assert.That(options.IncludeStackTraceOnErrors, Is.False);
            Assert.That(options.ShouldForward(LogType.Log), Is.False);
            Assert.That(options.ShouldForward(LogType.Warning), Is.False);
            Assert.That(options.ShouldForward(LogType.Error), Is.True);
        }

        [Test]
        public void RecursiveLogInsideReporter_IsSuppressedByGuard()
        {
            var marker = "crashlytics-recursive-" + Guid.NewGuid().ToString("N");
            var reporter = new RecursiveLoggingReporter();
            using var forwarder = new UnityLogForwarder(reporter);

            UnityEngine.Debug.Log(marker);

            var count = 0;
            foreach (var log in reporter.GetLogs())
            {
                if (log == marker)
                    count++;
            }

            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void ReporterThrows_SwallowsExceptionAndForwardsSubsequentLogs()
        {
            var firstMarker = "crashlytics-throw-first-" + Guid.NewGuid().ToString("N");
            var secondMarker = "crashlytics-throw-second-" + Guid.NewGuid().ToString("N");
            var reporter = new ThrowOnFirstLogReporter(firstMarker);
            using var forwarder = new UnityLogForwarder(reporter);

            Assert.DoesNotThrow(() => UnityEngine.Debug.Log(firstMarker));
            UnityEngine.Debug.Log(secondMarker);

            Assert.That(reporter.GetLogs(), Does.Contain(secondMarker));
        }

        [Test]
        public void Options_AreSnapshottedAndFilterWarningsAndStackTraces()
        {
            var warnMarker = "crashlytics-warn-skip-" + Guid.NewGuid().ToString("N");
            var errorMarker = "crashlytics-error-nostack-" + Guid.NewGuid().ToString("N");
            var options = new UnityLogForwarderOptions
            {
                IncludeInfoLogs = false,
                IncludeWarnings = false,
                IncludeStackTraceOnErrors = false,
            };
            var reporter = new RecordingReporter();
            using var forwarder = new UnityLogForwarder(reporter, options);

            options.IncludeWarnings = true;
            options.IncludeStackTraceOnErrors = true;

            LogAssert.Expect(LogType.Error, errorMarker);
            UnityEngine.Debug.LogWarning(warnMarker);
            UnityEngine.Debug.LogError(errorMarker);

            var logs = reporter.GetLogs();
            Assert.That(logs, Does.Not.Contain(warnMarker));
            var errorIndex = IndexOf(logs, errorMarker);
            Assert.That(errorIndex, Is.GreaterThanOrEqualTo(0));
            if (errorIndex + 1 < logs.Count)
                Assert.That(logs[errorIndex + 1], Does.Not.Contain(nameof(UnityLogForwarderEditModeTests)));
        }

        private static int IndexOf(IReadOnlyList<string> logs, string target)
        {
            for (var i = 0; i < logs.Count; i++)
            {
                if (logs[i] == target)
                    return i;
            }

            return -1;
        }

        private sealed class RecordingReporter : ICrashReporter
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

            public void Log(string message)
            {
                lock (_gate)
                    _logs.Add(message);
            }

            public void RecordException(Exception exception) { }

            public void SetCustomKey(string key, string value) { }

            public void SetUserId(string? userId) { }
        }

        private sealed class RecursiveLoggingReporter : ICrashReporter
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

            public void Log(string message)
            {
                lock (_gate)
                    _logs.Add(message);

                UnityEngine.Debug.Log(message);
            }

            public void RecordException(Exception exception) { }

            public void SetCustomKey(string key, string value) { }

            public void SetUserId(string? userId) { }
        }

        private sealed class ThrowOnFirstLogReporter : ICrashReporter
        {
            private readonly object _gate = new();
            private readonly List<string> _logs = new();
            private readonly string _throwOn;

            public ThrowOnFirstLogReporter(string throwOn)
            {
                _throwOn = throwOn;
            }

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

            public void Log(string message)
            {
                if (message == _throwOn)
                    throw new InvalidOperationException("forward boom");

                lock (_gate)
                    _logs.Add(message);
            }

            public void RecordException(Exception exception) { }

            public void SetCustomKey(string key, string value) { }

            public void SetUserId(string? userId) { }
        }
    }
}
