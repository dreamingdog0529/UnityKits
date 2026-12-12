using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.Crowd;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class PublicApiSurfaceTests
    {
        private static readonly Assembly PathfindingAssembly = typeof(AgentProfile).Assembly;

        [Test]
        public void InternalNamespaces_ExposeNoPublicTypes()
        {
            var leakedInternalTypes = PathfindingAssembly
                .GetExportedTypes()
                .Where(t =>
                    t.Namespace != null
                    && (
                        t.Namespace.EndsWith(".Internal", StringComparison.Ordinal)
                        || t.Namespace.Contains(".Internal.", StringComparison.Ordinal)
                    )
                )
                .Select(t => t.FullName)
                .OrderBy(n => n)
                .ToArray();

            Assert.That(
                leakedInternalTypes,
                Is.Empty,
                $"Public types must not be exposed in *.Internal namespaces: {string.Join(", ", leakedInternalTypes)}"
            );
        }

        [Test]
        public void RemovedLegacyTypes_DoNotExistInAssembly()
        {
            var removedTypeNames = new[]
            {
                "VoxelFlowField",
                "IAreaCostModifier",
                "NavigationVolumeBaker",
                "PathfindingStateSystem",
                "IFlowField",
                "FlowFieldWorld",
                "FlowFieldGoalResolution",
                "FlowFieldGoalResolutionKind",
                "FlowFieldCrowdSimulation",
                "FlowFieldCrowdSystem",
                "FlowFieldWorldRegistry",
                "FlowFieldSettings",
                "FlowFieldReadOnly",
            };

            var existingTypeNames = PathfindingAssembly
                .GetTypes()
                .Select(t => t.Name)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var removed in removedTypeNames)
            {
                Assert.That(
                    existingTypeNames.Contains(removed),
                    Is.False,
                    $"Legacy removed type '{removed}' should no longer exist in UnityKits.Pathfinding"
                );
            }
        }

        [Test]
        public void CorePublicTypes_AreExported()
        {
            var exported = PathfindingAssembly.GetExportedTypes().ToHashSet();
            var requiredPublicTypes = new[]
            {
                typeof(PathfindingWorld),
                typeof(PathfindingWorldBuilder),
                typeof(IPathfindingWorld),
                typeof(InMemoryPathfindingWorld),
                typeof(CrowdNavigationWorld),
                typeof(CrowdTransformSyncUtility),
                typeof(LocalAvoidanceSimulation),
                typeof(ILocalAvoidanceSimulation),
                typeof(AgentProfile),
                typeof(AreaCostTable),
                typeof(PathfindingSettings),
                typeof(AvoidanceSettings),
                typeof(ObstacleDescriptor),
                typeof(AreaVolumeDescriptor),
                typeof(NavigationVolumeSnapshot),
                typeof(NavigationVolumeCodec),
                typeof(ICrowdNavigationWorld),
                typeof(CrowdAgentHandle),
                typeof(CrowdGoalDescriptor),
                typeof(CrowdAgentDescriptor),
                typeof(CrowdAgentStateSnapshot),
                typeof(CrowdStepMetrics),
                typeof(CrowdWorldSettings),
                typeof(CrowdAgentStatus),
                typeof(CrowdMemoryTier),
                typeof(CrowdSurfaceAvoidanceTier),
                typeof(CrowdSurfaceTierSwitchReason),
            };

            foreach (var type in requiredPublicTypes)
            {
                Assert.That(exported.Contains(type), Is.True, $"Expected public type '{type.FullName}' to be exported");
            }
        }

        [Test]
        public void FindPathImmediate_IsNotUnsafeInPublicSignature()
        {
            var methods = typeof(PathfindingWorld)
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.Name == nameof(PathfindingWorld.FindPathImmediate))
                .ToArray();

            Assert.That(methods.Length, Is.GreaterThanOrEqualTo(1), "PathfindingWorld.FindPathImmediate must exist");

            foreach (var method in methods)
            {
                Assert.That(
                    method.ReturnType.IsPointer,
                    Is.False,
                    $"FindPathImmediate return type must not be a pointer: {method}"
                );
                foreach (var param in method.GetParameters())
                {
                    Assert.That(
                        param.ParameterType.IsPointer,
                        Is.False,
                        $"FindPathImmediate parameter '{param.Name}' must not be a pointer: {method}"
                    );
                }
            }
        }

        [Test]
        public void CrowdNavigationWorld_ExposesNearestReachableGoalResolutionApi()
        {
            var resolveMethod = typeof(CrowdNavigationWorld).GetMethod(
                nameof(CrowdNavigationWorld.TryResolveGoalForMode),
                BindingFlags.Public | BindingFlags.Instance
            );
            var setGoalsMethod = typeof(CrowdNavigationWorld).GetMethod(
                nameof(CrowdNavigationWorld.SetGoals),
                BindingFlags.Public | BindingFlags.Instance
            );

            Assert.That(resolveMethod, Is.Not.Null);
            Assert.That(resolveMethod.ReturnType, Is.EqualTo(typeof(bool)));
            Assert.That(setGoalsMethod, Is.Not.Null);
        }

        [Test]
        public void CrowdNavigationWorld_FrozenPhaseFContractMembersExist()
        {
            var completePhysics = typeof(ICrowdNavigationWorld).GetMethod(
                nameof(ICrowdNavigationWorld.CompletePendingPhysicsQueries),
                BindingFlags.Public | BindingFlags.Instance
            );
            var airLos = typeof(CrowdNavigationWorld).GetMethod(
                nameof(CrowdNavigationWorld.TryGetAgentAirLosSegment),
                BindingFlags.Public | BindingFlags.Instance
            );

            Assert.That(completePhysics, Is.Not.Null);
            Assert.That(airLos, Is.Not.Null);
            Assert.That(typeof(CrowdStepMetrics).GetProperty(nameof(CrowdStepMetrics.StepId)), Is.Not.Null);
            Assert.That(
                typeof(CrowdStepMetrics).GetProperty(nameof(CrowdStepMetrics.ExecutedSurfaceAvoidanceTier)),
                Is.Not.Null
            );
            Assert.That(
                typeof(CrowdStepMetrics).GetProperty(nameof(CrowdStepMetrics.NextSurfaceAvoidanceTier)),
                Is.Not.Null
            );
            Assert.That(
                typeof(CrowdStepMetrics).GetProperty(nameof(CrowdStepMetrics.SurfaceTierSwitchReason)),
                Is.Not.Null
            );
            Assert.That(
                typeof(CrowdStepMetrics).GetProperty(nameof(CrowdStepMetrics.TotalPeakMemoryBytes)),
                Is.Not.Null
            );
        }
    }
}
