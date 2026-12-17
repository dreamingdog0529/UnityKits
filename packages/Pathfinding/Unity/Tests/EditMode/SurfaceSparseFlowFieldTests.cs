using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Crowd.Surface;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class SurfaceSparseFlowFieldTests
    {
        [Test]
        public void SurfaceFaceNodeStatic_ExactSizeIs16Bytes()
        {
            Assert.That(UnsafeUtility.SizeOf<SurfaceFaceNodeStatic>(), Is.EqualTo(16));
        }

        [Test]
        public void SurfaceSparseFlowField_90DegreeInnerAndOuterWrap_Uses2DHingeWithoutOvershoot()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 0));
            // Solid floor y=0 and solid wall x=8..9, y=1..10, z=2..13 -> provides inner corner (floor->-X wall)
            // and outer corner (-X wall -> top of wall +Y -> +X wall)
            vol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 15), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(8, 1, 2), new int3(9, 10, 13), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            using var scratch = new CrowdScratchPool();
            using var goals = new CrowdGoalSlotManager(16);
            using var surface = new SurfaceSparseFlowField(
                vol,
                AgentProfile.Surface(),
                scratch,
                CrowdMemoryTracker.ResolveCaps(CrowdMemoryTier.Tier1Budget64MiB, useGround32x32Fallback: false),
                enablePhysicsRaycast: false,
                physicsLayerMask: 0
            );
            surface.BuildInitialAllStaticChunks();

            // Place goal on the opposite (+X) face of the wall at x=10, y=5, z=8
            goals.SetGoals(new[] { CrowdGoalDescriptor.Create(1, new NavVec3(10.05f, 5.5f, 8.5f)).WithPriority(200) });
            surface.BeginFrame();
            surface.RequestChunkActive(new int3(0, 0, 0));
            surface.RequestChunkActive(new int3(1, 0, 0));
            surface.UpdateFields(goals, chunkRebuildBudget: 8);

            // Query on floor near inner corner (x=6.5, y=1.05, z=8.5, normal=+Y) -> must steer +X strictly in XZ tangent plane
            var okFloor = surface.TrySampleFlowWith2DHinge(
                new float3(6.5f, 1.05f, 8.5f),
                new float3(0f, 1f, 0f),
                1,
                out var dirFloor,
                out var normFloor,
                out _,
                out _
            );
            Assert.That(okFloor, Is.True);
            Assert.That(
                math.abs(math.dot(dirFloor, normFloor)),
                Is.LessThan(1e-3f),
                "Flow must lie strictly in tangent plane"
            );
            Assert.That(dirFloor.x, Is.GreaterThan(0.5f));

            // Query on -X vertical wall (x=7.95, y=6.5, z=8.5, normal=-X) -> must climb +Y or wrap around cleanly in YZ tangent plane
            var okWall = surface.TrySampleFlowWith2DHinge(
                new float3(7.95f, 6.5f, 8.5f),
                new float3(-1f, 0f, 0f),
                1,
                out var dirWall,
                out var normWall,
                out _,
                out _
            );
            Assert.That(okWall, Is.True);
            Assert.That(normWall.x, Is.LessThan(-0.9f));
            Assert.That(
                math.abs(math.dot(dirWall, normWall)),
                Is.LessThan(1e-3f),
                "Wall flow must have 0 normal overshoot"
            );
            Assert.That(math.length(dirWall), Is.EqualTo(1.0f).Within(0.01f));
        }

        [Test]
        public void SurfaceSparseFlowField_Thin1VoxelWall_DoesNotConnectOppositeSidesDirectly()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(0, 0, 0));
            // 1-voxel thin vertical wall spanning the entire chunk at x=8 so -X and +X faces are completely separated
            vol.SetStaticBox(new int3(8, 0, 0), new int3(8, 15, 15), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            using var scratch = new CrowdScratchPool();
            using var goals = new CrowdGoalSlotManager(16);
            using var surface = new SurfaceSparseFlowField(
                vol,
                AgentProfile.Surface(),
                scratch,
                CrowdMemoryTracker.ResolveCaps(CrowdMemoryTier.Tier1Budget64MiB, useGround32x32Fallback: false),
                enablePhysicsRaycast: false,
                physicsLayerMask: 0
            );
            surface.BuildInitialAllStaticChunks();

            // Goal on +X side of thin wall (air voxel x=9)
            goals.SetGoals(new[] { CrowdGoalDescriptor.Create(1, new NavVec3(9.05f, 8.5f, 8.5f)).WithPriority(200) });
            surface.BeginFrame();
            surface.RequestChunkActive(int3.zero);
            surface.UpdateFields(goals, chunkRebuildBudget: 4);

            // Query on -X side of thin wall (air voxel x=7) must be unreachable because no edge wraps around the chunk boundary
            var okOpposite = surface.TrySampleFlowWith2DHinge(
                new float3(7.95f, 8.5f, 8.5f),
                new float3(-1f, 0f, 0f),
                1,
                out _,
                out _,
                out _,
                out _
            );
            Assert.That(
                okOpposite,
                Is.False,
                "Opposite faces of a 1-voxel thin barrier must never directly misconnect"
            );
        }

        [Test]
        public void SurfaceSparseFlowField_Frame0FootholdLoss_ResnapsFallsToFloorAndMarksVoidUnreachable()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(0, 1, 0));
            // Floor at y=0, high ledge at y=10 (x=4..10, z=4..10)
            vol.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(4, 10, 4), new int3(10, 10, 10), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            using var scratch = new CrowdScratchPool();
            using var surface = new SurfaceSparseFlowField(
                vol,
                AgentProfile.Surface(),
                scratch,
                CrowdMemoryTracker.ResolveCaps(CrowdMemoryTier.Tier1Budget64MiB, useGround32x32Fallback: false),
                enablePhysicsRaycast: false,
                physicsLayerMask: 0
            );
            surface.BuildInitialAllStaticChunks();

            // Destroy only the voxel directly under an agent at (7.5, 11.0, 7.5): 1.5-voxel re-snap should catch adjacent ledge
            var dirty = new NativeList<int3>(8, Allocator.Temp);
            try
            {
                vol.ApplyOccupancyBoxImmediate(
                    new int3(7, 10, 7),
                    new int3(7, 10, 7),
                    VoxelOccupancy.Empty,
                    areaId: 0,
                    dirty
                );
                var vel = float3.zero;
                var resnap = surface.ValidateFootholdAndResolve(
                    new float3(7.5f, 11.05f, 7.5f),
                    new float3(0f, 1f, 0f),
                    ref vel,
                    currentlyFalling: false,
                    deltaTime: 1f / 60f
                );
                Assert.That(
                    resnap.HasFoothold,
                    Is.EqualTo(1),
                    "Adjacent ledge within 1.5 voxels should re-snap immediately"
                );

                // Destroy the entire high ledge -> agent must enter gravity fall and land cleanly on y=1 floor
                vol.ApplyOccupancyBoxImmediate(
                    new int3(4, 10, 4),
                    new int3(10, 10, 10),
                    VoxelOccupancy.Empty,
                    areaId: 0,
                    dirty
                );
                var pos = new float3(7.5f, 11.05f, 7.5f);
                var norm = new float3(0f, 1f, 0f);
                var falling = false;
                var landed = false;
                for (var f = 0; f < 180; f++)
                {
                    var res = surface.ValidateFootholdAndResolve(pos, norm, ref vel, falling, 1f / 60f);
                    pos = res.Position;
                    norm = res.Normal;
                    falling = res.IsFalling != 0;
                    if (res.HasFoothold != 0)
                    {
                        landed = true;
                        break;
                    }
                }

                Assert.That(landed, Is.True, "Surface agent losing ledge foothold must fall under gravity to +Y floor");
                Assert.That(pos.y, Is.EqualTo(1.0f).Within(0.25f));
                Assert.That(norm.y, Is.GreaterThan(0.9f));

                // Carve away the floor beneath agent -> over void with no floor within 32m -> Unreachable
                vol.ApplyOccupancyBoxImmediate(
                    new int3(5, 0, 5),
                    new int3(9, 0, 9),
                    VoxelOccupancy.Empty,
                    areaId: 0,
                    dirty
                );
                var voidVel = float3.zero;
                var voidRes = surface.ValidateFootholdAndResolve(
                    new float3(7.5f, 1.05f, 7.5f),
                    new float3(0f, 1f, 0f),
                    ref voidVel,
                    currentlyFalling: false,
                    deltaTime: 1f / 60f
                );
                Assert.That(voidRes.IsUnreachable, Is.EqualTo(1), "Missing floor within 32m must report Unreachable");
            }
            finally
            {
                dirty.Dispose();
            }
        }

        [Test]
        public void SurfaceSparseFlowField_CrossChunkBoundaryAndOneRingRebuild_MaintainsContinuity()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 0));
            // Solid floor across chunk (0,0,0) and (1,0,0) with a blocking wall right on chunk boundary x=15..16
            vol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 15), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(15, 1, 0), new int3(16, 15, 15), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            using var scratch = new CrowdScratchPool();
            using var goals = new CrowdGoalSlotManager(16);
            using var surface = new SurfaceSparseFlowField(
                vol,
                AgentProfile.Surface(),
                scratch,
                CrowdMemoryTracker.ResolveCaps(CrowdMemoryTier.Tier1Budget64MiB, useGround32x32Fallback: false),
                enablePhysicsRaycast: false,
                physicsLayerMask: 0
            );
            surface.BuildInitialAllStaticChunks();

            goals.SetGoals(new[] { CrowdGoalDescriptor.Create(1, new NavVec3(26.5f, 1.05f, 8.5f)).WithPriority(200) });

            // Carve a doorway across the chunk seam and rebuild 1-ring chunks
            var dirty = new NativeList<int3>(8, Allocator.Temp);
            try
            {
                vol.ApplyOccupancyBoxImmediate(
                    new int3(15, 1, 7),
                    new int3(16, 4, 9),
                    VoxelOccupancy.Empty,
                    areaId: 0,
                    dirty
                );
                vol.RebuildDerivedChunksBurst(dirty.AsArray(), syncToStatic: false);
                surface.RebuildForChunksWithOneRing(dirty.AsArray());
            }
            finally
            {
                dirty.Dispose();
            }

            surface.BeginFrame();
            surface.RequestChunkActive(new int3(0, 0, 0));
            surface.RequestChunkActive(new int3(1, 0, 0));
            surface.UpdateFields(goals, chunkRebuildBudget: 8);

            var ok = surface.TrySampleFlowWith2DHinge(
                new float3(10.5f, 1.05f, 8.5f),
                new float3(0f, 1f, 0f),
                1,
                out var dir,
                out _,
                out _,
                out _
            );
            Assert.That(ok, Is.True, "Cross-chunk seam opened by 1-ring rebuild must propagate flow into chunk 0");
            Assert.That(dir.x, Is.GreaterThan(0.5f));

            var overlay = new List<(float3 Position, float3 Direction, float3 Normal, float Cost)>();
            surface.CopySampleFlowVectorsForOverlay(1, overlay, stride: 4);
            Assert.That(overlay.Count, Is.GreaterThan(0));
        }

        [Test]
        public void SurfaceSparseFlowField_StL01_FullLruEvictsOldestNeighborBeforeSeedCapture_LeavesNoDanglingSeedPointers()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(3, 0, 0));
            // 4 contiguous identical-size floor chunks: G=(0,0,0) -> N=(1,0,0) -> A=(2,0,0) -> B=(3,0,0)
            vol.SetStaticBox(new int3(0, 0, 0), new int3(63, 0, 15), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var chunkG = new int3(0, 0, 0);
            var chunkN = new int3(1, 0, 0);
            var chunkA = new int3(2, 0, 0);
            var chunkB = new int3(3, 0, 0);
            var goalPos = new float3(8.5f, 1.05f, 8.5f);

            using var scratch = new CrowdScratchPool();
            var oneChunkBytes = MeasureSingleChunkDynamicBytes(vol, scratch, chunkG, goalPos);
            var caps = CreateCapsWithSurfaceLruBytes(oneChunkBytes * 3L);

            using var goals = new CrowdGoalSlotManager(16);
            goals.SetGoals(
                new[] { CrowdGoalDescriptor.Create(1, new NavVec3(goalPos.x, goalPos.y, goalPos.z)).WithPriority(200) }
            );

            using var surface = new SurfaceSparseFlowField(
                vol,
                AgentProfile.Surface(),
                scratch,
                caps,
                enablePhysicsRaycast: false,
                physicsLayerMask: 0
            );
            surface.BuildInitialAllStaticChunks();

            // Fill the 3-chunk LRU with G, N, A integrated (frameCounter = 1).
            surface.BeginFrame();
            surface.RequestChunkActive(chunkG);
            surface.RequestChunkActive(chunkN);
            surface.RequestChunkActive(chunkA);
            surface.UpdateFields(goals, chunkRebuildBudget: 4);
            Assert.That(surface.ActiveDynamicChunkCount, Is.EqualTo(3));
            Assert.That(surface.IsDynamicChunkActive(chunkG), Is.True);
            Assert.That(surface.IsDynamicChunkActive(chunkN), Is.True);
            Assert.That(surface.IsDynamicChunkActive(chunkA), Is.True);
            Assert.That(surface.PinnedDynamicChunkCount, Is.EqualTo(0));

            // Advance frame counter to 8 so amortized density refresh triggers on A without touching N.
            for (var f = 0; f < 7; f++)
            {
                surface.BeginFrame();
            }

            surface.StampAgentDensity(new float3(40.5f, 1.05f, 8.5f), new float3(0f, 1f, 0f));

            // Request only A (existing, dirty for rebuild) and B (new); N is outside the request set and oldest after G/A touch.
            surface.RequestChunkActive(chunkA);
            surface.RequestChunkActive(chunkB);

            var handle = surface.ScheduleUpdateFields(goals, chunkRebuildBudget: 2, allowAmortizedDensityRefresh: true);
            try
            {
                Assert.That(surface.LastUpdatedChunkCount, Is.EqualTo(2));
                Assert.That(
                    surface.AreLastScheduledSeedsValid(),
                    Is.True,
                    "Scheduled seeds must never reference an evicted dynamic chunk pointer"
                );
                Assert.That(surface.IsDynamicChunkActive(chunkA), Is.True);
                Assert.That(surface.IsDynamicChunkPinned(chunkA), Is.True);
                Assert.That(surface.IsDynamicChunkActive(chunkB), Is.True);
                Assert.That(surface.IsDynamicChunkPinned(chunkB), Is.True);
                Assert.That(
                    surface.IsDynamicChunkActive(chunkN),
                    Is.False,
                    "Oldest unrequested neighbor N should be evicted in Pass 1 before Pass 2 seed capture"
                );
                Assert.That(surface.IsDynamicChunkPinned(chunkN), Is.False);
            }
            finally
            {
                handle.Complete();
                surface.CompletePendingFieldJobs();
            }

            Assert.That(surface.PinnedDynamicChunkCount, Is.EqualTo(0));
        }

        [Test]
        public void SurfaceSparseFlowField_StL01_UpstreamNeighborSeedIsPinnedUntilComplete()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(2, 0, 0));
            // 3 contiguous identical-size floor chunks: G=(0,0,0) -> N=(1,0,0) -> A=(2,0,0)
            vol.SetStaticBox(new int3(0, 0, 0), new int3(47, 0, 15), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var chunkG = new int3(0, 0, 0);
            var chunkN = new int3(1, 0, 0);
            var chunkA = new int3(2, 0, 0);
            var goalPos = new float3(8.5f, 1.05f, 8.5f);

            using var scratch = new CrowdScratchPool();
            var oneChunkBytes = MeasureSingleChunkDynamicBytes(vol, scratch, chunkG, goalPos);
            var caps = CreateCapsWithSurfaceLruBytes(oneChunkBytes * 3L);

            using var goals = new CrowdGoalSlotManager(16);
            goals.SetGoals(
                new[] { CrowdGoalDescriptor.Create(1, new NavVec3(goalPos.x, goalPos.y, goalPos.z)).WithPriority(200) }
            );

            using var surface = new SurfaceSparseFlowField(
                vol,
                AgentProfile.Surface(),
                scratch,
                caps,
                enablePhysicsRaycast: false,
                physicsLayerMask: 0
            );
            surface.BuildInitialAllStaticChunks();

            // Integrate G and N first.
            surface.BeginFrame();
            surface.RequestChunkActive(chunkG);
            surface.RequestChunkActive(chunkN);
            surface.UpdateFields(goals, chunkRebuildBudget: 4);
            Assert.That(surface.ActiveDynamicChunkCount, Is.EqualTo(2));

            // Request only A so N stays unrequested and oldest, yet survives as A's upstream border seed source.
            surface.BeginFrame();
            surface.RequestChunkActive(chunkA);
            var handle = surface.ScheduleUpdateFields(goals, chunkRebuildBudget: 1);
            try
            {
                Assert.That(surface.LastUpdatedChunkCount, Is.EqualTo(1));
                Assert.That(surface.IsDynamicChunkActive(chunkN), Is.True);
                Assert.That(
                    surface.IsDynamicChunkPinned(chunkN),
                    Is.True,
                    "Upstream neighbor N referenced by NeighborDistPtr must be pinned until wave completion"
                );
                Assert.That(surface.IsDynamicChunkActive(chunkA), Is.True);
                Assert.That(surface.IsDynamicChunkPinned(chunkA), Is.True);
                Assert.That(surface.AreLastScheduledSeedsValid(), Is.True);
            }
            finally
            {
                handle.Complete();
                surface.CompletePendingFieldJobs();
            }

            Assert.That(surface.PinnedDynamicChunkCount, Is.EqualTo(0));
            Assert.That(surface.IsDynamicChunkPinned(chunkN), Is.False);
        }

        [Test]
        public void SurfaceSparseFlowField_StL01_PinnedWaveCapacityOverflow_DoesNotEvictEarlierWaveTargets()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(2, 0, 0));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(47, 0, 15), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var c0 = new int3(0, 0, 0);
            var c1 = new int3(1, 0, 0);
            var c2 = new int3(2, 0, 0);
            var goalPos = new float3(8.5f, 1.05f, 8.5f);

            using var scratch = new CrowdScratchPool();
            var oneChunkBytes = MeasureSingleChunkDynamicBytes(vol, scratch, c0, goalPos);
            var caps = CreateCapsWithSurfaceLruBytes(oneChunkBytes * 2L);

            using var goals = new CrowdGoalSlotManager(16);
            goals.SetGoals(
                new[] { CrowdGoalDescriptor.Create(1, new NavVec3(goalPos.x, goalPos.y, goalPos.z)).WithPriority(200) }
            );

            using var surface = new SurfaceSparseFlowField(
                vol,
                AgentProfile.Surface(),
                scratch,
                caps,
                enablePhysicsRaycast: false,
                physicsLayerMask: 0
            );
            surface.BuildInitialAllStaticChunks();

            // Request 3 chunks with budget=3 under a 2-chunk cap: first 2 targets stay pinned and must not be evicted.
            surface.BeginFrame();
            surface.RequestChunkActive(c0);
            surface.RequestChunkActive(c1);
            surface.RequestChunkActive(c2);
            var handle = surface.ScheduleUpdateFields(goals, chunkRebuildBudget: 3);
            try
            {
                Assert.That(surface.ActiveDynamicChunkCount, Is.EqualTo(2));
                Assert.That(surface.IsDynamicChunkActive(c0), Is.True);
                Assert.That(surface.IsDynamicChunkActive(c1), Is.True);
                Assert.That(surface.IsDynamicChunkPinned(c0), Is.True);
                Assert.That(surface.IsDynamicChunkPinned(c1), Is.True);
                Assert.That(surface.IsDynamicChunkActive(c2), Is.False);
                Assert.That(surface.LruEvictionsThisFrame, Is.EqualTo(0));
                Assert.That(surface.AreLastScheduledSeedsValid(), Is.True);
            }
            finally
            {
                handle.Complete();
                surface.CompletePendingFieldJobs();
            }

            Assert.That(surface.PinnedDynamicChunkCount, Is.EqualTo(0));
        }

        private static long MeasureSingleChunkDynamicBytes(
            VoxelVolumeData vol,
            CrowdScratchPool scratch,
            int3 chunkCoord,
            float3 goalPos
        )
        {
            using var goals = new CrowdGoalSlotManager(16);
            goals.SetGoals(
                new[] { CrowdGoalDescriptor.Create(1, new NavVec3(goalPos.x, goalPos.y, goalPos.z)).WithPriority(200) }
            );
            using var probe = new SurfaceSparseFlowField(
                vol,
                AgentProfile.Surface(),
                scratch,
                CrowdMemoryTracker.ResolveCaps(CrowdMemoryTier.Tier1Budget64MiB, useGround32x32Fallback: false),
                enablePhysicsRaycast: false,
                physicsLayerMask: 0
            );
            probe.BuildInitialAllStaticChunks();
            probe.BeginFrame();
            probe.RequestChunkActive(chunkCoord);
            probe.UpdateFields(goals, chunkRebuildBudget: 1);
            Assert.That(probe.ActiveDynamicChunkCount, Is.EqualTo(1));
            Assert.That(probe.DynamicMemoryBytes, Is.GreaterThan(0L));
            return probe.DynamicMemoryBytes;
        }

        private static CrowdTierCaps CreateCapsWithSurfaceLruBytes(long surfaceLruMaxBytes)
        {
            var baseCaps = CrowdMemoryTracker.ResolveCaps(
                CrowdMemoryTier.Tier1Budget64MiB,
                useGround32x32Fallback: false
            );
            return new CrowdTierCaps(
                totalBudgetBytes: baseCaps.TotalBudgetBytes,
                sharedMaxBytes: baseCaps.SharedMaxBytes,
                sharedMaxIsExclusive: baseCaps.SharedMaxIsExclusive,
                sharedOtherMaxBytes: baseCaps.SharedOtherMaxBytes,
                groundMaxLruTiles: baseCaps.GroundMaxLruTiles,
                groundLruMaxBytes: baseCaps.GroundLruMaxBytes,
                groundStaticMaxBytes: baseCaps.GroundStaticMaxBytes,
                groundTotalMaxBytes: baseCaps.GroundTotalMaxBytes,
                surfaceStaticMaxBytes: baseCaps.SurfaceStaticMaxBytes,
                surfaceLruMaxBytes: surfaceLruMaxBytes,
                surfaceTotalStrictCapBytes: baseCaps.SurfaceTotalStrictCapBytes,
                airMaxBytes: baseCaps.AirMaxBytes
            );
        }
    }
}
