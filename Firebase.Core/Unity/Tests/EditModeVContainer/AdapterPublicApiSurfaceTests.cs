using System;
using NUnit.Framework;
using UnityKits.Firebase.Core.VContainer;

namespace UnityKits.Firebase.Core.Tests
{
    public sealed class AdapterPublicApiSurfaceTests
    {
        [Test]
        public void VContainerAssembly_ExportsOnlyTheContainerExtensions()
        {
            var exported = typeof(FirebaseCoreContainerExtensions).Assembly.GetExportedTypes();

            Assert.That(exported, Is.EquivalentTo(new[] { typeof(FirebaseCoreContainerExtensions) }));
        }

#if UNITYKITS_FIREBASECORE_APP
        [Test]
        public void AppAssembly_ExportsOnlyTheInitializer()
        {
            var exported = typeof(FirebaseCoreInitializer).Assembly.GetExportedTypes();

            Assert.That(exported, Is.EquivalentTo(new[] { typeof(FirebaseCoreInitializer) }));
        }
#endif
    }
}
