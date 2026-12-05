using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class DebugCrashReporterTests
    {
        [Test]
        public void Calls_DoNotThrow()
        {
            var reporter = new DebugCrashReporter();

            LogAssert.Expect(LogType.Log, "message");
            Assert.DoesNotThrow(() => reporter.Log("message"));
            LogAssert.Expect(LogType.Exception, new Regex("InvalidOperationException"));
            Assert.DoesNotThrow(() => reporter.RecordException(new InvalidOperationException("test")));
            LogAssert.Expect(LogType.Log, "Crashlytics custom key: key = value");
            Assert.DoesNotThrow(() => reporter.SetCustomKey("key", "value"));
            LogAssert.Expect(LogType.Log, "Crashlytics user id: user-1");
            Assert.DoesNotThrow(() => reporter.SetUserId("user-1"));
            LogAssert.Expect(LogType.Log, "Crashlytics user id: ");
            Assert.DoesNotThrow(() => reporter.SetUserId(null));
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

        [Test]
        public void Settings_RoundTrip()
        {
            var reporter = new DebugCrashReporter();

            Assert.That(reporter.CollectionEnabled, Is.True);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.False);

            reporter.CollectionEnabled = false;
            reporter.ReportUncaughtExceptionsAsFatal = true;

            Assert.That(reporter.CollectionEnabled, Is.False);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.True);
        }
    }
}
