using System;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class SwitchableCrashReporterTests
    {
        [Test]
        public void BeforeSwitch_CallsGoToNullReporter()
        {
            var reporter = new SwitchableCrashReporter();

            Assert.DoesNotThrow(() => reporter.Log("message"));
            Assert.Throws<ArgumentNullException>(() => reporter.Log(null!));
            Assert.That(reporter.CollectionEnabled, Is.True);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.False);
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
    }
}
