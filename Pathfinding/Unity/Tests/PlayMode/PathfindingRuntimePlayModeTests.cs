using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Burst;
using Unity.Mathematics;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class PathfindingRuntimePlayModeTests
    {
        private readonly List<UnityEngine.Object> _created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                if (obj != null)
                {
                    UnityEngine.Object.Destroy(obj);
                }
            }

            _created.Clear();
        }

        [UnityTest]
        public IEnumerator AsyncBatch_RequestCompleteAndCancel_WorksAcrossFrames()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var world = new PathfindingWorld(volume);
            var completedHandles = new List<PathCompletedEventArgs>();
            world.PathCompleted += args => completedHandles.Add(args);

            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var h1 = world.RequestPath(new float3(1.25f, 0.75f, 3.75f), new float3(6.25f, 0.75f, 3.75f), in ground);
            var h2 = world.RequestPath(new float3(1.25f, 0.75f, 1.25f), new float3(6.25f, 0.75f, 6.25f), in ground);

            // Cancel h2 before dispatch
            Assert.That(world.CancelRequest(h2), Is.True);

            // Frame 1: dispatch
            world.Tick();
            yield return null;

            // Frame 2: collect & fire PathCompleted
            world.Tick();

            Assert.That(completedHandles.Count, Is.EqualTo(1));
            Assert.That(completedHandles[0].Handle, Is.EqualTo(h1));
            Assert.That(completedHandles[0].Status, Is.EqualTo(PathStatus.Complete));

            Assert.That(world.TryGetResult(h1, out var view), Is.True);
            Assert.That(view.Status, Is.EqualTo(PathStatus.Complete));
            Assert.That(view.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(world.TryGetResult(h2, out _), Is.False);
        }

        [UnityTest]
        public IEnumerator SteadyState_AsyncRequestAndTick_DoesNotAllocateGC()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var world = new PathfindingWorld(volume);
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
            var start = new float3(1.25f, 0.75f, 3.75f);
            var goal = new float3(6.25f, 0.75f, 3.75f);

            // Warm up Burst compilation & internal pools
            for (var i = 0; i < 10; i++)
            {
                var h = world.RequestPath(start, goal, in ground);
                world.Tick();
                world.Tick();
                world.ReleaseHandle(h);
            }

            yield return null;

            const int iterations = 200;
            GC.Collect();
            var beforeBytes = Profiler.GetMonoUsedSizeLong();
            for (var i = 0; i < iterations; i++)
            {
                var h = world.RequestPath(start, goal, in ground);
                world.Tick();
                world.Tick();
                world.TryGetResult(h, out _);
                world.ReleaseHandle(h);
            }

            var allocatedPerCycle = (double)(Profiler.GetMonoUsedSizeLong() - beforeBytes) / iterations;
            Assert.That(
                allocatedPerCycle,
                Is.LessThan(1.0),
                $"Expected 0 bytes/cycle in steady state, got {allocatedPerCycle:F4}"
            );
        }

        [Test, Performance]
        public void PerformanceMeasurement_SteadyStateBatchQuery_ZeroGC()
        {
            var prevSyncBurst = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;
            try
            {
                using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(0, 0, 0));
                volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
                volume.RebuildAllDerivedFields();

                using var world = new PathfindingWorld(volume);
                var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f);
                var start = new float3(1.25f, 0.75f, 3.75f);
                var goal = new float3(6.25f, 0.75f, 3.75f);

                Measure
                    .Method(() =>
                    {
                        var h = world.RequestPath(start, goal, in ground);
                        world.Tick();
                        world.Tick();
                        world.ReleaseHandle(h);
                    })
                    .WarmupCount(5)
                    .MeasurementCount(20)
                    .GC()
                    .Run();

                const int steadyIterations = 50;
                var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < steadyIterations; i++)
                {
                    var h = world.RequestPath(start, goal, in ground);
                    world.Tick();
                    world.Tick();
                    world.ReleaseHandle(h);
                }

                var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
                Assert.That(
                    allocatedBytes,
                    Is.EqualTo(0L),
                    $"Expected 0 managed allocation across {steadyIterations} steady-state batch queries, got {allocatedBytes}B"
                );
            }
            finally
            {
                BurstCompiler.Options.EnableBurstCompileSynchronously = prevSyncBurst;
            }
        }

        [UnityTest]
        public IEnumerator PhysXBakeAndAssetRoundTrip_SupportsGroundSurfaceAndAir()
        {
            // Build a small PhysX scene: floor + dividing wall
            var floor = new GameObject("BakeFloor");
            _created.Add(floor);
            floor.transform.position = new Vector3(4f, 0.25f, 4f);
            floor.AddComponent<BoxCollider>().size = new Vector3(8f, 0.5f, 8f);

            var wall = new GameObject("BakeWall");
            _created.Add(wall);
            wall.transform.position = new Vector3(4f, 1.75f, 4f);
            wall.AddComponent<BoxCollider>().size = new Vector3(0.5f, 3f, 8f);

            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();

            var bakeBounds = new Bounds(new Vector3(4f, 4f, 4f), new Vector3(8f, 8f, 8f));
            var asset = ScriptableObject.CreateInstance<NavigationVolumeAsset>();
            _created.Add(asset);

            using (var baked = VolumeBaker.BakeFromPhysicsScene(bakeBounds, 0.5f))
            {
                asset.SaveFrom(baked);
            }

            Assert.That(asset.HasBakedData, Is.True);
            Assert.That(asset.FormatVersion, Is.EqualTo(NavigationVolumeAsset.CurrentFormatVersion));

            using var world = new PathfindingWorld(asset);
            var results = new List<PathWaypoint>();

            // Ground blocked by full-width wall
            var ground = AgentProfile.Ground(radius: 0.2f, height: 1.0f, maxStepHeight: 0.5f);
            var groundStatus = world.FindPathImmediate(
                new float3(1.5f, 0.75f, 4f),
                new float3(6.5f, 0.75f, 4f),
                in ground,
                results
            );
            Assert.That(groundStatus, Is.EqualTo(PathStatus.Unreachable));

            // Surface climbs over the wall
            var surface = AgentProfile.Surface(radius: 0.2f, maxSurfaceAngleDeltaDegrees: 95f);
            var surfaceStatus = world.FindPathImmediate(
                new float3(1.5f, 0.75f, 4f),
                new float3(6.5f, 0.75f, 4f),
                in surface,
                results
            );
            Assert.That(surfaceStatus, Is.EqualTo(PathStatus.Complete));

            // Air flies over the wall
            var air = AgentProfile.Air(radius: 0.2f, preferredWallClearance: 0f);
            var airStatus = world.FindPathImmediate(
                new float3(1.5f, 2.0f, 4f),
                new float3(6.5f, 2.0f, 4f),
                in air,
                results
            );
            Assert.That(airStatus, Is.EqualTo(PathStatus.Complete));
        }
    }
}
