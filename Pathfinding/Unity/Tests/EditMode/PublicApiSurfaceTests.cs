using System.Linq;
using NUnit.Framework;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class PublicApiSurfaceTests
    {
        [Test]
        public void ExportedTypes_MatchExpectedSurface()
        {
            var expected = new[] { typeof(AgentProfile), typeof(AgentProfileAsset), typeof(FlowField), typeof(LocomotionMode), typeof(NavigationVolumeAsset), typeof(ObstacleDescriptor), typeof(ObstacleHandle), typeof(ObstacleShape), typeof(PathCompletedEventArgs), typeof(PathInvalidatedEventArgs), typeof(PathRequestHandle), typeof(PathResultView), typeof(PathSmoothingMode), typeof(PathStatus), typeof(PathWaypoint), typeof(PathfindingHost), typeof(PathfindingObstacle), typeof(PathfindingSettings), typeof(PathfindingWorld) };

            var actual = typeof(AgentProfile).Assembly.GetExportedTypes().OrderBy(t => t.FullName).ToArray();
            var expectedSorted = expected.OrderBy(t => t.FullName).ToArray();

            Assert.That(actual, Is.EqualTo(expectedSorted));
        }
    }
}
