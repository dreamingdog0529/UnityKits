using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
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
    }
}
