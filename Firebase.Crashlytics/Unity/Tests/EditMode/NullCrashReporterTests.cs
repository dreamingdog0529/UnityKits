using System;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class NullCrashReporterTests
    {
        [Test]
        public void ValidCalls_DoNotThrow()
        {
            var reporter = new NullCrashReporter();

            Assert.DoesNotThrow(() => reporter.Log("message"));
            Assert.DoesNotThrow(() => reporter.RecordException(new InvalidOperationException("test")));
            Assert.DoesNotThrow(() => reporter.SetCustomKey("key", "value"));
            Assert.DoesNotThrow(() => reporter.SetUserId("user-1"));
            Assert.DoesNotThrow(() => reporter.SetUserId(null));
        }

        [Test]
        public void NullArguments_Throw()
        {
            var reporter = new NullCrashReporter();

            Assert.Throws<ArgumentNullException>(() => reporter.Log(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.RecordException(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey(null!, "value"));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("key", null!));
        }

        [Test]
        public void CollectionEnabled_DefaultsToTrue_AndRoundTrips()
        {
            var reporter = new NullCrashReporter();

            Assert.That(reporter.CollectionEnabled, Is.True);

            reporter.CollectionEnabled = false;
            Assert.That(reporter.CollectionEnabled, Is.False);
        }

        [Test]
        public void ReportUncaughtExceptionsAsFatal_RoundTrips()
        {
            var reporter = new NullCrashReporter();

            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.False);

            reporter.ReportUncaughtExceptionsAsFatal = true;
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.True);
        }

        [Test]
        public void Instance_IsShared()
        {
            Assert.That(NullCrashReporter.Instance, Is.SameAs(NullCrashReporter.Instance));
        }
    }
}
