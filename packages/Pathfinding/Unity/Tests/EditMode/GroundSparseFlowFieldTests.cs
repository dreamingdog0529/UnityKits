using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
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
    }
}
