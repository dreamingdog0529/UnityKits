using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class CrashReporterExtensionsTests
    {
        [Test]
        public void FluentExtensions_FormatTypedKeysAndSettings()
        {
            var fake = new FakeCrashReporter();

            fake.SetCollectionEnabled(false)
                .SetReportUncaughtExceptionsAsFatal(true)
                .SetCustomKey("flag", true)
                .SetCustomKey("count", 42)
                .SetCustomKey("ticks", 1234567890123L)
                .SetCustomKey("ratio", 1.5f)
                .SetCustomKey("precision", 3.25d)
                .SetCustomKeys(
                    new[]
                    {
                        new KeyValuePair<string, string>("stage", "boss"),
                        new KeyValuePair<string, string>("region", "jp"),
                    }
                )
                .SetUserId("u-1")
                .ClearUserId();

            Assert.That(fake.CollectionEnabled, Is.False);
            Assert.That(fake.ReportUncaughtExceptionsAsFatal, Is.True);
            Assert.That(fake.CustomKeys["flag"], Is.EqualTo("true"));
            Assert.That(fake.CustomKeys["count"], Is.EqualTo("42"));
            Assert.That(fake.CustomKeys["ticks"], Is.EqualTo("1234567890123"));
            Assert.That(fake.CustomKeys["ratio"], Is.EqualTo("1.5"));
            Assert.That(fake.CustomKeys["precision"], Is.EqualTo("3.25"));
            Assert.That(fake.CustomKeys["stage"], Is.EqualTo("boss"));
            Assert.That(fake.CustomKeys["region"], Is.EqualTo("jp"));
            Assert.That(fake.UserId, Is.EqualTo(string.Empty));
        }

        [Test]
        public void NullReporter_ThrowsArgumentNullException()
        {
            ICrashReporter reporter = null!;

            Assert.Throws<ArgumentNullException>(() => reporter.SetCollectionEnabled(true));
            Assert.Throws<ArgumentNullException>(() => reporter.SetReportUncaughtExceptionsAsFatal(true));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", true));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", 1));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", 1L));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", 1f));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("k", 1d));
            Assert.Throws<ArgumentNullException>(() =>
                reporter.SetCustomKeys(Array.Empty<KeyValuePair<string, string>>())
            );
            Assert.Throws<ArgumentNullException>(() => reporter.ClearUserId());
        }
    }
}
