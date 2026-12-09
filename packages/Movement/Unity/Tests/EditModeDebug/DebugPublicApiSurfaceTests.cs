using System.Linq;
using NUnit.Framework;

namespace UnityKits.Movement.Debug.Tests
{
    public sealed class DebugPublicApiSurfaceTests
    {
        [Test]
        public void ExportedTypes_MatchExpectedSurface()
        {
            var actual = typeof(MovementDebugExtensions).Assembly.GetExportedTypes().OrderBy(t => t.FullName).ToArray();
            Assert.That(actual, Is.EqualTo(new[] { typeof(MovementDebugExtensions) }));
        }
    }
}
