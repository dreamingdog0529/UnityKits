using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityKits.Pathfinding.Crowd.Air;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class AirCrowdNavigationTests
    {
        [Test]
        public void AirCrowdPlanner_PlanASvo_DetoursAroundSolidWallAndHazardAreaWithZeroIllegalShortcuts()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(2, 1, 2));
            // Solid floor + solid barrier wall across x=22..24, z=0..38, y=1..22 (leaving open sky above y=23 and gap at z=39..47)
            vol.SetStaticBox(new int3(0, 0, 0), new int3(47, 0, 47), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(22, 1, 0), new int3(24, 22, 38), VoxelOccupancy.SolidStatic);
            // High-cost Hazard zone (area 3) in the open gap at z=39..47, y=1..22 to test AreaCost + Conditional LOS safety
            vol.SetStaticBox(new int3(20, 1, 39), new int3(26, 22, 47), VoxelOccupancy.Empty, areaId: 3);
            vol.RebuildAllDerivedFields();

            var profile = AgentProfile.Air(areaCosts: default(AreaCostTable).WithMultiplier(3, 10.0f));

            using var scratch = new CrowdScratchPool();
            using var air = new AirCrowdPlanner(vol, in profile, scratch, maxExpandedNodes: 2048);
            air.BuildInitialAllChunks();

            var waypoints = new List<float3>();
            var found = air.TryQueryImmediateWaypoints(
                new float3(6.5f, 10.5f, 18.5f),
                new float3(40.5f, 10.5f, 18.5f),
                reqClearance: 2,
                waypoints,
                out var expanded
            );
            Assert.That(found, Is.True, "Plan A SVO must find a 3D route over/around the wall");
            Assert.That(waypoints.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(expanded, Is.LessThan(2048));

            // Validate every segment between smoothed waypoints never clips a solid voxel or violates clearance
            var ro = vol.AsReadOnly();
            for (var i = 0; i < waypoints.Count - 1; i++)
            {
                var a = waypoints[i];
                var b = waypoints[i + 1];
                var steps = math.max(1, (int)math.ceil(math.distance(a, b) * 2f));
                for (var s = 0; s <= steps; s++)
                {
                    var p = math.lerp(a, b, s / (float)steps);
                    var v = ro.WorldToVoxel(p);
                    var cell = ro.GetCell(v);
                    Assert.That(cell.IsEmpty, Is.True, $"Waypoint segment clipped solid voxel {v}");
                    Assert.That(
                        cell.Clearance,
                        Is.GreaterThanOrEqualTo(2),
                        $"Waypoint segment violated clearance at {v}"
                    );
                }
            }
        }

        [Test]
        public void AirCrowdPlanner_SectorPathSharing_ReusesCacheAndInvalidatesOnTerrainChange()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(2, 1, 1));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(47, 0, 31), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(20, 1, 0), new int3(22, 20, 31), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            using var scratch = new CrowdScratchPool();
            using var air = new AirCrowdPlanner(vol, AgentProfile.Air(), scratch, maxExpandedNodes: 2048);
            air.BuildInitialAllChunks();

            var goal = new float3(42.5f, 8.5f, 15.5f);
            var s1 = default(AirAgentPathState);
            var s2 = default(AirAgentPathState);

            // Frame 1: two agents in the same 16-voxel sector request paths to the same goal -> only 1 SVO query queued!
            air.BeginFrame(1f / 60f);
            air.TryComputeDesiredDirection(
                new float3(5.5f, 8.5f, 14.5f),
                goal,
                goalSlot: 1,
                reqClearance: 1,
                ref s1,
                1f / 60f,
                maxQueriesThisFrame: 8,
                out _,
                out _,
                out var waiting1
            );
            air.TryComputeDesiredDirection(
                new float3(7.5f, 9.5f, 15.5f),
                goal,
                goalSlot: 1,
                reqClearance: 1,
                ref s2,
                1f / 60f,
                maxQueriesThisFrame: 8,
                out _,
                out _,
                out var waiting2
            );
            Assert.That(waiting1, Is.True);
            Assert.That(waiting2, Is.True);
            air.ExecuteQueuedQueries();
            Assert.That(
                air.QueriesExecutedThisFrame,
                Is.EqualTo(1),
                "Same sector+goal must deduplicate to 1 SVO query"
            );
            Assert.That(air.CachedSectorPathCount, Is.EqualTo(1));

            // Frame 2: both agents immediately receive cached direction with 0 new SVO queries
            air.BeginFrame(1f / 60f);
            var ok1 = air.TryComputeDesiredDirection(
                new float3(5.5f, 8.5f, 14.5f),
                goal,
                goalSlot: 1,
                reqClearance: 1,
                ref s1,
                1f / 60f,
                maxQueriesThisFrame: 8,
                out var dir1,
                out _,
                out _
            );
            var ok2 = air.TryComputeDesiredDirection(
                new float3(7.5f, 9.5f, 15.5f),
                goal,
                goalSlot: 1,
                reqClearance: 1,
                ref s2,
                1f / 60f,
                maxQueriesThisFrame: 8,
                out var dir2,
                out _,
                out _
            );
            air.ExecuteQueuedQueries();
            Assert.That(ok1, Is.True);
            Assert.That(ok2, Is.True);
            Assert.That(math.length(dir1), Is.EqualTo(1f).Within(0.01f));
            Assert.That(math.length(dir2), Is.EqualTo(1f).Within(0.01f));
            Assert.That(air.QueriesExecutedThisFrame, Is.EqualTo(0));

            // Dynamic destruction opens a direct tunnel -> RebuildForChunks invalidates cache & Terminal Direct-LOS kicks in!
            var dirty = new NativeList<int3>(8, Allocator.Temp);
            try
            {
                vol.ApplyOccupancyBoxImmediate(
                    new int3(20, 4, 10),
                    new int3(22, 14, 20),
                    VoxelOccupancy.Empty,
                    areaId: 0,
                    dirty
                );
                vol.RebuildDerivedChunksBurst(dirty.AsArray(), syncToStatic: false);
                air.RebuildForChunks(dirty.AsArray());
            }
            finally
            {
                dirty.Dispose();
            }

            Assert.That(air.CachedSectorPathCount, Is.EqualTo(0), "Terrain rebuild must invalidate sector path cache");

            air.BeginFrame(1f / 60f);
            var directOk = air.TryComputeDesiredDirection(
                new float3(5.5f, 8.5f, 15.5f),
                goal,
                goalSlot: 1,
                reqClearance: 1,
                ref s1,
                1f / 60f,
                maxQueriesThisFrame: 8,
                out var directDir,
                out _,
                out _
            );
            Assert.That(directOk, Is.True);
            Assert.That(
                directDir.x,
                Is.GreaterThan(0.95f),
                "Terminal Direct-LOS must steer straight through carved tunnel"
            );
        }

        [Test]
        public void AirCrowdPlanner_ConfinementEscape_HandlesBothBfsStage1AndDiagonalRayStage2()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 1, 1));
            // Solid block centered at (16, 16, 16) with radius 4 voxels (deep enough that center needs Stage 2 ray scan)
            vol.SetStaticBox(new int3(12, 12, 12), new int3(20, 20, 20), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            using var scratch = new CrowdScratchPool();
            using var air = new AirCrowdPlanner(vol, AgentProfile.Air(), scratch);
            air.BuildInitialAllChunks();

            // Agent 0 right near surface (12, 16, 16) -> Stage 1 BFS should escape cleanly
            // Agent 1 deep at center (16, 16, 16) -> must escape cleanly via Stage 1 or Stage 2 18-ray scan
            var nearPos = new float3(12.5f, 16.5f, 16.5f);
            var deepPos = new float3(16.5f, 16.5f, 16.5f);
            Assert.That(air.IsAirPositionConfined(nearPos, reqClearance: 1), Is.True);
            Assert.That(air.IsAirPositionConfined(deepPos, reqClearance: 1), Is.True);

            air.BeginFrame(1f / 60f);
            air.QueueConfinementEscape(0, nearPos, reqClearance: 1);
            air.QueueConfinementEscape(1, deepPos, reqClearance: 1);
            var results = air.ExecuteQueuedConfinementEscapes();

            Assert.That(results.Length, Is.EqualTo(2));
            var ro = vol.AsReadOnly();
            for (var i = 0; i < results.Length; i++)
            {
                Assert.That(results[i].Escaped, Is.EqualTo(1), $"Agent {i} failed to escape confinement");
                var cell = ro.GetCell(results[i].EscapeVoxel);
                Assert.That(cell.IsEmpty, Is.True);
                Assert.That(cell.Clearance, Is.GreaterThanOrEqualTo(1));
            }
        }
    }
}
