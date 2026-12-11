using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityKits.Pathfinding.FlowField;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class FlowFieldPipelineTests
    {
        [Test]
        public void GroundFlowField_DetoursWallAndReachesGoalWithBilinearInterpolation()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            // Vertical wall blocking direct path across x = 7 from z = 0..10
            volume.SetStaticBox(new int3(7, 1, 0), new int3(7, 4, 10), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            using var field = new FlowFieldWorld(volume, in profile);
            var goal = new float3(6.25f, 0.75f, 2.25f);
            field.SetGoal(goal);
            field.Rebuild();

            Assert.That(field.CoveredVoxelCount, Is.GreaterThan(50));
            Assert.That(field.CostRebuildCount, Is.EqualTo(1));
            Assert.That(field.IntegrationRebuildCount, Is.EqualTo(1));
            Assert.That(field.FlowRebuildCount, Is.EqualTo(1));

            var pos = new float3(1.25f, 0.75f, 2.25f);
            var reached = false;
            for (var step = 0; step < 80; step++)
            {
                if (math.distance(pos, goal) < 0.75f)
                {
                    reached = true;
                    break;
                }

                Assert.That(field.TrySampleDirection(pos, out var dir, interpolate: true), Is.True);
                Assert.That(math.lengthsq(dir), Is.GreaterThan(0.5f));
                pos += dir * 0.4f;
            }

            Assert.That(reached, Is.True, "Ground agent following interpolated FlowField should detour around wall");
        }

        [Test]
        public void SurfaceFlowField_ClimbsVerticalWallAndWrapsOntoRoofWithSurfaceNormals()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Solid floor
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            // Solid building pillar from x=6..9, y=1..6, z=6..9
            volume.SetStaticBox(new int3(6, 1, 6), new int3(9, 6, 9), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Surface(radius: 0.2f, maxSurfaceAngleDeltaDegrees: 100f);
            using var field = new FlowFieldWorld(volume, in profile);

            // Goal on top of the building roof at voxel (7, 7, 7)
            var roofGoal = volume.Origin + (new float3(7, 7, 7) + 0.5f) * volume.VoxelSize;
            field.SetGoal(roofGoal);
            field.Rebuild();

            // Start on the floor next to the building wall at voxel (3, 1, 7)
            var startPos = volume.Origin + (new float3(3, 1, 7) + 0.5f) * volume.VoxelSize;
            Assert.That(field.TrySampleCost(startPos, out var startCost), Is.True);
            Assert.That(startCost, Is.GreaterThan(0u));

            // Follow surface flow field: agent should climb up the vertical wall and reach the roof
            var pos = startPos;
            var climbedWall = false;
            var reachedRoof = false;

            for (var step = 0; step < 80; step++)
            {
                if (math.distance(pos, roofGoal) < 0.75f)
                {
                    reachedRoof = true;
                    break;
                }

                Assert.That(field.TrySampleDirection(pos, out var dir, interpolate: false), Is.True);
                Assert.That(field.TrySampleSurfaceNormal(pos, out var normal), Is.True);
                Assert.That(math.lengthsq(normal), Is.GreaterThan(0.5f));

                if (pos.y > 1.5f && math.abs(normal.x) > 0.5f)
                {
                    climbedWall = true;
                }

                pos += dir * 0.45f;
            }

            Assert.That(climbedWall, Is.True, "Surface agent should climb vertical wall with horizontal normal");
            Assert.That(reachedRoof, Is.True, "Surface agent should wrap onto rooftop and reach goal");
        }

        [Test]
        public void AirFlowField_Navigates3DSpaceAroundObstaclePillar()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Solid barrier wall in the middle of 3D air space (x=7, y=2..10, z=2..12)
            volume.SetStaticBox(new int3(7, 2, 2), new int3(7, 10, 12), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Air(radius: 0.2f, preferredWallClearance: 0.5f, verticalCostMultiplier: 1.1f);
            using var field = new FlowFieldWorld(volume, in profile);

            var goal = volume.Origin + (new float3(12, 6, 7) + 0.5f) * volume.VoxelSize;
            field.SetGoal(goal);
            field.Rebuild();

            var pos = volume.Origin + (new float3(2, 6, 7) + 0.5f) * volume.VoxelSize;
            var reached = false;
            var movedVerticallyOrAround = false;

            for (var step = 0; step < 90; step++)
            {
                if (math.distance(pos, goal) < 0.85f)
                {
                    reached = true;
                    break;
                }

                Assert.That(field.TrySampleDirection(pos, out var dir, interpolate: true), Is.True);
                Assert.That(math.lengthsq(dir), Is.GreaterThan(0.5f));
                pos += dir * 0.45f;
                if (math.abs(pos.y - 3.25f) > 0.6f || math.abs(pos.z - 3.75f) > 0.6f)
                {
                    movedVerticallyOrAround = true;
                }
            }

            Assert.That(movedVerticallyOrAround, Is.True, "Air agent should route around or over 3D barrier");
            Assert.That(reached, Is.True, "Air agent should reach 3D goal");
        }

        [Test]
        public void MultiGoalAndCaching_PartitionsSpaceByNearestGoalAndSkipsCleanStages()
        {
            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            using var field = new FlowFieldWorld(float3.zero, new int3(20, 1, 20), 1.0f, in profile);

            Span<float3> goals = stackalloc float3[2];
            goals[0] = new float3(2.5f, 0.5f, 10.5f);
            goals[1] = new float3(17.5f, 0.5f, 10.5f);
            field.SetGoals(goals);
            field.Rebuild();

            Assert.That(field.CostRebuildCount, Is.EqualTo(0)); // Base cost was already initialized cleanly
            Assert.That(field.IntegrationRebuildCount, Is.EqualTo(1));
            Assert.That(field.FlowRebuildCount, Is.EqualTo(1));

            // Calling Rebuild() again with no changes must be a complete cache hit
            field.Rebuild();
            Assert.That(field.IntegrationRebuildCount, Is.EqualTo(1));
            Assert.That(field.FlowRebuildCount, Is.EqualTo(1));

            // Left side owns Goal 0, right side owns Goal 1
            Assert.That(field.TrySampleGoalIndex(new float3(4.5f, 0.5f, 10.5f), out var leftOwner), Is.True);
            Assert.That(field.TrySampleGoalIndex(new float3(15.5f, 0.5f, 10.5f), out var rightOwner), Is.True);
            Assert.That(leftOwner, Is.EqualTo(0));
            Assert.That(rightOwner, Is.EqualTo(1));

            // Moving goal triggers Integration + Flow only (NOT Cost)
            field.SetGoal(new float3(10.5f, 0.5f, 10.5f));
            field.Rebuild();
            Assert.That(field.CostRebuildCount, Is.EqualTo(0));
            Assert.That(field.IntegrationRebuildCount, Is.EqualTo(2));
            Assert.That(field.FlowRebuildCount, Is.EqualTo(2));

            // Adding dynamic obstacle triggers Cost + Integration + Flow
            var obs = field.AddObstacle(
                ObstacleDescriptor.Box(new NavVec3(10.5f, 0.5f, 5.5f), new NavVec3(1.5f, 1f, 1f))
            );
            field.Rebuild();
            Assert.That(field.CostRebuildCount, Is.EqualTo(1));
            Assert.That(field.GetCellCost(new int3(10, 0, 5)), Is.EqualTo(FlowFieldConstants.ImpassableCost));

            // Removing obstacle restores passability
            field.RemoveObstacle(obs);
            field.Rebuild();
            Assert.That(field.GetCellCost(new int3(10, 0, 5)), Is.EqualTo(FlowFieldConstants.BaseCost));
        }

        [Test]
        public void HeightfieldSlopeCost_AssignsHigherCostToSteeperSlopesAndBlocksCliffs()
        {
            var profile = AgentProfile.Ground();
            using var field = new FlowFieldWorld(float3.zero, new int3(10, 1, 10), 1.0f, in profile);

            var heights = new NativeArray<float>(field.Bounds.CellCount, Allocator.TempJob);
            try
            {
                for (var z = 0; z < 10; z++)
                {
                    for (var x = 0; x < 10; x++)
                    {
                        var h = x switch
                        {
                            <= 2 => 0f, // flat
                            3 => 0.4f, // moderate slope (0.4 -> +3)
                            4 => 1.1f, // steep slope (0.7 -> +8)
                            _ => 3.0f, // cliff jump at x=5 (1.9 -> impassable 255)
                        };
                        heights[field.Bounds.CellToIndex(new int3(x, 0, z))] = h;
                    }
                }

                field.BuildFromHeights(heights);
                field.SetGoal(new float3(0.5f, 0.5f, 5.5f));
                field.Rebuild();

                Assert.That(field.GetCellCost(new int3(1, 0, 5)), Is.EqualTo(FlowFieldConstants.BaseCost));
                Assert.That(field.GetCellCost(new int3(3, 0, 5)), Is.GreaterThan(FlowFieldConstants.BaseCost));
                Assert.That(field.GetCellCost(new int3(5, 0, 5)), Is.EqualTo(FlowFieldConstants.ImpassableCost));
            }
            finally
            {
                heights.Dispose();
            }
        }

        [Test]
        public void CrowdSimulation_SpatialHashingSeparationAndEncirclement_ScalesWithoutOverlap()
        {
            var profile = AgentProfile.Ground(radius: 0.4f, height: 1.8f);
            var settings = FlowFieldSettings
                .Default.WithSeparation(cellSize: 2.0f, radius: 1.0f, weight: 2.0f)
                .WithInitialAgentCapacity(256);

            using var field = new FlowFieldWorld(float3.zero, new int3(40, 1, 40), 1.0f, in profile, settings);
            var goal = new float3(20.5f, 0f, 20.5f);
            field.SetGoal(goal);
            field.Rebuild();

            using var crowd = new FlowFieldCrowdSimulation(settings);
            const int agentCount = 200;
            for (var i = 0; i < agentCount; i++)
            {
                var angle = (i / (float)agentCount) * math.PI * 2f;
                var dist = 8f + (i % 5) * 0.6f;
                var pos = goal + new float3(math.cos(angle) * dist, 0f, math.sin(angle) * dist);
                crowd.AddAgent(pos, maxSpeed: 6f, radius: 0.4f, stoppingDistance: 2.5f, flankWeight: 0.6f);
            }

            var initialAvgDist = ComputeAverageDistance(crowd, goal);

            for (var frame = 0; frame < 60; frame++)
            {
                crowd.Step(field, 0.05f);
            }

            var finalAvgDist = ComputeAverageDistance(crowd, goal);
            Assert.That(finalAvgDist, Is.LessThan(initialAvgDist), "Swarm should converge toward goal");

            // Verify no NaNs, agents maintain spread, and pairwise separation prevents collapse/overlap
            var positions = crowd.Positions;
            var spreadSum = 0f;
            var minPairDist = float.MaxValue;
            var overlapPairCount = 0;
            var totalPairs = 0;
            var nearestNeighborSum = 0f;
            const float overlapThreshold = 0.4f;

            for (var i = 0; i < positions.Length; i++)
            {
                Assert.That(math.all(math.isfinite(positions[i])), Is.True);
                spreadSum += math.distance(positions[i], goal);

                var nearest = float.MaxValue;
                for (var j = 0; j < positions.Length; j++)
                {
                    if (i == j)
                    {
                        continue;
                    }

                    var d = math.distance(positions[i], positions[j]);
                    if (d < nearest)
                    {
                        nearest = d;
                    }

                    if (j > i)
                    {
                        totalPairs++;
                        if (d < minPairDist)
                        {
                            minPairDist = d;
                        }

                        if (d < overlapThreshold)
                        {
                            overlapPairCount++;
                        }
                    }
                }

                nearestNeighborSum += nearest;
            }

            var overlapRatio = totalPairs > 0 ? overlapPairCount / (float)totalPairs : 0f;
            var avgNearestDist = nearestNeighborSum / positions.Length;

            Assert.That(spreadSum / positions.Length, Is.GreaterThan(1.0f), "Swarm should surround goal, not collapse");
            Assert.That(
                minPairDist,
                Is.GreaterThan(0.01f),
                $"Agents must not collapse onto identical coordinates (minPairDist={minPairDist:F3})"
            );
            Assert.That(
                overlapRatio,
                Is.LessThan(0.02f),
                $"Pairwise overlap ratio (< {overlapThreshold}m) should remain minimal (actual={overlapRatio:P2})"
            );
            Assert.That(
                avgNearestDist,
                Is.GreaterThan(0.20f),
                $"Average nearest-neighbor spacing should reflect separation (actual={avgNearestDist:F3})"
            );
        }

        [Test]
        public void CrowdSimulation_DynamicObstacleOnAgentsAndWallCorners_ZeroStuckAgents()
        {
            var profile = AgentProfile.Ground(radius: 0.4f, height: 1.8f);
            var settings = FlowFieldSettings
                .Default.WithSeparation(cellSize: 2.0f, radius: 1.0f, weight: 2.0f)
                .WithInitialAgentCapacity(128);

            using var field = new FlowFieldWorld(float3.zero, new int3(30, 1, 30), 1.0f, in profile, settings);
            field.SetCostBox(new int3(14, 0, 8), new int3(15, 0, 22), FlowFieldConstants.ImpassableCost);
            var goal = new float3(25.5f, 0f, 15.5f);
            field.SetGoal(goal);
            field.Rebuild();

            using var crowd = new FlowFieldCrowdSimulation(settings);
            for (var i = 0; i < 60; i++)
            {
                var pos = new float3(6.5f + (i % 6) * 1.1f, 0f, 10.5f + (i / 6) * 1.1f);
                crowd.AddAgent(pos, maxSpeed: 7f, radius: 0.4f, stoppingDistance: 2.5f, flankWeight: 0.5f);
            }

            // Advance agents partway, then drop an obstacle directly onto the swarm's path
            for (var f = 0; f < 15; f++)
            {
                crowd.Step(field, 0.05f);
            }

            field.AddObstacle(ObstacleDescriptor.Box(new NavVec3(14.5f, 0.5f, 25.5f), new NavVec3(1.5f, 1.0f, 4.5f)));

            for (var f = 0; f < 140; f++)
            {
                crowd.Step(field, 0.05f);
            }

            var positions = crowd.Positions;
            var stuckCount = 0;
            for (var i = 0; i < positions.Length; i++)
            {
                if (math.distance(positions[i], goal) > 9.0f)
                {
                    stuckCount++;
                }
            }

            Assert.That(
                stuckCount,
                Is.EqualTo(0),
                "All agents should escape obstacles/corners and reach goal vicinity"
            );
        }

        [Test]
        public void AirCrowdSimulation_SeparatesIn3DAndConvergesToAerialGoal()
        {
            var profile = AgentProfile.Air(radius: 0.3f, verticalCostMultiplier: 1.0f);
            var settings = FlowFieldSettings.Default.WithSeparation(cellSize: 2.0f, radius: 1.2f, weight: 2.0f);
            using var field = new FlowFieldWorld(float3.zero, new int3(20, 12, 20), 1.0f, in profile, settings);
            var goal = new float3(15.5f, 6.5f, 10.5f);
            field.SetGoal(goal);
            field.Rebuild();

            using var crowd = new FlowFieldCrowdSimulation(settings);
            for (var i = 0; i < 64; i++)
            {
                var start = new float3(3.5f + (i % 4) * 0.2f, 5.5f + ((i / 4) % 4) * 0.2f, 9.5f + (i / 16) * 0.2f);
                crowd.AddAgent(start, maxSpeed: 6f, radius: 0.35f, stoppingDistance: 2.0f, flankWeight: 0.4f);
            }

            var initialAvg = ComputeAverageDistance(crowd, goal);
            for (var frame = 0; frame < 40; frame++)
            {
                crowd.Step(field, 0.05f);
            }

            var finalAvg = ComputeAverageDistance(crowd, goal);
            Assert.That(finalAvg, Is.LessThan(initialAvg - 3.0f), "Aerial swarm should fly toward 3D goal");

            // Check vertical 3D spread is preserved by 3x3x3 spatial separation
            var positions = crowd.Positions;
            var minY = float.MaxValue;
            var maxY = float.MinValue;
            for (var i = 0; i < positions.Length; i++)
            {
                minY = math.min(minY, positions[i].y);
                maxY = math.max(maxY, positions[i].y);
            }

            Assert.That(maxY - minY, Is.GreaterThan(0.5f), "3D aerial swarm should maintain vertical spread");
        }

        [Test]
        public void EntitiesFlowFieldCrowdSystem_UpdatesTransformsAndVelocities()
        {
            var profile = AgentProfile.Ground();
            using var field = new FlowFieldWorld(float3.zero, new int3(24, 1, 24), 1.0f, in profile);
            using var crowd = new FlowFieldCrowdSimulation(FlowFieldSettings.Default);

            using var ecsWorld = new World("FlowFieldTestWorld");
            var em = ecsWorld.EntityManager;
            var worldId = FlowFieldWorldRegistry.Register(field, crowd);
            try
            {
                var singletonEntity = em.CreateEntity(typeof(FlowFieldWorldRef));
                em.SetComponentData(singletonEntity, FlowFieldWorldRef.Create(worldId, integrateTransform: true));

                var goalPos = new float3(18.5f, 0f, 12.5f);
                var goalEntity = em.CreateEntity(typeof(LocalTransform), typeof(FlowFieldGoal));
                em.SetComponentData(goalEntity, LocalTransform.FromPosition(goalPos));
                em.SetComponentData(goalEntity, new FlowFieldGoal { Active = 1 });

                var agentEntities = new Entity[16];
                for (var i = 0; i < agentEntities.Length; i++)
                {
                    var e = em.CreateEntity(typeof(LocalTransform), typeof(FlowFieldAgent), typeof(FlowFieldVelocity));
                    var startPos = new float3(3.5f + (i % 4) * 0.6f, 0f, 10.5f + (i / 4) * 0.6f);
                    em.SetComponentData(e, LocalTransform.FromPosition(startPos));
                    em.SetComponentData(e, FlowFieldAgent.CreateDefault(maxSpeed: 5f, radius: 0.4f));
                    agentEntities[i] = e;
                }

                var systemHandle = ecsWorld.GetOrCreateSystem<FlowFieldCrowdSystem>();
                var startDist = math.distance(em.GetComponentData<LocalTransform>(agentEntities[0]).Position, goalPos);

                for (var step = 0; step < 30; step++)
                {
                    ecsWorld.SetTime(new Unity.Core.TimeData(step * 0.05, 0.05f));
                    systemHandle.Update(ecsWorld.Unmanaged);
                }

                var endTransform = em.GetComponentData<LocalTransform>(agentEntities[0]);
                var endVel = em.GetComponentData<FlowFieldVelocity>(agentEntities[0]);
                var endDist = math.distance(endTransform.Position, goalPos);

                Assert.That(
                    endDist,
                    Is.LessThan(startDist - 1.5f),
                    "ECS agent should move substantially closer to goal"
                );
                Assert.That(math.lengthsq(endVel.Velocity), Is.GreaterThan(0.1f));
            }
            finally
            {
                FlowFieldWorldRegistry.Unregister(worldId);
            }
        }

        [Test]
        public void DynamicCostModifiers_ConsecutiveObstacleAndAreaUpdates_AppliesPriorityAndTracksRebuildCounts()
        {
            var areaCosts = default(AreaCostTable).WithMultiplier(1, 2.0f).WithMultiplier(2, 5.0f);
            // Area 3 is disallowed by AreaMask
            var areaMask = ~(1u << 3);
            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f, areaMask: areaMask, areaCosts: areaCosts);

            using var field = new FlowFieldWorld(float3.zero, new int3(16, 1, 16), 1.0f, in profile);
            field.SetGoal(new float3(14.5f, 0.5f, 7.5f));
            field.Rebuild();

            var prevCostRebuilds = field.CostRebuildCount;
            var prevIntegRebuilds = field.IntegrationRebuildCount;
            var prevFlowRebuilds = field.FlowRebuildCount;
            var prevVersion = field.Version;

            // 1. Add overlapping area volumes with different priorities (Area 1 mult 2.0 vs Area 2 mult 5.0)
            var lowPrioArea = field.AddAreaVolume(
                AreaVolumeDescriptor.Box(
                    new NavVec3(8.0f, 0.5f, 7.5f),
                    new NavVec3(2.5f, 1.0f, 2.5f),
                    areaId: 1,
                    priority: 1
                )
            );
            var highPrioArea = field.AddAreaVolume(
                AreaVolumeDescriptor.Box(
                    new NavVec3(8.0f, 0.5f, 7.5f),
                    new NavVec3(1.5f, 1.0f, 1.5f),
                    areaId: 2,
                    priority: 5
                )
            );
            field.Rebuild();

            Assert.That(field.CostRebuildCount, Is.EqualTo(prevCostRebuilds + 1));
            Assert.That(field.IntegrationRebuildCount, Is.EqualTo(prevIntegRebuilds + 1));
            Assert.That(field.FlowRebuildCount, Is.EqualTo(prevFlowRebuilds + 1));
            Assert.That(field.Version, Is.EqualTo(prevVersion + 1));
            Assert.That(field.GetCellCost(new int3(5, 0, 7)), Is.EqualTo(2)); // Area 1 only (x=5.5 inside lowPrio [5.5, 10.5], outside highPrio [6.5, 9.5])
            Assert.That(field.GetCellCost(new int3(8, 0, 7)), Is.EqualTo(5)); // Area 2 overrides Area 1

            // 2. Update high-priority area to disallowed Area 3 -> becomes impassable
            field.UpdateAreaVolume(
                highPrioArea,
                AreaVolumeDescriptor.Box(
                    new NavVec3(8.0f, 0.5f, 7.5f),
                    new NavVec3(1.5f, 1.0f, 1.5f),
                    areaId: 3,
                    priority: 5
                )
            );
            field.Rebuild();
            Assert.That(field.GetCellCost(new int3(8, 0, 7)), Is.EqualTo(FlowFieldConstants.ImpassableCost));

            // 3. Consecutive moving obstacle updates
            var dynObs = field.AddObstacle(
                ObstacleDescriptor.Box(new NavVec3(4.5f, 0.5f, 7.5f), new NavVec3(1.0f, 1.0f, 2.0f))
            );
            field.Rebuild();
            Assert.That(field.GetCellCost(new int3(4, 0, 7)), Is.EqualTo(FlowFieldConstants.ImpassableCost));

            field.UpdateObstacle(
                dynObs,
                ObstacleDescriptor.Box(new NavVec3(11.5f, 0.5f, 7.5f), new NavVec3(1.0f, 1.0f, 2.0f))
            );
            field.Rebuild();
            Assert.That(field.GetCellCost(new int3(4, 0, 7)), Is.EqualTo(FlowFieldConstants.BaseCost));
            Assert.That(field.GetCellCost(new int3(11, 0, 7)), Is.EqualTo(FlowFieldConstants.ImpassableCost));

            // 4. Remove all dynamic modifiers and verify full restoration + clean cache hit
            field.RemoveObstacle(dynObs);
            field.RemoveAreaVolume(highPrioArea);
            field.RemoveAreaVolume(lowPrioArea);
            field.Rebuild();
            Assert.That(field.GetCellCost(new int3(8, 0, 7)), Is.EqualTo(FlowFieldConstants.BaseCost));
            Assert.That(field.GetCellCost(new int3(11, 0, 7)), Is.EqualTo(FlowFieldConstants.BaseCost));

            var versionBeforeIdle = field.Version;
            field.Rebuild();
            Assert.That(field.Version, Is.EqualTo(versionBeforeIdle), "Idle Rebuild() must not increment Version");
        }

        [Test]
        public void MultiGoalSwitching_ReassignsGoalOwnersAndReroutesWhenGoalBlocked()
        {
            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            using var field = new FlowFieldWorld(float3.zero, new int3(24, 1, 24), 1.0f, in profile);

            // Switch from 2 goals to 3 goals
            Span<float3> twoGoals = stackalloc float3[2];
            twoGoals[0] = new float3(3.5f, 0.5f, 12.5f);
            twoGoals[1] = new float3(20.5f, 0.5f, 12.5f);
            field.SetGoals(twoGoals);
            field.Rebuild();
            Assert.That(field.GoalCount, Is.EqualTo(2));

            Span<float3> threeGoals = stackalloc float3[3];
            threeGoals[0] = new float3(3.5f, 0.5f, 4.5f);
            threeGoals[1] = new float3(20.5f, 0.5f, 4.5f);
            threeGoals[2] = new float3(12.5f, 0.5f, 20.5f);
            field.SetGoals(threeGoals);
            field.Rebuild();
            Assert.That(field.GoalCount, Is.EqualTo(3));

            Assert.That(field.TrySampleGoalIndex(new float3(4.5f, 0.5f, 5.5f), out var owner0), Is.True);
            Assert.That(field.TrySampleGoalIndex(new float3(19.5f, 0.5f, 5.5f), out var owner1), Is.True);
            Assert.That(field.TrySampleGoalIndex(new float3(12.5f, 0.5f, 18.5f), out var owner2), Is.True);
            Assert.That(owner0, Is.EqualTo(0));
            Assert.That(owner1, Is.EqualTo(1));
            Assert.That(owner2, Is.EqualTo(2));

            // Completely seal off Goal 0 from the outside while keeping cell (3,0,4) itself passable
            field.SetCostBox(new int3(1, 0, 2), new int3(5, 0, 6), FlowFieldConstants.ImpassableCost);
            field.SetCellCost(new int3(3, 0, 4), FlowFieldConstants.BaseCost);
            field.Rebuild();

            // Cells near the sealed Goal 0 (outside the wall) must reassign to Goal 1 or Goal 2
            Assert.That(field.TrySampleGoalIndex(new float3(6.5f, 0.5f, 6.5f), out var reroutedOwner), Is.True);
            Assert.That(reroutedOwner, Is.Not.EqualTo(0));
            Assert.That(field.TrySampleDirection(new float3(6.5f, 0.5f, 6.5f), out var dir), Is.True);
            Assert.That(math.lengthsq(dir), Is.GreaterThan(0.5f));

            // Goal placed inside a solid wall cell snaps to nearest passable neighbor
            field.SetGoal(new float3(5.5f, 0.5f, 6.5f));
            field.Rebuild();
            Assert.That(
                field.CoveredVoxelCount,
                Is.GreaterThan(0),
                "Goal inside wall should snap to nearest passable cell"
            );

            // Empty goal list clears field to unreachable
            field.SetGoals(ReadOnlySpan<float3>.Empty);
            field.Rebuild();
            Assert.That(field.CoveredVoxelCount, Is.EqualTo(0));
        }

        [Test]
        public void SurfaceFlowField_EdgeCases_TraversesCeilingAndRespectsAngleLimit()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Solid floor (y=0), vertical wall (x=10, y=1..8), and solid ceiling overhang (x=4..10, y=9)
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(10, 1, 0), new int3(10, 8, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(4, 9, 0), new int3(10, 9, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            // 1. Angle limit too strict (30 deg) blocks 45-degree corner normal transition from floor to wall
            var strictProfile = AgentProfile.Surface(radius: 0.2f, maxSurfaceAngleDeltaDegrees: 30f);
            using var strictField = new FlowFieldWorld(volume, in strictProfile);
            var ceilingGoal = volume.Origin + (new float3(5, 8, 7) + 0.5f) * volume.VoxelSize;
            strictField.SetGoal(ceilingGoal);
            strictField.Rebuild();

            var floorStart = volume.Origin + (new float3(7, 1, 7) + 0.5f) * volume.VoxelSize;
            Assert.That(
                strictField.TrySampleCost(floorStart, out _),
                Is.False,
                "30-degree surface angle limit must block 45-degree floor-to-wall corner transition"
            );

            // 2. Angle limit 100 deg traverses floor -> vertical wall -> underside of ceiling
            var climbProfile = AgentProfile.Surface(radius: 0.2f, maxSurfaceAngleDeltaDegrees: 100f);
            using var climbField = new FlowFieldWorld(volume, in climbProfile);
            climbField.SetGoal(ceilingGoal);
            climbField.Rebuild();

            Assert.That(climbField.TrySampleSurfaceNormal(ceilingGoal, out var ceilingNormal), Is.True);
            Assert.That(ceilingNormal.y, Is.LessThan(-0.7f), "Ceiling goal voxel should have downward surface normal");

            var pos = floorStart;
            var sawWall = false;
            var reachedCeiling = false;
            for (var step = 0; step < 90; step++)
            {
                if (math.distance(pos, ceilingGoal) < 0.75f)
                {
                    reachedCeiling = true;
                    break;
                }

                Assert.That(climbField.TrySampleDirection(pos, out var dir, interpolate: false), Is.True);
                Assert.That(climbField.TrySampleSurfaceNormal(pos, out var n), Is.True);
                if (n.x < -0.5f && pos.y > 1.25f && pos.y < 4.0f)
                {
                    sawWall = true;
                }

                pos += dir * 0.45f;
            }

            Assert.That(sawWall, Is.True, "Surface agent should climb vertical wall");
            Assert.That(reachedCeiling, Is.True, "Surface agent should wrap onto ceiling underside and reach goal");
        }

        [Test]
        public void SurfaceCrowdSimulation_StaysOnSurfaceManifoldAndSeparatesAcrossWalls()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(6, 1, 5), new int3(9, 5, 10), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Surface(radius: 0.2f, maxSurfaceAngleDeltaDegrees: 100f);
            var settings = FlowFieldSettings.Default.WithSeparation(cellSize: 1.5f, radius: 0.6f, weight: 1.2f);
            using var field = new FlowFieldWorld(volume, in profile, settings);

            var roofGoal = volume.Origin + (new float3(7, 6, 7) + 0.5f) * volume.VoxelSize;
            field.SetGoal(roofGoal);
            field.Rebuild();

            using var crowd = new FlowFieldCrowdSimulation(settings);
            for (var i = 0; i < 12; i++)
            {
                var z = 2.75f + (i % 4) * 0.6f;
                var x = 1.75f + (i / 4) * 0.6f;
                crowd.AddAgent(new float3(x, 0.75f, z), maxSpeed: 3.5f, radius: 0.2f, stoppingDistance: 0.5f);
            }

            for (var step = 0; step < 220; step++)
            {
                crowd.Step(field, 0.05f);
            }

            var positions = crowd.Positions;
            var normals = crowd.SurfaceNormals;
            var reachedRoofCount = 0;
            for (var i = 0; i < positions.Length; i++)
            {
                Assert.That(math.all(math.isfinite(positions[i])), Is.True);
                Assert.That(math.lengthsq(normals[i]), Is.GreaterThan(0.5f));
                if (
                    positions[i].y >= 3.0f
                    && positions[i].x >= 3.0f
                    && positions[i].x <= 5.0f
                    && math.distance(positions[i], roofGoal) < 2.0f
                )
                {
                    reachedRoofCount++;
                }
            }

            Assert.That(
                reachedRoofCount,
                Is.EqualTo(12),
                "All 12 surface crowd agents should wrap around the 90-degree roof edge and reach the rooftop"
            );
        }

        [Test]
        public void AirFlowField_BoundaryConditions_ClearancePreferenceVerticalCostAndGridEdges()
        {
            // 1. PreferredWallClearance chooses wide corridor over narrow 1-voxel slit
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Wall across x = 7 with a narrow 1-voxel slit at z = 3 and a wide 5-voxel gap at z = 10..14
            volume.SetStaticBox(new int3(7, 0, 0), new int3(7, 15, 2), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(7, 0, 4), new int3(7, 15, 9), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(7, 0, 15), new int3(7, 15, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var clearanceProfile = AgentProfile.Air(
                radius: 0.2f,
                preferredWallClearance: 1.5f,
                verticalCostMultiplier: 1.0f
            );
            using var clearanceField = new FlowFieldWorld(volume, in clearanceProfile);
            // Goal equidistant in Z between slit (z=3) and wide gap (z=12), slightly biased toward wide gap check
            var goal = volume.Origin + (new float3(12, 8, 7) + 0.5f) * volume.VoxelSize;
            clearanceField.SetGoal(goal);
            clearanceField.Rebuild();

            // Narrow slit voxel (7, 8, 3) has higher cell cost than wide gap center (7, 8, 12)
            Assert.That(
                clearanceField.GetCellCost(new int3(7, 8, 3)),
                Is.GreaterThan(clearanceField.GetCellCost(new int3(7, 8, 12))),
                "Narrow gap should incur higher clearance penalty than wide corridor"
            );

            // 2. VerticalCostMultiplier increases cost of vertical paths
            var lowVert = AgentProfile.Air(radius: 0.2f, verticalCostMultiplier: 0.5f);
            var highVert = AgentProfile.Air(radius: 0.2f, verticalCostMultiplier: 3.0f);
            using var fieldLowVert = new FlowFieldWorld(float3.zero, new int3(10, 10, 10), 1.0f, in lowVert);
            using var fieldHighVert = new FlowFieldWorld(float3.zero, new int3(10, 10, 10), 1.0f, in highVert);
            var edgeGoal = new float3(9.5f, 9.5f, 9.5f); // Grid corner max boundary
            fieldLowVert.SetGoal(edgeGoal);
            fieldHighVert.SetGoal(edgeGoal);
            fieldLowVert.Rebuild();
            fieldHighVert.Rebuild();

            var edgeStart = new float3(0.5f, 0.5f, 0.5f); // Grid corner min boundary
            Assert.That(fieldLowVert.TrySampleCost(edgeStart, out var lowCost), Is.True);
            Assert.That(fieldHighVert.TrySampleCost(edgeStart, out var highCost), Is.True);
            Assert.That(highCost, Is.GreaterThan(lowCost));
            Assert.That(fieldHighVert.TrySampleDirection(edgeStart, out var cornerDir), Is.True);
            Assert.That(math.lengthsq(cornerDir), Is.GreaterThan(0.5f));

            // 3. 3D diagonal corner-cutting prevention: block axis-adjacent cells around (5,5,5)
            using var diagField = new FlowFieldWorld(float3.zero, new int3(10, 10, 10), 1.0f, in lowVert);
            diagField.SetGoal(new float3(6.5f, 6.5f, 6.5f));
            diagField.SetCellCost(new int3(6, 5, 5), FlowFieldConstants.ImpassableCost);
            diagField.SetCellCost(new int3(5, 6, 5), FlowFieldConstants.ImpassableCost);
            diagField.SetCellCost(new int3(5, 5, 6), FlowFieldConstants.ImpassableCost);
            diagField.Rebuild();

            Assert.That(
                diagField.TrySampleDirection(new float3(5.5f, 5.5f, 5.5f), out var blockedDiagDir, interpolate: false),
                Is.True
            );
            // Must not cut diagonally directly into (6,6,6)
            Assert.That(math.dot(blockedDiagDir, math.normalize(new float3(1f, 1f, 1f))), Is.LessThan(0.95f));
        }

        [Test]
        public void RecoveryFromImpassableCell_TrySampleEscapeDirectionAndCrowdStep_EscapesWallsAndOutOfBounds()
        {
            var profile = AgentProfile.Ground(radius: 0.4f, height: 1.8f);
            var settings = FlowFieldSettings.Default.WithSeparation(cellSize: 2.0f, radius: 0.8f, weight: 1.5f);
            using var field = new FlowFieldWorld(float3.zero, new int3(20, 1, 20), 1.0f, in profile, settings);

            // Thick wall block at x=8..10, z=6..13
            field.SetCostBox(new int3(8, 0, 6), new int3(10, 0, 13), FlowFieldConstants.ImpassableCost);
            var goal = new float3(16.5f, 0f, 10.5f);
            field.SetGoal(goal);
            field.Rebuild();

            // 1. Agent inside impassable wall gets valid escape direction
            var insideWallPos = new float3(9.5f, 0f, 9.5f);
            Assert.That(field.AsReadOnly().IsPassable(insideWallPos), Is.False);
            Assert.That(field.AsReadOnly().TrySampleEscapeDirection(insideWallPos, out var wallEscape), Is.True);
            Assert.That(math.lengthsq(wallEscape), Is.GreaterThan(0.5f));

            // 2. Agent outside grid bounds gets valid escape direction back into bounds
            var outOfBoundsPos = new float3(-1.5f, 0f, 10.5f);
            Assert.That(field.AsReadOnly().TrySampleEscapeDirection(outOfBoundsPos, out var oobEscape), Is.True);
            Assert.That(oobEscape.x, Is.GreaterThan(0.5f));

            // 3. Completely sealed region beyond maxSearchRadius returns false cleanly
            using var sealedField = new FlowFieldWorld(float3.zero, new int3(12, 1, 12), 1.0f, in profile);
            sealedField.SetCostBox(new int3(0, 0, 0), new int3(11, 0, 11), FlowFieldConstants.ImpassableCost);
            sealedField.SetCellCost(new int3(11, 0, 11), FlowFieldConstants.BaseCost);
            sealedField.SetGoal(new float3(11.5f, 0f, 11.5f));
            sealedField.Rebuild();
            Assert.That(
                sealedField
                    .AsReadOnly()
                    .TrySampleEscapeDirection(new float3(2.5f, 0f, 2.5f), out var noEscape, maxSearchRadius: 3),
                Is.False
            );
            Assert.That(noEscape, Is.EqualTo(float3.zero));

            // 4. Crowd simulation recovers agents forcibly placed inside wall
            using var crowd = new FlowFieldCrowdSimulation(settings);
            crowd.AddAgent(insideWallPos, maxSpeed: 6f, radius: 0.4f);
            crowd.AddAgent(new float3(8.5f, 0f, 10.5f), maxSpeed: 6f, radius: 0.4f);

            for (var f = 0; f < 80; f++)
            {
                crowd.Step(field, 0.05f);
            }

            var positions = crowd.Positions;
            for (var i = 0; i < positions.Length; i++)
            {
                Assert.That(
                    field.AsReadOnly().IsPassable(positions[i]),
                    Is.True,
                    "Agent should escape impassable wall"
                );
                Assert.That(math.distance(positions[i], goal), Is.LessThan(4.0f), "Escaped agent should reach goal");
            }
        }

        [Test]
        public void GroundFlowField_AsymmetricStepAndDropHeight_AllowsDropBlocksHighClimb()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Low plateau x=0..7 at y=0, high plateau x=8..15 at y=2 (1.0m step difference)
            volume.SetStaticBox(new int3(0, 0, 0), new int3(7, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(8, 0, 0), new int3(15, 2, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            // MaxStepHeight=0.6m (1 voxel), MaxDropHeight=1.6m (3 voxels) -> 2-voxel cliff is one-way drop
            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f, maxStepHeight: 0.6f, maxDropHeight: 1.6f);
            using var field = new FlowFieldWorld(volume, in profile);

            var lowGoal = volume.Origin + (new float3(3, 1, 7) + 0.5f) * volume.VoxelSize;
            var highStart = volume.Origin + (new float3(12, 3, 7) + 0.5f) * volume.VoxelSize;
            field.SetGoal(lowGoal);
            field.Rebuild();
            Assert.That(
                field.TrySampleCost(highStart, out _),
                Is.True,
                "Agent should be able to drop down 2-voxel cliff"
            );

            // Reverse direction: goal on high plateau, agent on low plateau -> cannot climb 2-voxel cliff
            field.SetGoal(highStart);
            field.Rebuild();
            Assert.That(
                field.TrySampleCost(lowGoal, out _),
                Is.False,
                "Agent must not climb cliff exceeding MaxStepHeight"
            );
        }

        [Test]
        public void CrowdSimulation_DynamicCapacityResizeAndSwapBackAndZeroDt_RemainsConsistent()
        {
            var profile = AgentProfile.Ground();
            var settings = FlowFieldSettings.Default.WithInitialAgentCapacity(16);
            using var field = new FlowFieldWorld(float3.zero, new int3(20, 1, 20), 1.0f, in profile, settings);
            field.SetGoal(new float3(18.5f, 0f, 10.5f));
            field.Rebuild();

            using var crowd = new FlowFieldCrowdSimulation(settings);
            Assert.That(crowd.Capacity, Is.EqualTo(16));

            var expectedPositions = new List<float3>(40);
            for (var i = 0; i < 40; i++)
            {
                var pos = new float3(2.5f + (i % 5) * 0.8f, 0f, 6.5f + (i / 5) * 0.8f);
                crowd.AddAgent(pos);
                expectedPositions.Add(pos);
            }

            Assert.That(crowd.Count, Is.EqualTo(40));
            Assert.That(crowd.Capacity, Is.GreaterThanOrEqualTo(40));

            // Remove middle agents via swap-back and verify surviving coordinate set matches exactly
            for (var i = 0; i < 10; i++)
            {
                crowd.RemoveAgentSwapBack(5);
                var last = expectedPositions.Count - 1;
                expectedPositions[5] = expectedPositions[last];
                expectedPositions.RemoveAt(last);
            }

            Assert.That(crowd.Count, Is.EqualTo(30));
            var survivingBeforeStep = crowd.Positions;
            var actualSet = new HashSet<float3>();
            for (var i = 0; i < survivingBeforeStep.Length; i++)
            {
                actualSet.Add(survivingBeforeStep[i]);
            }

            Assert.That(actualSet.Count, Is.EqualTo(expectedPositions.Count));
            for (var i = 0; i < expectedPositions.Count; i++)
            {
                Assert.That(
                    actualSet.Contains(expectedPositions[i]),
                    Is.True,
                    $"Surviving agent position {expectedPositions[i]} missing after RemoveAgentSwapBack"
                );
            }

            // Zero and NaN deltaTime must remain finite
            crowd.Step(field, 0f);
            crowd.Step(field, float.NaN);
            crowd.Step(field, 0.05f);

            var positions = crowd.Positions;
            for (var i = 0; i < positions.Length; i++)
            {
                Assert.That(math.all(math.isfinite(positions[i])), Is.True);
            }
        }

        [Test]
        public void DialIntegrationField_HighVerticalCostExceedingLegacyBucketRange_ReachesGoalWithoutCorruption()
        {
            // VerticalCostMultiplier = 5.0 with cellCost = 70 produces 3D diagonal step cost = 70 * 17 * 5 = 5950 (> old 4352)
            var profile = AgentProfile.Air(radius: 0.2f, verticalCostMultiplier: 5.0f);
            using var field = new FlowFieldWorld(float3.zero, new int3(12, 8, 12), 1.0f, in profile);

            // Set elevated traversal cost across the grid so vertical steps exceed the old 4352 bucket range
            field.SetCostBox(new int3(0, 0, 0), new int3(11, 7, 11), 70);
            // Also include an ultra-high cost band (200 * 17 * 5 = 17000) to verify bucket clamping stays valid
            field.SetCostBox(new int3(5, 0, 0), new int3(5, 7, 5), 200);

            var goal = new float3(10.5f, 6.5f, 10.5f);
            field.SetGoal(goal);
            field.Rebuild();

            var start = new float3(1.5f, 1.5f, 1.5f);
            Assert.That(field.TrySampleCost(start, out var startCost), Is.True);
            Assert.That(startCost, Is.GreaterThan(4352u));

            var pos = start;
            var reached = false;
            for (var step = 0; step < 80; step++)
            {
                if (math.distance(pos, goal) < 1.2f)
                {
                    reached = true;
                    break;
                }

                Assert.That(field.TrySampleDirection(pos, out var dir, interpolate: false), Is.True);
                Assert.That(math.lengthsq(dir), Is.GreaterThan(0.5f));
                pos += dir * 0.7f;
            }

            Assert.That(
                reached,
                Is.True,
                "High-cost Air FlowField exceeding legacy 4352 bucket range must still guide agent cleanly to goal"
            );
        }

        [Test]
        public void GroundFlowField_3DTwoStoryFloorSlabs_DoesNotWarpBetweenFloors()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // 1st floor slab at y=0 (walkable air at y=1..2)
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            // Complete 2nd floor solid slab at y=3 (walkable air at y=4..6) with no staircase or opening
            volume.SetStaticBox(new int3(0, 3, 0), new int3(15, 3, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            // Even with large maxDropHeight / maxStepHeight (2.5m = 5 voxels > 3-voxel floor separation),
            // solid floor slab at y=3 must block vertical warping between stories.
            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f, maxStepHeight: 2.5f, maxDropHeight: 2.5f);
            using var field = new FlowFieldWorld(volume, in profile);

            var floor1Goal = volume.Origin + (new float3(8, 1, 8) + 0.5f) * volume.VoxelSize;
            var floor1Other = volume.Origin + (new float3(2, 1, 8) + 0.5f) * volume.VoxelSize;
            var floor2Pos = volume.Origin + (new float3(8, 4, 8) + 0.5f) * volume.VoxelSize;

            field.SetGoal(floor1Goal);
            field.Rebuild();

            Assert.That(field.TrySampleCost(floor1Other, out _), Is.True, "Same-floor cell on 1F must be reachable");
            Assert.That(
                field.TrySampleCost(floor2Pos, out _),
                Is.False,
                "2F cell separated by solid floor slab must not warp down to 1F goal"
            );
        }

        [Test]
        public void EntitiesFlowFieldCrowdSystem_DeactivatingAllGoalsClearsOldGoal_AndDisposedWorldDoesNotThrow()
        {
            var profile = AgentProfile.Ground();
            var field = new FlowFieldWorld(float3.zero, new int3(16, 1, 16), 1.0f, in profile);
            using var crowd = new FlowFieldCrowdSimulation(FlowFieldSettings.Default);
            using var ecsWorld = new World("FlowFieldGoalDeactivationAndDisposeWorld");

            var worldId = FlowFieldWorldRegistry.Register(field, crowd);
            try
            {
                var em = ecsWorld.EntityManager;
                var singletonEntity = em.CreateEntity(typeof(FlowFieldWorldRef));
                em.SetComponentData(singletonEntity, FlowFieldWorldRef.Create(worldId, integrateTransform: true));

                var goalEntity = em.CreateEntity(typeof(LocalTransform), typeof(FlowFieldGoal));
                em.SetComponentData(goalEntity, LocalTransform.FromPosition(new float3(12.5f, 0f, 8.5f)));
                em.SetComponentData(goalEntity, new FlowFieldGoal { Active = 1 });

                var agentEntity = em.CreateEntity(
                    typeof(LocalTransform),
                    typeof(FlowFieldAgent),
                    typeof(FlowFieldVelocity)
                );
                em.SetComponentData(agentEntity, LocalTransform.FromPosition(new float3(2.5f, 0f, 8.5f)));
                em.SetComponentData(agentEntity, FlowFieldAgent.CreateDefault(maxSpeed: 5f, radius: 0.4f));

                var systemHandle = ecsWorld.GetOrCreateSystem<FlowFieldCrowdSystem>();

                // 1. Active goal populates FlowFieldWorld
                ecsWorld.SetTime(new Unity.Core.TimeData(0.05, 0.05f));
                systemHandle.Update(ecsWorld.Unmanaged);
                Assert.That(field.GoalCount, Is.EqualTo(1));
                Assert.That(field.CoveredVoxelCount, Is.GreaterThan(0));

                // 2. Setting all FlowFieldGoal.Active = 0 clears old goals
                em.SetComponentData(goalEntity, new FlowFieldGoal { Active = 0 });
                ecsWorld.SetTime(new Unity.Core.TimeData(0.10, 0.05f));
                systemHandle.Update(ecsWorld.Unmanaged);
                Assert.That(field.GoalCount, Is.EqualTo(0), "Deactivating all FlowFieldGoal entities must clear goals");
                Assert.That(field.CoveredVoxelCount, Is.EqualTo(0));

                // 3. Disposing FlowFieldWorld before next ECS update must not throw ObjectDisposedException
                field.Dispose();
                ecsWorld.SetTime(new Unity.Core.TimeData(0.15, 0.05f));
                Assert.DoesNotThrow(() => systemHandle.Update(ecsWorld.Unmanaged));
            }
            finally
            {
                FlowFieldWorldRegistry.Unregister(worldId);
                field.Dispose();
            }
        }

        [Test]
        public void FlowFieldWorldAndCrowd_InvalidNaNAndOutOfRangeAccessors_ThrowExpectedExceptions()
        {
            var profile = AgentProfile.Ground();
            using var field = new FlowFieldWorld(float3.zero, new int3(10, 1, 10), 1.0f, in profile);
            using var crowd = new FlowFieldCrowdSimulation(FlowFieldSettings.Default);

            Assert.Throws<ArgumentException>(() => field.SetGoal(new float3(float.NaN, 0f, 0f)));
            Assert.Throws<ArgumentException>(() => field.SetGoal(new float3(0f, float.PositiveInfinity, 0f)));
            Assert.Throws<ArgumentException>(() => crowd.AddAgent(new float3(float.NaN, 0f, 0f)));
            Assert.Throws<ArgumentException>(() => crowd.AddAgent(new float3(0f, 0f, float.NegativeInfinity)));

            var idx = crowd.AddAgent(new float3(2.5f, 0f, 2.5f));
            Assert.That(idx, Is.EqualTo(0));
            Assert.Throws<ArgumentException>(() => crowd.SetPosition(0, new float3(float.NaN, 0f, 0f)));

            Assert.Throws<ArgumentOutOfRangeException>(() => crowd.GetPosition(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => crowd.GetPosition(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => crowd.SetPosition(-1, float3.zero));
            Assert.Throws<ArgumentOutOfRangeException>(() => crowd.SetPosition(1, float3.zero));
            Assert.Throws<ArgumentOutOfRangeException>(() => crowd.GetVelocity(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => crowd.GetVelocity(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => crowd.RemoveAgentSwapBack(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => crowd.RemoveAgentSwapBack(1));
        }

        [Test]
        public void GroundCrowd_TwoVoxelDropCliff_DropsAndAllAgentsReachGoal()
        {
            const float voxelSize = 0.75f;
            using var volume = new VoxelVolumeData(voxelSize, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Lower floor solid at y=0 (walkable air at y=1), upper terrace solid at y=0..2 for x=0..6 (walkable air at y=3).
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 11), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(0, 1, 0), new int3(6, 2, 11), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(
                radius: 0.35f,
                height: 1.6f,
                maxSlopeAngleDegrees: 45f,
                maxStepHeight: 0.8f,
                maxDropHeight: 2.0f
            );
            using var field = new FlowFieldWorld(volume, in profile);
            var settings = FlowFieldSettings.Default.WithSeparation(1.8f, 0.85f, 1.2f);
            using var crowd = new FlowFieldCrowdSimulation(settings);

            var goal = volume.Origin + (new float3(12, 1, 5) + 0.5f) * voxelSize;
            field.SetGoal(goal);
            field.Rebuild();

            var startCells = new[] { new int3(3, 3, 4), new int3(3, 3, 5), new int3(3, 3, 6), new int3(4, 3, 5) };
            for (var i = 0; i < startCells.Length; i++)
            {
                var pos = volume.Origin + (new float3(startCells[i]) + 0.5f) * voxelSize;
                crowd.AddAgent(pos, maxSpeed: 6.2f, radius: 0.42f, stoppingDistance: 0.5f);
            }

            const float dt = 0.05f;
            const int maxSteps = 160;
            for (var step = 0; step < maxSteps; step++)
            {
                crowd.Step(field, dt);
            }

            var positions = crowd.Positions;
            for (var i = 0; i < positions.Length; i++)
            {
                Assert.That(
                    math.distance(positions[i], goal),
                    Is.LessThan(1.8f),
                    $"Agent {i} failed to drop off 2-voxel cliff and reach lower goal. Final pos={positions[i]}"
                );
            }
        }

        [Test]
        public void GroundCrowd_OneVoxelStairs_ClimbAndDescendAllOffsetsAndStepSizes()
        {
            const float voxelSize = 0.75f;
            using var volume = new VoxelVolumeData(voxelSize, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 9), VoxelOccupancy.SolidStatic);
            for (var stepIdx = 0; stepIdx < 4; stepIdx++)
            {
                var xStart = 5 + stepIdx;
                volume.SetStaticBox(new int3(xStart, 1, 2), new int3(15, 1 + stepIdx, 7), VoxelOccupancy.SolidStatic);
            }

            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(
                radius: 0.35f,
                height: 1.6f,
                maxSlopeAngleDegrees: 45f,
                maxStepHeight: 0.8f,
                maxDropHeight: 2.0f
            );
            using var field = new FlowFieldWorld(volume, in profile);

            var stepSizes = new[] { 0.016f, 0.033f, 0.05f };
            var offsets = new[]
            {
                new float3(0.5f, 0.5f, 0.5f),
                new float3(0.2f, 0.5f, 0.25f),
                new float3(0.8f, 0.5f, 0.75f),
            };

            var bottomGoal = volume.Origin + (new float3(2, 1, 4) + 0.5f) * voxelSize;
            var topGoal = volume.Origin + (new float3(12, 5, 4) + 0.5f) * voxelSize;

            for (var s = 0; s < stepSizes.Length; s++)
            {
                var dt = stepSizes[s];
                var maxSteps = (int)math.ceil(8.0f / dt);

                // Climb up
                field.SetGoal(topGoal);
                field.Rebuild();
                using (var climbCrowd = new FlowFieldCrowdSimulation(FlowFieldSettings.Default))
                {
                    for (var o = 0; o < offsets.Length; o++)
                    {
                        var startPos = volume.Origin + (new float3(2, 1, 3 + o) + offsets[o]) * voxelSize;
                        climbCrowd.AddAgent(startPos, maxSpeed: 6.2f, radius: 0.35f, stoppingDistance: 0.5f);
                    }

                    for (var step = 0; step < maxSteps; step++)
                    {
                        climbCrowd.Step(field, dt);
                    }

                    for (var i = 0; i < climbCrowd.Count; i++)
                    {
                        Assert.That(
                            math.distance(climbCrowd.GetPosition(i), topGoal),
                            Is.LessThan(2.0f),
                            $"Climb failed for dt={dt}, agent={i}, pos={climbCrowd.GetPosition(i)}"
                        );
                    }
                }

                // Descend down
                field.SetGoal(bottomGoal);
                field.Rebuild();
                using (var descendCrowd = new FlowFieldCrowdSimulation(FlowFieldSettings.Default))
                {
                    for (var o = 0; o < offsets.Length; o++)
                    {
                        var startPos = volume.Origin + (new float3(12, 5, 3 + o) + offsets[o]) * voxelSize;
                        descendCrowd.AddAgent(startPos, maxSpeed: 6.2f, radius: 0.35f, stoppingDistance: 0.5f);
                    }

                    for (var step = 0; step < maxSteps; step++)
                    {
                        descendCrowd.Step(field, dt);
                    }

                    for (var i = 0; i < descendCrowd.Count; i++)
                    {
                        Assert.That(
                            math.distance(descendCrowd.GetPosition(i), bottomGoal),
                            Is.LessThan(2.0f),
                            $"Descend failed for dt={dt}, agent={i}, pos={descendCrowd.GetPosition(i)}"
                        );
                    }
                }
            }
        }

        [Test]
        public void GroundCrowd_DiagonalEntryWithSeparation_MakesContinuousProgressToGoal()
        {
            const float voxelSize = 0.75f;
            using var volume = new VoxelVolumeData(voxelSize, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            for (var stepIdx = 0; stepIdx < 3; stepIdx++)
            {
                volume.SetStaticBox(
                    new int3(6 + stepIdx, 1, 0),
                    new int3(15, 1 + stepIdx, 15),
                    VoxelOccupancy.SolidStatic
                );
            }

            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(
                radius: 0.35f,
                height: 1.6f,
                maxSlopeAngleDegrees: 45f,
                maxStepHeight: 0.8f,
                maxDropHeight: 2.0f
            );
            using var field = new FlowFieldWorld(volume, in profile);
            var settings = FlowFieldSettings.Default.WithSeparation(1.8f, 0.85f, 1.2f);
            using var crowd = new FlowFieldCrowdSimulation(settings);

            var goal = volume.Origin + (new float3(13, 4, 13) + 0.5f) * voxelSize;
            field.SetGoal(goal);
            field.Rebuild();

            for (var z = 2; z <= 4; z++)
            {
                for (var x = 2; x <= 3; x++)
                {
                    var pos = volume.Origin + (new float3(x, 1, z) + 0.5f) * voxelSize;
                    crowd.AddAgent(pos, maxSpeed: 6.2f, radius: 0.42f, stoppingDistance: 0.6f);
                }
            }

            const float dt = 0.04f;
            const int windowSteps = 20;
            var prevAvgDist = ComputeAverageDistance(crowd, goal);
            var stalledWindows = 0;

            for (var step = 1; step <= 220; step++)
            {
                crowd.Step(field, dt);
                if (step % windowSteps == 0)
                {
                    var avgDist = ComputeAverageDistance(crowd, goal);
                    if (avgDist > 2.2f && prevAvgDist - avgDist < 0.25f)
                    {
                        stalledWindows++;
                    }

                    prevAvgDist = avgDist;
                }
            }

            Assert.That(stalledWindows, Is.EqualTo(0), "Diagonal climb with separation must not stall.");
            for (var i = 0; i < crowd.Count; i++)
            {
                Assert.That(
                    math.distance(crowd.GetPosition(i), goal),
                    Is.LessThan(2.2f),
                    $"Agent {i} did not reach diagonal upper goal. pos={crowd.GetPosition(i)}"
                );
            }
        }

        [Test]
        public void FlowFieldWorld_SetGoalOrNearestReachable_UnreachableIslandAndSolidTargetResolveNearestAndArrive()
        {
            const float voxelSize = 0.75f;
            using var volume = new VoxelVolumeData(voxelSize, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Left island: x=1..5, z=1..7, y=0 solid (walkable y=1)
            volume.SetStaticBox(new int3(1, 0, 1), new int3(5, 0, 7), VoxelOccupancy.SolidStatic);
            // Solid pillar on left island edge at x=5, z=4, y=1..3
            volume.SetStaticBox(new int3(5, 1, 4), new int3(5, 3, 4), VoxelOccupancy.SolidStatic);
            // Disconnected right island across chasm (x=6..9 empty): x=10..14, z=1..7
            volume.SetStaticBox(new int3(10, 0, 1), new int3(14, 0, 7), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(
                radius: 0.35f,
                height: 1.6f,
                maxSlopeAngleDegrees: 45f,
                maxStepHeight: 0.8f,
                maxDropHeight: 2.0f
            );
            using var field = new FlowFieldWorld(volume, in profile);
            using var crowd = new FlowFieldCrowdSimulation(FlowFieldSettings.Default);

            var startPos = volume.Origin + (new float3(2, 1, 2) + 0.5f) * voxelSize;
            crowd.AddAgent(startPos, maxSpeed: 6.0f, radius: 0.35f, stoppingDistance: 0.4f);

            // 1. Disconnected island goal -> resolves to Euclidean nearest reachable cell on left island (5, 1, 6)
            var remoteGoal = volume.Origin + (new float3(12, 1, 6) + 0.5f) * voxelSize;
            var expectedNearest = volume.Origin + (new float3(5, 1, 6) + 0.5f) * voxelSize;
            var res = field.SetGoalOrNearestReachable(remoteGoal, new[] { startPos });

            Assert.That(res.Kind, Is.EqualTo(FlowFieldGoalResolutionKind.NearestReachable));
            Assert.That(res.ResolvedGoalCount, Is.EqualTo(1));
            Assert.That(math.distance(res.PrimaryResolvedGoal, expectedNearest), Is.LessThan(0.01f));

            for (var step = 0; step < 120; step++)
            {
                crowd.Step(field, 0.05f);
            }

            Assert.That(math.distance(crowd.GetPosition(0), expectedNearest), Is.LessThan(1.0f));

            // 2. Goal inside solid pillar (blocked) with zero snap radius -> resolves to nearest reachable cell
            var insideSolidGoal = volume.Origin + (new float3(5, 2, 4) + 0.5f) * voxelSize;
            var solidRes = field.SetGoalOrNearestReachable(
                insideSolidGoal,
                new[] { crowd.GetPosition(0) },
                exactSnapHorizontalRadius: 0,
                exactSnapVerticalRadius: 0
            );
            Assert.That(solidRes.Kind, Is.EqualTo(FlowFieldGoalResolutionKind.NearestReachable));
            Assert.That(field.AsReadOnly().IsPassable(solidRes.PrimaryResolvedGoal), Is.True);

            var outsideGoal = volume.Origin + (new float3(40, 1, 6) + 0.5f) * voxelSize;
            var outsideRes = field.SetGoalOrNearestReachable(outsideGoal, new[] { startPos });
            Assert.That(outsideRes.Kind, Is.EqualTo(FlowFieldGoalResolutionKind.NearestReachable));
            Assert.That(math.distance(outsideRes.PrimaryResolvedGoal, expectedNearest), Is.LessThan(0.01f));
        }

        [Test]
        public void FlowFieldWorld_SetGoalOrNearestReachable_MultipleComponentsResolvePerComponentGoals()
        {
            const float voxelSize = 0.75f;
            using var volume = new VoxelVolumeData(voxelSize, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Island A: x=1..4, z=2..6
            volume.SetStaticBox(new int3(1, 0, 2), new int3(4, 0, 6), VoxelOccupancy.SolidStatic);
            // Island B: x=11..14, z=2..6
            volume.SetStaticBox(new int3(11, 0, 2), new int3(14, 0, 6), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(radius: 0.35f, height: 1.6f);
            using var field = new FlowFieldWorld(volume, in profile);
            using var crowd = new FlowFieldCrowdSimulation(FlowFieldSettings.Default);

            var startA = volume.Origin + (new float3(1, 1, 4) + 0.5f) * voxelSize;
            var startB = volume.Origin + (new float3(14, 1, 4) + 0.5f) * voxelSize;
            crowd.AddAgent(startA, maxSpeed: 6.0f, radius: 0.35f, stoppingDistance: 0.3f);
            crowd.AddAgent(startB, maxSpeed: 6.0f, radius: 0.35f, stoppingDistance: 0.3f);

            // Chasm midpoint unreachable from both islands
            var chasmGoal = volume.Origin + (new float3(7, 1, 4) + 0.5f) * voxelSize;
            var expectedA = volume.Origin + (new float3(4, 1, 4) + 0.5f) * voxelSize;
            var expectedB = volume.Origin + (new float3(11, 1, 4) + 0.5f) * voxelSize;

            var res = field.SetGoalOrNearestReachable(chasmGoal, new[] { startA, startB });
            Assert.That(res.Kind, Is.EqualTo(FlowFieldGoalResolutionKind.NearestReachable));
            Assert.That(res.ResolvedGoalCount, Is.EqualTo(2));

            for (var step = 0; step < 100; step++)
            {
                crowd.Step(field, 0.05f);
            }

            Assert.That(math.distance(crowd.GetPosition(0), expectedA), Is.LessThan(0.9f));
            Assert.That(math.distance(crowd.GetPosition(1), expectedB), Is.LessThan(0.9f));
        }

        [Test]
        public void FlowFieldWorld_SetGoalOrNearestReachable_ReachableGoalAndTwoStoryLayerPreservation()
        {
            const float voxelSize = 0.5f;
            using var volume = new VoxelVolumeData(voxelSize, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(0, 4, 0), new int3(15, 4, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f, maxStepHeight: 0.6f, maxDropHeight: 1.0f);
            using var field = new FlowFieldWorld(volume, in profile);

            var floor1Start = volume.Origin + (new float3(2, 1, 8) + 0.5f) * voxelSize;
            var floor1Goal = volume.Origin + (new float3(10, 1, 8) + 0.5f) * voxelSize;
            var floor2Start = volume.Origin + (new float3(2, 5, 8) + 0.5f) * voxelSize;
            var floor2Goal = volume.Origin + (new float3(10, 5, 8) + 0.5f) * voxelSize;

            var res1 = field.SetGoalOrNearestReachable(floor1Goal, new[] { floor1Start });
            Assert.That(res1.Kind, Is.EqualTo(FlowFieldGoalResolutionKind.Exact));
            Assert.That(math.distance(res1.PrimaryResolvedGoal, floor1Goal), Is.LessThan(0.01f));

            var res2 = field.SetGoalOrNearestReachable(floor2Goal, new[] { floor2Start });
            Assert.That(res2.Kind, Is.EqualTo(FlowFieldGoalResolutionKind.Exact));
            Assert.That(math.distance(res2.PrimaryResolvedGoal, floor2Goal), Is.LessThan(0.01f));

            // 1F agent requesting 2F goal must stay on 1F (nearest directly underneath) and never warp to 2F
            var crossLayerRes = field.SetGoalOrNearestReachable(floor2Goal, new[] { floor1Start });
            Assert.That(crossLayerRes.Kind, Is.EqualTo(FlowFieldGoalResolutionKind.NearestReachable));
            Assert.That(math.distance(crossLayerRes.PrimaryResolvedGoal, floor1Goal), Is.LessThan(0.01f));
            Assert.That(math.distance(field.GoalWorld, crossLayerRes.PrimaryResolvedGoal), Is.LessThan(0.001f));
        }

        [Test]
        public void FlowFieldWorld_GroundDiagonalCornerCut_IsSymmetricBetweenIntegrationAndForwardBfs()
        {
            const float voxelSize = 0.5f;
            using var volume = new VoxelVolumeData(voxelSize, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Solid floor at y=0, and a diagonal wall with one open side and one solid pillar at (5,1,4) and (4,1,5)
            // creating a tight corner squeeze where diagonal corner-cutting must be blocked symmetrically.
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(0, 1, 5), new int3(4, 3, 5), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(5, 1, 0), new int3(5, 3, 4), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(5, 1, 6), new int3(5, 3, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(6, 1, 5), new int3(15, 3, 5), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f, maxStepHeight: 0.6f, maxDropHeight: 1.0f);
            using var field = new FlowFieldWorld(volume, in profile);

            // Agent in quadrant (x<=4, z<=4), goal in opposite quadrant (x>=6, z>=6) separated by diagonal pinch at (4,1,4)-(5,1,5)
            var startPos = volume.Origin + (new float3(2, 1, 2) + 0.5f) * voxelSize;
            var goalPos = volume.Origin + (new float3(8, 1, 8) + 0.5f) * voxelSize;

            field.SetGoal(goalPos);
            field.Rebuild();
            Assert.That(
                field.TrySampleCost(startPos, out _),
                Is.False,
                "Reverse Dial integration must reject diagonal corner cut through solid pinch."
            );

            var res = field.SetGoalOrNearestReachable(goalPos, new[] { startPos });
            Assert.That(
                res.Kind,
                Is.EqualTo(FlowFieldGoalResolutionKind.NearestReachable),
                "Forward BFS must also reject diagonal corner cut and resolve within the start quadrant."
            );
            var resolvedCell = field.Bounds.WorldToCell(res.PrimaryResolvedGoal);
            Assert.That(resolvedCell.x, Is.LessThanOrEqualTo(4));
            Assert.That(resolvedCell.z, Is.LessThanOrEqualTo(4));
            Assert.That(math.distance(field.GoalWorld, res.PrimaryResolvedGoal), Is.LessThan(0.001f));
        }

        [Test]
        public void FlowFieldCrowd_Ground3DWallSlideFallback_SlidesAlongWallWithoutStall()
        {
            const float voxelSize = 0.5f;
            using var volume = new VoxelVolumeData(voxelSize, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            // Wall along x=7 from z=0..10 forcing agent to slide along wall then wrap around z=11..15
            volume.SetStaticBox(new int3(7, 1, 0), new int3(7, 3, 10), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f, maxStepHeight: 0.6f, maxDropHeight: 1.0f);
            using var field = new FlowFieldWorld(volume, in profile);
            var goalPos = volume.Origin + (new float3(11, 1, 4) + 0.5f) * voxelSize;
            field.SetGoal(goalPos);
            field.Rebuild();

            var settings = FlowFieldSettings.Default.WithSeparation(cellSize: 1.0f, radius: 0.7f, weight: 1.5f);
            using var crowd = new FlowFieldCrowdSimulation(settings);
            // Place two agents side-by-side right next to the wall so separation pushes one into the wall while sliding
            crowd.AddAgent(volume.Origin + (new float3(6, 1, 4) + 0.5f) * voxelSize, maxSpeed: 3.5f, radius: 0.2f);
            crowd.AddAgent(volume.Origin + (new float3(5, 1, 4) + 0.5f) * voxelSize, maxSpeed: 3.5f, radius: 0.2f);

            for (var step = 0; step < 300; step++)
            {
                crowd.Step(field, 1f / 30f);
            }

            Assert.That(math.distance(crowd.GetPosition(0), goalPos), Is.LessThan(0.8f));
            Assert.That(math.distance(crowd.GetPosition(1), goalPos), Is.LessThan(0.8f));
        }

        [Test]
        public void FlowFieldCrowd_Ground3DTwoStorySeparation_ZeroesVerticalSeparationAndPreservesLayer()
        {
            const float voxelSize = 0.5f;
            using var volume = new VoxelVolumeData(voxelSize, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(0, 4, 0), new int3(15, 4, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f, maxStepHeight: 0.6f, maxDropHeight: 1.0f);
            using var field = new FlowFieldWorld(volume, in profile);
            var floor1Goal = volume.Origin + (new float3(12, 1, 8) + 0.5f) * voxelSize;
            var floor2Goal = volume.Origin + (new float3(12, 5, 8) + 0.5f) * voxelSize;
            field.SetGoals(new[] { floor1Goal, floor2Goal });
            field.Rebuild();

            var settings = FlowFieldSettings.Default.WithSeparation(cellSize: 1.0f, radius: 2.5f, weight: 2.0f);
            using var crowd = new FlowFieldCrowdSimulation(settings);
            var start1 = volume.Origin + (new float3(3, 1, 8) + 0.5f) * voxelSize;
            var start2 = volume.Origin + (new float3(3, 5, 8) + 0.5f) * voxelSize;
            crowd.AddAgent(start1, maxSpeed: 3.0f, radius: 0.2f);
            crowd.AddAgent(start2, maxSpeed: 3.0f, radius: 0.2f);

            for (var step = 0; step < 120; step++)
            {
                crowd.Step(field, 1f / 30f);
                Assert.That(math.abs(crowd.GetPosition(0).y - start1.y), Is.LessThan(0.25f));
                Assert.That(math.abs(crowd.GetPosition(1).y - start2.y), Is.LessThan(0.25f));
            }

            Assert.That(math.distance(crowd.GetPosition(0), floor1Goal), Is.LessThan(0.8f));
            Assert.That(math.distance(crowd.GetPosition(1), floor2Goal), Is.LessThan(0.8f));
        }

        [Test]
        public void FlowFieldWorld_SetGoalOrNearestReachable_SupportsSurfaceAndAirModes()
        {
            const float voxelSize = 0.5f;
            using var volume = new VoxelVolumeData(voxelSize, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            // Two isolated chambers separated by a solid wall at x=7..8 across the entire chunk
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(7, 0, 0), new int3(8, 15, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var leftStart = volume.Origin + (new float3(2, 1, 8) + 0.5f) * voxelSize;
            var leftGoal = volume.Origin + (new float3(5, 1, 8) + 0.5f) * voxelSize;
            var rightGoal = volume.Origin + (new float3(12, 1, 8) + 0.5f) * voxelSize;

            // Surface mode
            var surfaceProfile = AgentProfile.Surface(radius: 0.2f, maxSurfaceAngleDeltaDegrees: 100f);
            using var surfaceField = new FlowFieldWorld(volume, in surfaceProfile);
            var surfaceExact = surfaceField.SetGoalOrNearestReachable(leftGoal, new[] { leftStart });
            Assert.That(surfaceExact.Kind, Is.EqualTo(FlowFieldGoalResolutionKind.Exact));
            Assert.That(math.distance(surfaceField.GoalWorld, surfaceExact.PrimaryResolvedGoal), Is.LessThan(0.001f));

            var surfaceNearest = surfaceField.SetGoalOrNearestReachable(rightGoal, new[] { leftStart });
            Assert.That(surfaceNearest.Kind, Is.EqualTo(FlowFieldGoalResolutionKind.NearestReachable));
            Assert.That(surfaceField.Bounds.WorldToCell(surfaceNearest.PrimaryResolvedGoal).x, Is.EqualTo(6));
            Assert.That(math.distance(surfaceField.GoalWorld, surfaceNearest.PrimaryResolvedGoal), Is.LessThan(0.001f));

            // Air mode
            var airProfile = AgentProfile.Air(radius: 0.2f);
            using var airField = new FlowFieldWorld(volume, in airProfile);
            var airStart = volume.Origin + (new float3(2, 6, 8) + 0.5f) * voxelSize;
            var airLeftGoal = volume.Origin + (new float3(5, 6, 8) + 0.5f) * voxelSize;
            var airRightGoal = volume.Origin + (new float3(12, 6, 8) + 0.5f) * voxelSize;

            var airExact = airField.SetGoalOrNearestReachable(airLeftGoal, new[] { airStart });
            Assert.That(airExact.Kind, Is.EqualTo(FlowFieldGoalResolutionKind.Exact));
            Assert.That(math.distance(airField.GoalWorld, airExact.PrimaryResolvedGoal), Is.LessThan(0.001f));

            var airNearest = airField.SetGoalOrNearestReachable(airRightGoal, new[] { airStart });
            Assert.That(airNearest.Kind, Is.EqualTo(FlowFieldGoalResolutionKind.NearestReachable));
            Assert.That(airField.Bounds.WorldToCell(airNearest.PrimaryResolvedGoal).x, Is.EqualTo(6));
            Assert.That(math.distance(airField.GoalWorld, airNearest.PrimaryResolvedGoal), Is.LessThan(0.001f));
        }

        [Test]
        public void FlowFieldCrowd_StraightCorridor_MaintainsSpacingAndSettlesWithoutOscillation()
        {
            const int agentCount = 12;
            const int columns = 4;
            const float agentRadius = 0.42f;
            const float visualDiameter = agentRadius * 2.0f;
            const float separationRadius = 2.5f;
            const float separationCellSize = 2.6f;
            const float separationWeight = 3.5f;
            const float stoppingDistance = 3.2f;
            const float arrivalDistance = 3.8f;
            const float spawnSpacing = 1.8f;
            const float simStep = 0.05f;
            const int maxTravelSteps = 240;
            const int settleWarmupSteps = 30;
            const int settleMeasureSteps = 30;
            const float minOpenNearestNeighbor = 1.25f;
            const float maxSettledStepDisplacement = 0.025f;
            const float maxSettledCumulativeDisplacement = 0.25f;
            const float baseSpeed = 6.0f;
            const float minSpeedScale = 0.90f;
            const float speedScaleSpan = 0.20f;
            const int speedStride = 5;

            var profile = AgentProfile.Ground(radius: 0.35f, height: 1.6f);
            var settings = FlowFieldSettings
                .Default.WithSeparation(
                    cellSize: separationCellSize,
                    radius: separationRadius,
                    weight: separationWeight
                )
                .WithInitialAgentCapacity(agentCount * 2);

            using var field = new FlowFieldWorld(float3.zero, new int3(48, 1, 16), 1.0f, in profile, settings);
            field.SetCostBox(new int3(0, 0, 0), new int3(47, 0, 3), FlowFieldConstants.ImpassableCost);
            field.SetCostBox(new int3(0, 0, 12), new int3(47, 0, 15), FlowFieldConstants.ImpassableCost);
            var goal = new float3(40.5f, 0f, 8.0f);
            field.SetGoal(goal);
            field.Rebuild();

            using var crowd = new FlowFieldCrowdSimulation(settings);
            const int rows = (agentCount + columns - 1) / columns;
            for (var i = 0; i < agentCount; i++)
            {
                var col = i % columns;
                var row = i / columns;
                var x = 6.5f + (col - (columns - 1) * 0.5f) * spawnSpacing;
                var z = 8.0f + (row - (rows - 1) * 0.5f) * spawnSpacing;
                var speedScale =
                    minSpeedScale + speedScaleSpan * (((i * speedStride) % agentCount) / (float)(agentCount - 1));
                crowd.AddAgent(
                    new float3(x, 0f, z),
                    maxSpeed: baseSpeed * speedScale,
                    radius: agentRadius,
                    stoppingDistance: stoppingDistance
                );
            }

            var sampleSteps = new[] { 20, 40, 60, 80 };
            var sampleCursor = 0;
            var arrivedAll = false;

            for (var step = 1; step <= maxTravelSteps; step++)
            {
                crowd.Step(field, simStep);

                if (sampleCursor < sampleSteps.Length && step == sampleSteps[sampleCursor])
                {
                    sampleCursor++;
                    ComputeMinAndMeanNearest(crowd, out var minPair, out var meanNearest);
                    Assert.That(
                        minPair,
                        Is.GreaterThanOrEqualTo(visualDiameter),
                        $"Corridor step {step} min pair distance fell below diameter."
                    );
                    Assert.That(
                        meanNearest,
                        Is.GreaterThanOrEqualTo(minOpenNearestNeighbor),
                        $"Corridor step {step} mean nearest neighbor distance was too small."
                    );
                }

                var arrivedCount = 0;
                var positions = crowd.Positions;
                for (var i = 0; i < positions.Length; i++)
                {
                    if (math.distance(positions[i], goal) <= arrivalDistance)
                    {
                        arrivedCount++;
                    }
                }

                if (arrivedCount == agentCount)
                {
                    arrivedAll = true;
                    break;
                }
            }

            Assert.That(arrivedAll, Is.True, "All agents must arrive in straight corridor within step budget.");
            Assert.That(sampleCursor, Is.EqualTo(sampleSteps.Length), "All corridor travel samples must execute.");

            for (var s = 0; s < settleWarmupSteps; s++)
            {
                crowd.Step(field, simStep);
            }

            var prevPositions = new float3[agentCount];
            var cumulativeDisp = new float[agentCount];
            var cur = crowd.Positions;
            for (var i = 0; i < agentCount; i++)
            {
                prevPositions[i] = cur[i];
            }

            var maxDisp = 0f;
            for (var s = 0; s < settleMeasureSteps; s++)
            {
                crowd.Step(field, simStep);
                cur = crowd.Positions;
                for (var i = 0; i < agentCount; i++)
                {
                    var d = math.distance(cur[i], prevPositions[i]);
                    maxDisp = math.max(maxDisp, d);
                    cumulativeDisp[i] += d;
                    prevPositions[i] = cur[i];
                }
            }

            var maxCumulativeDisp = 0f;
            for (var i = 0; i < agentCount; i++)
            {
                maxCumulativeDisp = math.max(maxCumulativeDisp, cumulativeDisp[i]);
            }

            ComputeMinAndMeanNearest(crowd, out var settledMinPair, out _);
            Assert.That(settledMinPair, Is.GreaterThanOrEqualTo(visualDiameter), "Settled corridor agents overlapped.");
            Assert.That(
                maxDisp,
                Is.LessThanOrEqualTo(maxSettledStepDisplacement),
                $"Settled corridor agents oscillated (maxStepDisp={maxDisp:F4}m)."
            );
            Assert.That(
                maxCumulativeDisp,
                Is.LessThanOrEqualTo(maxSettledCumulativeDisplacement),
                $"Settled corridor cumulative drift exceeded threshold (maxCumDisp={maxCumulativeDisp:F4}m)."
            );
        }

        [Test]
        public void FlowFieldCrowd_SingleAgent_ReachesStoppingCircleAndStops()
        {
            const float stoppingDistance = 3.2f;
            const float simStep = 0.05f;
            const int maxTravelSteps = 400;
            const int stoppedSteps = 30;
            const float stoppedTolerance = 0.0001f;

            var profile = AgentProfile.Ground(radius: 0.35f, height: 1.6f);
            using var field = new FlowFieldWorld(
                float3.zero,
                new int3(40, 1, 24),
                1.0f,
                in profile,
                FlowFieldSettings.Default
            );
            var goal = new float3(28.5f, 0f, 12.0f);
            field.SetGoal(goal);
            field.Rebuild();

            using var crowd = new FlowFieldCrowdSimulation(FlowFieldSettings.Default);
            crowd.AddAgent(
                new float3(8.5f, 0f, 12.0f),
                maxSpeed: 6.0f,
                radius: 0.42f,
                stoppingDistance: stoppingDistance
            );

            var arrivalStep = -1;
            for (var step = 1; step <= maxTravelSteps; step++)
            {
                crowd.Step(field, simStep);
                if (math.distance(crowd.Positions[0], goal) <= stoppingDistance)
                {
                    arrivalStep = step;
                    break;
                }
            }

            Assert.That(
                arrivalStep,
                Is.GreaterThan(0),
                $"Single agent must reach the stopping circle, not approach it forever (distance={math.distance(crowd.Positions[0], goal):F4}m)."
            );

            var stoppedPosition = crowd.Positions[0];
            for (var step = 0; step < stoppedSteps; step++)
            {
                crowd.Step(field, simStep);
            }

            Assert.That(math.distance(crowd.Positions[0], stoppedPosition), Is.LessThanOrEqualTo(stoppedTolerance));
            Assert.That(math.distance(crowd.Positions[0], goal), Is.LessThanOrEqualTo(stoppingDistance));
        }

        [Test]
        public void FlowFieldCrowd_FlankingAgent_KeepsMovingAroundGoal()
        {
            const float stoppingDistance = 3.2f;
            const float flankWeight = 0.5f;
            const float simStep = 0.05f;
            const int maxTravelSteps = 400;
            const int orbitSteps = 60;
            const float minOrbitTravel = 2.0f;
            const float maxOrbitDistance = stoppingDistance + 2.0f;

            var profile = AgentProfile.Ground(radius: 0.35f, height: 1.6f);
            using var field = new FlowFieldWorld(
                float3.zero,
                new int3(40, 1, 24),
                1.0f,
                in profile,
                FlowFieldSettings.Default
            );
            var goal = new float3(28.5f, 0f, 12.0f);
            field.SetGoal(goal);
            field.Rebuild();

            using var crowd = new FlowFieldCrowdSimulation(FlowFieldSettings.Default);
            crowd.AddAgent(
                new float3(8.5f, 0f, 12.0f),
                maxSpeed: 6.0f,
                radius: 0.42f,
                stoppingDistance: stoppingDistance,
                flankWeight: flankWeight
            );

            var reachedStoppingCircle = false;
            for (var step = 0; step < maxTravelSteps && !reachedStoppingCircle; step++)
            {
                crowd.Step(field, simStep);
                reachedStoppingCircle = math.distance(crowd.Positions[0], goal) <= stoppingDistance;
            }

            Assert.That(
                reachedStoppingCircle,
                Is.True,
                $"Flanking agent must reach the stopping circle (distance={math.distance(crowd.Positions[0], goal):F4}m)."
            );

            var previous = crowd.Positions[0];
            var orbitTravel = 0f;
            var farthest = 0f;
            for (var step = 0; step < orbitSteps; step++)
            {
                crowd.Step(field, simStep);
                var current = crowd.Positions[0];
                orbitTravel += math.distance(current, previous);
                farthest = math.max(farthest, math.distance(current, goal));
                previous = current;
            }

            Assert.That(
                orbitTravel,
                Is.GreaterThanOrEqualTo(minOrbitTravel),
                "Encirclement is continuous orbiting, not arrival."
            );
            Assert.That(
                farthest,
                Is.LessThanOrEqualTo(maxOrbitDistance),
                $"Flanking agent drifted away (farthest={farthest:F4}m)."
            );
        }

        private static void ComputeMinAndMeanNearest(
            FlowFieldCrowdSimulation crowd,
            out float minPairDistance,
            out float meanNearestNeighborDistance
        )
        {
            var positions = crowd.Positions;
            var count = positions.Length;
            minPairDistance = float.MaxValue;
            var nearestSum = 0f;

            for (var i = 0; i < count; i++)
            {
                var nearest = float.MaxValue;
                for (var j = 0; j < count; j++)
                {
                    if (i == j)
                    {
                        continue;
                    }

                    var d = math.distance(positions[i], positions[j]);
                    if (d < nearest)
                    {
                        nearest = d;
                    }

                    if (d < minPairDistance)
                    {
                        minPairDistance = d;
                    }
                }

                nearestSum += nearest;
            }

            meanNearestNeighborDistance = nearestSum / math.max(1, count);
        }

        private static float ComputeAverageDistance(FlowFieldCrowdSimulation crowd, float3 target)
        {
            var positions = crowd.Positions;
            var sum = 0f;
            for (var i = 0; i < positions.Length; i++)
            {
                sum += math.distance(positions[i], target);
            }

            return positions.Length > 0 ? sum / positions.Length : 0f;
        }
    }
}
