using System;
using NUnit.Framework;
using UnityKits.Firebase.Crashlytics.VContainer;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class AdapterPublicApiSurfaceTests
    {
        private static readonly Type[] _exportedTypes = { typeof(CrashlyticsContainerExtensions), typeof(CrashlyticsOptions) };

        [Test]
        public void VContainerAssembly_ExportsOnlyTheAdapterTypes()
        {
            var exported = typeof(CrashlyticsContainerExtensions).Assembly.GetExportedTypes();

            Assert.That(exported, Is.EquivalentTo(_exportedTypes));
        }
    }
}
