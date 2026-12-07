using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Firebase.Crashlytics.Unity;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class DebugCrashReporterTests
    {
        [Test]
        public void Calls_OutputToUnityConsoleAndReturnSelf()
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

            var chained = reporter
                .SetCollectionEnabled(false)
                .SetReportUncaughtExceptionsAsFatal(true)
                .Log("hello")
                .RecordException(new InvalidOperationException("boom"))
                .SetCustomKey("key", "value")
                .SetUserId("user-1")
                .SetUserId(null);

            Assert.That(chained, Is.SameAs(reporter));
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
