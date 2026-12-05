using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class SwitchableCrashReporterTests
    {
        [Test]
        public void BeforeSwitch_CallsAreBufferedAndValidated()
        {
            var reporter = new SwitchableCrashReporter();

            Assert.DoesNotThrow(() => reporter.Log("message"));
            Assert.Throws<ArgumentNullException>(() => reporter.Log(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.RecordException(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey(null!, "value"));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("key", null!));
            Assert.That(reporter.CollectionEnabled, Is.True);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.False);
        }

        [Test]
        public void BufferedCalls_FlushInOrderOnSwitch()
        {
            var reporter = new SwitchableCrashReporter();
            reporter.Log("first");
            reporter.SetUserId("user-1");
            reporter.SetCustomKey("key", "value");
            reporter.RecordException(new InvalidOperationException("test"));
            reporter.Log("last");
            var fake = new FakeCrashReporter();

            reporter.SwitchTo(fake);

            Assert.That(fake.CallOrder, Is.EqualTo(new[] { "Log:first", "SetUserId:user-1", "SetCustomKey:key=value", "RecordException:InvalidOperationException", "Log:last" }));
        }

        [Test]
        public void BufferedCalls_AreDiscardedWhenSwitchedToNull()
        {
            var reporter = new SwitchableCrashReporter();
            reporter.Log("message");
            reporter.RecordException(new InvalidOperationException("test"));

            reporter.SwitchTo(NullCrashReporter.Instance);

            var fake = new FakeCrashReporter();
            reporter.SwitchTo(fake);
            Assert.That(fake.CallOrder, Is.Empty);
        }

        [Test]
        public void BufferedCalls_WhenCapacityIsExceeded_DropOldest()
        {
            var reporter = new SwitchableCrashReporter();
            for (var i = 0; i <= 1024; i++)
                reporter.Log(i.ToString());
            var fake = new FakeCrashReporter();

            reporter.SwitchTo(fake);

            Assert.That(fake.Logs.Count, Is.EqualTo(1024));
            Assert.That(fake.Logs[0], Is.EqualTo("1"));
            Assert.That(fake.Logs[1023], Is.EqualTo("1024"));
        }

        [Test]
        public void AfterSwitch_CallsGoToSwitchedReporter()
        {
            var reporter = new SwitchableCrashReporter();
            var fake = new FakeCrashReporter();

            reporter.SwitchTo(fake);
            reporter.Log("message");
            reporter.RecordException(new InvalidOperationException("test"));
            reporter.SetCustomKey("key", "value");
            reporter.SetUserId("user-1");

            Assert.That(fake.Logs, Is.EqualTo(new[] { "message" }));
            Assert.That(fake.Exceptions.Count, Is.EqualTo(1));
            Assert.That(fake.CustomKeys["key"], Is.EqualTo("value"));
            Assert.That(fake.UserId, Is.EqualTo("user-1"));
        }

        [Test]
        public void SwitchTo_Null_Throws()
        {
            var reporter = new SwitchableCrashReporter();

            Assert.Throws<ArgumentNullException>(() => reporter.SwitchTo(null!));
        }

        [Test]
        public void SettingsAssignedBeforeSwitch_AreAppliedToSwitchedReporter()
        {
            var reporter = new SwitchableCrashReporter();
            reporter.CollectionEnabled = false;
            reporter.ReportUncaughtExceptionsAsFatal = true;
            var fake = new FakeCrashReporter();

            reporter.SwitchTo(fake);

            Assert.That(fake.CollectionEnabled, Is.False);
            Assert.That(fake.ReportUncaughtExceptionsAsFatal, Is.True);
        }

        [Test]
        public void SettingsNotAssignedBeforeSwitch_LeaveSwitchedReporterSettingsUntouched()
        {
            var reporter = new SwitchableCrashReporter();
            var fake = new FakeCrashReporter();
            fake.CollectionEnabled = false;
            fake.ReportUncaughtExceptionsAsFatal = true;

            reporter.SwitchTo(fake);

            Assert.That(fake.CollectionEnabled, Is.False);
            Assert.That(fake.ReportUncaughtExceptionsAsFatal, Is.True);
        }

        [Test]
        public void SettingsAssignedAfterSwitch_ForwardToSwitchedReporter()
        {
            var reporter = new SwitchableCrashReporter();
            var fake = new FakeCrashReporter();
            reporter.SwitchTo(fake);

            reporter.CollectionEnabled = false;
            reporter.ReportUncaughtExceptionsAsFatal = true;

            Assert.That(fake.CollectionEnabled, Is.False);
            Assert.That(fake.ReportUncaughtExceptionsAsFatal, Is.True);
            Assert.That(reporter.CollectionEnabled, Is.False);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.True);
        }

        [Test]
        public void CallsDuringSwitch_AreDeliveredAfterBufferedCallsInOrder()
        {
            var reporter = new SwitchableCrashReporter();
            reporter.Log("old-1");
            reporter.Log("old-2");
            var blocking = new BlockingFirstLogReporter();
            Exception? switchError = null;
            var thread = new Thread(() =>
            {
                try
                {
                    reporter.SwitchTo(blocking);
                }
                catch (Exception exception)
                {
                    switchError = exception;
                }
            });

            thread.Start();
            Assert.That(blocking.FirstLogEntered.Wait(TimeSpan.FromSeconds(10)), Is.True, "切り替え時のフラッシュが始まっていない");

            reporter.Log("new");
            Assert.That(blocking.Received, Does.Not.Contain("new"), "切り替え中の呼び出しがバッファ済みの呼び出しより先に届いている");

            blocking.ReleaseFirstLog.Set();
            Assert.That(thread.Join(TimeSpan.FromSeconds(10)), Is.True, "切り替えが終わっていない");
            Assert.That(switchError, Is.Null);
            Assert.That(blocking.Received, Is.EqualTo(new[] { "old-1", "old-2", "new" }));
        }

        [Test]
        public void SettingsAssignedDuringSwitch_AreAppliedToSwitchedReporter()
        {
            var reporter = new SwitchableCrashReporter();
            reporter.Log("old");
            var blocking = new BlockingFirstLogReporter();
            Exception? switchError = null;
            var thread = new Thread(() =>
            {
                try
                {
                    reporter.SwitchTo(blocking);
                }
                catch (Exception exception)
                {
                    switchError = exception;
                }
            });

            thread.Start();
            Assert.That(blocking.FirstLogEntered.Wait(TimeSpan.FromSeconds(10)), Is.True, "切り替え時のフラッシュが始まっていない");

            reporter.CollectionEnabled = false;
            reporter.ReportUncaughtExceptionsAsFatal = true;

            blocking.ReleaseFirstLog.Set();
            Assert.That(thread.Join(TimeSpan.FromSeconds(10)), Is.True, "切り替えが終わっていない");
            Assert.That(switchError, Is.Null);
            Assert.That(blocking.CollectionEnabled, Is.False);
            Assert.That(blocking.ReportUncaughtExceptionsAsFatal, Is.True);
        }

        private sealed class BlockingFirstLogReporter : ICrashReporter
        {
            private readonly List<string> _received = new();
            private int _logCount;

            public ManualResetEventSlim FirstLogEntered { get; } = new();

            public ManualResetEventSlim ReleaseFirstLog { get; } = new();

            public IReadOnlyList<string> Received
            {
                get
                {
                    lock (_received)
                        return _received.ToArray();
                }
            }

            public bool CollectionEnabled { get; set; } = true;

            public bool ReportUncaughtExceptionsAsFatal { get; set; }

            public void Log(string message)
            {
                if (Interlocked.Increment(ref _logCount) == 1)
                {
                    FirstLogEntered.Set();
                    ReleaseFirstLog.Wait(TimeSpan.FromSeconds(30));
                }

                lock (_received)
                    _received.Add(message);
            }

            public void RecordException(Exception exception) { }

            public void SetCustomKey(string key, string value) { }

            public void SetUserId(string? userId) { }
        }
    }
}
