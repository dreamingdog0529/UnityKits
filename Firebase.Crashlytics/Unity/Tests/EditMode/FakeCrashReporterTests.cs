using System;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class FakeCrashReporterTests
    {
        [Test]
        public void RecordsSurfaceCalls()
        {
            var reporter = new FakeCrashReporter();
            var exception = new InvalidOperationException("test");

            reporter.Log("first");
            reporter.Log("second");
            reporter.RecordException(exception);
            reporter.SetCustomKey("stage", "title");
            reporter.SetCustomKey("stage", "gameplay");
            reporter.SetUserId("user-1");
            reporter.CollectionEnabled = false;

            Assert.That(reporter.Logs, Is.EqualTo(new[] { "first", "second" }));
            Assert.That(reporter.Exceptions, Is.EqualTo(new[] { exception }));
            Assert.That(reporter.CustomKeys["stage"], Is.EqualTo("gameplay"));
            Assert.That(reporter.UserId, Is.EqualTo("user-1"));
            Assert.That(reporter.CollectionEnabled, Is.False);
        }

        [Test]
        public void NullArguments_Throw()
        {
            var reporter = new FakeCrashReporter();

            Assert.Throws<ArgumentNullException>(() => reporter.Log(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.RecordException(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey(null!, "value"));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("key", null!));
        }
    }
}
