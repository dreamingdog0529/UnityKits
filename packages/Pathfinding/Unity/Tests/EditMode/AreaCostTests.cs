using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class AreaCostTests
    {
        [Test]
        public void AreaIds0To31_All32AreasSupportedInMaskAndCostTable()
        {
            var profile = AgentProfile
                .Ground()
                .WithAreaCost(30, 12.5f)
                .WithAreaCost(31, 150.25f)
                .WithAreaAllowed(30, true)
                .WithAreaAllowed(31, false);

            Assert.That(profile.AllowsArea(30), Is.True);
            Assert.That(profile.AllowsArea(31), Is.False);
            Assert.That(profile.GetAreaCostMultiplier(30), Is.EqualTo(12.5f).Within(0.02f));
            Assert.That(profile.GetAreaCostMultiplier(31), Is.EqualTo(150.25f).Within(0.02f));
        }

        [Test]
        public void HighCostRegion_WithDetour_DetoursAndSmoothingDoesNotCutThrough_GroundSurfaceAir()
        {
            const byte hazardArea = 2;
            using var volume = new VoxelVolumeData(0.5f, float3.zero, int3.zero, new int3(1, 0, 1));
            // Flat floor at y=0, x in [0..23], z in [0..15]
            volume.SetStaticBox(new int3(0, 0, 0), new int3(23, 0, 15), VoxelOccupancy.SolidStatic);
            // Hazard patch in the middle: x in [8..15], z in [4..10], y in [1..6]
            volume.SetStaticBox(new int3(8, 1, 4), new int3(15, 6, 10), VoxelOccupancy.Empty, areaId: hazardArea);
            volume.RebuildAllDerivedFields();

            var ro = volume.AsReadOnly();
            var startGround = ro.VoxelCenterToWorld(new int3(3, 1, 7));
            var goalGround = ro.VoxelCenterToWorld(new int3(20, 1, 7));

            // 1. Ground
            var groundProfile = AgentProfile
                .Ground(radius: 0.2f, height: 1.0f, smoothing: PathSmoothingMode.StringPull)
                .WithAreaCost(hazardArea, 25f);
            AssertDetoursWithoutTouchingHazard(in ro, startGround, goalGround, in groundProfile, hazardArea);

            // 2. Surface (same floor plane)
            var surfaceProfile = AgentProfile
                .Surface(radius: 0.2f, smoothing: PathSmoothingMode.StringPull)
                .WithAreaCost(hazardArea, 25f);
            AssertDetoursWithoutTouchingHazard(in ro, startGround, goalGround, in surfaceProfile, hazardArea);

            // 3. Air (at y=4)
            var startAir = ro.VoxelCenterToWorld(new int3(3, 4, 7));
            var goalAir = ro.VoxelCenterToWorld(new int3(20, 4, 7));
            var airProfile = AgentProfile
                .Air(radius: 0.2f, preferredWallClearance: 0f, smoothing: PathSmoothingMode.StringPullAndCurve)
                .WithAreaCost(hazardArea, 25f);
            AssertDetoursWithoutTouchingHazard(in ro, startAir, goalAir, in airProfile, hazardArea);
        }

        [Test]
        public void HighCostRegion_NoDetour_SoftAvoidancePasses_HardExclusionUnreachable()
        {
            const byte lavaArea = 3;
            using var volume = new VoxelVolumeData(0.5f, float3.zero, int3.zero, new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            // Full strip across z=[0..15] at x=[6..9]
            volume.SetStaticBox(new int3(6, 1, 0), new int3(9, 4, 15), VoxelOccupancy.Empty, areaId: lavaArea);
            volume.RebuildAllDerivedFields();

            var ro = volume.AsReadOnly();
            var start = ro.VoxelCenterToWorld(new int3(2, 1, 7));
            var goal = ro.VoxelCenterToWorld(new int3(13, 1, 7));

            var softProfile = AgentProfile.Ground(radius: 0.2f, height: 1.0f).WithAreaCost(lavaArea, 50f);
            var hardProfile = AgentProfile.Ground(radius: 0.2f, height: 1.0f).WithAreaAllowed(lavaArea, false);

            using var world = new PathfindingWorld(volume);
            var path = new List<PathWaypoint>();

            var softStatus = world.FindPathImmediate(start, goal, in softProfile, path);
            Assert.That(softStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(path.Count, Is.GreaterThan(0));

            var hardStatus = world.FindPathImmediate(start, goal, in hardProfile, path);
            Assert.That(hardStatus, Is.EqualTo(PathStatus.Unreachable));
        }

        [Test]
        public void LowCostPreferredRoad_DetoursToUseRoad_MaintainsAStarOptimality()
        {
            const byte roadArea = 4;
            using var volume = new VoxelVolumeData(0.5f, float3.zero, int3.zero, new int3(1, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(25, 0, 15), VoxelOccupancy.SolidStatic);
            // Preferred road slightly offset at z=4 for x in [3..22]
            volume.SetStaticBox(new int3(3, 1, 4), new int3(22, 1, 4), VoxelOccupancy.Empty, areaId: roadArea);
            volume.RebuildAllDerivedFields();

            var ro = volume.AsReadOnly();
            var start = ro.VoxelCenterToWorld(new int3(2, 1, 6));
            var goal = ro.VoxelCenterToWorld(new int3(23, 1, 6));

            var roadProfile = AgentProfile.Ground(radius: 0.2f, height: 1.0f).WithAreaCost(roadArea, 0.25f);
            Assert.That(roadProfile.MinAreaCostMultiplier, Is.EqualTo(0.25f).Within(1e-3f));

            using var world = new PathfindingWorld(volume);
            var path = new List<PathWaypoint>();
            var status = world.FindPathImmediate(start, goal, in roadProfile, path);
            Assert.That(status, Is.EqualTo(PathStatus.Complete));

            var usedRoad = false;
            for (var i = 0; i < path.Count; i++)
            {
                if (path[i].AreaId == roadArea)
                {
                    usedRoad = true;
                    break;
                }
            }

            Assert.That(usedRoad, Is.True, "Agent should take the low-cost preferred road");
        }

        [Test]
        public void CrowdGroundFlow_GuidesAroundHighCostRegion()
        {
            const byte mudArea = 5;
            using var volume = new VoxelVolumeData(0.5f, float3.zero, int3.zero, new int3(1, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(20, 0, 15), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(8, 1, 5), new int3(12, 1, 10), VoxelOccupancy.Empty, areaId: mudArea);
            volume.RebuildAllDerivedFields();

            var ro = volume.AsReadOnly();
            var goal = ro.VoxelCenterToWorld(new int3(17, 1, 7));
            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f).WithAreaCost(mudArea, 30f);

            var settings = new CrowdWorldSettings().WithPhysicsFootholdRaycast(false).WithVelocitySmoothing(0f);
            using var crowd = new UnityKits.Pathfinding.Crowd.CrowdNavigationWorld(
                volume,
                ownsVolume: false,
                settings,
                groundProfile: profile
            );
            crowd.SetGoals(new[] { CrowdGoalDescriptor.Create(1, goal.ToNavVec3()).WithPriority(200) });

            var beforeMud = ro.VoxelCenterToWorld(new int3(7, 1, 7));
            var agent = crowd.AddAgent(
                CrowdAgentDescriptor.Create(in profile, beforeMud.ToNavVec3()).WithGoalId(1).WithAvoidance(false)
            );
            crowd.Step(1f / 60f);

            Assert.That(crowd.TryGetAgentState(agent, out var state), Is.True);
            var vel = state.Velocity.ToFloat3();
            var dir = math.normalizesafe(new float3(vel.x, 0f, vel.z), float3.zero);
            // Should steer laterally (|z| > 0) to detour around the mud rather than straight +X into it
            Assert.That(math.abs(dir.z), Is.GreaterThan(0.1f));
        }

        [Test]
        public void HpaStar_MultiChunkMap_DetoursAroundHighCostChunk()
        {
            const byte dangerArea = 6;
            // 4x1x3 chunks (x: 0..63, z: 0..47)
            using var volume = new VoxelVolumeData(0.5f, float3.zero, int3.zero, new int3(3, 0, 2));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(63, 0, 47), VoxelOccupancy.SolidStatic);
            // Make middle chunk row z in [16..31], x in [16..47] high-cost danger area
            volume.SetStaticBox(new int3(16, 1, 16), new int3(47, 3, 31), VoxelOccupancy.Empty, areaId: dangerArea);
            volume.RebuildAllDerivedFields();

            var settings = new PathfindingSettings
            {
                UseHpaStar = true,
                HpaChunkDistanceThreshold = 1,
                MaxNodeExpansions = 32768,
            };
            using var world = new PathfindingWorld(volume, settings);
            var ro = volume.AsReadOnly();

            var start = ro.VoxelCenterToWorld(new int3(4, 1, 24));
            var goal = ro.VoxelCenterToWorld(new int3(59, 1, 24));
            var profile = AgentProfile.Ground(radius: 0.2f, height: 1.0f).WithAreaCost(dangerArea, 40f);

            var path = new List<PathWaypoint>();
            var status = world.FindPathImmediate(start, goal, in profile, path);
            Assert.That(status, Is.EqualTo(PathStatus.Complete));

            for (var i = 0; i < path.Count; i++)
            {
                Assert.That(
                    path[i].AreaId,
                    Is.Not.EqualTo(dangerArea),
                    "HPA* channel and smoothed path must avoid high-cost chunk"
                );
            }
        }

        [Test]
        public void DynamicAreaVolume_AddMoveRemove_AndPriorityResolution_WithAreaOnlyFastPath()
        {
            const byte lowPrioArea = 1;
            const byte highPrioArea = 2;

            using var volume = new VoxelVolumeData(0.5f, float3.zero, int3.zero, new int3(1, 0, 1));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(23, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var world = new PathfindingWorld(volume);
            var ro = volume.AsReadOnly();
            var start = ro.VoxelCenterToWorld(new int3(3, 1, 7));
            var goal = ro.VoxelCenterToWorld(new int3(20, 1, 7));
            var profile = AgentProfile
                .Ground(radius: 0.2f, height: 1.0f)
                .WithAreaCost(lowPrioArea, 1f)
                .WithAreaCost(highPrioArea, 35f);

            var invalidatedCount = 0;
            world.PathInvalidated += _ => invalidatedCount++;

            // Request async path first
            var req = world.RequestPath(start, goal, in profile);
            world.Tick();
            world.Tick();
            Assert.That(world.TryGetResult(req, out var initialRes), Is.True);
            Assert.That(initialRes.Status, Is.EqualTo(PathStatus.Complete));

            var derivedBefore = world.FullDerivedRebuildCount;
            var areaOnlyBefore = world.AreaOnlyRebuildCount;

            // Add overlapping area volumes: low priority (area 1) and high priority (area 2)
            var center = ro.VoxelCenterToWorld(new int3(11, 1, 7));
            var lowHandle = world.AddAreaVolume(
                AreaVolumeDescriptor.Box(center.ToNavVec3(), new NavVec3(2f, 1f, 2f), lowPrioArea, priority: 5)
            );
            var highHandle = world.AddAreaVolume(
                AreaVolumeDescriptor.Box(center.ToNavVec3(), new NavVec3(1.5f, 1f, 1.5f), highPrioArea, priority: 20)
            );
            world.Tick();

            // Verify AreaOnly fast path skipped Pass B derived rebuild
            Assert.That(world.FullDerivedRebuildCount, Is.EqualTo(derivedBefore));
            Assert.That(world.AreaOnlyRebuildCount, Is.GreaterThan(areaOnlyBefore));
            Assert.That(invalidatedCount, Is.GreaterThanOrEqualTo(1));

            // Higher priority area must win at center cell
            Assert.That(volume.GetDynamicCell(new int3(11, 1, 7)).AreaId, Is.EqualTo(highPrioArea));

            // New path must detour around highPrioArea
            var detoured = new List<PathWaypoint>();
            var status = world.FindPathImmediate(start, goal, in profile, detoured);
            Assert.That(status, Is.EqualTo(PathStatus.Complete));
            for (var i = 0; i < detoured.Count; i++)
            {
                Assert.That(detoured[i].AreaId, Is.Not.EqualTo(highPrioArea));
            }

            // Remove both volumes -> restored to default area 0
            world.RemoveAreaVolume(highHandle);
            world.RemoveAreaVolume(lowHandle);
            world.Tick();
            Assert.That(volume.GetDynamicCell(new int3(11, 1, 7)).AreaId, Is.EqualTo(0));
        }

        private static void AssertDetoursWithoutTouchingHazard(
            in VoxelVolumeReadOnly ro,
            float3 start,
            float3 goal,
            in AgentProfile profile,
            byte hazardArea
        )
        {
            var openHeap = new NativeList<AStarHeapNode>(256, Allocator.Temp);
            var records = new NativeHashMap<long, AStarNodeRecord>(1024, Allocator.Temp);
            var rawPath = new NativeList<int3>(256, Allocator.Temp);
            var waypoints = new NativeList<PathWaypoint>(256, Allocator.Temp);
            try
            {
                var status = DirectAStarSolver.Solve(
                    in ro,
                    start,
                    goal,
                    in profile,
                    16384,
                    ref openHeap,
                    ref records,
                    ref rawPath,
                    ref waypoints,
                    out _
                );
                Assert.That(status, Is.EqualTo(PathStatus.Complete));
                Assert.That(waypoints.Length, Is.GreaterThan(1));

                for (var i = 0; i < waypoints.Length; i++)
                {
                    Assert.That(
                        waypoints[i].AreaId,
                        Is.Not.EqualTo(hazardArea),
                        $"Mode {profile.Mode} waypoint {i} entered hazard area"
                    );
                }

                // Also verify interpolated segment samples do not cut across hazard area
                for (var i = 0; i < waypoints.Length - 1; i++)
                {
                    var a = waypoints[i].Position.ToFloat3();
                    var b = waypoints[i + 1].Position.ToFloat3();
                    var steps = math.max(2, (int)math.ceil(math.distance(a, b) / ro.VoxelSize) * 2);
                    for (var s = 1; s < steps; s++)
                    {
                        var pt = math.lerp(a, b, s / (float)steps);
                        var cell = ro.GetCell(ro.WorldToVoxel(pt));
                        Assert.That(
                            cell.AreaId,
                            Is.Not.EqualTo(hazardArea),
                            $"Mode {profile.Mode} smoothed segment {i} cut through hazard area"
                        );
                    }
                }
            }
            finally
            {
                openHeap.Dispose();
                records.Dispose();
                rawPath.Dispose();
                waypoints.Dispose();
            }
        }
    }
}
