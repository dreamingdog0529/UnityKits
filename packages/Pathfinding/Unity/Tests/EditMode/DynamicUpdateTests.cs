using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class DynamicUpdateTests
    {
        [Test]
        public void DynamicObstacle_AddDetours_RemoveRestoresOriginalPath()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var world = new PathfindingWorld(volume);
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var start = new float3(1.25f, 0.75f, 3.75f);
            var goal = new float3(6.75f, 0.75f, 3.75f);
            var path = new List<PathWaypoint>();

            // 1. Initially straight path along z = 3.75
            Assert.That(world.FindPathImmediate(start, goal, in ground, path), Is.EqualTo(PathStatus.Complete));
            var initialMaxZ = MaxAbsOffsetZ(path, 3.75f);
            Assert.That(initialMaxZ, Is.LessThan(0.6f), "Initial path should be straight");

            // 2. Place blocking obstacle right across z = 2.0..5.5 at x = 4.0
            var wall = ObstacleDescriptor.Box(new NavVec3(4.0f, 1.5f, 3.75f), new NavVec3(0.5f, 1.25f, 1.75f));
            var handle = world.AddObstacle(in wall);
            world.Tick();

            Assert.That(world.FindPathImmediate(start, goal, in ground, path), Is.EqualTo(PathStatus.Complete));
            var detourMaxZ = MaxAbsOffsetZ(path, 3.75f);
            Assert.That(detourMaxZ, Is.GreaterThan(1.5f), "Path must detour around dynamic obstacle");

            // 3. Remove obstacle -> original straight path restored without re-baking!
            world.RemoveObstacle(handle);
            world.Tick();

            Assert.That(world.FindPathImmediate(start, goal, in ground, path), Is.EqualTo(PathStatus.Complete));
            var restoredMaxZ = MaxAbsOffsetZ(path, 3.75f);
            Assert.That(
                restoredMaxZ,
                Is.LessThan(0.6f),
                "Original straight path should be restored after obstacle removal"
            );
        }

        [Test]
        public void LocalRebuild_OnlyUpdatesAffectedChunks_AndSelectivelyInvalidatesPaths()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(3, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(63, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var world = new PathfindingWorld(volume);
            var invalidatedHandles = new List<PathRequestHandle>();
            world.PathInvalidated += args => invalidatedHandles.Add(args.Handle);

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            // Path A stays in chunk (0,0,0) (x in 0..8m)
            var pathA = world.RequestPath(new float3(1.25f, 0.75f, 3.75f), new float3(6.25f, 0.75f, 3.75f), in ground);
            // Path B stays in chunk (3,0,0) (x in 24..32m)
            var pathB = world.RequestPath(
                new float3(25.25f, 0.75f, 3.75f),
                new float3(30.25f, 0.75f, 3.75f),
                in ground
            );

            // Dispatch & collect both paths
            world.Tick();
            world.Tick();
            Assert.That(world.TryGetResult(pathA, out var resA), Is.True);
            Assert.That(resA.Status, Is.EqualTo(PathStatus.Complete));
            Assert.That(world.TryGetResult(pathB, out var resB), Is.True);
            Assert.That(resB.Status, Is.EqualTo(PathStatus.Complete));

            var chunk0VersionBefore = volume.GetChunkVersion(new int3(0, 0, 0));
            var chunk3VersionBefore = volume.GetChunkVersion(new int3(3, 0, 0));

            // Add dynamic obstacle ONLY in chunk (0,0,0)
            var obstacle = ObstacleDescriptor.Box(new NavVec3(4.0f, 1.0f, 3.75f), new NavVec3(0.5f, 0.5f, 0.5f));
            world.AddObstacle(in obstacle);
            world.Tick();

            // Chunk 0 version incremented; Chunk 3 version completely untouched!
            Assert.That(volume.GetChunkVersion(new int3(0, 0, 0)), Is.GreaterThan(chunk0VersionBefore));
            Assert.That(volume.GetChunkVersion(new int3(3, 0, 0)), Is.EqualTo(chunk3VersionBefore));

            // Selective invalidation: ONLY pathA is invalidated, NOT pathB!
            Assert.That(invalidatedHandles.Contains(pathA), Is.True);
            Assert.That(invalidatedHandles.Contains(pathB), Is.False);
        }

        [Test]
        public void DirtyChunkBudget_SpreadsUpdatesAcrossMultipleFrames()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(5, 0, 0));
            volume.RebuildAllDerivedFields();

            var settings = new PathfindingSettings { MaxDirtyChunksPerFrame = 2 };
            using var world = new PathfindingWorld(volume, settings);

            world.MarkRegionDirty(new Bounds(new Vector3(24f, 4f, 4f), new Vector3(48f, 8f, 8f)));
            Assert.That(world.DirtyChunkCount, Is.EqualTo(6));

            world.Tick();
            Assert.That(world.DirtyChunkCount, Is.EqualTo(4));

            world.Tick();
            Assert.That(world.DirtyChunkCount, Is.EqualTo(2));

            world.Tick();
            Assert.That(world.DirtyChunkCount, Is.EqualTo(0));
        }

        [Test]
        public void UniformAirChunk_AllocatesOnObstacleAndRecompressesOnRemoval()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(2, 0, 0));
            volume.RebuildAllDerivedFields();
            Assert.That(volume.AllocatedDynamicChunkCount, Is.EqualTo(0));

            using var world = new PathfindingWorld(volume);
            var obs = ObstacleDescriptor.Box(new NavVec3(4.0f, 4.0f, 4.0f), new NavVec3(0.5f, 0.5f, 0.5f));
            var h = world.AddObstacle(in obs);
            world.Tick();
            Assert.That(world.AllocatedDynamicChunkCount, Is.GreaterThan(0));

            world.RemoveObstacle(h);
            world.Tick();
            Assert.That(world.AllocatedDynamicChunkCount, Is.EqualTo(0));
        }

        [Test]
        public void AreaVolumeUpdateInSameChunkAsBlockingObstacle_PreservesSurfaceMaskAndClearance()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var world = new PathfindingWorld(volume);

            // 1. Place blocking dynamic obstacle in chunk (0,0,0) around voxel (8, 1..3, 7) -> world (4.25, 1.25, 3.75)
            var obs = ObstacleDescriptor.Box(new NavVec3(4.25f, 1.25f, 3.75f), new NavVec3(0.5f, 1.0f, 1.5f));
            world.AddObstacle(in obs);
            world.Tick();

            var obsVoxel = new int3(8, 1, 7);
            var adjVoxel = new int3(6, 1, 7);
            var obsCellBefore = volume.GetDynamicCell(obsVoxel);
            var adjCellBefore = volume.GetDynamicCell(adjVoxel);
            Assert.That(obsCellBefore.IsSolid, Is.True);
            Assert.That(adjCellBefore.IsEmpty, Is.True);
            Assert.That(adjCellBefore.SurfaceMask, Is.Not.EqualTo(0));
            Assert.That(adjCellBefore.Clearance, Is.GreaterThan(0));

            // 2. Add and update an AreaVolume in the exact same chunk (area-only dirty update)
            var area = AreaVolumeDescriptor.Box(
                new NavVec3(2.0f, 1.0f, 3.75f),
                new NavVec3(1.5f, 1.0f, 1.5f),
                areaId: 2,
                priority: 1
            );
            var areaHandle = world.AddAreaVolume(in area);
            world.Tick();

            world.UpdateAreaVolume(
                areaHandle,
                AreaVolumeDescriptor.Box(
                    new NavVec3(4.25f, 1.0f, 3.75f),
                    new NavVec3(2.5f, 1.0f, 2.5f),
                    areaId: 3,
                    priority: 2
                )
            );
            world.Tick();

            // 3. Obstacle solidity, adjacent SurfaceMask, and Clearance must remain completely intact (C-5 regression)
            var obsCellAfter = volume.GetDynamicCell(obsVoxel);
            var adjCellAfter = volume.GetDynamicCell(adjVoxel);
            Assert.That(obsCellAfter.IsSolid, Is.True, "Blocking obstacle must remain solid after AreaVolume update");
            Assert.That(
                adjCellAfter.SurfaceMask,
                Is.EqualTo(adjCellBefore.SurfaceMask),
                "SurfaceMask adjacent to blocking obstacle must not be corrupted by AreaVolume update"
            );
            Assert.That(
                adjCellAfter.Clearance,
                Is.EqualTo(adjCellBefore.Clearance),
                "Clearance adjacent to blocking obstacle must not be corrupted by AreaVolume update"
            );

            // Ground path must still detour around the blocking obstacle
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var path = new List<PathWaypoint>();
            Assert.That(
                world.FindPathImmediate(
                    new float3(1.25f, 0.75f, 3.75f),
                    new float3(6.75f, 0.75f, 3.75f),
                    in ground,
                    path
                ),
                Is.EqualTo(PathStatus.Complete)
            );
            Assert.That(MaxAbsOffsetZ(path, 3.75f), Is.GreaterThan(1.0f));
        }

        [Test]
        public void FindPathAsync_CancelledBeforeCompletion_DoesNotFirePathCompletedAndReleasesSlot()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var world = new PathfindingWorld(volume);
            var completedCount = 0;
            world.PathCompleted += _ => completedCount++;

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var start = new NavVec3(1.25f, 0.75f, 3.75f);
            var goal = new NavVec3(6.75f, 0.75f, 3.75f);

            using (var cts = new CancellationTokenSource())
            {
                var task = world.FindPathAsync(start, goal, in ground, cts.Token);
                cts.Cancel();
                world.Tick();
                world.Tick();

                Assert.That(task.IsCanceled, Is.True, "Cancelled FindPathAsync task should transition to Canceled");
                Assert.That(completedCount, Is.EqualTo(0), "PathCompleted must not fire for cancelled async request");
            }

            // Issue many cancelled requests (> initial 256 slot capacity) and verify slots are released without leaking
            for (var i = 0; i < 300; i++)
            {
                using var cts = new CancellationTokenSource();
                var t = world.FindPathAsync(start, goal, in ground, cts.Token);
                cts.Cancel();
                world.Tick();
                Assert.That(t.IsCanceled, Is.True);
            }

            Assert.That(completedCount, Is.EqualTo(0), "PathCompleted must never fire for cancelled async requests");
            Assert.That(world.PendingRequestCount, Is.EqualTo(0));

            // Subsequent non-cancelled request still succeeds cleanly using reused slots
            var validTask = world.FindPathAsync(start, goal, in ground);
            world.Tick();
            world.Tick();
            Assert.That(validTask.IsCompletedSuccessfully, Is.True);
            Assert.That(validTask.Result.Status, Is.EqualTo(PathStatus.Complete));
        }

        private static float MaxAbsOffsetZ(List<PathWaypoint> path, float referenceZ)
        {
            var max = 0f;
            for (var i = 0; i < path.Count; i++)
            {
                var d = math.abs(path[i].Position.ToFloat3().z - referenceZ);
                if (d > max)
                {
                    max = d;
                }
            }

            return max;
        }
    }
}
