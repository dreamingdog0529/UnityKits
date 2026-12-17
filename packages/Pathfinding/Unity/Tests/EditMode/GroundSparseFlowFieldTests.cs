using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityKits.Pathfinding.Crowd.Ground;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class GroundSparseFlowFieldTests
    {
        [Test]
        public void GroundSparseFlowField_MultiLayerOverpass_SeparatesLowerAndUpperFlows()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 1));
            // Lower floor at y=0 (air spans at y=1), upper bridge at y=5 (air spans at y=6)
            vol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 31), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(0, 5, 10), new int3(31, 5, 20), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            using var scratch = new CrowdScratchPool();
            using var goals = new CrowdGoalSlotManager(16);
            using var ground = new GroundSparseFlowField(
                vol,
                AgentProfile.Ground(),
                scratch,
                CrowdMemoryTracker.ResolveCaps(CrowdMemoryTier.Tier1Budget64MiB, useGround32x32Fallback: false),
                use32x32Fallback: false
            );
            ground.BuildInitialAllStaticTiles();

            // Place Slot 1 goal on the lower floor and Slot 2 goal on the upper bridge
            goals.SetGoals(
                new[]
                {
                    CrowdGoalDescriptor.Create(1, new NavVec3(28.5f, 1.0f, 15.5f)).WithPriority(200),
                    CrowdGoalDescriptor.Create(2, new NavVec3(2.5f, 6.0f, 15.5f)).WithPriority(180),
                }
            );

            ground.BeginFrame();
            for (var tx = 0; tx <= 1; tx++)
            {
                for (var tz = 0; tz <= 1; tz++)
                {
                    ground.RequestTileActive(new int2(tx, tz));
                }
            }

            ground.UpdateFields(goals, tileRebuildBudget: 8);

            var holdLower = new GroundAgentPortalHold { HeldPortalId = -1 };
            var okLower = ground.TrySampleFlow(
                new float3(4.5f, 1.2f, 15.5f),
                goals.ResolveSlotForGoalId(1),
                goals,
                ref holdLower,
                1f / 60f,
                out var dirLower,
                out _,
                out var snapLowerY
            );
            Assert.That(okLower, Is.True);
            Assert.That(snapLowerY, Is.EqualTo(1.0f).Within(0.01f));
            Assert.That(dirLower.x, Is.GreaterThan(0.5f), "Lower floor must steer +X toward lower goal");

            var holdUpper = new GroundAgentPortalHold { HeldPortalId = -1 };
            var okUpper = ground.TrySampleFlow(
                new float3(26.5f, 6.2f, 15.5f),
                goals.ResolveSlotForGoalId(2),
                goals,
                ref holdUpper,
                1f / 60f,
                out var dirUpper,
                out _,
                out var snapUpperY
            );
            Assert.That(okUpper, Is.True);
            Assert.That(snapUpperY, Is.EqualTo(6.0f).Within(0.01f));
            Assert.That(dirUpper.x, Is.LessThan(-0.5f), "Upper bridge must steer -X toward upper goal");
        }

        [Test]
        public void GroundSparseFlowField_HighCostRegion_DetoursAroundPenaltyZone()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 1));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 31), VoxelOccupancy.SolidStatic);
            // Put expensive area (id=2) across the direct center band
            vol.SetStaticBox(new int3(10, 1, 10), new int3(20, 2, 22), VoxelOccupancy.Empty, areaId: 2);
            vol.RebuildAllDerivedFields();

            var profile = AgentProfile.Ground(areaCosts: default(AreaCostTable).WithMultiplier(2, 12.0f));

            using var scratch = new CrowdScratchPool();
            using var goals = new CrowdGoalSlotManager(16);
            using var ground = new GroundSparseFlowField(
                vol,
                in profile,
                scratch,
                CrowdMemoryTracker.ResolveCaps(CrowdMemoryTier.Tier1Budget64MiB, useGround32x32Fallback: false),
                use32x32Fallback: false
            );
            ground.BuildInitialAllStaticTiles();

            goals.SetGoals(new[] { CrowdGoalDescriptor.Create(0, new NavVec3(26.5f, 1.0f, 15.5f)).WithPriority(200) });
            ground.BeginFrame();
            for (var tx = 0; tx <= 1; tx++)
            {
                for (var tz = 0; tz <= 1; tz++)
                {
                    ground.RequestTileActive(new int2(tx, tz));
                }
            }

            ground.UpdateFields(goals, tileRebuildBudget: 8);

            // Simulate an agent stepping from x=4, z=15 toward x=26, z=15; verify it skirts the expensive z=[10..22] band
            var pos = new float3(4.5f, 1.0f, 15.5f);
            var hold = new GroundAgentPortalHold { HeldPortalId = -1 };
            var enteredHighCost = 0;
            for (var step = 0; step < 80; step++)
            {
                var ok = ground.TrySampleFlow(pos, 1, goals, ref hold, 0.1f, out var dir, out _, out var sy);
                Assert.That(ok, Is.True);
                pos = new float3(pos.x + dir.x * 0.5f, sy, pos.z + dir.z * 0.5f);
                var v = vol.AsReadOnly().WorldToVoxel(pos);
                if (vol.AsReadOnly().GetCell(v).AreaId == 2)
                {
                    enteredHighCost++;
                }

                if (math.distance(pos, new float3(26.5f, 1.0f, 15.5f)) < 2.0f)
                {
                    break;
                }
            }

            Assert.That(math.distance(pos, new float3(26.5f, 1.0f, 15.5f)), Is.LessThan(2.5f));
            Assert.That(enteredHighCost, Is.LessThanOrEqualTo(2), "Flow must route around 12x penalty band");
        }

        [Test]
        public void GroundSparseFlowField_PortalCongestionEma_ReroutesToParallelCorridor()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 1));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 31), VoxelOccupancy.SolidStatic);
            // Wall along x=15..16 with two equal corridors: north (z=24..26) and south (z=5..7)
            vol.SetStaticBox(new int3(15, 1, 0), new int3(16, 4, 31), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(15, 1, 5), new int3(16, 4, 7), VoxelOccupancy.Empty);
            vol.SetStaticBox(new int3(15, 1, 24), new int3(16, 4, 26), VoxelOccupancy.Empty);
            vol.RebuildAllDerivedFields();

            using var scratch = new CrowdScratchPool();
            using var goals = new CrowdGoalSlotManager(16);
            using var ground = new GroundSparseFlowField(
                vol,
                AgentProfile.Ground(),
                scratch,
                CrowdMemoryTracker.ResolveCaps(CrowdMemoryTier.Tier1Budget64MiB, useGround32x32Fallback: false),
                use32x32Fallback: false
            );
            ground.BuildInitialAllStaticTiles();

            goals.SetGoals(new[] { CrowdGoalDescriptor.Create(1, new NavVec3(26.5f, 1.0f, 15.5f)).WithPriority(200) });

            // Saturate the south corridor (z=5..7) with heavy agent density over several frames so EMA ramps up
            for (var frame = 0; frame < 20; frame++)
            {
                ground.BeginFrame();
                for (var tx = 0; tx <= 1; tx++)
                {
                    for (var tz = 0; tz <= 1; tz++)
                    {
                        ground.RequestTileActive(new int2(tx, tz));
                    }
                }

                for (var a = 0; a < 40; a++)
                {
                    ground.StampAgentDensity(new float3(15.5f, 1.0f, 5.5f + (a % 3)));
                }

                ground.DecayDensitiesAndUpdatePortalEma();
                ground.UpdateFields(goals, tileRebuildBudget: 8);
            }

            // From symmetric midpoint (x=10, z=15), agent should bias north (+Z) away from congested south doorway
            var hold = new GroundAgentPortalHold { HeldPortalId = -1 };
            var sampled = ground.TrySampleFlow(
                new float3(10.5f, 1.0f, 15.5f),
                1,
                goals,
                ref hold,
                1f / 60f,
                out var dir,
                out _,
                out _
            );
            Assert.That(sampled, Is.True);
            Assert.That(dir.z, Is.GreaterThan(0.15f), "Congested south portal EMA must divert midpoint agents north");
        }

        [Test]
        public void GroundSparseFlowField_DisconnectedIsland_ResolvesSurrogateAndDestructionOpensBridge()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(2, 0, 0));
            // West island x=0..15, void moat x=16..18, east island x=19..47
            vol.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(19, 0, 0), new int3(47, 0, 15), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            using var scratch = new CrowdScratchPool();
            using var goals = new CrowdGoalSlotManager(16);
            using var ground = new GroundSparseFlowField(
                vol,
                AgentProfile.Ground(),
                scratch,
                CrowdMemoryTracker.ResolveCaps(CrowdMemoryTier.Tier1Budget64MiB, useGround32x32Fallback: false),
                use32x32Fallback: false
            );
            ground.BuildInitialAllStaticTiles();

            // Goal is on east island (x=40), agent is on west island (x=4): surrogate should pull agent to x=15 edge
            goals.SetGoals(new[] { CrowdGoalDescriptor.Create(1, new NavVec3(40.5f, 1.0f, 8.5f)).WithPriority(200) });
            ground.BeginFrame();
            ground.RequestTileActive(new int2(0, 0));
            ground.RequestTileActive(new int2(1, 0));
            ground.RequestTileActive(new int2(2, 0));
            ground.UpdateFields(goals, tileRebuildBudget: 8);

            var hold = new GroundAgentPortalHold { HeldPortalId = -1 };
            var okBefore = ground.TrySampleFlow(
                new float3(4.5f, 1.0f, 8.5f),
                1,
                goals,
                ref hold,
                1f / 60f,
                out var dirBefore,
                out _,
                out _
            );
            Assert.That(okBefore, Is.True, "Disconnected island must receive surrogate flow toward closest edge");
            Assert.That(dirBefore.x, Is.GreaterThan(0.5f), "Surrogate on west island must steer +X toward east goal");

            // Now build a bridge via Burst destruction path and verify incremental RebuildForChunks merges islands
            var dirty = new NativeList<int3>(8, Allocator.Temp);
            try
            {
                vol.ApplyOccupancyBoxImmediate(
                    new int3(16, 0, 6),
                    new int3(18, 0, 10),
                    VoxelOccupancy.SolidStatic,
                    areaId: 0,
                    dirty
                );
                vol.RebuildDerivedChunksBurst(dirty.AsArray(), syncToStatic: false);
                ground.RebuildForChunks(dirty.AsArray());
            }
            finally
            {
                dirty.Dispose();
            }

            ground.BeginFrame();
            ground.RequestTileActive(new int2(0, 0));
            ground.RequestTileActive(new int2(1, 0));
            ground.RequestTileActive(new int2(2, 0));
            ground.UpdateFields(goals, tileRebuildBudget: 8);

            var okBridge = ground.TrySampleFlow(
                new float3(17.5f, 1.0f, 8.5f),
                1,
                goals,
                ref hold,
                1f / 60f,
                out var dirBridge,
                out _,
                out _
            );
            Assert.That(
                okBridge,
                Is.True,
                "Newly bridged chunk must be immediately traversable after RebuildForChunks"
            );
            Assert.That(dirBridge.x, Is.GreaterThan(0.5f));
        }

        [Test]
        public void GroundSparseFlowField_Fallback32x32TileDim_AndFiveIndependentSlotsWork()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 1));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 31), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            using var scratch = new CrowdScratchPool();
            using var goals = new CrowdGoalSlotManager(16);
            using var ground = new GroundSparseFlowField(
                vol,
                AgentProfile.Ground(),
                scratch,
                CrowdMemoryTracker.ResolveCaps(CrowdMemoryTier.Tier3BandBBudget128MiB, useGround32x32Fallback: true),
                use32x32Fallback: true
            );
            Assert.That(ground.TileDim, Is.EqualTo(GroundSparseFlowField.FallbackTileDim));
            ground.BuildInitialAllStaticTiles();

            // 4 cardinal corner goals occupy slots 1..4; slot 0 receives all 4
            goals.SetGoals(
                new[]
                {
                    CrowdGoalDescriptor.Create(10, new NavVec3(29.5f, 1.0f, 15.5f)).WithPriority(240),
                    CrowdGoalDescriptor.Create(11, new NavVec3(2.5f, 1.0f, 15.5f)).WithPriority(230),
                    CrowdGoalDescriptor.Create(12, new NavVec3(15.5f, 1.0f, 29.5f)).WithPriority(220),
                    CrowdGoalDescriptor.Create(13, new NavVec3(15.5f, 1.0f, 2.5f)).WithPriority(210),
                }
            );

            ground.BeginFrame();
            ground.RequestTileActive(new int2(0, 0));
            ground.UpdateFields(goals, tileRebuildBudget: 4);

            var center = new float3(15.5f, 1.0f, 15.5f);
            var hold = new GroundAgentPortalHold { HeldPortalId = -1 };
            Assert.That(
                ground.TrySampleFlow(
                    center,
                    goals.ResolveSlotForGoalId(10),
                    goals,
                    ref hold,
                    0.016f,
                    out var d1,
                    out _,
                    out _
                ),
                Is.True
            );
            Assert.That(
                ground.TrySampleFlow(
                    center,
                    goals.ResolveSlotForGoalId(11),
                    goals,
                    ref hold,
                    0.016f,
                    out var d2,
                    out _,
                    out _
                ),
                Is.True
            );
            Assert.That(
                ground.TrySampleFlow(
                    center,
                    goals.ResolveSlotForGoalId(12),
                    goals,
                    ref hold,
                    0.016f,
                    out var d3,
                    out _,
                    out _
                ),
                Is.True
            );
            Assert.That(
                ground.TrySampleFlow(
                    center,
                    goals.ResolveSlotForGoalId(13),
                    goals,
                    ref hold,
                    0.016f,
                    out var d4,
                    out _,
                    out _
                ),
                Is.True
            );

            Assert.That(d1.x, Is.GreaterThan(0.7f));
            Assert.That(d2.x, Is.LessThan(-0.7f));
            Assert.That(d3.z, Is.GreaterThan(0.7f));
            Assert.That(d4.z, Is.LessThan(-0.7f));

            var overlay = new List<(float3 Position, float3 Direction, float Cost)>();
            ground.CopySampleFlowVectorsForOverlay(1, overlay, stride: 4);
            Assert.That(overlay.Count, Is.GreaterThan(0));
        }

        [UnityTest]
        public IEnumerator GroundSparseFlowField_ClearSlotSurrogateChecked_FirstUpdateZeroGcAndClearsStaleBit()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(3, 0, 3));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(63, 0, 63), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(2, 1, 2), new int3(13, 5, 3), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(2, 1, 12), new int3(13, 5, 13), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(2, 1, 2), new int3(3, 5, 13), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(12, 1, 2), new int3(13, 5, 13), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var caps = CrowdMemoryTracker.ResolveCaps(CrowdMemoryTier.Tier1Budget64MiB, useGround32x32Fallback: false);
            var isolatedPos = new float3(8.5f, 1.0f, 8.5f);
            var outsidePos = new float3(56.5f, 1.0f, 56.5f);
            var isolatedTile = new int2(0, 0);
            var outsideTile = new int2(3, 3);
            const byte slot1Mask = 1 << 1;

            var goalInIsolated = new[]
            {
                CrowdGoalDescriptor
                    .Create(1, new NavVec3(isolatedPos.x, isolatedPos.y, isolatedPos.z))
                    .WithPriority(200),
            };
            var goalOutside = new[]
            {
                CrowdGoalDescriptor.Create(1, new NavVec3(outsidePos.x, outsidePos.y, outsidePos.z)).WithPriority(200),
            };

            // Warm JIT and Burst job caches on a separate instance so the measured instance keeps a brand-new untouched _staticTiles dictionary.
            using (var warmupScratch = new CrowdScratchPool())
            using (var warmupGoals = new CrowdGoalSlotManager(16))
            using (
                var warmupGround = new GroundSparseFlowField(
                    vol,
                    AgentProfile.Ground(),
                    warmupScratch,
                    caps,
                    use32x32Fallback: false
                )
            )
            {
                warmupGround.BuildInitialAllStaticTiles();
                warmupGoals.SetGoals(goalInIsolated);
                warmupGround.BeginFrame();
                warmupGround.RequestTileActive(isolatedTile, slot1Mask);
                warmupGround.RequestTileActive(outsideTile, slot1Mask);
                warmupGround.UpdateFields(warmupGoals, tileRebuildBudget: 8, activeSlotMask: slot1Mask);

                warmupGoals.SetGoals(goalOutside);
                warmupGround.BeginFrame();
                warmupGround.RequestTileActive(outsideTile, slot1Mask);
                warmupGround.UpdateFields(warmupGoals, tileRebuildBudget: 8, activeSlotMask: slot1Mask);

                warmupGround.BeginFrame();
                warmupGround.RequestTileActive(outsideTile, slot1Mask);
                warmupGround.RequestTileActive(isolatedTile, slot1Mask);
                warmupGround.UpdateFields(warmupGoals, tileRebuildBudget: 8, activeSlotMask: slot1Mask);
            }

            using var scratch = new CrowdScratchPool();
            using var goals = new CrowdGoalSlotManager(16);
            using var ground = new GroundSparseFlowField(
                vol,
                AgentProfile.Ground(),
                scratch,
                caps,
                use32x32Fallback: false
            );
            ground.BuildInitialAllStaticTiles();

            const string probeMarkerName = "Crowd.Ground.TestAllocProbe";
            const string firstUpdateMarkerName = "Crowd.Ground.TestFirstUpdate";
            const string goalChangeMarkerName = "Crowd.Ground.TestGoalChangeUpdate";
            const string retryMarkerName = "Crowd.Ground.TestRetryUpdate";

            var probeMarker = new ProfilerMarker(probeMarkerName);
            var firstUpdateMarker = new ProfilerMarker(firstUpdateMarkerName);
            var goalChangeMarker = new ProfilerMarker(goalChangeMarkerName);
            var retryMarker = new ProfilerMarker(retryMarkerName);

            var rawPath = Path.Combine(Path.GetTempPath(), $"ground_clear_surrogate_gc_{Guid.NewGuid():N}.raw");
            var prevEnabled = Profiler.enabled;
            var prevBin = Profiler.enableBinaryLog;
            var prevLog = Profiler.logFile;
            var prevCallstacks = Profiler.enableAllocationCallstacks;

            bool hasDistAfterPhase1;
            uint portalVerBeforeGoalChange;
            uint portalVerAfterGoalChange;
            bool hasDistAfterPhase2;
            uint portalVerAfterPhase3;
            bool hasDistAfterPhase3;
            bool gotResolvedCell;
            ushort resolvedCost;

            try
            {
                try
                {
                    Profiler.enableAllocationCallstacks = true;
                    Profiler.logFile = rawPath;
                    Profiler.enableBinaryLog = true;
                    Profiler.enabled = true;
                    yield return null;

                    // Positive control proves GC.Alloc capture is active in this profile.
                    using (probeMarker.Auto())
                    {
                        var probeBuf = new byte[32];
                        probeBuf[0] = 1;
                        GC.KeepAlive(probeBuf);
                    }

                    yield return null;

                    // Phase 1: First UpdateFields on the fresh instance invokes ClearSlotSurrogateChecked on an untouched _staticTiles dictionary.
                    goals.SetGoals(goalInIsolated);
                    ground.BeginFrame();
                    ground.RequestTileActive(isolatedTile, slot1Mask);
                    ground.RequestTileActive(outsideTile, slot1Mask);
                    using (firstUpdateMarker.Auto())
                    {
                        ground.UpdateFields(goals, tileRebuildBudget: 8, activeSlotMask: slot1Mask);
                    }

                    hasDistAfterPhase1 = ground.HasSlotPortalDistance(1, isolatedPos);
                    portalVerBeforeGoalChange = ground.PortalGraphVersion;
                    yield return null;

                    // Phase 2: Move Goal 1 to already-extracted outside tile (3,3) without requesting tile (0,0).
                    goals.SetGoals(goalOutside);
                    ground.BeginFrame();
                    ground.RequestTileActive(outsideTile, slot1Mask);
                    using (goalChangeMarker.Auto())
                    {
                        ground.UpdateFields(goals, tileRebuildBudget: 8, activeSlotMask: slot1Mask);
                    }

                    portalVerAfterGoalChange = ground.PortalGraphVersion;
                    hasDistAfterPhase2 = ground.HasSlotPortalDistance(1, isolatedPos);
                    yield return null;

                    // Phase 3: Request tile (0,0) again with unchanged goal and portal graph so stale-bit clearing is proven on the same path.
                    ground.BeginFrame();
                    ground.RequestTileActive(outsideTile, slot1Mask);
                    ground.RequestTileActive(isolatedTile, slot1Mask);
                    using (retryMarker.Auto())
                    {
                        ground.UpdateFields(goals, tileRebuildBudget: 8, activeSlotMask: slot1Mask);
                    }

                    portalVerAfterPhase3 = ground.PortalGraphVersion;
                    hasDistAfterPhase3 = ground.HasSlotPortalDistance(1, isolatedPos);
                    gotResolvedCell = ground.TryGetSpanIntegrationCell(
                        isolatedPos,
                        goalSlot: 1,
                        out resolvedCost,
                        out _,
                        out _
                    );
                    yield return null;
                }
                finally
                {
                    Profiler.enabled = false;
                    Profiler.enableBinaryLog = false;
                    Profiler.logFile = string.Empty;
                    Profiler.logFile = prevLog;
                    Profiler.enableBinaryLog = prevBin;
                    Profiler.enableAllocationCallstacks = prevCallstacks;
                    Profiler.enabled = prevEnabled;
                }

                Assert.That(File.Exists(rawPath), Is.True, $"Profiler raw log missing: {rawPath}");
                var extracted = CrowdProfilerRawReader.ExtractRawProfile(rawPath);

                int CountMarkers(string name)
                {
                    var count = 0;
                    for (var i = 0; i < extracted.Markers.Count; i++)
                    {
                        if (string.Equals(extracted.Markers[i].Name, name, StringComparison.Ordinal))
                        {
                            count++;
                        }
                    }

                    return count;
                }

                (int Count, long Bytes, string Detail) SumMarkerGc(string name)
                {
                    var count = 0;
                    var bytes = 0L;
                    var detail = string.Empty;
                    for (var i = 0; i < extracted.Events.Count; i++)
                    {
                        var ev = extracted.Events[i];
                        if (!string.Equals(ev.ActiveMarker, name, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        count++;
                        bytes += ev.Bytes;
                        if (string.IsNullOrEmpty(detail))
                        {
                            detail = ev.Callstack.Count > 0 ? string.Join(" <- ", ev.Callstack) : ev.ParentChain;
                        }
                    }

                    return (count, bytes, detail);
                }

                Assert.That(CountMarkers(probeMarkerName), Is.EqualTo(1), "Positive control marker must be captured");
                var probeGc = SumMarkerGc(probeMarkerName);
                Assert.That(
                    probeGc.Count,
                    Is.GreaterThanOrEqualTo(1),
                    "Positive control probe must record at least one GC.Alloc event"
                );
                Assert.That(
                    probeGc.Bytes,
                    Is.GreaterThanOrEqualTo(32L),
                    $"Positive control probe must record >= 32 B GC.Alloc (got {probeGc.Bytes} B)"
                );

                Assert.That(
                    CountMarkers(firstUpdateMarkerName),
                    Is.EqualTo(1),
                    "Phase 1 FirstUpdate marker must be captured"
                );
                var firstUpdateGc = SumMarkerGc(firstUpdateMarkerName);
                Assert.That(
                    firstUpdateGc.Count,
                    Is.EqualTo(0),
                    $"First UpdateFields on fresh GroundSparseFlowField must record 0 GC.Alloc events (got {firstUpdateGc.Count} allocs, {firstUpdateGc.Bytes} B; first={firstUpdateGc.Detail})"
                );
                Assert.That(
                    firstUpdateGc.Bytes,
                    Is.EqualTo(0L),
                    $"First UpdateFields on fresh GroundSparseFlowField must allocate 0 B (got {firstUpdateGc.Bytes} B; first={firstUpdateGc.Detail})"
                );

                Assert.That(
                    CountMarkers(goalChangeMarkerName),
                    Is.EqualTo(1),
                    "Phase 2 GoalChangeUpdate marker must be captured"
                );
                var goalChangeGc = SumMarkerGc(goalChangeMarkerName);
                Assert.That(
                    goalChangeGc.Bytes,
                    Is.EqualTo(0L),
                    $"Goal-change UpdateFields must allocate 0 B (got {goalChangeGc.Bytes} B; first={goalChangeGc.Detail})"
                );

                Assert.That(
                    CountMarkers(retryMarkerName),
                    Is.EqualTo(1),
                    "Phase 3 RetryUpdate marker must be captured"
                );
                var retryGc = SumMarkerGc(retryMarkerName);
                Assert.That(
                    retryGc.Bytes,
                    Is.EqualTo(0L),
                    $"Surrogate retry UpdateFields must allocate 0 B (got {retryGc.Bytes} B; first={retryGc.Detail})"
                );
            }
            finally
            {
                if (File.Exists(rawPath))
                {
                    File.Delete(rawPath);
                }

                var rawDataPath = rawPath + ".data";
                if (File.Exists(rawDataPath))
                {
                    File.Delete(rawDataPath);
                }
            }

            Assert.That(
                hasDistAfterPhase1,
                Is.True,
                "Isolated room tile (0,0) must be resolved while Goal 1 is inside tile (0,0)"
            );
            Assert.That(
                portalVerAfterGoalChange,
                Is.EqualTo(portalVerBeforeGoalChange),
                "Goal change between already-extracted tiles must keep PortalGraphVersion unchanged"
            );
            Assert.That(
                hasDistAfterPhase2,
                Is.False,
                "Unrequested isolated tile (0,0) must be unresolved immediately after Goal 1 moves outside"
            );
            Assert.That(
                portalVerAfterPhase3,
                Is.EqualTo(portalVerBeforeGoalChange),
                "Requesting already-extracted tile (0,0) must keep PortalGraphVersion unchanged"
            );
            Assert.That(
                hasDistAfterPhase3,
                Is.True,
                "ClearSlotSurrogateChecked must clear stale checked bit so isolated tile (0,0) retries and resolves"
            );
            Assert.That(gotResolvedCell, Is.True);
            Assert.That(
                resolvedCost,
                Is.LessThan(BurstGroundTileIntegrateJob.UnreachableCost),
                "Resolved isolated tile (0,0) must have reachable surrogate integration cost"
            );
        }

        private static CrowdTierCaps CreateCustomGroundLruCaps(int groundMaxLruTiles)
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
                groundMaxLruTiles: groundMaxLruTiles,
                groundLruMaxBytes: baseCaps.GroundLruMaxBytes,
                groundStaticMaxBytes: baseCaps.GroundStaticMaxBytes,
                groundTotalMaxBytes: baseCaps.GroundTotalMaxBytes,
                surfaceStaticMaxBytes: baseCaps.SurfaceStaticMaxBytes,
                surfaceLruMaxBytes: baseCaps.SurfaceLruMaxBytes,
                surfaceTotalStrictCapBytes: baseCaps.SurfaceTotalStrictCapBytes,
                airMaxBytes: baseCaps.AirMaxBytes
            );
        }

        [Test]
        public void GroundSparseFlowField_FullLruWavePreAllocatesBeforeSeeding_PreventsEvictedNeighborPointer()
        {
            // 3 contiguous flat tiles along +X: N=(0,0) [goal], A=(1,0) [existing/recomputed], B=(2,0) [new]
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(2, 0, 0));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(47, 0, 15), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            using var scratch = new CrowdScratchPool();
            using var goals = new CrowdGoalSlotManager(16);
            using var field = new GroundSparseFlowField(
                vol,
                AgentProfile.Ground(),
                scratch,
                CreateCustomGroundLruCaps(groundMaxLruTiles: 2),
                use32x32Fallback: false
            );
            field.BuildInitialAllStaticTiles();

            var tileN = new int2(0, 0);
            var tileA = new int2(1, 0);
            var tileB = new int2(2, 0);
            const byte slot1Mask = 1 << 1;

            goals.SetGoals(new[] { CrowdGoalDescriptor.Create(1, new NavVec3(4.5f, 1.0f, 8.5f)).WithPriority(200) });

            // Fill LRU (cap=2) with N and A integrated; touch A so N is the oldest entry.
            field.BeginFrame();
            field.RequestTileActive(tileN, slot1Mask);
            field.RequestTileActive(tileA, slot1Mask);
            field.UpdateFields(
                goals,
                tileRebuildBudget: 4,
                allowAmortizedDensityRefresh: false,
                activeSlotMask: slot1Mask
            );

            Assert.That(field.ActiveDynamicTileCount, Is.EqualTo(2));
            Assert.That(field.IsDynamicTileActive(tileN), Is.True);
            Assert.That(field.IsDynamicTileActive(tileA), Is.True);
            Assert.That(field.PinnedDynamicTileCount, Is.EqualTo(0));

            // Make A a recompute candidate and request only A (existing) and B (new).
            field.StampAgentDensity(new float3(20.5f, 1.0f, 8.5f));
            field.StampAgentDensity(new float3(20.5f, 1.0f, 8.5f));

            field.BeginFrame();
            field.RequestTileActive(tileA, slot1Mask);
            field.RequestTileActive(tileB, slot1Mask);
            var handle = field.ScheduleUpdateFields(
                goals,
                tileRebuildBudget: 2,
                allowAmortizedDensityRefresh: true,
                activeSlotMask: slot1Mask
            );

            try
            {
                // Before job completion: N is evicted before Pass 2 seeding and all scheduled pointers are valid and pinned.
                Assert.That(field.AreLastScheduledSeedsValid(), Is.True);
                Assert.That(field.IsDynamicTileActive(tileA), Is.True);
                Assert.That(field.IsDynamicTilePinned(tileA), Is.True);
                Assert.That(field.IsDynamicTileActive(tileB), Is.True);
                Assert.That(field.IsDynamicTilePinned(tileB), Is.True);
                Assert.That(field.IsDynamicTileActive(tileN), Is.False);
            }
            finally
            {
                handle.Complete();
                field.CompletePendingFieldJobs();
            }

            Assert.That(field.PinnedDynamicTileCount, Is.EqualTo(0));
            Assert.That(
                field.TryGetSpanIntegrationCell(new float3(20.5f, 1.0f, 8.5f), 1, out var costA, out _, out _),
                Is.True
            );
            Assert.That(costA, Is.LessThan(BurstGroundTileIntegrateJob.UnreachableCost));
            Assert.That(
                field.TryGetSpanIntegrationCell(new float3(36.5f, 1.0f, 8.5f), 1, out var costB, out _, out _),
                Is.True
            );
            Assert.That(costB, Is.LessThan(BurstGroundTileIntegrateJob.UnreachableCost));
        }

        [Test]
        public void GroundSparseFlowField_PinsUpstreamNeighborUntilCompletion_AndNeverEvictsPinnedTargetsOnCapOverflow()
        {
            // Part 1: cap=3 with N=(0,0) [goal/upstream], A=(1,0) [existing/recomputed], B=(2,0) [new], O=(2,2) [non-adjacent]
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(2, 0, 2));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(47, 0, 47), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var tileN = new int2(0, 0);
            var tileA = new int2(1, 0);
            var tileB = new int2(2, 0);
            var tileO = new int2(2, 2);
            const byte slot1Mask = 1 << 1;

            using (var scratch = new CrowdScratchPool())
            using (var goals = new CrowdGoalSlotManager(16))
            using (
                var field = new GroundSparseFlowField(
                    vol,
                    AgentProfile.Ground(),
                    scratch,
                    CreateCustomGroundLruCaps(groundMaxLruTiles: 3),
                    use32x32Fallback: false
                )
            )
            {
                field.BuildInitialAllStaticTiles();
                goals.SetGoals(
                    new[] { CrowdGoalDescriptor.Create(1, new NavVec3(4.5f, 1.0f, 8.5f)).WithPriority(200) }
                );

                // Populate LRU (cap=3) with N, A, and non-adjacent O.
                field.BeginFrame();
                field.RequestTileActive(tileN, slot1Mask);
                field.RequestTileActive(tileA, slot1Mask);
                field.RequestTileActive(tileO, slot1Mask);
                field.UpdateFields(
                    goals,
                    tileRebuildBudget: 4,
                    allowAmortizedDensityRefresh: false,
                    activeSlotMask: slot1Mask
                );

                Assert.That(field.ActiveDynamicTileCount, Is.EqualTo(3));
                Assert.That(field.IsDynamicTileActive(tileN), Is.True);
                Assert.That(field.IsDynamicTileActive(tileA), Is.True);
                Assert.That(field.IsDynamicTileActive(tileO), Is.True);

                // Make A a recompute candidate and request A (existing) + B (new); O is evicted while N survives and is referenced by A.
                field.StampAgentDensity(new float3(20.5f, 1.0f, 8.5f));
                field.StampAgentDensity(new float3(20.5f, 1.0f, 8.5f));

                field.BeginFrame();
                field.RequestTileActive(tileA, slot1Mask);
                field.RequestTileActive(tileB, slot1Mask);
                var handle = field.ScheduleUpdateFields(
                    goals,
                    tileRebuildBudget: 2,
                    allowAmortizedDensityRefresh: true,
                    activeSlotMask: slot1Mask
                );

                try
                {
                    Assert.That(field.AreLastScheduledSeedsValid(), Is.True);
                    Assert.That(field.IsDynamicTileActive(tileO), Is.False);
                    Assert.That(field.IsDynamicTileActive(tileN), Is.True);
                    Assert.That(field.IsDynamicTilePinned(tileN), Is.True);
                    Assert.That(field.IsDynamicTileActive(tileA), Is.True);
                    Assert.That(field.IsDynamicTilePinned(tileA), Is.True);
                    Assert.That(field.IsDynamicTileActive(tileB), Is.True);
                    Assert.That(field.IsDynamicTilePinned(tileB), Is.True);
                    Assert.That(field.PinnedDynamicTileCount, Is.EqualTo(3));
                }
                finally
                {
                    handle.Complete();
                    field.CompletePendingFieldJobs();
                }

                Assert.That(field.PinnedDynamicTileCount, Is.EqualTo(0));
                Assert.That(field.IsDynamicTilePinned(tileN), Is.False);
                Assert.That(
                    field.TryGetSpanIntegrationCell(new float3(20.5f, 1.0f, 8.5f), 1, out var costA, out _, out _),
                    Is.True
                );
                Assert.That(costA, Is.LessThan(BurstGroundTileIntegrateJob.UnreachableCost));
            }

            // Part 2: cap=2 with 3 candidate tiles requested (budget=3); first 2 pinned targets must not be evicted.
            using (var scratch = new CrowdScratchPool())
            using (var goals = new CrowdGoalSlotManager(16))
            using (
                var field = new GroundSparseFlowField(
                    vol,
                    AgentProfile.Ground(),
                    scratch,
                    CreateCustomGroundLruCaps(groundMaxLruTiles: 2),
                    use32x32Fallback: false
                )
            )
            {
                field.BuildInitialAllStaticTiles();
                goals.SetGoals(
                    new[] { CrowdGoalDescriptor.Create(1, new NavVec3(4.5f, 1.0f, 8.5f)).WithPriority(200) }
                );

                field.BeginFrame();
                field.RequestTileActive(tileN, slot1Mask);
                field.RequestTileActive(tileA, slot1Mask);
                field.RequestTileActive(tileB, slot1Mask);
                var handle = field.ScheduleUpdateFields(
                    goals,
                    tileRebuildBudget: 3,
                    allowAmortizedDensityRefresh: false,
                    activeSlotMask: slot1Mask
                );

                try
                {
                    Assert.That(field.AreLastScheduledSeedsValid(), Is.True);
                    Assert.That(field.ActiveDynamicTileCount, Is.EqualTo(2));
                    Assert.That(field.PinnedDynamicTileCount, Is.EqualTo(2));
                    Assert.That(field.IsDynamicTileActive(tileN), Is.True);
                    Assert.That(field.IsDynamicTilePinned(tileN), Is.True);
                    Assert.That(field.IsDynamicTileActive(tileA), Is.True);
                    Assert.That(field.IsDynamicTilePinned(tileA), Is.True);
                    Assert.That(field.IsDynamicTileActive(tileB), Is.False);
                }
                finally
                {
                    handle.Complete();
                    field.CompletePendingFieldJobs();
                }

                Assert.That(field.PinnedDynamicTileCount, Is.EqualTo(0));
            }
        }
    }
}
