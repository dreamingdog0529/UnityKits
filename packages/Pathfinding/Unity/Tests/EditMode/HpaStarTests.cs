using System;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Profiling;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class HpaStarTests
    {
        [Test]
        public void HpaStar_LongMultiChunkMap_ExpandsFarFewerNodesThanDirectAStar()
        {
            // 6x1x6 chunks = 96x16x96 voxels with a large obstacle forcing detour
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(5, 0, 5));
            // Solid floor across all 6x6 chunks
            volume.SetStaticBox(new int3(0, 0, 0), new int3(95, 0, 95), VoxelOccupancy.SolidStatic);
            // Large dividing wall at x=48 from z=0..72 (must route around z=73..95)
            volume.SetStaticBox(new int3(48, 1, 0), new int3(48, 4, 72), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var portalGraph = new HpaPortalGraph();
            portalGraph.RebuildAll(volume);
            Assert.That(portalGraph.PortalCount, Is.GreaterThan(0));

            var ro = volume.AsReadOnly();
            var start = ro.VoxelCenterToWorld(new int3(4, 1, 8));
            var goal = ro.VoxelCenterToWorld(new int3(90, 1, 8));
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);

            // Direct A*
            var openHeap = new NativeList<AStarHeapNode>(256, Allocator.Temp);
            var records = new NativeHashMap<long, AStarNodeRecord>(2048, Allocator.Temp);
            var rawPath = new NativeList<int3>(256, Allocator.Temp);
            var directWaypoints = new NativeList<PathWaypoint>(256, Allocator.Temp);
            PathStatus directStatus;
            int directExpanded;
            try
            {
                directStatus = DirectAStarSolver.Solve(
                    in ro,
                    start,
                    goal,
                    in ground,
                    65536,
                    ref openHeap,
                    ref records,
                    ref rawPath,
                    ref directWaypoints,
                    out directExpanded
                );
            }
            finally
            {
                openHeap.Dispose();
                records.Dispose();
                rawPath.Dispose();
                directWaypoints.Dispose();
            }

            // HPA*
            var hpaWaypoints = new List<PathWaypoint>();
            var hpaStatus = HpaAStarSolver.SolveWithChannel(
                in ro,
                portalGraph,
                start,
                goal,
                in ground,
                65536,
                hpaWaypoints,
                out var hpaExpanded
            );

            Assert.That(directStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(hpaStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(hpaWaypoints.Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(
                hpaExpanded,
                Is.LessThan(directExpanded),
                $"HPA* ({hpaExpanded}) should expand fewer nodes than Direct A* ({directExpanded})"
            );
        }

        [Test]
        public void PathfindingWorld_AutomaticallyUsesHpaForLongPathsAndDirectForShortPaths()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(4, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(79, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var settings = new PathfindingSettings { UseHpaStar = true, HpaChunkDistanceThreshold = 2 };
            using var world = new PathfindingWorld(volume, settings);
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var waypoints = new List<PathWaypoint>();

            // Short path (same chunk)
            var shortStatus = world.FindPathImmediate(
                new float3(1f, 0.75f, 4f),
                new float3(5f, 0.75f, 4f),
                in ground,
                waypoints
            );
            Assert.That(shortStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(world.DirectSolveCount, Is.GreaterThan(0), "Short path should use Direct A*");
            Assert.That(world.HpaSolveCount, Is.EqualTo(0), "Short path should not use HPA*");

            // Long path (chunk 0 -> chunk 4, distance 4 > threshold 2)
            var longStatus = world.FindPathImmediate(
                new float3(1f, 0.75f, 4f),
                new float3(38f, 0.75f, 4f),
                in ground,
                waypoints
            );
            Assert.That(longStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(waypoints.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(world.HpaSolveCount, Is.GreaterThan(0), "Long path should use HPA*");
        }

        [Test]
        public void HpaPortalGraph_RebuildLocalChunks_DetoursRestoresAndReusesPortalSlots()
        {
            // 3x1x2 chunks = 48x16x32 voxels
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(2, 0, 1));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(47, 0, 31), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var portalGraph = new HpaPortalGraph();
            portalGraph.RebuildAll(volume);

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var start = volume.AsReadOnly().VoxelCenterToWorld(new int3(4, 1, 8));
            var goal = volume.AsReadOnly().VoxelCenterToWorld(new int3(42, 1, 8));
            var waypoints = new List<PathWaypoint>(64);

            // 1. Initial straight path along z = 4.25m (voxel z=8)
            var ro = volume.AsReadOnly();
            Assert.That(
                HpaAStarSolver.SolveWithChannel(in ro, portalGraph, start, goal, in ground, 65536, waypoints, out _),
                Is.EqualTo(PathStatus.Complete)
            );
            Assert.That(MaxWaypointZ(waypoints), Is.LessThan(6.0f), "Initial path should be straight along z=4.25m");

            var dirtyChunks = new[] { new int3(0, 0, 0), new int3(1, 0, 0), new int3(0, 0, 1), new int3(1, 0, 1) };

            // 2. Add blocking barrier across chunk boundary x=15..16, z=0..20 (forcing detour via z >= 21 -> 10.5m)
            volume.SetStaticBox(new int3(15, 1, 0), new int3(16, 4, 20), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();
            portalGraph.RebuildLocalChunks(volume, dirtyChunks);

            ro = volume.AsReadOnly();
            Assert.That(
                HpaAStarSolver.SolveWithChannel(in ro, portalGraph, start, goal, in ground, 65536, waypoints, out _),
                Is.EqualTo(PathStatus.Complete)
            );
            Assert.That(
                MaxWaypointZ(waypoints),
                Is.GreaterThan(10.0f),
                "HPA* path must detour around dynamic chunk-boundary barrier"
            );

            // 3. Remove barrier -> restore shortest straight path
            volume.SetStaticBox(new int3(15, 1, 0), new int3(16, 4, 20), VoxelOccupancy.Empty);
            volume.RebuildAllDerivedFields();
            portalGraph.RebuildLocalChunks(volume, dirtyChunks);

            ro = volume.AsReadOnly();
            Assert.That(
                HpaAStarSolver.SolveWithChannel(in ro, portalGraph, start, goal, in ground, 65536, waypoints, out _),
                Is.EqualTo(PathStatus.Complete)
            );
            Assert.That(
                MaxWaypointZ(waypoints),
                Is.LessThan(6.0f),
                "Shortest straight path should be restored after barrier removal"
            );

            // 4. Repeated local rebuilds must reuse portal slots instead of growing unboundedly
            var slotsAfterFirstCycle = portalGraph.AllocatedPortalSlots;
            for (var cycle = 0; cycle < 10; cycle++)
            {
                volume.SetStaticBox(new int3(15, 1, 0), new int3(16, 4, 20), VoxelOccupancy.SolidStatic);
                volume.RebuildAllDerivedFields();
                portalGraph.RebuildLocalChunks(volume, dirtyChunks);

                volume.SetStaticBox(new int3(15, 1, 0), new int3(16, 4, 20), VoxelOccupancy.Empty);
                volume.RebuildAllDerivedFields();
                portalGraph.RebuildLocalChunks(volume, dirtyChunks);
            }

            Assert.That(
                portalGraph.AllocatedPortalSlots,
                Is.EqualTo(slotsAfterFirstCycle),
                "Repeated RebuildLocalChunks must reuse freed portal slots without unbounded growth"
            );
        }

        [Test]
        public void HpaPortalGraph_BuildIntraChunkEdges_DoesNotCreateFalseEdgeThroughDividingWall()
        {
            // 3x1x1 chunks = 48x16x16 voxels with solid floor
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(2, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(47, 0, 15), VoxelOccupancy.SolidStatic);
            // Full wall bisecting middle chunk (1,0,0) at x=24 across all z=0..15 and y=1..15
            volume.SetStaticBox(new int3(24, 1, 0), new int3(24, 15, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var portalGraph = new HpaPortalGraph();
            portalGraph.RebuildAll(volume);

            var ro = volume.AsReadOnly();
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var channel = new HashSet<int3>(16);

            // Chunk (1,0,0) has portals on both -X and +X faces, but they are separated by the wall at x=24
            Assert.That(
                portalGraph.GetChunkPortalCount(new int3(1, 0, 0), LocomotionMode.Ground),
                Is.GreaterThanOrEqualTo(2)
            );
            var foundChannel = portalGraph.TryFindChannel(
                in ro,
                new int3(4, 1, 8),
                new int3(42, 1, 8),
                in ground,
                channel
            );
            Assert.That(
                foundChannel,
                Is.False,
                "BuildIntraChunkEdges must not create a false wall-piercing edge between disconnected portals in the same chunk"
            );
        }

        private static float MaxWaypointZ(List<PathWaypoint> waypoints)
        {
            var maxZ = float.MinValue;
            for (var i = 0; i < waypoints.Count; i++)
            {
                if (waypoints[i].Position.Z > maxZ)
                {
                    maxZ = waypoints[i].Position.Z;
                }
            }

            return maxZ;
        }

        [Test]
        public void HpaStar_RepeatedSolve_Benchmark()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(5, 0, 5));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(95, 0, 95), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(48, 1, 0), new int3(48, 4, 72), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var portalGraph = new HpaPortalGraph();
            portalGraph.RebuildAll(volume);

            var ro = volume.AsReadOnly();
            var start = ro.VoxelCenterToWorld(new int3(4, 1, 8));
            var goal = ro.VoxelCenterToWorld(new int3(90, 1, 8));
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var hpaWaypoints = new List<PathWaypoint>(64);

            // Warmup
            for (var i = 0; i < 5; i++)
            {
                HpaAStarSolver.SolveWithChannel(in ro, portalGraph, start, goal, in ground, 65536, hpaWaypoints, out _);
            }

            const int iterations = 20;
            GC.Collect();
            var monoBefore = Profiler.GetMonoUsedSizeLong();
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < iterations; i++)
            {
                var st = HpaAStarSolver.SolveWithChannel(
                    in ro,
                    portalGraph,
                    start,
                    goal,
                    in ground,
                    65536,
                    hpaWaypoints,
                    out _
                );
                Assert.That(st, Is.EqualTo(PathStatus.Complete));
            }
            sw.Stop();
            var monoAfter = Profiler.GetMonoUsedSizeLong();
            var allocPerCall = (monoAfter - monoBefore) / (double)iterations;
            Assert.That(allocPerCall, Is.LessThan(2048.0), $"SolveWithChannel managed alloc: {allocPerCall:F1} B/call");

            var startVoxel = ro.WorldToVoxel(start);
            var goalVoxel = ro.WorldToVoxel(goal);
            var channel = new HashSet<int3>(32);
            portalGraph.TryFindChannel(in ro, startVoxel, goalVoxel, in ground, channel);
            const int chIters = 1000;
            GC.Collect();
            var chBefore = Profiler.GetMonoUsedSizeLong();
            var chSw = Stopwatch.StartNew();
            for (var i = 0; i < chIters; i++)
            {
                portalGraph.TryFindChannel(in ro, startVoxel, goalVoxel, in ground, channel);
            }
            chSw.Stop();
            var chAfter = Profiler.GetMonoUsedSizeLong();
            var chAllocPerCall = (chAfter - chBefore) / (double)chIters;
            Assert.That(
                chAllocPerCall,
                Is.LessThan(1.0),
                $"TryFindChannel should not allocate: {chAllocPerCall:F2} B/call"
            );
        }
    }
}
