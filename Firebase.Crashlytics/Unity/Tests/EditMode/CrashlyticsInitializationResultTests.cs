using System;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class CrashlyticsInitializationResultTests
    {
        [Test]
        public void StoresGivenValues()
        {
            var reporter = new FakeCrashReporter();

            var result = new CrashlyticsInitializationResult(true, reporter);

            Assert.That(result.IsInitialized, Is.True);
            Assert.That(result.Reporter, Is.SameAs(reporter));
        }

        [Test]
        public void NullReporter_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new CrashlyticsInitializationResult(false, null!));
        }
    }
}
