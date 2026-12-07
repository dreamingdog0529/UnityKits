using System.Linq;
using NUnit.Framework;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.FlowField;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class PublicApiSurfaceTests
    {
        [Test]
        public void PathfindingAssemblyExportedTypes_MatchExpectedSurface()
        {
            var expected = new[]
            {
                // Shared Core (UnityKits.Pathfinding)
                typeof(AgentAreaCostOverride),
                typeof(AgentProfile),
                typeof(AgentProfileAsset),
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
                typeof(NavigationAreaEntry),
                typeof(NavigationAreaTableAsset),
                typeof(NavigationVolumeAsset),
                typeof(NavigationVolumeChunkData),
                typeof(NavigationVolumeChunkKind),
                typeof(NavigationVolumeCodec),
                typeof(NavigationVolumeSnapshot),
                typeof(NavInt3),
                typeof(NavMathUnityExtensions),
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
                // A* Algorithm (UnityKits.Pathfinding.AStar)
                typeof(LocalAvoidanceSimulation),
                typeof(NavigationVolumeAuthoring),
                typeof(NavigationVolumeBaker),
                typeof(NavigationVolumeBlob),
                typeof(NavigationVolumeSingleton),
                typeof(PathAgent),
                typeof(PathfindingAreaVolume),
                typeof(PathfindingHost),
                typeof(PathfindingObstacle),
                typeof(PathfindingStateSystem),
                typeof(PathfindingWorld),
                typeof(PathfindingWorldBuilder),
                typeof(PathRequest),
                typeof(PathState),
                typeof(PathWaypointElement),
                typeof(VoxelFlowField),
                // Flow Field Algorithm (UnityKits.Pathfinding.FlowField)
                typeof(FlowFieldAgent),
                typeof(FlowFieldConstants),
                typeof(FlowFieldCrowdSimulation),
                typeof(FlowFieldCrowdSystem),
                typeof(FlowFieldGoal),
                typeof(FlowFieldGridBounds),
                typeof(FlowFieldReadOnly),
                typeof(FlowFieldSettings),
                typeof(FlowFieldVelocity),
                typeof(FlowFieldWorld),
                typeof(FlowFieldWorldRef),
                typeof(FlowFieldWorldRegistry),
            };

            var actual = typeof(AgentProfile)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace == null || t.Namespace.StartsWith("UnityKits.Pathfinding"))
                .OrderBy(t => t.FullName)
                .ToArray();
            var expectedSorted = expected.OrderBy(t => t.FullName).ToArray();

            Assert.That(actual, Is.EqualTo(expectedSorted));
        }
    }
}
