using System.Linq;
using NUnit.Framework;

namespace UnityKits.Movement.R3.Tests
{
    public sealed class R3PublicApiSurfaceTests
    {
        [Test]
        public void ExportedTypes_MatchExpectedSurface()
        {
            var expected = new[] { typeof(CharacterMotorR3Extensions), typeof(NavMeshDriverR3Extensions) }
                .OrderBy(t => t.FullName)
                .ToArray();
            var actual = typeof(CharacterMotorR3Extensions)
                .Assembly.GetExportedTypes()
                .OrderBy(t => t.FullName)
                .ToArray();
            Assert.That(actual, Is.EqualTo(expected));
        }
    }
}
