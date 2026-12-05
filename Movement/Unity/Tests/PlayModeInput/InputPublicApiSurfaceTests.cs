using System.Linq;
using NUnit.Framework;

namespace UnityKits.Movement.Input.Tests
{
    public sealed class InputPublicApiSurfaceTests
    {
        [Test]
        public void ExportedTypes_MatchExpectedSurface()
        {
            var actual = typeof(MotorInput).Assembly.GetExportedTypes().OrderBy(t => t.FullName).ToArray();
            Assert.That(actual, Is.EqualTo(new[] { typeof(MotorInput) }));
        }
    }
}
