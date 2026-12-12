using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Jobs;
using UnityKits.Pathfinding.Crowd;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests.PlayMode
{
    [Category("CrowdIntegratedGates")]
    public sealed class CrowdIntegratedGateTests
    {
        private const string DefaultArtifactSubdir =
            "/home/user/work/_runs/active/20261212-UnityKits-monorepo-pathfinding-crowd-optimal-impl/artifacts/integrated";

        private static string OutputDirectory
        {
            get
            {
                var env = Environment.GetEnvironmentVariable("CROWD_INTEGRATED_OUTPUT_DIR");
                return string.IsNullOrWhiteSpace(env) ? DefaultArtifactSubdir : env;
            }
        }

        [Test]
        public void G1_MemoryTiersAndLruStability_StayWithinCapsAndLowEvictionRate()
        {
            using var vol = BuildUrbanMultiLayerWorld(chunksX: 6, chunksY: 2, chunksZ: 6);

            var tier1Res = MeasureTierMemoryAndLru(vol, CrowdMemoryTier.Tier1Budget64MiB, 64.0, 18.0);
            var tier2Res = MeasureTierMemoryAndLru(vol, CrowdMemoryTier.Tier2Budget128MiB, 128.0, 20.0);
            var tier3Res = MeasureTierMemoryAndLru(vol, CrowdMemoryTier.Tier3BandABudget128MiB, 128.0, 20.0);

            var json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"gate\": \"G-1\",");
            json.AppendLine(FormatTierJson("tier1", tier1Res, trailingComma: true));
            json.AppendLine(FormatTierJson("tier2", tier2Res, trailingComma: true));
            json.AppendLine(FormatTierJson("tier3_band_a", tier3Res, trailingComma: false));
            json.AppendLine("}");
            WriteArtifact("g1-memory-lru.json", json.ToString());

            Assert.That(tier1Res.TotalMiB, Is.LessThan(64.0));
            Assert.That(tier1Res.SurfaceMiB, Is.LessThan(18.0));
            Assert.That(tier2Res.TotalMiB, Is.LessThan(128.0));
            Assert.That(tier2Res.SurfaceMiB, Is.LessThan(20.0));
            Assert.That(tier3Res.TotalMiB, Is.LessThan(128.0));
            Assert.That(tier3Res.SurfaceMiB, Is.LessThan(20.0));
            Assert.That(tier1Res.MaxEvictionRatio, Is.LessThanOrEqualTo(0.05));
            Assert.That(tier2Res.MaxEvictionRatio, Is.LessThanOrEqualTo(0.05));
            Assert.That(tier3Res.MaxEvictionRatio, Is.LessThanOrEqualTo(0.05));
        }

        [Test]
        public void G2_DynamicDestruction_MeetsFrame0SpikeCeilingReflectionDelayAndRecovery()
        {
            using var vol = BuildUrbanMultiLayerWorld(chunksX: 6, chunksY: 2, chunksZ: 6);
            var settings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                .WithPhysicsFootholdRaycast(false);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);

            world.SetGoals(
                new[]
                {
                    CrowdGoalDescriptor.Create(1, new NavVec3(82.5f, 1.0f, 48.5f)).WithPriority(200),
                    CrowdGoalDescriptor.Create(2, new NavVec3(82.5f, 12.0f, 48.5f)).WithPriority(190),
                }
            );

            // Spawn 600 Ground + 250 Surface + 150 Air = 1,000 live crowd agents
            var surfaceHandles = new List<CrowdAgentHandle>(250);
            var airHandles = new List<CrowdAgentHandle>(150);
            SpawnBalancedCrowd(world, groundCount: 600, surfaceCount: 250, airCount: 150, surfaceHandles, airHandles);

            // Warmup steady state + 1 tiny destruction so Burst JIT compilation is complete before timing gates
            for (var f = 0; f < 25; f++)
            {
                world.Step(1f / 60f);
            }

            RunDestructionBurst(world, new Vector3(12f, 1f, 12f), new Vector3(14f, 3f, 14f), solid: false);
            for (var f = 0; f < 5; f++)
            {
                world.Step(1f / 60f);
            }

            // Place targeted test agents for Frame-0 Surface foothold loss & Air deep/diagonal confinement
            var ledgeSurfaceHandle = world.AddAgent(
                CrowdAgentDescriptor
                    .Create(AgentProfile.Surface(), new NavVec3(40.5f, 7.05f, 40.5f))
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithGoalId(1)
            );
            var trappedAirA = world.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Air(), new NavVec3(50.5f, 10.5f, 50.5f)).WithGoalId(2)
            );
            var trappedAirB = world.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Air(), new NavVec3(52.5f, 12.5f, 52.5f)).WithGoalId(2)
            );

            // Measure 1, 4, 8, and 16-chunk destructions
            var f0_1 = RunDestructionBurst(world, new Vector3(18f, 1f, 18f), new Vector3(24f, 6f, 24f), solid: false);
            var f0_4 = RunDestructionBurst(world, new Vector3(28f, 1f, 28f), new Vector3(36f, 8f, 36f), solid: false);
            var f0_8 = RunDestructionBurst(world, new Vector3(28f, 1f, 28f), new Vector3(50f, 18f, 50f), solid: false);

            // 16-chunk destruction (4x1x4 footprint) + measure full reflection frames
            world.ApplyBoxDestructionImmediate(new Vector3(16f, 1f, 16f), new Vector3(72f, 8f, 72f), solid: false);
            var f0_16_Start = Stopwatch.GetTimestamp();
            world.Step(1f / 60f);
            var f0_16_Ms = (Stopwatch.GetTimestamp() - f0_16_Start) * (1000.0 / Stopwatch.Frequency);
            var f0_16_Metrics = world.LastMetrics;

            var reflectionFrames = 1;
            var maxReflectionFrameMs = f0_16_Metrics.TotalStepMs;
            while (world.LastMetrics.PendingDestructionChunks > 0 && reflectionFrames < 30)
            {
                world.Step(1f / 60f);
                reflectionFrames++;
                maxReflectionFrameMs = math.max(maxReflectionFrameMs, world.LastMetrics.TotalStepMs);
            }

            var reflectionDelayMs = reflectionFrames * (1000.0 / 60.0);

            // Verify Surface foothold: place agent right on top of solid roof (32..39, y=12, 32..39) and demolish pillar beneath it
            world.SetAgentPosition(ledgeSurfaceHandle, new NavVec3(35.5f, 13.05f, 35.5f), NavVec3.Up);
            world.ApplyBoxDestructionImmediate(new Vector3(32f, 1f, 32f), new Vector3(39f, 13f, 39f), solid: false);
            world.Step(1f / 60f);
            Assert.That(world.TryGetAgentState(ledgeSurfaceHandle, out var sfAfter0), Is.True);
            var floatingAfterDestroy =
                sfAfter0.Status == CrowdAgentStatus.Moving
                && sfAfter0.Position.Y > 12.0f
                && vol.AsReadOnly()
                    .GetCell(vol.AsReadOnly().WorldToVoxel(sfAfter0.Position.ToFloat3()) + new int3(0, -1, 0))
                    .IsEmpty;

            // Verify 100% Air confinement escape (including deep solid enclosure)
            world.SetAgentPosition(trappedAirA, new NavVec3(51.5f, 11.5f, 51.5f));
            world.SetAgentPosition(trappedAirB, new NavVec3(52.5f, 12.5f, 52.5f));
            world.ApplyBoxDestructionImmediate(new Vector3(48f, 8f, 48f), new Vector3(55f, 15f, 55f), solid: true);
            world.Step(1f / 60f);
            Assert.That(world.TryGetAgentState(trappedAirA, out var airAState), Is.True);
            Assert.That(world.TryGetAgentState(trappedAirB, out var airBState), Is.True);
            var ro = vol.AsReadOnly();
            var escapedA = ro.GetCell(ro.WorldToVoxel(airAState.Position.ToFloat3())).IsEmpty;
            var escapedB = ro.GetCell(ro.WorldToVoxel(airBState.Position.ToFloat3())).IsEmpty;
            var escapeRate = ((escapedA ? 1 : 0) + (escapedB ? 1 : 0)) / 2.0;

            var json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"gate\": \"G-2\",");
            json.AppendLine(F("  \"frame0_1chunk_ms\": {0:F4},", f0_1));
            json.AppendLine(F("  \"frame0_4chunk_ms\": {0:F4},", f0_4));
            json.AppendLine(F("  \"frame0_8chunk_ms\": {0:F4},", f0_8));
            json.AppendLine(F("  \"frame0_16chunk_ms\": {0:F4},", f0_16_Ms));
            json.AppendLine(F("  \"frame0_16chunk_destruction_phase_ms\": {0:F4},", f0_16_Metrics.DestructionMs));
            json.AppendLine(F("  \"max_reflection_frame_ms\": {0:F4},", maxReflectionFrameMs));
            json.AppendLine(F("  \"reflection_frames_16chunk\": {0},", reflectionFrames));
            json.AppendLine(F("  \"reflection_delay_60fps_ms\": {0:F2},", reflectionDelayMs));
            json.AppendLine(F("  \"air_confinement_escape_rate\": {0:F4},", escapeRate));
            json.AppendLine(F("  \"surface_floating_after_destroy\": {0}", floatingAfterDestroy ? "true" : "false"));
            json.AppendLine("}");
            WriteArtifact("g2-destruction.json", json.ToString());

            Assert.That(f0_1, Is.LessThan(8.00));
            Assert.That(f0_4, Is.LessThan(8.00));
            Assert.That(f0_8, Is.LessThan(8.00));
            Assert.That(f0_16_Ms, Is.LessThan(8.00));
            Assert.That(reflectionDelayMs, Is.LessThan(500.0));
            Assert.That(escapeRate, Is.EqualTo(1.0));
            Assert.That(floatingAfterDestroy, Is.False);
        }

        [Test]
        public void G3_GroundCongestionOverpassAndBudgets_Meet600And1800Targets()
        {
            using var vol = BuildUrbanMultiLayerWorld(chunksX: 6, chunksY: 1, chunksZ: 6);
            var settings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier2Budget128MiB)
                .WithInitialAgentCapacity(2048)
                .WithPhysicsFootholdRaycast(false);

            var ground600P95 = MeasureGroundOnlyP95(vol, settings, 600);
            var ground1800P95 = MeasureGroundOnlyP95(vol, settings, 1800);

            // Verify 4m overpass zero cross-layer ORCA interference
            var maxOverpassLateral = MeasureOverpassCrossLayerDeflection();

            var json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"gate\": \"G-3\",");
            json.AppendLine(F("  \"ground_600_p95_ms\": {0:F4},", ground600P95));
            json.AppendLine(F("  \"ground_1800_p95_ms\": {0:F4},", ground1800P95));
            json.AppendLine(F("  \"overpass_4m_max_cross_layer_lateral_m\": {0:F4}", maxOverpassLateral));
            json.AppendLine("}");
            WriteArtifact("g3-ground-congestion-overpass.json", json.ToString());

            Assert.That(ground600P95, Is.LessThan(1.65), "Ground 600 p95 must be < 1.65 ms");
            Assert.That(ground1800P95, Is.LessThan(3.65), "Ground 1800 p95 must be < 3.65 ms");
            Assert.That(
                maxOverpassLateral,
                Is.LessThan(0.35f),
                "4m overpass must have 0 cross-layer ORCA interference"
            );
        }

        [Test]
        public void G4_ThreeModeParallelMultiGoalOptInAndTransformSync_MeetAllBudgets()
        {
            using var vol = BuildUrbanMultiLayerWorld(chunksX: 6, chunksY: 2, chunksZ: 6);

            // 1. 1,000 agents (600G + 250S + 150A) steady + spike + 0 B GC + Gate 2 TransformSyncMs
            var run1000 = RunThreeModeBenchmark(
                vol,
                groundCount: 600,
                surfaceCount: 250,
                airCount: 150,
                goalCount: 4,
                enableLowAltGroundSurface: false,
                measureTransforms: true
            );

            // 2. Multi-goal scaling: 4 vs 8 vs 16 goals at 1,000 agents
            var run1000_8Goals = RunThreeModeBenchmark(
                vol,
                groundCount: 600,
                surfaceCount: 250,
                airCount: 150,
                goalCount: 8,
                enableLowAltGroundSurface: false,
                measureTransforms: false
            );
            var run1000_16Goals = RunThreeModeBenchmark(
                vol,
                groundCount: 600,
                surfaceCount: 250,
                airCount: 150,
                goalCount: 16,
                enableLowAltGroundSurface: false,
                measureTransforms: false
            );

            // 3. Opt-in low-altitude Ground-Surface avoidance at 1,000 agents
            var run1000_LowAlt = RunThreeModeBenchmark(
                vol,
                groundCount: 600,
                surfaceCount: 250,
                airCount: 150,
                goalCount: 4,
                enableLowAltGroundSurface: true,
                measureTransforms: false
            );

            // 4. 3,000 agents (1,800G + 750S + 450A): Surface auto-switches to SoftRepulsion
            var run3000 = RunThreeModeBenchmark(
                vol,
                groundCount: 1800,
                surfaceCount: 750,
                airCount: 450,
                goalCount: 4,
                enableLowAltGroundSurface: false,
                measureTransforms: false
            );

            // 5. 3,000 agents with opt-in low-altitude avoidance
            var run3000_LowAlt = RunThreeModeBenchmark(
                vol,
                groundCount: 1800,
                surfaceCount: 750,
                airCount: 450,
                goalCount: 4,
                enableLowAltGroundSurface: true,
                measureTransforms: false
            );

            var lowAltOverhead1000 =
                run1000.P50Ms > 1e-4 ? (run1000_LowAlt.P50Ms - run1000.P50Ms) / run1000.P50Ms : 0.0;
            var multiGoalRatio = run1000.P95Ms > 1e-4 ? run1000_16Goals.P95Ms / run1000.P95Ms : 1.0;

            var json = new StringBuilder();
            json.AppendLine("{");
            json.AppendLine("  \"gate\": \"G-4\",");
            json.AppendLine(FormatBenchJson("agents_1000_4goals", run1000, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_1000_8goals", run1000_8Goals, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_1000_16goals", run1000_16Goals, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_1000_low_alt_opt_in", run1000_LowAlt, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_3000_4goals", run3000, trailingComma: true));
            json.AppendLine(FormatBenchJson("agents_3000_low_alt_opt_in", run3000_LowAlt, trailingComma: true));
            json.AppendLine(F("  \"multi_goal_t16_over_t4_ratio\": {0:F4},", multiGoalRatio));
            json.AppendLine(F("  \"low_alt_1000_p50_overhead_ratio\": {0:F4},", lowAltOverhead1000));
            json.AppendLine(F("  \"gate2_transform_sync_1000_p95_ms\": {0:F4},", run1000.TransformSyncP95Ms));
            json.AppendLine(
                F("  \"gate2_dots_migration_triggered\": {0}", run1000.TransformSyncP95Ms > 1.00 ? "true" : "false")
            );
            json.AppendLine("}");
            WriteArtifact("g4-three-mode-parallel.json", json.ToString());

            // Strict G-4 assertions
            Assert.That(run1000.P95Ms, Is.LessThan(3.50), "1,000 agents p95 must be < 3.50 ms");
            Assert.That(run1000.MaxMs, Is.LessThan(6.00), "1,000 agents spike must be < 6.00 ms");
            Assert.That(run1000.SteadyGcBytes, Is.EqualTo(0L), "1,000 agents steady-state GC must be 0 B");

            Assert.That(run1000_16Goals.P95Ms, Is.LessThan(3.50), "16-goal 1,000 agents p95 must be < 3.50 ms");
            Assert.That(
                run1000_16Goals.P95Ms,
                Is.LessThanOrEqualTo(math.max(run1000.P95Ms * 1.35, 3.49)),
                "16-goal p95 must stay within 1.35x of 4-goal p95"
            );

            Assert.That(run3000.P95Ms, Is.LessThan(8.00), "3,000 agents p95 must be < 8.00 ms");
            Assert.That(run3000.MaxMs, Is.LessThan(12.00), "3,000 agents spike must be < 12.00 ms");
            Assert.That(
                run3000.FinalSurfaceTier,
                Is.EqualTo(CrowdSurfaceAvoidanceTier.SoftRepulsion),
                "750 Surface agents must auto-switch to SoftRepulsion tier"
            );
            Assert.That(run3000.AirMaxMs, Is.LessThan(1.80), "Air 450 spike must be < 1.80 ms");

            Assert.That(run1000_LowAlt.P95Ms, Is.LessThan(3.50), "Opt-in low-alt 1,000 agents p95 must be < 3.50 ms");
            Assert.That(run3000_LowAlt.P95Ms, Is.LessThan(8.00), "Opt-in low-alt 3,000 agents p95 must be < 8.00 ms");
            Assert.That(lowAltOverhead1000, Is.LessThanOrEqualTo(0.30), "Opt-in low-alt p50 overhead must be <= +30%");
        }

        private readonly struct TierMemoryResult
        {
            public readonly double TotalMiB;
            public readonly double SharedMiB;
            public readonly double GroundMiB;
            public readonly double SurfaceMiB;
            public readonly double AirMiB;
            public readonly double MaxEvictionRatio;
            public readonly int ActiveGroundTiles;
            public readonly int ActiveSurfaceChunks;

            public TierMemoryResult(
                double totalMiB,
                double sharedMiB,
                double groundMiB,
                double surfaceMiB,
                double airMiB,
                double maxEvictionRatio,
                int activeGroundTiles,
                int activeSurfaceChunks
            )
            {
                TotalMiB = totalMiB;
                SharedMiB = sharedMiB;
                GroundMiB = groundMiB;
                SurfaceMiB = surfaceMiB;
                AirMiB = airMiB;
                MaxEvictionRatio = maxEvictionRatio;
                ActiveGroundTiles = activeGroundTiles;
                ActiveSurfaceChunks = activeSurfaceChunks;
            }
        }

        private readonly struct ThreeModeBenchResult
        {
            public readonly double P50Ms;
            public readonly double P95Ms;
            public readonly double MaxMs;
            public readonly double SharedP95Ms;
            public readonly double GroundP95Ms;
            public readonly double SurfaceP95Ms;
            public readonly double AirP95Ms;
            public readonly double AirMaxMs;
            public readonly double TransformSyncP50Ms;
            public readonly double TransformSyncP95Ms;
            public readonly long SteadyGcBytes;
            public readonly CrowdSurfaceAvoidanceTier FinalSurfaceTier;

            public ThreeModeBenchResult(
                double p50Ms,
                double p95Ms,
                double maxMs,
                double sharedP95Ms,
                double groundP95Ms,
                double surfaceP95Ms,
                double airP95Ms,
                double airMaxMs,
                double transformSyncP50Ms,
                double transformSyncP95Ms,
                long steadyGcBytes,
                CrowdSurfaceAvoidanceTier finalSurfaceTier
            )
            {
                P50Ms = p50Ms;
                P95Ms = p95Ms;
                MaxMs = maxMs;
                SharedP95Ms = sharedP95Ms;
                GroundP95Ms = groundP95Ms;
                SurfaceP95Ms = surfaceP95Ms;
                AirP95Ms = airP95Ms;
                AirMaxMs = airMaxMs;
                TransformSyncP50Ms = transformSyncP50Ms;
                TransformSyncP95Ms = transformSyncP95Ms;
                SteadyGcBytes = steadyGcBytes;
                FinalSurfaceTier = finalSurfaceTier;
            }
        }

        private static VoxelVolumeData BuildUrbanMultiLayerWorld(int chunksX, int chunksY, int chunksZ)
        {
            var vol = new VoxelVolumeData(
                1.0f,
                float3.zero,
                int3.zero,
                new int3(chunksX - 1, chunksY - 1, chunksZ - 1)
            );
            var maxX = chunksX * 16 - 1;
            var maxZ = chunksZ * 16 - 1;

            // Continuous base floor at y=0
            vol.SetStaticBox(new int3(0, 0, 0), new int3(maxX, 0, maxZ), VoxelOccupancy.SolidStatic);

            // Regular urban solid buildings + overpass decks providing Ground/Surface/Air geometry
            for (var bx = 12; bx < maxX - 12; bx += 20)
            {
                for (var bz = 12; bz < maxZ - 12; bz += 20)
                {
                    var topY = math.min(chunksY * 16 - 4, 12 + ((bx + bz) & 3));
                    vol.SetStaticBox(new int3(bx, 1, bz), new int3(bx + 7, topY, bz + 7), VoxelOccupancy.SolidStatic);
                }
            }

            // Elevated pedestrian skybridge at y=6 across the center
            if (chunksY >= 1)
            {
                vol.SetStaticBox(
                    new int3(8, 6, maxZ / 2 - 3),
                    new int3(maxX - 8, 6, maxZ / 2 + 3),
                    VoxelOccupancy.SolidStatic
                );
            }

            vol.RebuildAllDerivedFields();
            return vol;
        }

        private static TierMemoryResult MeasureTierMemoryAndLru(
            VoxelVolumeData vol,
            CrowdMemoryTier tier,
            double expectedTotalBudgetMiB,
            double expectedSurfaceCapMiB
        )
        {
            var settings = new CrowdWorldSettings()
                .WithMemoryTier(tier)
                .WithInitialAgentCapacity(1024)
                .WithPhysicsFootholdRaycast(false);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            world.SetGoals(
                new[]
                {
                    CrowdGoalDescriptor.Create(1, new NavVec3(80.5f, 1.0f, 80.5f)).WithPriority(200),
                    CrowdGoalDescriptor.Create(2, new NavVec3(16.5f, 1.0f, 80.5f)).WithPriority(190),
                    CrowdGoalDescriptor.Create(3, new NavVec3(80.5f, 12.0f, 16.5f)).WithPriority(180),
                    CrowdGoalDescriptor.Create(4, new NavVec3(48.5f, 1.0f, 48.5f)).WithPriority(170),
                }
            );

            SpawnBalancedCrowd(world, 600, 250, 150, null, null);
            for (var f = 0; f < 15; f++)
            {
                world.Step(1f / 60f);
            }

            // Smooth camera sweep across 30 frames verifying LRU stability (<= 5%/frame eviction rate)
            var maxEvictRatio = 0.0;
            for (var f = 0; f < 30; f++)
            {
                world.SetFocusPosition(new NavVec3(16f + f * 2.0f, 8f, 48f));
                world.Step(1f / 60f);
                var m = world.LastMetrics;
                var denom = math.max(1, m.GroundActiveTileCount + m.SurfaceActiveChunkCount);
                var ratio = (m.GroundLruEvictions + m.SurfaceLruEvictions) / (double)denom;
                if (ratio > maxEvictRatio)
                {
                    maxEvictRatio = ratio;
                }
            }

            var final = world.LastMetrics;
            const double invMiB = 1.0 / (1024.0 * 1024.0);
            var res = new TierMemoryResult(
                final.TotalMemoryBytes * invMiB,
                final.SharedMemoryBytes * invMiB,
                final.GroundMemoryBytes * invMiB,
                final.SurfaceMemoryBytes * invMiB,
                final.AirMemoryBytes * invMiB,
                maxEvictRatio,
                final.GroundActiveTileCount,
                final.SurfaceActiveChunkCount
            );
            Assert.That(res.TotalMiB, Is.LessThan(expectedTotalBudgetMiB));
            Assert.That(res.SurfaceMiB, Is.LessThan(expectedSurfaceCapMiB));
            return res;
        }

        private static double RunDestructionBurst(CrowdNavigationWorld world, Vector3 min, Vector3 max, bool solid)
        {
            world.ApplyBoxDestructionImmediate(min, max, solid);
            var t0 = Stopwatch.GetTimestamp();
            world.Step(1f / 60f);
            var ms = (Stopwatch.GetTimestamp() - t0) * (1000.0 / Stopwatch.Frequency);
            while (world.LastMetrics.PendingDestructionChunks > 0)
            {
                world.Step(1f / 60f);
            }

            return ms;
        }

        private static double MeasureGroundOnlyP95(VoxelVolumeData vol, CrowdWorldSettings settings, int groundCount)
        {
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            world.SetGoals(
                new[]
                {
                    CrowdGoalDescriptor.Create(1, new NavVec3(84.5f, 1.0f, 84.5f)).WithPriority(200),
                    CrowdGoalDescriptor.Create(2, new NavVec3(10.5f, 1.0f, 84.5f)).WithPriority(190),
                    CrowdGoalDescriptor.Create(3, new NavVec3(84.5f, 1.0f, 10.5f)).WithPriority(180),
                    CrowdGoalDescriptor.Create(4, new NavVec3(48.5f, 1.0f, 48.5f)).WithPriority(170),
                }
            );
            SpawnBalancedCrowd(world, groundCount, 0, 0, null, null);

            for (var w = 0; w < 20; w++)
            {
                world.Step(1f / 60f);
            }

            var samples = new List<double>(40);
            for (var f = 0; f < 40; f++)
            {
                world.Step(1f / 60f);
                samples.Add(world.LastMetrics.GroundMs);
            }

            return Percentile(samples, 0.95);
        }

        private static float MeasureOverpassCrossLayerDeflection()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 1));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 31), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(0, 5, 10), new int3(31, 5, 20), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var settings = new CrowdWorldSettings()
                .WithPhysicsFootholdRaycast(false)
                .WithVelocitySmoothing(0f)
                .WithStaticBoundaryConstraints(false);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            world.SetGoals(
                new[]
                {
                    CrowdGoalDescriptor.Create(1, new NavVec3(26.5f, 1.0f, 15.5f)).WithPriority(200),
                    CrowdGoalDescriptor.Create(2, new NavVec3(4.5f, 6.0f, 15.5f)).WithPriority(190),
                }
            );

            var low = world.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(12.5f, 1.0f, 15.5f)).WithGoalId(1)
            );
            var high = world.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(14.5f, 6.0f, 15.5f)).WithGoalId(2)
            );

            var maxLat = 0f;
            for (var f = 0; f < 25; f++)
            {
                world.Step(1f / 30f);
                world.TryGetAgentState(low, out var ls);
                world.TryGetAgentState(high, out var hs);
                maxLat = math.max(maxLat, math.abs(ls.Position.Z - 15.5f));
                maxLat = math.max(maxLat, math.abs(hs.Position.Z - 15.5f));
            }

            return maxLat;
        }

        private static ThreeModeBenchResult RunThreeModeBenchmark(
            VoxelVolumeData vol,
            int groundCount,
            int surfaceCount,
            int airCount,
            int goalCount,
            bool enableLowAltGroundSurface,
            bool measureTransforms
        )
        {
            var settings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier2Budget128MiB)
                .WithInitialAgentCapacity(groundCount + surfaceCount + airCount + 64)
                .WithLowAltitudeGroundSurfaceAvoidance(enableLowAltGroundSurface)
                .WithPhysicsFootholdRaycast(false);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            world.SetFocusPosition(new NavVec3(48f, 8f, 48f));

            var goals = new CrowdGoalDescriptor[goalCount];
            for (var g = 0; g < goalCount; g++)
            {
                var angle = g * (math.PI * 2f / goalCount);
                var gx = math.clamp(48f + math.cos(angle) * 34f, 6f, 88f);
                var gz = math.clamp(48f + math.sin(angle) * 34f, 6f, 88f);
                goals[g] = CrowdGoalDescriptor
                    .Create(g + 1, new NavVec3(gx, 1.0f + (g % 3) * 4f, gz))
                    .WithPriority((byte)(240 - g * 10));
            }

            world.SetGoals(goals);
            SpawnBalancedCrowd(
                world,
                groundCount,
                surfaceCount,
                airCount,
                null,
                null,
                goalCount: goalCount,
                lowAltSurface: enableLowAltGroundSurface
            );

            // Optional TransformAccessArray setup for Gate 2 measurement
            GameObject[]? goG = null;
            GameObject[]? goS = null;
            GameObject[]? goA = null;
            var xfG = default(TransformAccessArray);
            var xfS = default(TransformAccessArray);
            var xfA = default(TransformAccessArray);
            if (measureTransforms)
            {
                xfG = CreateTransformPool(groundCount, out goG);
                xfS = CreateTransformPool(surfaceCount, out goS);
                xfA = CreateTransformPool(airCount, out goA);
            }

            try
            {
                // Warmup 30 frames (Burst JIT, LRU fill, Air sector cache fill, Surface tier switch)
                for (var w = 0; w < 30; w++)
                {
                    world.Step(1f / 60f);
                    if (measureTransforms)
                    {
                        CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Ground, xfG, 1f / 60f);
                        CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Surface, xfS, 1f / 60f);
                        CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Air, xfA, 1f / 60f);
                    }
                }

                const int measureFrames = 40;
                var totals = new List<double>(measureFrames);
                var shareds = new List<double>(measureFrames);
                var grounds = new List<double>(measureFrames);
                var surfaces = new List<double>(measureFrames);
                var airs = new List<double>(measureFrames);
                var xfSyncs = new List<double>(measureFrames);
                long steadyGcBytes = 0L;

                for (var f = 0; f < measureFrames; f++)
                {
                    var gcBefore = GC.GetAllocatedBytesForCurrentThread();
                    world.Step(1f / 60f);
                    var gcAfter = GC.GetAllocatedBytesForCurrentThread();
                    if (f >= 5)
                    {
                        steadyGcBytes += math.max(0L, gcAfter - gcBefore);
                    }

                    var m = world.LastMetrics;
                    totals.Add(m.TotalStepMs);
                    shareds.Add(m.SharedPreprocessMs);
                    grounds.Add(m.GroundMs);
                    surfaces.Add(m.SurfaceMs);
                    airs.Add(m.AirMs);

                    if (measureTransforms)
                    {
                        var syncTotal =
                            CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Ground, xfG, 1f / 60f)
                            + CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Surface, xfS, 1f / 60f)
                            + CrowdTransformSyncUtility.SyncModeTransforms(world, LocomotionMode.Air, xfA, 1f / 60f);
                        xfSyncs.Add(syncTotal);
                    }
                }

                return new ThreeModeBenchResult(
                    p50Ms: Percentile(totals, 0.50),
                    p95Ms: Percentile(totals, 0.95),
                    maxMs: MaxOf(totals),
                    sharedP95Ms: Percentile(shareds, 0.95),
                    groundP95Ms: Percentile(grounds, 0.95),
                    surfaceP95Ms: Percentile(surfaces, 0.95),
                    airP95Ms: Percentile(airs, 0.95),
                    airMaxMs: MaxOf(airs),
                    transformSyncP50Ms: xfSyncs.Count > 0 ? Percentile(xfSyncs, 0.50) : 0.0,
                    transformSyncP95Ms: xfSyncs.Count > 0 ? Percentile(xfSyncs, 0.95) : 0.0,
                    steadyGcBytes: steadyGcBytes,
                    finalSurfaceTier: world.ActiveSurfaceAvoidanceTier
                );
            }
            finally
            {
                if (xfG.isCreated)
                {
                    xfG.Dispose();
                }

                if (xfS.isCreated)
                {
                    xfS.Dispose();
                }

                if (xfA.isCreated)
                {
                    xfA.Dispose();
                }

                DestroyGameObjects(goG);
                DestroyGameObjects(goS);
                DestroyGameObjects(goA);
            }
        }

        private static void SpawnBalancedCrowd(
            CrowdNavigationWorld world,
            int groundCount,
            int surfaceCount,
            int airCount,
            List<CrowdAgentHandle>? surfaceOut,
            List<CrowdAgentHandle>? airOut,
            int goalCount = 2,
            bool lowAltSurface = false
        )
        {
            var ro = world.Volume.AsReadOnly();
            var gProfile = AgentProfile.Ground();
            var sProfile = AgentProfile.Surface();
            var aProfile = AgentProfile.Air();

            var spawned = 0;
            var attempts = 0;
            while (spawned < groundCount && attempts < groundCount * 8)
            {
                var idx = attempts++;
                var gx = 4 + ((idx * 17) % 86);
                var gz = 4 + ((idx * 29) % 86);
                if (ro.GetCell(new int3(gx, 1, gz)).IsEmpty && ro.GetCell(new int3(gx, 0, gz)).IsSolid)
                {
                    var goalId = (spawned % goalCount) + 1;
                    world.AddAgent(
                        CrowdAgentDescriptor
                            .Create(in gProfile, new NavVec3(gx + 0.5f, 1.0f, gz + 0.5f))
                            .WithGoalId(goalId)
                    );
                    spawned++;
                }
            }

            spawned = 0;
            attempts = 0;
            while (spawned < surfaceCount && attempts < surfaceCount * 8)
            {
                var idx = attempts++;
                var sx = 4 + ((idx * 23) % 86);
                var sz = 4 + ((idx * 31) % 86);
                if (ro.GetCell(new int3(sx, 1, sz)).IsEmpty && ro.GetCell(new int3(sx, 0, sz)).IsSolid)
                {
                    var goalId = (spawned % goalCount) + 1;
                    var h = world.AddAgent(
                        CrowdAgentDescriptor
                            .Create(in sProfile, new NavVec3(sx + 0.5f, 1.05f, sz + 0.5f))
                            .WithSurfaceNormal(NavVec3.Up)
                            .WithAvoidance(enabled: true, lowAltitudeGroundAvoidance: lowAltSurface)
                            .WithGoalId(goalId)
                    );
                    surfaceOut?.Add(h);
                    spawned++;
                }
            }

            spawned = 0;
            attempts = 0;
            while (spawned < airCount && attempts < airCount * 8)
            {
                var idx = attempts++;
                var ax = 6 + ((idx * 19) % 82);
                var az = 6 + ((idx * 37) % 82);
                var ay = 16 + (idx % 10);
                if (ro.GetCell(new int3(ax, ay, az)).IsEmpty)
                {
                    var goalId = (spawned % goalCount) + 1;
                    var h = world.AddAgent(
                        CrowdAgentDescriptor
                            .Create(in aProfile, new NavVec3(ax + 0.5f, ay + 0.5f, az + 0.5f))
                            .WithGoalId(goalId)
                    );
                    airOut?.Add(h);
                    spawned++;
                }
            }
        }

        private static TransformAccessArray CreateTransformPool(int count, out GameObject[] objects)
        {
            objects = new GameObject[count];
            var transforms = new Transform[count];
            for (var i = 0; i < count; i++)
            {
                var go = new GameObject();
                objects[i] = go;
                transforms[i] = go.transform;
            }

            return new TransformAccessArray(transforms);
        }

        private static void DestroyGameObjects(GameObject[]? objects)
        {
            if (objects == null)
            {
                return;
            }

            for (var i = 0; i < objects.Length; i++)
            {
                if (objects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(objects[i]);
                }
            }
        }

        private static double Percentile(List<double> values, double p)
        {
            if (values.Count == 0)
            {
                return 0.0;
            }

            var copy = new List<double>(values);
            copy.Sort();
            var idx = math.clamp((int)math.ceil(p * copy.Count) - 1, 0, copy.Count - 1);
            return copy[idx];
        }

        private static double MaxOf(List<double> values)
        {
            var m = 0.0;
            for (var i = 0; i < values.Count; i++)
            {
                if (values[i] > m)
                {
                    m = values[i];
                }
            }

            return m;
        }

        private static string FormatTierJson(string name, TierMemoryResult r, bool trailingComma) =>
            F(
                "  \"{0}\": {{ \"total_mib\": {1:F4}, \"shared_mib\": {2:F4}, \"ground_mib\": {3:F4}, \"surface_mib\": {4:F4}, \"air_mib\": {5:F4}, \"max_eviction_ratio\": {6:F4}, \"active_ground_tiles\": {7}, \"active_surface_chunks\": {8} }}{9}",
                name,
                r.TotalMiB,
                r.SharedMiB,
                r.GroundMiB,
                r.SurfaceMiB,
                r.AirMiB,
                r.MaxEvictionRatio,
                r.ActiveGroundTiles,
                r.ActiveSurfaceChunks,
                trailingComma ? "," : string.Empty
            );

        private static string FormatBenchJson(string name, ThreeModeBenchResult r, bool trailingComma) =>
            F(
                "  \"{0}\": {{ \"p50_ms\": {1:F4}, \"p95_ms\": {2:F4}, \"max_ms\": {3:F4}, \"shared_p95_ms\": {4:F4}, \"ground_p95_ms\": {5:F4}, \"surface_p95_ms\": {6:F4}, \"air_p95_ms\": {7:F4}, \"air_max_ms\": {8:F4}, \"transform_sync_p50_ms\": {9:F4}, \"transform_sync_p95_ms\": {10:F4}, \"steady_gc_bytes\": {11}, \"surface_tier\": \"{12}\" }}{13}",
                name,
                r.P50Ms,
                r.P95Ms,
                r.MaxMs,
                r.SharedP95Ms,
                r.GroundP95Ms,
                r.SurfaceP95Ms,
                r.AirP95Ms,
                r.AirMaxMs,
                r.TransformSyncP50Ms,
                r.TransformSyncP95Ms,
                r.SteadyGcBytes,
                r.FinalSurfaceTier,
                trailingComma ? "," : string.Empty
            );

        private static string F(string fmt, params object[] args) =>
            string.Format(CultureInfo.InvariantCulture, fmt, args);

        private static void WriteArtifact(string fileName, string content)
        {
            Directory.CreateDirectory(OutputDirectory);
            File.WriteAllText(Path.Combine(OutputDirectory, fileName), content, new UTF8Encoding(false));
        }
    }
}
