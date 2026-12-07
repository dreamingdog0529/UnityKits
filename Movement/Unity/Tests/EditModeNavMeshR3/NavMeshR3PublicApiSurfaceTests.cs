using System.Linq;
using NUnit.Framework;

namespace UnityKits.Movement.NavMesh.R3.Tests
{
    public sealed class NavMeshR3PublicApiSurfaceTests
    {
        [Test]
        public void ExportedTypes_MatchExpectedSurface()
        {
            var actual = typeof(NavMeshDriverR3Extensions)
                .Assembly.GetExportedTypes()
                .OrderBy(t => t.FullName)
                .ToArray();
            Assert.That(actual, Is.EqualTo(new[] { typeof(NavMeshDriverR3Extensions) }));
        }
    }
}
