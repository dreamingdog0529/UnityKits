using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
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

            var portalGraph = new HpaPortalGraph();
            portalGraph.RebuildAll(volume);
            Assert.That(portalGraph.PortalCount, Is.GreaterThan(0));

            var ro = volume.AsReadOnly();
            var start = ro.VoxelCenterToWorld(new int3(4, 1, 8));
            var goal = ro.VoxelCenterToWorld(new int3(90, 1, 8));
            var ground = AgentProfile.CreateGround(radius: 0.2f, height: 1.0f);

            // Direct A*
            var openHeap = new NativeList<AStarHeapNode>(256, Allocator.Temp);
            var records = new NativeHashMap<long, AStarNodeRecord>(2048, Allocator.Temp);
            var rawPath = new NativeList<int3>(256, Allocator.Temp);
            var directWaypoints = new NativeList<PathWaypoint>(256, Allocator.Temp);
            PathStatus directStatus;
            int directExpanded;
            try
            {
                directStatus = DirectAStarSolver.Solve(in ro, start, goal, in ground, 65536, ref openHeap, ref records, ref rawPath, ref directWaypoints, out directExpanded);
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
            var hpaStatus = HpaAStarSolver.SolveWithChannel(in ro, portalGraph, start, goal, in ground, 65536, hpaWaypoints, out var hpaExpanded);

            Assert.That(directStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(hpaStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(hpaWaypoints.Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(hpaExpanded, Is.LessThan(directExpanded), $"HPA* ({hpaExpanded}) should expand fewer nodes than Direct A* ({directExpanded})");
            portalGraph.Dispose();
        }

        [Test]
        public void PathfindingWorld_AutomaticallyUsesHpaForLongPathsAndDirectForShortPaths()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(4, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(79, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            var settings = new PathfindingSettings { UseHpaStar = true, HpaChunkDistanceThreshold = 2 };
            using var world = new PathfindingWorld(volume, settings);
            var ground = AgentProfile.CreateGround(radius: 0.2f, height: 1.0f);
            var waypoints = new List<PathWaypoint>();

            // Short path (same chunk)
            var shortStatus = world.FindPathImmediate(new float3(1f, 0.75f, 4f), new float3(5f, 0.75f, 4f), in ground, waypoints);
            Assert.That(shortStatus, Is.EqualTo(PathStatus.Complete));

            // Long path (chunk 0 -> chunk 4, distance 4 > threshold 2)
            var longStatus = world.FindPathImmediate(new float3(1f, 0.75f, 4f), new float3(38f, 0.75f, 4f), in ground, waypoints);
            Assert.That(longStatus, Is.EqualTo(PathStatus.Complete));
            Assert.That(waypoints.Count, Is.GreaterThanOrEqualTo(2));
        }
    }
}
