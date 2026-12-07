using System;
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

            // Verify no NaNs and agents maintain spread (do not collapse to a single point)
            var positions = crowd.Positions;
            var spreadSum = 0f;
            for (var i = 0; i < positions.Length; i++)
            {
                Assert.That(math.all(math.isfinite(positions[i])), Is.True);
                spreadSum += math.distance(positions[i], goal);
            }

            Assert.That(spreadSum / positions.Length, Is.GreaterThan(1.0f), "Swarm should surround goal, not collapse");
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
