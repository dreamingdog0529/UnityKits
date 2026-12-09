using System;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class NullCrashReporterTests
    {
        [Test]
        public void DefaultsAndSetters_RemainFalseAndNoOp()
        {
            var reporter = NullCrashReporter.Instance;
            var eventRaised = false;
            reporter.CollectionEnabledChanged += _ => eventRaised = true;
            reporter.ReportUncaughtExceptionsAsFatalChanged += _ => eventRaised = true;

            reporter.CollectionEnabled = true;
            reporter.ReportUncaughtExceptionsAsFatal = true;

            Assert.That(reporter.CollectionEnabled, Is.False);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.False);
            Assert.That(eventRaised, Is.False);
        }

        [Test]
        public void Calls_ValidateArgumentsAndAreNoOp()
        {
            var reporter = NullCrashReporter.Instance;

            Assert.DoesNotThrow(() =>
            {
                reporter.SetUserId("user-1");
                reporter.SetCustomKey("env", "test");
                reporter.Log("hello");
                reporter.RecordException(new InvalidOperationException("boom"));
            });

            Assert.Throws<ArgumentNullException>(() => reporter.Log(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.RecordException(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey(null!, "v"));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", null!));
        }
    }
}
