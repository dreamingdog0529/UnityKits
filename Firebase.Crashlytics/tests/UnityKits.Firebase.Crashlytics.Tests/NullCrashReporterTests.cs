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
        public void FluentCalls_ReturnSameInstanceAndValidateArguments()
        {
            var reporter = NullCrashReporter.Instance;

            var chained = reporter
                .SetUserId("user-1")
                .SetCustomKey("env", "test")
                .Log("hello")
                .RecordException(new InvalidOperationException("boom"));

            Assert.That(chained, Is.SameAs(reporter));
            Assert.Throws<ArgumentNullException>(() => reporter.Log(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.RecordException(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey(null!, "v"));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", null!));
        }
    }
}
