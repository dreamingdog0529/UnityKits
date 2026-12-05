using System;
using NUnit.Framework;

namespace UnityKits.Firebase.Core.Tests
{
    public sealed class PublicApiSurfaceTests
    {
        private static readonly Type[] _exportedTypes = { typeof(IFirebaseCoreInitializer), typeof(NullFirebaseCoreInitializer) };

        [Test]
        public void PublicSurface_ExportsOnlyTheCoreTypes()
        {
            var exported = typeof(IFirebaseCoreInitializer).Assembly.GetExportedTypes();

            Assert.That(exported, Is.EquivalentTo(_exportedTypes));
        }
    }
}
