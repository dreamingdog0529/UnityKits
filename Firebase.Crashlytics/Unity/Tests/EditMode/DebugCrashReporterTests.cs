using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class DebugCrashReporterTests
    {
        [Test]
        public void Calls_OutputToUnityConsoleAndRaiseEvents()
        {
            var reporter = new DebugCrashReporter();
            var collectionEvents = new List<bool>();
            var fatalEvents = new List<bool>();
            reporter.CollectionEnabledChanged += collectionEvents.Add;
            reporter.ReportUncaughtExceptionsAsFatalChanged += fatalEvents.Add;

            LogAssert.Expect(LogType.Log, "hello");
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: boom");
            LogAssert.Expect(LogType.Log, "Crashlytics custom key: key = value");
            LogAssert.Expect(LogType.Log, "Crashlytics user id: user-1");
            LogAssert.Expect(LogType.Log, "Crashlytics user id: ");

            reporter.CollectionEnabled = false;
            reporter.CollectionEnabled = false;
            reporter.ReportUncaughtExceptionsAsFatal = true;
            reporter.ReportUncaughtExceptionsAsFatal = true;
            reporter.Log("hello");
            reporter.RecordException(new InvalidOperationException("boom"));
            reporter.SetCustomKey("key", "value");
            reporter.SetUserId("user-1");
            reporter.SetUserId(null);

            Assert.That(reporter.CollectionEnabled, Is.False);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.True);
            Assert.That(collectionEvents, Is.EqualTo(new[] { false }));
            Assert.That(fatalEvents, Is.EqualTo(new[] { true }));
        }

        [Test]
        public void NullArguments_Throw()
        {
            var reporter = new DebugCrashReporter();

            Assert.Throws<ArgumentNullException>(() => reporter.Log(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.RecordException(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey(null!, "value"));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("key", null!));
        }
    }
}
