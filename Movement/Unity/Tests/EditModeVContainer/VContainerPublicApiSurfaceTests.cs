using System.Linq;
using NUnit.Framework;

namespace UnityKits.Movement.VContainer.Tests
{
    public sealed class VContainerPublicApiSurfaceTests
    {
        [Test]
        public void ExportedTypes_MatchExpectedSurface()
        {
            var actual = typeof(MovementVContainerExtensions)
                .Assembly.GetExportedTypes()
                .OrderBy(t => t.FullName)
                .ToArray();
            Assert.That(actual, Is.EqualTo(new[] { typeof(MovementVContainerExtensions) }));
        }
    }
}
