using System;
using NUnit.Framework;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;
using UnityKits.Lifecycle.R3;
using UnityKits.Logging;
using UnityKits.Pooling;
using UnityKits.Time;

namespace UnityKits.Core.R3.Tests
{
    [TestFixture]
    public sealed class CoreR3PublicSurfaceTests
    {
        private static readonly Type[] _expectedTypes =
        [
            typeof(CompositeProgressR3Extensions),
            typeof(ReusableCancellationTokenSourceR3Extensions),
            typeof(AppLifecycleR3Extensions),
            typeof(TimeR3Extensions),
            typeof(LoggingR3Extensions),
            typeof(PoolingR3Extensions),
        ];

        [Test]
        public void CoreR3Assembly_ExposesExactExpectedPublicTypes()
        {
            var exportedTypes = typeof(AppLifecycleR3Extensions).Assembly.GetExportedTypes();

            Assert.That(exportedTypes, Is.EquivalentTo(_expectedTypes));
        }
    }
}
