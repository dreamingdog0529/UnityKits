using System.Linq;
using NUnit.Framework;

namespace UnityKits.Lifecycle.Tests
{
    [TestFixture]
    public sealed class PublicSurfaceTests
    {
        [Test]
        public void CoreAssembly_ExposesOnlyAppLifecycleTypes()
        {
            var exportedTypes = typeof(AppLifecycle)
                .Assembly.GetExportedTypes()
                .Where(type => type.Namespace == "UnityKits.Lifecycle")
                .ToArray();

            Assert.That(exportedTypes, Is.EquivalentTo(new[] { typeof(IAppLifecycle), typeof(AppLifecycle) }));
        }
    }
}
