using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Crowd;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class CrowdSharedFoundationTests
    {
        [Test]
        public void CrowdGoalSlotManager_AssignsTop4ByPriorityAndFallsBackOverflowToSlot0()
        {
            using var manager = new CrowdGoalSlotManager(maxGoals: 16);
            var goals = new CrowdGoalDescriptor[8];
            for (var i = 0; i < 8; i++)
            {
                // Intentionally mix priorities with a tie at priority 200 to verify lower GoalId tie-breaking
                byte prio = i switch
                {
                    5 => 250,
                    2 => 200,
                    6 => 200,
                    1 => 180,
                    4 => 150,
                    _ => 100,
                };
                goals[i] = CrowdGoalDescriptor.Create(i, new NavVec3(i * 10f, 1f, 0f)).WithPriority(prio);
            }

            manager.SetGoals(goals);
            Assert.That(manager.ActiveGoalCount, Is.EqualTo(8));
            Assert.That(manager.ResolveSlotForGoalId(5), Is.EqualTo(1));
            Assert.That(manager.ResolveSlotForGoalId(2), Is.EqualTo(2));
            Assert.That(manager.ResolveSlotForGoalId(6), Is.EqualTo(3));
            Assert.That(manager.ResolveSlotForGoalId(1), Is.EqualTo(4));

            // Overflow goals 5..8 and wildcard -1 must route to multi-source Slot 0
            Assert.That(manager.ResolveSlotForGoalId(4), Is.EqualTo(CrowdGoalSlotManager.AllGoalsSlot));
            Assert.That(manager.ResolveSlotForGoalId(0), Is.EqualTo(CrowdGoalSlotManager.AllGoalsSlot));
            Assert.That(manager.ResolveSlotForGoalId(-1), Is.EqualTo(CrowdGoalSlotManager.AllGoalsSlot));

            // Moving a goal within move hysteresis does not bump slot version
            var slot1Ver = manager.GetSlotVersion(1);
            goals[5] = CrowdGoalDescriptor.Create(5, new NavVec3(50.05f, 1f, 0f)).WithPriority(250);
            manager.SetGoals(goals);
            Assert.That(manager.GetSlotVersion(1), Is.EqualTo(slot1Ver));

            // Moving beyond 0.25m bumps only the affected slots
            goals[5] = CrowdGoalDescriptor.Create(5, new NavVec3(52.0f, 1f, 0f)).WithPriority(250);
            manager.SetGoals(goals);
            Assert.That(manager.GetSlotVersion(1), Is.Not.EqualTo(slot1Ver));
        }

        [Test]
        public void CrowdLruPool_EnforcesBothEntryCapAndByteCap_AndTracksEvictions()
        {
            var pool = new CrowdLruPool<int>(maxEntries: 4, maxBytes: 1000L);
            var evicted = new List<(int Key, int PayloadIndex)>();

            pool.TouchOrInsert(1, payloadIndex: 10, byteSize: 400L, evicted);
            pool.TouchOrInsert(2, payloadIndex: 20, byteSize: 400L, evicted);
            Assert.That(pool.ActiveCount, Is.EqualTo(2));
            Assert.That(pool.ActiveBytes, Is.EqualTo(800L));
            Assert.That(pool.EvictionsThisFrame, Is.EqualTo(0));

            // Touch key 1 so key 2 becomes LRU; inserting 400B exceeds 1000B cap and must evict key 2
            Assert.That(pool.TryGetAndTouch(1, out var p1), Is.True);
            Assert.That(p1, Is.EqualTo(10));

            pool.TouchOrInsert(3, payloadIndex: 30, byteSize: 400L, evicted);
            Assert.That(evicted.Count, Is.EqualTo(1));
            Assert.That(evicted[0].Key, Is.EqualTo(2));
            Assert.That(pool.ActiveCount, Is.EqualTo(2));
            Assert.That(pool.ActiveBytes, Is.EqualTo(800L));
            Assert.That(pool.EvictionsThisFrame, Is.EqualTo(1));
        }

        [Test]
        public void CrowdScratchPool_AllocatesExactFixed3MiBAndSlicesCleanly()
        {
            using var pool = new CrowdScratchPool();
            Assert.That(pool.AllocatedBytes, Is.EqualTo(3 * 1024 * 1024));

            var slice = pool.GetSlotSlice<int>(slotIndex: 0, byteOffsetWithinSlot: 0, elementCount: 1024);
            slice[0] = 42;
            slice[1023] = 99;
            Assert.That(slice[0], Is.EqualTo(42));
            Assert.That(slice[1023], Is.EqualTo(99));

            Assert.Throws<ArgumentOutOfRangeException>(() => pool.GetSlotSlice<int>(16, 0, 1));
        }

        [Test]
        public void CrowdDialQueue_DecreaseKeyUnlinksWithoutCyclesAndPopsMonotonically()
        {
            const int nodeCount = 16;
            var heads = new NativeArray<int>(CrowdDialQueue.BucketCount, Allocator.Temp);
            var prev = new NativeArray<int>(nodeCount, Allocator.Temp);
            var next = new NativeArray<int>(nodeCount, Allocator.Temp);
            var inBucket = new NativeArray<int>(nodeCount, Allocator.Temp);
            var dist = new NativeArray<int>(nodeCount, Allocator.Temp);

            try
            {
                var q = CrowdDialQueue.Initialize(heads, prev, next, inBucket, nodeCount);
                for (var i = 0; i < nodeCount; i++)
                {
                    dist[i] = 100 + i * 5;
                    q.PushOrDecrease(i, dist[i]);
                }

                // Trigger repeated decrease-key across buckets to verify unlink safety
                dist[12] = 5;
                q.PushOrDecrease(12, 5);
                dist[7] = 15;
                q.PushOrDecrease(7, 15);
                dist[12] = 2;
                q.PushOrDecrease(12, 2);

                var popped = 0;
                var prevDist = -1;
                while (q.Count > 0 && popped <= nodeCount)
                {
                    var u = q.PopMin();
                    Assert.That(u, Is.GreaterThanOrEqualTo(0));
                    Assert.That(dist[u], Is.GreaterThanOrEqualTo(prevDist));
                    prevDist = dist[u];
                    popped++;
                }

                Assert.That(popped, Is.EqualTo(nodeCount));
            }
            finally
            {
                heads.Dispose();
                prev.Dispose();
                next.Dispose();
                inBucket.Dispose();
                dist.Dispose();
            }
        }

        [Test]
        public void CrowdSpatialHashTable_2DAnd3D_GroupAgentsIntoExactRanges()
        {
            var pos = new NativeArray<float3>(4, Allocator.TempJob);
            var act = new NativeArray<byte>(4, Allocator.TempJob);
            using var hash2D = new CrowdSpatialHashTable(is2D: true, initialCapacity: 16);
            using var hash3D = new CrowdSpatialHashTable(is2D: false, initialCapacity: 16);

            try
            {
                // Agents 0 and 1 share XZ cell (1, 1) at different Y heights (y=1 vs y=10)
                pos[0] = new float3(2.5f, 1.0f, 2.5f);
                pos[1] = new float3(2.8f, 10.0f, 2.2f);
                pos[2] = new float3(10.5f, 1.0f, 10.5f);
                pos[3] = new float3(2.5f, 1.0f, 2.5f);
                act[0] = 1;
                act[1] = 1;
                act[2] = 1;
                act[3] = 0;

                hash2D.ScheduleRebuild(pos, act, 4, invCellSize: 0.5f).Complete();
                hash3D.ScheduleRebuild(pos, act, 4, invCellSize: 0.5f).Complete();

                var key2D = CrowdSpatialHashKey.Pack2D(CrowdSpatialHashKey.WorldToCell2D(pos[0], 0.5f));
                Assert.That(hash2D.CellRangesReadOnly.TryGetValue(key2D, out var r2D), Is.True);
                Assert.That(r2D.y, Is.EqualTo(2), "2D XZ hash must group both heights and exclude inactive agent 3");

                var key3D = CrowdSpatialHashKey.Pack3D(CrowdSpatialHashKey.WorldToCell3D(pos[0], 0.5f));
                Assert.That(hash3D.CellRangesReadOnly.TryGetValue(key3D, out var r3D), Is.True);
                Assert.That(r3D.y, Is.EqualTo(1), "3D hash must separate y=1 and y=10 into distinct cells");
            }
            finally
            {
                pos.Dispose();
                act.Dispose();
            }
        }

        [Test]
        public void VoxelVolumeBurstDestruction_MatchesLegacyChamferAndMaintainsHpaReadCompatibility()
        {
            using var legacyVol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 1));
            using var burstVol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 1));

            // Flat floor + divider wall across 2x1x2 chunks
            legacyVol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 31), VoxelOccupancy.SolidStatic);
            legacyVol.SetStaticBox(new int3(15, 1, 0), new int3(16, 6, 31), VoxelOccupancy.SolidStatic);
            legacyVol.RebuildAllDerivedFields();

            burstVol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 31), VoxelOccupancy.SolidStatic);
            burstVol.SetStaticBox(new int3(15, 1, 0), new int3(16, 6, 31), VoxelOccupancy.SolidStatic);
            burstVol.RebuildAllDerivedFields();

            // Carve doorway through the wall in both volumes
            for (var z = 12; z <= 19; z++)
            {
                for (var y = 1; y <= 4; y++)
                {
                    for (var x = 15; x <= 16; x++)
                    {
                        var coord = new int3(x, y, z);
                        var chunk = VoxelMathUnity.VoxelToChunk(coord);
                        var dynIdx = legacyVol.EnsureDynamicAllocated(chunk);
                        var morton = VoxelMathUnity.EncodeMorton(VoxelMathUnity.VoxelToLocal(coord));
                        legacyVol.DynamicVoxels[dynIdx * VoxelGridCoord.VoxelsPerChunk + morton] = VoxelCell.EmptyAir;
                    }
                }
            }

            var all4 = new NativeArray<int3>(4, Allocator.TempJob);
            using var destQueue = new CrowdDestructionQueue();
            try
            {
                all4[0] = new int3(0, 0, 0);
                all4[1] = new int3(1, 0, 0);
                all4[2] = new int3(0, 0, 1);
                all4[3] = new int3(1, 0, 1);

                legacyVol.RebuildDerivedFieldsForChunks(all4, syncToStatic: false);

                destQueue.EnqueueBoxDestruction(
                    burstVol,
                    new int3(15, 1, 12),
                    new int3(16, 4, 19),
                    VoxelOccupancy.Empty
                );
                // Frame-0 Occupancy is immediately readable before Chamfer runs
                Assert.That(burstVol.GetDynamicCell(new int3(15, 2, 15)).IsEmpty, Is.True);
                Assert.That(destQueue.PendingChunkCount, Is.EqualTo(4));

                var batch = destQueue.DequeueRebuildBatch(4);
                burstVol.RebuildDerivedChunksBurst(batch, syncToStatic: false);
                Assert.That(destQueue.PendingChunkCount, Is.EqualTo(0));

                // Verify doorway cells have identical Occupancy and SurfaceMask
                for (var z = 12; z <= 19; z++)
                {
                    for (var y = 1; y <= 4; y++)
                    {
                        for (var x = 14; x <= 17; x++)
                        {
                            var v = new int3(x, y, z);
                            var lc = legacyVol.GetDynamicCell(v);
                            var bc = burstVol.GetDynamicCell(v);
                            Assert.That(bc.Occupancy, Is.EqualTo(lc.Occupancy), $"Occupancy mismatch at {v}");
                            Assert.That(bc.SurfaceMask, Is.EqualTo(lc.SurfaceMask), $"SurfaceMask mismatch at {v}");
                        }
                    }
                }

                // Verify existing HpaPortalGraph maintains full read compatibility after Burst destruction
                using var hpa = new HpaPortalGraph();
                hpa.RebuildAll(burstVol);
                var batchList = new List<int3>(batch.Length);
                for (var i = 0; i < batch.Length; i++)
                {
                    batchList.Add(batch[i]);
                }

                hpa.RebuildLocalChunks(burstVol, batchList);
                Assert.That(hpa.PortalCount, Is.GreaterThan(0));
            }
            finally
            {
                all4.Dispose();
            }
        }

        [Test]
        public void CrowdNavigationWorld_FrozenPhaseFContract_ValidatesHandlesGoalsDeltaTimeAndDisposal()
        {
            var settingsA = new CrowdWorldSettings();
            var volA = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 1));
            var volB = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 1));
            using var worldA = new CrowdNavigationWorld(volA, ownsVolume: true, settings: settingsA);
            using var worldB = new CrowdNavigationWorld(volB, ownsVolume: true);

            // External mutation of Settings clone must not mutate internal world settings
            var returnedSettings = worldA.Settings;
            returnedSettings.AirMaxExpandedNodes = 128;
            Assert.That(worldA.Settings.AirMaxExpandedNodes, Is.EqualTo(CrowdWorldSettings.DefaultAirMaxExpandedNodes));

            // Default descriptor rejected
            CrowdAgentDescriptor defaultAgent = default;
            Assert.Throws<ArgumentException>(() => worldA.AddAgent(in defaultAgent));

            // Cross-world handle rejected
            var profile = AgentProfile.Ground();
            var desc = CrowdAgentDescriptor.Create(in profile, new NavVec3(4f, 1f, 4f));
            var handleA = worldA.AddAgent(in desc);
            Assert.That(worldB.TryGetAgentState(handleA, out _), Is.False);
            Assert.That(worldB.RemoveAgent(handleA), Is.False);
            Assert.That(worldB.SetAgentGoal(handleA, 1), Is.False);
            Assert.That(worldB.SetAgentPosition(handleA, new NavVec3(5f, 1f, 5f)), Is.False);

            // Invalid GoalId & non-finite position rejected
            Assert.Throws<ArgumentOutOfRangeException>(() => worldA.SetAgentGoal(handleA, -2));
            Assert.Throws<ArgumentException>(() => worldA.SetAgentPosition(handleA, new NavVec3(float.NaN, 0f, 0f)));

            // SetGoals: duplicate GoalId / uninitialized / overflow keep previous goals unchanged
            worldA.SetGoals(new[] { CrowdGoalDescriptor.Create(1, new NavVec3(8f, 1f, 8f)) });
            Assert.That(worldA.ActiveGoalCount, Is.EqualTo(1));

            Assert.Throws<ArgumentException>(() =>
                worldA.SetGoals(
                    new[]
                    {
                        CrowdGoalDescriptor.Create(2, new NavVec3(6f, 1f, 6f)),
                        CrowdGoalDescriptor.Create(2, new NavVec3(7f, 1f, 7f)),
                    }
                )
            );
            Assert.That(worldA.ActiveGoalCount, Is.EqualTo(1));

            Assert.Throws<ArgumentException>(() => worldA.SetGoals(new CrowdGoalDescriptor[] { default }));
            Assert.That(worldA.ActiveGoalCount, Is.EqualTo(1));

            // Empty SetGoals equals ClearGoals
            worldA.SetGoals(ReadOnlySpan<CrowdGoalDescriptor>.Empty);
            Assert.That(worldA.ActiveGoalCount, Is.EqualTo(0));

            // DeltaTime validation
            Assert.Throws<ArgumentOutOfRangeException>(() => worldA.Step(0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => worldA.Step(-0.01f));
            Assert.Throws<ArgumentOutOfRangeException>(() => worldA.Step(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => worldA.Step(0.2f));

            // Valid step + CompletePendingPhysicsQueries + metrics StepId
            worldA.CompletePendingPhysicsQueries();
            worldA.Step(1f / 60f);
            Assert.That(worldA.LastMetrics.StepId, Is.EqualTo(1L));
            Assert.That(
                worldA.LastMetrics.TotalPeakMemoryBytes,
                Is.GreaterThanOrEqualTo(worldA.LastMetrics.TotalMemoryBytes)
            );

            // Double dispose safe; post-dispose throws ObjectDisposedException
            worldA.Dispose();
            worldA.Dispose();
            Assert.Throws<ObjectDisposedException>(() => worldA.Step(1f / 60f));
        }

        [Test]
        public void CrowdScratchPool_SeparatesThreeModesAndDetectsDoubleLease()
        {
            using var pool = new CrowdScratchPool();
            Assert.That(pool.AllocatedBytes, Is.EqualTo(CrowdScratchPool.TotalBytes));
            Assert.That(
                pool.GroundBuffer.Length,
                Is.EqualTo(CrowdScratchPool.GroundSlotCount * CrowdScratchPool.BytesPerSlot)
            );
            Assert.That(
                pool.SurfaceBuffer.Length,
                Is.EqualTo(CrowdScratchPool.SurfaceSlotCount * CrowdScratchPool.BytesPerSlot)
            );
            Assert.That(
                pool.AirBuffer.Length,
                Is.EqualTo(CrowdScratchPool.AirSlotCount * CrowdScratchPool.BytesPerSlot)
            );

            pool.BeginModeLease(LocomotionMode.Ground);
            pool.BeginModeLease(LocomotionMode.Surface);
            pool.BeginModeLease(LocomotionMode.Air);
            Assert.Throws<InvalidOperationException>(() => pool.BeginModeLease(LocomotionMode.Ground));
            Assert.Throws<InvalidOperationException>(() => pool.BeginModeLease(LocomotionMode.Surface));
            Assert.Throws<InvalidOperationException>(() => pool.BeginModeLease(LocomotionMode.Air));

            pool.EndModeLease(LocomotionMode.Ground);
            pool.BeginModeLease(LocomotionMode.Ground);
            pool.EndModeLease(LocomotionMode.Ground);
            pool.EndModeLease(LocomotionMode.Surface);
            pool.EndModeLease(LocomotionMode.Air);

            var gSlice = pool.GetSlotSlice<int>(CrowdScratchPool.GroundSlotGlobalIndex, 0, 4);
            var sSlice = pool.GetSlotSlice<int>(CrowdScratchPool.SurfaceSlotGlobalIndex, 0, 4);
            var aSlice = pool.GetSlotSlice<int>(CrowdScratchPool.AirFirstSlotGlobalIndex + 13, 0, 4);
            gSlice[0] = 111;
            sSlice[0] = 222;
            aSlice[0] = 333;
            Assert.That(gSlice[0], Is.EqualTo(111));
            Assert.That(sSlice[0], Is.EqualTo(222));
            Assert.That(aSlice[0], Is.EqualTo(333));
        }

        [Test]
        public void CrowdGoalSlotManager_TieBreaksByDecoyBeforeId_TracksCumulativeMovesAndPresenceGen()
        {
            using var manager = new CrowdGoalSlotManager(maxGoals: 16);
            var normalLowId = CrowdGoalDescriptor.Create(1, new NavVec3(10f, 1f, 0f)).WithPriority(200);
            var decoyHighId = new CrowdGoalDescriptor(99, new NavVec3(20f, 1f, 0f), priority: 200, isDecoy: true);

            // Tie at priority 200: IsDecoy=true must win Slot 1 over lower GoalId
            manager.SetGoals(new[] { normalLowId, decoyHighId });
            Assert.That(manager.ResolveSlotForGoalId(99), Is.EqualTo(1));
            Assert.That(manager.ResolveSlotForGoalId(1), Is.EqualTo(2));

            // Reversing input order alone must not bump slot versions
            var v0 = manager.GetSlotVersion(0);
            var v1 = manager.GetSlotVersion(1);
            var v2 = manager.GetSlotVersion(2);
            manager.SetGoals(new[] { decoyHighId, normalLowId });
            Assert.That(manager.GetSlotVersion(0), Is.EqualTo(v0));
            Assert.That(manager.GetSlotVersion(1), Is.EqualTo(v1));
            Assert.That(manager.GetSlotVersion(2), Is.EqualTo(v2));

            // Repeated 0.06m moves (5 steps = 0.30m > 0.25m) must dirty Slot 1 cumulatively
            var pos = 20f;
            for (var i = 0; i < 5; i++)
            {
                pos += 0.06f;
                decoyHighId = new CrowdGoalDescriptor(99, new NavVec3(pos, 1f, 0f), priority: 200, isDecoy: true);
                manager.SetGoals(new[] { decoyHighId, normalLowId });
            }

            Assert.That(manager.GetSlotVersion(1), Is.Not.EqualTo(v1));

            // Remove and re-add same GoalId must bump PresenceGeneration and Slot version
            var genBefore = manager.GetGoalPresenceGeneration(99);
            manager.SetGoals(new[] { normalLowId });
            var v1AfterRemove = manager.GetSlotVersion(1);
            manager.SetGoals(new[] { decoyHighId, normalLowId });
            Assert.That(manager.GetGoalPresenceGeneration(99), Is.GreaterThan(genBefore));
            Assert.That(manager.GetSlotVersion(1), Is.Not.EqualTo(v1AfterRemove));
        }

        [Test]
        public void CrowdMemoryTracker_TracksConcurrentPeakBorrowAliasAndTier3Boundaries()
        {
            var tracker = new CrowdMemoryTracker(CrowdMemoryTier.Tier3BandBBudget128MiB, useGround32x32Fallback: false);
            var id1 = tracker.RecordAllocation(CrowdMemoryOwner.SharedCells, 40L * CrowdMemoryTracker.BytesPerMiB);
            var id2 = tracker.RecordReallocation(
                id1,
                CrowdMemoryOwner.SharedCells,
                40L * CrowdMemoryTracker.BytesPerMiB
            );
            Assert.That(tracker.LedgerTotalBytes, Is.EqualTo(40L * CrowdMemoryTracker.BytesPerMiB));
            Assert.That(tracker.LedgerPeakTotalBytes, Is.EqualTo(80L * CrowdMemoryTracker.BytesPerMiB));
            Assert.That(tracker.RegisterBorrowAlias(id2), Is.True);
            Assert.That(tracker.LedgerTotalBytes, Is.EqualTo(40L * CrowdMemoryTracker.BytesPerMiB));
            Assert.That(tracker.RecordFree(id2), Is.True);
            Assert.That(tracker.LedgerTotalBytes, Is.EqualTo(0L));

            Assert.That(CrowdMemoryTracker.ClassifyTier3Band(3712), Is.EqualTo(CrowdTier3Band.BandA));
            Assert.That(CrowdMemoryTracker.ClassifyTier3Band(3713), Is.EqualTo(CrowdTier3Band.BandB));
            Assert.That(CrowdMemoryTracker.ClassifyTier3Band(4223), Is.EqualTo(CrowdTier3Band.BandB));
            Assert.That(CrowdMemoryTracker.ClassifyTier3Band(4224), Is.EqualTo(CrowdTier3Band.Stop));
        }

        [Test]
        public void CrowdNavigationWorld_PreCreationValidation_RejectsInvalid075BoundsAndProtectsBorrowedParent()
        {
            // 0.75m 512x96x512 must be rejected before crowd allocation
            using (
                var huge075 = new VoxelVolumeData(
                    0.75f,
                    float3.zero,
                    int3.zero,
                    new int3(42, 7, 42),
                    new float3(512f, 96f, 512f)
                )
            )
            {
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    new CrowdNavigationWorld(huge075, ownsVolume: false, buildInitialStaticTopology: false)
                );
            }

            // 0.75m 1-axis overage (257x64x256) rejected
            using (
                var overAxis075 = new VoxelVolumeData(
                    0.75f,
                    float3.zero,
                    int3.zero,
                    new int3(21, 5, 21),
                    new float3(257f, 64f, 256f)
                )
            )
            {
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    new CrowdNavigationWorld(overAxis075, ownsVolume: false, buildInitialStaticTopology: false)
                );
            }

            // 0.75m 256x64x256 logical size (stored 22x6x22 chunks = 264x72x264m) permitted
            using (
                var valid075 = new VoxelVolumeData(
                    0.75f,
                    float3.zero,
                    int3.zero,
                    new int3(21, 5, 21),
                    new float3(256f, 64f, 256f)
                )
            )
            {
                using var validWorld = new CrowdNavigationWorld(
                    valid075,
                    ownsVolume: false,
                    buildInitialStaticTopology: false
                );
                Assert.That(validWorld.VoxelSize, Is.EqualTo(0.75f));
            }

            // Borrowed PathfindingWorld cannot be disposed while CrowdNavigationWorld is alive
            var parent = new PathfindingWorld(
                new UnityEngine.Bounds(new UnityEngine.Vector3(16f, 8f, 16f), new UnityEngine.Vector3(32f, 16f, 32f)),
                1.0f
            );
            var child = new CrowdNavigationWorld(parent);
            Assert.Throws<InvalidOperationException>(() => parent.Dispose());
            child.Dispose();
            Assert.DoesNotThrow(() => parent.Dispose());

            // Destruction 4-chunk/frame batching: 8 chunks -> [4, 4], 16 chunks -> [4, 4, 4, 4]
            using var vol16 = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(3, 1, 3));
            using var q = new CrowdDestructionQueue();
            q.EnqueueBoxDestruction(vol16, new int3(0, 0, 0), new int3(63, 0, 63), VoxelOccupancy.SolidStatic);
            Assert.That(q.PendingChunkCount, Is.EqualTo(16));
            var batches = new List<int>();
            while (q.HasPendingDestruction)
            {
                batches.Add(q.DequeueRebuildBatch().Length);
            }

            Assert.That(batches, Is.EqualTo(new[] { 4, 4, 4, 4 }));
        }
    }
}
