using System;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Firebase.Crashlytics.Unity;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class UnityLogForwarderEditModeTests
    {
        [Test]
        public void Constructor_NullReporter_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new UnityLogForwarder(null!));
        }

        [Test]
        public void Dispose_IsIdempotent()
        {
            var forwarder = new UnityLogForwarder(NullCrashReporter.Instance);

            Assert.DoesNotThrow(() =>
            {
                forwarder.Dispose();
                forwarder.Dispose();
            });
        }

        [Test]
        public void Options_FluentConfiguration_SetsFlags()
        {
            var options = new UnityLogForwarderOptions()
                .WithInfoLogs(false)
                .WithWarnings(false)
                .WithStackTraceOnErrors(false);

            Assert.That(options.IncludeInfoLogs, Is.False);
            Assert.That(options.IncludeWarnings, Is.False);
            Assert.That(options.IncludeStackTraceOnErrors, Is.False);
            Assert.That(options.ShouldForward(LogType.Log), Is.False);
            Assert.That(options.ShouldForward(LogType.Warning), Is.False);
            Assert.That(options.ShouldForward(LogType.Error), Is.True);
        }
    }
}
