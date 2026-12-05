using System;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class PublicApiSurfaceTests
    {
        private static readonly Type[] _exportedTypes = { typeof(DebugCrashReporter), typeof(ICrashReporter), typeof(NullCrashReporter), typeof(SwitchableCrashReporter), typeof(UnityLogForwarder) };

        [Test]
        public void PublicSurface_ExportsOnlyTheCoreTypes()
        {
            var exported = typeof(ICrashReporter).Assembly.GetExportedTypes();

            Assert.That(exported, Is.EquivalentTo(_exportedTypes));
        }
    }
}
