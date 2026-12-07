using System.Linq;
using NUnit.Framework;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class PublicApiSurfaceTests
    {
        [Test]
        public void CoreExportedTypes_MatchExpectedSurface()
        {
            var expected = new[]
            {
                typeof(AgentProfile),
                typeof(AreaCostTable),
                typeof(AreaVolumeDescriptor),
                typeof(AreaVolumeHandle),
                typeof(AreaVolumeMode),
                typeof(AvoidanceAgentDescriptor),
                typeof(AvoidanceAgentHandle),
                typeof(AvoidanceQuality),
                typeof(AvoidanceSettings),
                typeof(IAreaCostModifier),
                typeof(IFlowField),
                typeof(ILocalAvoidanceSimulation),
                typeof(InMemoryPathfindingWorld),
                typeof(IPathfindingWorld),
                typeof(LocomotionMode),
                typeof(NavBounds),
                typeof(NavigationVolumeChunkData),
                typeof(NavigationVolumeChunkKind),
                typeof(NavigationVolumeCodec),
                typeof(NavigationVolumeSnapshot),
                typeof(NavInt3),
                typeof(NavQuat),
                typeof(NavVec3),
                typeof(ObstacleDescriptor),
                typeof(ObstacleHandle),
                typeof(ObstacleShape),
                typeof(PathCompletedEventArgs),
                typeof(PathfindingSettings),
                typeof(PathfindingWorldExtensions),
                typeof(PathInvalidatedEventArgs),
                typeof(PathQueryBuilder),
                typeof(PathQueryResult),
                typeof(PathRequestHandle),
                typeof(PathResultView),
                typeof(PathSmoothingMode),
                typeof(PathStatus),
                typeof(PathWaypoint),
            };

            var actual = typeof(AgentProfile).Assembly.GetExportedTypes().OrderBy(t => t.FullName).ToArray();
            var expectedSorted = expected.OrderBy(t => t.FullName).ToArray();

            Assert.That(actual, Is.EqualTo(expectedSorted));
        }

        [Test]
        public void UnityExportedTypes_MatchExpectedSurface()
        {
            var expected = new[]
            {
                typeof(AgentAreaCostOverride),
                typeof(AgentProfileAsset),
                typeof(FlowField),
                typeof(LocalAvoidanceSimulation),
                typeof(NavigationAreaEntry),
                typeof(NavigationAreaTableAsset),
                typeof(NavigationVolumeAsset),
                typeof(NavMathUnityExtensions),
                typeof(PathfindingAreaVolume),
                typeof(PathfindingHost),
                typeof(PathfindingObstacle),
                typeof(PathfindingWorld),
                typeof(PathfindingWorldBuilder),
            };

            var actual = typeof(PathfindingWorld).Assembly.GetExportedTypes().OrderBy(t => t.FullName).ToArray();
            var expectedSorted = expected.OrderBy(t => t.FullName).ToArray();

            Assert.That(actual, Is.EqualTo(expectedSorted));
        }
    }
}
