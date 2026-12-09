using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class BufferedCrashReporterTests
    {
        private static readonly string[] _expectedFlushOrder =
        {
            "Log:first",
            "SetUserId:user-1",
            "SetCustomKey:key=value",
            "RecordException:InvalidOperationException",
            "Log:last",
        };
        private static readonly string[] _expectedAfterRetry = { "Log:after-retry" };
        private static readonly string[] _expectedCapacityLogs = { "2", "3", "4", "5" };
        private static readonly bool[] _expectedFalse = { false };
        private static readonly bool[] _expectedTrue = { true };
        private static readonly string[] _expectedConcurrentLogs = { "old-1", "old-2", "new" };
        private static readonly string[] _expectedAfterRestore = { "ok-1", "fail-once", "ok-2" };
        private static readonly bool[] _expectedDiscardEvents = { false, true, false };
        private static readonly string[] _expectedDirectLogs = { "direct" };

        [Test]
        public void Constructor_NonPositiveCapacity_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new BufferedCrashReporter(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new BufferedCrashReporter(-1));
        }

        [Test]
        public void BeforeActivate_CallsAreBufferedAndValidated()
        {
            var reporter = new BufferedCrashReporter();

            Assert.That(reporter.IsBuffering, Is.True);
            Assert.That(reporter.IsActive, Is.False);
            Assert.That(reporter.CollectionEnabled, Is.True);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.False);

            reporter.Log("message");
            reporter.SetUserId("user-1");
            Assert.That(reporter.BufferedCount, Is.EqualTo(2));

            Assert.Throws<ArgumentNullException>(() => reporter.Log(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.RecordException(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey(null!, "value"));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("key", null!));
        }

        [Test]
        public void BufferedCalls_FlushInOrderOnActivate()
        {
            var reporter = new BufferedCrashReporter();
            reporter.Log("first");
            reporter.SetUserId("user-1");
            reporter.SetCustomKey("key", "value");
            reporter.RecordException(new InvalidOperationException("test"));
            reporter.Log("last");
            var fake = new FakeCrashReporter();

            reporter.Activate(fake);

            Assert.That(reporter.IsBuffering, Is.False);
            Assert.That(reporter.IsActive, Is.True);
            Assert.That(reporter.BufferedCount, Is.EqualTo(0));
            Assert.That(fake.CallOrder, Is.EqualTo(_expectedFlushOrder));
        }

        [Test]
        public void DiscardToNoOp_ClearsBufferAndSubsequentCallsAreNoOp()
        {
            var reporter = new BufferedCrashReporter();
            reporter.Log("before-fail");
            reporter.RecordException(new InvalidOperationException("fail"));

            reporter.DiscardToNoOp();

            Assert.That(reporter.BufferedCount, Is.EqualTo(0));
            Assert.That(reporter.IsBuffering, Is.False);
            Assert.That(reporter.IsActive, Is.True);

            reporter.Log("while-noop");
            Assert.That(reporter.BufferedCount, Is.EqualTo(0));

            var fake = new FakeCrashReporter();
            reporter.Activate(fake);
            Assert.That(fake.CallOrder, Is.Empty);

            reporter.Log("after-retry");
            Assert.That(fake.CallOrder, Is.EqualTo(_expectedAfterRetry));
        }

        [Test]
        public void DiscardToNoOp_DoesNotEmitDuplicateEventsOnRepeatedAssignments()
        {
            var reporter = new BufferedCrashReporter();
            var collectionEvents = new List<bool>();
            reporter.CollectionEnabledChanged += collectionEvents.Add;

            reporter.DiscardToNoOp();
            reporter.CollectionEnabled = true;
            reporter.CollectionEnabled = true;
            reporter.CollectionEnabled = false;
            reporter.CollectionEnabled = false;

            Assert.That(collectionEvents, Is.EqualTo(_expectedDiscardEvents));
        }

        [Test]
        public void BufferedCalls_WhenCapacityExceeded_DropOldestAndIncrementDroppedCount()
        {
            var reporter = new BufferedCrashReporter(bufferCapacity: 4);
            for (var i = 0; i < 6; i++)
                reporter.Log(i.ToString(CultureInfo.InvariantCulture));

            Assert.That(reporter.BufferedCount, Is.EqualTo(4));
            Assert.That(reporter.DroppedCount, Is.EqualTo(2));

            var fake = new FakeCrashReporter();
            reporter.Activate(fake);

            Assert.That(fake.Logs, Is.EqualTo(_expectedCapacityLogs));
        }

        [Test]
        public void Activate_NullOrSelf_Throws()
        {
            var reporter = new BufferedCrashReporter();

            Assert.Throws<ArgumentNullException>(() => reporter.Activate(null!));
            Assert.Throws<ArgumentException>(() => reporter.Activate(reporter));
        }

        [Test]
        public void SettingsAssignedBeforeActivate_AreAppliedAndRaiseEvents()
        {
            var reporter = new BufferedCrashReporter();
            var collectionEvents = new List<bool>();
            var fatalEvents = new List<bool>();
            reporter.CollectionEnabledChanged += collectionEvents.Add;
            reporter.ReportUncaughtExceptionsAsFatalChanged += fatalEvents.Add;

            reporter.CollectionEnabled = false;
            reporter.CollectionEnabled = false;
            reporter.ReportUncaughtExceptionsAsFatal = true;

            var fake = new FakeCrashReporter();
            reporter.Activate(fake);

            Assert.That(fake.CollectionEnabled, Is.False);
            Assert.That(fake.ReportUncaughtExceptionsAsFatal, Is.True);
            Assert.That(collectionEvents, Is.EqualTo(_expectedFalse));
            Assert.That(fatalEvents, Is.EqualTo(_expectedTrue));
        }

        [Test]
        public void SettingsNotAssignedBeforeActivate_PreserveTargetDefaultsAndNotifyDiff()
        {
            var reporter = new BufferedCrashReporter();
            var collectionEvents = new List<bool>();
            var fatalEvents = new List<bool>();
            reporter.CollectionEnabledChanged += collectionEvents.Add;
            reporter.ReportUncaughtExceptionsAsFatalChanged += fatalEvents.Add;

            var fake = new FakeCrashReporter { CollectionEnabled = false, ReportUncaughtExceptionsAsFatal = true };

            reporter.Activate(fake);

            Assert.That(fake.CollectionEnabled, Is.False);
            Assert.That(fake.ReportUncaughtExceptionsAsFatal, Is.True);
            Assert.That(reporter.CollectionEnabled, Is.False);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.True);
            Assert.That(collectionEvents, Is.EqualTo(_expectedFalse));
            Assert.That(fatalEvents, Is.EqualTo(_expectedTrue));
        }

        [Test]
        public void AfterActivate_DirectDelegationAndEventDeduplicationWork()
        {
            var reporter = new BufferedCrashReporter();
            var fake = new FakeCrashReporter();
            reporter.Activate(fake);

            var collectionEvents = new List<bool>();
            var fatalEvents = new List<bool>();
            reporter.CollectionEnabledChanged += collectionEvents.Add;
            reporter.ReportUncaughtExceptionsAsFatalChanged += fatalEvents.Add;

            reporter.CollectionEnabled = true;
            reporter.CollectionEnabled = false;
            reporter.CollectionEnabled = false;
            reporter.ReportUncaughtExceptionsAsFatal = false;
            reporter.ReportUncaughtExceptionsAsFatal = true;
            reporter.ReportUncaughtExceptionsAsFatal = true;

            var exception = new InvalidOperationException("active-boom");
            reporter.Log("direct");
            reporter.RecordException(exception);
            reporter.SetCustomKey("k", "v");
            reporter.SetUserId("u-2");

            Assert.That(collectionEvents, Is.EqualTo(_expectedFalse));
            Assert.That(fatalEvents, Is.EqualTo(_expectedTrue));
            Assert.That(fake.Logs, Is.EqualTo(_expectedDirectLogs));
            Assert.That(fake.Exceptions, Is.EqualTo(new[] { exception }));
            Assert.That(fake.CustomKeys["k"], Is.EqualTo("v"));
            Assert.That(fake.UserId, Is.EqualTo("u-2"));
        }

        [Test]
        public void CallsAndSettingsDuringActivate_AreDeliveredAndAppliedInOrder()
        {
            var reporter = new BufferedCrashReporter();
            reporter.Log("old-1");
            reporter.Log("old-2");
            var blocking = new BlockingFirstLogReporter();
            Exception? activateError = null;
            var thread = new Thread(() =>
            {
                try
                {
                    reporter.Activate(blocking);
                }
                catch (Exception exception)
                {
                    activateError = exception;
                }
            });

            thread.Start();
            try
            {
                Assert.That(blocking.FirstLogEntered.Wait(TimeSpan.FromSeconds(10)), Is.True);

                reporter.Log("new");
                reporter.CollectionEnabled = false;
                reporter.ReportUncaughtExceptionsAsFatal = true;
                Assert.That(blocking.Received, Does.Not.Contain("new"));
                Assert.That(reporter.CollectionEnabled, Is.False);
                Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.True);
            }
            finally
            {
                blocking.ReleaseFirstLog.Set();
                Assert.That(thread.Join(TimeSpan.FromSeconds(10)), Is.True);
            }

            Assert.That(activateError, Is.Null);
            Assert.That(blocking.Received, Is.EqualTo(_expectedConcurrentLogs));
            Assert.That(blocking.CollectionEnabled, Is.False);
            Assert.That(blocking.ReportUncaughtExceptionsAsFatal, Is.True);
        }

        [Test]
        public void Activate_WhenTargetThrowsDuringFlush_RestoresUnprocessedEntriesAndRecovers()
        {
            var reporter = new BufferedCrashReporter();
            reporter.Log("ok-1");
            reporter.Log("fail-once");
            reporter.Log("ok-2");

            var flaky = new ThrowOnMessageReporter("fail-once");
            Assert.Throws<InvalidOperationException>(() => reporter.Activate(flaky));

            Assert.That(reporter.IsActive, Is.False);
            Assert.That(reporter.IsBuffering, Is.True);
            Assert.That(reporter.BufferedCount, Is.EqualTo(2));

            var fake = new FakeCrashReporter();
            reporter.Activate(fake);

            var allDelivered = new List<string>(flaky.Received);
            allDelivered.AddRange(fake.Logs);
            Assert.That(allDelivered, Is.EqualTo(_expectedAfterRestore));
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

        private sealed class ThrowOnMessageReporter : ICrashReporter
        {
            private readonly string _failOn;

            public ThrowOnMessageReporter(string failOn)
            {
                _failOn = failOn;
            }

            public List<string> Received { get; } = new();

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

            public void Log(string message)
            {
                if (message == _failOn)
                    throw new InvalidOperationException("flush failure");

                Received.Add(message);
            }

            public void RecordException(Exception exception) { }

            public void SetCustomKey(string key, string value) { }

            public void SetUserId(string? userId) { }
        }
    }
}
