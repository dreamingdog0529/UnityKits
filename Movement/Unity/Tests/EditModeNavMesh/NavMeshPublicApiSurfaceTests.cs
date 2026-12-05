using System.Linq;
using NUnit.Framework;

namespace UnityKits.Movement.NavMesh.Tests
{
    public sealed class NavMeshPublicApiSurfaceTests
    {
        [Test]
        public void ExportedTypes_MatchExpectedSurface()
        {
            var actual = typeof(NavMeshDriver).Assembly.GetExportedTypes().OrderBy(t => t.FullName).ToArray();
            Assert.That(actual, Is.EqualTo(new[] { typeof(NavMeshDriver) }));
        }
    }
}
