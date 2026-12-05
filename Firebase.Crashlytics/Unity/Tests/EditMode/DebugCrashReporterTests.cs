using System;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class DebugCrashReporterTests
    {
        [SetUp]
        public void SetUp()
        {
            LogAssert.ignoreFailingMessages = true;
        }

        [TearDown]
        public void TearDown()
        {
            LogAssert.ignoreFailingMessages = false;
        }

        [Test]
        public void Calls_DoNotThrow()
        {
            var reporter = new DebugCrashReporter();

            Assert.DoesNotThrow(() => reporter.Log("message"));
            Assert.DoesNotThrow(() => reporter.RecordException(new InvalidOperationException("test")));
            Assert.DoesNotThrow(() => reporter.SetCustomKey("key", "value"));
            Assert.DoesNotThrow(() => reporter.SetUserId("user-1"));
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
