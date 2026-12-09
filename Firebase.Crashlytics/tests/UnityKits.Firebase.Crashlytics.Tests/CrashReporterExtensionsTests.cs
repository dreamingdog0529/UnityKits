using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class CrashReporterExtensionsTests
    {
        [Test]
        public void Extensions_FormatTypedKeysAndClearUserId()
        {
            var fake = new FakeCrashReporter();

            fake.SetCustomKey("flagTrue", true);
            fake.SetCustomKey("flagFalse", false);
            fake.SetCustomKey("count", 42);
            fake.SetCustomKey("ticks", 1234567890123L);
            fake.SetCustomKey("ratio", 1.5f);
            fake.SetCustomKey("precision", 3.25d);
            fake.SetCustomKeys(
                new[]
                {
                    new KeyValuePair<string, string>("stage", "boss"),
                    new KeyValuePair<string, string>("region", "jp"),
                }
            );
            fake.SetUserId("u-1");
            fake.ClearUserId();

            Assert.That(fake.CustomKeys["flagTrue"], Is.EqualTo("true"));
            Assert.That(fake.CustomKeys["flagFalse"], Is.EqualTo("false"));
            Assert.That(fake.CustomKeys["count"], Is.EqualTo("42"));
            Assert.That(fake.CustomKeys["ticks"], Is.EqualTo("1234567890123"));
            Assert.That(fake.CustomKeys["ratio"], Is.EqualTo("1.5"));
            Assert.That(fake.CustomKeys["precision"], Is.EqualTo("3.25"));
            Assert.That(fake.CustomKeys["stage"], Is.EqualTo("boss"));
            Assert.That(fake.CustomKeys["region"], Is.EqualTo("jp"));
            Assert.That(fake.UserId, Is.EqualTo(string.Empty));
        }

        [Test]
        public void FloatingPointKeys_UseInvariantCultureRegardlessOfCurrentCulture()
        {
            var originalCulture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                var fake = new FakeCrashReporter();

                fake.SetCustomKey("ratio", 1.5f);
                fake.SetCustomKey("precision", 3.25d);

                Assert.That(fake.CustomKeys["ratio"], Is.EqualTo("1.5"));
                Assert.That(fake.CustomKeys["precision"], Is.EqualTo("3.25"));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = originalCulture;
            }
        }

        [Test]
        public void NullArguments_ThrowArgumentNullException()
        {
            ICrashReporter reporter = null!;
            var fake = new FakeCrashReporter();

            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", true));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", 1));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", 1L));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", 1f));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", 1d));
            Assert.Throws<ArgumentNullException>(() =>
                reporter.SetCustomKeys(Array.Empty<KeyValuePair<string, string>>())
            );
            Assert.Throws<ArgumentNullException>(() => fake.SetCustomKeys(null!));
            Assert.Throws<ArgumentNullException>(() => reporter.ClearUserId());
        }
    }
}
